namespace MeshhessenClient.Services.Observatory;

/// <summary>How likely a radio link between two sites is, by the model. Three classes on purpose: the
/// model ranks pairs well, it cannot promise a signal level.</summary>
public enum LinkLikelihood { Plausible, Possible, Unlikely }

public sealed record PredictedLink(uint NodeId, double DistanceKm, double TerrainLossDb, double Score,
    LinkLikelihood Likelihood, bool PositionCoarse)
{
    /// <summary>Margin of the link by <see cref="LinkBudget"/>: 0 dB is where links practically end.</summary>
    public double MarginDb => LinkBudget.MarginDb(Score);
}

/// <summary>What a node's own observed links say about its site.</summary>
/// <param name="HeightM">Antenna height above the terrain model that fits the links.</param>
/// <param name="OffsetDb">What the node still does better than the model, in dB of score.</param>
/// <param name="Links">Observed links with a usable position that went into it.</param>
/// <param name="FarthestKm">Distance to the farthest partner the node is observed with.</param>
/// <param name="HeightRaised">The links fit a higher site than reported or assumed.</param>
public sealed record SiteCalibration(double HeightM, double OffsetDb, int Links, double FarthestKm, bool HeightRaised);

/// <summary>
/// Predicts radio links from distance and terrain. The score is
/// <c>30 · log10(distance in km) + knife-edge loss of the worst terrain obstacle in dB</c>, lower is better.
///
/// Where the numbers come from (feasibility probes of 2026-12-17, scripts in .claude/observatory-probe):
/// against 351 observed links of the Hessian mesh the score ranks real links ahead of other pairs with
/// an AUC of 0.84 (distance alone 0.76; at gateways, whose lists are the most complete, 0.92). Half of
/// all real links have a score of 45 or less, and only 8 % of all pairs do; nine in ten real links stay
/// below 70. The measured SNR of a link could NOT be predicted (5 to 6 dB of scatter whatever was added),
/// and for almost half of the working links the terrain model computes more than 10 dB of obstruction.
/// So the result is a class, never a level. The largest source of error is the blurred position of the
/// other node (7.5 dB median), then its unknown antenna height (3.9 dB); the terrain resolution comes
/// last (1.2 dB). Forest from the vector map added nothing measurable.
/// </summary>
public static class LinkPredictor
{
    /// <summary>Up to this score a link is "plausible": half of the observed links lie here.</summary>
    public const double PlausibleScore = 45;
    /// <summary>Up to this score a link is "possible"; above it only about one pair in a hundred was observed.</summary>
    public const double PossibleScore = 60;
    /// <summary>
    /// Antenna height assumed where none is known: a node set out in the open, on a pole or a fence. The
    /// order is: the height the map has on record, what the user entered at the node (which outranks the
    /// map), and only then this. The first probes were run with 8 m, a roof; measured again on
    /// 2026-12-18 with 588 observed links, 2 m shifts their scores by 1.6 dB at the median and ranks them
    /// as well (AUC 0.916 against 0.915), and exactly half of them lie below <see cref="PlausibleScore"/>.
    /// So the limits stand as they are.
    /// </summary>
    public const double DefaultHeightM = 2;
    /// <summary>Antenna gain the score stands for; a better antenna lowers the score by the difference.</summary>
    public const double ReferenceGainDbi = 2;
    public const double MaxRangeKm = 120;
    /// <summary>From this position blur on the terrain part says nothing any more (probe: no gain at 2.9 km).</summary>
    public const double CoarsePositionM = 1500;

    /// <summary>Tree height assumed for a site in a forest. An antenna below it stands inside the stand.</summary>
    public const double ForestHeightM = 20;
    /// <summary>What an antenna inside a forest loses: the limit the loss through woodland runs up to at
    /// 868 MHz by ITU-R P.833 (0.18 · f^0.752 dB with f in MHz, measured with antennas under the crowns).
    /// Reached after a few hundred metres of trees, so for a site in a forest it is the whole of it.</summary>
    public const double ForestLossDbBelowCrowns = 29;

    /// <summary>What a metre of trees costs at 868 MHz before the loss runs into its limit (ITU-R P.833, in leaf).</summary>
    public const double ForestDbPerM = 0.25;
    /// <summary>How far from the site the way through the trees is followed; beyond it the limit is reached anyway.</summary>
    public const double ForestReachM = 400;

    /// <summary>
    /// What a site in a forest loses towards a compass bearing. <paramref name="forest"/> says where forest
    /// is by the map (true, false, null = no data). Nothing for an antenna above the crowns, and nothing
    /// for a site that does not stand in a forest. Otherwise the trees between the site and the edge of
    /// the forest in that direction count: <c>limit · (1 − exp(−metres · dB per metre / limit))</c>, so a
    /// site at the edge loses little outwards and nearly the whole limit into the forest. Tree heights
    /// are not in the map; <see cref="ForestHeightM"/> is assumed.
    /// </summary>
    public static double ForestLossDb(Func<double, double, bool?>? forest, double lat, double lon, double antennaHeightM, double bearingDeg)
    {
        if (forest == null || antennaHeightM >= ForestHeightM || forest(lat, lon) != true) return 0;
        const double step = 25;
        double rad = bearingDeg * Math.PI / 180, kmLat = 111_320.0, kmLon = 111_320.0 * Math.Cos(lat * Math.PI / 180);
        double through = step / 2;
        for (double m = step; m <= ForestReachM; m += step)
        {
            if (forest(lat + Math.Cos(rad) * m / kmLat, lon + Math.Sin(rad) * m / kmLon) != true) break;
            through = m;
        }
        return ForestLossDbBelowCrowns * (1 - Math.Exp(-through * ForestDbPerM / ForestLossDbBelowCrowns));
    }

    public static LinkLikelihood Classify(double score) =>
        score <= PlausibleScore ? LinkLikelihood.Plausible : score <= PossibleScore ? LinkLikelihood.Possible : LinkLikelihood.Unlikely;

    /// <summary>Score of the path between two antennas. <paramref name="elev"/> = terrain height in metres
    /// (null = no terrain data at all: the score is then distance alone).</summary>
    /// <param name="canopy">Height of what stands on the ground at a point, in metres (trees on a ground
    /// model, see <see cref="WithCanopy"/>). Null for a surface model, which carries it already.</param>
    public static (double Score, double DistanceKm, double TerrainLossDb) Score(Func<double, double, double?>? elev,
        double lat1, double lon1, double height1M, double lat2, double lon2, double height2M,
        double gain1Dbi = ReferenceGainDbi, double gain2Dbi = ReferenceGainDbi, Func<double, double, double>? canopy = null)
    {
        double d = Math.Max(0.3, TriangulationService.HaversineKm(lat1, lon1, lat2, lon2));
        double loss = 0;
        if (elev != null && canopy != null) elev = WithCanopy(elev, canopy, lat1, lon1, lat2, lon2);
        if (elev != null)
        {
            // one sample every 150 m: with the client's fixed 24 samples a ridge on a long path slips through
            int samples = (int)Math.Clamp(d * 1000 / 150, 24, 400);
            double v = TriangulationService.PathFresnelV(elev, lat1, lon1, height1M, lat2, lon2, height2M, 868.0, samples);
            loss = TriangulationService.KnifeEdgeLossDb(v);
        }
        double score = 30 * Math.Log10(d) + loss - (gain1Dbi - ReferenceGainDbi) - (gain2Dbi - ReferenceGainDbi);
        return (score, d, loss);
    }

    /// <summary>Gain of an antenna towards another point: the entered gain (or the reference where none
    /// is known), less what a directional antenna loses away from its main direction.</summary>
    public static double GainTowards(NodeAntenna? antenna, double lat, double lon, double toLat, double toLon) =>
        (antenna?.GainDbi ?? ReferenceGainDbi)
        - (antenna is { IsDirectional: true } ? AntennaPattern.LossDb(antenna.BeamAngle, antenna.Orientation, AntennaPattern.Bearing(lat, lon, toLat, toLon)) : 0);

    /// <summary>
    /// A ground model with the trees put back on it for one path. The model was fitted on a surface
    /// model (SRTM), in which the crowns are part of the height. A ground model from laser scanning has
    /// bare ground under a forest, so a wooded ridge would count as lower than it is for a radio path.
    /// Between the two ends the trees are therefore added as terrain. Within <see cref="ForestReachM"/>
    /// of an end they are not: there they are that end's own matter (<see cref="ForestLossDb"/> for a
    /// planned site), and counting them twice would be the larger error.
    /// </summary>
    public static Func<double, double, double?> WithCanopy(Func<double, double, double?> ground, Func<double, double, double> canopy,
        double lat1, double lon1, double lat2, double lon2)
    {
        double mLat = 111_320.0, mLon = 111_320.0 * Math.Cos((lat1 + lat2) / 2 * Math.PI / 180);
        bool Near(double lat, double lon, double endLat, double endLon)
        {
            double dy = (lat - endLat) * mLat, dx = (lon - endLon) * mLon;
            return dx * dx + dy * dy < ForestReachM * ForestReachM;
        }
        return (lat, lon) => ground(lat, lon) is double h
            ? (Near(lat, lon, lat1, lon1) || Near(lat, lon, lat2, lon2) ? h : h + canopy(lat, lon))
            : null;
    }

    /// <summary>Largest correction in dB a node's own measurements may give its coverage beyond the site height.</summary>
    public const double MaxCalibrationDb = 12;
    /// <summary>Measured links with a usable position a node needs before its coverage is aligned with them.</summary>
    public const int MinCalibrationLinks = 3;
    /// <summary>Antenna heights above the terrain model that are tried for a site.</summary>
    public static readonly double[] CalibrationHeightsM = { 5, 8, 15, 25, 40, 60, 90, 130 };
    /// <summary>A higher site is assumed only if it explains the links better by at least this much.</summary>
    public const double MinHeightGainDb = 6;
    /// <summary>Where no height makes the links plausible: the lowest one this close to the best is taken.</summary>
    public const double HeightToleranceDb = 2;

    /// <summary>
    /// Aligns the model with what a node demonstrably does: its own observed links. Two things the model
    /// cannot know are fitted, in this order.
    /// The site height: a blurred position puts the node somewhere within its cell, often on a slope below
    /// the real site, and the model then sees hills in every path. (Probe of 2026-12-17 on the Hessian
    /// mesh: for the sites whose links the model rated worst, 60 to 130 m of height took the computed
    /// obstruction from 27 dB to about none; for sites the model already rated well, height changed nothing.)
    /// A height is fitted only where the links lie beyond "plausible" and height explains them clearly
    /// better; then the lowest height is taken that makes the better half plausible, or failing that the
    /// lowest that explains them nearly as well as the best one.
    /// The reach: if half of the node's links still lie beyond "plausible", its coverage is shifted so
    /// that the better half counts as plausible, as it does for the mesh as a whole. Never negative: a
    /// node is not marked down. Partners with a coarse position are left out.
    /// </summary>
    public static SiteCalibration Calibrate(MeshGraph g, GraphNode n, Func<double, double, double?>? elev)
    {
        double baseHeight = n.Antenna?.HeightM ?? DefaultHeightM;
        if (!n.HasPosition) return new SiteCalibration(baseHeight, 0, 0, 0, false);
        var partners = new List<GraphNode>();
        double farthest = 0;
        foreach (uint id in n.Partners)
        {
            var p = g.Nodes[id];
            if (!p.HasPosition) continue;
            farthest = Math.Max(farthest, TriangulationService.HaversineKm(n.Lat!.Value, n.Lon!.Value, p.Lat!.Value, p.Lon!.Value));
            if ((p.PositionUncertaintyM ?? 0) <= CoarsePositionM) partners.Add(p);
        }
        if (partners.Count < MinCalibrationLinks) return new SiteCalibration(baseHeight, 0, partners.Count, farthest, false);

        double Median(double height)
        {
            var scores = partners.Select(p => Score(elev, n.Lat!.Value, n.Lon!.Value, height, p.Lat!.Value, p.Lon!.Value,
                p.Antenna?.HeightM ?? DefaultHeightM,
                GainTowards(n.Antenna, n.Lat.Value, n.Lon.Value, p.Lat.Value, p.Lon.Value),
                GainTowards(p.Antenna, p.Lat.Value, p.Lon.Value, n.Lat.Value, n.Lon.Value)).Score).OrderBy(s => s).ToList();
            return scores[(scores.Count - 1) / 2];
        }
        double height = baseHeight, median = Median(baseHeight);
        if (elev != null && median > PlausibleScore)
        {
            var higher = CalibrationHeightsM.Where(h => h > baseHeight).Select(h => (Height: h, Median: Median(h))).ToList();
            if (higher.Count > 0 && median - higher.Min(h => h.Median) >= MinHeightGainDb)
            {
                double enough = Math.Max(PlausibleScore, higher.Min(h => h.Median) + HeightToleranceDb);
                (height, median) = higher.First(h => h.Median <= enough);
            }
        }
        return new SiteCalibration(height, Math.Clamp(median - PlausibleScore, 0, MaxCalibrationDb), partners.Count, farthest, height > baseHeight);
    }

    /// <summary>Links from a site to every node of the graph that has a position, best first. A node's
    /// own antenna height, gain and direction are used where the map knows them; the site's antenna may
    /// be directional as well (<paramref name="beamAngle"/>, <paramref name="orientation"/>).
    /// <paramref name="clutter"/> = what the buildings around the site cost towards a compass bearing and
    /// a slope of the path (tangent of its elevation angle), in dB.</summary>
    public static List<PredictedLink> Predict(MeshGraph g, Func<double, double, double?>? elev,
        double lat, double lon, double heightM, double gainDbi, uint exclude = 0, double? beamAngle = null, double? orientation = null,
        Func<double, double, bool?>? forest = null, LinkSettings? budget = null, Func<double, double, double>? canopy = null,
        Func<double, double, double>? clutter = null)
    {
        double settings = budget == null ? 0 : LinkBudget.OffsetDb(budget, true, false);    // a new node here, an existing one there
        double? ground = clutter == null ? null : elev?.Invoke(lat, lon);
        var list = new List<PredictedLink>();
        foreach (var n in g.Nodes.Values)
        {
            if (!n.HasPosition || n.Id == exclude) continue;
            if (TriangulationService.HaversineKm(lat, lon, n.Lat!.Value, n.Lon!.Value) > MaxRangeKm) continue;
            var (score, d, loss) = Score(elev, lat, lon, heightM, n.Lat.Value, n.Lon.Value,
                n.Antenna?.HeightM ?? DefaultHeightM,
                gainDbi - AntennaPattern.LossDb(beamAngle, orientation, AntennaPattern.Bearing(lat, lon, n.Lat.Value, n.Lon.Value)),
                GainTowards(n.Antenna, n.Lat.Value, n.Lon.Value, lat, lon), canopy);
            double bearing = AntennaPattern.Bearing(lat, lon, n.Lat.Value, n.Lon.Value);
            score += ForestLossDb(forest, lat, lon, heightM, bearing);          // trees around the site
            // buildings around the site, as far as they rise above the path to this node (see Clutter)
            if (clutter != null)
                score += clutter(bearing, Clutter.TanElevation(ground, heightM, elev?.Invoke(n.Lat.Value, n.Lon.Value), n.Antenna?.HeightM ?? DefaultHeightM, d));
            score += settings;                                // power, cable and modem setting against the reference
            list.Add(new PredictedLink(n.Id, d, loss, score, Classify(score), (n.PositionUncertaintyM ?? 0) > CoarsePositionM));
        }
        return list.OrderBy(l => l.Score).ToList();
    }
}

/// <summary>A site whose coverage is computed. <paramref name="ScoreOffset"/> = what the node demonstrably
/// does better than the model assumes (see <see cref="LinkPredictor.Calibrate"/>). A directional antenna
/// is given by its beam width and the compass bearing of its main lobe (see <see cref="AntennaPattern"/>);
/// <paramref name="GainDbi"/> is then the gain in that direction.</summary>
/// <param name="InForest">The site is looked up in the forest data: trees around it cost what
/// <see cref="LinkPredictor.ForestLossDb"/> says. Only for sites whose place is exact, a planned node.</param>
/// <param name="Clutter">What the buildings around the site cost by bearing and by the slope of the
/// path (see <see cref="SiteClutter"/>). Only for a planned node as well.</param>
public sealed record CoverageSite(double Lat, double Lon, double HeightM, double GainDbi, double ScoreOffset = 0,
    double? BeamAngle = null, double? Orientation = null, bool InForest = false, SiteClutter? Clutter = null);

/// <summary>Computed coverage of one or several sites: a square grid in Web-Mercator world pixels (at
/// <see cref="Zoom"/>). <see cref="Scores"/> holds the best score of each cell over all sites
/// (infinity = no statement), <see cref="Cells"/> the class: 0 nothing, 1 possible, 2 plausible.</summary>
public sealed class CoverageRaster
{
    public const int Zoom = 12;
    public int Size { get; init; }
    public double WorldX0 { get; init; }
    public double WorldY0 { get; init; }
    public double WorldSpan { get; init; }
    public float[] Scores { get; init; } = Array.Empty<float>();
    public byte[] Cells { get; init; } = Array.Empty<byte>();
    public double RadiusKm { get; init; }
    /// <summary>The sites in raster coordinates (value (i, j) sits at the point (i, j)), and the radius
    /// that was computed around each of them, in cells. Beyond it nothing was computed.</summary>
    public IReadOnlyList<(double X, double Y)> SiteCells { get; init; } = Array.Empty<(double X, double Y)>();
    public double RadiusCells { get; init; }
    public bool WithTerrain { get; init; }
    public int PlausibleCells => Cells.Count(c => c == 2);
    public int PossibleCells => Cells.Count(c => c == 1);
    /// <summary>Area of one cell in km².</summary>
    public double CellKm2 { get; init; }
}

public static class CoverageCalculator
{
    /// <summary>
    /// Where a node on a roof (<paramref name="receiverHeightM"/>) could have a link with the site, by the
    /// same score as <see cref="LinkPredictor"/>. A computed picture: buildings and forest count only
    /// around a planned site, and the classes are those of node-to-node links, not of a handheld in the street.
    /// </summary>
    public static CoverageRaster Compute(Func<double, double, double?>? elev, double lat, double lon, double heightM, double gainDbi,
        double radiusKm = 40, int size = 120, double receiverHeightM = LinkPredictor.DefaultHeightM, CancellationToken ct = default) =>
        Compute(elev, new[] { new CoverageSite(lat, lon, heightM, gainDbi) }, radiusKm, size, receiverHeightM, ct);

    /// <summary>The same for several sites at once: each cell takes the best score any of them gives.</summary>
    public static CoverageRaster Compute(Func<double, double, double?>? elev, IReadOnlyList<CoverageSite> sites,
        double radiusKm = 40, int size = 120, double receiverHeightM = LinkPredictor.DefaultHeightM, CancellationToken ct = default,
        Func<double, double, bool?>? forest = null, Func<double, double, double>? canopy = null)
    {
        if (sites.Count == 0) return new CoverageRaster();
        // trees around a site, by direction in steps of five degrees
        var trees = sites.Select(s => s.InForest && forest != null
            ? Enumerable.Range(0, 72).Select(k => LinkPredictor.ForestLossDb(forest, s.Lat, s.Lon, s.HeightM, k * 5 + 2.5)).ToArray() : null).ToList();
        var grounds = sites.Select(s => s.Clutter == null ? null : elev?.Invoke(s.Lat, s.Lon)).ToList();
        var world = sites.Select(s => Models.MapViewport.World(s.Lat, s.Lon, CoverageRaster.Zoom)).ToList();
        double midLat = sites.Average(s => s.Lat);
        double kmPerPx = 40075.016686 * Math.Cos(midLat * Math.PI / 180.0) / (Models.MapViewport.TileSize * Math.Pow(2, CoverageRaster.Zoom));
        double cx = (world.Min(w => w.X) + world.Max(w => w.X)) / 2, cy = (world.Min(w => w.Y) + world.Max(w => w.Y)) / 2;
        double span = Math.Max(world.Max(w => w.X) - world.Min(w => w.X), world.Max(w => w.Y) - world.Min(w => w.Y)) + 2 * radiusKm / kmPerPx;
        double x0 = cx - span / 2, y0 = cy - span / 2, cell = span / size;
        var scores = new float[size * size];
        Array.Fill(scores, float.PositiveInfinity);
        Parallel.For(0, size, new ParallelOptions { CancellationToken = ct }, j =>
        {
            for (int i = 0; i < size; i++)
            {
                var (clat, clon) = Models.MapViewport.Geo(x0 + (i + 0.5) * cell, y0 + (j + 0.5) * cell, CoverageRaster.Zoom);
                double? cellGround = elev?.Invoke(clat, clon);
                if (elev != null && cellGround == null) continue;               // outside the terrain data: no statement
                double best = double.PositiveInfinity;
                for (int k = 0; k < sites.Count; k++)
                {
                    var s = sites[k];
                    if (TriangulationService.HaversineKm(s.Lat, s.Lon, clat, clon) > radiusKm) continue;
                    double bearing = AntennaPattern.Bearing(s.Lat, s.Lon, clat, clon);
                    double gain = s.GainDbi - AntennaPattern.LossDb(s.BeamAngle, s.Orientation, bearing);
                    var (score, km, _) = LinkPredictor.Score(elev, s.Lat, s.Lon, s.HeightM, clat, clon, receiverHeightM, gain, canopy: canopy);
                    if (trees[k] is { } bins) score += bins[(int)(bearing / 5) % 72];
                    if (s.Clutter is { } roofs) score += roofs.LossDb(bearing, Clutter.TanElevation(grounds[k], s.HeightM, cellGround, receiverHeightM, km));
                    best = Math.Min(best, score - s.ScoreOffset);
                }
                scores[j * size + i] = (float)best;
            }
        });
        var cells = new byte[size * size];
        for (int k = 0; k < cells.Length; k++)
            cells[k] = float.IsInfinity(scores[k]) ? (byte)0
                     : LinkPredictor.Classify(scores[k]) switch { LinkLikelihood.Plausible => (byte)2, LinkLikelihood.Possible => (byte)1, _ => (byte)0 };
        return new CoverageRaster
        {
            Size = size, WorldX0 = x0, WorldY0 = y0, WorldSpan = span, Scores = scores, Cells = cells, RadiusKm = radiusKm,
            WithTerrain = elev != null, CellKm2 = cell * kmPerPx * cell * kmPerPx,
            SiteCells = world.Select(w => ((w.X - x0) / cell - 0.5, (w.Y - y0) / cell - 0.5)).ToList(), RadiusCells = radiusKm / kmPerPx / cell,
        };
    }
}

/// <summary>
/// The fine terrain a plan is computed with. <paramref name="Elevation"/> answers from the ground model
/// where it has data, otherwise from the 30 m surface model. <paramref name="Canopy"/> is the height of
/// the trees where the answer comes from the ground model and the map shows forest, 0 elsewhere: a
/// surface model carries the crowns already (see <see cref="LinkPredictor.WithCanopy"/>).
/// </summary>
/// <param name="Copernicus">The 30 m model of Copernicus is part of it: its attribution is mandatory.</param>
/// <param name="Ground">The ground model (ATKIS-DGM1 of Hesse) is part of it.</param>
/// <param name="BareGround">The ground model alone, null where there is none: the height the buildings
/// around a site stand on (see <see cref="Clutter.FromBuildings"/>).</param>
public sealed record PlanTerrain(Func<double, double, double?> Elevation, Func<double, double, double>? Canopy, bool Copernicus, bool Ground,
    Func<double, double, double?>? BareGround = null);

/// <summary>A node that does not exist yet. With a beam width and a main direction its antenna is
/// directional, and <paramref name="GainDbi"/> is the gain in that direction.</summary>
public sealed record PlannedNode(double Lat, double Lon, double HeightM, double GainDbi, string Role,
    double? BeamAngle = null, double? Orientation = null);

/// <summary>What a planned node would change, by the model. <paramref name="Links"/> = every computed
/// link; only the plausible ones are added to the graph for the comparison.</summary>
public sealed record PlanResult(
    IReadOnlyList<PredictedLink> Links, MeshGraph Before, MeshGraph After, GraphSummary SummaryBefore, GraphSummary SummaryAfter,
    IReadOnlyList<uint> NewlyReachable, IReadOnlyList<uint> NoLongerCritical, bool WithTerrain);

public static class MeshPlanner
{
    /// <summary>Node number of the planned node inside the comparison graph (never on the air).</summary>
    public const uint PlannedNodeId = 0xFFFF_FFF0;

    public static PlanResult Evaluate(uint ownNodeId, IReadOnlyList<GraphNodeInput> nodes, IReadOnlyList<GraphLinkInput> links,
        PlannedNode plan, Func<double, double, double?>? elev, int hopLimit, DateTime nowUtc, Func<double, double, bool?>? forest = null,
        LinkSettings? budget = null, Func<double, double, double>? canopy = null, Func<double, double, double>? clutter = null)
    {
        var before = MeshGraph.Build(ownNodeId, nodes, links);
        var predicted = LinkPredictor.Predict(before, elev, plan.Lat, plan.Lon, plan.HeightM, plan.GainDbi,
            beamAngle: plan.BeamAngle, orientation: plan.Orientation, forest: forest, budget: budget, canopy: canopy, clutter: clutter);

        var nodes2 = nodes.Append(new GraphNodeInput(PlannedNodeId, "Planung", "PLAN", plan.Role, plan.Lat, plan.Lon, 32)).ToList();
        var links2 = links.ToList();
        foreach (var p in predicted.Where(p => p.Likelihood == LinkLikelihood.Plausible))
        {
            links2.Add(new GraphLinkInput(PlannedNodeId, p.NodeId, null, LinkSources.Planned, nowUtc, nowUtc));
            links2.Add(new GraphLinkInput(p.NodeId, PlannedNodeId, null, LinkSources.Planned, nowUtc, nowUtc));
        }
        var after = MeshGraph.Build(ownNodeId, nodes2, links2);
        var s1 = GraphAnalysis.Analyze(before, hopLimit);
        var s2 = GraphAnalysis.Analyze(after, hopLimit);

        // From our own node where it is part of the picture; otherwise from the largest group.
        HashSet<uint> Reached(MeshGraph g, GraphSummary s)
        {
            if (g.OwnNodeId != 0 && g.Nodes.TryGetValue(g.OwnNodeId, out var own) && own.Partners.Count > 0) return s.LinksFromOwn.Keys.ToHashSet();
            return s.Components.Count > 0 ? s.Components[0].ToHashSet() : new HashSet<uint>();
        }
        var r1 = Reached(before, s1);
        var r2 = Reached(after, s2);
        var gained = r2.Where(id => id != PlannedNodeId && !r1.Contains(id)).OrderBy(id => id).ToList();
        var after2 = s2.Critical.Select(c => c.Id).ToHashSet();
        var resolved = s1.Critical.Select(c => c.Id).Where(id => !after2.Contains(id)).ToList();
        return new PlanResult(predicted, before, after, s1, s2, gained, resolved, elev != null);
    }
}
