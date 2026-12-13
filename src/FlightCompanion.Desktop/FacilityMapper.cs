using FlightCompanion.Sim;
using FlightCompanion.Taxiways;

namespace FlightCompanion.Desktop;

/// <summary>Copies the simulator module's airport facility data into the Taxiways module's inputs. The two modules do not reference each other.</summary>
internal static class FacilityMapper
{
    public static AirportLayout ToLayout(AirportFacility f) => AirportLayout.Create(
        f.Icao, f.Latitude, f.Longitude,
        f.Runways.Select(r => new RunwayInput(r.Latitude, r.Longitude, r.HeadingTrueDeg, r.LengthMeters, r.WidthMeters,
            r.PrimaryNumber, r.PrimaryDesignator, r.SecondaryNumber, r.SecondaryDesignator)),
        f.Points.Select(p => new TaxiPointInput(p.BiasXMeters, p.BiasZMeters)).ToList(),
        f.Paths.Select(p => new TaxiPathInput(p.WidthMeters, p.RunwayNumber, p.StartIndex, p.EndIndex, p.NameIndex)),
        f.Names);
}
