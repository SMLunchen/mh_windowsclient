using System.Collections.ObjectModel;
using System.ComponentModel;

namespace MeshhessenClient.Models;

/// <summary>Delivery state of an outgoing (own) message.</summary>
public enum SendState
{
    None,       // incoming message — no status shown
    Sending,    // handed to the radio, waiting for confirmation
    Sent,       // queued/broadcast without error (no per-recipient ack expected)
    Relayed,    // a relay's implicit ack: the packet is travelling the mesh, the recipient has not confirmed yet
    Delivered,  // recipient ACKed (DM) / implicit ack (broadcast)
    Failed,     // send threw, NAK, or no ack before timeout → offer resend
}

public class MessageItem : INotifyPropertyChanged
{
    public string Time { get; set; } = string.Empty;

    // Sortable timestamp for chronological ordering of the chat (received = the packet's rx_time, i.e. when
    // OUR node heard it — the firmware back-dates packets it queued for the phone while no app was connected,
    // so a connect backlog keeps its real times, as in the Android app; own = send time; DB-restored = the
    // stored time). Defaults to construction time so a message without an explicit value still sorts sensibly.
    public DateTime SortTime { get; set; } = DateTime.Now;

    /// <summary>Radio rx_time in unix seconds when the stamp is plausible, otherwise 0.
    /// A missing or reset clock must not be treated as "heard just now".</summary>
    public long RxUnix { get; set; }

    /// <summary>Chat time label: "HH:mm" today, "Gestern HH:mm" yesterday, "dd.MM. HH:mm" before that.</summary>
    public static string FormatTime(DateTime dt)
    {
        var today = DateTime.Today;
        if (dt.Date == today) return dt.ToString("HH:mm");
        if (dt.Date == today.AddDays(-1)) return $"{Loc("StrTimeYesterday")} {dt:HH:mm}";
        return dt.ToString("dd.MM. HH:mm");
    }

    /// <summary>Insert <paramref name="msg"/> into a time-ordered list at the right
    /// position (ascending SortTime). Scans from the end, so appending the newest
    /// message is O(1).</summary>
    public static void InsertByTime(System.Collections.Generic.IList<MessageItem> list, MessageItem msg)
    {
        int i = list.Count;
        while (i > 0 && list[i - 1].SortTime > msg.SortTime) i--;
        list.Insert(i, msg);
    }

    // Observable: an "Unknown" sender is updated to the real name once the node's
    // NodeInfo arrives (retroactive resolution in the chat).
    private string _from = string.Empty;
    public string From
    {
        get => _from;
        set { _from = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(From))); }
    }

    private string _message = string.Empty;
    // Observable: a PKI DM shown as an encrypted placeholder is updated in place
    // once the sender's key arrives (retroactive decryption).
    public string Message
    {
        get => _message;
        set { _message = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Message))); }
    }

    public string Channel { get; set; } = string.Empty; // Channel Index (legacy, display string)
    public uint ChannelIndex { get; set; }              // raw channel index the packet arrived on

    // Observable: resolved from the current channel list, so a message shown before the
    // channels arrived (e.g. DB backlog on connect) updates from "Kanal N" to the real name.
    private string _channelName = string.Empty;
    public string ChannelName
    {
        get => _channelName;
        set { _channelName = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChannelName))); }
    }
    public uint FromId { get; set; }
    public uint ToId { get; set; }
    public uint Id { get; set; } // Packet ID (for reactions)

    private bool _isEncrypted = false;
    public bool IsEncrypted
    {
        get => _isEncrypted;
        set
        {
            _isEncrypted = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEncrypted)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanRetryDecrypt)));
        }
    }

    // Ciphertext of an undecryptable PKI DM, kept so the message can be decrypted
    // later — this session, or after a restart (persisted alongside the message) —
    // once the sender's public key arrives. Null for normal/decrypted messages.
    private byte[]? _pkiCipher;
    public byte[]? PkiCipher
    {
        get => _pkiCipher;
        set
        {
            _pkiCipher = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanRetryDecrypt)));
        }
    }

    /// <summary>True only when this is an encrypted DM we actually hold ciphertext
    /// for — i.e. the "request key / decrypt" action can do something.</summary>
    public bool CanRetryDecrypt => IsEncrypted && _pkiCipher is { Length: > 0 };
    public bool IsViaMqtt { get; set; } = false;
    /// <summary>A Store &amp; Forward router replayed this message from its history. Not stored: it only
    /// tells the intake to check whether an earlier session already filed the message.</summary>
    public bool IsStoreForwardReplay { get; set; }

    // Observable so a message from an "Unknown" sender updates in place once the
    // node's NodeInfo arrives.
    private string _senderShortName = string.Empty;
    public string SenderShortName
    {
        get => _senderShortName;
        set { _senderShortName = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SenderShortName))); }
    }
    private string _senderColorHex = string.Empty;
    public string SenderColorHex
    {
        get => _senderColorHex;
        set { _senderColorHex = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SenderColorHex))); }
    }
    private string _senderNote = string.Empty;
    public string SenderNote
    {
        get => _senderNote;
        set { _senderNote = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SenderNote))); }
    }
    public bool HasAlertBell { get; set; } = false;

    // Set on DMs that arrived after a sidebar hide and brought the chat back.
    // Cleared a few seconds after that chat is opened.
    private bool _highlightFresh;
    public bool HighlightFresh
    {
        get => _highlightFresh;
        set
        {
            if (_highlightFresh == value) return;
            _highlightFresh = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HighlightFresh)));
        }
    }

    private bool _isOwnMessage = false;
    public bool IsOwnMessage
    {
        get => _isOwnMessage;
        set { _isOwnMessage = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOwnMessage))); }
    }

    // Delivery state of our own outgoing messages, so the bubble can show a
    // sending/sent/delivered/failed indicator and offer a resend on failure.
    private SendState _status = SendState.None;
    public SendState Status
    {
        get => _status;
        set
        {
            _status = value;
            foreach (var p in new[] { nameof(Status), nameof(StatusGlyph), nameof(StatusColorHex),
                                      nameof(StatusTooltip), nameof(ShowStatus), nameof(CanResend),
                                      nameof(IsFailed) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
        }
    }

    /// <summary>Outcome of the firmware's Routing.ack_proof check on the ack of this
    /// message (FW 2.8.1 authenticated acks): 0 absent, 1 valid, 2 INVALID (forged/damaged),
    /// 3 no key. The firmware reports the verdict and never enforces it: it settles the packet on
    /// any ack and stops retrying, so the send state stays "Delivered" internally. What the bubble
    /// SAYS differs: an invalid proof means the acknowledgement may be forged, so whether the message
    /// arrived is unknown, and the bubble must not claim a delivery.</summary>
    private int _ackProofStatus;
    public int AckProofStatus
    {
        get => _ackProofStatus;
        set
        {
            if (_ackProofStatus == value) return;
            _ackProofStatus = value;
            foreach (var p in new[] { nameof(StatusGlyph), nameof(StatusColorHex), nameof(StatusTooltip) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
        }
    }

    private bool AckVerified => _ackProofStatus == 1;
    private bool AckForged   => _ackProofStatus == 2;

    /// <summary>Last id byte of the node whose rebroadcast produced the implicit ack (relay_node), 0 = unknown.</summary>
    public uint RelayNode { get; private set; }
    /// <summary>Routing error of the NAK that failed this message; None when it did not fail by NAK.</summary>
    public Meshtastic.Protobufs.Routing.Types.Error DeliveryError { get; private set; }
    /// <summary>Bearer the relay's copy was overheard on (implicit ack, FW 2.8.3+); Unknown on older firmware.</summary>
    public RelayBearer RelayBearer { get; private set; }

    /// <summary>" · heard on LoRa" / " · only heard via MQTT …" for the status tooltip; empty when unknown.</summary>
    private string RelayBearerSuffix => RelayBearer switch
    {
        RelayBearer.Lora => " · " + Loc("StrMsgRelayViaLora"),
        RelayBearer.Mqtt => " · " + Loc("StrMsgRelayViaMqtt"),
        RelayBearer.Udp  => " · " + Loc("StrMsgRelayViaUdp"),
        _ => string.Empty,
    };

    /// <summary>Failure text: the localized reason behind the NAK plus its wire name in brackets.</summary>
    private string FailedTooltip
    {
        get
        {
            var hint = RoutingErrorText.Hint(DeliveryError);
            var name = RoutingErrorText.WireName(DeliveryError);
            return hint.Length > 0 ? $"{Loc("StrMsgFailed")}\n{hint} [{name}]" : $"{Loc("StrMsgFailed")} [{name}]";
        }
    }

    /// <summary>Apply a routing ACK/NAK for one of our packets, with the rules of the Android app
    /// (<c>MeshDataHandlerImpl.handleAckNak</c>): only an ack from the node we ADDRESSED is a receipt
    /// (Delivered, final); any other ack — the firmware's implicit ack from our own node once a relay
    /// repeated the packet — means Relayed; a broadcast has no single recipient, so any ack delivers it.
    /// MAX_RETRANSMIT after a relay ack says nothing new (the retries only keep running when the relay
    /// was heard off LoRa, e.g. via MQTT) and is ignored; every other NAK fails the message. An update
    /// for a packet id this bubble no longer carries (superseded by a resend) is ignored, a late receipt
    /// recovers a message the timeout already failed. Returns true when the delivery state changed.</summary>
    public bool ApplyDelivery(DeliveryUpdate u)
    {
        if (!_isOwnMessage || u.PacketId != Id) return false;
        bool broadcast = ToId == 0 || ToId == 0xFFFFFFFF;
        bool receipt = u.IsAck && (broadcast || u.FromId == ToId);
        bool settled = _status == SendState.Delivered;

        // Several acks can close out one packet and only the addressed node's carries a proof: an
        // unproven later ack must not erase the verdict an earlier one established, and once settled
        // only a VALID proof is still recorded (a forged ack that arrived first keeps its flag).
        if (u.AckProofStatus != 0 && (!settled || u.AckProofStatus == 1))
            AckProofStatus = u.AckProofStatus;

        if (settled) return false;

        if (u.IsAck)
        {
            if (!receipt && u.RelayNode != 0) RelayNode = u.RelayNode;
            // The implicit ack names the bearer its copy was overheard on (FW 2.8.3+). A broadcast has only
            // implicit acks, a DM's receipt comes from the peer and says nothing about a relay. LoRa wins over
            // a copy that only came back through MQTT/UDP: once heard on the air the retries are over.
            if (broadcast || !receipt)
            {
                var bearer = u.Transport.ToRelayBearer();
                if (bearer != RelayBearer.Unknown && RelayBearer != RelayBearer.Lora) RelayBearer = bearer;
            }
            DeliveryError = Meshtastic.Protobufs.Routing.Types.Error.None;
            Status = receipt ? SendState.Delivered : SendState.Relayed;
            return true;
        }
        if (u.Error == Meshtastic.Protobufs.Routing.Types.Error.MaxRetransmit && _status == SendState.Relayed)
            return false;
        DeliveryError = u.Error;
        Status = SendState.Failed;
        return true;
    }

    /// <summary>Small status glyph for the current send state (empty for incoming messages).
    /// Plain unicode so it renders in the normal UI font: waiting / check / double-check / warning.
    /// A cryptographically verified ack adds a shield, a FORGED one a flag.</summary>
    public string StatusGlyph => _status switch
    {
        SendState.Sending   => "…",       // horizontal ellipsis (waiting)
        SendState.Sent      => "✓",       // check mark (handed to radio)
        SendState.Relayed   => "✓✓",      // double check, muted colour: relayed into the mesh, no receipt yet
        SendState.Delivered when AckVerified => "✓✓\U0001F6E1", // double check + shield
        SendState.Delivered when AckForged   => "✓‼",      // handed over, receipt disputed: no double check
        SendState.Delivered => "✓✓", // double check (acknowledged)
        SendState.Failed    => "⚠",       // warning sign (failed)
        _ => string.Empty,
    };

    /// <summary>Accent colour for the status glyph: green when delivered, red on failure
    /// or a forged ack proof, muted otherwise (incl. the relayed double check).</summary>
    public string StatusColorHex => _status switch
    {
        SendState.Delivered when AckForged => Services.DataColors.DeliveryFailed,
        SendState.Delivered => Services.DataColors.DeliveryConfirmed,
        SendState.Failed    => Services.DataColors.DeliveryFailed,
        _ => Services.DataColors.DeliveryOpen,
    };

    /// <summary>Localized tooltip for the status glyph (resolved from the string dictionaries).</summary>
    public string StatusTooltip => _status switch
    {
        SendState.Sending   => Loc("StrMsgSending"),
        SendState.Sent      => Loc("StrMsgSent"),
        SendState.Relayed when RelayNode != 0 => $"{Loc("StrMsgRelayed")} (…{RelayNode:x2}){RelayBearerSuffix}",
        SendState.Relayed   => Loc("StrMsgRelayed") + RelayBearerSuffix,
        SendState.Delivered when AckVerified         => $"{Loc("StrMsgDelivered")} – {Loc("StrMsgAckVerified")}",
        SendState.Delivered when AckForged           => Loc("StrMsgAckForged"),
        SendState.Delivered when _ackProofStatus == 3 => $"{Loc("StrMsgDelivered")} – {Loc("StrMsgAckNoKey")}",
        SendState.Delivered => Loc("StrMsgDelivered") + RelayBearerSuffix,
        SendState.Failed when DeliveryError != Meshtastic.Protobufs.Routing.Types.Error.None
                            => FailedTooltip,
        SendState.Failed    => Loc("StrMsgFailed"),
        _ => string.Empty,
    };

    private static string Loc(string key) =>
        System.Windows.Application.Current?.TryFindResource(key) as string ?? key;

    /// <summary>How a direct message was encrypted: 1 = PKI (end-to-end, X25519 + AES-CCM, only the peer can
    /// read it), 0 = channel key (readable by everyone holding that channel — the sending node had no public
    /// key for the peer), -1 = unknown (channel messages, old database rows, still-undecryptable ciphertext).
    /// A DM rides on channel index 0 either way, so the channel name never tells.</summary>
    private int _isPki = -1;
    public int IsPki
    {
        get => _isPki;
        set
        {
            _isPki = value;
            foreach (var p in new[] { nameof(IsPki), nameof(PkiGlyph), nameof(PkiTooltip), nameof(HasPkiGlyph) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
        }
    }
    /// <summary>The text @mentions our own node (#93) — badge on the bubble and its own toast.</summary>
    private bool _mentionsMe;
    public bool MentionsMe
    {
        get => _mentionsMe;
        set { _mentionsMe = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MentionsMe))); }
    }

    /// <summary>The radio verified this packet's XEdDSA signature against the sender's public key
    /// (MeshPacket.xeddsa_signed, FW 2.8): the text really comes from the node holding that key. False says
    /// nothing bad — with the default policy nobody signs, and DMs are authenticated by PKI instead.</summary>
    private bool _isSigned;
    public bool IsSigned
    {
        get => _isSigned;
        set
        {
            _isSigned = value;
            foreach (var p in new[] { nameof(IsSigned), nameof(SignedTooltip) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
        }
    }
    public string SignedGlyph => "\U0001F50F"; // 🔏
    public string SignedTooltip => _isSigned ? Loc("StrMsgSignedTooltip") : string.Empty;

    /// <summary>The sender's client marked the packet as written by automation (Data.bitfield bit 2,
    /// protobufs 2.8.4): a bot or a script, not a person. Self-reported, so it only ever informs.</summary>
    private bool _isAutomated;
    public bool IsAutomated
    {
        get => _isAutomated;
        set
        {
            _isAutomated = value;
            foreach (var p in new[] { nameof(IsAutomated), nameof(AutomatedTooltip) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
        }
    }
    public string AutomatedGlyph => "\U0001F916"; // 🤖
    public string AutomatedTooltip => _isAutomated ? Loc("StrMsgAutomatedTooltip") : string.Empty;

    public bool HasPkiGlyph => _isPki >= 0;
    public string PkiGlyph => _isPki switch { 1 => "\U0001F512", 0 => "\U0001F513", _ => string.Empty }; // 🔒 / 🔓
    public string PkiTooltip => _isPki switch
    {
        1 => Loc("StrDmPkiTooltip"),
        0 => Loc("StrDmChannelKeyTooltip"),
        _ => string.Empty,
    };

    public bool ShowStatus => _isOwnMessage && _status != SendState.None;
    public bool IsFailed => _status == SendState.Failed;
    /// <summary>The resend affordance shows only for a failed own message.</summary>
    public bool CanResend => _isOwnMessage && _status == SendState.Failed;

    // Hop count: number of relay hops the packet traversed. -1 = unknown (e.g. from DB without hop info)
    public int HopCount { get; set; } = -1;
    public bool HasHopCount => HopCount >= 0;
    public string HopCountDisplay => HopCount >= 0 ? $"↪ {HopCount}" : string.Empty;

    // Signal info — only set when we received the packet directly (0 hops, no MQTT)
    public float? RxSnr  { get; set; }
    public int?   RxRssi { get; set; }
    public bool HasSignalInfo  => RxSnr.HasValue || RxRssi.HasValue;
    public string SnrDisplay   => RxSnr.HasValue  ? $"SNR {RxSnr.Value:F1}" : string.Empty;
    public string RssiDisplay  => RxRssi.HasValue ? $"RSSI {RxRssi.Value}"  : string.Empty;
    public string SnrColorHex  => RxSnr.HasValue  ? NodeInfo.SnrToColor(RxSnr.Value)   : Services.DataColors.ScaleNone;
    public string RssiColorHex => RxRssi.HasValue ? NodeInfo.RssiToColor(RxRssi.Value) : Services.DataColors.ScaleNone;

    // Protocol-level reply (Meshtastic Data.reply_id field 7)
    public uint ReplyId { get; set; }
    public string ReplyFromName { get; set; } = string.Empty;
    public string ReplyPreview { get; set; } = string.Empty;
    public bool HasReply => ReplyId != 0;
    public string ReplyQuoteText => $"↳ {ReplyFromName}: {ReplyPreview}";

    private string _reactionsDisplay = string.Empty;
    public string ReactionsDisplay
    {
        get => _reactionsDisplay;
        set { _reactionsDisplay = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ReactionsDisplay))); }
    }

    // Tooltip listing who reacted with what, e.g. "👍  Anna, Max\n☁️  Sebastian".
    private string _reactionsTooltip = string.Empty;
    public string ReactionsTooltip
    {
        get => _reactionsTooltip;
        set { _reactionsTooltip = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ReactionsTooltip))); }
    }

    /// <summary>One line per emoji for the styled reaction tooltip (#101): the emoji as in the chip, the
    /// senders' names, most-used first.</summary>
    public sealed record ReactionLine(string Emoji, string Names, int Count);

    private List<ReactionLine> _reactionLines = new();
    public List<ReactionLine> ReactionLines
    {
        get => _reactionLines;
        private set { _reactionLines = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ReactionLines))); }
    }

    // Internal reaction storage: emoji -> list of sender node IDs
    public Dictionary<string, List<uint>> ReactionsByEmoji { get; } = new();
    // Sender node id -> display name, for the reaction tooltip.
    private readonly Dictionary<uint, string> _reactionSenderNames = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public void AddReaction(string emoji, uint senderNodeId, string senderName = "")
    {
        if (!ReactionsByEmoji.TryGetValue(emoji, out var senders))
        {
            senders = new List<uint>();
            ReactionsByEmoji[emoji] = senders;
        }
        if (!senders.Contains(senderNodeId))
            senders.Add(senderNodeId);
        if (!string.IsNullOrEmpty(senderName))
            _reactionSenderNames[senderNodeId] = senderName;

        var ordered = ReactionsByEmoji.OrderByDescending(kv => kv.Value.Count).ToList();

        // Rebuild display string (most reactions first)
        ReactionsDisplay = string.Join("  ", ordered
            .Select(kv => kv.Value.Count > 1 ? $"{kv.Key} ×{kv.Value.Count}" : kv.Key));

        // Rebuild tooltip: one line per emoji with the sender names
        string Names(List<uint> ids) => string.Join(", ", ids.Select(id =>
            _reactionSenderNames.TryGetValue(id, out var n) && !string.IsNullOrEmpty(n) ? n : $"!{id:x8}"));
        ReactionsTooltip = string.Join("\n", ordered.Select(kv => $"{kv.Key}  {Names(kv.Value)}"));
        ReactionLines = ordered.Select(kv => new ReactionLine(kv.Key, Names(kv.Value), kv.Value.Count)).ToList();
    }
}
