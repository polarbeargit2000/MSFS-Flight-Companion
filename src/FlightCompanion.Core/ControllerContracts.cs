namespace FlightCompanion.Core;

public sealed record ControllerInfo(int Index, string Name, ushort VendorId, ushort ProductId, int ButtonCount);

/// <summary>Button is 1-based, matching the numbering in the Windows game controller panel.</summary>
public sealed record ButtonEvent(ControllerInfo Device, int Button, bool Pressed);

public sealed record PttBinding(ushort VendorId, ushort ProductId, string DeviceName, int Button);

public interface IButtonSource : IDisposable
{
    IReadOnlyList<ControllerInfo> Devices { get; }
    event Action<ButtonEvent>? ButtonChanged;
    event Action? DevicesChanged;
    void Start();
}
