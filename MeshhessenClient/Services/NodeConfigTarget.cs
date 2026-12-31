using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>How a write to a node ended. A write to our own node is handed to the link and not confirmed
/// (<see cref="Sent"/>); a write to a remote node is confirmed or refused by that node.</summary>
public enum ConfigWriteStatus
{
    Sent,
    Acknowledged,
    Refused,
    /// <summary>It went out, but the node did not answer: whether it arrived is not known.</summary>
    NoAnswer,
    /// <summary>It never left this computer (no session passkey, no connection to our own node).</summary>
    NotSent,
}

/// <summary>The result of one write. <paramref name="Reason"/> is the node's reason for a refusal (a routing
/// error name, for example) or the transport's for "no answer"; it is shown to the user as it is.</summary>
public readonly record struct ConfigWriteResult(ConfigWriteStatus Status, string? Reason = null)
{
    public static readonly ConfigWriteResult Sent = new(ConfigWriteStatus.Sent);
    public static readonly ConfigWriteResult Acknowledged = new(ConfigWriteStatus.Acknowledged);
    public static ConfigWriteResult Refused(string? reason) => new(ConfigWriteStatus.Refused, reason);
    public static ConfigWriteResult NoAnswer(string? reason = null) => new(ConfigWriteStatus.NoAnswer, reason);
    public static ConfigWriteResult NotSent(string? reason = null) => new(ConfigWriteStatus.NotSent, reason);

    /// <summary>For a write to a remote node: everything the session knows about it (the routing error, why
    /// no passkey could be fetched). The window turns it into a sentence in the user's language.</summary>
    public RemoteWriteResult? Remote { get; init; }

    /// <summary>The node did not take the write, or it is not known whether it did: the save stops here.</summary>
    public bool Failed => Status is ConfigWriteStatus.Refused or ConfigWriteStatus.NoAnswer or ConfigWriteStatus.NotSent;
}

/// <summary>Why a read returned nothing (a remote node: no answer in time, refused, client not connected).</summary>
public readonly record struct NodeReadFailure(RemoteFailure Failure, Routing.Types.Error Error, string? Detail, int TimeoutSeconds);

/// <summary>
/// The node a settings window works on. Every read and write of <c>NodeConfigWindow</c> goes through this
/// interface, so the same window can be opened for a remote node later: the local implementation
/// (<see cref="LocalNodeConfigTarget"/>) wraps the protocol service; a remote one sends the same admin
/// messages over the mesh, with the session key of that node, and reports what the node answered.
/// <para>Reads return null when the node does not answer within the time limit: a build without a module
/// stays silent, and so does a node that is out of reach. A section that was never read is never
/// written.</para>
/// <para>Writes take whole sections: <see cref="SetConfigAsync"/> and <see cref="SetModuleConfigAsync"/>
/// are given a message with exactly one variant set, complete as the node should hold it.</para>
/// </summary>
public interface INodeConfigTarget
{
    /// <summary>Our own node, on the cable, Bluetooth or the network. Things that only make sense there (the
    /// MQTT test from this computer, "use my position", editing the private key) ask this.</summary>
    bool IsLocal { get; }

    /// <summary>The node number of the target.</summary>
    uint NodeNum { get; }

    /// <summary>The firmware version of the target ("2.8.3.abc"), or null when unknown.</summary>
    string? FirmwareVersion { get; }

    /// <summary>The device metadata of the target (excluded modules, canShutdown, hardware), or null.</summary>
    DeviceMetadata? Metadata { get; }

    /// <summary>Which presets each region allows on the target (firmware 2.8), or null when unknown.</summary>
    LoRaRegionPresetMap? RegionPresets { get; }

    /// <summary>The position the target is known at (degrees × 1e7, metres), or null. Used to fill the
    /// fixed-position boxes: the coordinates live in the node database, not in the position section.</summary>
    (int LatitudeI, int LongitudeI, int AltitudeM)? KnownPosition { get; }

    // ── What differs between our own node and a remote one. The defaults are those of our own node, so an
    //    implementation for it (and a test double) does not have to say anything. ──

    /// <summary>How long the window waits for one section. Our own node answers within a second; a remote
    /// one over several hops takes as long as the user allows remote administration to take.</summary>
    TimeSpan SectionTimeout => TimeSpan.FromSeconds(8);
    /// <summary>How long the window waits for one channel.</summary>
    TimeSpan ChannelTimeout => TimeSpan.FromSeconds(4);
    /// <summary>How long the window waits for the ringtone and for the canned messages.</summary>
    TimeSpan ExtraTimeout => TimeSpan.FromSeconds(3);

    /// <summary>False while nothing can be sent to the target (the client lost its own node).</summary>
    bool IsConnected => true;

    /// <summary>Why the last read returned null, or null when the target cannot tell.</summary>
    NodeReadFailure? LastReadFailure => null;

    /// <summary>The public key this client administers the target with (the key of our own node), or null.
    /// Removing it from the target's admin keys ends this client's access.</summary>
    byte[]? AdminPublicKey => null;

    /// <summary>Licensed operation is switched on with <c>set_ham_mode</c> and a call sign, as the Android
    /// app does it on the node it is connected to. False: with <see cref="SetOwnerAsync"/> (a remote node:
    /// the Android app never sends <c>set_ham_mode</c> to one either).</summary>
    bool TakesHamMode => false;

    /// <summary><c>set_ham_mode</c>: the firmware names the node after the call sign (plus "//" and the
    /// optional long name), marks it licensed, lifts the duty cycle limit, takes TX power and override
    /// frequency from the message, sets the node info interval to ten minutes and the rebroadcast mode to
    /// LOCAL_ONLY, removes the channel keys and makes a new key pair (<c>AdminModule::handleSetHamMode</c>).
    /// Null when <see cref="TakesHamMode"/> is false.</summary>
    Task<ConfigWriteResult>? SetHamModeAsync(HamParameters parameters) => null;

    Task<User?> GetOwnerAsync(TimeSpan timeout);
    Task<Config?> GetConfigAsync(AdminMessage.Types.ConfigType type, TimeSpan timeout);
    Task<ModuleConfig?> GetModuleConfigAsync(AdminMessage.Types.ModuleConfigType type, TimeSpan timeout);
    /// <summary>The channel at <paramref name="index"/> (0 to 7) exactly as the node holds it.</summary>
    Task<Channel?> GetChannelAsync(int index, TimeSpan timeout);
    Task<string?> GetRingtoneAsync(TimeSpan timeout);
    Task<string?> GetCannedMessagesAsync(TimeSpan timeout);
    /// <summary>What the node says about its own Wi-Fi, Ethernet and MQTT connection, or null.</summary>
    Task<DeviceConnectionStatus?> GetConnectionStatusAsync(TimeSpan timeout);

    /// <summary><c>begin_edit_settings</c>: the node applies what follows and saves it at the commit.</summary>
    Task<ConfigWriteResult> BeginEditAsync();
    /// <summary><c>commit_edit_settings</c>: the node saves and restarts.</summary>
    Task<ConfigWriteResult> CommitEditAsync();

    Task<ConfigWriteResult> SetOwnerAsync(User owner);
    Task<ConfigWriteResult> SetConfigAsync(Config config);
    Task<ConfigWriteResult> SetModuleConfigAsync(ModuleConfig config);
    /// <summary><c>set_channel</c> replaces the whole channel: hand in the node's own channel with the
    /// edited fields changed.</summary>
    Task<ConfigWriteResult> SetChannelAsync(Channel channel);
    Task<ConfigWriteResult> SetRingtoneAsync(string rtttl);
    Task<ConfigWriteResult> SetCannedMessagesAsync(string messages);
    Task<ConfigWriteResult> SetFixedPositionAsync(int latitudeI, int longitudeI, int altitudeM);
    Task<ConfigWriteResult> RemoveFixedPositionAsync();

    Task<ConfigWriteResult> RebootAsync(int seconds);
    Task<ConfigWriteResult> ShutdownAsync(int seconds);
    /// <summary>Configuration back to the defaults; the node keeps its key pair.</summary>
    Task<ConfigWriteResult> FactoryResetConfigAsync();
    /// <summary>Everything back to the defaults, the key pair included.</summary>
    Task<ConfigWriteResult> FactoryResetDeviceAsync();
    Task<ConfigWriteResult> ResetNodeDbAsync(bool keepFavorites);
}

/// <summary>Our own node behind the protocol service.</summary>
public sealed class LocalNodeConfigTarget : INodeConfigTarget
{
    private readonly MeshtasticProtocolService _service;

    public LocalNodeConfigTarget(MeshtasticProtocolService service) => _service = service;

    /// <summary>The service behind the target, for what is not configuration (clearing the client's own node
    /// list after a NodeDB reset).</summary>
    public MeshtasticProtocolService Service => _service;

    public bool IsLocal => true;
    public uint NodeNum => _service.GetMyNodeId();
    public string? FirmwareVersion => _service.GetFirmwareVersion();
    public DeviceMetadata? Metadata => _service.GetDeviceMetadata();
    public LoRaRegionPresetMap? RegionPresets => _service.GetRegionPresets();

    public (int LatitudeI, int LongitudeI, int AltitudeM)? KnownPosition
    {
        get
        {
            // the handshake holds the integers the node stores; the node list only a rounded double
            if (_service.GetOwnSnapshotPosition() is { } p) return (p.LatitudeI, p.LongitudeI, p.Altitude);
            if (_service.GetKnownNodes().TryGetValue(_service.GetMyNodeId(), out var me) &&
                me.Latitude is double lat && me.Longitude is double lon && (lat != 0 || lon != 0))
                return (SettingsNumber.DegreesE7(lat), SettingsNumber.DegreesE7(lon), me.Altitude ?? 0);
            return null;
        }
    }

    public Task<User?> GetOwnerAsync(TimeSpan timeout) => _service.GetOwnerAsync(timeout);
    public Task<Config?> GetConfigAsync(AdminMessage.Types.ConfigType type, TimeSpan timeout) => _service.GetConfigSectionAsync(type, timeout);
    public Task<ModuleConfig?> GetModuleConfigAsync(AdminMessage.Types.ModuleConfigType type, TimeSpan timeout) => _service.GetModuleConfigSectionAsync(type, timeout);
    public Task<Channel?> GetChannelAsync(int index, TimeSpan timeout) => _service.GetChannelAsync(index, timeout);
    public Task<string?> GetRingtoneAsync(TimeSpan timeout) => _service.GetRingtoneAsync(timeout);
    public Task<string?> GetCannedMessagesAsync(TimeSpan timeout) => _service.GetCannedMessagesAsync(timeout);
    public Task<DeviceConnectionStatus?> GetConnectionStatusAsync(TimeSpan timeout) => _service.GetDeviceConnectionStatusAsync(timeout);

    private async Task<ConfigWriteResult> Write(AdminMessage message)
    {
        await _service.SendLocalAdminWriteAsync(message);
        return ConfigWriteResult.Sent;
    }

    public Task<ConfigWriteResult> BeginEditAsync() => Write(new AdminMessage { BeginEditSettings = true });
    public Task<ConfigWriteResult> CommitEditAsync() => Write(new AdminMessage { CommitEditSettings = true });
    public Task<ConfigWriteResult> SetOwnerAsync(User owner) => Write(new AdminMessage { SetOwner = owner });

    public bool TakesHamMode => true;
    public Task<ConfigWriteResult>? SetHamModeAsync(HamParameters parameters) => Write(new AdminMessage { SetHamMode = parameters });
    public Task<ConfigWriteResult> SetConfigAsync(Config config) => Write(new AdminMessage { SetConfig = config });
    public Task<ConfigWriteResult> SetModuleConfigAsync(ModuleConfig config) => Write(new AdminMessage { SetModuleConfig = config });

    public async Task<ConfigWriteResult> SetChannelAsync(Channel channel)
    {
        // also keeps the service's own copy of the channel in step with what was written
        await _service.UpdateChannelUplinkDownlinkAsync(channel);
        return ConfigWriteResult.Sent;
    }

    public Task<ConfigWriteResult> SetRingtoneAsync(string rtttl) => Write(new AdminMessage { SetRingtoneMessage = rtttl ?? string.Empty });
    public Task<ConfigWriteResult> SetCannedMessagesAsync(string messages) => Write(new AdminMessage { SetCannedMessageModuleMessages = messages ?? string.Empty });

    public async Task<ConfigWriteResult> SetFixedPositionAsync(int latitudeI, int longitudeI, int altitudeM)
    {
        await _service.SetFixedPositionE7Async(latitudeI, longitudeI, altitudeM);
        return ConfigWriteResult.Sent;
    }

    public Task<ConfigWriteResult> RemoveFixedPositionAsync() => Write(new AdminMessage { RemoveFixedPosition = true });
    public Task<ConfigWriteResult> RebootAsync(int seconds) => Write(new AdminMessage { RebootSeconds = seconds });
    public Task<ConfigWriteResult> ShutdownAsync(int seconds) => Write(new AdminMessage { ShutdownSeconds = seconds });
    public Task<ConfigWriteResult> FactoryResetConfigAsync() => Write(new AdminMessage { FactoryResetConfig = 1 });
    public Task<ConfigWriteResult> FactoryResetDeviceAsync() => Write(new AdminMessage { FactoryResetDevice = 1 });
    public Task<ConfigWriteResult> ResetNodeDbAsync(bool keepFavorites) => Write(new AdminMessage { NodedbReset = keepFavorites });
}

/// <summary>
/// One section of a save: the message the node reported, the message built from the form, and how to write
/// it. <see cref="SettingsSavePlan"/> keeps the sections in the order they are written and decides which of
/// them go out.
/// </summary>
public sealed class SettingsSection
{
    public SettingsSection(string name, Google.Protobuf.IMessage? loaded, Google.Protobuf.IMessage built,
        Func<INodeConfigTarget, Task<ConfigWriteResult>> write, bool force = false, Action? onWritten = null)
    {
        Name = name;
        Loaded = loaded;
        Built = built;
        Write = write;
        Force = force;
        OnWritten = onWritten;
    }

    /// <summary>The page of the settings window this section belongs to ("Device", "Mqtt", "Channels" …):
    /// after a write to a remote node that page has to be read again.</summary>
    public string? Page { get; init; }

    /// <summary>The save may not put this section into one transaction with others: once the node has taken
    /// it, it no longer accepts this client's commit (licensed operation, removal of our admin key).</summary>
    public bool EndsAccess { get; init; }

    /// <summary>Called after the section was written: what the node holds now is the new base.</summary>
    public Action? OnWritten { get; }

    /// <summary>The name shown in the status line and written to the log ("LoRa", "MQTT", "Channel 2").</summary>
    public string Name { get; }
    public Google.Protobuf.IMessage? Loaded { get; }
    public Google.Protobuf.IMessage Built { get; }
    public Func<INodeConfigTarget, Task<ConfigWriteResult>> Write { get; }
    /// <summary>Written although it equals what was loaded, because it belongs to another write of the same
    /// save (the position section next to a fixed-position change).</summary>
    public bool Force { get; }

    /// <summary>A section is skipped only when the complete new message equals the loaded one byte for
    /// byte. Never a part of a section: what goes out is always the whole message.</summary>
    public bool Changed => Force || Loaded == null || !SameBytes(Loaded, Built);

    public static bool SameBytes(Google.Protobuf.IMessage a, Google.Protobuf.IMessage b) =>
        Google.Protobuf.MessageExtensions.ToByteString(a).Equals(Google.Protobuf.MessageExtensions.ToByteString(b));
}

/// <summary>
/// What a save writes, and in which order. The order follows the Android app's profile import
/// (<c>InstallProfileUseCase</c>: owner, the config sections, fixed position, the modules, the channels and
/// LoRa at the end, because a LoRa write takes effect on the radio at once); Security comes last here,
/// because a new key moves the node number on firmware 2.8.3 and every later message would be addressed to
/// a number the node no longer answers to.
/// </summary>
public sealed class SettingsSavePlan
{
    private readonly List<SettingsSection> _sections = new();

    public void Add(SettingsSection section) => _sections.Add(section);

    public IReadOnlyList<SettingsSection> All => _sections;

    /// <summary>The sections that go out, in writing order.</summary>
    public IReadOnlyList<SettingsSection> ToWrite => _sections.Where(s => s.Changed).ToList();

    public bool NothingToWrite => !_sections.Any(s => s.Changed);

    /// <summary>What a save did. <paramref name="Written"/>: sections the node took (or, for our own node,
    /// that were handed to the link); <paramref name="FailedAt"/>: where it stopped, with the
    /// <paramref name="Reason"/>; <paramref name="Committed"/>: the commit went through.</summary>
    public sealed record Outcome(IReadOnlyList<string> Written, string? FailedAt, string? Reason, bool Committed)
    {
        /// <summary>False when a single section went out on its own, without begin and commit.</summary>
        public bool Transaction { get; init; } = true;
        /// <summary>The sections behind <see cref="Written"/>.</summary>
        public IReadOnlyList<SettingsSection> WrittenSections { get; init; } = Array.Empty<SettingsSection>();
        /// <summary>The section the save stopped at, or null (also null when begin or commit failed).</summary>
        public SettingsSection? FailedSection { get; init; }
        /// <summary>The result that stopped the save.</summary>
        public ConfigWriteResult? Failure { get; init; }
        /// <summary>Sections that were not sent because the save stopped before them.</summary>
        public IReadOnlyList<SettingsSection> NotSent { get; init; } = Array.Empty<SettingsSection>();
        /// <summary>What the commit ended with; null when none was sent.</summary>
        public ConfigWriteResult? Commit { get; init; }
    }

    /// <summary>
    /// Writes the changed sections. With <paramref name="transaction"/> they go inside one edit transaction,
    /// and when a write fails or throws half-way, the transaction is not left open: what was sent is
    /// committed. The node already holds it in memory, and an edit that is never committed is only saved by
    /// firmware from 2.8 on, when the next admin message arrives more than a minute later
    /// (<c>expireStaleEditTransaction</c>); older firmware keeps it open and then saves no later write of
    /// any client until it restarts. A begin that is refused or not answered sends nothing else.
    /// <para>Without <paramref name="transaction"/> the sections go out one by one and nothing is committed:
    /// that is how a single section is written to a remote node (as the Android app writes a page).</para>
    /// </summary>
    public async Task<Outcome> RunAsync(INodeConfigTarget target, Func<Task>? pause = null, Action<string>? progress = null,
        bool transaction = true)
    {
        var todo = ToWrite;
        var written = new List<SettingsSection>();
        Outcome Result(string? failedAt, string? reason, bool committed, SettingsSection? failed = null,
            ConfigWriteResult? failure = null, ConfigWriteResult? commit = null) =>
            new(written.Select(s => s.Name).ToList(), failedAt, reason, committed)
            {
                Transaction = transaction, WrittenSections = written.ToList(), FailedSection = failed, Failure = failure,
                NotSent = todo.Where(s => !written.Contains(s) && !ReferenceEquals(s, failed)).ToList(), Commit = commit,
            };
        if (todo.Count == 0) return Result(null, null, false);

        if (transaction)
        {
            var begin = await target.BeginEditAsync();
            if (begin.Failed) return Result("begin_edit_settings", begin.Reason, false, failure: begin);
            if (pause != null) await pause();
        }

        string? failedAt = null, reason = null;
        SettingsSection? failedSection = null;
        ConfigWriteResult? failure = null;
        foreach (var section in todo)
        {
            try
            {
                progress?.Invoke(section.Name);
                var result = await section.Write(target);
                if (result.Failed) { failedAt = section.Name; reason = result.Reason; failedSection = section; failure = result; break; }
                written.Add(section);
                section.OnWritten?.Invoke();
                if (pause != null) await pause();
            }
            catch (Exception ex)
            {
                failedAt = section.Name;
                reason = ex.Message;
                failedSection = section;
                break;
            }
        }
        if (!transaction) return Result(failedAt, reason, false, failedSection, failure);

        bool committed = false;
        ConfigWriteResult? commitResult = null;
        try
        {
            var commit = await target.CommitEditAsync();
            commitResult = commit;
            committed = !commit.Failed;
            if (commit.Failed && failedAt == null) { failedAt = "commit_edit_settings"; reason = commit.Reason; failure = commit; }
        }
        catch (Exception ex)
        {
            if (failedAt == null) { failedAt = "commit_edit_settings"; reason = ex.Message; }
        }
        return Result(failedAt, reason, committed, failedSection, failure, commitResult);
    }
}
