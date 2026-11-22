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

/// <summary>Adds photo files to the library: hash, read metadata, run checks, store. Originals are only read.</summary>
public sealed class ImportService
{
    private readonly PhotoRepository _repository;
    private readonly PhotoMetadataReader _reader = new();
    private readonly AuthenticityEngine _engine = new();

    public ImportService(PhotoRepository repository) => _repository = repository;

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
        var cancelled = false;

        progress?.Report(new ImportProgress(0, files.Count, null, 0, 0, 0));
        foreach (var file in files)
        {
            if (ct.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            try
            {
                var sha = await Hashing.Sha256Async(file, ct).ConfigureAwait(false);
                if (_repository.ExistsBySha(sha))
                {
                    duplicates++;
                }
                else
                {
                    var rec = _reader.Read(file);
                    rec.Sha256 = sha;
                    rec.ImportedUtc = DateTime.UtcNow;
                    _engine.Apply(rec);
                    _repository.Insert(rec);
                    added++;
                    if (rec.ReadError != null)
                    {
                        errors.Add($"{rec.FileName}: added, but its metadata could not be read ({rec.ReadError})");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                break;
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }

            done++;
            progress?.Report(new ImportProgress(done, files.Count, Path.GetFileName(file), added, duplicates, failed));
        }

        _repository.FinishImport(importId, files.Count, added, duplicates, failed, cancelled);
        return new ImportSummary(files.Count, added, duplicates, failed, errors, sw.Elapsed, cancelled);
    }
}
