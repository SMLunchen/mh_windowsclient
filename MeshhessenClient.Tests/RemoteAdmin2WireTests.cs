using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
// The main project maps these via global usings; the test project must name them explicitly.
using DeviceConfig = Meshtastic.Protobufs.Config.Types.DeviceConfig;
using LoRaConfig = Meshtastic.Protobufs.Config.Types.LoRaConfig;

namespace MeshhessenClient.Tests;

/// <summary>
/// Remote administration on the wire: an answer completes the request it belongs to and nothing else.
/// Before, answers were matched by sender only: a late answer completed the next request with the wrong
/// content, and any admin packet from the target overwrote the session passkey.
/// </summary>
public class RemoteAdmin2WireTests
{
    private const uint Me = RemoteAdmin2Target.Me;
    private const uint A = RemoteAdmin2Target.Node;

    private static (MeshtasticProtocolService svc, FakeConnectionService fake) Setup()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(RemoteAdmin2Target.Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        return (svc, fake);
    }

    private static MeshPacket Sent(FakeConnectionService fake, int index) =>
        ToRadio.Parser.ParseFrom(fake.Written[index].AsSpan(4).ToArray()).Packet;

    /// <summary>Starts a request and hands back its task and the packet that went out.</summary>
    private static (Task<RemoteAdminReply> Task, MeshPacket Packet) Ask(
        MeshtasticProtocolService svc, FakeConnectionService fake, AdminMessage request, int timeoutMs = 5000, uint to = A)
    {
        int before = fake.Written.Count;
        var task = svc.SendRemoteAdminRequestDetailedAsync(to, request, timeoutMs);
        Assert.True(SpinWait.SpinUntil(() => fake.Written.Count > before, TimeSpan.FromSeconds(5)));
        return (task, Sent(fake, before));
    }

    private static void Answer(FakeConnectionService fake, uint from, AdminMessage answer, uint requestId) =>
        fake.Receive(RemoteAdmin2Target.Frame(RemoteAdmin2Target.AdminPacket(from, answer, requestId)));

    private static AdminMessage OwnerAnswer(string name, byte key = 1) => new()
    {
        GetOwnerResponse = new User { LongName = name },
        SessionPasskey = ByteString.CopyFrom(Enumerable.Repeat(key, 8).ToArray()),
    };

    [Fact]
    public async Task An_answer_completes_only_the_request_whose_id_it_carries()
    {
        var (svc, fake) = Setup();
        var (task, packet) = Ask(svc, fake, new AdminMessage { GetOwnerRequest = true }, timeoutMs: 8000);
        Assert.True(packet.Decoded.WantResponse);

        Answer(fake, A, OwnerAnswer("someone else's answer"), packet.Id + 1);
        Answer(fake, A, OwnerAnswer("no id at all"), 0);
        await Task.Delay(100);
        Assert.False(task.IsCompleted);

        Answer(fake, A, OwnerAnswer("mine"), packet.Id);
        var reply = await task;
        Assert.True(reply.IsAnswer);
        Assert.Equal("mine", reply.Message!.GetOwnerResponse.LongName);
        Assert.Equal(0, svc.PendingRemoteAdminRequests);
    }

    [Fact]
    public async Task A_late_answer_to_a_timed_out_request_does_not_complete_the_next_one()
    {
        var (svc, fake) = Setup();
        // channel 0 is asked for and never answered in time
        var (first, firstPacket) = Ask(svc, fake, new AdminMessage { GetChannelRequest = 1 }, timeoutMs: 150);
        Assert.True((await first).TimedOut);

        // channel 1 is asked for; now the answer for channel 0 arrives
        var (second, secondPacket) = Ask(svc, fake, new AdminMessage { GetChannelRequest = 2 }, timeoutMs: 8000);
        Answer(fake, A, new AdminMessage { GetChannelResponse = new Channel { Settings = new ChannelSettings { Name = "zero" } } }, firstPacket.Id);
        await Task.Delay(100);
        Assert.False(second.IsCompleted);   // it used to become "channel 1"

        Answer(fake, A, new AdminMessage { GetChannelResponse = new Channel { Settings = new ChannelSettings { Name = "one" } } }, secondPacket.Id);
        Assert.Equal("one", (await second).Message!.GetChannelResponse.Settings.Name);
    }

    [Fact]
    public async Task An_answer_of_another_kind_or_another_section_is_dropped()
    {
        var (svc, fake) = Setup();
        var (task, packet) = Ask(svc, fake,
            new AdminMessage { GetConfigRequest = AdminMessage.Types.ConfigType.LoraConfig }, timeoutMs: 8000);

        Answer(fake, A, OwnerAnswer("not a config"), packet.Id);
        Answer(fake, A, new AdminMessage { GetConfigResponse = new Config { Device = new DeviceConfig() } }, packet.Id);
        await Task.Delay(100);
        Assert.False(task.IsCompleted);

        Answer(fake, A, new AdminMessage { GetConfigResponse = new Config { Lora = new LoRaConfig { HopLimit = 5 } } }, packet.Id);
        Assert.Equal(5u, (await task).Message!.GetConfigResponse.Lora.HopLimit);
    }

    [Fact]
    public async Task An_answer_from_another_node_is_dropped()
    {
        var (svc, fake) = Setup();
        var (task, packet) = Ask(svc, fake, new AdminMessage { GetOwnerRequest = true }, timeoutMs: 300);
        Answer(fake, 0x77, OwnerAnswer("impostor"), packet.Id);
        Assert.True((await task).TimedOut);
    }

    [Fact]
    public async Task A_foreign_admin_packet_neither_completes_a_request_nor_replaces_the_passkey()
    {
        var (svc, fake) = Setup();
        // a real answer gives us the passkey 01…
        var (first, firstPacket) = Ask(svc, fake, new AdminMessage { GetOwnerRequest = true });
        Answer(fake, A, OwnerAnswer("target", key: 1), firstPacket.Id);
        await first;

        var (pending, pendingPacket) = Ask(svc, fake, new AdminMessage { GetDeviceMetadataRequest = true }, timeoutMs: 400);
        var foreignKey = ByteString.CopyFrom(Enumerable.Repeat((byte)9, 8).ToArray());
        // the target asks US something, and sends a write: neither is an answer
        Answer(fake, A, new AdminMessage { GetOwnerRequest = true, SessionPasskey = foreignKey }, pendingPacket.Id);
        Answer(fake, A, new AdminMessage { RebootSeconds = 5, SessionPasskey = foreignKey }, pendingPacket.Id);
        // an answer nobody asked for
        Answer(fake, A, new AdminMessage { GetOwnerResponse = new User(), SessionPasskey = foreignKey }, 0x7777);
        Assert.True((await pending).TimedOut);

        int before = fake.Written.Count;
        await svc.SendRemoteAdminWriteAsync(A, new AdminMessage { RebootSeconds = 3 });
        var write = AdminMessage.Parser.ParseFrom(Sent(fake, before).Decoded.Payload);
        Assert.Equal(Enumerable.Repeat((byte)1, 8).ToArray(), write.SessionPasskey.ToByteArray());
    }

    [Fact]
    public async Task A_refusal_belongs_to_the_request_it_names()
    {
        var (svc, fake) = Setup();
        var (task, packet) = Ask(svc, fake, new AdminMessage { GetOwnerRequest = true });
        fake.Receive(RemoteAdmin2Target.Frame(RemoteAdmin2Target.RoutingPacket(A, packet.Id, Routing.Types.Error.AdminPublicKeyUnauthorized)));
        var reply = await task;
        Assert.True(reply.IsRefused);
        Assert.Equal(Routing.Types.Error.AdminPublicKeyUnauthorized, reply.Error);
        Assert.False(reply.TimedOut);
        Assert.Equal(0, svc.PendingRemoteAdminRequests);
    }

    [Fact]
    public async Task A_send_that_throws_leaves_no_request_waiting()
    {
        var (svc, target) = RemoteAdmin2Target.Create();
        target.ThrowOnWrite = true;
        await Assert.ThrowsAnyAsync<Exception>(() =>
            svc.SendRemoteAdminRequestDetailedAsync(A, new AdminMessage { GetOwnerRequest = true }, 2000));
        Assert.Equal(0, svc.PendingRemoteAdminRequests);
    }

    [Fact]
    public async Task Withdrawn_requests_end_at_once()
    {
        var (svc, fake) = Setup();
        var (task, _) = Ask(svc, fake, new AdminMessage { GetOwnerRequest = true }, timeoutMs: 30000);
        Assert.Equal(1, svc.CancelRemoteAdminRequests(A));
        var reply = await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(reply.Cancelled);
        Assert.False(reply.TimedOut);
    }

    [Fact]
    public async Task The_passkey_age_counts_from_the_last_answer_that_carried_it()
    {
        var (svc, fake) = Setup();
        var now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        svc.RemoteAdminClock = () => now;
        Assert.Null(svc.GetRemoteSessionAge(A));

        var (first, firstPacket) = Ask(svc, fake, new AdminMessage { GetOwnerRequest = true });
        Answer(fake, A, OwnerAnswer("target"), firstPacket.Id);
        await first;
        now = now.AddSeconds(100);
        Assert.Equal(100, svc.GetRemoteSessionAge(A)!.Value.TotalSeconds);

        // the same key again: the firmware hands it out only while it is younger than 150 s, so it is good
        // for another 150 s from here
        var (second, secondPacket) = Ask(svc, fake, new AdminMessage { GetOwnerRequest = true });
        Answer(fake, A, OwnerAnswer("target"), secondPacket.Id);
        await second;
        Assert.Equal(0, svc.GetRemoteSessionAge(A)!.Value.TotalSeconds);

        svc.ClearRemoteSessionKey(A);
        Assert.Null(svc.GetRemoteSessionAge(A));
        Assert.True(MeshtasticProtocolService.RemoteSessionMaxAge < MeshtasticProtocolService.RemoteSessionGuaranteed);
        Assert.True(MeshtasticProtocolService.RemoteSessionMaxAgeForSave < MeshtasticProtocolService.RemoteSessionMaxAge);
    }

    [Fact]
    public void Every_section_type_has_the_section_it_asks_for()
    {
        // "LoraConfig" asks for the section "Lora": a spelling this client cannot pair would let any section pass
        var config = Enum.GetNames<Config.PayloadVariantOneofCase>().Select(MeshtasticProtocolService.RemoteSectionName).ToHashSet();
        foreach (var type in Enum.GetNames<AdminMessage.Types.ConfigType>())
            Assert.Contains(MeshtasticProtocolService.RemoteSectionName(type), config);

        var module = Enum.GetNames<ModuleConfig.PayloadVariantOneofCase>().Select(MeshtasticProtocolService.RemoteSectionName).ToHashSet();
        foreach (var type in Enum.GetNames<AdminMessage.Types.ModuleConfigType>())
            Assert.Contains(MeshtasticProtocolService.RemoteSectionName(type), module);
    }

    [Fact]
    public void Requests_are_paired_with_their_answers_by_name()
    {
        var owner = new AdminMessage { GetOwnerResponse = new User() };
        Assert.True(MeshtasticProtocolService.AnswersRemoteRequest(new AdminMessage { GetOwnerRequest = true }, owner));
        Assert.False(MeshtasticProtocolService.AnswersRemoteRequest(new AdminMessage { GetDeviceMetadataRequest = true }, owner));
        Assert.False(MeshtasticProtocolService.AnswersRemoteRequest(new AdminMessage { GetOwnerRequest = true },
            new AdminMessage { GetOwnerRequest = true }));
        // the session key section, as the client asks for it by number
        Assert.True(MeshtasticProtocolService.AnswersRemoteRequest(
            new AdminMessage { GetConfigRequest = (AdminMessage.Types.ConfigType)8 },
            new AdminMessage { GetConfigResponse = new Config { Sessionkey = new Config.Types.SessionkeyConfig() } }));
        Assert.True(MeshtasticProtocolService.IsRemoteAdminAnswer(new AdminMessage { GetChannelResponse = new Channel() }));
        Assert.False(MeshtasticProtocolService.IsRemoteAdminAnswer(new AdminMessage { SetOwner = new User() }));
    }
}
