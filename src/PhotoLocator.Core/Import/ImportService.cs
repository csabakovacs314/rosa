using System.Diagnostics;
using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Metadata;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Places;
using PhotoLocator.Core.Similar;
using PhotoLocator.Core.Storage;
using PhotoLocator.Core.Util;

namespace PhotoLocator.Core.Import;

public sealed record ImportProgress(int Done, int Total, string? CurrentFile, int Added, int Duplicates, int Failed);

public sealed record ImportSummary(
    int Found, int Added, int Duplicates, int Failed, IReadOnlyList<string> Errors, TimeSpan Elapsed, bool Cancelled);

public sealed record RecheckSummary(
    int Checked, int Missing, int Changed, int Failed, IReadOnlyList<string> Errors, TimeSpan Elapsed, bool Cancelled);

/// <summary>
/// Adds photo files to the library: hash, read metadata, run checks (with pixel checks when an analyzer
/// is given), store. Several files are processed at once. Originals are only read.
/// </summary>
public sealed class ImportService
{
    private readonly PhotoRepository _repository;
    private readonly IPixelAnalyzer? _analyzer;
    private readonly IImageHasher? _hasher;

    /// <summary>Content Credentials verifier (c2pa.net on Windows). Optional.</summary>
    public IProvenanceVerifier? Provenance { get; set; }
    private readonly int _parallelism;
    private readonly PhotoMetadataReader _reader = new();
    private readonly AuthenticityEngine _engine = new();
    private readonly object _dbLock = new();

    public ImportService(PhotoRepository repository, IPixelAnalyzer? analyzer = null, int parallelism = 0, IImageHasher? hasher = null)
    {
        _repository = repository;
        _analyzer = analyzer;
        _hasher = hasher;
        _parallelism = parallelism > 0 ? parallelism : Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
    }

    /// <summary>Reads and checks one file. Exposed for the self-test and the evaluation tool.</summary>
    public PhotoRecord Analyze(string file, string sha256, long existingId = 0)
    {
        var rec = _reader.Read(file);
        rec.Sha256 = sha256;
        rec.Id = existingId;
        if (_analyzer != null && rec.Jpeg != null && rec.ReadError == null)
        {
            rec.Pixels = _analyzer.Analyze(rec);
        }

        if (Provenance != null && rec.ReadError == null)
        {
            try
            {
                rec.Provenance = Provenance.Verify(file);
            }
            catch (Exception)
            {
                rec.Provenance = null; // falls back to "found but not verified"
            }
        }

        rec.JpegSignature = CameraProfiles.Signature(rec.Jpeg);
        rec.JpegQuality = rec.Jpeg?.Quality;
        _engine.Apply(rec);
        Enrich(rec);
        return rec;
    }

    /// <summary>Camera fingerprints from the library as it is now (A14).</summary>
    public void LearnProfiles() => _engine.Profiles = CameraProfiles.Learn(_repository.GetAll());

    /// <summary>Place name (offline), source label and perceptual hash.</summary>
    private void Enrich(PhotoRecord rec)
    {
        if (rec.HasLocation && rec.Place == null)
        {
            SetPlace(rec);
        }

        rec.Source = SourceClassifier.Classify(rec);
        if (_hasher != null && rec.ReadError == null)
        {
            try
            {
                rec.PerceptualHash = _hasher.Hash(rec);
            }
            catch (Exception)
            {
                rec.PerceptualHash = null; // an unreadable picture simply has no similar photos
            }
        }
    }

    public static void SetPlace(PhotoRecord rec)
    {
        if (rec.Latitude is { } lat && rec.Longitude is { } lon && PlaceIndex.Shared.Nearest(lat, lon) is { } place)
        {
            rec.Place = place.Display;
            rec.CountryCode = place.CountryCode;
        }
        else
        {
            rec.Place = null;
            rec.CountryCode = null;
        }
    }

    /// <summary>
    /// Brings photos added by an older version up to date without running the checks again: place names,
    /// source labels and perceptual hashes. Returns how many photos changed.
    /// </summary>
    public Task<int> UpgradeAsync(IReadOnlyList<PhotoRecord> photos, IProgress<ImportProgress>? progress = null, CancellationToken ct = default) =>
        Task.Run(async () =>
        {
            static bool IsJpeg(PhotoRecord p) => Path.GetExtension(p.FilePath).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe";
            var todo = photos.Where(p => (p.HasLocation && p.Place == null) || (p.PerceptualHash == null && _hasher != null && p.ReadError == null) ||
                                         (p.JpegSignature == null && p.ReadError == null && IsJpeg(p))).ToList();
            var changed = 0;
            var done = 0;
            await Parallel.ForEachAsync(todo, new ParallelOptions { MaxDegreeOfParallelism = _parallelism, CancellationToken = ct }, (p, _) =>
            {
                try
                {
                    var any = false;
                    if (p.HasLocation && p.Place == null)
                    {
                        SetPlace(p);
                        if (p.Place != null)
                        {
                            any = true;
                            lock (_dbLock)
                            {
                                _repository.UpdatePlace(p.Id, p.Place, p.CountryCode);
                            }
                        }
                    }

                    if (p.JpegSignature == null && IsJpeg(p) && File.Exists(p.FilePath))
                    {
                        var info = Metadata.JpegInspector.Read(p.FilePath);
                        p.JpegSignature = CameraProfiles.Signature(info);
                        p.JpegQuality = info?.Quality;
                        if (p.JpegSignature != null)
                        {
                            any = true;
                            lock (_dbLock)
                            {
                                _repository.SaveJpegSignature(p.Id, p.JpegSignature, p.JpegQuality);
                            }
                        }
                    }

                    if (p.PerceptualHash == null && _hasher != null && File.Exists(p.FilePath))
                    {
                        any = true;
                        var fresh = _reader.Read(p.FilePath);
                        p.Jpeg = fresh.Jpeg;
                        p.Source = SourceClassifier.Classify(p);
                        p.PerceptualHash = _hasher.Hash(p);
                        p.Jpeg = null;
                        lock (_dbLock)
                        {
                            _repository.UpdateHashAndSource(p.Id, p.PerceptualHash, p.Source);
                        }
                    }

                    if (any)
                    {
                        Interlocked.Increment(ref changed);
                    }
                }
                catch (Exception)
                {
                    // leave the photo as it was; it is tried again next start
                }

                var d = Interlocked.Increment(ref done);
                progress?.Report(new ImportProgress(d, todo.Count, p.FileName, changed, 0, 0));
                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);
            return changed;
        }, CancellationToken.None);

    public Task<ImportSummary> ImportAsync(
        IReadOnlyCollection<string> paths, IProgress<ImportProgress>? progress = null, CancellationToken ct = default) =>
        Task.Run(() => ImportCoreAsync(paths, progress, ct), CancellationToken.None);

    private async Task<ImportSummary> ImportCoreAsync(
        IReadOnlyCollection<string> paths, IProgress<ImportProgress>? progress, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var files = SupportedFiles.Expand(paths).ToList();
        var importId = _repository.StartImport(string.Join("; ", paths.Take(5)) + (paths.Count > 5 ? "; ..." : ""));
        int added = 0, duplicates = 0, failed = 0, done = 0;
        var errors = new List<string>();
        var inFlight = new HashSet<string>();
        var cancelled = false;

        progress?.Report(new ImportProgress(0, files.Count, null, 0, 0, 0));
        LearnProfiles();
        try
        {
            await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = _parallelism, CancellationToken = ct },
                async (file, token) =>
                {
                    try
                    {
                        var sha = await Hashing.Sha256Async(file, token).ConfigureAwait(false);
                        bool duplicate;
                        lock (_dbLock)
                        {
                            duplicate = !inFlight.Add(sha) || _repository.ExistsBySha(sha);
                        }

                        if (duplicate)
                        {
                            Interlocked.Increment(ref duplicates);
                        }
                        else
                        {
                            var rec = Analyze(file, sha);
                            rec.ImportedUtc = DateTime.UtcNow;
                            lock (_dbLock)
                            {
                                _repository.Insert(rec);
                                _repository.SaveJpegSignature(rec.Id, rec.JpegSignature, rec.JpegQuality);
                                errors.AddIf(rec.ReadError != null,
                                    $"{rec.FileName}: added, but its metadata could not be read ({rec.ReadError})");
                            }

                            Interlocked.Increment(ref added);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref failed);
                        lock (_dbLock)
                        {
                            errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
                        }
                    }

                    var d = Interlocked.Increment(ref done);
                    progress?.Report(new ImportProgress(d, files.Count, Path.GetFileName(file), added, duplicates, failed));
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        _repository.FinishImport(importId, files.Count, added, duplicates, failed, cancelled);
        return new ImportSummary(files.Count, added, duplicates, failed, errors, sw.Elapsed, cancelled);
    }

    /// <summary>
    /// Runs the current checks again on photos already in the library. A photo whose file is gone,
    /// or whose content changed since it was added, keeps its old results and is reported.
    /// </summary>
    public Task<RecheckSummary> RecheckAsync(
        IReadOnlyList<PhotoRecord> photos, IProgress<ImportProgress>? progress = null, CancellationToken ct = default) =>
        Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            int done = 0, ok = 0, missing = 0, changed = 0, failed = 0;
            var errors = new List<string>();
            var cancelled = false;
            progress?.Report(new ImportProgress(0, photos.Count, null, 0, 0, 0));
            LearnProfiles();
            try
            {
                await Parallel.ForEachAsync(photos, new ParallelOptions { MaxDegreeOfParallelism = _parallelism, CancellationToken = ct },
                    async (old, token) =>
                    {
                        try
                        {
                            if (!File.Exists(old.FilePath))
                            {
                                Interlocked.Increment(ref missing);
                            }
                            else if (await Hashing.Sha256Async(old.FilePath, token).ConfigureAwait(false) != old.Sha256)
                            {
                                Interlocked.Increment(ref changed);
                            }
                            else
                            {
                                var rec = Analyze(old.FilePath, old.Sha256, old.Id);
                                rec.ImportedUtc = old.ImportedUtc;
                                rec.Reviewed = old.Reviewed;
                                rec.Notes = old.Notes;
                                if (!rec.HasLocation && old.LocationSource is LocationSource.Manual or LocationSource.Gpx or LocationSource.NearbyPhoto or LocationSource.Estimated)
                                {
                                    // keep a position that was set by hand or from a location history
                                    rec.Latitude = old.Latitude;
                                    rec.Longitude = old.Longitude;
                                    rec.AccuracyM = old.AccuracyM;
                                    rec.LocationSource = old.LocationSource;
                                    rec.Place = old.Place;
                                    rec.CountryCode = old.CountryCode;
                                }

                                lock (_dbLock)
                                {
                                    _repository.Update(rec);
                                    _repository.SaveJpegSignature(rec.Id, rec.JpegSignature, rec.JpegQuality);
                                }

                                Interlocked.Increment(ref ok);
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            Interlocked.Increment(ref failed);
                            lock (_dbLock)
                            {
                                errors.Add($"{old.FileName}: {ex.Message}");
                            }
                        }

                        var d = Interlocked.Increment(ref done);
                        progress?.Report(new ImportProgress(d, photos.Count, old.FileName, ok, 0, failed));
                    }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }

            return new RecheckSummary(ok, missing, changed, failed, errors, sw.Elapsed, cancelled);
        }, CancellationToken.None);
}

internal static class ListExtensions
{
    public static void AddIf(this List<string> list, bool condition, string item)
    {
        if (condition)
        {
            list.Add(item);
        }
    }
}
