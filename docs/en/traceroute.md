# 📡 Traceroute

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/traceroute/)

* **Start traceroute** – directly from the node context menu (node list, map, message list)
* **"RF only" mode** – sends the request with the OK-to-MQTT bit cleared (pre-encrypted packet): MQTT gateways won't uplink it, the route runs over RF exclusively. Note: the *reply* may still come back via MQTT — that's up to the target node.
* **Honest MQTT badges:** hops only get the MQTT badge when no radio measurement exists for that segment; the header badge "via MQTT" only means "the reply arrived via MQTT"
* **Dedicated window** per target node with:
  * Hop table in two sections like the Android app: **"→ Towards destination (request)"** (me → relays → target) and **"← Back to us (reply)"** (target → relays → me); per row node name, distance, SNR (in dB), MQTT indicator. A row's SNR is the value with which *that* node heard the previous hop – so the last row of the outbound leg is the target, the last row of the return leg is our own radio (the same value the node list shows afterwards)
  * Live status (waiting / received)
  * **⛰ Elevation profile per hop** – right-click a hop row to see the segment's terrain profile (SRTM, line of sight, Fresnel zone)
* **Map plotting** – solid line where positions are known, dashed where missing; direction arrows; MQTT bridges as lightning zigzag; click a segment → SNR popup
* **Multiple traceroutes at once** on the map – each gets a unique color
* **Save & Load** – traceroutes are automatically saved to `traceroutes/` as JSON; compare routes over time, load multiple files, load historical traceroutes from the database
* **Time range filter** – filter traceroutes by period (3d / 7d / 14d / 30d / 90d / All)
* **Deduplication** – show only the latest traceroute per node pair (optional)
* **Map legend** – shows all active traces with color and individual ✕ remove button

## Screenshots

Traceroute window with hop table, "RF only" checkbox and honest MQTT badges (only the bridged segment carries the badge):
<img alt="Meshhessen Client – traceroute with hop table, RF-only mode and honest per-segment MQTT labeling" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/traceroute-true-mqtt-labeling.png" />

A direct radio path in the dark theme, way there and way back with SNR:
<img alt="Meshhessen Client – traceroute window with the way there and back between two directly connected nodes and SNR per direction" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/traceroute-window.png" />

Traceroute path on the map:
<img width="1278" height="889" alt="Meshhessen Client – Meshtastic traceroute path visualized on the offline map" src="https://github.com/user-attachments/assets/800925ef-0d4e-41ad-a7f2-56cdd06da6b7" />
