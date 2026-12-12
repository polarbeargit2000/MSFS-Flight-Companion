using System.Runtime.InteropServices;

namespace FlightCompanion.Sim;

/// <summary>Result of reading one simulator variable on demand. Ok is false when it could not be read.</summary>
public readonly record struct VariableReading(bool Ok, double Value, string? Error)
{
    public static VariableReading Success(double value) => new(true, value, null);
    public static VariableReading Fail(string error) => new(false, 0, error);
}

// One FLOAT64 per on-demand data definition (see SimConnectReader.ReadVariableAsync).
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct SingleValue
{
    public double Value;
}
