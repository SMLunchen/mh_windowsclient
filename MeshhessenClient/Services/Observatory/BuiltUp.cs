using System.Collections.Concurrent;

namespace MeshhessenClient.Services.Observatory;

/// <summary>
/// Reads buildings from a vector tile of the base map (OpenMapTiles schema), in two grains:
/// the layer <c>landuse</c> says where built-up area is (from zoom 9 on, no heights), the layer
/// <c>building</c> carries every footprint with <c>render_height</c> (zoom 14 only).
///
/// What the heights are worth (probe of 2026-12-19, .claude/observatory-probe/q3_buildings.py): the map
/// writes 5 m for a building that has no height in OpenStreetMap. In the centre of Wiesbaden that is
/// 90 % of the building area, in the banking quarter of Frankfurt 48 %, in a village all of it. The
/// other values come from a height or a number of floors on record. So 5 m is read as "not known".
/// </summary>
public static class VectorTileBuilt
{
    public const int LandUseSize = 256, BuildingSize = 512;
    /// <summary>Cell value of a building whose height is not on record.</summary>
    public const byte UnknownHeight = 255;
    public const int MaxKnownHeightM = 254;
    /// <summary>What the map writes as <c>render_height</c> for a building without a height.</summary>
    public const int DefaultRenderHeightM = 5;
    public const byte Residential = 1, Dense = 2;

    /// <summary>Built-up area of one tile, row by row from the north-west: 0 none,
    /// <see cref="Residential"/>, <see cref="Dense"/> (commerce, retail, industry). Null when the bytes
    /// are not a readable tile.</summary>
    public static byte[]? LandUse(byte[] tile, int size = LandUseSize)
    {
        var polygons = VectorTileWood.Polygons(tile, "landuse");
        if (polygons == null) return null;
        var cells = new byte[size * size];
        foreach (var p in polygons)
        {
            byte c = p.Props.TryGetValue("class", out var v) && v is string s ? ClassOf(s) : (byte)0;
            if (c == 0) continue;
            VectorTileWood.Fill(p.Rings, p.Extent, size, k => { if (cells[k] < c) cells[k] = c; });
        }
        return cells;
    }

    // "suburb", "quarter" and "neighbourhood" are districts by name, not built-up ground: they cover parks and fields
    private static byte ClassOf(string s) => s switch
    {
        "residential" => Residential,
        "commercial" or "retail" or "industrial" => Dense,
        _ => 0,
    };

    /// <summary>The buildings of one tile as heights in metres: 0 no building, 1 to
    /// <see cref="MaxKnownHeightM"/> a height on record, <see cref="UnknownHeight"/> a building without
    /// one. Where footprints overlap the highest known height counts.</summary>
    public static byte[]? Buildings(byte[] tile, int size = BuildingSize)
    {
        var polygons = VectorTileWood.Polygons(tile, "building");
        if (polygons == null) return null;
        var cells = new byte[size * size];
        foreach (var p in polygons)
        {
            double? height = p.Props.TryGetValue("render_height", out var v) && v is double d ? d : null;
            if (height is <= 0) continue;                                   // nothing above the ground
            byte value = height == null || Math.Round(height.Value) == DefaultRenderHeightM
                ? UnknownHeight : (byte)Math.Clamp(Math.Round(height.Value), 1, MaxKnownHeightM);
            VectorTileWood.Fill(p.Rings, p.Extent, size, k =>
            {
                byte old = cells[k];
                if (old == 0 || old == UnknownHeight || value != UnknownHeight && value > old) cells[k] = value;
            });
        }
        return cells;
    }
}

/// <summary>Built-up area of a region, from the vector tiles of the base map at one zoom level.</summary>
public sealed class LandUseMask
{
    private readonly Dictionary<(int X, int Y), byte[]?> _tiles;
    private readonly int _size;
    public int Zoom { get; }
    public int Tiles => _tiles.Count;

    public LandUseMask(int zoom, Dictionary<(int X, int Y), byte[]?> tiles, int size = VectorTileBuilt.LandUseSize)
    {
        Zoom = zoom; _tiles = tiles; _size = size;
    }

    /// <summary>0 = not built-up by the map, 1 = residential, 2 = commerce and industry, null = no data.</summary>
    public byte? ClassAt(double lat, double lon)
    {
        double n = Math.Pow(2, Zoom);
        double x = (lon + 180.0) / 360.0 * n;
        double rad = Math.Clamp(lat, -85.05, 85.05) * Math.PI / 180;
        double y = (1 - Math.Log(Math.Tan(rad) + 1 / Math.Cos(rad)) / Math.PI) / 2 * n;
        int tx = (int)Math.Floor(x), ty = (int)Math.Floor(y);
        if (!_tiles.TryGetValue((tx, ty), out var cells)) return null;
        if (cells == null) return 0;                              // the server has nothing in this tile
        int col = Math.Clamp((int)((x - tx) * _size), 0, _size - 1), row = Math.Clamp((int)((y - ty) * _size), 0, _size - 1);
        return cells[row * _size + col];
    }
}

public static class LandUseService
{
    private static readonly ConcurrentDictionary<(int Z, int X, int Y), byte[]?> Decoded = new();

    /// <summary>The built-up area of a bounding box, loaded like the forest (<see cref="ForestService.LoadAsync"/>):
    /// the finest zoom that covers the box with at most <paramref name="maxTiles"/> tiles. Null when not a
    /// single tile could be loaded.</summary>
    public static async Task<LandUseMask?> LoadAsync(Func<int, int, int, Task<(bool Ok, byte[]? Data)>> fetch,
        double minLat, double minLon, double maxLat, double maxLon, int maxTiles = ForestService.DefaultMaxTiles)
    {
        int zoom = ForestService.MaxZoom;
        (int X, int Y) a = default, b = default;
        for (; zoom >= ForestService.MinZoom; zoom--)
        {
            a = ForestService.TileOf(maxLat, minLon, zoom);
            b = ForestService.TileOf(minLat, maxLon, zoom);
            if ((long)(b.X - a.X + 1) * (b.Y - a.Y + 1) <= maxTiles) break;
        }
        if (zoom < ForestService.MinZoom) return null;
        var wanted = new List<(int X, int Y)>();
        for (int x = a.X; x <= b.X; x++)
            for (int y = a.Y; y <= b.Y; y++) wanted.Add((x, y));
        var tiles = await TileSet.LoadAsync(fetch, zoom, wanted, Decoded, data => VectorTileBuilt.LandUse(data), 600).ConfigureAwait(false);
        return tiles.Count == 0 ? null : new LandUseMask(zoom, tiles);
    }
}

/// <summary>Loads and decodes a set of tiles, a few at a time, with a memory of what was decoded.</summary>
internal static class TileSet
{
    public static async Task<Dictionary<(int X, int Y), byte[]?>> LoadAsync(Func<int, int, int, Task<(bool Ok, byte[]? Data)>> fetch, int zoom,
        IReadOnlyList<(int X, int Y)> wanted, ConcurrentDictionary<(int Z, int X, int Y), byte[]?> decoded, Func<byte[], byte[]?> decode, int keep)
    {
        var tiles = new Dictionary<(int X, int Y), byte[]?>();
        for (int k = 0; k < wanted.Count; k += 6)
        {
            var results = await Task.WhenAll(wanted.Skip(k).Take(6).Select(async t =>
            {
                if (decoded.TryGetValue((zoom, t.X, t.Y), out var known)) return (t, Ok: true, Cells: known);
                try
                {
                    var (ok, data) = await fetch(zoom, t.X, t.Y).ConfigureAwait(false);
                    if (!ok) return (t, Ok: false, Cells: (byte[]?)null);
                    byte[]? cells = data is { Length: > 0 } ? await Task.Run(() => decode(data)).ConfigureAwait(false) : null;
                    if (data is { Length: > 0 } && cells == null) return (t, Ok: false, Cells: (byte[]?)null);      // unreadable: no statement
                    if (decoded.Count > keep) decoded.Clear();
                    decoded[(zoom, t.X, t.Y)] = cells;
                    return (t, Ok: true, Cells: cells);
                }
                catch { return (t, Ok: false, Cells: (byte[]?)null); }
            })).ConfigureAwait(false);
            foreach (var r in results)
                if (r.Ok) tiles[r.t] = r.Cells;
        }
        return tiles;
    }
}

/// <summary>
/// The buildings around one site: the footprints of the nine zoom-14 tiles around it, with their heights.
/// A building without a height on record takes <see cref="TypicalHeightM"/>: the usual height of the
/// buildings around that do have one, where there are enough of them, otherwise a nominal roof height.
/// </summary>
public sealed class BuildingMap
{
    public const int Zoom = 14;
    /// <summary>Known heights must make up this share of the building area before they stand for the rest.</summary>
    public const double MinKnownShare = 0.05;
    /// <summary>... and this many cells (about 3 m each side): a single church must not set the height of a village.</summary>
    public const int MinKnownCells = 400;

    private readonly Dictionary<(int X, int Y), byte[]?> _tiles;
    private readonly int _size;
    public int Tiles => _tiles.Count;
    /// <summary>Height taken for a building without one on record.</summary>
    public double TypicalHeightM { get; }
    /// <summary>True when <see cref="TypicalHeightM"/> comes from the known heights around, false when it is the nominal value.</summary>
    public bool TypicalFromMap { get; }
    /// <summary>Share of the building area without a height on record, 0 to 1.</summary>
    public double EstimatedShare { get; }

    public BuildingMap(Dictionary<(int X, int Y), byte[]?> tiles, int size = VectorTileBuilt.BuildingSize)
    {
        _tiles = tiles; _size = size;
        var histogram = new long[256];
        foreach (var cells in tiles.Values)
            if (cells != null)
                foreach (byte c in cells) histogram[c]++;
        long unknown = histogram[VectorTileBuilt.UnknownHeight], known = 0;
        for (int h = 1; h <= VectorTileBuilt.MaxKnownHeightM; h++) known += histogram[h];
        EstimatedShare = known + unknown == 0 ? 0 : (double)unknown / (known + unknown);
        TypicalHeightM = Clutter.ResidentialHeightM;
        if (known >= MinKnownCells && known >= MinKnownShare * (known + unknown))
        {
            long half = (known + 1) / 2, sum = 0;
            for (int h = 1; h <= VectorTileBuilt.MaxKnownHeightM; h++)
            {
                sum += histogram[h];
                if (sum >= half) { TypicalHeightM = Math.Clamp(h, Clutter.MinTypicalHeightM, Clutter.MaxTypicalHeightM); break; }
            }
            TypicalFromMap = true;
        }
    }

    /// <summary>Height of the building at a point in metres, 0 where none stands, null outside the loaded tiles.</summary>
    public double? HeightAt(double lat, double lon)
    {
        double n = Math.Pow(2, Zoom);
        double x = (lon + 180.0) / 360.0 * n;
        double rad = Math.Clamp(lat, -85.05, 85.05) * Math.PI / 180;
        double y = (1 - Math.Log(Math.Tan(rad) + 1 / Math.Cos(rad)) / Math.PI) / 2 * n;
        int tx = (int)Math.Floor(x), ty = (int)Math.Floor(y);
        if (!_tiles.TryGetValue((tx, ty), out var cells)) return null;
        if (cells == null) return 0;
        int col = Math.Clamp((int)((x - tx) * _size), 0, _size - 1), row = Math.Clamp((int)((y - ty) * _size), 0, _size - 1);
        byte c = cells[row * _size + col];
        return c == VectorTileBuilt.UnknownHeight ? TypicalHeightM : c;
    }
}

public static class BuildingService
{
    private static readonly ConcurrentDictionary<(int Z, int X, int Y), byte[]?> Decoded = new();

    /// <summary>The buildings around a site: its tile and the eight around it. Null when the tile of the
    /// site itself could not be loaded.</summary>
    public static async Task<BuildingMap?> LoadAsync(Func<int, int, int, Task<(bool Ok, byte[]? Data)>> fetch, double lat, double lon)
    {
        var centre = ForestService.TileOf(lat, lon, BuildingMap.Zoom);
        var wanted = new List<(int X, int Y)>();
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++) wanted.Add((centre.X + dx, centre.Y + dy));
        var tiles = await TileSet.LoadAsync(fetch, BuildingMap.Zoom, wanted, Decoded, data => VectorTileBuilt.Buildings(data), 45).ConfigureAwait(false);
        return tiles.ContainsKey(centre) ? new BuildingMap(tiles) : null;
    }
}

/// <summary>What the buildings around a planned site cost its links, by compass bearing in steps of five degrees.</summary>
/// <param name="FromBuildings">Computed from single footprints; false = from the land-use class alone.</param>
/// <param name="OwnBuildingM">Height of the building the site stands on, null when it stands on none.</param>
/// <param name="BelowOwnRoof">The antenna is lower than the building it stands on: shadowed all around.</param>
/// <param name="Bins">The loss towards a station at the same height, for each bearing.</param>
/// <param name="ByElevation">The same for stations that stand higher or lower: one row of bins for each
/// entry of <see cref="ElevationTans"/>. A roof 300 m away hides the horizon, not a hill above it.</param>
public sealed record SiteClutter(double[] Bins, bool FromBuildings, double? OwnBuildingM, bool BelowOwnRoof, double[][]? ByElevation = null)
{
    public const int BinCount = 72;
    /// <summary>Slopes of the path to the other station the loss is computed for (tangent of the
    /// elevation angle, from a little below the horizon to 14° above it); between them it is interpolated.</summary>
    public static readonly double[] ElevationTans = { -0.03, 0, 0.01, 0.02, 0.035, 0.05, 0.075, 0.1, 0.15, 0.25 };

    /// <summary>Loss towards a compass bearing. <paramref name="tanElevation"/> = how steeply the path
    /// to the other station rises (0 = level).</summary>
    public double LossDb(double bearingDeg, double tanElevation = 0)
    {
        double b = bearingDeg % 360;
        if (b < 0) b += 360;
        int bin = (int)(b / 5) % BinCount;
        if (ByElevation == null || tanElevation == 0) return Bins[bin];
        var tans = ElevationTans;
        if (tanElevation <= tans[0]) return ByElevation[0][bin];
        for (int a = 1; a < tans.Length; a++)
            if (tanElevation <= tans[a])
            {
                double f = (tanElevation - tans[a - 1]) / (tans[a] - tans[a - 1]);
                return ByElevation[a - 1][bin] + f * (ByElevation[a][bin] - ByElevation[a - 1][bin]);
            }
        return ByElevation[^1][bin];
    }
    public double MeanDb => Bins.Average();
    public double MaxDb => Bins.Max();
    /// <summary>Bearings in which next to nothing stands in the way.</summary>
    public int ClearBins => Bins.Count(b => b < 1);
}

/// <summary>
/// Buildings around a planned site. An antenna below the roofs is shadowed by them; how much, is taken as
/// the diffraction over the roof edge that stands highest in the view of the antenna (a single knife edge,
/// as for terrain), capped at <see cref="MaxLossDb"/>: in a town a signal also arrives by reflection and
/// along the streets, so the loss does not grow without end. The cap is the largest value of the
/// height-gain model for clutter of ITU-R P.452 at this frequency.
///
/// Counted only at a planned site, like forest: its place is exact, and the antenna height is what the
/// user says. Existing nodes are left alone. Their positions are often blurred, their links are
/// measured, and the model was fitted on links of nodes that mostly stand in towns: the buildings at the
/// other end are in its constants already. Street canyons and reflections are not modelled.
///
/// A roof counts with what it rises above the path to the other station. Towards a station at the same
/// height that is all of it; towards a router on a hill the roofs further away lie below the path.
/// </summary>
public static class Clutter
{
    public const double MaxLossDb = 20;
    /// <summary>Nominal roof heights where no single building is known: ITU-R P.452 names 9 m for
    /// suburban and 20 m for urban clutter; commerce and industry are put between the two.</summary>
    public const double ResidentialHeightM = 9, DenseHeightM = 15;
    /// <summary>Where the first row of buildings stands for a site inside built-up area (P.452: 25 m).</summary>
    public const double NominalDistanceM = 25;
    /// <summary>How far the land-use class is followed from the site.</summary>
    public const double LandUseReachM = 300;
    /// <summary>How far single buildings are followed. The nine tiles around a site reach at least 1.5 km.</summary>
    public const double BuildingReachM = 1000;
    /// <summary>Limits for the height taken for buildings without one (see <see cref="BuildingMap.TypicalHeightM"/>).</summary>
    public const double MinTypicalHeightM = 9, MaxTypicalHeightM = 22;
    private const double WavelengthM = 299.792458 / 868.0;

    /// <summary>Loss over one roof edge that rises <paramref name="aboveAntennaM"/> above the antenna at
    /// <paramref name="distanceM"/>; the other end of the link is far away. Nothing once the antenna
    /// clears the edge by a little.</summary>
    public static double EdgeLossDb(double aboveAntennaM, double distanceM) =>
        Math.Min(MaxLossDb, TriangulationService.KnifeEdgeLossDb(aboveAntennaM * Math.Sqrt(2 / (WavelengthM * Math.Max(distanceM, 5)))));

    public static double NominalHeightM(byte landUseClass) => landUseClass == VectorTileBuilt.Dense ? DenseHeightM : ResidentialHeightM;

    private static (double Lat, double Lon) Ahead(double lat, double lon, double bearingDeg, double metres)
    {
        double rad = bearingDeg * Math.PI / 180;
        return (lat + Math.Cos(rad) * metres / 111_320.0, lon + Math.Sin(rad) * metres / (111_320.0 * Math.Cos(lat * Math.PI / 180)));
    }

    /// <summary>Loss towards a bearing by the land-use class alone: the nearest built-up ground in that
    /// direction counts as a row of buildings of the nominal height. A site at the edge of a town
    /// therefore loses nothing outwards. Nothing without data for the site.</summary>
    /// <param name="tanElevation">How steeply the path to the other station rises (0 = level): a roof
    /// counts with what it rises above that path.</param>
    public static double LandUseLossDb(Func<double, double, byte?>? landUse, double lat, double lon, double antennaHeightM, double bearingDeg, double tanElevation = 0)
    {
        if (landUse == null || landUse(lat, lon) == null) return 0;
        double loss = 0;
        for (double m = NominalDistanceM; m <= LandUseReachM; m += 25)
        {
            var p = Ahead(lat, lon, bearingDeg, m);
            if (landUse(p.Lat, p.Lon) is byte c && c != 0) loss = Math.Max(loss, EdgeLossDb(NominalHeightM(c) - antennaHeightM - m * tanElevation, m));
        }
        return loss;
    }

    /// <summary>The same for all bearings. Null without data for the site.</summary>
    public static SiteClutter? FromLandUse(Func<double, double, byte?>? landUse, double lat, double lon, double antennaHeightM)
    {
        if (landUse == null || landUse(lat, lon) == null) return null;
        double[] Row(double tan) => Enumerable.Range(0, SiteClutter.BinCount).Select(k => LandUseLossDb(landUse, lat, lon, antennaHeightM, k * 5 + 2.5, tan)).ToArray();
        return new SiteClutter(Row(0), false, null, false, SiteClutter.ElevationTans.Select(Row).ToArray());
    }

    /// <summary>How steeply the path from one antenna to another rises: the difference of their heights
    /// above sea level over the distance, less the drop of the earth's curve (4/3 earth). 0 where a
    /// ground height is missing.</summary>
    public static double TanElevation(double? groundFromM, double heightFromM, double? groundToM, double heightToM, double distanceKm)
    {
        if (groundFromM is not double from || groundToM is not double to || distanceKm <= 0) return 0;
        double metres = distanceKm * 1000;
        return (to + heightToM - from - heightFromM) / metres - metres / (2 * 8_495_000.0);
    }

    /// <summary>
    /// Loss by bearing from the single buildings around the site. A ray is followed every degree; on each
    /// the roof edge that rises highest into the view of the antenna counts. A bin of five degrees takes
    /// the mean of its rays as power, so a tower narrower than the bin shadows only its share.
    /// <paramref name="ground"/> = height of the bare ground where a ground model is at hand (a site on a
    /// slope looks over the roofs below it); without it the ground counts as level.
    /// A site on a building: with the antenna above its roof the own roof is left out, with the antenna
    /// below it the site is shadowed all around. Null without building data for the site.
    /// </summary>
    public static SiteClutter? FromBuildings(BuildingMap map, Func<double, double, double?>? ground, double lat, double lon, double antennaHeightM)
    {
        if (map.HeightAt(lat, lon) is not double own) return null;
        var tans = SiteClutter.ElevationTans;
        int level = Array.IndexOf(tans, 0.0);
        var table = tans.Select(_ => new double[SiteClutter.BinCount]).ToArray();
        if (own > 0 && antennaHeightM < own)
        {
            foreach (var row in table) Array.Fill(row, MaxLossDb);
            return new SiteClutter(table[level], true, own, true, table);
        }
        if (ground != null && ground(lat, lon) == null) ground = null;      // no ground height at the site: level ground
        double ground0 = ground?.Invoke(lat, lon) ?? 0;
        const double step = 3;
        var rays = new double[360, tans.Length];
        Parallel.For(0, 360, deg =>
        {
            var worst = new double[tans.Length];
            Array.Fill(worst, double.NegativeInfinity);
            bool onOwn = own > 0;
            for (double m = step; m <= BuildingReachM; m += step)
            {
                var p = Ahead(lat, lon, deg + 0.5, m);
                if (map.HeightAt(p.Lat, p.Lon) is not double h) break;          // beyond the loaded tiles
                if (onOwn)
                {
                    if (h > 0 && h <= own + 0.5) continue;                      // still the roof the antenna stands on
                    onOwn = false;
                }
                if (h <= 0) continue;
                double above = h + ((ground?.Invoke(p.Lat, p.Lon) ?? ground0) - ground0) - antennaHeightM;
                double perMetre = Math.Sqrt(2 / (WavelengthM * Math.Max(m, 5)));
                for (int a = 0; a < worst.Length; a++) worst[a] = Math.Max(worst[a], (above - m * tans[a]) * perMetre);     // what rises above the path
            }
            for (int a = 0; a < worst.Length; a++)
                rays[deg, a] = double.IsNegativeInfinity(worst[a]) ? 0 : Math.Min(MaxLossDb, TriangulationService.KnifeEdgeLossDb(worst[a]));
        });
        for (int a = 0; a < tans.Length; a++)
            for (int k = 0; k < SiteClutter.BinCount; k++)
            {
                double through = 0;
                for (int r = 0; r < 5; r++) through += Math.Pow(10, -rays[k * 5 + r, a] / 10);
                table[a][k] = Math.Max(0, -10 * Math.Log10(through / 5));
            }
        return new SiteClutter(table[level], true, own > 0 ? own : null, false, table);
    }
}
