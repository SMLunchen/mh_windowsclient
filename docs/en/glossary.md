# 📖 Glossary — Meshtastic terms in a nutshell

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/glossar/)

**SNR (signal-to-noise ratio, dB)**
: How far the wanted signal lies above the noise. Thanks to spreading, LoRa decodes signals *below* the noise, nominally down to −7.5 dB (SF7) or −20 dB (SF12) depending on the spreading factor of the modem preset. An SNR value therefore only means something together with the preset: what is rated is the reserve above the decoding limit, good from 10 dB, marginal below 5 dB (see [Metrics](metrics.md#snr-signal-to-noise-ratio)).

**RSSI (received signal strength indicator, dBm)**
: The received level of a packet as the radio chip reports it. Depending on the chip and its measuring method, noise and interference enter into the value. Typical LoRa values range from ≈ −60 dBm (very close/strong) to ≈ −120 dBm; where the reception limit lies depends on bandwidth, spreading factor and receiver. A high RSSI alone does not mean good reception, only RSSI and SNR together give the picture.

**Noise floor (dBm)**
: Base noise at the receiver (environmental interference + receiver noise). As a rough orientation RSSI ≈ noise floor + SNR. That only holds when the RSSI really gives the level of the wanted signal and the noise floor was measured in a comparable way. For signals below the noise that is not the case on every radio chip, and the two values do not come from the same moment. Newer firmware reports it in LocalStats.

**Hop**
: One forward through a relay node (Meshtastic counting: **direct = 0 hops**). Every hop adds latency and airtime. The hop limit (default 3, max. 7) bounds the number of forwards, not the distance as such: three hops can bridge 5 km or 150 km. Not to be confused with the number of radio legs:

    | Link | Hops (relay forwards) | Radio legs |
    |---|---|---|
    | A → B | 0 | 1 |
    | A → R1 → B | 1 | 2 |
    | A → R1 → R2 → B | 2 | 3 |

**Airtime**
: The time a transmission occupies the radio channel. A shared resource: the longer the modem preset and the more packets/hops, the less capacity remains for everyone else.

**Channel utilization (%)**
: Share of the last minute in which the **physical radio channel** was occupied as seen by the reporting radio: its own transmissions, validly received packets and bad receptions. The firmware computes it from the duration of the packets its radio sent and detected. It is no continuous measurement of the spectrum: an interferer that only produces noise does not raise the value. The value belongs to the frequency, not to a single Meshtastic channel; all channels with the same radio settings share the capacity. From 25 % on the firmware holds back telemetry and position packets, above that packets increasingly collide.

**Modem preset (e.g. Short Slow, Long Fast)**
: Combination of bandwidth, spreading factor and coding rate (error correction). "Short" presets = higher data rate, shorter airtime, less range; "Long" presets the other way round. All nodes of a mesh must use the same preset, so a change only works together.

**MQTT**
: Protocol by which gateways hand packets to a broker and from there back into the mesh. Mostly it links mesh islands over the internet; a broker in your own network without internet works just the same. Great for reach, but a "neighbor via MQTT" is not a radio neighbor. That is why the client labels MQTT segments separately.

**Direct neighbors / real RF neighbors**
: Nodes provably heard *directly over radio* (0 hops, no MQTT) — proven by own direct reception, traceroute hop pairs or NeighborInfo packets. Every piece of evidence has an age: the two directions of a link can have been measured at different times, so the table names time and source per direction.

**NeighborInfo**
: Packet type with which a node itself reports whom it hears directly — one of the three evidence sources for real RF neighbors. The packet names node and SNR, but not when the node heard the neighbour. So the client shows the time of the report and calls it "reported", not "measured".

**Traceroute**
: Diagnostic request that records the path to a target node, on the way out and on the way back. Stations on the path add themselves with the SNR at which they heard the previous hop. Not every station can or has to add itself: unknown hops and segments without a reading are possible. If the answer stays away, that does not mean the request did not reach its target.

**PKI (public key infrastructure)**
: Key pairs (X25519) for encrypted direct messages and admin access. The client decrypts PKI DMs client-side (AES-256-CCM) and manages known public keys in `node_keys.csv`.

**NodeDB**
: The node database of a device: the nodes the device **currently manages**, with names, positions and telemetry states. Its memory is limited; when it is full, a new node displaces the one not heard for the longest time. The client loads the NodeDB on connect, enriches it with its own telemetry history and keeps names and keys of displaced nodes in its own store.

**LocalStats**
: The firmware's statistics telemetry about its own radio: noise floor, RX total/bad/duplicates, TX/relay counters, nodes online. The firmware reports it every 15 minutes; the client also fetches it from your own node every five minutes, without using airtime. The counters run from the start of the radio. The client evaluates what was added between two reports and leaves a pair out when a reboot lay in between. The basis for rates (packets/h), the radio overlays and the "Radio" LED.

**Bad packets (RX bad)**
: Received packets the firmware counts as bad, as a share of all received: checksum errors, damaged packet headers and packets that violate the protocol. Collisions and interference drive the share up. In our long-term recordings even well-working sites sat around 20 %, which is an empirical value and depends on the site; the "Radio" LED turns yellow above 30 %.

**Dropped transmissions (TX dropped)**
: Packets the firmware dropped because its transmit queue was full. A sign of overload, above all on relays on a full channel. The client rates what was added in the current window, not the counter reading since the start.

**Decoding limit (SNR limit)**
: The SNR below which a LoRa receiver as a rule cannot read a signal any more. It is a nominal value and no hard limit: just above it packets are already lost, just below it single ones still arrive. It depends on the spreading factor of the modem preset: −7.5 dB at SF7, −10 dB at SF8 (ShortSlow), −17.5 dB at SF11 (LongFast), −20 dB at SF12. The reserve above it determines the hop cost.

**Duty cycle**
: Legal upper limit of your own transmit time per hour. In the frequency range Meshtastic uses in the EU_868 region (869.4 to 869.65 MHz) it is 10 %; other sub-bands around 868 MHz have other limits. From half of it on the firmware holds back telemetry and position packets; the "Radio" LED then turns yellow.

**Mesh Health**
: Overall score 0–100 % made of six parts: hop cost, path changes, reception rate, channel utilization, radio and own airtime. It describes the radio surroundings the connected node observes, not the whole mesh. Next to it stands the data coverage: the share of the score that has readings behind it. The client names critical single conditions separately, and the LED is never better than they are: failed reception, airtime at the duty-cycle limit, an overflowing transmit queue. Details under [Metrics](metrics.md).

**Regular neighbour**
: A node the client heard directly on at least three days of the last 30 and on at least 60 % of the days it was recording. Only for such neighbours does the client report "heard less often" or "radio contact lost" (see [Metrics](metrics.md#availability-of-the-neighbours)).

**Mesh Observatory**
: The window behind the Mesh Health score in the header: the observed radio links on the map, critical nodes, a list of what needs attention and a failure simulation. It shows what was observed; a missing link is not proven absent. Details under [Telemetry](telemetry.md#mesh-observatory).

**Load-bearing node**
: A node that a larger part of the connections in the mesh runs over: without it at least 3 % of the pairs of nodes no longer reach each other with the chosen hop limit, 3 by default. Unlike with a critical node, mostly nobody is cut off entirely, the paths just get too long. Typical of routers on hills. The Mesh Observatory lists them in the layer "Critical infrastructure".

**precision_bits (position precision)**
: Meshtastic can deliberately coarsen transmitted positions (e.g. 13 bits ≈ ±2.9 km). The client displays and accounts for this blur (for instance in position estimation).

**Fresnel zone**
: Ellipsoid-shaped space around a radio link's line of sight that must stay largely clear for clean reception (rule of thumb: 60 % of the 1st zone). Terrain poking into it causes extra loss — exactly what the client's elevation profile shows.
