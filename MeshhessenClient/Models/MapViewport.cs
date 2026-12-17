namespace MeshhessenClient.Models;

/// <summary>
/// A pannable, zoomable Web-Mercator view: converts between geographic points and screen pixels and says
/// which raster tiles cover the view. World pixels at the fractional <see cref="Zoom"/> are the common
/// frame, 256 px per tile. Pure maths, unit-tested; drawing lives in the control that uses it.
/// </summary>
public sealed class MapViewport
{
    public const int TileSize = 256;
    public const double MinZoom = 3, MaxZoom = 16;

    public double CenterLat { get; private set; } = 50.6;
    public double CenterLon { get; private set; } = 9.0;
    public double Zoom { get; private set; } = 8;
    public double Width { get; private set; } = 800;
    public double Height { get; private set; } = 600;

    public void Resize(double width, double height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
    }

    public void SetCenter(double lat, double lon, double? zoom = null)
    {
        CenterLat = Math.Clamp(lat, -85, 85);
        CenterLon = Math.Clamp(lon, -180, 180);
        if (zoom.HasValue) Zoom = Math.Clamp(zoom.Value, MinZoom, MaxZoom);
    }

    /// <summary>World pixel of a geographic point at a (fractional) zoom.</summary>
    public static (double X, double Y) World(double lat, double lon, double zoom)
    {
        double size = TileSize * Math.Pow(2, zoom);
        lat = Math.Clamp(lat, -85.05112878, 85.05112878);
        double x = (lon + 180.0) / 360.0 * size;
        double s = Math.Sin(lat * Math.PI / 180.0);
        double y = (0.5 - Math.Log((1 + s) / (1 - s)) / (4 * Math.PI)) * size;
        return (x, y);
    }

    public static (double Lat, double Lon) Geo(double worldX, double worldY, double zoom)
    {
        double size = TileSize * Math.Pow(2, zoom);
        double lon = worldX / size * 360.0 - 180.0;
        double n = Math.PI - 2.0 * Math.PI * worldY / size;
        double lat = 180.0 / Math.PI * Math.Atan(Math.Sinh(n));
        return (lat, lon);
    }

    public (double X, double Y) ToScreen(double lat, double lon)
    {
        var (cx, cy) = World(CenterLat, CenterLon, Zoom);
        var (x, y) = World(lat, lon, Zoom);
        return (x - cx + Width / 2, y - cy + Height / 2);
    }

    public (double Lat, double Lon) ToGeo(double screenX, double screenY)
    {
        var (cx, cy) = World(CenterLat, CenterLon, Zoom);
        return Geo(cx + screenX - Width / 2, cy + screenY - Height / 2, Zoom);
    }

    /// <summary>Moves the view by screen pixels (dragging the map by dx, dy).</summary>
    public void Pan(double dx, double dy)
    {
        var (cx, cy) = World(CenterLat, CenterLon, Zoom);
        var (lat, lon) = Geo(cx - dx, cy - dy, Zoom);
        SetCenter(lat, lon);
    }

    /// <summary>Changes the zoom and keeps the geographic point under the given screen pixel where it is.</summary>
    public void ZoomAt(double screenX, double screenY, double newZoom)
    {
        newZoom = Math.Clamp(newZoom, MinZoom, MaxZoom);
        var (lat, lon) = ToGeo(screenX, screenY);
        Zoom = newZoom;
        var (px, py) = World(lat, lon, Zoom);
        var (clat, clon) = Geo(px - (screenX - Width / 2), py - (screenY - Height / 2), Zoom);
        SetCenter(clat, clon);
    }

    /// <summary>Centres and zooms so that all points are inside the view with a margin in pixels.</summary>
    public void Fit(IEnumerable<(double Lat, double Lon)> points, double margin = 40)
    {
        var list = points.ToList();
        if (list.Count == 0) return;
        double minLat = list.Min(p => p.Lat), maxLat = list.Max(p => p.Lat);
        double minLon = list.Min(p => p.Lon), maxLon = list.Max(p => p.Lon);
        double zoom = MaxZoom;
        for (; zoom > MinZoom; zoom -= 0.25)
        {
            var (x0, y0) = World(maxLat, minLon, zoom);
            var (x1, y1) = World(minLat, maxLon, zoom);
            if (x1 - x0 <= Width - 2 * margin && y1 - y0 <= Height - 2 * margin) break;
        }
        var (wx0, wy0) = World(maxLat, minLon, zoom);
        var (wx1, wy1) = World(minLat, maxLon, zoom);
        var (lat, lon) = Geo((wx0 + wx1) / 2, (wy0 + wy1) / 2, zoom);
        SetCenter(lat, lon, list.Count == 1 ? Math.Min(zoom, 11) : zoom);
    }

    /// <summary>Integer zoom of the tiles to draw: the one below the view zoom, so tiles are enlarged by
    /// less than a factor of two and never shrunk into mush.</summary>
    public int TileZoom(int minZoom = 3, int maxZoom = 16) => Math.Clamp((int)Math.Floor(Zoom + 0.0001), minZoom, maxZoom);

    /// <summary>Inclusive OSM tile range covering the view at <paramref name="z"/>.</summary>
    public (int X0, int X1, int Y0, int Y1) TileRange(int z)
    {
        double f = Math.Pow(2, z - Zoom);                 // world px at z per world px at Zoom
        var (cx, cy) = World(CenterLat, CenterLon, Zoom);
        int max = (1 << z) - 1;
        int x0 = (int)Math.Floor((cx - Width / 2) * f / TileSize), x1 = (int)Math.Floor((cx + Width / 2) * f / TileSize);
        int y0 = (int)Math.Floor((cy - Height / 2) * f / TileSize), y1 = (int)Math.Floor((cy + Height / 2) * f / TileSize);
        return (Math.Clamp(x0, 0, max), Math.Clamp(x1, 0, max), Math.Clamp(y0, 0, max), Math.Clamp(y1, 0, max));
    }

    /// <summary>Screen position and drawn size of an OSM tile.</summary>
    public (double X, double Y, double Size) TileRect(int tileX, int tileY, int z)
    {
        double f = Math.Pow(2, Zoom - z);                 // enlargement of a tile pixel
        var (cx, cy) = World(CenterLat, CenterLon, Zoom);
        return (tileX * TileSize * f - cx + Width / 2, tileY * TileSize * f - cy + Height / 2, TileSize * f);
    }
}
