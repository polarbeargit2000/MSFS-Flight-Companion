namespace FlightCompanion.Core;

/// <summary>Values of TAXI_PATH.TYPE in the SimConnect Facilities API.</summary>
public enum TaxiPathType { None = 0, Taxi = 1, Runway = 2, Parking = 3, Path = 4, Closed = 5, Vehicle = 6, Road = 7, PaintedLine = 8 }

/// <summary>A taxi point, in metres east and north of the airport reference point.</summary>
public sealed record TaxiNode(int Index, double EastM, double NorthM);

public sealed record TaxiSegment(int Id, int StartNode, int EndNode, string Name, TaxiPathType Type, double WidthM);

/// <summary>The taxi graph of one airport. Closed, vehicle, road and painted-line paths are left out.</summary>
public sealed class TaxiNetwork
{
    private readonly Dictionary<int, TaxiNode> _nodes;
    private readonly Dictionary<int, List<TaxiSegment>> _byNode = new();
    private readonly List<TaxiSegment> _segments = new();

    public string Icao { get; }
    public double RefLat { get; }
    public double RefLon { get; }
    public IReadOnlyList<TaxiSegment> Segments => _segments;

    public static bool IsNavigable(TaxiPathType t) =>
        t is TaxiPathType.Taxi or TaxiPathType.Runway or TaxiPathType.Parking or TaxiPathType.Path;

    public TaxiNetwork(string icao, double refLat, double refLon, IEnumerable<TaxiNode> nodes, IEnumerable<TaxiSegment> segments)
    {
        Icao = icao;
        RefLat = refLat;
        RefLon = refLon;
        _nodes = nodes.ToDictionary(n => n.Index);
        foreach (var s in segments)
        {
            if (!IsNavigable(s.Type) || !_nodes.ContainsKey(s.StartNode) || !_nodes.ContainsKey(s.EndNode)) continue;
            _segments.Add(s);
            foreach (var n in new[] { s.StartNode, s.EndNode })
            {
                if (!_byNode.TryGetValue(n, out var list)) _byNode[n] = list = new List<TaxiSegment>();
                list.Add(s);
            }
        }
    }

    public TaxiNode Node(int index) => _nodes[index];
    public IReadOnlyList<TaxiSegment> At(int node) => _byNode.TryGetValue(node, out var l) ? l : Array.Empty<TaxiSegment>();

    public double Length(TaxiSegment s)
    {
        var a = Node(s.StartNode); var b = Node(s.EndNode);
        return Math.Sqrt((b.EastM - a.EastM) * (b.EastM - a.EastM) + (b.NorthM - a.NorthM) * (b.NorthM - a.NorthM));
    }

    /// <summary>Bearing from the start node to the end node.</summary>
    public double Bearing(TaxiSegment s)
    {
        var a = Node(s.StartNode); var b = Node(s.EndNode);
        return Geo.BearingDeg(b.EastM - a.EastM, b.NorthM - a.NorthM);
    }

    /// <summary>Bearing leaving a node along a segment (towards its other end).</summary>
    public double BearingFrom(TaxiSegment s, int node) =>
        node == s.StartNode ? Bearing(s) : HeadingMath.Normalize(Bearing(s) + 180);

    /// <summary>Distance in metres from a local point to the nearest path; double.MaxValue when the network is empty.</summary>
    public double DistanceToNearest(double east, double north)
    {
        var best = double.MaxValue;
        foreach (var s in _segments)
        {
            var a = Node(s.StartNode); var b = Node(s.EndNode);
            var dx = b.EastM - a.EastM; var dy = b.NorthM - a.NorthM;
            var len2 = dx * dx + dy * dy;
            var t = len2 < 1e-9 ? 0 : Math.Clamp(((east - a.EastM) * dx + (north - a.NorthM) * dy) / len2, 0, 1);
            var px = a.EastM + t * dx; var py = a.NorthM + t * dy;
            var d = Math.Sqrt((east - px) * (east - px) + (north - py) * (north - py));
            if (d < best) best = d;
        }
        return best;
    }
}
