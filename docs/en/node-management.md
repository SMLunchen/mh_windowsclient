# 🔧 Node Management & Remote Admin

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/node-verwaltung/)

## Node overview

* **All nodes known to the client** with SNR, battery, distance, hop count
  * **Tile view (Fancy View)** – optionally enabled in Settings → Appearance: replaces the table with a responsive tile surface (column count grows/shrinks with the window width)
    * Per tile: ShortName badge in node color, 🔑/🔓 PKI status, full name, "X min ago", ⭐ favorite star, 📡 infrastructure, ☁ MQTT and 🚫 ignored icons; with firmware 2.8 also 📶 ("heard over the radio", any hop count, reported by the device) and 💬 with the node's status text
    * Power (externally powered or battery + voltage), distance + altitude, hops, RSSI/SNR with color gradient, environment telemetry (🌡/💧/🌬), hardware model · device role · node ID
    * Own node always on top, virtualized scrolling even with 1000+ nodes
  * **SNR/RSSI only for direct reception** – signal values are shown only when the node's last packet reached us directly (0 hops, no MQTT); for relayed nodes the column shows the hop count instead, for an unknown hop count (very old firmware without `hop_start`) "? Hops" – unknown does not count as direct, as in the Android app
  * **Direct link from our own memory** – whether a node counts as *direct* is not decided by the last packet heard but by what the client itself has seen: packets heard directly (0 hops, not via MQTT, with RSSI), packets heard over the radio with any hop count, MQTT copies, and neighbor-info/traceroute evidence that the node hears *us* directly (only for nodes we hear over the radio ourselves – an MQTT copy can never become a direct contact). Radio contacts count for **48 hours**: a copy heard via MQTT or a relay in between does not throw a neighbour out, a node that only arrives via MQTT rotates out after two days. This memory survives restarts (`telemetry.db`); the device's NodeDB, whose rows rotate out, is only a fallback when the client has nothing of its own. The SNR column keeps showing the path of the *last* packet ("7.5", "2 Hops", "4.5 / MQTT"); its tooltip (also on the tile's hop row) names the classification with age and source: "Heard directly 3 h ago (SNR 7.5)", "Hears us directly …", "Heard over the radio … (2 hops)", "MQTT only – last radio contact …"
  * **Every decoded packet counts as a contact** – "last seen", SNR and RSSI follow any packet from the node (text message, traceroute reply, ack …), as in the firmware's own NodeDB and the Android app; the direct-link SNR only from 0-hop, non-MQTT packets. "Last seen" takes the time at which your own radio received the packet (`rx_time`, as the firmware does), not the time at which the client processes it. That matters when the radio buffered packets, for example while the client was not connected: on connect those nodes do not jump to "now". `rx_time` is the receive time at your own radio, not the send time: a packet that arrives late via MQTT or as a store-and-forward replay carries the time of that arrival. If the radio reports no valid time, the client uses its own clock
  * **Filters are kept** – "Seen" (5 min … 60 days), "Hide MQTT", "Only favourites", "Only direct" and "Show ignored" are saved and applied again on the next start
  * **Role column** – the device role (Client, Router, Client Mute, Repeater, …) right after the ID, sortable (known roles first, then alphabetically) and included in the text filter; also a sort option in tile mode
  * **Battery column** – percent from the node's device telemetry; **🔌** means "externally powered or no battery" (the firmware reports level 101 for that) and sorts above 100 %. The value stays until a new reading arrives – a node info packet does not reset it – and is restored from the telemetry database after a restart. The battery of the **connected** node is also shown in the header next to the connection status (🔋 with percent, amber below 50 %, red below 20 %; tooltip with the voltage). When the node is charging or on external power, it shows 🔌 with the voltage, and the tooltip names a charge level estimated from it
  * **Nodes keep their history when their number changes (firmware 2.8)** – since 2.8 the node number is the CRC32 of the public key: every node gets a new number with the upgrade from 2.7, and again after a factory reset or with a new key. The client recognises the move (the same public key under another number, and the new number is exactly the CRC32 of that key) and re-files DM history, channel messages, telemetry, link memory, note, colour, pin, favourite, dashboards and the polling plan under the new number; the row in the list stays the same. The old number counts as retired and does not come back as a ghost node (a stale NodeDB row of the device is skipped) until somebody shows a *different* key under it. A number that merely copies another node's key moves nothing. For your **own** device the client also follows the connection: when the firmware reports a new number in the middle of a session, or the same device (hardware id) has another one on the next connect, your own messages and the telemetry history move along – after a new key as well. A notice below the connection status names the old and the new number
  * **Names survive reconnects** – the client remembers short/long name, hardware and role of every identified node locally (`telemetry.db`); a device NodeDB row without user (the node was only heard by id, e.g. PKI packets only the client could decrypt) is named from that store instead of falling back to "Meshtastic abcd"
  * **Advanced filters** – by "last seen" (5 min to 60 days), **hide MQTT** (hides nodes that arrived *only* via MQTT in the last 48 h – a node with a radio contact in that time stays, even if its SNR column currently says "x / MQTT"), favorites only, **direct links only** (direct radio contact within the last 48 h, see above), **show ignored** (🚫 nodes are hidden otherwise), SNR coloring on/off (tile/avatar colour only with a direct radio contact in the last 48 h); sort dropdown in tile mode
  * **Ignore and delete** (right-click in list and tile, not for your own node) – "🚫 Ignore node" sets the ignored flag on the device like the Android app: the firmware then drops every packet from the node right in the router (no messages, no updates, to no connected app), the node stays in the NodeDB marked 🚫 and disappears from the list until "Show ignored" is ticked; "Stop ignoring" lifts it. "🗑 Delete from node DB" removes the node from the device's NodeDB (`remove_by_nodenum`) and from list, map and the local name store – telemetry history and messages are kept, and the node comes back as soon as it is heard again
  * **Sorting follows the display** – SNR/RSSI sort by what the column shows: direct links by value first, then relays by hop count (fewer hops = better), then MQTT, then unknown. With a column sort active only your own node and pinned nodes stay on top. The header of the sorted column shows the direction: **▲** ascending, **▼** descending
* **Request information** – right-click submenu (list, tile, map) requests data from a node like the Android app: user info, position, device/environment/air-quality/power/host metrics, signal quality/mesh stats, PAX counter, **neighbor info** (the node's neighbour table – who it hears directly over the radio, with SNR; it only answers with the neighbor-info module running and at most every 3 minutes, the reply shows under right-click → neighbours and in the map's RF links)
  * **On which channel?** The client sends the request on the channel it last heard the node on, otherwise on the primary. **"📥 Request over channel"** right below sends the same requests over a channel of your choice: pick the channel first, then the kind of information. Every configured channel of the connected node is offered, so up to eight (0 to 7). Only nodes that have this channel answer. For a position request, the position precision the node has set for that channel applies. User info and position always travel with the channel key; current firmware encrypts telemetry requests to a node with a known key directly for the recipient anyway

<img alt="Meshhessen Client – requesting information over a chosen channel: channel first, then the kind of request; sort arrow in the node list header" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/request-over-channel.png" />

* **Node info window** – right-click a node (list, tile, map or message) → "ℹ️ Node Info": hardware model, role, PKI status, battery, signal, first/last seen and position. Below the position you find **distance** and **direction** from your own position to the node, for example "12.4 km" and "47° NE"; if one of the two positions is missing, it says so. **"Request position"** asks the node for its current position, and the display updates as soon as the answer arrives. Which position counts as your own is set under [Map](map.md#on-the-map). Your own device's firmware version lives under Settings → Device info; a remote node's is shown in the remote admin window:

<img alt="Meshhessen Client – node info window with role, battery, signal, first/last seen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-info-window.png" />

With distance, direction and "Request position" (dark theme):
<img alt="Meshhessen Client – node info window with coordinates, distance, direction and the Request position button" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-info-window-distance.png" />

* **Node status (💬)** – nodes with firmware ≥ 2.7.20 can broadcast a free-text status ("On vacation until Nov 20", "Solar, battery low"). Received statuses appear in the node list (💬 icon with tooltip), as a line on the tile and as a banner in the node info window; the last status per node survives client restarts. **Set your own status:** status button in the header bar (next to the Funk-Echo radar) → enter text (max. 79 bytes, umlauts count twice) → OK. The device applies it without rebooting and broadcasts it on change plus roughly every 12 hours; an empty field clears it
* **PKI key indicator** – 🔑 column shows whether a node's public key is known; **🔐** instead of 🔑 means the key was verified by hand (see [Verify a key](#verify-a-key)); **🔏** next to it means the node signs its packets (firmware 2.8, signature policy "Balanced" or "Strict" on its side) – reported by the device or seen on a packet whose signature was verified
* **Node colors** – color-code nodes individually (map + lists)
* **Node notes** – free-text annotations per node
* **Pin nodes** – pin nodes to the top of the list (independent of sorting)
* **Favorites** – mark nodes as favorites (★ icon, right-click menu); synced with the device (`set_favorite_node` / `remove_favorite_node`); in the default order favorites are shown at the top of the list, with a column sort active they take part in it

Node overview as a table – with avatar, signal LEDs, filters and sorting:
<img alt="Meshhessen Client – node overview as a table with avatar, SNR, RSSI, battery and signal LEDs" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/nodelist_new.png" />

Sorted by SNR descending, the header shows **▼**:
<img alt="Meshhessen Client – node list sorted by SNR, sort arrow in the column header" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/nodelist-sorted.png" />

Node overview as tile view (Fancy View) – with telemetry, power and signal quality per tile:
<img alt="Meshhessen Client – node tile view (Fancy View) with telemetry, battery and signal quality per node" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/nodelist_new_tiles.png" />

## Remote administration

Full remote admin UI for favorite nodes — also works across relay and MQTT paths:

<img alt="Meshhessen Client – remote administration of a Meshtastic node: LoRa configuration over the air" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-admin.png" />

### How to administer a remote node (step by step)

1. **Prerequisites:** your public key must be registered as an admin key on the target node (its security tab, admin keys 1–3) — or you share an admin channel. The target also needs to know your node's public key (PKI).
2. Mark the target node as a **favorite** (★ in the right-click menu) — the remote-admin selection dialog only lists favorites
3. Open **"🛠️ Remote Administration"** (right-click in the tile view, or Settings → Remote administration) and pick the favorite in the dialog — the client negotiates a session key and loads the configuration (either everything at once or per tab on demand). After the first valid access the target automatically marks your admin node as a favorite, so your key cannot be evicted from its node database
4. Change settings → **"Save"** writes back only the sections that differ from what was read, each of them complete. Without a change nothing is sent. A single section goes out alone, and whether the target restarts depends on the section. Several sections go out together, and the node always restarts afterwards. The client waits for the node's answer to **every** change and reports one of three outcomes: *all acknowledged*, *parts refused* (with the reason per section, e.g. "Your key is not stored as an admin key on the target node") or *parts unanswered* (packets or answers were lost – reload the values and check). If the node already refuses the start, nothing else is sent; an expired session key (after 300 seconds) is renewed once. Firmware 2.8.3 and newer answers a refused change with a refusal and its reason – older firmware acknowledged it like an accepted one; for such targets the client points out that "acknowledged" only means "arrived" there
5. **Typical failures:** timeout without a response → admin key missing on the target or the node is currently unreachable (try a traceroute); PKI error → the target's public key is missing locally (receive the node directly once or pull it via "📥 Request information → User info"). Rejections are reported with a concrete reason instead of failing silently – for reboot, shutdown, NodeDB reset and favourites as well.
6. Across multiple hops every answer takes a few seconds — the **timeout** is adjustable (default 30 s; 5–300 s live in the window); individual tabs can be retried via "↻ Reload Tab"

**Favorites on the remote device** can be set/removed remotely, too:
<img alt="Meshhessen Client – set a favorite node remotely on the remote Meshtastic device" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-admin-set-favorite-node.png" />

Feature overview:

* The most important sections as tabs: Owner, Device, Position, LoRa, Bluetooth, Network, Display, Channels, **Security**, Control
* **Security tab:** public key (read-only, Base64), admin keys 1–3 (Base64), flags (admin channel, managed mode, serial, debug log), packet signature policy (firmware 2.8: Compatible / Balanced / Strict)
* **Manage favorites remotely:** set or remove favorites on the remote device
* Session-key handshake, configurable timeout, per-channel retry + reload
* **Lazy loading:** choose on open whether everything loads immediately or page by page; "↻ Reload Tab" button per tab

### All settings and modules of a remote node

**"All settings and modules…"** in the remote administration opens the same window as for your own node, with power, every module, ringtone, canned messages and the MQTT switches of the channels.

<img alt="Meshhessen Client – remote administration of a node with the button All settings and modules and the note saying what this window shows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-admin-all-settings.png" />

The title and a coloured line name the node and say that it is not your own. Opening the window sends nothing.

<img alt="Meshhessen Client – node configuration for a remote node: coloured line with name, id and firmware, below it the note that the page has not been read yet, with the button Read now" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-node-settings.png" />

* **Reading page by page:** a page is read when you click it in the list, the one shown first with "Read now". Above every page stands its state: not read, being read, read, or not readable with the reason and "Try again". "Read all pages" fetches everything at once, about 35 requests over the mesh.
* **Pages that were not read** are locked and never saved. That way no default values end up on the node.
* **Save** names the sections first. If one is refused or stays unanswered, the client does not send the rest but still closes the edit. The message says what was acknowledged.
* **Read again afterwards:** written pages have to be read again before you go on editing them, because the firmware adjusts values. That also holds for pages the firmware changes along with them, for example after a role change, and for the other one of the two windows.

<img alt="Meshhessen Client – node configuration for a remote node after saving: status line Acknowledged by the node and the note to read the written page again" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-node-settings-written.png" />

What is different for a remote node:

* The **private key** is never transmitted and cannot be changed.
* **Wi-Fi and MQTT password** appear as "sekrit". Leaving it means unchanged.
* For **channels** only MQTT uplink, MQTT downlink and position precision can be changed. Name and key stay, otherwise the node could no longer be reached.
* **Restart, shutdown and reset** are on the "Control" tab of the remote administration. Shutdown is offered only for devices that report it, and the node has to be switched on again on site. After a factory reset the node no longer transmits and has to be set up again on site.
* **Locking yourself out:** licensed operation and removing your own admin key end remote administration from this client. The client asks first and saves such a change only on its own.

What the remote administration takes care of in the background:

* **Answers belong to their request.** A late answer no longer ends up in the next tab or with the wrong channel.
* **Session passkey:** the node accepts changes only with a fresh session passkey. Before every write the client fetches a new one by itself when the one it has is older than two minutes or the node may have restarted in the meantime.
* **The client's own connection:** if the client loses its own node, both windows are locked. After reconnecting, the sections have to be read again; nothing is sent by itself.

## Node configuration (local)

Full device configuration directly from the client, all modules in one window:

* **Device & LoRa:** region, modem preset, TX power, hop limit, device role, rebroadcast mode. The **hop limit** also applies to everything the client sends: messages, reactions, traceroutes, requests, waypoints and remote administration. If it is 0 there, the client uses 3. Until now it always sent with 7
* **Time:** the client sets the node's clock with a command of its own. The node's position stays unchanged, and it works with a fixed position too. For firmware before 2.5 the old way remains
* **Position:** GPS mode, smart broadcast, fixed position with coordinate input; "Pick from Map" opens a dedicated map picker window; "Own Map Pin" copies the position set via right-click
* **Network:** Wi-Fi SSID/PSK, DHCP/static IP, Ethernet, NTP server, syslog
* **Display:** screen timeout, carousel, compass, 12h clock, metric/imperial, display mode, OLED type
* **MQTT:** server, credentials, TLS, JSON mode, root topic, proxy to client with the client's own proxy, **connection test**, map reporting with **consent**, precision and report interval (both below)
* **Telemetry:** device, environment, air quality and power metric intervals, each with a switch "send to the mesh" (see below)
* **New in this version:** bandwidth, spreading factor and coding rate when no preset is used; static IPv4 address; content of the position message; buzzer mode; server switch for Store & Forward; neighbour list over LoRa; all outputs of the external notification with ringtone; canned messages and rotary encoder pins; Traffic Management (firmware 2.8). Modules the device's firmware lacks are greyed out. Deprecated entries are marked as deprecated
* **Bluetooth:** enable, pairing mode, fixed PIN; **change BT PIN** directly from the client
* **Security:** show public key (read-only), show and change the private key (see below), admin keys, managed mode, packet signature policy (firmware 2.8). It decides whether the device **signs** and what it **accepts**: *Compatible* (default) never signs and accepts unsigned packets; *Balanced* signs broadcasts, node info and position, still accepts unsigned packets, but no longer takes an unsigned name or role change from a node that has signed before; *Strict* signs and drops unsigned packets – except PKI direct messages, AEAD channels, acknowledgements, traceroutes and key verification ("Strict" therefore ignores packets from older nodes!). The signature itself is 64 bytes, in the packet it costs 66 bytes with its field header; a message too long for it (text above 166 bytes) goes out unsigned. Recommendation: Compatible while relays with firmware older than 2.8 are on the mesh – they strip signatures when relaying
* **Channels:** all 8 channels – role, name, uplink, downlink, position precision (bits 10–19, ~23 km to ~45 m). Channels with AEAD encryption enabled (firmware 2.8, experimental) carry a 🛡 icon in the channel list
* **Additional modules (full Android parity):** neighbor info, store & forward, external notification, canned messages, range test, serial (all modes incl. WS85, VE.Direct, MODBUS), audio (Codec2 voice), remote hardware, ambient lighting, detection sensor, paxcounter, TAK/ATAK (FW 2.8) and **Mesh Beacon** (FW 2.8: receive/broadcast beacons, message, channel/preset offer — careful: broadcasting on a foreign preset switches the radio over, with no reception on the primary preset meanwhile; unsuitable for routers). Mesh Beacon is also a dedicated tab in remote admin

### Save writes what was changed

The client compares every page with what the node reported and writes only changed pages, each of them complete. Before saving it names the pages. Without a change nothing happens, and the node does not restart.

<img alt="Meshhessen Client – message after saving without a change: nothing was changed, the node stays as it is and does not restart" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-nothing-changed.png" />

A role change therefore no longer overwrites the values the firmware sets for the new role by itself. The fixed position always goes out together with the position page, the way the Meshtastic app does it.

If saving breaks off half-way, the client closes the edit on the node and names the pages that were written. Read the configuration again afterwards and check it.

### Input is checked

Numbers, times and texts are checked before anything is sent. The message names the field and the allowed range, and the page is shown. Until now an unreadable input was saved as 0.

* **Times:** 90, 90s, 15m, 1h30m, 1.5h, 2d or "never". Anything else is refused.
* **Decimals** such as override frequency, ADC factor and coordinates work with comma and with point.
* **Texts** have limits in bytes, for example MQTT server, user, password and root topic. An over-long text made the node drop the whole page without a message.
* **Admin keys** are accepted as Base64 or hex. A typo stops the save and no longer deletes the key.
* **Wi-Fi password:** the box holds the stored password. Leaving it changes nothing, emptying it deletes it.

### Device: restart, switch off, factory reset

The button **"Device …"** at the bottom of the window offers four actions, each with a question first:

<img alt="Meshhessen Client – node configuration, Device menu: restart, switch off, factory reset of the configuration and of the whole device" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-device-menu.png" />

* **Restart:** the connection drops and is set up again afterwards.
* **Switch off:** only for devices that can be switched on again by hand.
* **Factory reset (configuration):** resets the settings. The key pair stays.
* **Factory reset (whole device):** deletes everything, the keys included. From firmware 2.8.3 on the node has a new node number afterwards. The client asks twice and recommends a [backup](#back-up-restore-the-configuration) first.

### Telemetry from firmware 2.8

Firmware 2.8 switched all telemetry broadcasts to the mesh off once during the update. Since then an interval alone sends nothing. Device metrics, environment, air quality and power each have a switch "send to the mesh". Without it the values go only to the connected client.

<img alt="Meshhessen Client – node configuration, Telemetry page: note about firmware 2.8 and the switches Send device metrics to the mesh and Measure the environment and send it to the mesh with their intervals" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-telemetry-switches.png" />

In the interval field 0 is the firmware's default, not "off". On a default channel the firmware raises short intervals.

### Questions before risky settings

* **Licensed operation:** the firmware removes the key of every channel, switches off the admin channel and encrypted direct messages, and sets rebroadcasting to LOCAL_ONLY. Unticking brings none of this back. On your own node a field for the call sign appears, 7 characters at most; the node is then called "CALLSIGN//Name".
* **Managed mode:** locks all local settings. Without an admin key on the node the client refuses it, otherwise the device could no longer be reached.
* **Router roles:** ask first, as in the Meshtastic app.
* **LoRa without a preset:** bandwidth, spreading factor and coding rate have to fit the mesh. If one stays 0, nothing is saved. Presets the region does not allow are marked and refused, because the firmware would replace them silently. The same holds for a frequency slot that does not exist in the region.

### Going on after the restart

After saving, the node restarts and the client connects again. The open window goes on with the new connection and offers "Read again". If it holds unsaved changes it asks first. Without a connection Save and the device actions are locked; your input stays.

The "LoRa" page of the node configuration:
<img alt="Meshhessen Client – node configuration, LoRa page: region, modem preset, hop limit, transmit active and TX power" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-lora.png" />

!!! note "Name lengths are byte limits"
    The radio protocol limits names in **bytes**, not characters — umlauts and special characters count twice. Channel names: max. 11 bytes. Node long name: max. 24 bytes from firmware 2.8 (older firmware: 39), short name: 4 bytes. The client validates this on save and warns before the device would silently reject an oversized name.

### Testing the MQTT connection

On the "MQTT" page **"Test connection"** shows within seconds what an MQTT connection is stuck on. The test takes the values from the form, unsaved ones too. It publishes nothing and sends nothing to the mesh.

* **The broker from this PC:** resolve the name, open the port, TLS, login. Every step that fails is named: host name not found, port does not answer, TLS handshake failed, wrong user name or password. On success the test also asks for a subscription to `<root topic>/#`. If the broker refuses it, the user lacks read access to that topic.
* **With "Proxy to client"** this is the path the data takes, because the client holds the connection to the broker. The test also shows whether the client's proxy is connected right now.
* **Without the proxy** the node connects by itself over Wi-Fi or Ethernet. The test from this PC then only shows that broker and credentials are right. So the client asks the node about its own state: Wi-Fi connected, address, signal strength and whether its MQTT connection stands. This is about the saved configuration.
* **The connection stands, but nothing arrives:** the test points out when MQTT is not enabled or no channel has uplink or downlink.

<img alt="Meshhessen Client – node configuration, MQTT page: result of the connection test with broker, subscription and the node's own state, below it map reporting with consent, precision and report interval" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-mqtt-test.png" />

### Map reporting needs two ticks

Since firmware 2.6.8 a node only sends its map report once two switches are set: "Map reporting" and the **consent** to publish its approximate location unencrypted. The Meshtastic apps ask for this consent in a step of its own. Up to version 1.7.4.5 the client set the first switch only. A node configured here therefore appeared on no map although map reporting was ticked.

* The consent sits right below "Map reporting", with a note on what the node publishes: node ID, names, approximate location, hardware, role, firmware version, region, modem preset and name of the primary channel.
* With map reporting ticked and the consent not, the client saves nothing and says why.
* **Precision:** four steps from ~5.7km to ~720m. The firmware accepts these only and silently replaces any other value by ~1.4km.
* **Report interval:** one hour to three days. The firmware allows no more than one report per hour.
* The node also needs a position and a connection to the broker, by itself or through the proxy.

### Changing the private key

On the "Security" page another private key can be entered: as Base64, the way the field shows it, or as 64 hex digits. Before saving the client asks once more and shows the public key that belongs to the new private one.

* A new key is a **new identity**. Other nodes have to learn the new public key first, direct messages to the node fail until then. Wherever the node is entered as an admin, the new public key has to be entered.
* **Since firmware 2.8.3 the node number follows the key.** After the restart the node reports under a new number, which the client shows beforehand. A fixed position is lost on the way and has to be set again.
* Text that is no key is refused and nothing is saved.
* The node stores the key in the form the scheme uses. Read back, up to two bytes can therefore look different from what was typed. It is the same key.

<img alt="Meshhessen Client – confirmation before changing the private key: new public key, consequences for other nodes and the new node number since firmware 2.8.3" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/private-key-change.png" />

## Back up & restore the configuration

In the **Tools tab** under "💾 Back up & restore configuration":

* **Create backup** writes the complete configuration of the connected node to a JSON file (suggested: `firmware\backups\node-<ID>-<date>.json`): owner (long/short name), all config sections (device, position, power, network, display, LoRa, Bluetooth, security), all module configurations and all 8 channels **including keys**, plus the coordinates of a fixed position, the ringtone and the canned messages. The file therefore also contains Wi-Fi credentials and the node's private key – treat it as confidential. The firmware assistant optionally creates the same backup before every update.
* **Restore backup** reads such a file, shows a summary first (source node, firmware versions, contained sections) and, after confirmation, writes everything back in one transaction – the device reboots once afterwards.

### Transferring a backup to another device

If the backup comes from another node, the client asks what to transfer:

| Choice | What is written | For |
|---|---|---|
| **Yes: full restore** | everything, including the private key and the admin keys | a replacement device for a node that failed |
| **No: settings only** | owner, LoRa, channels, modules, fixed position | another node with the same configuration |

* With the key the device takes over the **identity** of the original node. Other nodes recognise it by the key: direct messages and admin rights keep working without a key being entered anywhere again.
* **Since firmware 2.8.3 it takes over the node number too**, because the number is derived from the key. Older firmware keeps the device's own number. The client says beforehand under which number the device reports afterwards.
* The original node must not go on the mesh with this key afterwards. Two nodes with the same identity disturb each other.
* When the node number changes, the firmware drops the fixed position at the restart. So the client writes it once the device is connected again. Leave the client open until then.
* Not part of the backup: the device's node list with its favourites, the messages, the settings of the device's own user interface and files on the device.

<img alt="Meshhessen Client – question when restoring a backup from another node: contents of the file, note on taking over the identity and the choice between a full restore and the settings only" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/config-restore-full.png" />

## Verify a key

A public key only says that *someone* holds it. Whether it belongs to the person you want to write to only shows when you compare it over a second channel. The firmware has its own procedure for that, and the client guides you through it. Both sides have to take part and need a way to talk outside the mesh, for example in person or on the phone.

**When you start the verification:**

1. Right-click the node → **"🔐 Verify key…"**. Your node sends the request.
2. The other node shows a six-digit **security number** (on its display or in its client). Have it told to you and type it in.
3. Both sides now see an eight-character **verification code**. If the codes are the same character by character, confirm with **"Codes match"**. Upper and lower case matter.

**When the other side starts:** the window opens by itself and shows your security number. Tell it to that person, then compare the verification code and confirm or reject. If you do not know the person, cancel.

* After confirming, the node carries **🔐** in the node list. The device stores the verification and drops it as soon as the node's key changes.
* The security number does not belong on the mesh. Whoever reads it can put themselves between you.
* The device ends a verification after **60 seconds** without progress and accepts at most one request per minute from outside. Closing the window cancels.
* The device drops a wrong number without a word. The client reports that after a few seconds and lets you enter it again.
* For a verification you started, the client computes the verification code from the keys it knows, because the device does not deliver it in that role. That way a node without a display can be verified too. If your node did not know the other node's key before, the code is only shown on your device's display.
* There is no key verification in licensed (ham) mode.
* **Both nodes need the same firmware generation.** Firmware 2.8.0 changed the handshake. Two nodes on 2.8 or newer can verify each other, and so can two nodes on 2.7. With a mixed pair the responding side shows a security number, but the requesting side is never asked for it, and the verification expires after 60 seconds. The client names this cause in its message.

The three steps: enter the number, pass the number on, compare the check code. Captured between two Heltec V3 on firmware 2.7.21; the requesting side's check code was computed by the client and matches the one from the device:
<img alt="Meshhessen Client – key verification in three steps: enter the security number, show the security number, compare the check code" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/key-verification-steps.png" />

## Notices from the connected device

The firmware tells the app when it refuses or corrects something: duty cycle limit reached, traceroute rate limited, a channel without encryption, a duplicated key, MQTT server unreachable, a setting reset. The client shows these notices **below the connection status** (amber = warning, green = info, red = error; a click closes it), in the status bar and as a Windows notification when the window is not active.

* **Firmware 2.8.3 and newer** tags every notice with a type – the client then shows it in the UI language; the device's own wording follows in small print where it names something specific (which channel, how many minutes, which node)
* **Older firmware:** the device's English text under the heading "Notice from the device"
* The same notice is shown again after 30 seconds at the earliest
* The same place reports when the node **refuses one of your requests** (position, telemetry, traceroute too soon after another: `RATE_LIMIT_EXCEEDED`, firmware 2.8.3 and newer) – and when a node was recognised [under a new number](#node-overview)

## Mirror and remote-control the device display (firmware 2.8.3)

The client shows the display of the connected node live in a window and, if you want, operates it from there. That helps with devices that are built in or mounted out of reach.

<img alt="Meshhessen Client – mirrored E-Ink display of a RAK node showing the message list, remote control switched on" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/screen_mirror_rak_eink.png" />

**Open it:** the **🖥** button in the header next to the dashboard button, or the "📺 Mirror Device Display" section in the **Tools tab**. Both only appear when the connected device reports a display.

**Requirements:**

* **Firmware 2.8.3 or newer** on the connected node. Older firmware reports no display, so the button is missing
* **A display with the classic UI:** mono OLED, E-Ink or TFT. On devices with the MUI touch interface (for example the T-Deck) mirroring is not switched on in the stock firmware builds, so the button is missing there
* **A direct connection** to exactly this node over USB, Bluetooth or network. It does not work across the mesh or through remote admin
* **The device is not locked** and has a mirror slot free. A refusal is shown in the window

The image is scaled pixel-perfectly; when a mono display supplies a palette, its colour zones appear. Mirroring stops when the window is closed. It has been checked on a RAK node with an E-Ink display (250 × 122 pixels).

* **🎮 Remote control** (switch it on in the window, otherwise it stays view-only): arrow keys navigate, **Enter** selects, **Esc** goes back, typed text arrives as keyboard input on the device (backspace and tab included). On touch devices and the colour UI a **click** into the image taps at that spot, a **right-click** stands for a long press. The same commands exist as buttons ◀ ▲ ▼ ▶ OK Back. Key combinations with Ctrl/Alt stay with Windows
* **⟳ Request frame** fetches a single image even when nothing changes on the display
* **Feedback:** the device answers the mirror request. If it refuses (locked device, all mirror slots taken) or does not answer at all (firmware older than 2.8.3), the window says so

The same mirror on the device's "LoRa Info" page:
<img alt="Meshhessen Client – mirrored E-Ink display on the LoRa Info page: role, region, frequency and channel utilization" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/screen_mirror_rak_eink_2.png" />
