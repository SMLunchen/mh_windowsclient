using System.Text.RegularExpressions;
using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using ProtoNodeInfo = Meshtastic.Protobufs.NodeInfo;

namespace MeshhessenClient.Tests;

/// <summary>
/// What telemetry.db records about a packet: WHEN (the time our node heard it — rx_time — not the moment the
/// client processes it, so a backlog delivered after connecting keeps its real times), WHAT (every Telemetry
/// variant, not only device / environment / soil-water / local stats) and WHOSE (what our own node hands the
/// client was not received from anybody and is no reception).
/// </summary>
public class TelemetryStorageTests : IDisposable
{
    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;
    private const uint Me = 0x11, A = 0xA1;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_tstore_{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    private static byte[] Frame(FromRadio fr)
    {
        var payload = fr.ToByteArray();
        var frame = new byte[4 + payload.Length];
        frame[0] = Start1;
        frame[1] = Start2;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        Array.Copy(payload, 0, frame, 4, payload.Length);
        return frame;
    }

    private static (MeshtasticProtocolService svc, FakeConnectionService fake) Setup(TelemetryDatabaseService db)
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        svc.SetDatabase(db);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        fake.Receive(Frame(new FromRadio
        {
            NodeInfo = new ProtoNodeInfo { Num = A, User = new User { Id = "!000000a1", ShortName = "AAA", LongName = "Node A" } },
        }));
        return (svc, fake);
    }

    private static uint Unix(DateTime local) => (uint)new DateTimeOffset(local).ToUnixTimeSeconds();

    [Fact]
    public void Traceroute_ViaMqttIsNotTheSameAsArrivedOverMqtt()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var results = new List<MeshhessenClient.Models.TracerouteResult>();
        svc.TracerouteReceived += (_, r) => results.Add(r);

        FromRadio Reply(uint id, bool viaMqtt, MeshPacket.Types.TransportMechanism transport)
        {
            var route = new RouteDiscovery();
            route.SnrTowards.Add(12); route.SnrBack.Add(0);
            return new FromRadio
            {
                Packet = new MeshPacket
                {
                    From = A, To = Me, Id = id, ViaMqtt = viaMqtt, TransportMechanism = transport,
                    Decoded = new Data { Portnum = PortNum.TracerouteApp, RequestId = 77, Payload = route.ToByteString() },
                },
            };
        }

        // via_mqtt only says the reply passed MQTT somewhere on its way. Here it came in by radio.
        fake.Receive(Frame(Reply(501, viaMqtt: true, MeshPacket.Types.TransportMechanism.TransportLora)));
        // Here the firmware says it arrived over MQTT: only that proves the last segment.
        fake.Receive(Frame(Reply(502, viaMqtt: true, MeshPacket.Types.TransportMechanism.TransportMqtt)));
        // Firmware before 2.7.5 reports no transport: nothing is proven.
        fake.Receive(Frame(Reply(503, viaMqtt: true, MeshPacket.Types.TransportMechanism.TransportInternal)));

        Assert.Equal(3, results.Count);
        Assert.All(results, r => Assert.True(r.IsViaMqtt));
        Assert.False(results[0].ArrivedViaMqtt);
        Assert.True(results[1].ArrivedViaMqtt);
        Assert.False(results[2].ArrivedViaMqtt);
        Assert.Equal(MeshhessenClient.Models.RelayBearer.Unknown, results[2].ArrivalBearer);

        // The last segment of the way back (raw SNR 0): confirmed only with the transport, suspected otherwise.
        Assert.Equal(MeshhessenClient.Models.TraceSegmentKind.MqttSuspected,
            MeshhessenClient.Models.TracerouteResult.SegmentKind(0, results[0].ArrivedViaMqtt));
        Assert.Equal(MeshhessenClient.Models.TraceSegmentKind.MqttConfirmed,
            MeshhessenClient.Models.TracerouteResult.SegmentKind(0, results[1].ArrivedViaMqtt));
    }

    [Fact]
    public async Task OwnLocalStats_AreRequestedFromTheNodeItself_AndTheAnswerIsAnnounced()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        int announced = 0;
        svc.OwnLocalStatsReceived += (_, _) => announced++;

        await svc.RequestOwnLocalStatsAsync();

        // To the node itself: the firmware answers such a packet locally, it never goes on air.
        var sent = ToRadio.Parser.ParseFrom(fake.Written[^1].AsSpan(4).ToArray()).Packet;
        Assert.Equal(Me, sent.From);
        Assert.Equal(Me, sent.To);
        Assert.Equal(PortNum.TelemetryApp, sent.Decoded.Portnum);
        Assert.True(sent.Decoded.WantResponse);
        Assert.Equal(Telemetry.VariantOneofCase.LocalStats, Telemetry.Parser.ParseFrom(sent.Decoded.Payload).VariantCase);

        // The answer of our node, and for comparison the LocalStats of somebody else.
        FromRadio Stats(uint from) => new()
        {
            Packet = new MeshPacket
            {
                From = from, To = Me, Id = 900 + from,
                Decoded = new Data
                {
                    Portnum = PortNum.TelemetryApp,
                    Payload = new Telemetry { LocalStats = new LocalStats { NumPacketsRx = 500, NumPacketsRxBad = 60, NoiseFloor = -101 } }.ToByteString(),
                },
            },
        };
        fake.Receive(Frame(Stats(A)));
        Assert.Equal(0, announced);
        fake.Receive(Frame(Stats(Me)));
        Assert.Equal(1, announced);

        db.OwnNodeId = Me;
        Assert.Equal(-101f, db.GetRadioHealth(7).NoiseFloorNow);
    }

    /// <summary>A packet heard directly over the radio at <paramref name="heard"/>.</summary>
    private static FromRadio Heard(uint from, DateTime heard, PortNum port, ByteString payload, uint id) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = 0xFFFFFFFF, Id = id, HopStart = 3, HopLimit = 3, RxSnr = 6.5f, RxRssi = -88,
            RxTime = Unix(heard),
            Decoded = new Data { Portnum = port, Payload = payload },
        },
    };

    private static ByteString DeviceTelemetry(uint battery) =>
        new Telemetry { DeviceMetrics = new DeviceMetrics { BatteryLevel = battery, Voltage = 3.9f } }.ToByteString();

    private static bool Near(DateTime? actual, DateTime expected, int seconds = 5) =>
        actual.HasValue && Math.Abs((actual.Value - expected).TotalSeconds) < seconds;

    // ── When ─────────────────────────────────────────────────────────────────

    [Fact]
    public void A_backlog_is_filed_under_the_time_it_was_heard()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var fiveHoursAgo = DateTime.Now.AddHours(-5);

        fake.Receive(Frame(Heard(A, fiveHoursAgo, PortNum.TelemetryApp, DeviceTelemetry(80), id: 1)));
        fake.Receive(Frame(Heard(A, fiveHoursAgo.AddMinutes(1), PortNum.PositionApp,
            new Position { LatitudeI = 500000000, LongitudeI = 80000000, Altitude = 120 }.ToByteString(), id: 2)));

        // telemetry.db: the reading, the reception and the direct link all carry the heard time
        var battery = Assert.Single(db.GetTimeSeries(new[] { A }, "battery", days: 2));
        Assert.True(Near(battery.Timestamp, fiveHoursAgo), $"telemetry stamped {battery.Timestamp}");
        Assert.True(Near(db.GetFirstSeen(A), fiveHoursAgo), $"packet_rx stamped {db.GetFirstSeen(A)}");
        Assert.True(Near(db.GetLinkEvidence(Me)[A].LastDirectAt, fiveHoursAgo.AddMinutes(1)));

        // …and so does the live link memory: a contact from five hours ago is not a contact "now"
        var node = svc.GetKnownNodes()[A];
        Assert.True(Near(node.LastRfAt, fiveHoursAgo.AddMinutes(1)), $"LastRfAt {node.LastRfAt}");
        Assert.True(Near(node.DirectNeighborAt, fiveHoursAgo.AddMinutes(1)));
    }

    [Fact]
    public void A_late_old_packet_does_not_pull_a_fresher_contact_back()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var now = DateTime.Now;

        fake.Receive(Frame(Heard(A, now.AddSeconds(-10), PortNum.TelemetryApp, DeviceTelemetry(80), id: 1)));
        fake.Receive(Frame(Heard(A, now.AddHours(-3), PortNum.TelemetryApp, DeviceTelemetry(90), id: 2)));

        Assert.True(Near(svc.GetKnownNodes()[A].DirectNeighborAt, now.AddSeconds(-10)));
        Assert.True(Near(db.GetLinkEvidence(Me)[A].LastDirectAt, now.AddSeconds(-10)));
        Assert.Equal(2, db.GetTimeSeries(new[] { A }, "battery", days: 1).Count);   // both readings are history
    }

    [Fact]
    public void Rf_link_rows_only_move_forward()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var now = DateTime.UtcNow;
        db.UpsertRfLink(Me, A, 5f, "rx", now);
        db.UpsertRfLink(Me, A, 1f, "rx", now.AddHours(-3));          // an older observation arriving late

        var ev = db.GetLinkEvidence(Me)[A];
        Assert.Equal(5f, ev.DirectSnr);
        Assert.True(Near(ev.LastDirectAt, now.ToLocalTime()));

        db.UpsertRfLink(Me, A, 7f, "rx", now.AddMinutes(1));         // a newer one updates both
        Assert.Equal(7f, db.GetLinkEvidence(Me)[A].DirectSnr);
    }

    [Fact]
    public void A_packet_without_a_usable_time_is_filed_under_now()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (_, fake) = Setup(db);
        var noClock = Heard(A, DateTime.Now, PortNum.TelemetryApp, DeviceTelemetry(70), id: 1);
        noClock.Packet.RxTime = 0;
        fake.Receive(Frame(noClock));
        Assert.True(Near(Assert.Single(db.GetTimeSeries(new[] { A }, "battery", days: 1)).Timestamp, DateTime.Now));
    }

    // ── Whose ────────────────────────────────────────────────────────────────

    [Fact]
    public void What_our_own_node_hands_the_client_is_stored_but_is_no_reception()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (_, fake) = Setup(db);
        // The firmware's phone-only device telemetry: from our own node, no RSSI, no hop fields.
        fake.Receive(Frame(new FromRadio
        {
            Packet = new MeshPacket
            {
                From = Me, To = 0xFFFFFFFF, Id = 5, RxTime = Unix(DateTime.Now),
                Decoded = new Data { Portnum = PortNum.TelemetryApp, Payload = DeviceTelemetry(64) },
            },
        }));

        Assert.Single(db.GetTimeSeries(new[] { Me }, "battery", days: 1));   // the reading is kept
        Assert.Null(db.GetFirstSeen(Me));                                     // packet_rx has no row for us
    }

    [Fact]
    public void Receptions_filed_under_our_own_number_by_older_versions_are_removed_on_connect()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        db.InsertPacketRx(Me, 1, DateTime.UtcNow.AddDays(-1), snr: 0f, rssi: 0, hopCount: null, wantAck: false);
        db.InsertPacketRx(Me, 2, DateTime.UtcNow.AddHours(-2), snr: 0f, rssi: 0, hopCount: null, wantAck: false);
        db.InsertPacketRx(A, 3, DateTime.UtcNow.AddHours(-2), snr: 4f, rssi: -90, hopCount: 0, wantAck: false);

        Setup(db);

        Assert.Null(db.GetFirstSeen(Me));
        Assert.NotNull(db.GetFirstSeen(A));                                   // other nodes are untouched
        Assert.Equal(0, db.DeleteOwnPacketRx(Me));
        Assert.Equal(0, db.DeleteOwnPacketRx(0));
    }

    // ── What ─────────────────────────────────────────────────────────────────

    private static double Value(TelemetryDatabaseService db, string metric) =>
        Assert.Single(db.GetTimeSeries(new[] { A }, metric, days: 1)).Value;

    [Fact]
    public void Air_quality_power_health_and_host_readings_are_stored()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (_, fake) = Setup(db);
        var now = DateTime.Now;
        uint id = 10;
        void Send(Telemetry t) => fake.Receive(Frame(Heard(A, now, PortNum.TelemetryApp, t.ToByteString(), id++)));

        Send(new Telemetry { AirQualityMetrics = new AirQualityMetrics { Pm25Standard = 12, Pm100Standard = 20, Co2 = 815, PmVocIdx = 104f, Pm10Standard = 0 } });
        Send(new Telemetry { PowerMetrics = new PowerMetrics { Ch1Voltage = 12.4f, Ch1Current = -350f, Ch3Voltage = 5.01f } });
        Send(new Telemetry { HealthMetrics = new HealthMetrics { HeartBpm = 61, SpO2 = 98, Temperature = 36.6f } });
        Send(new Telemetry { HostMetrics = new HostMetrics { UptimeSeconds = 7200, FreememBytes = 512UL * 1048576, Diskfree1Bytes = 20_000_000_000, Load1 = 150, Load5 = 80, Load15 = 20 } });
        Send(new Telemetry { EnvironmentMetrics = new EnvironmentMetrics { Temperature = 21.5f, Voltage = 4.02f, Current = 85f } });

        Assert.Equal(12, Value(db, "pm25_standard"));
        Assert.Equal(20, Value(db, "pm100_standard"));
        Assert.Equal(815, Value(db, "co2"));
        Assert.Equal(104, Value(db, "voc_idx"), 3);
        Assert.Equal(0, Value(db, "pm10_standard"));                 // a reported zero is clean air, not "missing"
        Assert.Equal(12.4, Value(db, "ch1_voltage"), 3);
        Assert.Equal(-350, Value(db, "ch1_current"), 3);             // negative = charging
        Assert.Equal(5.01, Value(db, "ch3_voltage"), 3);
        Assert.Empty(db.GetTimeSeries(new[] { A }, "ch2_voltage", days: 1));
        Assert.Equal(61, Value(db, "heart_bpm"));
        Assert.Equal(98, Value(db, "spo2"));
        Assert.Equal(36.6, Value(db, "body_temperature"), 3);
        Assert.Equal(2.0, Value(db, "host_uptime"), 3);              // hours
        Assert.Equal(512, Value(db, "host_freemem"));                // MB
        Assert.Equal(20.0, Value(db, "host_diskfree1"), 3);          // GB
        Assert.Equal(1.5, Value(db, "host_load1"), 3);               // the wire carries load × 100
        Assert.Equal(21.5, Value(db, "temperature"), 3);
        Assert.Equal(4.02, Value(db, "sensor_voltage"), 3);          // an environment sensor's own supply
        Assert.Equal(85, Value(db, "sensor_current"), 3);
    }

    [Fact]
    public void The_current_reading_of_a_node_merges_its_telemetry_variants()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t = DateTime.UtcNow;
        db.InsertEnvironmentTelemetry(A, t.AddHours(-9), new Dictionary<string, double> { ["humidity"] = 99 });       // too old
        db.InsertEnvironmentTelemetry(A, t.AddMinutes(-40), new Dictionary<string, double> { ["temperature"] = 18.0 });
        db.InsertEnvironmentTelemetry(A, t.AddMinutes(-10), new Dictionary<string, double> { ["temperature"] = 21.5 });
        db.InsertEnvironmentTelemetry(A, t, new Dictionary<string, double> { ["pm25_standard"] = 12 });               // newest row

        var reading = Assert.Single(db.GetLatestEnvironmentPerNode());

        Assert.Equal(12, reading.Values["pm25_standard"]);
        Assert.Equal(21.5, reading.Values["temperature"]);           // newest value of each metric, not just the last row
        Assert.False(reading.Values.ContainsKey("humidity"));        // outside the window before the newest row
        Assert.True(Near(reading.Timestamp, t.ToLocalTime()));
    }

    // ── Telemetry window: sensor tab and request buttons (#129) ──

    [Fact]
    public void The_sensor_tab_lists_every_reported_value_with_its_own_time_and_spread()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t = DateTime.UtcNow;
        db.InsertEnvironmentTelemetry(A, t.AddDays(-9), new Dictionary<string, double> { ["temperature"] = -3.0 });     // outside 7 days
        db.InsertEnvironmentTelemetry(A, t.AddHours(-5), new Dictionary<string, double> { ["temperature"] = 3.0, ["humidity"] = 60 });
        db.InsertEnvironmentTelemetry(A, t.AddMinutes(-20), new Dictionary<string, double> { ["temperature"] = 5.0, ["humidity"] = 53 });
        db.InsertEnvironmentTelemetry(A, t.AddMinutes(-5), new Dictionary<string, double> { ["pm25_standard"] = 12 });  // newest row, other variant
        db.InsertEnvironmentTelemetry(0xB2, t, new Dictionary<string, double> { ["temperature"] = 30.0 });              // another node

        var week = db.GetSensorSummary(A, 7);
        var temp = week.Single(s => s.Metric.Key == "temperature");
        Assert.Equal(5.0, temp.Latest);
        Assert.True(Near(temp.LatestAt, t.AddMinutes(-20).ToLocalTime()));
        Assert.Equal((3.0, 5.0, 4.0, 2), (temp.Min, temp.Max, temp.Avg, temp.Count));
        Assert.Equal(12, week.Single(s => s.Metric.Key == "pm25_standard").Latest);
        Assert.Equal(EnvMetricGroup.AirQuality, week.Single(s => s.Metric.Key == "pm25_standard").Metric.Group);
        Assert.Equal(3, week.Count);                                                       // nothing the node never sent

        Assert.Equal(-3.0, db.GetSensorSummary(A, 0).Single(s => s.Metric.Key == "temperature").Min);   // 0 = whole history
        Assert.Empty(db.GetSensorSummary(0xC3, 7));

        // the table of the tab: dew point after humidity, as the Android app shows it for 5 °C and 53 %
        var rows = TelemetryWindow.SensorRows(week, EnvMetricGroup.Environment, key => key);
        Assert.Equal(new[] { "StrEnvTemperature", "StrEnvHumidity", "StrEnvDewPoint" }, rows.Select(r => r.Label));
        Assert.StartsWith("-3", rows[2].Latest);
        Assert.Equal("–", rows[2].Avg);
        Assert.Single(TelemetryWindow.SensorRows(week, EnvMetricGroup.AirQuality, key => key));
        Assert.Equal("–", TelemetryWindow.SensorRows(week, EnvMetricGroup.AirQuality, key => key)[0].Min);   // one reading has no spread
        Assert.Empty(TelemetryWindow.SensorRows(week, EnvMetricGroup.Host, key => key));
    }

    [Fact]
    public void Dew_point_follows_the_magnus_formula_and_refuses_values_without_meaning()
    {
        Assert.Equal(-3.8, EnvironmentMetricInfo.DewPoint(5, 53)!.Value, 1);
        Assert.Equal(20.0, EnvironmentMetricInfo.DewPoint(20, 100)!.Value, 1);            // saturated air
        Assert.Equal(9.3, EnvironmentMetricInfo.DewPoint(20, 50)!.Value, 1);
        Assert.Null(EnvironmentMetricInfo.DewPoint(20, 0));
        Assert.Null(EnvironmentMetricInfo.DewPoint(20, 130));
        Assert.Null(EnvironmentMetricInfo.DewPoint(-80, 50));
    }

    [Fact]
    public void A_request_counts_as_answered_only_by_a_row_newer_than_before()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var before = DateTime.UtcNow.AddMinutes(-30);
        Assert.Null(db.GetNewestTelemetryTime(A, "environment_telemetry"));
        Assert.Null(db.GetNewestTelemetryTime(A, "sqlite_master"));                        // not one of the tables
        db.InsertEnvironmentTelemetry(A, before, new Dictionary<string, double> { ["temperature"] = 4.0 });
        var baseline = db.GetNewestTelemetryTime(A, "environment_telemetry");
        Assert.True(Near(baseline, before.ToLocalTime()));

        Assert.False(TelemetryWindow.IsAnswered(baseline, db.GetNewestTelemetryTime(A, "environment_telemetry")));
        Assert.False(TelemetryWindow.IsAnswered(null, null));                              // nothing before, nothing now
        db.InsertEnvironmentTelemetry(A, DateTime.UtcNow, new Dictionary<string, double> { ["temperature"] = 4.5 });
        Assert.True(TelemetryWindow.IsAnswered(baseline, db.GetNewestTelemetryTime(A, "environment_telemetry")));
        Assert.True(TelemetryWindow.IsAnswered(null, db.GetNewestTelemetryTime(A, "environment_telemetry")));   // first row ever

        // the neighbour table a node reported: rows it observed, not rows others observed of it
        Assert.Null(db.GetNewestTelemetryTime(A, "neighborinfo"));
        db.UpsertRfLink(A, 0xB2, 4.5f, "neighborinfo", DateTime.UtcNow);
        Assert.NotNull(db.GetNewestTelemetryTime(A, "neighborinfo"));
        Assert.Null(db.GetNewestTelemetryTime(0xB2, "neighborinfo"));

        // The firmware takes one Telemetry packet from the client every 10 s (PhoneAPI.cpp, TEN_SECONDS_MS):
        // every telemetry button waits out that pause, the neighbour table is a packet of another kind.
        Assert.True(TelemetryWindow.TelemetryGapSeconds > 10);
        foreach (var tag in new[] { "DeviceMetrics", "EnvironmentMetrics", "AirQualityMetrics", "PowerMetrics", "LocalStats", "HostMetrics" })
            Assert.True(TelemetryWindow.SharesTelemetryLimit(tag));
        Assert.False(TelemetryWindow.SharesTelemetryLimit("NeighborInfo"));
    }

    // ── Registry ─────────────────────────────────────────────────────────────

    [Fact]
    public void Registry_keys_and_columns_are_unique_and_do_not_shadow_other_series()
    {
        var all = EnvironmentMetricInfo.All;
        Assert.Equal(all.Count, all.Select(m => m.Key.ToLowerInvariant()).Distinct().Count());
        var stored = EnvironmentMetricInfo.EnvOnly;
        Assert.Equal(stored.Count, stored.Select(m => m.Column.ToLowerInvariant()).Distinct().Count());
        // Keys the time-series query resolves to other tables must stay free
        foreach (var taken in new[] { "battery", "voltage", "channel_util", "air_tx_util", "hop_count", "packet_count", "rx_bad", "tx_relay" })
            Assert.DoesNotContain(stored, m => m.Key == taken);
        Assert.All(stored, m => Assert.Matches("^[a-z0-9_]+$", m.Column));   // columns go into SQL verbatim
    }

    [Fact]
    public void Only_values_that_describe_a_place_are_map_overlays()
    {
        var overlay = EnvironmentMetricInfo.OverlayMetrics.Select(m => m.Key).ToHashSet();
        Assert.Contains("temperature", overlay);
        Assert.Contains("pm25_standard", overlay);
        Assert.Contains("co2", overlay);
        Assert.Contains("snr", overlay);
        Assert.DoesNotContain("ch1_current", overlay);
        Assert.DoesNotContain("heart_bpm", overlay);
        Assert.DoesNotContain("host_load1", overlay);
        Assert.DoesNotContain("pm_temperature", overlay);            // a sensor's own secondary value

        Assert.True(EnvironmentMetricInfo.HasOverlayValue(new[] { "host_load1", "co2" }));
        Assert.False(EnvironmentMetricInfo.HasOverlayValue(new[] { "host_load1", "ch1_voltage" }));
    }

    [Theory]
    [InlineData("Strings.de.xaml")]
    [InlineData("Strings.en.xaml")]
    public void Every_metric_has_a_label(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        var text = File.ReadAllText(Path.Combine(dir!.FullName, "MeshhessenClient", "Resources", file));
        var keys = Regex.Matches(text, @"x:Key=""(StrEnv[A-Za-z0-9]+)""").Select(m => m.Groups[1].Value).ToHashSet();
        var missing = EnvironmentMetricInfo.All.Where(m => !keys.Contains(m.LabelKey)).Select(m => m.LabelKey).ToList();
        Assert.True(missing.Count == 0, $"{file}: missing " + string.Join(", ", missing));
    }
}
