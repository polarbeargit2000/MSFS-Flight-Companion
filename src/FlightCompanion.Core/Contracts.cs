namespace FlightCompanion.Core;

public enum CallsignSource { None, ManualOverride, SimBrief, MsfsAtcId }

public sealed record AircraftIdentity(
    string? SimTitle,
    string? AtcType,
    string? AtcModel,
    string? AtcId,
    string? AtcAirline,
    string? AtcFlightNumber,
    string? ResolvedCallsign,
    CallsignSource CallsignSource);

/// <summary>
/// Aviation sign convention: pitch nose-up positive, bank right-wing-down positive.
/// Headings and track in degrees, magnetic unless named True.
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
    bool OnGround);
