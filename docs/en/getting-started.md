# 🚀 Getting Started & Connection

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/schnellstart/)

## Installation in 5 steps

1. **Download:** Get the latest `MeshhessenClient.exe` from [Releases](https://github.com/SMLunchen/mh_windowsclient/releases) — the EXE ships with the complete .NET runtime (self-contained), **nothing to install**
2. **Connect device:** Plug in your Meshtastic device via USB (or have TCP/Bluetooth ready)
3. **Launch:** Double-click `MeshhessenClient.exe` – the app runs directly, no installer
4. **Connect:** Select connection type (Serial, TCP, or Bluetooth) → click "Connect". If you always use the same device, enable "Connect automatically to the last used device on start" under Settings → Connection – for Bluetooth the client scans for devices first
5. **Start:** Wait 3–10 seconds for channels to load, then send messages

> Only if you [build the client from source](technical.md#building-from-source) do you need the .NET 8 SDK.

> The app is fully offline-capable. No cloud, no registration, no telemetry to the developer.

### ⚠️ Windows SmartScreen

On first launch Windows SmartScreen may warn about an "unknown publisher" — normal for unsigned open-source downloads: the EXE is not signed with a (paid) code-signing certificate. **"More info" → "Run anyway"** starts the app. To be safe, download only from the official [GitHub releases](https://github.com/SMLunchen/mh_windowsclient/releases) and compare the SHA-256 checksum published there (PowerShell: `Get-FileHash MeshhessenClient.exe`).

### What the app writes to disk

Everything stays in the EXE directory (portable, USB-stick friendly): `meshhessen-client.ini` (settings), `telemetry.db` (telemetry), `maptiles/` and `vectortiles/` (map cache), `logs/` (message logs), `traceroutes/` (saved traceroutes). What of it is confidential is listed under [Stored data, privacy and passing the client on](#stored-data-privacy-and-passing-the-client-on).

## Connection types

| Type | Transport | Notes |
|----|----|----|
| USB/Serial | COM port, 115200 baud | Wake-up sequence, device debug text detected and logged separately |
| TCP/WiFi | TCP socket | Configurable hostname/IP + port |
| Bluetooth | BLE GATT | Direct FromRadio/ToRadio packets |

* **Remember last connection** – connection type (Serial / BT / WiFi) and last used BT device are saved and pre-selected on next launch
* **Network nodes (WiFi/LAN)** – the "Host" field is a list: **★** saved nodes with a name of your own, **🕘** recently connected addresses (with the name of the node behind them), **🔍** nodes found on the local network. The ★ button saves the entered address under a name, renames it or removes it. The 🔍 button searches the local network for Meshtastic nodes the way the phone apps do (mDNS). The search only reaches nodes on the same network; some routers and guest networks block it

<img alt="Meshhessen Client – connection bar: host list for network nodes with the favourite button and the local network search" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/connection-network-bar.png" />

* **Window placement** – size, position and "maximized" of the main window are remembered, and likewise for the radio echo window and the [map in its own window](map.md#on-the-map). If one of the two was open on exit, it opens again on the next start. If the remembered position lies on a monitor that is no longer connected, the window starts at its default size
* **Auto-reconnect** – after settings changes that require a device reboot
* **Per-node station name** – a dedicated station name per connected node (✏ button next to the Connect button)

### Bluetooth keeps dropping?

If the debug log shows `[BLE] Device disconnected` over and over, followed by 10–50 seconds in which the client cannot reconnect ("Meshtastic service not found … Unreachable"), the radio link is breaking down – the client is not closing it. After the third drop within 10 minutes the client shows a hint explaining this.

The most common cause is a **weak radio path**: node in the attic, PC one or two floors below, a weak Bluetooth adapter in the PC, or 2.4 GHz interference (Wi-Fi, USB 3 devices right next to the adapter). Typical signs: the link drops in the middle of a data burst – for example while the node list loads after connecting – and the node is unreachable for a few seconds until Windows finds it again. Remedy: reduce the distance or use a Bluetooth adapter with an external antenna.

The client softens this: when it auto-reconnects to the same node it no longer re-downloads the node list, only config and channels (the long download was the moment weak links usually broke), and the pauses between attempts grow with every failure. When connecting it logs the node's signal strength ("Node signal during connect: −87 dBm") – values below about −85 dBm are too weak. For troubleshooting, Settings → Debug offers "Read the node's log over Bluetooth"; it needs "Debug log over API" enabled in the node's Security config and puts extra load on the radio link.

**How the client reads:** it reads the node only when the node has announced something (FROMNUM notification) or the client has just sent something – the way the Android app and the Python CLI do. A safety look every 1.5 seconds covers a notification Windows swallowed. When connecting it asks for the fastest connection interval so config and node list load quickly, and releases it afterwards; the node may then choose its own, calmer interval. The setting **"Gentle Bluetooth mode"** (Settings → Bluetooth) skips the fast interval altogether: the node list loads more slowly, a weak link gets more breathing room. After repeated drops the client offers this mode right in the hint dialog.

#### 📶 Bluetooth indicator in the header

On a Bluetooth link **📶 −72 dBm** appears next to the green connection dot: the node's signal strength measured while connecting. Windows reports no value for an established link, so the number only changes on the next connect; "📶 –" means no advertising packet was heard while connecting. Hovering shows the link counters, a click opens them as a panel with **"Copy"** – just paste it into a bug report. The same numbers land in the log every 10 minutes and on disconnect as `[BLE] Link stats`.

| Line | Meaning |
|---|---|
| **Signal at connect** | Strength of the node's advertising packets in dBm, plus the number of packets heard. −70 dBm and better is good, down to −85 dBm fair, below that weak – then the radio path explains the drops. |
| **Mode · phase** | *fast* (default) or *gentle* (setting). *Initialising* = fast interval requested while config and node list load; *steady* = request released, the node picks its own interval. |
| **Connection interval** | The interval Windows negotiated in ms, plus latency and supervision timeout. About 15 ms while loading, typically 30–50 ms afterwards. Windows 11 22H2 and newer only; older versions do not report it. |
| **Connected for** | Duration of the current link. |
| **Reads** | All queries to the node, with the share that came back empty, with data and failed. A high empty share is normal (safety poll). Failures should stay at 0 – three in a row count as a lost link. |
| **FROMNUM notifications** | How often the node announced new data, and whether the subscription is in place. If the number stays at 0 for long on an established link, notifications do not arrive on this adapter and the safety poll alone carries the link. |
| **Drains** | What triggered reading: a notification, our own write, or the safety poll (interval in brackets). On a healthy link notification and write dominate. |
| **Writes** | Packets sent to the node and how many failed. |

**Pairing:** the client **never removes a Windows pairing without asking**. If the node is unreachable (off, out of range, rebooting) it simply keeps trying. Only when the node answers and the stored pairing no longer fits it – typical after a firmware update, factory reset or Bluetooth OTA – does it ask whether to remove the pairing and pair afresh; during the automatic reconnect not before the second such finding, and only once.

Second cause on **nRF52 boards (RAK4631, T-Echo, ThinkNode M1/M6, T114, T1000-E …) on firmware older than 2.8.0**: this firmware switches Bluetooth off completely as soon as a serial client opens the Meshtastic API over USB – the Python CLI, the web client, a phone on a USB cable or a second client instance. Bluetooth only comes back when that client disconnects, or after 15 minutes at the latest. This only affects nodes with a computer actually attached to their USB port – a plain power supply does not count. Remedy: unplug the USB data link or close the other program – or update the firmware to **2.8.0 or newer** ([firmware update](firmware-update.md)), where this is fixed. The Meshhessen Client itself tells the node that the session is over when disconnecting (`disconnect`), so Bluetooth is free again right after a serial session in the client.

## System & UI

* **Update check** – automatically checks for new versions on startup; a clickable hint appears in the status bar if an update is available (offline-safe)
* **Multi-language** – German and English (switchable in settings)
* **Settings on seven pages** – the navigation on the left, the chosen page in the middle: General (language, appearance, connection, Bluetooth, time sync, remote administration), Notifications (with radio echo), Map, Messages, Data and analysis, Kiosk and Debug. "Save settings" applies to all pages together; the "Unsaved changes" hint also appears when the changed page is not on screen. Node configuration and device info stay on the right
* **Selectable colour scheme** under Settings → General: light mode, dark mode, follow Windows and five designs (grey, navy, light blue, orange, phosphor). Every window of the client follows the chosen scheme. A colour you gave a node stays in every design, and the lettering on it adapts
* **Text size in five steps** (85 to 150 %), also under Settings → General: makes text and controls larger or smaller in all windows, the map keeps its scale
* ModernWPF Fluent design
* **Automatic logging** of all messages (`logs/`)
* **Debug tab** with live log for troubleshooting
* **Meshhessen quick-config** – one-click Short Slow + EU868 + Meshhessen channel setup

<img alt="Meshhessen Client – settings with the navigation on the left, on the General page the open colour scheme list with its eight entries" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/settings-pages.png" />

### Colour scheme and text size

The colour scheme is under Settings → General → Appearance. The choice applies at once and in every open window, in menus, message boxes and drawn charts too.

| Choice | Look |
|---|---|
| **Light mode** | light background |
| **Dark mode** | black background |
| **Follow Windows** | light or dark as set in Windows; changes along when Windows switches |
| **Grey (dark)** | dark grey, one step lighter than dark mode |
| **Navy (dark blue)** | dark blue |
| **Light blue** | light, reminiscent of Windows XP and 7 |
| **Orange (dark)** | warm dark background with orange accents |
| **Phosphor (green on black)** | green lettering on an almost black background, like a monochrome monitor |

Six of the eight entries side by side, each showing the "Nodes" tab:
<img alt="Meshhessen Client – the six designs light mode, grey, navy, light blue, orange and phosphor compared on the Nodes tab, with the fixed node colours in every design" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/designs.png" />

The colour you gave a node stays the same in every design. The lettering on it follows the colour: black on yellow, cyan or green, white on purple or brown. The chat bubbles stay close to grey, so that the tint of a node remains visible on them:
<img alt="Meshhessen Client – chat with tinted bubbles in the designs light blue and orange" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/designs-chat.png" />

The text size sits right below it, in five steps: 85, 100, 115, 130 and 150 %. It makes text and controls larger or smaller in all windows, menus and tooltips. The map keeps its scale. When the window is no longer wide enough, the top bar wraps into several rows:
<img alt="Meshhessen Client – text size Normal (100 %) and Very large (150 %) compared, at 150 % the top bar wraps" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/text-size.png" />

## Message logs

All messages are logged automatically under `[EXE directory]/logs/`:

* `Channel_0_Primary.log` – channel history
* `DM_DEADBEEF_Alice.log` – direct messages

## Application log

The client writes its log to `meshhessen-client.log` next to the EXE. Every line carries time and level: `INF` for what happened, `WRN` for warnings, `ERR` for errors and `DBG` for detail lines.

* **Slim file:** by default the file holds events, warnings and errors. The detail lines for every packet, node and step stay out; connecting takes about 50 lines instead of 900
* **Nothing is lost:** the client keeps the last 300 detail lines in memory. When a warning or an error occurs it writes them to the log first, marked `CTX` and with their own time. A problem therefore still arrives with the lines that led up to it
* **"Verbose log"** (Settings → Debug) writes every detail line to the file at once, as before
* **The Debug tab** always shows all lines live, whatever this switch says

* **Size:** a file grows to 5 MB at most. Then it becomes `meshhessen-client.1.log`, older ones move to `.2` and `.3`, the oldest is dropped. Together that is about 20 MB at most, and a long session keeps its history
* **Keys and passwords are not in the log.** When the client writes settings to the device, the log only names the kind and size of the message
* **Three debug switches change that** (Settings → Debug, all off by default):
    * **"Write keys and passwords to the log"** – admin messages are logged in full, with the Wi-Fi password, MQTT password, channel keys, private key and the security number of a key verification
    * **"Serial data debug (hex dump)"** and **"Bluetooth debug"** – everything that crosses the connection as hex. That includes the device configuration and therefore keys and passwords as well
* **Before passing a log on:** the log itself notes from when on one of these switches was on, those lines start with `[LOG]`. Logs from versions up to 1.7.4 always contain configuration writes in full; remove the lines with `payload[` there
* **Second instance:** when the client runs twice from the same folder, the second instance writes to `meshhessen-client.pid<number>.log`

The debug switches on the "Debug" page of the settings:
<img alt="Meshhessen Client – debug switches in the settings, among them writing keys and passwords to the log" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/settings-debug.png" />

## Stored data, privacy and passing the client on

The client keeps everything in the EXE directory and **encrypts none of it**. Whoever gets hold of the folder or the USB stick can read all of it. So sort things out before you pass a copy on, lend the stick or upload a log:

| File or folder | Content | Sensitivity |
|---|---|---|
| `firmware\backups\` | Configuration backups as JSON: channel keys, private key of the node, Wi-Fi password, MQTT credentials | Very high. Whoever has this file can clone the node and read all channels |
| `messages\` | Message history as a database, decrypted direct messages included | High |
| `logs\` | Message logs as text, per channel and per conversation partner | High |
| `meshhessen-client.log` and older log files | Application log. From 1.7.4.1 on without keys and passwords as long as the debug switch for them is off; logs from older versions may contain them | High, depending on content |
| `telemetry.db` | Telemetry, positions and position history of the nodes, traceroutes, radio links, the "Who's pinging us?" journal; with the online source of the Mesh Observatory switched on also nodes and links from the Hesse map | Location and infrastructure data, high depending on the use |
| `locationlogs\` | Position log per node as CSV, when switched on | Location data |
| `traceroutes\` | Saved traceroutes with the nodes involved | Infrastructure data |
| `node_keys.csv` | Public keys of the nodes heard, with their names | The keys are public, but the list shows whom the node knows |
| `meshhessen-client.ini` | Settings: your own map position, last used addresses and ports, kiosk password as a hash | Medium |
| `dashboards.json`, `telemetry_polling.json` | Dashboards and polling plans with node numbers | Low |
| `meshtasticd\` | Files of the MeshStick assistant | Low |
| `maptiles\`, `vectortiles\`, `webview2-data\`, `firmware\` without `backups` | Map, browser and firmware cache | Low; shows which areas were looked at |

The client holds the keys of the connected node in memory only. They reach the disk solely through a configuration backup, or through the application log when the debug switch "Write keys and passwords to the log" is on.

**A clean copy to pass on** consists of the EXE alone. On first start the client creates everything else anew. If maps are to go along, add `maptiles` and `vectortiles`.

**On a USB stick in the field:** treat the stick like a radio with the key loaded. If it is lost, the message history is in someone else's hands. If a configuration backup is on it, everything in it counts as known: the channel keys, the private key of the node and the credentials for Wi-Fi and MQTT. Then change the channel keys, generate a new key pair on the node and change the passwords for Wi-Fi and MQTT. If the node was entered as an admin of other nodes, remove its old public key from their admin keys. With firmware 2.8 the node also gets a new number with the new key, and the people you talk to need its new public key. An encrypted stick, for example with BitLocker To Go, takes the edge off a loss.

## Known limitations

* Tested with firmware 2.x
* T-Deck: channels are not always included in the config sequence (retry workaround active) – the T-Deck is barely keeping up with itself, so everything takes a bit longer there…

## Further reading

* [🗺️ Map & offline use](map.md)
* [📨 Messaging & communication](messaging.md)
* [📊 Telemetry & radio analysis](telemetry.md)
* [🔧 Node management & remote admin](node-management.md)
* [🖧 Virtual Node](virtual-node.md) · [🔧 T-Deck assistant](t-deck.md) · [🔒 Kiosk mode](kiosk.md)
* [🏗️ Technology & protocol](technical.md)
