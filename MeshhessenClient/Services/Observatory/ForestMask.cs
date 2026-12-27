using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MeshhessenClient.Services.Observatory;

/// <summary>
/// Reads where forest is from a vector tile of the base map (OpenMapTiles schema: layer
/// <c>landcover</c>, class <c>wood</c>) and turns it into a small raster. The wire format of a Mapbox
/// Vector Tile is read by hand: three nested messages and a list of drawing commands, no library needed.
/// A tile comes from a server, so nothing in it is trusted: every length is checked against the data.
/// </summary>
public static class VectorTileWood
{
    public const int RasterSize = 256;

    /// <summary>The forest of one tile as <paramref name="size"/> × <paramref name="size"/> cells, row by row
    /// from the north-west; true = forest. Null when the bytes are not a readable tile.</summary>
    public static bool[]? Rasterize(byte[] tile, int size = RasterSize)
    {
        try
        {
            if (tile.Length >= 2 && tile[0] == 0x1F && tile[1] == 0x8B)
            {
                using var gz = new GZipStream(new MemoryStream(tile), CompressionMode.Decompress);
                using var plain = new MemoryStream();
                gz.CopyTo(plain);
                tile = plain.ToArray();
            }
            var mask = new bool[size * size];
            foreach (var (field, wire, start, length, _) in Fields(tile, 0, tile.Length))
                if (field == 3 && wire == 2) Layer(tile, start, length, mask, size);
            return mask;
        }
        catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>One polygon feature of a tile: its layer, the coordinate range of the layer, its attributes
    /// (text, number as double, or truth value) and its rings.</summary>
    internal sealed record TilePolygon(string Layer, int Extent, Dictionary<string, object?> Props, List<List<(int X, int Y)>> Rings);

    /// <summary>Every polygon feature of the named layers. Null when the bytes are not a readable tile.</summary>
    internal static List<TilePolygon>? Polygons(byte[] tile, params string[] layers)
    {
        try
        {
            if (tile.Length >= 2 && tile[0] == 0x1F && tile[1] == 0x8B)
            {
                using var gz = new GZipStream(new MemoryStream(tile), CompressionMode.Decompress);
                using var plain = new MemoryStream();
                gz.CopyTo(plain);
                tile = plain.ToArray();
            }
            var list = new List<TilePolygon>();
            foreach (var (field, wire, start, length, _) in Fields(tile, 0, tile.Length))
                if (field == 3 && wire == 2) ReadLayer(tile, start, length, layers, list);
            return list;
        }
        catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static object? Value(byte[] b, int start, int length)
    {
        foreach (var f in Fields(b, start, length))
        {
            if (f.Field == 1 && f.Wire == 2) return Encoding.UTF8.GetString(b, f.Start, f.Length);
            if (f.Field == 2 && f.Wire == 5) return (double)BitConverter.ToSingle(b, f.Start);
            if (f.Field == 3 && f.Wire == 1) return BitConverter.ToDouble(b, f.Start);
            if (f.Field == 4 && f.Wire == 0) return (double)(long)f.Value;
            if (f.Field == 5 && f.Wire == 0) return (double)f.Value;
            if (f.Field == 6 && f.Wire == 0) return (double)((long)(f.Value >> 1) ^ -(long)(f.Value & 1));
            if (f.Field == 7 && f.Wire == 0) return f.Value != 0;
        }
        return null;
    }

    private static void ReadLayer(byte[] b, int start, int length, string[] layers, List<TilePolygon> list)
    {
        string name = string.Empty;
        int extent = 4096;
        var keys = new List<string>();
        var values = new List<(int Start, int Length)>();
        var features = new List<(int Start, int Length)>();
        foreach (var (field, wire, s, l, v) in Fields(b, start, length))
        {
            if (field == 1 && wire == 2) name = Encoding.UTF8.GetString(b, s, l);
            else if (field == 2 && wire == 2) features.Add((s, l));
            else if (field == 3 && wire == 2) keys.Add(Encoding.UTF8.GetString(b, s, l));
            else if (field == 4 && wire == 2) values.Add((s, l));
            else if (field == 5 && wire == 0) extent = (int)Math.Clamp(v, 1, 1 << 20);
        }
        if (Array.IndexOf(layers, name) < 0) return;
        var decoded = new object?[values.Count];
        var known = new bool[values.Count];
        foreach (var (fs, fl) in features)
        {
            bool polygon = false;
            (int Start, int Length) geometry = (0, 0), tags = (0, 0);
            foreach (var (field, wire, s, l, v) in Fields(b, fs, fl))
            {
                if (field == 2 && wire == 2) tags = (s, l);
                else if (field == 3 && wire == 0) polygon = v == 3;
                else if (field == 4 && wire == 2) geometry = (s, l);
            }
            if (!polygon || geometry.Length == 0) continue;
            var props = new Dictionary<string, object?>();
            int i = tags.Start, end = tags.Start + tags.Length;
            while (i < end)
            {
                ulong k = Varint(b, ref i, end);
                if (i >= end) break;
                ulong val = Varint(b, ref i, end);
                if (k >= (ulong)keys.Count || val >= (ulong)values.Count) continue;
                if (!known[(int)val]) { decoded[(int)val] = Value(b, values[(int)val].Start, values[(int)val].Length); known[(int)val] = true; }
                props[keys[(int)k]] = decoded[(int)val];
            }
            list.Add(new TilePolygon(name, extent, props, Rings(b, geometry.Start, geometry.Length)));
        }
    }

    private static ulong Varint(byte[] b, ref int i, int end)
    {
        ulong r = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (i >= end) throw new InvalidDataException("varint runs past the end");
            byte x = b[i++];
            r |= (ulong)(x & 0x7F) << shift;
            if (x < 0x80) return r;
        }
        throw new InvalidDataException("varint too long");
    }

    /// <summary>The fields of one message: number, wire type, and for a length-delimited field where its
    /// bytes lie, for a varint its value.</summary>
    private static IEnumerable<(int Field, int Wire, int Start, int Length, ulong Value)> Fields(byte[] b, int start, int length)
    {
        int i = start, end = start + length;
        while (i < end)
        {
            ulong key = Varint(b, ref i, end);
            int field = (int)(key >> 3), wire = (int)(key & 7);
            switch (wire)
            {
                case 0: yield return (field, wire, 0, 0, Varint(b, ref i, end)); break;
                case 2:
                    ulong len = Varint(b, ref i, end);
                    if (len > (ulong)(end - i)) throw new InvalidDataException("field runs past the end");
                    yield return (field, wire, i, (int)len, 0);
                    i += (int)len;
                    break;
                case 5: if (end - i < 4) throw new InvalidDataException("fixed32"); yield return (field, wire, i, 4, 0); i += 4; break;
                case 1: if (end - i < 8) throw new InvalidDataException("fixed64"); yield return (field, wire, i, 8, 0); i += 8; break;
                default: throw new InvalidDataException("wire type " + wire);
            }
        }
    }

    private static void Layer(byte[] b, int start, int length, bool[] mask, int size)
    {
        string name = string.Empty;
        int extent = 4096;
        var keys = new List<string>();
        var values = new List<string?>();
        var features = new List<(int Start, int Length)>();
        foreach (var (field, wire, s, l, v) in Fields(b, start, length))
        {
            if (field == 1 && wire == 2) name = Encoding.UTF8.GetString(b, s, l);
            else if (field == 2 && wire == 2) features.Add((s, l));
            else if (field == 3 && wire == 2) keys.Add(Encoding.UTF8.GetString(b, s, l));
            else if (field == 4 && wire == 2) values.Add(Fields(b, s, l).Where(f => f.Field == 1 && f.Wire == 2).Select(f => Encoding.UTF8.GetString(b, f.Start, f.Length)).FirstOrDefault());
            else if (field == 5 && wire == 0) extent = (int)Math.Clamp(v, 1, 1 << 20);
        }
        if (name != "landcover") return;
        int classKey = keys.IndexOf("class");
        if (classKey < 0) return;
        foreach (var (fs, fl) in features)
        {
            bool wood = false, polygon = false;
            (int Start, int Length) geometry = (0, 0);
            foreach (var (field, wire, s, l, v) in Fields(b, fs, fl))
            {
                if (field == 2 && wire == 2)
                {
                    int i = s, end = s + l;
                    while (i < end)
                    {
                        ulong k = Varint(b, ref i, end);
                        if (i >= end) break;
                        ulong val = Varint(b, ref i, end);
                        if ((int)k == classKey && val < (ulong)values.Count && values[(int)val] == "wood") wood = true;
                    }
                }
                else if (field == 3 && wire == 0) polygon = v == 3;
                else if (field == 4 && wire == 2) geometry = (s, l);
            }
            if (wood && polygon && geometry.Length > 0) Fill(Rings(b, geometry.Start, geometry.Length), extent, mask, size);
        }
    }

    private static List<List<(int X, int Y)>> Rings(byte[] b, int start, int length)
    {
        var rings = new List<List<(int, int)>>();
        List<(int, int)>? current = null;
        int i = start, end = start + length, x = 0, y = 0;
        static int Zig(ulong v) => (int)((long)(v >> 1) ^ -(long)(v & 1));
        while (i < end)
        {
            ulong head = Varint(b, ref i, end);
            int command = (int)(head & 7);
            ulong count = head >> 3;
            if (command is 1 or 2)
            {
                if (count > (ulong)(end - i)) throw new InvalidDataException("geometry runs past the end");
                for (ulong k = 0; k < count; k++)
                {
                    x += Zig(Varint(b, ref i, end));
                    y += Zig(Varint(b, ref i, end));
                    if (command == 1) { current = new List<(int, int)> { (x, y) }; rings.Add(current); }
                    else current?.Add((x, y));
                }
            }
            else if (command == 7) current = null;
            else throw new InvalidDataException("geometry command " + command);
        }
        return rings;
    }

    private static void Fill(List<List<(int X, int Y)>> rings, int extent, bool[] mask, int size) => Fill(rings, extent, size, k => mask[k] = true);

    /// <summary>Even-odd scanline fill of one polygon feature: its inner rings are holes. <paramref name="set"/>
    /// is called with the index of every covered cell.</summary>
    internal static void Fill(List<List<(int X, int Y)>> rings, int extent, int size, Action<int> set)
    {
        var crossings = new List<double>();
        double scale = (double)extent / size;
        for (int row = 0; row < size; row++)
        {
            double yy = (row + 0.5) * scale;
            crossings.Clear();
            foreach (var ring in rings)
            {
                if (ring.Count < 3) continue;
                for (int k = 0; k < ring.Count; k++)
                {
                    var (x0, y0) = ring[k];
                    var (x1, y1) = ring[(k + 1) % ring.Count];
                    if (y0 <= yy == y1 <= yy) continue;
                    crossings.Add(x0 + (yy - y0) * (x1 - x0) / (double)(y1 - y0));
                }
            }
            crossings.Sort();
            for (int k = 0; k + 1 < crossings.Count; k += 2)
            {
                int from = (int)Math.Max(0, Math.Ceiling(crossings[k] / scale - 0.5)), to = (int)Math.Min(size - 1, Math.Floor(crossings[k + 1] / scale - 0.5));
                for (int col = from; col <= to; col++) set(row * size + col);
            }
        }
    }
}

/// <summary>Forest of an area, from the vector tiles of the base map at one zoom level.</summary>
public sealed class ForestMask
{
    private readonly Dictionary<(int X, int Y), bool[]?> _tiles;
    private readonly int _size;
    public int Zoom { get; }
    public int Tiles => _tiles.Count;

    public ForestMask(int zoom, Dictionary<(int X, int Y), bool[]?> tiles, int size = VectorTileWood.RasterSize)
    {
        Zoom = zoom; _tiles = tiles; _size = size;
    }

    /// <summary>True = forest, false = none by the map, null = no data for the place.</summary>
    public bool? IsForest(double lat, double lon)
    {
        double n = Math.Pow(2, Zoom);
        double x = (lon + 180.0) / 360.0 * n;
        double rad = Math.Clamp(lat, -85.05, 85.05) * Math.PI / 180;
        double y = (1 - Math.Log(Math.Tan(rad) + 1 / Math.Cos(rad)) / Math.PI) / 2 * n;
        int tx = (int)Math.Floor(x), ty = (int)Math.Floor(y);
        if (!_tiles.TryGetValue((tx, ty), out var mask)) return null;
        if (mask == null) return false;                       // the server has nothing in this tile: no forest either
        int col = Math.Clamp((int)((x - tx) * _size), 0, _size - 1), row = Math.Clamp((int)((y - ty) * _size), 0, _size - 1);
        return mask[row * _size + col];
    }
}

public static class ForestService
{
    public const int MaxZoom = 12, MinZoom = 9;
    public const int DefaultMaxTiles = 40;
    private static readonly ConcurrentDictionary<(int Z, int X, int Y), bool[]?> Decoded = new();

    public static (int X, int Y) TileOf(double lat, double lon, int zoom)
    {
        double n = Math.Pow(2, zoom);
        double rad = Math.Clamp(lat, -85.05, 85.05) * Math.PI / 180;
        return ((int)Math.Floor((lon + 180.0) / 360.0 * n), (int)Math.Floor((1 - Math.Log(Math.Tan(rad) + 1 / Math.Cos(rad)) / Math.PI) / 2 * n));
    }

    /// <summary>
    /// The forest of a bounding box. <paramref name="fetch"/> delivers one tile of the base map: Ok with
    /// the bytes, Ok without bytes when the server has no such tile (nothing there), not Ok when it could
    /// not be asked. The zoom is the finest that covers the box with at most <paramref name="maxTiles"/>
    /// tiles. Null when not a single tile could be loaded.
    /// </summary>
    public static async Task<ForestMask?> LoadAsync(Func<int, int, int, Task<(bool Ok, byte[]? Data)>> fetch,
        double minLat, double minLon, double maxLat, double maxLon, int maxTiles = DefaultMaxTiles)
    {
        int zoom = MaxZoom;
        (int X, int Y) a = default, b = default;
        for (; zoom >= MinZoom; zoom--)
        {
            a = TileOf(maxLat, minLon, zoom);
            b = TileOf(minLat, maxLon, zoom);
            if ((long)(b.X - a.X + 1) * (b.Y - a.Y + 1) <= maxTiles) break;
        }
        if (zoom < MinZoom) return null;                      // an area too large to say where its forest is
        var wanted = new List<(int X, int Y)>();
        for (int x = a.X; x <= b.X; x++)
            for (int y = a.Y; y <= b.Y; y++) wanted.Add((x, y));
        var tiles = new Dictionary<(int X, int Y), bool[]?>();
        int z = zoom;
        for (int k = 0; k < wanted.Count; k += 6)
        {
            var batch = wanted.Skip(k).Take(6).ToList();
            var results = await Task.WhenAll(batch.Select(async t =>
            {
                if (Decoded.TryGetValue((z, t.X, t.Y), out var known)) return (t, Ok: true, Mask: known);
                try
                {
                    var (ok, data) = await fetch(z, t.X, t.Y).ConfigureAwait(false);
                    if (!ok) return (t, Ok: false, Mask: (bool[]?)null);
                    bool[]? mask = data is { Length: > 0 } ? await Task.Run(() => VectorTileWood.Rasterize(data)).ConfigureAwait(false) : null;
                    if (data is { Length: > 0 } && mask == null) return (t, Ok: false, Mask: (bool[]?)null);     // unreadable: no statement
                    if (Decoded.Count > 600) Decoded.Clear();
                    Decoded[(z, t.X, t.Y)] = mask;
                    return (t, Ok: true, Mask: mask);
                }
                catch { return (t, Ok: false, Mask: (bool[]?)null); }
            })).ConfigureAwait(false);
            foreach (var r in results)
                if (r.Ok) tiles[r.t] = r.Mask;
        }
        return tiles.Count == 0 ? null : new ForestMask(zoom, tiles);
    }
}
