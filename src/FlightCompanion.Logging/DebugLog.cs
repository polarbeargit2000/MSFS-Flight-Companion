namespace FlightCompanion.Logging;

/// <summary>
/// Plain-text debug log: one file per run, flushed on every line, safe to call from any thread.
/// LineWritten mirrors each line to the on-screen view. Logging never throws.
/// </summary>
public sealed class DebugLog : IDisposable
{
    public static DebugLog Instance { get; } = new();

    private readonly object _lock = new();
    private StreamWriter? _writer;

    public string? FilePath { get; private set; }
    public string? LogDirectory { get; private set; }
    public event Action<string>? LineWritten;

    public void Start(string directory, int keepFiles = 15)
    {
        lock (_lock)
        {
            if (_writer is not null) return;
            try
            {
                Directory.CreateDirectory(directory);
                LogDirectory = directory;
                foreach (var old in new DirectoryInfo(directory).GetFiles("debug-*.log")
                             .OrderByDescending(f => f.Name).Skip(Math.Max(0, keepFiles - 1)))
                {
                    try { old.Delete(); } catch (IOException) { }
                }
                FilePath = Path.Combine(directory, $"debug-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                _writer = new StreamWriter(new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                {
                    AutoFlush = true
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _writer = null;
            }
        }
        Write("app", "debug log started");
    }

    public void Write(string category, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} [{category}] {message.Replace("\r", " ").Replace("\n", " | ")}";
        lock (_lock)
        {
            try { _writer?.WriteLine(line); } catch (IOException) { }
        }
        try { LineWritten?.Invoke(line); } catch (Exception) { }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}
