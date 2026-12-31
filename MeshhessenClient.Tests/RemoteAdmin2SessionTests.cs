using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Kind = Meshtastic.Protobufs.AdminMessage.PayloadVariantOneofCase;

namespace MeshhessenClient.Tests;

/// <summary>
/// <see cref="RemoteAdminSession"/> against a scripted target node: the session passkey is renewed before a
/// write when it is too old, a save sends nothing when there is nothing to write, and a lost connection ends
/// as an outcome, not as an exception.
/// </summary>
public class RemoteAdmin2SessionTests
{
    private const uint A = RemoteAdmin2Target.Node;

    private static (RemoteAdminSession Session, RemoteAdmin2Target Target, MeshtasticProtocolService Service, Action<double> Advance) Setup()
    {
        var (svc, target) = RemoteAdmin2Target.Create();
        var now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        svc.RemoteAdminClock = () => now;
        // generous: an answer is always meant to arrive; a test that wants silence makes the session impatient
        var session = new RemoteAdminSession(svc, A, requestTimeoutMs: 8000);
        return (session, target, svc, seconds => now = now.AddSeconds(seconds));
    }

    /// <summary>The next thing the target does not answer should not hold the test up.</summary>
    private static void Impatient(RemoteAdminSession session)
    {
        session.RequestTimeoutMs = 300;
        session.MinAckTimeout = TimeSpan.FromMilliseconds(300);
    }

    private static bool IsSessionKeyRequest(AdminMessage m) =>
        m.PayloadVariantCase == Kind.GetConfigRequest && (int)m.GetConfigRequest == 8;

    [Fact]
    public async Task Reads_return_the_section_or_the_reason_there_is_none()
    {
        var (session, target, _, _) = Setup();
        var meta = await session.GetMetadataAsync();
        Assert.True(meta.Ok);
        Assert.Equal("2.8.3.65961e2", session.FirmwareVersion);
        Assert.True(session.Metadata!.CanShutdown);

        Assert.Equal("Berg Nord", (await session.GetOwnerAsync()).Value!.LongName);
        Assert.Equal(3u, (await session.GetConfigAsync(AdminMessage.Types.ConfigType.LoraConfig)).Value!.Lora.HopLimit);
        Assert.Equal("Hallo", (await session.GetModuleConfigAsync((AdminMessage.Types.ModuleConfigType)16)).Value!.MeshBeacon.BroadcastMessage);
        Assert.Equal("Nord", (await session.GetChannelAsync(1)).Value!.Settings.Name);

        target.Drop = m => m.PayloadVariantCase == Kind.GetOwnerRequest;
        Impatient(session);
        var silent = await session.GetOwnerAsync();
        Assert.False(silent.Ok);
        Assert.Equal(RemoteFailure.Timeout, silent.Failure);

        target.Drop = null;
        session.RequestTimeoutMs = 8000;
        target.Refuse = _ => Routing.Types.Error.AdminPublicKeyUnauthorized;
        var refused = await session.GetOwnerAsync();
        Assert.Equal(RemoteFailure.Refused, refused.Failure);
        Assert.Equal(Routing.Types.Error.AdminPublicKeyUnauthorized, refused.Error);
    }

    [Fact]
    public async Task A_single_action_with_a_young_passkey_goes_out_at_once()
    {
        var (session, target, _, advance) = Setup();
        await session.GetMetadataAsync();
        advance(60);

        var result = await session.SendActionAsync(new AdminMessage { RebootSeconds = 3 });
        Assert.Equal(RemoteWriteState.Acknowledged, result.State);
        Assert.Equal(RemoteSessionState.Fresh, result.Session.State);
        Assert.Equal(new[] { Kind.GetDeviceMetadataRequest, Kind.RebootSeconds }, target.Kinds);
        Assert.Equal(target.Passkey, target.Writes.Single().SessionPasskey.ToByteArray());
    }

    [Fact]
    public async Task A_single_action_renews_the_passkey_once_it_is_older_than_the_margin()
    {
        var (session, target, _, advance) = Setup();
        await session.GetMetadataAsync();
        // the firmware makes a new key for the next answer once the old one is older than 150 s
        advance(MeshtasticProtocolService.RemoteSessionMaxAge.TotalSeconds + 15);
        target.Passkey = new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 };
        target.CheckPasskey = true;

        var result = await session.SendActionAsync(new AdminMessage { ShutdownSeconds = 3 });
        Assert.Equal(RemoteWriteState.Acknowledged, result.State);
        Assert.Equal(RemoteSessionState.Renewed, result.Session.State);
        var received = target.Received;
        Assert.Equal(3, received.Count);
        Assert.True(IsSessionKeyRequest(received[1]));                       // asked for a fresh key BEFORE the write
        Assert.Equal(Kind.ShutdownSeconds, received[2].PayloadVariantCase);
        Assert.Equal(target.Passkey, received[2].SessionPasskey.ToByteArray());   // and sent the write with it
        Assert.True(session.PasskeyAge < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task A_refused_passkey_is_renewed_once_and_the_write_goes_out_again()
    {
        var (session, target, _, _) = Setup();
        await session.GetMetadataAsync();
        // the target has a new key the client knows nothing about (it restarted)
        target.Passkey = new byte[] { 7, 7, 7, 7, 7, 7, 7, 7 };
        target.CheckPasskey = true;

        var result = await session.SendActionAsync(new AdminMessage { NodedbReset = true });
        Assert.Equal(RemoteWriteState.Acknowledged, result.State);
        var received = target.Received;
        Assert.Equal(new[] { Kind.GetDeviceMetadataRequest, Kind.NodedbReset, Kind.GetConfigRequest, Kind.NodedbReset },
            received.Select(m => m.PayloadVariantCase));
        Assert.NotEqual(target.Passkey, received[1].SessionPasskey.ToByteArray());
        Assert.Equal(target.Passkey, received[3].SessionPasskey.ToByteArray());
    }

    [Fact]
    public async Task After_a_write_that_restarts_the_target_the_passkey_is_asked_for_again()
    {
        var (session, target, _, advance) = Setup();
        await session.GetMetadataAsync();
        advance(10);
        Assert.True((await session.SendActionAsync(new AdminMessage { RebootSeconds = 3 })).IsAcknowledged);

        // The target has restarted and has a new passkey. Ours is only 30 s old, and firmware before 2.8.3
        // would acknowledge a write with it and drop it.
        advance(20);
        target.Passkey = new byte[] { 5, 5, 5, 5, 5, 5, 5, 5 };
        var result = await session.SendActionAsync(new AdminMessage { SetFavoriteNode = 0x77 });
        Assert.Equal(RemoteSessionState.Renewed, result.Session.State);
        Assert.Equal(new[] { Kind.GetDeviceMetadataRequest, Kind.RebootSeconds, Kind.GetConfigRequest, Kind.SetFavoriteNode }, target.Kinds);
        Assert.Equal(target.Passkey, target.Writes.Last().SessionPasskey.ToByteArray());

        // a passkey that arrived well after the restart is trusted like any other
        advance(RemoteAdminSession.RestartWindow.TotalSeconds + 20);
        await session.GetOwnerAsync();
        advance(15);
        Assert.Equal(RemoteSessionState.Fresh, (await session.SendActionAsync(new AdminMessage { RemoveFavoriteNode = 0x77 })).Session.State);
    }

    [Fact]
    public async Task Without_a_passkey_the_write_is_not_sent()
    {
        var (session, target, _, _) = Setup();
        target.Drop = _ => true;   // the target answers nothing
        Impatient(session);
        var result = await session.SendActionAsync(new AdminMessage { RebootSeconds = 3 });
        Assert.Equal(RemoteWriteState.NoSession, result.State);
        Assert.Equal(RemoteFailure.Timeout, result.Session.Failure);
        Assert.Empty(target.Writes);
    }

    [Fact]
    public async Task What_is_known_about_an_action_is_one_of_three_things()
    {
        var (session, target, _, _) = Setup();
        await session.GetMetadataAsync();

        Assert.Equal(RemoteWriteState.Acknowledged, (await session.SendActionAsync(new AdminMessage { RebootSeconds = 3 })).State);

        target.Refuse = m => m.PayloadVariantCase == Kind.RebootSeconds ? Routing.Types.Error.NotAuthorized : null;
        var refused = await session.SendActionAsync(new AdminMessage { RebootSeconds = 3 });
        Assert.Equal(RemoteWriteState.Refused, refused.State);
        Assert.Equal(Routing.Types.Error.NotAuthorized, refused.Error);

        target.Refuse = null;
        target.Drop = m => m.PayloadVariantCase == Kind.RebootSeconds;
        Impatient(session);
        Assert.Equal(RemoteWriteState.NoAnswer, (await session.SendActionAsync(new AdminMessage { RebootSeconds = 3 })).State);
    }

    [Fact]
    public async Task A_save_of_nothing_sends_nothing()
    {
        var (session, target, _, _) = Setup();
        await session.GetMetadataAsync();
        var result = await session.SaveAsync(Array.Empty<RemoteWrite>());
        Assert.Equal(RemoteSaveStage.NothingToWrite, result.Stage);
        Assert.Empty(target.Writes);   // no begin, no commit: a commit would restart the target
    }

    [Fact]
    public async Task A_save_goes_inside_begin_and_commit_and_reports_each_part()
    {
        var (session, target, _, advance) = Setup();
        await session.GetMetadataAsync();
        advance(MeshtasticProtocolService.RemoteSessionMaxAgeForSave.TotalSeconds + 10);   // too old for a save, fine for one action
        target.Refuse = m => m.PayloadVariantCase == Kind.SetModuleConfig ? Routing.Types.Error.BadRequest : null;

        var writes = new[]
        {
            new RemoteWrite("StrRaTabOwner", new AdminMessage { SetOwner = new User { LongName = "Neu" } }),
            new RemoteWrite("StrRaTabMeshBeacon", new AdminMessage { SetModuleConfig = new ModuleConfig() }),
        };
        var result = await session.SaveAsync(writes, paceMs: 10);
        Assert.Equal(RemoteSaveStage.Written, result.Stage);
        Assert.Equal(RemoteSessionState.Renewed, result.Session.State);
        Assert.Equal(new[] { Kind.GetDeviceMetadataRequest, Kind.GetConfigRequest, Kind.BeginEditSettings, Kind.SetOwner, Kind.SetModuleConfig, Kind.CommitEditSettings },
            target.Kinds);
        Assert.True(result.Begin.IsAcknowledged);
        Assert.True(result.Writes[0].Result.IsAcknowledged);
        Assert.Equal(RemoteWriteState.Refused, result.Writes[1].Result.State);
        Assert.Equal(Routing.Types.Error.BadRequest, result.Writes[1].Result.Error);
        Assert.True(result.Commit.IsAcknowledged);
        Assert.All(target.Writes, w => Assert.Equal(target.Passkey, w.SessionPasskey.ToByteArray()));
    }

    [Fact]
    public async Task A_save_stops_when_the_begin_is_refused_or_not_answered()
    {
        var (session, target, _, _) = Setup();
        await session.GetMetadataAsync();
        var writes = new[] { new RemoteWrite("StrRaTabOwner", new AdminMessage { SetOwner = new User { LongName = "Neu" } }) };

        target.Refuse = m => m.PayloadVariantCase == Kind.BeginEditSettings ? Routing.Types.Error.AdminPublicKeyUnauthorized : null;
        var refused = await session.SaveAsync(writes, paceMs: 10);
        Assert.Equal(RemoteSaveStage.BeginRefused, refused.Stage);
        Assert.Equal(Routing.Types.Error.AdminPublicKeyUnauthorized, refused.Begin.Error);

        target.Refuse = null;
        target.Drop = m => m.PayloadVariantCase == Kind.BeginEditSettings;
        Impatient(session);
        var silent = await session.SaveAsync(writes, paceMs: 10);
        Assert.Equal(RemoteSaveStage.BeginUnanswered, silent.Stage);

        Assert.DoesNotContain(target.Kinds, k => k is Kind.SetOwner or Kind.CommitEditSettings);
    }

    [Fact]
    public async Task A_lost_connection_ends_what_waits_and_refuses_what_comes()
    {
        var (session, target, _, _) = Setup();
        await session.GetMetadataAsync();
        session.RequestTimeoutMs = 30000;
        target.Drop = _ => true;

        var read = session.GetOwnerAsync();
        var write = session.SendActionAsync(new AdminMessage { RebootSeconds = 3 });
        Assert.True(SpinWait.SpinUntil(() => target.Received.Count >= 3, TimeSpan.FromSeconds(5)));
        int generation = session.Generation;

        session.NotifyDisconnected();
        Assert.Equal(RemoteFailure.NotConnected, (await read.WaitAsync(TimeSpan.FromSeconds(5))).Failure);
        Assert.Equal(RemoteWriteState.NotConnected, (await write.WaitAsync(TimeSpan.FromSeconds(5))).State);
        Assert.False(session.IsConnected);
        Assert.NotEqual(generation, session.Generation);

        int before = target.Received.Count;
        Assert.Equal(RemoteFailure.NotConnected, (await session.GetOwnerAsync()).Failure);
        Assert.Equal(RemoteWriteState.NotConnected, (await session.SendActionAsync(new AdminMessage { RebootSeconds = 3 })).State);
        Assert.Equal(RemoteSaveStage.NotConnected,
            (await session.SaveAsync(new[] { new RemoteWrite("x", new AdminMessage { SetOwner = new User() }) })).Stage);
        Assert.Equal(before, target.Received.Count);
    }

    [Fact]
    public async Task After_a_reconnect_the_session_works_on_the_new_service_and_fetches_a_new_passkey()
    {
        var (session, target, oldService, _) = Setup();
        await session.GetMetadataAsync();
        Assert.NotNull(session.PasskeyAge);

        session.NotifyDisconnected();
        var newService = target.NewService();
        session.Rebind(newService);
        Assert.True(session.IsConnected);
        Assert.Same(newService, session.Service);
        Assert.Null(session.PasskeyAge);                       // the old key is not trusted after a reconnect
        Assert.Null(oldService.GetRemoteSessionAge(A));

        Assert.Equal("Berg Nord", (await session.GetOwnerAsync()).Value!.LongName);
        int gets = target.Kinds.Count(k => k == Kind.GetConfigRequest);
        Assert.True((await session.SendActionAsync(new AdminMessage { RebootSeconds = 3 })).IsAcknowledged);
        Assert.Equal(gets, target.Kinds.Count(k => k == Kind.GetConfigRequest));   // the owner answer brought the key
    }

    [Fact]
    public async Task A_connection_that_throws_gives_an_outcome_not_an_exception()
    {
        var (session, target, svc, _) = Setup();
        await session.GetMetadataAsync();
        target.ThrowOnWrite = true;

        var read = await session.GetOwnerAsync();
        Assert.Equal(RemoteFailure.SendFailed, read.Failure);
        Assert.Contains("closed", read.Detail);
        Assert.Equal(0, svc.PendingRemoteAdminRequests);

        var write = await session.SendActionAsync(new AdminMessage { RebootSeconds = 3 });
        Assert.Equal(RemoteWriteState.SendFailed, write.State);

        var save = await session.SaveAsync(new[] { new RemoteWrite("x", new AdminMessage { SetOwner = new User() }) });
        Assert.Equal(RemoteSaveStage.SendFailed, save.Stage);
    }

    [Fact]
    public async Task A_contact_without_a_public_key_is_not_sent()
    {
        var (session, target, _, _) = Setup();
        await session.GetMetadataAsync();
        Assert.Null(await session.AddContactAsync(0x77));
        Assert.Empty(target.Writes);
    }
}
