using System.Text;

namespace FlightCompanion.Core;

/// <summary>
/// Follows a growing text file without locking it (read-only, shared). If the file shrinks, as when an application
/// starts and wipes its log, reading restarts from the top. Only complete lines are emitted.
/// </summary>
public sealed class FileTail(string path, bool fromEnd = true) : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly List<byte> _partial = new();
    private long _position;
    private bool _first = true;
    private Task? _task;

    public string Path => path;
    public event Action<string>? LineRead;

    public void Start(TimeSpan? interval = null)
    {
        var delay = interval ?? TimeSpan.FromMilliseconds(500);
        _task ??= Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try { PollOnce(); } catch (IOException) { }
                try { await Task.Delay(delay, _cts.Token); } catch (OperationCanceledException) { }
            }
        });
    }

    public void PollOnce()
    {
        if (!File.Exists(path)) { _position = 0; _partial.Clear(); return; }

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = fs.Length;

        if (_first)
        {
            _first = false;
            if (fromEnd) { _position = length; return; }
        }
        if (length < _position) { _position = 0; _partial.Clear(); }
        if (length == _position) return;

        fs.Seek(_position, SeekOrigin.Begin);
        var buffer = new byte[length - _position];
        var read = fs.Read(buffer, 0, buffer.Length);
        _position += read;
        _partial.AddRange(buffer.Take(read));

        var lastNewline = _partial.LastIndexOf((byte)'\n');
        if (lastNewline < 0) return;

        var complete = _partial.GetRange(0, lastNewline + 1).ToArray();
        _partial.RemoveRange(0, lastNewline + 1);
        foreach (var line in Encoding.UTF8.GetString(complete).Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.Length > 0) LineRead?.Invoke(trimmed);
        }
    }

    /// <summary>All lines currently in the file (shared read), for finding the latest instruction after a restart.</summary>
    public static IReadOnlyList<string> ReadAllLines(string path)
    {
        if (!File.Exists(path)) return Array.Empty<string>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _task?.Wait(1000);
        _cts.Dispose();
    }
}
