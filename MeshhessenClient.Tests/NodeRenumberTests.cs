using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Rules = MeshhessenClient.Models.NodeIdentityRules;

namespace MeshhessenClient.Tests;

/// <summary>
/// Firmware 2.8 derives the node number from the public key (my_node_num = crc32(public_key)): a node gets a
/// new number with the 2.7 → 2.8 upgrade, a factory reset or a new key. The client follows it — a known key
/// under its key-derived ("canonical") number takes the old number's history along, the old number is retired
/// and may not come back as a ghost; a number that merely copies somebody's key moves nothing. Our own device
/// is followed through the local link (a second my_info) and its factory device id.
/// </summary>
public class NodeRenumberTests : IDisposable
{
    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;
    private const uint Me = 0x11, OldA = 0x1234ABCD, Stranger = 0x0BADF00D;

    private static readonly byte[] KeyA = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] KeyB = Enumerable.Range(60, 32).Select(i => (byte)i).ToArray();
    private static readonly uint NewA = Rules.CanonicalNodeNum(KeyA);

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_renum_{Guid.NewGuid():N}.db");
    private readonly string _msgPath = Path.Combine(Path.GetTempPath(), $"mh_renum_msg_{Guid.NewGuid():N}.db");
    private readonly string _csv = Path.Combine(Path.GetTempPath(), $"mh_renum_{Guid.NewGuid():N}.csv");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbPath, _msgPath, _csv })
            try { File.Delete(f); } catch { /* best effort */ }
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

    private static User UserOf(uint num, string longName, byte[]? key) => new()
    {
        Id = $"!{num:x8}", LongName = longName, ShortName = longName.Length >= 3 ? longName[..3].ToUpperInvariant() : longName,
        PublicKey = key != null ? ByteString.CopyFrom(key) : ByteString.Empty,
    };

    /// <summary>A row of the connected device's NodeDB.</summary>
    private static FromRadio Row(uint num, string longName, byte[]? key) =>
        new() { NodeInfo = new NodeInfo { Num = num, User = UserOf(num, longName, key) } };

    /// <summary>A NodeInfo packet heard on the mesh.</summary>
    private static FromRadio UserPacket(uint from, string longName, byte[] key) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = 0xFFFFFFFF, Id = 9, HopStart = 3, HopLimit = 1, RxSnr = 2f, RxRssi = -95,
            Decoded = new Data { Portnum = PortNum.NodeinfoApp, Payload = UserOf(from, longName, key).ToByteString() },
        },
    };

    private (MeshtasticProtocolService svc, FakeConnectionService fake, NodeKeyService keys, List<NodeRenumbered> moves)
        NewService(TelemetryDatabaseService? db = null, uint myNum = Me, byte[]? deviceId = null)
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        var keys = new NodeKeyService(_csv);
        svc.SetNodeKeyService(keys);
        if (db != null) svc.SetDatabase(db);
        var moves = new List<NodeRenumbered>();
        svc.NodeRenumbered += (_, m) => moves.Add(m);
        var myInfo = new MyNodeInfo { MyNodeNum = myNum };
        if (deviceId != null) myInfo.DeviceId = ByteString.CopyFrom(deviceId);
        fake.Receive(Frame(new FromRadio { MyInfo = myInfo }));
        return (svc, fake, keys, moves);
    }

    // ── Rules ────────────────────────────────────────────────────────────────

    [Fact]
    public void Crc32_is_the_firmwares_crc32Buffer()
    {
        // CRC-32/ISO-HDLC check value (zlib, ErriezCRC32): "123456789" → 0xCBF43926
        Assert.Equal(0xCBF43926u, Rules.Crc32(System.Text.Encoding.ASCII.GetBytes("123456789")));
        Assert.Equal(0u, Rules.Crc32(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void A_move_needs_the_same_key_and_the_key_derived_number()
    {
        Assert.True(Rules.IsCanonical(NewA, KeyA));
        Assert.False(Rules.IsCanonical(OldA, KeyA));
        Assert.True(Rules.IsRenumbering(NewA, OldA, KeyA));
        Assert.False(Rules.IsRenumbering(Stranger, OldA, KeyA));     // claims the key, is not its CRC
        Assert.False(Rules.IsRenumbering(NewA, NewA, KeyA));         // nothing moved
        Assert.False(Rules.IsRenumbering(NewA, 0, KeyA));            // nothing stored before
        Assert.False(Rules.IsCanonical(Rules.Crc32(new byte[32]), new byte[32]));   // all-zero filler is no key
        Assert.Equal(0u, Rules.CanonicalNodeNum(new byte[16]));
    }

    [Fact]
    public void Device_ids_that_cannot_tell_devices_apart_are_not_used()
    {
        Assert.True(Rules.IsUsableDeviceId(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
        Assert.False(Rules.IsUsableDeviceId(null));
        Assert.False(Rules.IsUsableDeviceId(new byte[16]));                               // zeroed (lockdown)
        Assert.False(Rules.IsUsableDeviceId(Enumerable.Repeat((byte)0xFF, 16).ToArray())); // no unique id
        Assert.False(Rules.IsUsableDeviceId(new byte[] { 1, 2 }));
    }

    [Fact]
    public void Node_settings_move_without_overwriting_what_the_new_number_has()
    {
        var notes = new Dictionary<uint, string> { [OldA] = "old note" };
        Assert.True(Rules.MoveNodeSetting(notes, OldA, NewA));
        Assert.Equal("old note", notes[NewA]);
        Assert.False(notes.ContainsKey(OldA));

        var colors = new Dictionary<uint, string> { [OldA] = "#111111", [NewA] = "#222222" };
        Assert.True(Rules.MoveNodeSetting(colors, OldA, NewA));
        Assert.Equal("#222222", colors[NewA]);                       // the new number's own choice stays
        Assert.False(Rules.MoveNodeSetting(colors, OldA, NewA));     // nothing left to move
    }

    // ── Other nodes: recognised by their key ─────────────────────────────────

    [Fact]
    public void A_node_reappearing_under_its_key_derived_number_takes_its_history_along()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        db.InsertPacketRx(OldA, 1, DateTime.UtcNow.AddHours(-2), snr: 6f, rssi: -85, hopCount: 0, wantAck: false);
        db.UpsertRfLink(Me, OldA, 6f, "rx", DateTime.UtcNow.AddHours(-2));
        var (svc, fake, keys, moves) = NewService(db);

        fake.Receive(Frame(Row(OldA, "Alice", KeyA)));               // still listed under the old number
        var alice = svc.GetKnownNodes()[OldA];
        Assert.Empty(moves);

        fake.Receive(Frame(Row(NewA, "Alice", KeyA)));               // …and now under crc32(key)

        var move = Assert.Single(moves);
        Assert.Equal((OldA, NewA, "Alice"), (move.OldId, move.NewId, move.Name));
        Assert.True(move.ByKey);
        Assert.False(move.IsOwnNode);

        var known = svc.GetKnownNodes();
        Assert.False(known.ContainsKey(OldA));
        Assert.Same(alice, known[NewA]);                             // same object: UI rows follow by themselves
        Assert.Equal(NewA, alice.NodeId);
        Assert.Equal($"!{NewA:x8}", alice.Id);

        Assert.Null(keys.GetPublicKey(OldA));                        // the key belongs to the new number
        Assert.Equal(Convert.ToBase64String(KeyA), keys.GetPublicKey(NewA));

        var evidence = db.GetLinkEvidence(Me);                       // telemetry.db re-filed
        Assert.False(evidence.ContainsKey(OldA));
        Assert.NotNull(evidence[NewA].LastDirectAt);
        Assert.Equal(NewA, db.GetRetiredNodes()[OldA].NewId);
        Assert.Equal(NewA, svc.ResolveRetiredNode(OldA));
    }

    [Fact]
    public void The_retired_number_does_not_come_back_until_another_key_uses_it()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake, _, moves) = NewService(db);
        fake.Receive(Frame(Row(OldA, "Alice", KeyA)));
        fake.Receive(Frame(Row(NewA, "Alice", KeyA)));
        Assert.Single(moves);

        fake.Receive(Frame(Row(OldA, "Alice", KeyA)));               // the device's stale row, same key
        fake.Receive(Frame(Row(OldA, "Alice", null)));               // …or a keyless ghost of it
        fake.Receive(Frame(UserPacket(OldA, "Alice", KeyA)));        // …or a late NodeInfo packet
        Assert.False(svc.GetKnownNodes().ContainsKey(OldA));
        Assert.Single(moves);

        // A fresh service on the same database still knows the number is retired.
        var (svc2, fake2, _, moves2) = NewService(db);
        fake2.Receive(Frame(Row(OldA, "Alice", KeyA)));
        Assert.False(svc2.GetKnownNodes().ContainsKey(OldA));
        Assert.Empty(moves2);

        // A different key under the old number is another node: it is admitted again.
        fake2.Receive(Frame(Row(OldA, "Bob", KeyB)));
        Assert.Equal("Bob", svc2.GetKnownNodes()[OldA].Name);
        Assert.False(db.GetRetiredNodes().ContainsKey(OldA));
    }

    [Fact]
    public void A_number_that_only_copies_a_key_moves_nothing()
    {
        var (svc, fake, keys, moves) = NewService();
        fake.Receive(Frame(Row(OldA, "Alice", KeyA)));

        fake.Receive(Frame(UserPacket(Stranger, "Mallory", KeyA)));   // Alice's key, but not its CRC

        Assert.Empty(moves);
        Assert.Equal("Alice", svc.GetKnownNodes()[OldA].Name);
        Assert.Equal(Convert.ToBase64String(KeyA), keys.GetPublicKey(OldA));
    }

    [Fact]
    public void A_nodeinfo_packet_under_the_key_derived_number_moves_the_node_too()
    {
        var (svc, fake, _, moves) = NewService();
        fake.Receive(Frame(Row(OldA, "Alice", KeyA)));

        fake.Receive(Frame(UserPacket(NewA, "Alice", KeyA)));         // heard on the mesh after her upgrade

        Assert.Single(moves);
        Assert.False(svc.GetKnownNodes().ContainsKey(OldA));
        Assert.Equal("Alice", svc.GetKnownNodes()[NewA].Name);
    }

    [Fact]
    public void Both_rows_present_fold_into_the_new_one()
    {
        var (svc, fake, _, moves) = NewService();
        fake.Receive(Frame(Row(OldA, "Alice", KeyA)));
        svc.GetKnownNodes()[OldA].DirectNeighborAt = DateTime.Now.AddMinutes(-5);
        svc.GetKnownNodes()[OldA].DirectNeighborSnr = 7.5f;
        // The new number is already in the list without a key (e.g. heard by a text message first).
        fake.Receive(Frame(Row(NewA, "", null)));
        Assert.Empty(moves);

        fake.Receive(Frame(Row(NewA, "Alice", KeyA)));

        Assert.Single(moves);
        var node = svc.GetKnownNodes()[NewA];
        Assert.False(svc.GetKnownNodes().ContainsKey(OldA));
        Assert.Equal(7.5f, node.DirectNeighborSnr);                  // our link memory came along
        Assert.Equal("Alice", node.Name);
    }

    // ── Our own device ───────────────────────────────────────────────────────

    [Fact]
    public void Own_node_moving_within_a_session_is_followed()
    {
        var (svc, fake, _, moves) = NewService();
        fake.Receive(Frame(Row(Me, "Home", KeyA)));
        var own = svc.GetKnownNodes()[Me];
        DeviceInfoHolder? announced = null;
        svc.DeviceInfoReceived += (_, d) => announced = new DeviceInfoHolder(d.NodeId, d.LongName);

        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = NewA } }));   // firmware re-announces

        var move = Assert.Single(moves);
        Assert.Equal((Me, NewA), (move.OldId, move.NewId));
        Assert.True(move.IsOwnNode);
        Assert.False(move.ByKey);
        Assert.Equal(NewA, svc.GetMyNodeId());
        Assert.Same(own, svc.GetKnownNodes()[NewA]);
        Assert.False(svc.GetKnownNodes().ContainsKey(Me));
        SpinWait.SpinUntil(() => announced != null, TimeSpan.FromSeconds(2));
        Assert.Equal(new DeviceInfoHolder(NewA, "Home"), announced);  // the UI learns the new number, name kept
    }

    private sealed record DeviceInfoHolder(uint NodeId, string LongName);

    [Fact]
    public void Own_device_is_followed_by_its_device_id_across_connections()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var deviceId = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 1, 2, 3, 4 };
        db.InsertPacketRx(Me, 1, DateTime.UtcNow.AddHours(-1), snr: 0f, rssi: 0, hopCount: null, wantAck: false);

        var (_, _, _, first) = NewService(db, myNum: Me, deviceId: deviceId);
        Assert.Empty(first);                                          // first sighting: just remembered
        Assert.Equal(Me, db.GetDeviceNodeNum("deadbeef01020304"));

        var (svc2, _, _, second) = NewService(db, myNum: NewA, deviceId: deviceId);   // new key → new number
        var move = Assert.Single(second);
        Assert.Equal((Me, NewA), (move.OldId, move.NewId));
        Assert.True(move.IsOwnNode);
        Assert.Equal(NewA, db.GetDeviceNodeNum("deadbeef01020304"));
        Assert.Equal(NewA, svc2.ResolveRetiredNode(Me));

        var (_, _, _, other) = NewService(db, myNum: Stranger, deviceId: new byte[] { 9, 8, 7, 6, 5, 4, 3, 2 });
        Assert.Empty(other);                                          // another device is not a move
    }

    // ── Stores ───────────────────────────────────────────────────────────────

    [Fact]
    public void Telemetry_db_keeps_the_newer_row_where_both_numbers_have_one()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t = DateTime.UtcNow;
        db.UpsertRfLink(Me, OldA, 3f, "rx", t.AddHours(-1));         // old number: fresher
        db.UpsertRfLink(Me, NewA, 1f, "rx", t.AddHours(-5));         // new number: older
        db.UpsertRfLink(OldA, Me, 2f, "neighborinfo", t.AddHours(-3));
        db.UpsertNodeIdentity(new TelemetryDatabaseService.NodeIdentity(OldA, "ALI", "Alice", "HELTEC_V3", "Client"));

        int changed = db.MigrateNodeId(OldA, NewA, Convert.ToBase64String(KeyA));

        Assert.True(changed > 0);
        var ev = db.GetLinkEvidence(Me);
        Assert.False(ev.ContainsKey(OldA));
        Assert.Equal(3f, ev[NewA].DirectSnr);                        // the fresher measurement survived
        Assert.NotNull(ev[NewA].HeardUsAt);
        Assert.Equal("Alice", db.GetNodeIdentities()[NewA].LongName);
        Assert.False(db.GetNodeIdentities().ContainsKey(OldA));
        Assert.Equal(0, db.MigrateNodeId(OldA, OldA, ""));
    }

    [Fact]
    public void A_chain_of_moves_points_at_the_newest_number()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        const uint Mid = 0x22222222, Last = 0x33333333;
        db.MigrateNodeId(OldA, Mid, "k");
        db.MigrateNodeId(Mid, Last, "k");
        var retired = db.GetRetiredNodes();
        Assert.Equal(Last, retired[OldA].NewId);
        Assert.Equal(Last, retired[Mid].NewId);
        Assert.False(retired.ContainsKey(Last));
    }

    [Fact]
    public void Messages_follow_the_node_in_the_message_database()
    {
        var db = new MessageDatabaseService(_msgPath);
        var received = new MeshhessenClient.Models.MessageItem { Id = 1, FromId = OldA, ToId = Me, Message = "hi", From = "Alice" };
        var sent = new MeshhessenClient.Models.MessageItem { Id = 2, FromId = Me, ToId = OldA, Message = "hello", From = "Me" };
        db.Insert(received, 0, "", partnerId: OldA);
        db.Insert(sent, 0, "", partnerId: OldA);

        Assert.Equal(4, db.RemapNode(OldA, NewA));                   // sender + partner, recipient + partner

        Assert.Empty(db.LoadSince(0, partnerId: OldA));
        var rows = db.LoadSince(0, partnerId: NewA);
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => r.FromId == NewA && r.ToId == Me);
        Assert.Contains(rows, r => r.FromId == Me && r.ToId == NewA);
    }

    [Fact]
    public void Key_store_finds_and_renames_entries()
    {
        var keys = new NodeKeyService(_csv);
        keys.CheckAndUpdate(OldA, "ALI", "Alice", KeyA, PskMismatchAction.Warn);
        keys.CheckAndUpdate(Stranger, "BOB", "Bob", KeyB, PskMismatchAction.Warn);

        Assert.Equal(new[] { OldA }, keys.FindNodesByKey(KeyA, exceptNodeId: NewA));
        Assert.Empty(keys.FindNodesByKey(KeyA, exceptNodeId: OldA));

        keys.Rename(OldA, NewA);
        Assert.Null(keys.GetEntry(OldA));
        Assert.Equal("Alice", keys.GetEntry(NewA)!.LongName);
        Assert.True(keys.Remove(Stranger));
        Assert.False(keys.Remove(Stranger));

        var reloaded = new NodeKeyService(_csv);                     // persisted
        Assert.Equal(Convert.ToBase64String(KeyA), reloaded.GetPublicKey(NewA));
        Assert.Null(reloaded.GetPublicKey(Stranger));
    }

    [Fact]
    public void Dashboards_follow_the_node()
    {
        var json = """
        {
          "dashboards": [
            { "Name": "Home", "Widgets": [
                { "Id": "w1", "Type": "line", "Metric": "snr", "NodeIds": [305441741, 17], "Days": 7, "Title": "SNR", "Threshold": "NaN" },
                { "Id": "w2", "Type": "stat", "Metric": "battery", "NodeIds": [17], "Days": 1, "Title": "Batt" } ] }
          ],
          "refreshSeconds": 30,
          "futureSetting": { "keep": true }
        }
        """;
        var updated = MeshhessenClient.Models.DashboardStore.RemapNodeInJson(json, 305441741 /* 0x1234ABCD */, NewA);

        Assert.NotNull(updated);
        Assert.DoesNotContain("305441741", updated);
        Assert.Contains(NewA.ToString(), updated);
        Assert.Contains("futureSetting", updated);                   // unknown parts pass through
        Assert.Contains("\"NaN\"", updated);
        Assert.Null(MeshhessenClient.Models.DashboardStore.RemapNodeInJson(json, 4711, NewA));   // nothing to do
    }
}
