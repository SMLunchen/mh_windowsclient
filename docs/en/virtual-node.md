# 🖧 Virtual Node – connect phone apps through the PC

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/virtual-node/)

* **TCP proxy server** – connect Meshtastic apps (Android/iOS) to the Meshhessen Client as if it were a real Meshtastic device
* **Configurable in the Tools tab:** port (default: 4404), enable/disable, "Block admin commands from clients"
* **Auto-start:** the "Enable Virtual Node" checkbox is persisted — the server then starts automatically as soon as a connection to the physical node is established
* **Config replay:** connecting apps receive all channels, node list and device config immediately
* **Bidirectional visibility:** messages sent in the app appear in the client and in the other connected apps – and whatever is typed on the PC (channel messages, DMs, reactions) is replayed by the client to every connected app, so the phone shows the whole conversation including delivery ticks (the firmware itself does not mirror a client's own packets)
* **Multi-client:** multiple apps can connect simultaneously; status and connected IPs are shown in the Tools tab

## Security: only in a network you trust

The Virtual Node speaks the Meshtastic protocol, just like a real device on Wi-Fi does. This protocol has **no login and no encryption of the connection**. The client cannot change that, or the Meshtastic apps could no longer connect. Whoever reaches the port therefore has the same access as an app connected directly to the node:

* **Reading:** all messages the node receives, direct messages included
* **Sending:** messages and requests in the name of your node
* **Reading the configuration:** on connect the app receives the device configuration, including the channel keys, the private key of the node, the Wi-Fi password and the MQTT credentials
* **Changing the configuration:** as long as "Block admin commands from clients" is off. The switch blocks changes. It is not access control: reading, sending and reading the configuration remain possible

The server accepts connections on all network interfaces of the PC (IPv4), and the data crosses the network unencrypted. It follows:

* Run it only in a network where you trust every participant: your own home network or your own hotspot. Not in guest, company or event networks
* **Do not expose the port to the internet**, so no port forwarding on the router. For access from elsewhere use a VPN into your own network
* Limit the rule in the Windows firewall to your own network: in the properties of the rule enter your own subnet as remote IP address under "Scope" and let the rule apply to the "Private" profile only
* Switch the Virtual Node off when it is not needed

## How-to: connect your phone app through the PC

**Goal:** the Meshtastic app on your phone shares the node attached to the PC — as if the client were a device of its own on the Wi-Fi.

1. **Prerequisite:** the client is connected to the physical node; phone and PC are on the same network (Wi-Fi)
2. **Enable:** Tools tab → tick "Enable Virtual Node" (default port **4404**). The setting is persisted — from now on the server starts automatically whenever the client connects to the node. Optional: "Block admin commands from clients"
3. **Connect the phone:** Meshtastic app → device selection → **Network/TCP** → enter the PC's IP address + port 4404 (find the IP via `ipconfig`; connected clients are listed in the Tools tab)
4. **Success check:** the app immediately loads channels, node list and configuration; a test message from the phone shows up in the client — and vice versa
5. **Multiple devices:** more apps can connect in parallel; the Tools tab shows status and IPs

**Typical pitfalls:**

* *App can't find the PC* → Windows Firewall asks for permission on first start — allow it (or add an inbound rule for port 4404) and limit the rule to your own subnet and the "Private" profile, see [Security](#security-only-in-a-network-you-trust); also verify phone and PC really share the same Wi-Fi/subnet
* *Connected but no data* → the client itself is not connected to the node right now; the order is client ↔ node, then phone ↔ client
* *Admin changes from the app don't apply* → "Block admin commands from clients" is active (a locked [kiosk mode](kiosk.md) blocks them additionally)

The section in the Tools tab with the security notice, the Virtual Node running and one client connected:
<img alt="Meshhessen Client – Tools tab: security notice, Virtual Node active on port 4404, status running, one connected client with its address" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/tools-virtual-node-connected.png" />
