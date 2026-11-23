using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PhotoLocator.Desktop.Services;

/// <summary>
/// One window per library. A second start (for example "Send to", or a double-click on the exe with files)
/// hands its files to the window that is already open, which adds them and comes to the front.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();

    private SingleInstance(Mutex mutex, string pipeName)
    {
        _mutex = mutex;
        _pipeName = pipeName;
    }

    /// <summary>Files or folders sent by a later start, and requests to show the window (empty list).</summary>
    public event Action<IReadOnlyList<string>>? Received;

    /// <summary>The name is tied to the library file, so a portable copy with its own library is a separate app.</summary>
    public static string KeyFor(string databasePath)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(databasePath).ToLowerInvariant()));
        return "PhotoLocator-" + Convert.ToHexString(hash, 0, 8);
    }

    /// <summary>The first start gets an instance that listens; a later one sends its paths and gets null.</summary>
    public static SingleInstance? TryStart(string key, IReadOnlyList<string> paths)
    {
        var mutex = new Mutex(initiallyOwned: true, @"Local\" + key, out var createdNew);
        if (createdNew)
        {
            var s = new SingleInstance(mutex, key);
            _ = s.ListenAsync();
            return s;
        }

        mutex.Dispose();
        try
        {
            using var client = new NamedPipeClientStream(".", key, PipeDirection.Out);
            client.Connect(3000);
            var json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(paths.Select(Path.GetFullPath).ToArray()));
            client.Write(json);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            // The first window is closing or busy: nothing more to do
        }

        return null;
    }

    private async Task ListenAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                using var ms = new MemoryStream();
                await server.CopyToAsync(ms, _cts.Token).ConfigureAwait(false);
                var paths = JsonSerializer.Deserialize<string[]>(ms.ToArray()) ?? Array.Empty<string>();
                Received?.Invoke(paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList());
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // a broken message: wait for the next one
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // released already
        }

        _mutex.Dispose();
    }
}
