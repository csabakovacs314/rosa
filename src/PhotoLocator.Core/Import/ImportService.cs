using System.Diagnostics;
using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Metadata;
using PhotoLocator.Core.Models;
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
    private readonly int _parallelism;
    private readonly PhotoMetadataReader _reader = new();
    private readonly AuthenticityEngine _engine = new();
    private readonly object _dbLock = new();

    public ImportService(PhotoRepository repository, IPixelAnalyzer? analyzer = null, int parallelism = 0)
    {
        _repository = repository;
        _analyzer = analyzer;
        _parallelism = parallelism > 0 ? parallelism : Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
    }

    /// <summary>Reads and checks one file. Exposed for the self-test and the evaluation tool.</summary>
    public PhotoRecord Analyze(string file, string sha256)
    {
        var rec = _reader.Read(file);
        rec.Sha256 = sha256;
        if (_analyzer != null && rec.Jpeg != null && rec.ReadError == null)
        {
            rec.Pixels = _analyzer.Analyze(rec);
        }

        _engine.Apply(rec);
        return rec;
    }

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
                                var rec = Analyze(old.FilePath, old.Sha256);
                                rec.Id = old.Id;
                                rec.ImportedUtc = old.ImportedUtc;
                                rec.Reviewed = old.Reviewed;
                                rec.Notes = old.Notes;
                                lock (_dbLock)
                                {
                                    _repository.Update(rec);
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
