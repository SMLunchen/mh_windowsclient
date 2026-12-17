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
        Assert.Null(d.Orientation);

        Assert.Null(A("{\"antenna\":{\"type\":null,\"gain\":null,\"height_m\":null,\"placement\":null}}"));   // nothing entered
        Assert.Null(A("{\"error\":\"Node nicht gefunden\"}"));
        Assert.Null(A("<html>"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>502 Bad Gateway</html>")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"1\":")]
    public void WhatIsNotTheNodeFile_IsRejectedAsAWhole(string body) =>
        Assert.Throws<FormatException>(() => Parse(body));
}
