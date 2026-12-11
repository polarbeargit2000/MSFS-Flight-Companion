using System.Runtime.InteropServices;
using FlightCompanion.Core;

namespace FlightCompanion.Sim;

// Field order must match the order of the members added in SimConnectReader.DefineAirport.
// Types follow the MSFS 2024 facility data tables (FLOAT64 = double, FLOAT32 = float, INT32 = int, UINT32 = uint).

[StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Ansi)]
internal struct FacAirport
{
    public double Latitude;
    public double Longitude;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8)] public string Icao;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct FacTaxiPoint
{
    public int Type;
    public int Orientation;
    public float BiasX;
    public float BiasZ;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct FacTaxiParking
{
    public float BiasX;
    public float BiasZ;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct FacTaxiPath
{
    public int Type;
    public float Width;
    public int RunwayNumber;
    public int RunwayDesignator;
    public int Start;
    public int End;
    public uint NameIndex;
}

[StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Ansi)]
internal struct FacTaxiName
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
}

/// <summary>Gathers the pieces of one airport request until the end-of-data message arrives.</summary>
internal sealed class AirportCollector(string requestedIcao)
{
    public string RequestedIcao { get; } = requestedIcao;
    public FacAirport? Airport;
    public readonly SortedDictionary<int, FacTaxiPoint> Points = new();
    public readonly SortedDictionary<int, FacTaxiParking> Parkings = new();
    public readonly SortedDictionary<int, FacTaxiPath> Paths = new();
    public readonly SortedDictionary<int, string> Names = new();

    public AirportRaw Build()
    {
        var a = Airport!.Value;
        var names = new List<string>();
        if (Names.Count > 0)
            for (var i = 0; i <= Names.Keys.Max(); i++) names.Add(Names.TryGetValue(i, out var n) ? n.Trim() : "");

        return new AirportRaw(
            string.IsNullOrWhiteSpace(a.Icao) ? RequestedIcao : a.Icao.Trim(),
            a.Latitude, a.Longitude,
            Points.Select(kv => new RawTaxiPoint(kv.Key, kv.Value.Type, kv.Value.Orientation, kv.Value.BiasX, kv.Value.BiasZ)).ToList(),
            Parkings.Select(kv => new RawTaxiParking(kv.Key, kv.Value.BiasX, kv.Value.BiasZ)).ToList(),
            Paths.Select(kv => new RawTaxiPath(kv.Key, kv.Value.Type, kv.Value.Width, kv.Value.RunwayNumber,
                kv.Value.RunwayDesignator, kv.Value.Start, kv.Value.End, (int)kv.Value.NameIndex)).ToList(),
            names);
    }
}
