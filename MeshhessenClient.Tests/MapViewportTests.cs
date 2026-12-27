using MeshhessenClient.Models;
using Xunit;

namespace MeshhessenClient.Tests;

public class MapViewportTests
{
    private static MapViewport View(double lat = 50.1, double lon = 8.7, double zoom = 9, double w = 800, double h = 600)
    {
        var v = new MapViewport();
        v.Resize(w, h);
        v.SetCenter(lat, lon, zoom);
        return v;
    }

    [Fact]
    public void TheCentreIsInTheMiddle_AndScreenAndGeoRoundTrip()
    {
        var v = View();
        var (x, y) = v.ToScreen(50.1, 8.7);
        Assert.Equal(400, x, 6);
        Assert.Equal(300, y, 6);
        var (lat, lon) = v.ToGeo(123, 456);
        var (bx, by) = v.ToScreen(lat, lon);
        Assert.Equal(123, bx, 6);
        Assert.Equal(456, by, 6);
        Assert.True(v.ToScreen(50.5, 8.7).Y < 300);                   // north is up
        Assert.True(v.ToScreen(50.1, 9.0).X > 400);                   // east is right
    }

    [Fact]
    public void Panning_MovesTheMapWithThePointer()
    {
        var v = View();
        var (lat, lon) = v.ToGeo(400, 300);
        v.Pan(50, -20);                                               // drag right and up
        var (x, y) = v.ToScreen(lat, lon);
        Assert.Equal(450, x, 6);
        Assert.Equal(280, y, 6);
    }

    [Fact]
    public void Zooming_KeepsThePointUnderThePointer()
    {
        var v = View();
        var (lat, lon) = v.ToGeo(600, 150);
        v.ZoomAt(600, 150, 11.5);
        var (x, y) = v.ToScreen(lat, lon);
        Assert.Equal(600, x, 5);
        Assert.Equal(150, y, 5);
        Assert.Equal(11.5, v.Zoom);
        v.ZoomAt(0, 0, 99);
        Assert.Equal(MapViewport.MaxZoom, v.Zoom);
    }

    [Fact]
    public void Fit_ShowsEveryPointInsideTheMargin()
    {
        var v = View(0, 0, 3);
        var pts = new[] { (49.9, 8.2), (50.6, 9.4), (50.2, 8.6), (51.3, 9.5) };
        v.Fit(pts, margin: 40);
        foreach (var (lat, lon) in pts)
        {
            var (x, y) = v.ToScreen(lat, lon);
            Assert.InRange(x, 39.9, 760.1);
            Assert.InRange(y, 39.9, 560.1);
        }
        Assert.True(v.Zoom > 7);                                      // and not from far away
        v.Fit(Array.Empty<(double, double)>());                       // nothing to fit: nothing changes
        Assert.True(v.Zoom > 7);
    }

    [Fact]
    public void TheTileRangeCoversTheViewAndTheTilesLieWhereTheMapIs()
    {
        var v = View(zoom: 9.6);
        int z = v.TileZoom();
        Assert.Equal(9, z);
        var (x0, x1, y0, y1) = v.TileRange(z);
        var (rx, ry, size) = v.TileRect(x0, y0, z);
        Assert.True(rx <= 0 && ry <= 0);                              // the first tile starts at or before the corner
        var (lx, ly, _) = v.TileRect(x1, y1, z);
        Assert.True(lx + size >= 800 && ly + size >= 600);            // the last one ends at or after the opposite corner
        Assert.InRange(size, 256, 512);                               // enlarged, never shrunk
        // The tile that contains the centre contains the centre pixel.
        var (wx, wy) = MapViewport.World(50.1, 8.7, z);
        var (cx, cy, _) = v.TileRect((int)(wx / 256), (int)(wy / 256), z);
        Assert.True(cx <= 400 && cx + size >= 400 && cy <= 300 && cy + size >= 300);
    }
}
