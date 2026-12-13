namespace MeshhessenClient.Models;

/// <summary>How a node reaches us, from OUR OWN evidence (see <see cref="NodeInfo.Link"/>).</summary>
public enum LinkClass
{
    /// <summary>Nothing heard over our radio and no MQTT copy either (e.g. a NodeDB row with unknown hops).</summary>
    Unknown,
    /// <summary>Only ever arrived via MQTT within the memory window.</summary>
    MqttOnly,
    /// <summary>Heard over our own radio, relayed (or the device reports a relayed RF contact).</summary>
    Rf,
    /// <summary>Direct RF neighbour: we heard it with 0 hops, or it reports hearing us directly.</summary>
    Direct,
}

public class NodeInfo
{
    /// <summary>Meshtastic-style placeholder name for a node we have no NodeInfo for:
    /// "Meshtastic abcd" where abcd = last 4 hex digits of the node id (as in the apps).</summary>
    public static string DefaultName(uint nodeId) => $"Meshtastic {nodeId & 0xFFFF:x4}";

    /// <summary>True for every name that only stands in for a missing NodeInfo: empty, "Unknown",
    /// "!abcdef12", the old client placeholder "Node-abcdef12" and the Meshtastic-style default
    /// "Meshtastic abcd". Such a name must never overwrite a real one (node list, chat sender,
    /// DM sidebar) — that is how a known node turned back into "Node-xxxx" after a reconnect.</summary>
    public static bool IsPlaceholderName(string? name, uint nodeId)
    {
        if (string.IsNullOrWhiteSpace(name) || name == "Unknown") return true;
        if (name.StartsWith('!')) return true;
        if (name.Equals($"Node-{nodeId:x4}", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals($"Node-{nodeId:x8}", StringComparison.OrdinalIgnoreCase)) return true;
        return name.Equals(DefaultName(nodeId), StringComparison.OrdinalIgnoreCase);
    }

    public string Name { get; set; } = "Unknown";
    public string ShortName { get; set; } = string.Empty;
    public string LongName { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Distance { get; set; } = "-";
    public string Snr { get; set; } = "-";
    public string Rssi { get; set; } = "-";
    /// <summary>Battery column text, always derived from <see cref="BatteryValue"/> so list, tile and LED can
    /// never disagree: "87%", "🔌" for external power (the firmware reports level 101 when a node is plugged in
    /// or has no battery at all), "-" when nothing is known. It used to be a separate string that a NodeInfo
    /// packet without metrics reset to "-" and that showed external power as "101%".</summary>
    public string Battery => BatteryValue switch
    {
        null    => "-",
        > 100f  => "🔌",
        var v   => $"{v:F0}%",
    };
    public string LastSeen { get; set; } = "-";
    public DateTime? LastSeenDateTime { get; set; }
    public uint NodeId { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int? Altitude { get; set; }
    /// <summary>Position precision_bits as reported (32 = full precision; lower = the
    /// node deliberately truncates its position, e.g. 13 bits ≈ ±3 km). Null = unknown.</summary>
    public int? PositionPrecisionBits { get; set; }
    public float? GroundSpeed { get; set; }  // m/s
    public float? GroundTrack { get; set; }  // degrees 0–360 (0=North, clockwise)
    public string ColorHex { get; set; } = string.Empty;  // Empty = no color, otherwise #RRGGBB
    public string Note { get; set; } = string.Empty;      // User note

    /// <summary>Free-text status the node broadcast via the StatusMessage module
    /// (port 36, FW 2.7.20+). Empty = none set / cleared.</summary>
    public string Status { get; set; } = string.Empty;
    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);
    public bool IsPinned { get; set; }                    // Pinned to top of node list
    public bool IsFavorite { get; set; }                  // Marked as favorite (synced with device)
    public string HardwareModel { get; set; } = string.Empty;
    public bool PkiKeyKnown { get; set; }
    /// <summary>The node signs its broadcasts with XEdDSA (device NodeDB flag has_xeddsa_signed, FW 2.8, or a
    /// packet of it the radio verified while we were connected). Sticky, like the firmware's own bit.</summary>
    public bool SignsPackets { get; set; }
    /// <summary>The user compared this node's key by hand (device NodeDB flag is_key_manually_verified,
    /// set by the firmware's key verification). The device drops it when the key changes.</summary>
    public bool KeyVerified { get; set; }
    public string PkiKeyIcon => (PkiKeyKnown ? (KeyVerified ? "🔐" : "🔑") : "") + (SignsPackets ? "🔏" : "");
    public string SignalTrendColor { get; set; } = string.Empty;  // "" | "#4CAF50" | "#FFC107" | "#F44336"

    // Live values for 3-dot node-list indicators (set when packets/telemetry arrive)
    public float? SnrValue     { get; set; }  // most recent rx_snr from this node
    public float? BatteryValue { get; set; }  // most recent battery_level (%) from this node

    // ── Link evidence ───────────────────────────────────────────────────
    // What the LAST packet looked like — shown as such in the SNR column ("7,5", "2 Hops", "MQTT", "? Hops")…
    public bool IsViaMqtt   { get; set; }   // last packet arrived via MQTT
    public int? HopsToReach { get; set; }   // hop count of last received packet (null = unknown)

    // …and what OUR OWN radio and database remember about the node. Filters, the map's neighbour lines and the
    // signal colours follow this memory (see Link), not the last packet: a single copy that arrived via MQTT or a
    // relay no longer demotes a neighbour, and a node that was only in reach for a while rotates out after
    // RfMemory. Restored from telemetry.db on connect, kept current by every packet.
    public DateTime? DirectNeighborAt  { get; set; }  // last packet WE heard with 0 hops, not MQTT, real RSSI
    public float?    DirectNeighborSnr { get; set; }  // rx_snr of that packet
    public DateTime? LastRfAt          { get; set; }  // last packet heard over our own radio, any hop count (not MQTT, real RSSI)
    public int?      LastRfHops        { get; set; }  // hop count of that packet (null = unknown)
    public DateTime? LastMqttAt        { get; set; }  // last packet that reached us via MQTT
    public DateTime? HeardUsDirectAt   { get; set; }  // the node reported hearing US directly (its NeighborInfo list, a traceroute leg)
    public float?    HeardUsSnr        { get; set; }  // its SNR of us from that report

    /// <summary>Device NodeDB flag (firmware 2.8+): a packet from the node reached the device over LoRa (not
    /// via MQTT, any hop count) on the LoRa slot the radio is currently on. Null = the connected firmware
    /// doesn't report it (pre-2.8) — then nothing is shown. RF evidence, not a hop criterion.</summary>
    public bool? HeardOnCurrentLora { get; set; }
    public bool ShowRfHeard => HeardOnCurrentLora == true;

    /// <summary>Device NodeDB flag: the firmware drops every packet from this node at the router
    /// (admin set_ignored_node, "Ignore" in the Android app). Hidden from the list unless asked for.</summary>
    public bool IsIgnored { get; set; }

    /// <summary>How long an RF contact keeps counting for <see cref="Link"/>. A node that was only in reach
    /// for a while and now arrives via MQTT alone rotates out of "direct"/"RF" after this time.</summary>
    public static TimeSpan RfMemory { get; set; } = TimeSpan.FromHours(48);

    private static bool Fresh(DateTime? t) => t.HasValue && DateTime.Now - t.Value <= RfMemory;

    /// <summary>Link class from our own evidence: packets we heard ourselves (direct = 0 hops, not MQTT, real
    /// RSSI), the node's own report of hearing us (NeighborInfo list / traceroute leg, only accepted for nodes we
    /// hear over RF), and — so the first start after an upgrade isn't blind — the device NodeDB's last-packet
    /// view when it is recent. An unknown hop count never counts as direct, as in the Android app; a copy that
    /// came via MQTT never creates RF evidence.</summary>
    public LinkClass Link
    {
        get
        {
            bool deviceRecent = !IsViaMqtt && Fresh(LastSeenDateTime);
            if (Fresh(DirectNeighborAt) || Fresh(HeardUsDirectAt) || (deviceRecent && HopsToReach == 0))
                return LinkClass.Direct;
            if (Fresh(LastRfAt) || (deviceRecent && (HopsToReach > 0 || HeardOnCurrentLora == true)))
                return LinkClass.Rf;
            if (IsViaMqtt || Fresh(LastMqttAt))
                return LinkClass.MqttOnly;
            return LinkClass.Unknown;
        }
    }

    /// <summary>"Direct link" for the node-list filter, the map's neighbour lines and the signal colours.</summary>
    public bool IsDirectLink => Link == LinkClass.Direct;

    /// <summary>Tooltip of the SNR column / tile hop row: which evidence puts the node in its link class.</summary>
    public string LinkTooltip
    {
        get
        {
            var parts = new List<string>();
            switch (Link)
            {
                case LinkClass.Direct:
                    if (Fresh(DirectNeighborAt))
                        parts.Add(string.Format(Loc("StrLinkDirectHeard"), Age(DirectNeighborAt), SnrText(DirectNeighborSnr)));
                    else if (!IsViaMqtt && HopsToReach == 0)
                        parts.Add(string.Format(Loc("StrLinkDirectDevice"), Age(LastSeenDateTime)));
                    if (Fresh(HeardUsDirectAt))
                        parts.Add(string.Format(Loc("StrLinkHeardUs"), Age(HeardUsDirectAt), SnrText(HeardUsSnr)));
                    break;
                case LinkClass.Rf:
                    bool own = Fresh(LastRfAt);
                    var hops = own ? LastRfHops : HopsToReach;
                    parts.Add(string.Format(Loc("StrLinkRf"), Age(own ? LastRfAt : LastSeenDateTime), hops?.ToString() ?? "?"));
                    break;
                case LinkClass.MqttOnly:
                    var lastRf = Later(DirectNeighborAt, LastRfAt);
                    parts.Add(lastRf.HasValue
                        ? string.Format(Loc("StrLinkMqttOnlyLastRf"), Age(lastRf))
                        : Loc("StrLinkMqttOnly"));
                    break;
                default:
                    parts.Add(Loc("StrLinkUnknown"));
                    break;
            }
            if (IsViaMqtt && Link != LinkClass.MqttOnly) parts.Add(Loc("StrLinkLastViaMqtt"));
            else if (HopsToReach is null && !IsViaMqtt) parts.Add(Loc("StrLinkHopsUnknown"));
            parts.Add(string.Format(Loc("StrLinkMemory"), (int)RfMemory.TotalHours));
            return string.Join("\n", parts);
        }
    }

    private static DateTime? Later(DateTime? a, DateTime? b) =>
        a.HasValue && b.HasValue ? (a > b ? a : b) : a ?? b;

    private static string SnrText(float? snr) => snr.HasValue ? snr.Value.ToString("F1") : "–";

    private static string Age(DateTime? t)
    {
        if (!t.HasValue) return "–";
        var d = DateTime.Now - t.Value;
        if (d.TotalMinutes < 1) return Loc("StrLinkAgeNow");
        if (d.TotalMinutes < 60) return string.Format(Loc("StrLinkAgeMin"), (int)d.TotalMinutes);
        if (d.TotalHours < 48) return string.Format(Loc("StrLinkAgeH"), (int)d.TotalHours);
        return string.Format(Loc("StrLinkAgeD"), (int)d.TotalDays);
    }

    private static string Loc(string key) =>
        System.Windows.Application.Current?.TryFindResource(key) as string ?? key;

    // Device role and additional fields from proto
    public string Role { get; set; } = string.Empty;   // Config.DeviceConfig.Role name
    public float? BatteryVoltage { get; set; }          // from DeviceMetrics.voltage

    // Environment telemetry (updated on each EnvironmentMetrics packet)
    public float? Temperature         { get; set; }
    public float? RelativeHumidity    { get; set; }
    public float? BarometricPressure  { get; set; }

    // ── Tile-view computed helpers ──────────────────────────────────────
    public static bool ShowSignalColors { get; set; } = true;
    public static bool FancyColorful    { get; set; } = true;

    // Role is stored as the C# proto enum name ("ClientMute", "Router") but was
    // historically matched as SCREAMING_SNAKE ("CLIENT_MUTE") — normalize so both
    // spellings work (fixes IsInfrastructure never matching PascalCase values).
    private static string NormalizeRole(string role)
    {
        if (string.IsNullOrEmpty(role)) return string.Empty;
        var sb = new System.Text.StringBuilder(role.Length + 4);
        for (int i = 0; i < role.Length; i++)
        {
            if (i > 0 && char.IsUpper(role[i]) && char.IsLower(role[i - 1])) sb.Append('_');
            sb.Append(char.ToUpperInvariant(role[i]));
        }
        return sb.ToString();
    }

    public bool IsInfrastructure =>
        NormalizeRole(Role) is "ROUTER" or "ROUTER_CLIENT" or "REPEATER" or "ROUTER_LATE";

    public string TimeAgoDisplay => LastSeenDateTime switch
    {
        null                                                    => "-",
        DateTime dt when (DateTime.Now - dt).TotalSeconds < 60 => "gerade",
        DateTime dt when (DateTime.Now - dt).TotalMinutes < 60 => $"{(int)(DateTime.Now - dt).TotalMinutes} min",
        DateTime dt when (DateTime.Now - dt).TotalHours   < 24 => $"{(int)(DateTime.Now - dt).TotalHours} h",
        DateTime dt                                             => $"{(int)(DateTime.Now - dt).TotalDays} d",
    };

    public string PkiStatusIcon  => PkiKeyKnown ? "🔑" : "🔓";
    public string PkiStatusColor => PkiKeyKnown ? "#4CAF50" : "#FFC107";

    // Tile color: node color wins; SNR colour only for a direct RF neighbour (own memory, see Link)
    public string TileColor =>
        !string.IsNullOrEmpty(ColorHex) ? ColorHex :
        (FancyColorful && ShowSignalColors && IsDirectLink && !string.IsNullOrEmpty(SignalQualityColor)) ? SignalQualityColor :
        "#546E7A";

    // Gradient color helpers: red (-20 dB) → yellow (0 dB) → green (+10 dB)
    // Shared with MessageItem for per-message signal display.
    public static string SnrToColor(float snr)  => SignalGradient(Math.Clamp((snr + 20f) / 30f, 0f, 1f));
    public static string RssiToColor(int rssi)  => SignalGradient(Math.Clamp((rssi + 130f) / 50f, 0f, 1f));

    private static string SignalGradient(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        int r, g, b;
        if (t < 0.5f) { float u = t * 2f;       r=(int)(244+(255-244)*u); g=(int)( 67+(193- 67)*u); b=(int)(54+(7 -54)*u); }
        else           { float u = (t-0.5f)*2f;  r=(int)(255+( 76-255)*u); g=(int)(193+(175-193)*u); b=(int)( 7+(80- 7)*u); }
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    public string SnrGradientColor =>
        SnrValue.HasValue
            ? SignalGradient(Math.Clamp((SnrValue.Value + 20f) / 30f, 0f, 1f))
            : "#9E9E9E";

    public string RssiGradientColor
    {
        get
        {
            if (!int.TryParse(Rssi.Replace(" ", ""), out int rssi) || rssi == 0) return "#9E9E9E";
            return SignalGradient(Math.Clamp((rssi + 130f) / 50f, 0f, 1f));
        }
    }

    // Link-quality (SNR/RSSI) of the LAST packet is meaningful only when it was our own direct reception:
    // 0 hops and not via MQTT. Unknown hop count is not direct (a relayed packet's values are the last hop's).
    public bool ShowLinkQuality => HopsToReach == 0 && !IsViaMqtt;

    public bool HasTelemetry => Temperature.HasValue || RelativeHumidity.HasValue || BarometricPressure.HasValue;
    // BatteryLevel > 100 in Meshtastic firmware signals external power
    public bool IsPowered    => BatteryValue.HasValue && BatteryValue > 100f;
    public bool HasBattery   => BatteryValue.HasValue;
    public bool HasDistance  => Distance != "-" && !string.IsNullOrEmpty(Distance);
    public bool HasAltitude  => Altitude.HasValue && Altitude != 0;
    public bool HasVoltage   => BatteryVoltage.HasValue && BatteryVoltage > 0f;
    public bool HasHops      => HopsToReach.HasValue;
    public bool HasSnr       => Snr != "-" && !string.IsNullOrEmpty(Snr);
    public bool HasRssi      => Rssi != "-" && !string.IsNullOrEmpty(Rssi);

    // Signal quality label for tile hop row
    public string SignalQualityLabel => SnrValue switch
    {
        null   => string.Empty,
        >= 0f  => "Good",
        >= -5f => "Fair",
        _      => "Weak"
    };

    public string AltitudeDisplay =>
        HasAltitude ? $"↑ {Altitude} m" : string.Empty;

    public string RoleDisplay => NormalizeRole(Role) switch
    {
        "CLIENT"         => "Client",
        "CLIENT_MUTE"    => "Client Mute",
        "ROUTER"         => "Router",
        "ROUTER_CLIENT"  => "Router+Client",
        "REPEATER"       => "Repeater",
        "TRACKER"        => "Tracker",
        "SENSOR"         => "Sensor",
        "TAK"            => "TAK",
        "CLIENT_HIDDEN"  => "Hidden",
        "LOST_AND_FOUND" => "L&F",
        "ROUTER_LATE"    => "Router Late",
        "CLIENT_BASE"    => "Client Base",
        _                => Role,
    };

    // Avatar background: node colour → signal quality colour of a direct RF neighbour → neutral.
    // Same gate as TileColor (Link == Direct): a relayed packet's RxSnr is the last hop's SNR,
    // an MQTT copy carries none — SnrValue only ever holds our own direct measurement.
    public string AvatarColor =>
        !string.IsNullOrEmpty(ColorHex) ? ColorHex :
        (ShowSignalColors && IsDirectLink && !string.IsNullOrEmpty(SignalQualityColor)) ? SignalQualityColor :
        "#546E7A";

    // Status dot colour based on how recently the node was last heard
    public string LastSeenStatusColor => LastSeenDateTime switch
    {
        null                                                          => "#9E9E9E",
        DateTime dt when (DateTime.Now - dt).TotalMinutes < 15       => "#4CAF50",
        DateTime dt when (DateTime.Now - dt).TotalHours   < 2        => "#8BC34A",
        DateTime dt when (DateTime.Now - dt).TotalHours   < 24       => "#FFC107",
        _                                                             => "#9E9E9E"
    };

    // Truncated ShortName for avatar circle (max 4 chars)
    public string AvatarLabel => ShortName?.Length > 4 ? ShortName[..4] : ShortName ?? "?";

    // SNR display (also shown in list view SNR column) — always the LAST packet's path:
    //   MQTT + direct HF history → last 0-hop HF SNR + " / MQTT"
    //   MQTT only               → "MQTT"
    //   0-hop direct HF         → SNR value
    //   multi-hop HF            → "N Hops"  (SNR = last link only, not meaningful)
    //   unknown hops            → "? Hops"  (hop_start missing — not direct, so no signal value either)
    // LinkTooltip explains the classification behind it.
    public string SnrDisplay
    {
        get
        {
            if (IsViaMqtt)
                return DirectNeighborSnr.HasValue
                    ? $"{DirectNeighborSnr.Value:F1} / MQTT"
                    : "MQTT";
            if (HopsToReach > 0)
                return $"{HopsToReach} Hop{(HopsToReach == 1 ? "" : "s")}";
            if (HopsToReach is null)
                return "? Hops";
            return Snr;
        }
    }

    // RSSI shown whenever it's meaningful for OUR link to the node — i.e. the last packet was our own
    // direct reception. Mirrors SnrDisplay so SNR and RSSI appear together.
    public string RssiDisplay => ShowLinkQuality && HasRssi ? Rssi : string.Empty;

    public string SignalQualityColor => SnrValue switch
    {
        null   => string.Empty,
        >= 5f  => "#4CAF50",
        >= -5f => "#FFC107",
        _      => "#F44336"
    };

    public string BatteryStatusColor => BatteryValue switch
    {
        null    => string.Empty,
        >= 50f  => "#4CAF50",
        >= 20f  => "#FFC107",
        _       => "#F44336"
    };
}
