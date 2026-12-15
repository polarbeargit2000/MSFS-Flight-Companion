using System.Runtime.InteropServices;

namespace FlightCompanion.Sim;

// Field order must match the AddToDataDefinition order in SimConnectReader.
[StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Ansi)]
internal struct SimData
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Title;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string AtcType;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string AtcModel;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string AtcId;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string AtcAirline;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string AtcFlightNumber;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Category;
    public double Latitude;
    public double Longitude;
    public double IndAlt;
    public double PressAlt;
    public double AbsAlt;
    public double Agl;
    public double Vs;
    public double Kias;
    public double Ktas;
    public double Gs;
    public double Pitch;
    public double Bank;
    public double MagHdg;
    public double TrueHdg;
    public double Track;
    public double TurnRate;
    public double OnGround;
    // Logbook: total fuel (US gallons) and combustion flag of engines 1 to 4 (0 for engines the aircraft does not have).
    public double FuelGal;
    public double Eng1;
    public double Eng2;
    public double Eng3;
    public double Eng4;
}
