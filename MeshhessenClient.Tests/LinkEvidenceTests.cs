using MeshhessenClient.Services;

namespace MeshhessenClient.Tests;

/// <summary>
/// telemetry.db is the client's own memory of how each node reached us (NodeInfo.Link): packet_rx with the new
/// via_mqtt column plus the rf_links table. An MQTT copy (no RSSI, via_mqtt) is never radio evidence, an
/// unknown hop count is never direct, and a node's own report of hearing us is kept apart.
/// </summary>
public class LinkEvidenceTests : IDisposable
{
    private const uint Me = 0x11, A = 0xA1, B = 0xB2, C = 0xC3;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_links_{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    [Fact]
    public void Evidence_separates_direct_rf_mqtt_and_heard_us()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t0 = DateTime.UtcNow.AddHours(-5);

        // A: heard directly an hour ago, then an MQTT copy now → direct evidence stays, the MQTT copy is noted
        db.InsertPacketRx(A, 1, t0.AddHours(4), snr: 7.5f, rssi: -80, hopCount: 0, wantAck: false);
        db.InsertPacketRx(A, 2, t0.AddHours(5), snr: 0f, rssi: 0, hopCount: 0, wantAck: false, viaMqtt: true);
        // B: relayed only — and B reports hearing us directly
        db.InsertPacketRx(B, 3, t0.AddHours(3), snr: 3f, rssi: -100, hopCount: 2, wantAck: false);
        db.UpsertRfLink(B, Me, 4.25f, "neighborinfo", t0.AddHours(3));
        // C: MQTT only (0 hops on the wire, but via_mqtt and no RSSI) — neither direct nor RF
        db.InsertPacketRx(C, 4, t0.AddHours(2), snr: 0f, rssi: 0, hopCount: 0, wantAck: false, viaMqtt: true);

        var ev = db.GetLinkEvidence(Me);

        Assert.NotNull(ev[A].LastDirectAt);
        Assert.Equal(7.5f, ev[A].DirectSnr);
        Assert.Equal(-80, ev[A].DirectRssi);
        Assert.Equal(0, ev[A].LastRfHops);
        Assert.True(ev[A].LastMqttAt > ev[A].LastDirectAt);

        Assert.Null(ev[B].LastDirectAt);
        Assert.NotNull(ev[B].LastRfAt);
        Assert.Equal(2, ev[B].LastRfHops);
        Assert.NotNull(ev[B].HeardUsAt);
        Assert.Equal(4.25f, ev[B].HeardUsSnr);

        Assert.Null(ev[C].LastRfAt);
        Assert.Null(ev[C].LastDirectAt);
        Assert.NotNull(ev[C].LastMqttAt);
    }

    [Fact]
    public void Direct_contact_lookup_ignores_mqtt_copies_and_unknown_hops()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var now = DateTime.UtcNow;
        db.InsertPacketRx(A, 1, now.AddMinutes(-3), snr: 5f, rssi: -90, hopCount: null, wantAck: false);           // hop count unknown
        db.InsertPacketRx(A, 2, now.AddMinutes(-2), snr: 0f, rssi: 0, hopCount: 0, wantAck: false, viaMqtt: true);  // MQTT copy
        Assert.Null(db.GetDirectNeighborContact(A).LastSeen);

        db.InsertPacketRx(A, 3, now.AddMinutes(-1), snr: 6f, rssi: -85, hopCount: 0, wantAck: false);
        var c = db.GetDirectNeighborContact(A);
        Assert.NotNull(c.LastSeen);
        Assert.Equal(6f, c.Snr);
        Assert.Equal(-85, c.Rssi);
    }

    [Fact]
    public void Links_we_observed_ourselves_are_direct_evidence_and_keep_no_time_limit()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        db.UpsertRfLink(Me, A, 2f, "traceroute", DateTime.UtcNow.AddDays(-30));
        var ev = db.GetLinkEvidence(Me);
        Assert.NotNull(ev[A].LastDirectAt);
        Assert.Equal(2f, ev[A].DirectSnr);
        Assert.Null(ev[A].HeardUsAt);
        Assert.Null(ev[A].LastRfAt);
    }
}
