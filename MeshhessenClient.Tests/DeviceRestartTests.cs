using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Tests;

/// <summary>
/// After saving the node configuration over a network connection the client stayed "connected" to a device
/// that had restarted and forgotten the session; the link watchdog noticed minutes later (seen 2026-12-16).
/// The protocol service now announces a restart it caused, and the window reconnects when it is due.
/// </summary>
public class DeviceRestartTests
{
    [Fact]
    public void Commit_and_resets_restart_after_the_firmware_delay()
    {
        Assert.Equal(7, MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { CommitEditSettings = true }));
        Assert.Equal(7, MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { NodedbReset = true }));
        Assert.Equal(7, MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { NodedbReset = false }));
        Assert.Equal(7, MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { FactoryResetConfig = 1 }));
        Assert.Equal(7, MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { FactoryResetDevice = 1 }));
    }

    [Fact]
    public void A_reboot_restarts_after_the_requested_delay_and_a_negative_one_cancels()
    {
        Assert.Equal(3, MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { RebootSeconds = 3 }));
        Assert.Equal(0, MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { RebootSeconds = 0 }));
        Assert.Null(MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { RebootSeconds = -1 }));
    }

    [Fact]
    public void Reads_single_writes_and_a_shutdown_do_not_announce_a_restart()
    {
        Assert.Null(MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { GetConfigRequest = AdminMessage.Types.ConfigType.LoraConfig }));
        Assert.Null(MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { BeginEditSettings = true }));
        Assert.Null(MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { SetFavoriteNode = 5 }));
        Assert.Null(MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { ShutdownSeconds = 3 }));   // off, not back
        Assert.Null(MeshtasticProtocolService.RestartDelaySeconds(new AdminMessage { SetConfig = new Config { Lora = new Config.Types.LoRaConfig() } }));
    }

    /// <summary>Goes through the real send path. Takes about four seconds: without a device the service
    /// waits that long for a session key before it sends anyway.</summary>
    [Fact]
    public async Task Rebooting_our_node_announces_the_restart()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        var announced = new List<int>();
        svc.LocalRestartExpected += (_, seconds) => announced.Add(seconds);

        await svc.RebootAsync(4);
        Assert.Equal(new[] { 4 }, announced);
    }
}
