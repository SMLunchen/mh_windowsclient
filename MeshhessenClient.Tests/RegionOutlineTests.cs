using MeshhessenClient.Controls;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The outlines the Observatory map draws its surfaces with: the area a failure cuts off, the areas that
/// hang on single nodes, the edges of the computed coverage. One surface with one edge, not a web of
/// lines: that is what these tests hold.
/// </summary>
public class RegionOutlineTests
{
    private static List<(double X, double Y)[]> Blobs(double r, params (double X, double Y)[] points) =>
        RegionOutline.Blobs(points, r, 0, 0, 400, 400);

    [Fact]
    public void ALonePointGivesADiscOfTheRadius()
    {
        var loop = Assert.Single(Blobs(20, (200, 200)));
        Assert.InRange(RegionOutline.Area(loop), Math.PI * 400 * 0.85, Math.PI * 400 * 1.15);
        Assert.All(loop, p => Assert.InRange(Math.Sqrt((p.X - 200) * (p.X - 200) + (p.Y - 200) * (p.Y - 200)), 17, 23));
        Assert.True(loop.Length >= 16, $"{loop.Length} corners: that is no circle");
    }

    [Fact]
    public void PointsCloseTogetherGrowIntoOneArea_FarOnesKeepADiscEach()
    {
        var together = Assert.Single(Blobs(20, (150, 200), (200, 200), (250, 200)));
        Assert.True(RegionOutline.Area(together) > 3 * Math.PI * 400);            // more than three discs: the gaps are filled
        var apart = Blobs(20, (60, 200), (340, 200));
        Assert.Equal(2, apart.Count);
        Assert.All(apart, l => Assert.InRange(RegionOutline.Area(l), Math.PI * 400 * 0.85, Math.PI * 400 * 1.15));
    }

    [Fact]
    public void ARingOfPointsKeepsItsHole()
    {
        var ring = Enumerable.Range(0, 18).Select(i => (200 + 150 * Math.Cos(i * Math.PI / 9), 200 + 150 * Math.Sin(i * Math.PI / 9))).ToArray();
        var loops = Blobs(20, ring).OrderByDescending(RegionOutline.Area).ToList();
        Assert.Equal(2, loops.Count);                                              // the outer edge, and the hole as an outline of its own
        Assert.True(RegionOutline.Area(loops[0]) > RegionOutline.Area(loops[1]) * 1.5);
        Assert.True(RegionOutline.Area(loops[1]) > Math.PI * 100 * 100);
    }

    [Fact]
    public void AnAreaAtTheEdgeOfTheViewCloses_AndWhatLiesFarOutsideIsLeftOut()
    {
        var loop = Assert.Single(Blobs(20, (3, 200)));
        Assert.True(loop.Length >= 8);
        Assert.Contains(loop, p => p.X < 0);                                       // it closes outside the view
        Assert.Empty(Blobs(20, (-500, 200)));
        Assert.Empty(Blobs(20));
        Assert.Empty(RegionOutline.Blobs(new[] { (10.0, 10.0) }, 0, 0, 0, 400, 400));
    }

    [Fact]
    public void TheEdgeOfAGridRunsBetweenTheValues()
    {
        // a block of 3 x 3 inside a 5 x 5 grid
        var field = new float[25];
        for (int j = 1; j <= 3; j++) for (int i = 1; i <= 3; i++) field[j * 5 + i] = 1;
        var loop = Assert.Single(RegionOutline.Trace(field, 5, 5, 0.5f));
        Assert.InRange(RegionOutline.Area(loop), 8, 9);                           // half a cell beyond the block, corners cut
        Assert.All(loop, p => { Assert.InRange(p.X, 0.5, 3.5); Assert.InRange(p.Y, 0.5, 3.5); });

        // the same block as low scores in a field of high ones
        var scores = field.Select(v => v > 0 ? 30f : 80f).ToArray();
        var below = Assert.Single(RegionOutline.Trace(scores, 5, 5, 45, below: true, cap: 45));
        Assert.InRange(RegionOutline.Area(below), 6, 9);
    }

    [Fact]
    public void AnAreaThatReachesTheRimOfTheGridStillCloses_AndWhatIsNoNumberCountsAsOutside()
    {
        var all = Enumerable.Repeat(1f, 16).ToArray();
        var loop = Assert.Single(RegionOutline.Trace(all, 4, 4, 0.5f));
        Assert.InRange(RegionOutline.Area(loop), 9, 16);
        Assert.Contains(loop, p => p.X < 0);

        var holes = all.ToArray();
        holes[5] = float.NaN; holes[6] = float.PositiveInfinity;
        Assert.Equal(2, RegionOutline.Trace(holes, 4, 4, 0.5f).Count);            // the outer edge and one hole around both
        Assert.Empty(RegionOutline.Trace(new float[16], 4, 4, 0.5f));
        Assert.Empty(RegionOutline.Trace(Array.Empty<float>(), 0, 0, 0.5f));
    }

    [Fact]
    public void TwoCornersTouchingDiagonallyDoNotBreakTheOutline()
    {
        var saddle = new float[] { 1, 0, 0, 1 };
        var loops = RegionOutline.Trace(saddle, 2, 2, 0.5f);
        Assert.InRange(loops.Count, 1, 2);
        Assert.All(loops, l => Assert.True(l.Length >= 3));
        Assert.True(loops.Sum(RegionOutline.Area) > 0.5);
    }
}
