# 🏗️ Technology & Protocol

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/technik/)

## Technical overview

| Component | Technology |
|----|----|
| UI | WPF .NET 8, ModernWPF (Fluent) |
| Protocol | Meshtastic Protobuf over Serial/TCP/BLE |
| Map | Mapsui 4.1 (raster) + MapLibre GL in WebView2 (vector) |
| Serialization | Google.Protobuf, System.Text.Json |
| Connection | Serial (0x94 0xC3 framing), TCP/WiFi, Bluetooth Low Energy |

**Connection types:**

| Type | Transport | Framing | Notes |
|----|----|----|----|
| USB/Serial | COM port, 115200 baud | 4-byte header (0x94 0xC3 + length) | Wake-up sequence, debug text interleaved |
| TCP/WiFi | TCP socket | 4-byte header (same as serial) | Configurable hostname/IP + port |
| Bluetooth | BLE GATT characteristics | Raw protobuf (no framing) | Direct FromRadio/ToRadio packets |

**Connection sequence:**

```
Windows Client → USB/Serial | TCP/WiFi | BLE → Meshtastic Node → LoRa → Mesh
```

1. Open connection → send wake-up sequence (Serial/TCP only) → send `want_config_id`
2. Receive `my_info`, `node_info` (×N), `channel` (×8), `config`, `config_complete_id`
3. If channels are missing (e.g. T-Deck): retry mechanism up to 3 rounds via `GetChannelRequest`
4. Ready for MeshPackets
5. **Keepalive:** a `heartbeat` to the device every 5 minutes — otherwise the firmware closes its client API after 15 minutes without an inbound message (serial and TCP) and silently stops delivering packets. Firmware ≥ 2.8 answers every heartbeat with a `queueStatus`; if two replies in a row are missing (or, on older firmware, no frame at all for 45 minutes) the client re-establishes the connection automatically

## Serial protocol (robustness)

* Max. packet length 512 bytes (per Meshtastic spec), beyond that = corrupt → skip false start
* Protection against partial header loss (trailing 0x94 byte preserved on buffer clear)
* Stale-packet timeout: incomplete packets discarded after 5 s
* Device debug text (ANSI codes) is detected, stripped and logged separately
* Auto-recovery (serial): if the device delivers only debug text and no protobuf packet for 60 s, the client sends the wake-up sequence and `want_config_id` to bring it back into protobuf mode. This is independent of the keepalive above: the heartbeat keeps the device interface open, the link watchdog rebuilds a dead connection, and this recovery only acts when text arrives instead of protobuf

## Error detection (device logs)

| Code | Description |
|----|----|
| TxWatchdog | Transmit watchdog fired: a LoRa transmission was not completed. The firmware lists it as a software error, which does not settle the cause |
| NoRadio | No LoRa radio found |
| TransmitFailed | The radio chip did not confirm a transmission. The firmware lists it as a hardware failure; a single occurrence does not prove a defect |
| Brownout | CPU voltage below minimum |
| SX1262Failure | SX1262 radio self-test failed |
| FlashCorruptionRecoverable | Flash corruption detected (repaired) |
| FlashCorruptionUnrecoverable | Flash corruption (unrepairable) |

## Building from source

**Requirements:** .NET 8.0 SDK, Windows 10/11 x64

```bash
git clone https://github.com/SMLunchen/mh_windowsclient.git
cd mh_windowsclient
git submodule update --init --recursive
dotnet publish MeshhessenClient/MeshhessenClient.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -o public
```

The EXE will be at `public\MeshhessenClient.exe`. Alternatively, run `build.bat`.
