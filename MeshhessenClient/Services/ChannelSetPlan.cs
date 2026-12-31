using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>
/// Decides what an imported channel set writes to the node, before anything is written. Two modes, as in
/// the Android app (ScannedQrCodeDialog, ChannelSetReplacement.kt): <see cref="Add"/> appends the channels
/// the node does not have yet and never touches slot 0, <see cref="Replace"/> makes the link's list the
/// node's list. Pure functions: the window shows the plan, the protocol service writes it.
/// </summary>
public static class ChannelSetPlan
{
    public enum SkipReason
    {
        /// <summary>The node has a channel with this name and key.</summary>
        AlreadyOnDevice,
        /// <summary>The link lists this channel twice.</summary>
        DuplicateInLink,
        /// <summary>No name and no key: padding, not a channel.</summary>
        Placeholder,
        /// <summary>The name has more than eleven bytes; the firmware would reject the write.</summary>
        NameTooLong,
        /// <summary>The key is not 0, 1, 16 or 32 bytes long.</summary>
        BadKeyLength,
        /// <summary>All eight slots are taken.</summary>
        NoFreeSlot,
    }

    public enum Refusal { None, NoChannels, TooManyChannels, NameTooLong, BadKeyLength }

    public sealed record Skipped(ChannelSettings Settings, SkipReason Reason);

    /// <param name="Writes">set_channel messages in the order they are sent.</param>
    /// <param name="Skipped">Channels of the link that are not written, and why.</param>
    /// <param name="Lost">Channels the node has now and will not have afterwards (replace only).</param>
    /// <param name="Refusal">Why nothing can be written at all (replace only).</param>
    public sealed record Result(
        IReadOnlyList<Channel> Writes,
        IReadOnlyList<Skipped> Skipped,
        IReadOnlyList<Channel> Lost,
        Refusal Refusal = Refusal.None)
    {
        public bool CanApply => Refusal == Refusal.None && Writes.Count > 0;
    }

    private static bool InUse(Channel c) => c.Role != ChannelRole.Disabled;

    private static SkipReason? Unwritable(ChannelSettings s) =>
        !ChannelEdit.NameFits(s.Name) ? SkipReason.NameTooLong
        : !ChannelEdit.IsValidKeyLength(s.Psk.Length) ? SkipReason.BadKeyLength
        : null;

    /// <summary>
    /// Append the channels of <paramref name="incoming"/> the node does not have yet to its free secondary
    /// slots, in the order of the link. Slot 0 and the LoRa config are never touched. A channel is "the
    /// same" by name and key (<see cref="ChannelEdit.Identity(ChannelSettings?, LoRaConfig?)"/>).
    /// </summary>
    public static Result Add(IReadOnlyList<Channel> current, IEnumerable<ChannelSettings> incoming, LoRaConfig? currentLora)
    {
        var writes = new List<Channel>();
        var skipped = new List<Skipped>();
        var known = current.Where(InUse).Select(c => ChannelEdit.Identity(c.Settings, currentLora)).ToHashSet();
        var seenInLink = new HashSet<ChannelIdentity>();
        var free = new Queue<int>(Enumerable.Range(1, ChannelEdit.MaxChannels - 1)
            .Where(i => !current.Any(c => c.Index == i && InUse(c))));

        foreach (var settings in incoming)
        {
            if (ChannelEdit.IsPlaceholder(settings)) { skipped.Add(new(settings, SkipReason.Placeholder)); continue; }
            if (Unwritable(settings) is { } reason) { skipped.Add(new(settings, reason)); continue; }
            var identity = ChannelEdit.Identity(settings, currentLora);
            if (known.Contains(identity)) { skipped.Add(new(settings, SkipReason.AlreadyOnDevice)); continue; }
            if (!seenInLink.Add(identity)) { skipped.Add(new(settings, SkipReason.DuplicateInLink)); continue; }
            if (free.Count == 0) { skipped.Add(new(settings, SkipReason.NoFreeSlot)); continue; }
            writes.Add(new Channel { Index = free.Dequeue(), Role = ChannelRole.Secondary, Settings = settings.Clone() });
        }
        return new Result(writes, skipped, Array.Empty<Channel>());
    }

    /// <summary>
    /// Make <paramref name="incoming"/> the node's channel list: its first entry becomes the primary in
    /// slot 0, the others follow as secondaries without gaps, every remaining slot is switched off. All
    /// eight slots are written, whatever the node holds now (a stale picture of the node must not leave an
    /// old channel standing). Padding entries and repeated channels behind the first are dropped first;
    /// more than eight real channels, a name over eleven bytes or an impossible key refuse the whole plan.
    /// </summary>
    public static Result Replace(IReadOnlyList<Channel> current, IReadOnlyList<ChannelSettings> incoming,
        LoRaConfig? currentLora, LoRaConfig? incomingLora)
    {
        var none = Array.Empty<Channel>();
        var skipped = new List<Skipped>();
        if (incoming.Count == 0) return new Result(none, skipped, none, Refusal.NoChannels);

        var lora = incomingLora ?? currentLora;
        var kept = new List<ChannelSettings> { incoming[0] };            // slot 0 stays as the link has it
        var seen = new HashSet<ChannelIdentity>();
        if (!ChannelEdit.IsPlaceholder(incoming[0])) seen.Add(ChannelEdit.Identity(incoming[0], lora));
        for (int i = 1; i < incoming.Count; i++)
        {
            if (ChannelEdit.IsPlaceholder(incoming[i])) { skipped.Add(new(incoming[i], SkipReason.Placeholder)); continue; }
            if (!seen.Add(ChannelEdit.Identity(incoming[i], lora))) { skipped.Add(new(incoming[i], SkipReason.DuplicateInLink)); continue; }
            kept.Add(incoming[i]);
        }

        if (kept.Count > ChannelEdit.MaxChannels) return new Result(none, skipped, none, Refusal.TooManyChannels);
        if (kept.Any(s => !ChannelEdit.NameFits(s.Name))) return new Result(none, skipped, none, Refusal.NameTooLong);
        if (kept.Any(s => !ChannelEdit.IsValidKeyLength(s.Psk.Length))) return new Result(none, skipped, none, Refusal.BadKeyLength);

        var writes = new List<Channel>();
        for (int i = 0; i < ChannelEdit.MaxChannels; i++)
        {
            writes.Add(i < kept.Count
                ? new Channel { Index = i, Role = i == 0 ? ChannelRole.Primary : ChannelRole.Secondary, Settings = kept[i].Clone() }
                : new Channel { Index = i, Role = ChannelRole.Disabled, Settings = new ChannelSettings() });
        }

        // What the node loses: identities under the LoRa config each side is read with
        var lost = current.Where(InUse)
            .Where(c => !seen.Contains(ChannelEdit.Identity(c.Settings, currentLora)))
            .OrderBy(c => c.Index).ToList();
        return new Result(writes, skipped, lost);
    }

    /// <summary>The LoRa config a replace writes: the link's, but with the node's own transmit power and
    /// its own "ok to MQTT" choice. A shared link must not raise a power limit that belongs to the
    /// hardware, and must not decide for the user whether their packets may go to MQTT (same rule as
    /// Android, loraConfigForReplace).</summary>
    public static LoRaConfig LoraForReplace(LoRaConfig incoming, LoRaConfig? current)
    {
        var lora = incoming.Clone();
        lora.TxPower = current?.TxPower ?? 0;
        lora.ConfigOkToMqtt = current?.ConfigOkToMqtt ?? false;
        return lora;
    }

    /// <summary>The channel set a share link is built from: the chosen channels in slot order. The LoRa
    /// config is only part of a link that replaces (and then the primary has to be in it).</summary>
    public static ChannelSet ForShare(IEnumerable<Channel> chosen, LoRaConfig? lora, bool add)
    {
        var set = new ChannelSet();
        foreach (var c in chosen.Where(InUse).OrderBy(c => c.Index))
            set.Settings.Add(c.Settings?.Clone() ?? new ChannelSettings());
        if (!add && lora != null) set.LoraConfig = lora.Clone();
        return set;
    }
}
