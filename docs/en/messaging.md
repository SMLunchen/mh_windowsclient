# 📨 Messaging & Communication

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/nachrichten/)

* **Send and receive messages** (broadcast & direct messages)
  * **Multiline messages:** Shift+Enter inserts a line break (like the Android app), Enter alone sends — the input box grows with the text
* **Multi-channel** – all channels from your device loaded automatically; channels with AEAD encryption (firmware 2.8, experimental) are marked 🛡 in the channel list. Channel names may be at most 11 bytes (umlauts count twice) — the "Add channel" dialog validates this
* **Direct Messages (DMs)** with a dedicated chat window in a tabbed layout – with the same delivery ticks as the channel chat
* **Time = when your node heard it** – every received message carries the packet's `rx_time`, like the Android app, not the moment the client processed it. That matters most after connecting: the firmware queues packets for the app while none is connected and back-dates them to their real receive time – so the backlog shows up with its proper times, sorted by time, and is stored in the history that way. Messages from yesterday show "Yesterday 08:31", older ones the date; if the packet has no usable time, the current time is used
* **PKI decryption** – client-side decryption of PKI-encrypted DMs (X25519 + AES-256-CCM, firmware-accurate); private key is loaded automatically from the connected device. Every direct message carries a lock: 🔒 = end-to-end encrypted (PKI, only sender and recipient can read it), 🔓 = encrypted with the channel key only (the sending node had no public key for the peer – anyone holding the channel can read it). Encrypted with the channel key does not mean confidential: the default key of a channel is publicly known, and a channel without any key transmits in the clear. A 🔓 only comes from nodes with firmware before 2.8: from 2.8 on a node no longer sends a direct message at all without the recipient's key (see the [how-to](#how-to-send-your-first-message-an-encrypted-dm)). A DM's footer names the conversation partner; the channel name says nothing about a DM's encryption, every DM rides on channel index 0
* **Signed messages (🔏)** – when your radio verified a message's signature (XEdDSA) against the sender's public key, the bubble carries a 🔏: the message comes from the node that holds this key. Signing only happens when the sender runs firmware 2.8 or newer with the signature policy "Balanced" or "Strict", and even then not everything: direct messages, messages on channels with AEAD and messages that are too long stay unsigned. A missing 🔏 is therefore no warning sign. The mark is kept in the history
* **Automatically sent messages (🤖)** – when the sender's program marks a message as "written by a bot or script", the bubble carries a 🤖 (channel chat and DM window, also after loading from the database). The statement comes from the sender itself and cannot be verified. The client never sets the mark, it sends nothing by itself
* **Store & Forward** – when a Store & Forward router sends its history (for example after "SF" as a direct message to the router), the replayed messages appear as normal channel or direct messages of their original sender. A message that was already received live, or is in the history from an earlier session, is not shown a second time; this relies on the original packet id that routers deliver from firmware 2.8.3 on. The time shown is when the replay arrived, the router does not transmit the original send time
* **Byte counter** – next to the input (channel chat and DM window). The limit is a number of bytes, not of characters: a channel message holds 228 bytes of text. A direct message and a message on a channel with AEAD hold 220 bytes, because 12 bytes for authentication are added there; a reply costs 5 extra bytes. Counting is in UTF-8: ASCII 1 byte per character, umlauts, Hebrew and Cyrillic 2, a plain emoji 4, a composed one (skin tone, flag, family) 8 bytes and more; a family of four needs 25, there is no fixed upper limit. A signature (from firmware 2.8 on) does not shorten the message: it needs 66 bytes, and a channel message above 166 bytes goes out unsigned. Messages that do not fit are refused with a hint instead of being rejected by the radio
* **@mentions** – typing "@" opens suggestions from the node list (type short name, long name or id; ↑↓, Enter/Tab accepts, Esc closes). The node id is sent (`@!ffccee11`), like the Android app does, so every app recognises the mention the same way; the name is shown. When someone mentions you: an @ badge on the bubble and a toast of its own
* **Emoji picker in the input** – 😀 button in the formatting bar (channel chat and DM window): the full emoji catalogue by category, a name search, quick picks and recently used; inserts at the caret
* **Node public key database** – local CSV file (`node_keys.csv`) that the client maintains automatically with the public keys of received nodes (manual edits are read on the next start). Before every direct message the client hands its own node the recipient's identity and key from this file (`add_contact` from firmware 2.7.12, a favourite on older firmware) – like the Android app, so a DM to a node the device has evicted neither goes out channel-encrypted for everyone nor fails
* **Tap-back reactions** – react to messages with emoji (like the Android app); right-click a message → emoji picker (32 quick reactions plus the full catalogue with search); works in channel chat and DMs
* **Reply function** – reply to individual messages (protocol-level), quoted block with accent-colored highlight
* **Selectable & copyable messages** – select text, copy to clipboard, click links; right-click any message → "Copy Message" (always copies the right-clicked message)
* **🚨 Alert Bell support** – send and receive emergency alerts; 🚨 SOS button in chat and DMs; red blinking border + notification bar with "📍 Go to map" button
* **Persistent message database** – channel and DM messages in a local SQLite DB (enabled by default; can be turned off in the settings under "Message database")
  * Last 24 hours loaded automatically on connect; older messages lazy-loaded when scrolling up – including the hop count ("↪ N") and, for direct reception, SNR/RSSI, just like live messages
  * **DM history:** all conversations from the last 24 h appear automatically when the DM window is opened – and, in inline mode (DMs in the sidebar), in the sidebar on connect, which lists *every* conversation (most recent first, each with its last 20 messages); sent and received DMs are stored there the same way, on disconnect the sidebar clears together with the chat and is rebuilt from the database on reconnect. Scrolling up in an open DM loads older messages of that conversation
  * **Hide or delete a chat (inline mode):** right-click a name in the sidebar. **"Hide chat"** only takes the chat out of the sidebar, history and log stay; this survives a restart and a reconnect. A new message brings the chat back, and the messages that brought it back carry a green ring for a moment when you open it. **"Delete chat"** removes the history in the client (sidebar, session, database, local log file); on the node it stays. A later new message starts the chat afresh
  * Every channel starts with its newest 20 messages plus everything from the last 24 h; older history loads only on a real scroll-up
  * **Per-channel deletion** directly in the Channels tab: "Clear …" in the "Messages" column, with a time-range dialog (All / 30 / 90 / 365 days). Everything stored for that channel goes, including messages from before a rename, and the messages disappear from the view at once. The status line names the number
  * **Delete everything** in the settings under Messages: "Clear channel DBs" and "Clear all DM messages" ask first, tidy the view as well and name the number
  * Confirmation before clearing a DM conversation; configurable retention period (30 / 90 / 365 days / unlimited — default: 90 days). Tidying up happens at program start
* **Search in all messages** – the search box above the messages, also with Ctrl+F, searches text and sender of every stored channel and direct message. The hits are listed below with conversation and time, newest first, 200 at most. A click opens the conversation at that place. With the message history switched off there is nothing to search

<img alt="Meshhessen Client – message search: search box above the chat and below it the hits with conversation, date and sender" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/messages-search.png" />

* **Mute** – right-click a channel or a DM partner: for 8 hours, for a week, or until switched on again. Muted means: no notification, no sound, and the DM window does not open by itself. The unread counter keeps counting, a 🔕 shows the state. An alert with 🔔 always comes through. The mute of a channel is tied to its name
* **Fetch missed messages** – the button next to the search asks a Store & Forward server for the history. The client knows a server once it has heard its heartbeat. With Store & Forward enabled on your own node the client asks by itself after connecting. Messages that are already there do not appear twice. On the public default channel servers deliver no history
* **Messages from modules** – detection sensor, alert and range test send text. It appears in the chat of the channel with a marker in front, for example "[Range test]". An alert is treated like a message with the bell
* **Nodes that do not read direct messages** – a node can advertise itself as "unmessagable"; routers and sensors mostly do. Such nodes are marked with a struck-through letter in the node list, and the client asks before a DM goes to them

## How-to: send your first message & an encrypted DM

**Goal:** send a broadcast into a channel, then an end-to-end encrypted direct message to a specific node.

1. **Channel message:** Messages tab → pick the channel in the "Channels" sidebar on the left → type at the bottom → Enter. Your own message shows right-aligned; replies arrive in the same thread
2. **Start a DM:** right-click the target node (node list, map, or one of its messages) → **"💬 Send DM"** — the conversation opens as its own tab in the DM window (or directly in the main window, depending on your settings)
3. **Check encryption:** the 🔑 column in the node list shows whether the target's public key is known. 🔑 = PKI DMs can be encrypted and decrypted (X25519 + AES-256-CCM). An empty cell (table) or 🔓 (tile view) means the key is unknown. What happens then depends on the firmware of your own node: **before 2.8** the message goes out encrypted with the channel key and is readable for everyone on the channel; **from 2.8 on** the node does not send it and reports an error (⚠ with `PKI_SEND_FAIL_PUBLIC_KEY`)
4. **Success check:** the sent message gets delivery check marks, and they mean different things:
    * **✓ sent** – handed to your own radio
    * **✓✓ grey, relayed** – another node has passed the message on, the recipient has not confirmed yet. The tooltip names the relay and, from firmware 2.8.3, the path: "heard on the air" or "only heard via MQTT, the radio keeps retrying"; in the second case a MAX_RETRANSMIT may still follow
    * **✓✓ green, acknowledged** – an acknowledgement (ACK) from the recipient has arrived. Such an acknowledgement usually travels encrypted with the channel key and is not protected against forgery: whoever knows the channel key could fake it. With recipients on firmware before 2.8.1 there is nothing better
    * **✓✓🛡 green, delivery proven** – the recipient attached a proof to its acknowledgement that only it can produce with the shared key of the two nodes, and your own radio has checked it. This exists for PKI direct messages when both nodes run firmware 2.8.1 or newer. On a path over several hops a relay heard earlier may already have closed the exchange; then the plain green double check remains although the acknowledgement was genuine
    * **✓✓ green, proof not verifiable** – the acknowledgement carried a proof, but your own radio lacks the recipient's key to check it. That counts like an acknowledgement without a proof; the tooltip gives the reason
    * **✓‼ red, proof invalid** – the acknowledgement carried a proof that does not verify. The acknowledgement may be forged, and whether the message arrived is not known. That is why there is no double check here. The radio closes the exchange all the same and no longer retries; when in doubt, send the message again
    * **⚠ not delivered** – the tooltip gives the reason in plain words, with the error name in brackets, e.g. "The recipient does not know your key yet. Your node has sent it its node info – simply send again. [PKI_UNKNOWN_PUBKEY]" or "… usually still holds an old key of yours [NO_CHANNEL]" (the recipient sends these two answers again from firmware 2.8.4; 2.8.0 to 2.8.3 stayed silent and the message ended with MAX_RETRANSMIT)

    Even a proven delivery only means: the recipient's radio received the message. No check mark says whether anyone read it. Channel messages have no single recipient, so the first relay already counts as delivered. The reply appears in the tab; received PKI DMs are decrypted by the client itself

5. **Extras:** right-click a message → emoji reaction or "Reply" (quote block); text is selectable and copyable

**Typical pitfalls:**

* *No 🔑 on the target* → the public key is missing locally: receive the node directly once or pull its user info via right-click "📥 Request information → User info" (for encrypted received messages the 🔑 button right on the message works too)
* *No ACK* → does not necessarily mean the message did not arrive: the acknowledgement can get lost on its way back too. Otherwise the target is currently unreachable (test with a [traceroute](traceroute.md)) or the link is congested — wait briefly instead of resending (airtime!)
* *Old conversation missing* → the message database is enabled by default; check whether it was turned off in the settings ("Message database") — without it, history only starts at connect time

A conversation in the DM window. The lock on each message stands for node-to-node encryption, the two green check marks for the recipient's confirmation:
<img alt="Meshhessen Client – direct message window with an encrypted conversation, lock icon and delivery check marks" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/dm-window-pki.png" />

## Managing channels

The **📡 Channels** tab lists every channel slot in use on the connected device. The line above the list says how many of the 8 slots are taken.

<img alt="Meshhessen Client – Channels tab: slot, name, role, kind of encryption, masked key with copy button, MQTT direction and position precision per channel" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/channels-tab.png" />

| Column | Meaning |
|---|---|
| **Slot** | The channel's place in the device, 0 to 7. The primary channel is green. |
| **Name** | Channel name. 🛡 marks a channel with AEAD encryption. |
| **Role** | Primary or Secondary. |
| **Encryption** | Kind of key, see below. |
| **Key (PSK)** | Masked by default. The button next to it copies the key to the clipboard. |
| **MQTT** | Uplink forwards what was received to the MQTT broker, Downlink sends messages from the broker into the mesh. Active directions are green. |
| **Position** | How precisely the device shares its position on this channel: "Off", "Exact" or the radius the position is blurred to. |
| **Messages** | "Clear …" deletes the stored messages of this channel, with a time-range dialog. |

The "Encryption" column tells apart:

* **🔒 AES-256 / AES-128** – a key of your own with 32 or 16 bytes.
* **🔑 Public default key** – the key `AQ==` that every Meshtastic device knows. Anyone in range can read along.
* **🔗 Key of the primary channel** – a secondary channel without a key of its own. The device encrypts it with the key of the primary channel.
* **🔓 Unencrypted** – encryption is switched off.

**Show keys** at the top right reveals the keys in clear text. The box is unticked after every start, so a screenshot or a look over your shoulder does not give a key away. Copying works either way, also via right-click → "Copy PSK".

**From list...** opens the list of known community channels, with a region filter and a search over name, region and note. Each row shows the kind of encryption and whether the list recommends MQTT for the channel. Channels the device already has are marked green and cannot be added twice. A double click adds the channel. The list comes fresh from GitHub; without internet the client uses the bundled one.

<img alt="Meshhessen Client – channels from list: community channels with region, kind of encryption, MQTT recommendation and a mark on the channels the device already has" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/channels-from-list.png" />

Below the list: **Add channel** (enter name and key yourself), **Edit…**, **Delete channel**, **From list...** (channel browser with known community channels), **Share…**, **Import…** and **Add Mesh-Hessen channel** (writes the Mesh-Hessen profile in one step). Role, MQTT direction and position precision of a channel are changed in the [node configuration](node-management.md) under "Channels".

### Editing a channel

A double click on a channel or **Edit…** opens name, key and the MQTT direction. For the key there is a choice: a key of your own with "Generate", the public default key, the key of the primary channel, or no encryption. "No encryption" is a choice of its own with a warning; an empty field is not enough for it. Position precision and the other settings of the channel are kept when you edit.

For the **primary channel** the client asks once more as soon as name or key change: everybody else has to make the same change, otherwise you no longer hear each other. A channel name may be 11 bytes long at most, umlauts count twice. A longer name is refused, not cut.

A channel is name plus key. Two channels with the same key and different names are different channels on the air, and the client treats them that way.

### Sharing and importing channels

**Share…** shows the chosen channels as a link and as a QR code, in the format of the Meshtastic apps. "Copy link" and "Save picture" pass them on.

<img alt="Meshhessen Client – share channels: choice of channels, QR code, link and the note that the link contains the channel keys" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/channels-share.png" />

!!! warning "The link contains the keys"
    Whoever has the link or the QR code can read and write on these channels. Only pass it on to people who are meant to take part.

Without the primary channel the result is a link that only adds channels on the receiving side. With the primary channel the link also carries the LoRa settings, that is region and modem preset.

**Import…** takes a pasted link or the picture of a QR code from a file. No camera is needed. Before anything is written the client shows what the link contains: channel names, the kind of key and the LoRa settings. It does not show the key itself.

<img alt="Meshhessen Client – import channels: pasted link, content of the link, the choice between add and replace, and the preview of which channel goes to which slot" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/channels-import.png" />

* **Add** appends the channels the device does not have yet to free slots. The primary channel and the LoRa settings stay untouched.
* **Replace** overwrites the whole channel list. The first channel of the link becomes the primary channel. The LoRa settings are taken over only when their box is ticked. Before writing, the client asks once more and names what is lost.

The device has eight slots. If not everything fits, the preview says what is left out. After writing, the device restarts and the client connects again.

## Screenshots

Messaging view with channel chat and direct messages:
<img width="1443" height="813" alt="Meshhessen Client – Meshtastic messages, channel chat and direct messages (DM) on Windows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/new-chat-layout.png" />

Alert Bell / SOS emergency display:
<img width="1446" height="816" alt="Meshhessen Client – Alert Bell SOS emergency signalling for Meshtastic devices on Windows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/alert_bell.png" />
