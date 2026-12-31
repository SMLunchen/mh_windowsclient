using System.Text.Json;
using MeshhessenClient.Services;
using NetTopologySuite.Geometries;
using NodeInfo = MeshhessenClient.Models.NodeInfo;

namespace MeshhessenClient.Tests;

/// <summary>
/// Precision circles on the map (an opt-in layer): the radius a precision stands for, which nodes get a
/// circle, that overlapping circles become one area, from which zoom a circle is drawn, and that the
/// vector map gets a radius only while the layer is on. The settings round trip is in SettingsServiceTests.
/// </summary>
public class MainFeaturesPrecisionCircleTests
{
    private static NodeInfo Node(uint id, double? lat, double? lon, int? bits) =>
        new() { NodeId = id, Latitude = lat, Longitude = lon, PositionPrecisionBits = bits };

    // ── radius ───────────────────────────────────────────────────────────────

    [Theory]                       // the table of the Android app (PositionPrecision.kt), in metres
    [InlineData(10, 23345.484932)]
    [InlineData(11, 11672.7369)]
    [InlineData(12, 5836.36288)]
    [InlineData(13, 2918.175876)]
    [InlineData(14, 1459.0823719999053)]
    [InlineData(15, 729.53562)]
    [InlineData(16, 364.7622)]
    [InlineData(17, 182.375556)]
    [InlineData(18, 91.182212)]
    [InlineData(19, 45.58554)]
    public void ThePrecisionGivesTheRadius_TheSameAsOnAndroid(int bits, double androidMeters)
    {
        double? radius = PrecisionCircles.RadiusMeters(bits);
        Assert.NotNull(radius);
        Assert.InRange(radius!.Value, androidMeters - 1.0, androidMeters + 1.0);
        // and the same number the client shows next to a channel's precision
        Assert.Equal(TriangulationService.PrecisionBitsToKm(bits) * 1000.0, radius.Value, 6);
    }

    [Theory]
    [InlineData(null)]             // unknown
    [InlineData(0)]                // no position
    [InlineData(32)]               // exact
    [InlineData(-1)]
    [InlineData(9)]                // no step a channel can be set to: the circle would cover a country
    [InlineData(20)]               // nor this: the circle would be the size of the pin
    [InlineData(33)]
    public void NoCircle_ForUnknownOffExactAndWhatNoChannelCanBeSetTo(int? bits) =>
        Assert.Null(PrecisionCircles.RadiusMeters(bits));

    // ── which nodes ──────────────────────────────────────────────────────────

    [Fact]
    public void WithTheLayerOff_ThereIsNoCircleAtAll()
    {
        var nodes = new[] { Node(1, 50.1, 8.6, 13), Node(2, 50.2, 8.7, 15) };
        Assert.Empty(PrecisionCircles.For(nodes, layerOn: false));
        Assert.Equal(2, PrecisionCircles.For(nodes, layerOn: true).Count);
    }

    [Fact]
    public void OneCirclePerSpot_OnlyForNodesWithABlurredPosition_AndNotForHiddenOnes()
    {
        var nodes = new[]
        {
            Node(1, 50.1, 8.6, 13),
            Node(2, 50.1, 8.6, 13),            // the same spot and precision: shares the circle, as it shares the pin
            Node(3, 50.1, 8.6, 15),            // the same spot, another precision: a circle of its own
            Node(4, 50.3, 8.9, 32),            // exact
            Node(5, 50.4, 9.0, null),          // precision unknown
            Node(6, null, null, 13),           // no position
            Node(7, 50.5, 9.1, 0),             // "no position" precision
            Node(8, 50.6, 9.2, 16),            // hidden by the filters
        };

        var circles = PrecisionCircles.For(nodes, layerOn: true, hidden: n => n.NodeId == 8);

        Assert.Equal(new[] { 13, 15 }, circles.Select(c => c.Bits));
        Assert.All(circles, c => Assert.Equal((50.1, 8.6), (c.Latitude, c.Longitude)));
        Assert.Equal(PrecisionCircles.RadiusMeters(13)!.Value, circles[0].RadiusMeters);
    }

    // ── readable: one area, and nothing a few pixels wide ────────────────────

    [Fact]
    public void OverlappingCirclesOfOnePrecision_BecomeOneArea_SoTheyDoNotAddUp()
    {
        // 13 bits: radius 2.9 km. Three nodes within two kilometres of each other, a fourth far away.
        var circles = PrecisionCircles.For(new[]
        {
            Node(1, 50.100, 8.600, 13), Node(2, 50.110, 8.610, 13), Node(3, 50.105, 8.620, 13),
            Node(4, 51.500, 10.000, 13),
            Node(5, 50.100, 8.600, 15),
        }, layerOn: true);

        var groups = PrecisionCircles.Groups(circles);

        Assert.Equal(new[] { 13, 15 }, groups.Select(g => g.Bits));
        var wide = groups[0];
        Assert.Equal(4, wide.Outlines.Count);                         // every circle keeps its thin outline
        Assert.Equal(2, wide.Fill.NumGeometries);                     // but the fill is two areas: the cluster and the lone one
        double single = new GeometryFactory().CreatePolygon(PrecisionCircles.Ring(circles[0])).Area;
        Assert.True(wide.Fill.Area < 4 * single * 0.75, "the overlap must be counted once");
        Assert.True(wide.Fill.Area > 2 * single);

        Assert.IsType<Polygon>(groups[1].Fill);
        Assert.Single(groups[1].Outlines);
    }

    [Fact]
    public void ACircleIsDrawnOnlyWhereItIsAtLeastAFewPixelsWide()
    {
        const double latitude = 50.0;
        double radius = PrecisionCircles.RadiusMeters(13)!.Value;
        double cos = Math.Cos(latitude * Math.PI / 180.0);

        // vector map: at the minimum zoom the circle is exactly MinPixels wide (512-pixel tiles)
        double zoom = PrecisionCircles.MinZoom(radius, latitude);
        double metresPerPixel = 40075016.686 * cos / (512.0 * Math.Pow(2, zoom));
        Assert.Equal(PrecisionCircles.MinPixels, 2 * radius / metresPerPixel, 3);

        // raster map: at the maximum resolution likewise (Mercator stretches a metre by 1/cos)
        double resolution = PrecisionCircles.MaxResolution(radius, latitude);
        Assert.Equal(PrecisionCircles.MinPixels, 2 * (radius / cos) / resolution, 6);

        // a small circle needs a closer look than a big one
        Assert.True(PrecisionCircles.MinZoom(PrecisionCircles.RadiusMeters(19)!.Value, latitude)
                    > PrecisionCircles.MinZoom(PrecisionCircles.RadiusMeters(10)!.Value, latitude) + 8);
        Assert.InRange(PrecisionCircles.MinZoom(1e9, latitude), 0, 22);          // never outside what the map knows
        Assert.InRange(PrecisionCircles.MinZoom(1e-9, latitude), 0, 22);

        var group = Assert.Single(PrecisionCircles.Groups(PrecisionCircles.For(new[] { Node(1, latitude, 8.6, 13) }, true)));
        Assert.Equal(zoom, group.MinZoom, 6);
        Assert.Equal(resolution, group.MaxResolution, 6);
    }

    [Fact]
    public void TheOutlineIsACircleOfThatRadiusAroundTheNode()
    {
        var circle = PrecisionCircles.For(new[] { Node(1, 50.0, 8.6, 15) }, true).Single();
        var ring = PrecisionCircles.Ring(circle);
        Assert.Equal(65, ring.Length);
        Assert.True(ring[0].Equals2D(ring[^1]));                                  // closed
        var (cx, cy) = Mapsui.Projections.SphericalMercator.FromLonLat(8.6, 50.0);
        double expected = circle.RadiusMeters / Math.Cos(50.0 * Math.PI / 180.0);
        Assert.All(ring, p => Assert.Equal(expected, Math.Sqrt(Math.Pow(p.X - cx, 2) + Math.Pow(p.Y - cy, 2)), 3));
    }

    // ── what the vector map is handed ────────────────────────────────────────

    [Fact]
    public void TheVectorMapGetsARadiusOnlyWhileTheLayerIsOn()
    {
        var nodes = new[] { Node(1, 50.1, 8.6, 13), Node(2, 50.2, 8.9, 16), Node(3, 50.3, 9.0, 32) };
        const string line = "rgba(84,110,122,0.55)", fill = "rgba(84,110,122,0.07)";

        string off = JsonSerializer.Serialize(PrecisionCircles.VectorPayload(nodes, layerOn: false, line, fill));
        using (var doc = JsonDocument.Parse(off))
            Assert.Equal(0, doc.RootElement.GetProperty("groups").GetArrayLength());
        Assert.DoesNotContain("radius", off);
        Assert.DoesNotContain("coordinates", off);

        string on = JsonSerializer.Serialize(PrecisionCircles.VectorPayload(nodes, layerOn: true, line, fill));
        using var payload = JsonDocument.Parse(on);
        var root = payload.RootElement;
        Assert.Equal(line, root.GetProperty("line").GetString());                 // the page has no colour of its own
        Assert.Equal(fill, root.GetProperty("fill").GetString());
        var groups = root.GetProperty("groups").EnumerateArray().ToList();
        Assert.Equal(new[] { 13, 16 }, groups.Select(g => g.GetProperty("bits").GetInt32()));
        Assert.Equal(2918.2, groups[0].GetProperty("radius").GetDouble(), 1);
        Assert.Equal(364.8, groups[1].GetProperty("radius").GetDouble(), 1);
        Assert.True(groups[1].GetProperty("minzoom").GetDouble() > groups[0].GetProperty("minzoom").GetDouble());

        // GeoJSON the page can hand to the map as it is: [lon, lat] around the node
        var area = groups[0].GetProperty("fill");
        Assert.Equal("Polygon", area.GetProperty("type").GetString());
        var first = area.GetProperty("coordinates")[0][0];
        Assert.InRange(first[0].GetDouble(), 8.5, 8.7);
        Assert.InRange(first[1].GetDouble(), 50.0, 50.2);
        var outlines = groups[0].GetProperty("outlines");
        Assert.Equal("MultiLineString", outlines.GetProperty("type").GetString());
        Assert.Equal(65, outlines.GetProperty("coordinates")[0].GetArrayLength());
    }

    [Fact]
    public void ThePageDrawsTheCirclesBelowLabelsAndPins_AndHoldsNoColourForThem()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        string page = File.ReadAllText(Path.Combine(dir!.FullName, "MeshhessenClient", "Resources", "VectorMap", "map.html"));

        int start = page.IndexOf("function setPrecisionCircles(", StringComparison.Ordinal);
        int end = page.IndexOf("// ── Generic line/point overlays", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        string code = page[start..end];

        Assert.Contains("firstSymbolLayerId()", code);                            // below the map's lettering
        Assert.Contains("minzoom: g.minzoom", code);                              // nothing a few pixels wide
        Assert.Contains("precisionData.fill", code);
        Assert.Contains("precisionData.line", code);
        Assert.DoesNotMatch("#[0-9a-fA-F]{3,8}\\b|rgba?\\(", code);               // the colours come with the data
        Assert.Contains("restorePrecisionCircles();", page);                      // survives a change of map style
    }
}
