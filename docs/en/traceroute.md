# 📡 Traceroute

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/traceroute/)

* **Start traceroute** – directly from the node context menu (node list, map, message list)
* **"RF only" mode** – sends the request with the OK-to-MQTT bit cleared (pre-encrypted packet): MQTT gateways won't uplink it, the route runs over RF exclusively. Note: the *reply* may still come back via MQTT — that's up to the target node.
* **Labelling per segment:** a missing radio reading is not proof of an MQTT bridge. The client therefore tells four cases apart:
    * **Radio** – there is an SNR, the segment was measured by radio
    * **MQTT** (confirmed) – the firmware of your own node reports that the reply arrived at it over MQTT (the transport of the packet, from firmware 2.7.5 on). That can only be said for the last segment of the way back. The mark "passed MQTT" alone is not enough: it stays set when the reply passed MQTT earlier on its way and reached your node by radio
    * **MQTT?** (suspected) – the result holds an SNR of 0. That is how a station enters itself when it received the packet without a radio, usually over MQTT. A true reading of exactly 0 dB looks the same
    * **SNR ?** (unknown) – for stations that did not enter themselves the firmware enters "no reading". Whether it was radio or MQTT cannot be told from that
    * The header badge "via MQTT" means: the reply passed MQTT somewhere along its way. The tooltip says whether it reached your own node by radio or over MQTT
* **Dedicated window** per target node with:
  * Hop table in two sections like the Android app: **"→ Towards destination (request)"** (me → relays → target) and **"← Back to us (reply)"** (target → relays → me); per row node name, distance, SNR (in dB) and the label of the segment. A row's SNR is the value with which *that* node heard the previous hop – so the last row of the outbound leg is the target, the last row of the return leg is our own radio. That last value is the SNR of the last relay, not of the target: only on a direct path without relays is it also the SNR the node list shows for the target. If the reply came over relays, the node list shows the hop count for the target and no SNR
  * **Reserve line** above the table: median of the reserve above the decoding limit of the modem preset, the weakest segment with its station, the number of marginal segments below 5 dB and the number of segments without a reading. A path is as good as its weakest segment; a good median says nothing about that
  * **Weakest segment marked:** its SNR is shown in bold with a ▼ in front. Every SNR is coloured by its reserve, and the tooltip names the reserve in dB. Where readings are missing, the truly weakest segment may be among the unknown ones; that is why the reserve line names their number
  * Live status (waiting / received)
  * **⛰ Elevation profile per hop** – right-click a hop row to see the segment's terrain profile (SRTM, line of sight, Fresnel zone)
* **Success rate:** the client remembers every request it sends and whether an answer arrived within three minutes. The tooltip of the Path LED names how many were answered; with fewer than half the LED is at least yellow (see [Metrics](metrics.md#weakest-link-and-success-rate)). No answer does not mean the request did not reach its target
* **Map plotting** – solid line where positions are known, dashed where missing; direction arrows; suspected MQTT segments as lightning zigzag, segments without a reading as a grey line; click a segment → SNR popup
* **Multiple traceroutes at once** on the map – each gets a unique color
* **Save & Load** – traceroutes are automatically saved to `traceroutes/` as JSON; compare routes over time, load multiple files, load historical traceroutes from the database
* **Time range filter** – filter traceroutes by period (3d / 7d / 14d / 30d / 90d / All)
* **Deduplication** – show only the latest traceroute per node pair (optional)
* **"📡 Traceroutes" menu on the map** – loads from the database or a file and lists all traces on the map with color and an individual ✕ remove button; the legend names the same colours

## Screenshots

Traceroute window with hop table, the reserve line and the weakest segment marked (▼). Plus the label per segment: "MQTT?" for a suspected MQTT segment, "SNR ?" for one without a reading and "MQTT" for the confirmed last segment of the way back. The stations in the picture are invented:
<img alt="Meshhessen Client – traceroute with hop table for the way out and back, the reserve line, the weakest segment marked and the labels MQTT?, SNR ? and MQTT per segment" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/traceroute-true-mqtt-labeling.png" />

A direct radio path in the dark theme, way there and way back with SNR:
<img alt="Meshhessen Client – traceroute window with the way there and back between two directly connected nodes and SNR per direction" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/traceroute-window.png" />

Traceroute path on the map:
<img width="1278" height="889" alt="Meshhessen Client – Meshtastic traceroute path visualized on the offline map" src="https://github.com/user-attachments/assets/800925ef-0d4e-41ad-a7f2-56cdd06da6b7" />
