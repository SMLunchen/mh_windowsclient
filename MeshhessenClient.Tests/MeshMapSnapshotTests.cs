using System.Text;
using MeshhessenClient.Services.Observatory;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>The node file of the community map comes from a server: nothing in it is taken on trust.</summary>
public class MeshMapSnapshotTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
    private static long Unix(DateTime t) => (long)(t - DateTime.UnixEpoch).TotalSeconds;
    private static MeshMapSnapshot Parse(string json) => MeshMapSnapshot.Parse(Encoding.UTF8.GetBytes(json), Now);

    [Fact]
    public void ReadsNodesAndTheirDirectedNeighbours()
    {
        long t = Unix(Now.AddHours(-2));
        var snap = Parse("""
        {
          "1000": {"longName":"Gateway Nord","shortName":"GWN","hwModel":"RAK4631","role":"CLIENT_BASE",
                   "latitude":501234560,"longitude":86543210,"precision":15,"lastPosition":@T@,
                   "neighbors":{"2000":{"snr":-7.25,"rssi":-104,"src":"gw","updated":@T@},
                                "3000":{"snr":3.5,"src":"tr","updated":@T@}}},
          "2000": {"longName":"Tracker","shortName":"TRK","hwModel":"T1000","role":"CLIENT_MUTE",
                   "latitude":500000000,"longitude":85000000,"precision":32,"lastPosition":@T@}
        }
        """.Replace("@T@", t.ToString()));
        Assert.Equal(2, snap.Nodes.Count);
        var gw = snap.Nodes.Single(n => n.Id == 1000);
        Assert.Equal("Gateway Nord", gw.LongName);
        Assert.Equal(50.123456, gw.Lat, 6);
        Assert.Equal(15, gw.PrecisionBits);
        Assert.Equal(2, snap.Links.Count);
        var l = snap.Links.Single(l => l.Kind == "gw");
        Assert.Equal((1000u, 2000u), (l.Observer, l.Neighbor));       // the node that owns the list is the one that heard
        Assert.Equal(-7.25f, l.Snr);
        Assert.Equal(-104, l.Rssi);
        Assert.Equal(Now.AddHours(-2), l.UpdatedUtc);
        Assert.Equal(0, snap.Skipped);
    }

    [Fact]
    public void LeavesOutWhatDoesNotPassTheChecks()
    {
        long t = Unix(Now.AddHours(-1));
        var snap = Parse("""
        {
          "abc":  {"latitude":500000000,"longitude":80000000},
          "0":    {"latitude":500000000,"longitude":80000000},
          "4000": {"latitude":0,"longitude":0, "neighbors":{
                     "4000":{"snr":1,"src":"ni","updated":@T@},
                     "5000":{"snr":1,"src":"xx","updated":@T@},
                     "5001":{"snr":1,"src":"ni"},
                     "5002":{"snr":0,"src":"ni","updated":@T@},
                     "5003":{"snr":99,"rssi":12,"src":"tr","updated":@T@},
                     "nope":{"snr":1,"src":"ni","updated":@T@}}},
          "6000": "not an object",
          "7000": {"latitude":950000000,"longitude":80000000}
        }
        """.Replace("@T@", t.ToString()));
        Assert.Empty(snap.Nodes);                                     // null island and latitude 95 are no positions
        Assert.Equal(new uint[] { 5002, 5003 }, snap.Links.Select(l => l.Neighbor).OrderBy(x => x));
        Assert.All(snap.Links, l => Assert.Null(l.Snr));              // 0 means "no reading", 99 dB is not an SNR
        Assert.All(snap.Links, l => Assert.Null(l.Rssi));
        Assert.True(snap.Skipped >= 7);
    }

    [Fact]
    public void ATimeFromTheFutureDoesNotMakeALinkFresherThanTheDownload()
    {
        var snap = Parse("""
        {"1":{"neighbors":{"2":{"snr":1,"src":"ni","updated":@SOON@},
                           "3":{"snr":1,"src":"ni","updated":@LATE@}}}}
        """.Replace("@SOON@", Unix(Now.AddMinutes(3)).ToString()).Replace("@LATE@", Unix(Now.AddDays(2)).ToString()));
        var l = Assert.Single(snap.Links);
        Assert.Equal(2u, l.Neighbor);
        Assert.Equal(Now, l.UpdatedUtc);                              // a few minutes ahead: clamped; two days ahead: dropped
    }

    [Fact]
    public void NamesAreCleanedAndShortened()
    {
        string longName = new string('x', 300);
        var snap = Parse("{\"1\":{\"longName\":\"A\\u0007B\\nC\",\"shortName\":\"" + longName + "\",\"latitude\":500000000,\"longitude\":80000000}}");
        var n = Assert.Single(snap.Nodes);
        Assert.Equal("ABC", n.LongName);
        Assert.Equal(MeshMapSnapshot.MaxTextLength, n.ShortName.Length);
        Assert.Null(n.PrecisionBits);
    }

    [Fact]
    public void TheNumberOfNeighboursPerNodeIsCapped()
    {
        long t = Unix(Now.AddHours(-1));
        var sb = new StringBuilder("{\"1\":{\"neighbors\":{");
        for (int i = 0; i < MeshMapSnapshot.MaxNeighboursPerNode + 50; i++)
            sb.Append(i == 0 ? "" : ",").Append($"\"{100 + i}\":{{\"snr\":1,\"src\":\"tr\",\"updated\":{t}}}");
        sb.Append("}}}");
        var snap = Parse(sb.ToString());
        Assert.Equal(MeshMapSnapshot.MaxNeighboursPerNode, snap.Links.Count);
        Assert.Equal(50, snap.Skipped);
    }

    [Fact]
    public void ANodeWithAMapReportIsAGateway()
    {
        long t = Unix(Now.AddHours(-1));
        var snap = Parse("{\"1\":{\"latitude\":500000000,\"longitude\":80000000,\"lastMapReport\":" + t + "},\"2\":{\"latitude\":501000000,\"longitude\":80000000}}");
        Assert.True(snap.Nodes.Single(n => n.Id == 1).IsGateway);
        Assert.False(snap.Nodes.Single(n => n.Id == 2).IsGateway);
    }

    [Fact]
    public void TheAntennaAnswerIsReadCarefully()
    {
        static NodeAntenna? A(string json) => MeshMapSnapshot.ParseAntenna(Encoding.UTF8.GetBytes(json));
        var a = A("{\"node_id\":\"!000000a1\",\"antenna\":{\"type\":\"Rundstrahler\",\"gain\":\"5,8 dBi\",\"height_m\":12.5,\"placement\":\"Dach\",\"beam_angle\":null,\"orientation\":null}}");
        Assert.NotNull(a);
        Assert.Equal("rundstrahler", a!.Type);
        Assert.Equal(5.8, a.GainDbi);
        Assert.Equal(12.5, a.HeightM);
        Assert.Equal("Dach", a.Placement);
        Assert.Null(a.BeamAngle);

        var d = A("{\"antenna\":{\"type\":\"richtantenne\",\"gain\":9,\"height_m\":9000,\"beam_angle\":60,\"orientation\":725}}");
        Assert.Equal(9, d!.GainDbi);
        Assert.Null(d.HeightM);                                       // nine kilometres above ground is no mast
        Assert.Equal(60, d.BeamAngle);
        Assert.Equal(5, d.Orientation);                               // degrees are taken once round the circle

        Assert.Null(A("{\"antenna\":{\"type\":null,\"gain\":null,\"height_m\":null,\"placement\":null}}"));   // nothing entered
        Assert.Null(A("{\"error\":\"Node nicht gefunden\"}"));
        Assert.Null(A("<html>"));
    }

    [Fact]
    public void TheDirectionOfADirectionalAntennaIsRead_AndTheGainAsANumberWhereTheMapGivesOne()
    {
        static NodeAntenna? A(string json) => MeshMapSnapshot.ParseAntenna(Encoding.UTF8.GetBytes(json));
        // a gateway, as the map answers: the gain a free text, the direction one of sixteen shorthands
        var gw = A("{\"node_id\":\"!abcdef12\",\"source\":\"gateway\",\"antenna\":{\"type\":\"richtantenne\",\"beam_angle\":90,\"orientation\":\"ne\",\"gain\":\"5 dBi\",\"height_m\":12,\"placement\":\"outdoor\"}}");
        Assert.Equal(45, gw!.Orientation);
        Assert.Equal(90, gw.BeamAngle);
        Assert.Equal(5, gw.GainDbi);
        Assert.True(gw.IsDirectional);
        // a node its owner entered: the gain is there as a number too
        var mesh = A("{\"source\":\"mesh\",\"antenna\":{\"type\":\"richtantenne\",\"beam_angle\":40,\"orientation\":\"ssw\",\"gain\":\"11.5 dBi\",\"gain_dbi\":11.5,\"height_m\":9,\"placement\":\"outdoor\"}}");
        Assert.Equal(202.5, mesh!.Orientation);
        Assert.Equal(11.5, mesh.GainDbi);
        Assert.True(mesh.IsDirectional);
        // without a direction it is not directional, whatever the type says
        var blind = A("{\"antenna\":{\"type\":\"richtantenne\",\"beam_angle\":60,\"orientation\":\"irgendwo\",\"gain\":\"9 dBi\"}}");
        Assert.Null(blind!.Orientation);
        Assert.False(blind.IsDirectional);
        Assert.False(A("{\"antenna\":{\"type\":\"rundstrahler\",\"gain\":\"5 dBi\",\"height_m\":8}}")!.IsDirectional);
    }

    [Theory]
    [InlineData("n", 0.0)]
    [InlineData("NNE", 22.5)]
    [InlineData("nw", 315.0)]
    [InlineData("NO", 45.0)]
    [InlineData("o", 90.0)]
    [InlineData("SSO", 157.5)]
    [InlineData("Nord", 0.0)]
    [InlineData("Süd-Ost", 135.0)]
    [InlineData("Nord-Nordwest", 337.5)]
    [InlineData("southwest", 225.0)]
    [InlineData("90°", 90.0)]
    [InlineData("ca. 135 Grad", 135.0)]
    [InlineData("-45", 315.0)]
    [InlineData("370", 10.0)]
    [InlineData("22,5", 22.5)]
    public void ADirectionIsUnderstood_AsShorthandWordOrDegrees(string text, double degrees) =>
        Assert.Equal(degrees, AntennaPattern.ParseOrientation(text));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("oben")]
    [InlineData(null)]
    public void WhatNamesNoDirection_IsNone(string? text) => Assert.Null(AntennaPattern.ParseOrientation(text));

    [Theory]
    [InlineData("")]
    [InlineData("<html>502 Bad Gateway</html>")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"1\":")]
    public void WhatIsNotTheNodeFile_IsRejectedAsAWhole(string body) =>
        Assert.Throws<FormatException>(() => Parse(body));
}
