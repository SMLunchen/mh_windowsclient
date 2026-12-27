using System.Net;
using MeshhessenClient.Services;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The offline package of the vector map: which sources it loads over which zooms, and what the cache
/// keeps of an answer "nothing here".
/// </summary>
public class VectorPackageTests
{
    private static Dictionary<string, (int Min, int Max)> Plan(int maxZoom, bool topo, params MapOverlayDef[] overlays) =>
        VectorPackageDownloaderService.BuildPlans(maxZoom, topo, overlays).ToDictionary(p => p.TileSource, p => (p.MinZoom, p.MaxZoom));

    [Fact]
    public void WithoutTheTopoOptionOnlyTheBaseMapIsLoaded()
    {
        var plan = Plan(14, false);
        Assert.Equal(new[] { "basemap" }, plan.Keys);
        Assert.Equal((1, 14), plan["basemap"]);
        Assert.Equal((1, 14), Plan(17, false)["basemap"]);                         // the base map ends at 14 on the server
    }

    [Fact]
    public void TheTopoOptionLoadsEverySourceTheStylesDraw_EachOverItsOwnZooms()
    {
        var plan = Plan(14, true);
        // what styles/osm.json and styles/opentopo.json of the tile server use (read 2026-12-20), less the overlay "emergency"
        var styles = new[] { "basemap", "contours", "hillshade", "relief", "extras", "extras_lines", "extras_polys", "labels", "boundaries", "details", "barriers", "forest" };
        Assert.Equal(styles.OrderBy(s => s), plan.Keys.OrderBy(s => s));
        Assert.Equal((11, 14), plan["contours"]);
        Assert.Equal((1, 14), plan["hillshade"]);                                  // as it always was: asked for up to the detail zoom
        Assert.Equal((5, 11), plan["relief"]);
        Assert.Equal((8, 14), plan["extras_polys"]);
        Assert.Equal((10, 14), plan["labels"]);
        Assert.Equal((11, 14), plan["forest"]);
        Assert.All(new[] { "extras", "extras_lines", "boundaries", "details" }, s => Assert.Equal((12, 14), plan[s]));
        Assert.Equal((14, 14), plan["barriers"]);

        // more detail: the vector layers go on to 17, the relief has no more than 11
        var fine = Plan(17, true);
        Assert.Equal((5, 11), fine["relief"]);
        Assert.Equal((14, 17), fine["barriers"]);
        Assert.Equal((11, 17), fine["contours"]);

        // a small package: a source that only begins above the chosen zoom is left out
        var coarse = Plan(10, true);
        Assert.Equal(new[] { "basemap", "extras_polys", "hillshade", "labels", "relief" }, coarse.Keys.OrderBy(s => s));
        Assert.Equal((5, 10), coarse["relief"]);
        Assert.Equal((10, 10), coarse["labels"]);
    }

    [Fact]
    public void AnOverlayIsLoadedFromItsFirstZoomOn_AndThePackageGrowsWithEverySource()
    {
        var hydrants = new MapOverlayDef("emergency", "em-", "StrX", "emergency", 13, 17);
        Assert.Equal((13, 14), Plan(14, false, hydrants)["emergency"]);
        Assert.Equal((13, 13), Plan(10, false, hydrants)["emergency"]);            // at least its first zoom, or the overlay would be empty

        // Hesse, roughly
        int Count(bool topo) => VectorPackageDownloaderService.EstimateTileCount(VectorPackageDownloaderService.BuildPlans(14, topo, Array.Empty<MapOverlayDef>()), 51.7, 49.4, 10.3, 7.7);
        Assert.True(Count(true) > 5 * Count(false));
    }

    [Fact]
    public void OnlyNoContentIsRememberedAsEmpty_NotFoundNever()
    {
        Assert.True(VectorTileCacheService.IsRememberedAsEmpty(HttpStatusCode.NoContent));
        Assert.False(VectorTileCacheService.IsRememberedAsEmpty(HttpStatusCode.NotFound));    // a server with a problem answers this too
        Assert.False(VectorTileCacheService.IsRememberedAsEmpty(HttpStatusCode.OK));
        Assert.False(VectorTileCacheService.IsRememberedAsEmpty(HttpStatusCode.BadGateway));
    }

    [Fact]
    public void TheNoteOfAnEmptyTileIsBelievedForAWeek_OfflineForAsLongAsItIsThere()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mh-vector-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string note = Path.Combine(dir, "5.missing");
            var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
            Assert.False(VectorTileCacheService.EmptyNoteCounts(note, false, now));               // no note at all
            Assert.False(VectorTileCacheService.EmptyNoteCounts(note, true, now));
            File.WriteAllBytes(note, Array.Empty<byte>());
            File.SetLastWriteTimeUtc(note, now.AddDays(-2));
            Assert.True(VectorTileCacheService.EmptyNoteCounts(note, false, now));
            File.SetLastWriteTimeUtc(note, now - VectorTileCacheService.EmptyTileRecheck - TimeSpan.FromHours(1));
            Assert.False(VectorTileCacheService.EmptyNoteCounts(note, false, now));               // the server is asked again
            Assert.True(VectorTileCacheService.EmptyNoteCounts(note, true, now));                 // offline it still holds
        }
        finally { Directory.Delete(dir, true); }
    }
}
