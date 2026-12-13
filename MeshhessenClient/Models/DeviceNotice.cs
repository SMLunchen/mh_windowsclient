using Meshtastic.Protobufs;
using NoticeType = Meshtastic.Protobufs.ClientNotification.Types.NotificationType;

namespace MeshhessenClient.Models;

/// <summary>How loud a device notice is shown.</summary>
public enum DeviceNoticeSeverity { Info, Warning, Error }

/// <summary>
/// A FromRadio.client_notification: the firmware's own warnings and refusals (duty cycle, rate limits, channel
/// key problems, refused settings, key trouble …). Since FW 2.8.3 every one carries a
/// <see cref="Type"/>, so the text can be shown in the UI language; <see cref="Message"/> is the firmware's
/// English wording and still carries the variable parts (channel number, minutes, node name).
/// </summary>
public sealed record DeviceNotice(NoticeType Type, LogRecord.Types.Level Level, string Message, uint ReplyId = 0)
{
    /// <summary>Notices that report progress, not a problem — shown calm even though most arrive as WARNING
    /// (PhoneAPI::sendNotification only honours the level since 2.8.3).</summary>
    private static readonly HashSet<NoticeType> InfoTypes = new()
    {
        NoticeType.PositionSentSleeping, NoticeType.TelemetrySentSleeping, NoticeType.OtaRebooting,
        NoticeType.LoraPresetRegionSwap, NoticeType.KeyVerificationNumberInform,
        NoticeType.KeyVerificationNumberRequest, NoticeType.KeyVerificationFinalIncoming,
        NoticeType.KeyVerificationFinalOutgoing,
    };

    /// <summary>Notices whose firmware text names something the localized sentence cannot (which channel, how
    /// many minutes, which node, which mode): the original wording is shown below the translation.</summary>
    private static readonly HashSet<NoticeType> DetailTypes = new()
    {
        NoticeType.DutyCycleLimitExceeded, NoticeType.PositionSentSleeping, NoticeType.TelemetrySentSleeping,
        NoticeType.KeyVerificationNumberInform, NoticeType.KeyVerificationFinalIncoming,
        NoticeType.KeyVerificationFinalOutgoing, NoticeType.DuplicatedPublicKey,
        NoticeType.ProtectedNodeLimitReached, NoticeType.ChannelBlankPsk, NoticeType.ChannelNamePresetMistype,
        NoticeType.ChannelNamePresetMistypeClearName, NoticeType.ChannelPresetNonDefaultKey,
        NoticeType.ChannelNameMatchesOldPreset, NoticeType.ChannelNameWontAutoResolve,
        NoticeType.ChannelNameIssues, NoticeType.ChannelPskIssues, NoticeType.ChannelNameAndPskIssues,
        NoticeType.LoraRegionUnrecognized, NoticeType.LoraRegionRequiresLicense,
        NoticeType.LoraRegionUnsupportedByRadio, NoticeType.LoraPresetRegionSwap,
        NoticeType.LoraPresetInvalidForRegion, NoticeType.LoraBandwidthExceedsRegion,
        NoticeType.LoraChannelNumInvalid, NoticeType.OtaModeUnsupported, NoticeType.OtaRebooting,
        NoticeType.UnsignedIdentityUpdateIgnored,
    };

    public DeviceNoticeSeverity Severity =>
        Level >= LogRecord.Types.Level.Error ? DeviceNoticeSeverity.Error
        : InfoTypes.Contains(Type) || (Level != LogRecord.Types.Level.Unset && Level < LogRecord.Types.Level.Warning)
            ? DeviceNoticeSeverity.Info
        : DeviceNoticeSeverity.Warning;

    /// <summary>Resource key of the "title⏎text" entry for a type, e.g. StrCnDutyCycleLimitExceeded.</summary>
    public static string Key(NoticeType type) => "StrCn" + type;

    /// <summary>True when the dictionaries can hold a text for this type (everything but UNSET — and a value
    /// newer firmware introduced, which then simply has no entry).</summary>
    public static bool IsTyped(NoticeType type) => type != NoticeType.Unset && Enum.IsDefined(type);

    /// <summary>Split a "title⏎text" dictionary entry.</summary>
    public static (string Title, string Text) Split(string entry)
    {
        int nl = entry.IndexOf('\n');
        return nl < 0 ? (entry.Trim(), string.Empty) : (entry[..nl].Trim(), entry[(nl + 1)..].Trim());
    }

    /// <summary>What to show: a localized title and sentence when the type is known to the dictionaries, with
    /// the firmware's wording as detail where it carries the specifics; otherwise the firmware text as is
    /// under a generic title. <paramref name="lookup"/> resolves a resource key (null = not found).</summary>
    public (string Title, string Text, string Detail) Describe(Func<string, string?> lookup)
    {
        var generic = lookup(Key(NoticeType.Unset)) ?? "Device";
        var entry = IsTyped(Type) ? lookup(Key(Type)) : null;
        if (string.IsNullOrWhiteSpace(entry))
            return (Split(generic).Title, Message.Trim(), string.Empty);
        var (title, text) = Split(entry);
        var detail = DetailTypes.Contains(Type) ? Message.Trim() : string.Empty;
        return (title, text, detail);
    }

    /// <summary>Same notice again (a tracker reports "sleeping" on every interval, a save can raise the same
    /// channel warning for each channel write) — used to keep the flyout from flapping.</summary>
    public string DedupeKey => $"{(int)Type}|{Message}";
}
