namespace FlightCompanion.Sim;

public sealed record AircraftIdentity(
    string? SimTitle,
    string? AtcType,
    string? AtcModel,
    string? AtcId,
    string? AtcAirline,
    string? AtcFlightNumber,
    string? Category = null);

/// <summary>
/// Aviation sign convention: pitch nose-up positive, bank right-wing-down positive.
/// Headings and track in degrees, magnetic unless named True.
/// AbsoluteAltitudeFt is true altitude above mean sea level (simvar PLANE ALTITUDE).
/// FuelTotalGallons is total fuel on board in US gallons; AnyEngineRunning is true when any engine is combusting.
/// </summary>
public sealed record TelemetrySnapshot(
    DateTime TimestampUtc,
    AircraftIdentity Identity,
    double Latitude,
    double Longitude,
    double IndicatedAltitudeFt,
    double PressureAltitudeFt,
    double AglFt,
    double VerticalSpeedFpm,
    double KiasKnots,
    double KtasKnots,
    double GroundSpeedKnots,
    double PitchDeg,
    double BankDeg,
    double MagneticHeadingDeg,
    double TrueHeadingDeg,
    double GroundTrackMagneticDeg,
    double TurnRateDegPerSec,
    bool OnGround,
    double AbsoluteAltitudeFt = 0,
    double FuelTotalGallons = 0,
    bool AnyEngineRunning = false);
