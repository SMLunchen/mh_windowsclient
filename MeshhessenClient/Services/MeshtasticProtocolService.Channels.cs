using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>
/// Channel writes of the Channels tab: one changed channel, and a whole imported channel set inside one
/// edit transaction. The planning (which channel lands in which slot) is <see cref="ChannelSetPlan"/>;
/// this only sends.
/// </summary>
public partial class MeshtasticProtocolService
{
    /// <summary>Pause between the messages of a transaction, as the Mesh-Hessen profile write uses it.</summary>
    public int ChannelWriteSettleMs { get; set; } = 400;

    /// <summary>The node's channels as it last reported them (deep clones), by slot.</summary>
    public List<Channel> GetRawChannels()
    {
        lock (_dataLock)
        {
            return _tempChannels.OrderBy(c => c.Index).Select(c => c.Clone()).ToList();
        }
    }

    /// <summary>Writes one whole channel (set_channel replaces the channel on the node, so
    /// <paramref name="channel"/> has to be complete: start from <see cref="GetRawChannel"/>, see
    /// <see cref="ChannelEdit.WithNameKeyAndLinks"/>). Outside a transaction the firmware saves a channel
    /// without a restart (AdminModule::handleSetChannel, saveChanges(SEGMENT_CHANNELS, false)). A name over
    /// eleven bytes is refused here: the node would reject the write without saying so.</summary>
    public async Task WriteChannelAsync(Channel channel)
    {
        ThrowIfUnwritable(channel);
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetChannel = channel.Clone() });
        RememberWrittenChannel(channel);
        Logger.Info($"Channel {channel.Index} written (role {channel.Role})");
    }

    /// <summary>Writes a planned channel set, and a LoRa config when one is given, inside one edit
    /// transaction: begin, every set_channel, the LoRa config, commit. The node applies everything at the
    /// commit and then restarts (commit_edit_settings always ends in a reboot), so the caller has to expect
    /// the link to drop.</summary>
    public async Task ApplyChannelSetAsync(IReadOnlyList<Channel> writes, LoRaConfig? lora)
    {
        foreach (var channel in writes) ThrowIfUnwritable(channel);

        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { BeginEditSettings = true });
        await Task.Delay(ChannelWriteSettleMs);
        foreach (var channel in writes)
        {
            await SendAdminMessageAsync(new AdminMessage { SetChannel = channel.Clone() });
            RememberWrittenChannel(channel);
            await Task.Delay(ChannelWriteSettleMs);
        }
        if (lora != null)
        {
            await SendAdminMessageAsync(new AdminMessage { SetConfig = new Config { Lora = lora.Clone() } });
            await Task.Delay(ChannelWriteSettleMs);
        }
        await SendAdminMessageAsync(new AdminMessage { CommitEditSettings = true });
        Logger.Info($"Channel set committed: {writes.Count} channel write(s), LoRa config {(lora != null ? "written" : "untouched")}; the node restarts");
    }

    private static void ThrowIfUnwritable(Channel channel)
    {
        if (channel.Index < 0 || channel.Index >= ChannelEdit.MaxChannels)
            throw new ArgumentException($"channel index {channel.Index} is outside 0..{ChannelEdit.MaxChannels - 1}");
        if (channel.Role == ChannelRole.Disabled) return;
        if (!ChannelEdit.NameFits(channel.Settings?.Name))
            throw new ArgumentException($"channel name has more than {ChannelEdit.MaxNameBytes} bytes");
        if (!ChannelEdit.IsValidKeyLength(channel.Settings?.Psk.Length ?? 0))
            throw new ArgumentException("channel key must be 0, 1, 16 or 32 bytes long");
    }

    /// <summary>Keeps the raw-channel picture in step with what was just written.</summary>
    private void RememberWrittenChannel(Channel channel)
    {
        lock (_dataLock)
        {
            var existing = _tempChannels.FirstOrDefault(c => c.Index == channel.Index);
            if (existing != null) _tempChannels.Remove(existing);
            _tempChannels.Add(channel.Clone());
        }
    }
}
