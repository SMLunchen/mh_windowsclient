using System.Text;
using Google.Protobuf;
using Meshtastic.Protobufs;
using MeshhessenClient.Models;
using ModelNodeInfo = MeshhessenClient.Models.NodeInfo;

namespace MeshhessenClient.Services;

/// <summary>
/// Ports of firmware modules the client could configure but whose packets it dropped: Paxcounter (34), the
/// texts of detection sensor (10), alert (11) and range test (66), and Mesh Beacon offers (37).
/// </summary>
public partial class MeshtasticProtocolService
{
    // ── Paxcounter (port 34) ─────────────────────────────────────────────────

    /// <summary>A node reported its Paxcounter counts: the periodic broadcast or the answer to
    /// "Request info, Paxcounter". The counts are stored as sensor metrics pax_wifi / pax_ble.</summary>
    public event EventHandler<PaxcountReading>? PaxcountReceived;

    private void HandlePaxcounterPacket(MeshPacket packet, Data data)
    {
        // A request aimed at us carries an empty Paxcount and want_response: the firmware answers it. It is
        // no reading (it would be stored as "0 devices").
        if (data.WantResponse && data.RequestId == 0) return;

        Paxcount pax;
        try { pax = Paxcount.Parser.ParseFrom(data.Payload); }
        catch (Exception ex)
        {
            Logger.Error($"[Pax] undecodable report from !{packet.From:x8}: {ex.Message}");
            return;
        }

        var heardAt = PacketHeardAt(packet);
        try { _db?.InsertEnvironmentTelemetry(packet.From, heardAt.ToUniversalTime(), EnvironmentMetricInfo.ExtractPaxcount(pax)); }
        catch (Exception ex) { Logger.Error($"TelemetryDB paxcount insert failed: {ex.Message}"); }

        // The answer to a request of ours: the request is done, a late NAK for it says nothing any more.
        if (data.RequestId != 0) TakeTrackedRequest(data.RequestId);

        ModelNodeInfo? node = null;
        bool fire;
        lock (_dataLock)
        {
            if (_knownNodes.TryGetValue(packet.From, out var known) && !(known.PaxAt > heardAt))
            {
                known.PaxWifi = pax.Wifi;
                known.PaxBle = pax.Ble;
                known.PaxAt = heardAt;
                node = known;
            }
            fire = !_isInitializing;
        }
        Logger.Info($"[Pax] !{packet.From:x8}: {pax.Wifi} Wi-Fi, {pax.Ble} BLE devices" +
                    (data.RequestId != 0 ? " (answer to a request)" : ""));
        if (!fire) return;
        if (node != null) NodeInfoReceived?.Invoke(this, node);
        PaxcountReceived?.Invoke(this, new PaxcountReading(packet.From, pax.Wifi, pax.Ble, pax.Uptime, heardAt, data.RequestId != 0));
    }

    // ── Texts of modules: detection sensor (10), alert (11), range test (66) ──

    /// <summary>The marker a module text is shown with in the chat, e.g. "[Range test]". Port names stay as
    /// the firmware calls them when the dictionaries are not loaded.</summary>
    public static string ModuleTextLabel(PortNum port)
    {
        var (key, fallback) = port switch
        {
            PortNum.DetectionSensorApp => ("StrPxMsgDetectionSensor", "[Detection sensor]"),
            PortNum.AlertApp           => ("StrPxMsgAlert", "[Alert]"),
            PortNum.RangeTestApp       => ("StrPxMsgRangeTest", "[Range test]"),
            _                          => ("", ""),
        };
        if (key.Length == 0) return string.Empty;
        return System.Windows.Application.Current?.TryFindResource(key) as string ?? fallback;
    }

    /// <summary>
    /// The text a module packet is shown as: its marker, then what the module sent. An ALERT_APP text is an
    /// alarm by its port, so it gets the bell character in front, which the message intake treats like any
    /// other message with a bell (sound, animation, bell mark) and takes out of the text again.
    /// </summary>
    public static string ModuleText(PortNum port, string text)
    {
        string label = ModuleTextLabel(port);
        string shown = label.Length > 0 ? $"{label} {text}" : text;
        return port == PortNum.AlertApp && !shown.Contains('\u0007') ? "\u0007" + shown : shown;
    }

    /// <summary>
    /// Detection sensor, alert and range test send plain text on ports of their own. The client configures
    /// all three modules and showed none of what they send. Like the Android app they become messages in the
    /// chat of their channel (or the direct chat), marked with what they are.
    /// </summary>
    private void HandleModuleTextPacket(MeshPacket packet, Data data)
    {
        try
        {
            string text = Encoding.UTF8.GetString(data.Payload.ToByteArray());
            var asText = data.Clone();
            asText.Portnum = PortNum.TextMessageApp;
            asText.Payload = ByteString.CopyFromUtf8(ModuleText(data.Portnum, text));
            var shown = packet.Clone();
            shown.Decoded = asText;
            Logger.Debug($"[MSG] {data.Portnum} text from !{packet.From:x8} shown as a message");
            HandleTextMessage(shown, asText);
        }
        catch (Exception ex)
        {
            Logger.Error($"Module text handling failed ({data.Portnum}): {ex.Message}");
        }
    }

    // ── Mesh Beacon (port 37) ────────────────────────────────────────────────

    /// <summary>Another node's Mesh Beacon was heard: an invitation to its mesh (channel, region, preset)
    /// and/or a short text. Raised for every beacon; <see cref="MeshBeaconOffer.IsNew"/> tells the first one
    /// of an offer in this session from its periodic repeats.</summary>
    public event EventHandler<MeshBeaconOffer>? MeshBeaconOfferReceived;

    private readonly HashSet<string> _seenBeaconOffers = new();   // guarded by itself

    private void HandleMeshBeaconPacket(MeshPacket packet, Data data)
    {
        // Our own beacon, handed back to the client: not an invitation.
        if (packet.From == 0 || (_myNodeId != 0 && packet.From == _myNodeId)) return;

        MeshBeacon beacon;
        try { beacon = MeshBeacon.Parser.ParseFrom(data.Payload); }
        catch (Exception ex)
        {
            Logger.Error($"[Beacon] undecodable beacon from !{packet.From:x8}: {ex.Message}");
            return;
        }

        var channel = beacon.OfferChannel;   // null when the beacon carries no offer
        ModemPreset? preset = beacon.HasOfferPreset ? beacon.OfferPreset : null;
        uint? slot = beacon.HasOfferFrequencySlot ? beacon.OfferFrequencySlot : null;

        string fromName = ModelNodeInfo.DefaultName(packet.From);
        bool joined = false, initializing;
        lock (_dataLock)
        {
            if (_knownNodes.TryGetValue(packet.From, out var node) && !ModelNodeInfo.IsPlaceholderName(node.Name, packet.From))
                fromName = node.Name;
            if (channel != null)
            {
                var offeredKey = channel.Psk?.ToByteArray() ?? Array.Empty<byte>();
                bool haveChannel = _tempChannels.Any(c => c.Role != ChannelRole.Disabled && c.Settings != null
                    && string.Equals(c.Settings.Name ?? "", channel.Name ?? "", StringComparison.Ordinal)
                    && (c.Settings.Psk?.ToByteArray() ?? Array.Empty<byte>()).AsSpan().SequenceEqual(offeredKey));
                var lora = _currentLoRaConfig;
                bool sameRadio = lora != null
                    && (beacon.OfferRegion == Region.Unset || beacon.OfferRegion == lora.Region)
                    && (preset == null || (lora.UsePreset && preset == lora.ModemPreset))
                    && (slot == null || slot == lora.ChannelNum);
                joined = haveChannel && sameRadio;
            }
            initializing = _isInitializing;
        }

        // The key stays out of the offer's identity string as text: only its hash is kept in memory.
        string offerKey = $"{packet.From:x8}|{channel?.Name}|" +
                          (channel?.Psk is { Length: > 0 } psk ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(psk.ToByteArray()), 0, 8) : "") +
                          $"|{beacon.OfferRegion}|{preset}|{slot}|{beacon.Message}";
        // A beacon from the backlog of the handshake raises no event, so it must not use up "new" either.
        bool isNew;
        lock (_seenBeaconOffers) { isNew = initializing ? !_seenBeaconOffers.Contains(offerKey) : _seenBeaconOffers.Add(offerKey); }

        var heardAt = PacketHeardAt(packet);
        var offer = new MeshBeaconOffer(packet.From, fromName, beacon.Message ?? string.Empty, channel,
            beacon.OfferRegion, preset, slot, packet.RxSnr, packet.RxRssi, heardAt, joined, isNew);

        // Never the key: name, region and preset identify the offer well enough for the log.
        Logger.Write(isNew ? LogLevel.Info : LogLevel.Debug,
            $"[Beacon] !{packet.From:x8} ({fromName}) " +
            (channel != null
                ? $"offers channel '{channel.Name}', region {beacon.OfferRegion}, preset {preset?.ToString() ?? "not told"}" +
                  (slot != null ? $", slot {slot}" : "") + (joined ? " (already joined)" : "")
                : "sent a beacon without a channel offer") +
            (string.IsNullOrEmpty(beacon.Message) ? "" : $": \"{beacon.Message}\""));

        if (initializing) return;
        try { MeshBeaconOfferReceived?.Invoke(this, offer); }
        catch (Exception ex) { Logger.Error($"MeshBeaconOfferReceived handler failed: {ex.Message}"); }
    }
}
