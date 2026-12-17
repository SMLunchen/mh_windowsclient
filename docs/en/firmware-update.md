# ⬆️ Firmware Update

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/firmware-update/)

The client updates your node's firmware directly – no web flasher, no command line – with a guided assistant in the **Tools tab** ("⬆️ Start firmware update …"). It works like the Meshtastic Android app: firmware from the official releases, a device catalog for validation, four transfer methods. Nothing is sent to the device until the pre-flight page shows no red item.

!!! warning "At your own risk"
    The assistant checks what can be checked on the PC – not radio drop-outs, power loss, an unsuitable bootloader or bugs in the firmware itself. If an update fails, the device may have to be restarted on site or recovered via USB/web flasher. The Meshhessen Client developers accept no liability for this.

## Transfer methods

| Method | Devices | Connection to the client | How it works |
|---|---|---|---|
| **📶 Wi-Fi OTA** | ESP32 (Heltec V3/V4, T-Beam, T-Deck, Station G2 …) | any; Wi-Fi must be configured on the node | The node reboots into its OTA loader and receives the firmware on TCP port 3232. The loader's IP is found via UDP beacon (PC on the same network). The loader verifies the SHA-256 hash and activates the image only on a match. It erases the previous firmware right at the start of the transfer (see [Recovery](#recovery)). Fastest method. |
| **🔵 Bluetooth OTA** | ESP32 | Bluetooth; from firmware 2.8.3 also USB or network | Same loader, but over Bluetooth LE: one packet → one acknowledgement. Takes a few minutes, needs no network – ideal with an external dongle and a directional antenna. |
| **🔵 Bluetooth DFU** | nRF52 (RAK4631, T-Echo, Heltec T114, Nano G2 …) | Bluetooth | Nordic DFU through the Adafruit bootloader. The client detects automatically whether the bootloader speaks **Legacy DFU** (the default on RAK & co.) or **Secure DFU**, resumes/retries after a link drop and clears a stuck DFU session. If interrupted the device stays in the bootloader – nothing is broken, just start again. |
| **💾 USB drive (UF2)** | nRF52, RP2040 | any + USB cable | The node reboots as a USB drive (bootloader); the client copies the `.uf2` automatically, the bootloader checks the chip family and reboots. The most robust method: the device is on the cable, and the bootloader stays reachable even after an interruption. |

**Not supported:** flashing ESP32 over serial. Enable Wi-Fi on the device instead (then Wi-Fi OTA) or use the official [web flasher](https://flasher.meshtastic.org) – the assistant links to it. From firmware 2.8.3 Bluetooth OTA also works on a USB cable or over the network: the device reports its Bluetooth address, so the assistant finds it after the reboot into update mode. The PC needs a Bluetooth LE adapter for that.

!!! note "Requirement for ESP32 OTA"
    The OTA loader protocol (`ota_request`) exists since firmware **2.7.17**. Update older ESP32 nodes once via the web flasher; after that everything works from the client.

## The six steps

1. **Device & catalog** – shows hardware model, architecture, current firmware, build identifier (`pio_env`) and connection. The **device catalog** (api.meshtastic.org) is loaded and cached locally; offline the assistant works from the cache and says so when no validation is possible. Warnings: device no longer actively supported, bootloader upgrade required before the first BLE update (with a link to the guide). **Bootloader version (nRF52, from firmware 2.8.3):** when the device reports it, it is shown next to the latest Meshtastic bootloader release, for example "2.6.1 · latest release 2.6.3". A reading of 0.9.2 appears as "older than 2.6.0", because every earlier bootloader reports the same value. A newer bootloader is offered as a hint with a link to the guide; the reading never blocks an update. Once the device reports a bootloader from 2.6.0 on, the blanket warning before the first BLE update is dropped. Below that the **active Bluetooth adapter** – see the box below.
2. **Transfer method** – only the methods possible for device and connection are selectable; all others show the reason.
3. **Choose firmware** – **Stable** (recommended), **Alpha** (pre-releases, with a warning) or a **local file**. Release notes, version comparison (update / same version / ⚠ downgrade) and a check whether the release contains a build for your device at all. Local files: `.bin` (ESP32), `-ota.zip` (nRF52 DFU), `.uf2` (USB).
4. **Pre-flight & start** – the firmware is downloaded (or read) and checked: manifest MD5/size, ESP image header with chip id against the device architecture, app descriptor (no factory image), UF2 family id, DFU manifest, file name against build identifier, battery level, transport hints. Optionally the **device configuration is backed up as JSON** first (`firmware\backups\` – contains the channel keys, the private key of the node, the Wi-Fi password and the MQTT credentials; treat it like a password). Red items block the start. The MD5 checksum detects transfer errors and damaged files. It is not a check of origin: it comes from the same source as the firmware. That the file comes from the Meshtastic project rests on the HTTPS download from the chosen source; for a file you pick yourself the client does not check the origin.
5. **Transfer** – progress, phase and log. The client releases the mesh connection on purpose (no auto-reconnect) and connects to the loader or bootloader.
6. **Done** – result; "Reconnect" restores the connection and shows the new firmware version the device reports. After a **Bluetooth OTA (ESP32)** the client removes the device's Windows pairing automatically (see below) and pairs again on reconnect – Windows may ask for the node's PIN.

Step 1 on a RAK3312 with firmware 2.8.3, connected over the network. The "Connection" line also names the Bluetooth address reported by the device:
<img alt="Meshhessen Client – firmware assistant step 1: device, architecture, firmware version, connection with Bluetooth address and device catalog" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/firmware-update-device.png" />

Step 2 with the four transfer methods. What is not possible for this device is greyed out and gives the reason:
<img alt="Meshhessen Client – firmware assistant step 2: choosing the transfer method, Wi-Fi OTA and Bluetooth OTA for ESP32" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/firmware-update-transfer.png" />

## Bluetooth adapter & directional antenna

Windows always uses exactly **one** adapter for Bluetooth LE; selecting one inside an application is technically impossible. The assistant shows the active adapter (name and address). If several Bluetooth adapters are built in or plugged in, a hint appears: **disable the unwanted adapter in Device Manager**, toggle Bluetooth off and on, and reopen the assistant. This way an external dongle with a directional antenna can be used deliberately for distant nodes.

## Files & cache

Everything lives in the `firmware\` folder next to the EXE: `deviceHardware.json` and `releases.json` (catalog cache), one sub-folder per version with the downloaded images (prefetch – a release downloaded once can be flashed offline later) and `backups\` with the configuration backups. "Firmware folder" in the assistant opens it.

## Prefetch firmware (flash offline)

For field work without internet: **"📥 Prefetch firmware …"** (Tools tab, or the button next to the release picker in step 3) downloads a release for **any device types** – including nodes that are not connected right now. Pick the release (stable/alpha), tick the device types (filter box, the connected device is pre-selected), "Download". Per device everything the assistant may need is fetched: ESP32 → OTA image (`.bin`), nRF52 → DFU package (`-ota.zip`) **and** `.uf2`, RP2040 → `.uf2`. Files go to `firmware\<version>\firmware-<target>-<version>.<ext>`.

Offline, step 3 lists the cached releases; entries whose file for the connected device is already present are marked **💾 available offline** and pre-selected. Anything else would fail to load.

<img alt="Meshhessen Client – prefetching firmware: pick a release, tick the device types, download" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/firmware-prefetch.png" />

## Your own or manually downloaded firmware

Choose **"Local file"** in step 3. What each method expects:

| Method | File | Source |
|---|---|---|
| ESP32 Wi-Fi/Bluetooth OTA | `firmware-<target>-<version>.bin` – the **application image** (`app0`), not `*.factory.bin` and no `littlefs-*.bin` | release download, or PlatformIO `.pio/build/<env>/firmware.bin` |
| nRF52 Bluetooth DFU | `firmware-<target>-<version>-ota.zip` (Nordic DFU package with `manifest.json`, `.dat`, `.bin`) | release download, or `adafruit-nrfutil dfu genpkg` / the Meshtastic build script |
| UF2 drive | `firmware-<target>-<version>.uf2` | release download, or PlatformIO/`uf2conv.py` |

The assistant checks the file regardless of its name: ESP image header with chip id against the device architecture and application descriptor (embedded version is shown), UF2 chip family, DFU manifest. A self-built `firmware.bin` therefore only produces the note "file name differs (your own build?)" – the chip and image checks are what counts. These checks establish the chip family, not the board: firmware for another device with the same chip passes them and can still leave the device unusable. With a local file, mind the right target in the file name. If you drop a manually downloaded release file named `firmware-<target>-<version>.<ext>` into `firmware\<version>\`, the assistant offers it automatically as 💾 available offline.

## Recovery

An interrupted update does not make the device unusable: bootloader and OTA loader stay in place. The previous firmware does not survive in every case, though, and until the next successful update the node is then off the air.

| Method | What applies after an interruption | How to go on |
|---|---|---|
| ESP32 OTA, interrupted **before** the transfer starts | The previous firmware is untouched. The node waits in the OTA loader | A restart (reset button or a short power cut) brings the previous firmware back |
| ESP32 OTA, interrupted **during** the transfer, or a wrong checksum | The loader erased the firmware area at the start of the transfer. There is no bootable firmware any more, the node stays in the OTA loader, also after a restart | Flash again over USB, for example with the [web flasher](https://flasher.meshtastic.org). The assistant needs a mesh connection for another attempt, and without firmware there is none |
| nRF52, Bluetooth DFU | The previous application may already be overwritten. The device stays in the bootloader | Open the assistant **without** a mesh connection: it offers Bluetooth DFU via the last Bluetooth address or the UF2 drive with a local file |
| UF2 (nRF52, RP2040) | The application is overwritten while copying. After an interruption there may be no bootable firmware, the device stays in the bootloader | Copy the file to the UF2 drive again. The drive appears by double-tapping the RESET button, on the RP2040 also by holding BOOTSEL while plugging in |

For nodes mounted out of reach this means: start an update over the air only when the device can be reached in an emergency.

## Typical errors

* **"Meshtastic service not found" when connecting after an update** (Bluetooth): Windows stores the device's service table (GATT) per Bluetooth address and does not refresh it on its own for paired devices. After a Bluetooth OTA (the loader ran under the same address with a different table), or when a new firmware changes its Bluetooth services, the stored table no longer matches. The client checks this when connecting: if the node answers but the stored pairing no longer fits it (service table without the Meshtastic service, protocol error, access denied), a Yes/No dialog asks whether to remove the pairing and pair afresh (Windows may ask for the PIN). If the node is not reachable at all, the client does not treat that as a pairing problem and keeps trying; a Bluetooth drop can have many causes, the pairing is only one of them. It never removes a pairing without this question; the one exception is the "Done" step right after a Bluetooth OTA, when Windows demonstrably holds the OTA loader's table (reported there). Manually: Windows Settings → Bluetooth → remove the device, then connect again in the client.
* **"Bluetooth OTA service unreachable"** (ESP32): the OTA loader advertises on the same Bluetooth address as the mesh firmware but knows no encryption. The device stays in OTA mode until it is restarted (reset button); then try again.
* **"Bootloader not found"** (nRF52): the device did not enter DFU mode – usually a stale Windows pairing blocks the trigger. Remove the device in Windows Bluetooth settings, pair again, retry.
* **"OTA loader unreachable"** (Wi-Fi): PC and node on the same network? Firewall for UDP/TCP 3232? On first use Windows may ask to allow network access for the client.
* **"The device refuses OTA mode"**: the firmware reports the reason (e.g. missing OTA partition or a loader without BLE support). The mesh connection stays up.
* **Hash rejected / hash verification failed**: the image was **not** activated, the old firmware keeps running. Try again.
