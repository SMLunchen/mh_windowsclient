using Mapsui.Projections;
using MeshhessenClient.Models;
using NetTopologySuite.Geometries;

namespace MeshhessenClient.Services;

/// <summary>
/// Precision circles of the map (an opt-in layer): a node that shares its position with reduced accuracy
/// sends <c>precision_bits</c>, and the circle shows the area it may really be in. Everything here is
/// plain computation; the main window draws the result on the raster map and hands it to the vector map.
/// Kept readable on purpose: one circle per spot, circles of one precision merged into one area (so
/// overlapping ones do not add up to an opaque blob), and nothing drawn for a circle that would be only
/// a few pixels wide at the current zoom.
/// </summary>
public static class PrecisionCircles
{
    /// <summary>The precisions a circle is drawn for: the steps the firmware offers for a channel
    /// (10 bits ≈ 23 km … 19 bits ≈ 46 m), the same range the Android app has radii for
    /// (PositionPrecision.kt). 0 is "no position", 32 is exact; anything else outside is no blur a user
    /// can set, and its circle would be the size of a country or of the pin.</summary>
    public const int MinBits = 10, MaxBits = 19;

    /// <summary>A circle narrower than this many pixels is not drawn.</summary>
    public const double MinPixels = 6;

    private const double EarthCircumference = 40075016.686;

    /// <summary>The radius of the area for a precision, in metres; null when no circle belongs to it
    /// (unknown, 0, 32, outside <see cref="MinBits"/>..<see cref="MaxBits"/>). The numbers are the ones the
    /// client shows elsewhere (<see cref="TriangulationService.PrecisionBitsToKm"/>) and agree with the
    /// Android table to the metre.</summary>
    public static double? RadiusMeters(int? precisionBits) =>
        precisionBits is >= MinBits and <= MaxBits
            ? TriangulationService.PrecisionBitsToKm(precisionBits.Value) * 1000.0
            : null;

    /// <summary>The MapLibre zoom from which a circle of this radius is at least
    /// <paramref name="minPixels"/> wide (512-pixel tiles).</summary>
    public static double MinZoom(double radiusMeters, double latitude, double minPixels = MinPixels)
    {
        double cos = Math.Max(0.01, Math.Cos(latitude * Math.PI / 180.0));
        // metres per pixel at zoom z: circumference · cos(lat) / (512 · 2^z); wanted: 2r / mpp ≥ minPixels
        double zoom = Math.Log2(minPixels * EarthCircumference * cos / (512.0 * 2.0 * radiusMeters));
        return Math.Clamp(zoom, 0, 22);
    }

    /// <summary>The raster map's resolution (Mercator units per pixel) up to which the circle is at least
    /// <paramref name="minPixels"/> wide.</summary>
    public static double MaxResolution(double radiusMeters, double latitude, double minPixels = MinPixels)
    {
        double cos = Math.Max(0.01, Math.Cos(latitude * Math.PI / 180.0));
        return 2.0 * (radiusMeters / cos) / minPixels;
    }

    public sealed record Circle(double Latitude, double Longitude, int Bits, double RadiusMeters);

    /// <summary>
    /// The circles to draw: none while the layer is off; otherwise one per spot and precision for the
    /// nodes that have a position and a reduced precision. Nodes on the same spot share their circle, as
    /// they share their pin. <paramref name="hidden"/> leaves a node out (one the node filters hide).
    /// </summary>
    public static List<Circle> For(IEnumerable<NodeInfo> nodes, bool layerOn, Func<NodeInfo, bool>? hidden = null)
    {
        var circles = new List<Circle>();
        if (!layerOn) return circles;
        var seen = new HashSet<(NodeStacks.Place, int)>();
        foreach (var node in nodes)
        {
            if (!node.Latitude.HasValue || !node.Longitude.HasValue) continue;
            if (RadiusMeters(node.PositionPrecisionBits) is not { } radius) continue;
            if (hidden?.Invoke(node) == true) continue;
            int bits = node.PositionPrecisionBits!.Value;
            if (!seen.Add((NodeStacks.PlaceOf(node.Latitude.Value, node.Longitude.Value), bits))) continue;
            circles.Add(new Circle(node.Latitude.Value, node.Longitude.Value, bits, radius));
        }
        return circles;
    }

    /// <summary>The outline of a circle in Mercator coordinates, closed (first point = last point).
    /// Mercator stretches a metre by 1/cos(latitude).</summary>
    public static Coordinate[] Ring(Circle circle, int segments = 64)
    {
        double radius = circle.RadiusMeters / Math.Max(0.01, Math.Cos(circle.Latitude * Math.PI / 180.0));
        var (cx, cy) = SphericalMercator.FromLonLat(circle.Longitude, circle.Latitude);
        var ring = new Coordinate[segments + 1];
        for (int i = 0; i < segments; i++)
        {
            double angle = i * 2 * Math.PI / segments;
            ring[i] = new Coordinate(cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle));
        }
        ring[segments] = ring[0].Copy();
        return ring;
    }

    /// <summary>The circles of one precision.</summary>
    /// <param name="Fill">Their merged area (Mercator): one surface, however many circles overlap.</param>
    /// <param name="Outlines">The outline of every circle (Mercator).</param>
    /// <param name="MinZoom">Vector map: drawn from this zoom on.</param>
    /// <param name="MaxResolution">Raster map: drawn up to this resolution.</param>
    public sealed record Group(int Bits, double RadiusMeters, Geometry Fill, List<LineString> Outlines,
        double MinZoom, double MaxResolution);

    /// <summary>Circles grouped by precision, each group with its merged fill and its limits of visibility.</summary>
    public static List<Group> Groups(IReadOnlyList<Circle> circles)
    {
        var factory = new GeometryFactory();
        var groups = new List<Group>();
        foreach (var same in circles.GroupBy(c => c.Bits).OrderBy(g => g.Key))
        {
            var rings = same.Select(c => Ring(c)).ToList();
            var polygons = rings.Select(r => (Geometry)factory.CreatePolygon(r)).ToList();
            Geometry fill = polygons.Count == 1
                ? polygons[0]
                : NetTopologySuite.Operation.Union.UnaryUnionOp.Union(polygons);
            double latitude = same.Average(c => c.Latitude);
            double radius = same.First().RadiusMeters;
            groups.Add(new Group(same.Key, radius, fill, rings.Select(r => factory.CreateLineString(r)).ToList(),
                MinZoom(radius, latitude), MaxResolution(radius, latitude)));
        }
        return groups;
    }

    // ── what the vector map gets ─────────────────────────────────────────────

    private static double[] LonLat(Coordinate c)
    {
        var (lon, lat) = SphericalMercator.ToLonLat(c.X, c.Y);
        return new[] { Math.Round(lon, 6), Math.Round(lat, 6) };
    }

    private static double[][][] PolygonCoordinates(Polygon polygon) =>
        new[] { polygon.ExteriorRing }.Concat(polygon.InteriorRings)
            .Select(ring => ring.Coordinates.Select(LonLat).ToArray()).ToArray();

    private static object GeoJson(Geometry geometry) => geometry switch
    {
        Polygon polygon => new { type = "Polygon", coordinates = (object)PolygonCoordinates(polygon) },
        _ => new
        {
            type = "MultiPolygon",
            coordinates = (object)Enumerable.Range(0, geometry.NumGeometries)
                .Select(i => geometry.GetGeometryN(i)).OfType<Polygon>().Select(PolygonCoordinates).ToArray(),
        },
    };

    /// <summary>
    /// The data for <c>setPrecisionCircles</c> of the vector map page: the two colours (the page holds
    /// none of its own for this) and, per precision, the radius in metres, the zoom from which it is
    /// drawn, the merged area and the outlines as GeoJSON. With the layer off there are no groups, and so
    /// no radius: the page then removes what it has drawn.
    /// </summary>
    public static object VectorPayload(IEnumerable<NodeInfo> nodes, bool layerOn, string lineCss, string fillCss,
        Func<NodeInfo, bool>? hidden = null) =>
        VectorPayload(Groups(For(nodes, layerOn, hidden)), lineCss, fillCss);

    public static object VectorPayload(IReadOnlyList<Group> groups, string lineCss, string fillCss) => new
    {
        line = lineCss,
        fill = fillCss,
        groups = groups.Select(g => new
        {
            bits = g.Bits,
            radius = Math.Round(g.RadiusMeters, 1),
            minzoom = Math.Round(g.MinZoom, 2),
            fill = GeoJson(g.Fill),
            outlines = new
            {
                type = "MultiLineString",
                coordinates = g.Outlines.Select(o => o.Coordinates.Select(LonLat).ToArray()).ToArray(),
            },
        }).ToArray(),
    };
}
