using System.Text.Json;

namespace FlightCompanion.Core;

/// <summary>
/// Hold-to-talk logic: Learn mode binds the next button pressed on any controller; bound buttons raise
/// Pressed (first button down) and Released (last button up). Bindings persist to a JSON file when a path is given.
/// Events fire on the source's thread; the UI must marshal.
/// </summary>
public sealed class PttController : IDisposable
{
    private readonly IButtonSource _source;
    private readonly string? _path;
    private readonly object _lock = new();
    private readonly List<PttBinding> _bindings = new();
    private readonly HashSet<PttBinding> _held = new();
    private bool _learning;

    public event Action? Pressed;
    public event Action? Released;
    public event Action? StateChanged;
    public event Action<ButtonEvent>? ButtonSeen;

    public PttController(IButtonSource source, string? bindingsPath = null)
    {
        _source = source;
        _path = bindingsPath;
        Load();
        _source.ButtonChanged += OnButton;
        _source.DevicesChanged += () => StateChanged?.Invoke();
    }

    public void Start() => _source.Start();
    public IReadOnlyList<ControllerInfo> Devices => _source.Devices;
    public IReadOnlyList<PttBinding> Bindings { get { lock (_lock) return _bindings.ToList(); } }
    public bool IsLearning { get { lock (_lock) return _learning; } }
    public bool IsHeld { get { lock (_lock) return _held.Count > 0; } }

    public void BeginLearn() { lock (_lock) _learning = true; StateChanged?.Invoke(); }
    public void CancelLearn() { lock (_lock) _learning = false; StateChanged?.Invoke(); }

    public void ClearBindings()
    {
        bool wasHeld;
        lock (_lock) { _bindings.Clear(); wasHeld = _held.Count > 0; _held.Clear(); _learning = false; }
        Save();
        if (wasHeld) Released?.Invoke();
        StateChanged?.Invoke();
    }

    private static bool Same(PttBinding a, PttBinding b) =>
        a.VendorId == b.VendorId && a.ProductId == b.ProductId && a.Button == b.Button;

    private void OnButton(ButtonEvent e)
    {
        ButtonSeen?.Invoke(e);
        bool pressed = false, released = false, changed = false, learned = false;
        lock (_lock)
        {
            var b = new PttBinding(e.Device.VendorId, e.Device.ProductId, e.Device.Name, e.Button);
            if (_learning && e.Pressed)
            {
                if (!_bindings.Any(x => Same(x, b))) _bindings.Add(b);
                _learning = false;
                changed = learned = true;
            }
            else
            {
                var match = _bindings.FirstOrDefault(x => Same(x, b));
                if (match is not null)
                {
                    if (e.Pressed) { if (_held.Add(match) && _held.Count == 1) pressed = true; }
                    else if (_held.Remove(match) && _held.Count == 0) released = true;
                    changed = true;
                }
            }
        }
        if (learned) Save();
        if (pressed) Pressed?.Invoke();
        if (released) Released?.Invoke();
        if (changed) StateChanged?.Invoke();
    }

    private void Load()
    {
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            var list = JsonSerializer.Deserialize<List<PttBinding>>(File.ReadAllText(_path));
            if (list is not null) _bindings.AddRange(list);
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            List<PttBinding> copy;
            lock (_lock) copy = _bindings.ToList();
            File.WriteAllText(_path, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (IOException) { }
    }

    public void Dispose() => _source.Dispose();
}
