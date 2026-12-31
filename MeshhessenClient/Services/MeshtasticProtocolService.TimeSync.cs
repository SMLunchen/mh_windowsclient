using Google.Protobuf;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>
/// Setting the node's clock. The client used to send a POSITION packet that carried only a time to its own
/// node. In the firmware's PositionModule that packet replaces the node's local position (latitude and
/// longitude 0 until the next GPS fix), and on a node with a fixed position the handler returns before the
/// clock is touched (only T-Watch builds set it there). It also used up the slot of the 10-second limit for
/// position packets from the client. Firmware 2.5.0 added <c>AdminMessage.set_time_only</c> for exactly
/// this (AdminModule.cpp, firmware commit 9dad62e3c4 of 2024-08-17); the Android app uses it.
/// </summary>
public partial class MeshtasticProtocolService
{
    /// <summary>True when the firmware knows <c>set_time_only</c> (2.5.0 and later). An unknown version
    /// (metadata not received) counts as old: the POSITION packet is understood by every firmware.</summary>
    public static bool SupportsSetTimeOnly(string? firmwareVersion) => FirmwareCaps.AtLeast(firmwareVersion, 2, 5, 0);

    /// <summary>
    /// Sets the clock of the connected node to this computer's time: <c>set_time_only</c> on firmware 2.5.0
    /// and later, the time-only POSITION packet on older firmware. Returns true when the packet went out.
    /// </summary>
    public async Task<bool> SendTimeSyncAsync()
    {
        if (_myNodeId == 0) return false;
        try
        {
            uint nowUnix = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (SupportsSetTimeOnly(GetFirmwareVersion()))
            {
                await SendAdminMessageAsync(new AdminMessage { SetTimeOnly = nowUnix });
                Logger.Info($"Time sync sent (set_time_only): {nowUnix} ({DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss} UTC)");
                return true;
            }

            var meshPacket = new MeshPacket
            {
                From = _myNodeId,
                To   = _myNodeId,
                Decoded = new Data
                {
                    Portnum = PortNum.PositionApp,
                    Payload = new Position { Time = nowUnix }.ToByteString(),
                },
                Id = NewPacketId(),
            };
            await SendToRadioAsync(new ToRadio { Packet = meshPacket });
            Logger.Info($"Time sync sent (position packet, firmware before 2.5): {nowUnix} ({DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss} UTC)");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"Time sync failed: {ex.Message}");
            return false;
        }
    }
}
