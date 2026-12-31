# 📊 Telemetry & Radio Analysis

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/telemetrie/)

## Telemetry database & dashboard

* **Persistent telemetry database** – received packet and device data is stored locally in a SQLite database
  * **Timestamp = when the node heard it.** The node buffers packets while no program is connected. That backlog is stored with the time the node heard it, not with the moment of connecting. If the node has no valid clock, the current time is used
  * **Every telemetry kind is stored:** device and environment values, soil and water, **air quality** (particulate matter PM1 to PM10, particle counts, CO₂, VOC and NOx index, formaldehyde), **power metering** (voltage and current of channels 1 to 3), **health** (heart rate, oxygen saturation, body temperature) and **host values** of a Linux node (uptime, free memory, disk space, load). All of them can be selected in the dashboard; as a map overlay only the place-related ones
  * **Own packets do not count as reception:** what the connected node produces itself is evaluated but does not appear in the packet statistics
* **Telemetry Dashboard** – freely configurable widget dashboard with named dashboards (📊 button in the toolbar):
  * **14 widget types:** line, area, bar, scatter, gauge, stat value, heatmap, histogram, candlestick, state timeline, ranking, multi-stat, mesh health, clock
  * Multi-node support, all metrics: SNR, RSSI, battery, voltage, channel/TX utilization, temperature, humidity, pressure, **radiation** (µR/h, optionally in µSv/h — setting "Show radiation in µSv/h"; converted at 100 µR/h per µSv/h, a rough approximation that depends on the kind of radiation and its energy), **⚡ lightning strikes/1 h and storm distance** (AS3935 lightning sensor; for storm alerts use the *lower* alarm bound: "alarm when distance < 10 km"), **soil moisture and soil pH** (soil/water probes), packets/h, noise floor, RX/TX stats, Funk-Echo
  * Soil/water chemistry (pH, conductivity, NPK, dissolved oxygen, turbidity and more) is fully recorded and also selectable as a map overlay
  * Drag-and-drop arrangement, freely resizable, editable, duplicatable, auto-refresh
  * **Zoom/pan on the time axis** (survives auto-refresh; double-click resets), day/night shading
  * **Warn & alarm zones (Grafana-style):** per widget one warning and one alarm bound in each direction; gauge/stat/charts color green/orange/red by zone, **Windows toasts** report every zone transition (incl. ✅ all-clear)
  * **Export:** CSV (incl. a German-Excel flavour), widget as PNG, copy image, share whole dashboards as JSON (export/import)
  * **Fullscreen mode (F11)** for wall monitors; window placement and last active dashboard are remembered
  * **Automatic telemetry polling (📥):** up to 4 nodes are actively polled for LocalStats/environment/device data (mesh-friendly: LocalStats at most 1×/h, others every 30 min max); counter deltas yield packets/h rates. If the radio rebooted between two reports (the uptime falls back or the counter stands lower), that interval yields no value
  * Persisted in `dashboards.json`, theme-adaptive incl. live Windows theme switching; independent window for a second monitor
* **Telemetry window of a node** (right-click a node → "Telemetry") – tabs for signal, power, airtime, routing, sensors and neighbours:
  * **"Current" at the top of every tab:** the newest value with its time and age, whatever period is chosen: SNR and RSSI of the last direct reception, battery, voltage and uptime, channel utilization and airtime, hops of the last packet. The statistics below remain the evaluation over the period. While the window is open the values refresh twice a minute
  * **Trend as small charts:** next to the statistics there is one small chart per metric over the chosen period, on the "Sensors" tab below each group. A chart exists only for values the node really reported, with at least two readings in the period. That holds for every sensor, including radiation, soil moisture or the power channels. The line breaks where the node was silent for longer. The mouse over a chart shows value and time of the reading under it, a click opens the large plot with this metric
  * **Node is charging or on external power:** in this state the firmware reports no battery level but the value 101. The "Power" tab then shows "🔌 charging or powered", the reported voltage and a **charge level estimated** from it. The estimate follows the firmware's table for a Li-ion cell. On the charger the voltage is higher than the cell's own, so the real level is lower. Such readings do not count towards "Battery Avg"; their share is shown in the row "Powered or charging"
  * **Paxcounter:** nodes with the paxcounter module report how many Wi-Fi and Bluetooth devices they counted nearby. The values are on the "Sensors" tab in the environment group and can be fetched with "Request information"
  * **"Sensors" tab:** every sensor value the node has reported, grouped by kind: environment, air quality, soil and water, power channels, health and host. Each value shows its newest reading with the time, and minimum, maximum and average within the chosen period. From temperature and humidity the client computes the **dew point**
  * **"🔄 Request now" on every tab:** asks the node directly for the current values of that tab: signal and routing for the LocalStats, power and airtime for the device metrics, neighbours for the neighbour table, and each group on the "Sensors" tab. The button shows when the request went out and when the answer came. If none comes within 90 seconds it says so: the node does not have these values, cannot be reached or answers later
  * **Ten seconds' pause:** the radio accepts only one telemetry request from the client every ten seconds. The buttons therefore pause together after each request. If the device refuses one anyway, for example because the client itself has just polled, the reason is shown next to the button
  * Your **own node** can be asked the same way. The radio answers the client directly and transmits nothing

The "Power" tab of a solar node that is charging right now: plug, estimated charge level and voltage on top, the trend on the right. The battery line pauses during the charging phases, the voltage runs through:
<img alt="Meshhessen Client – telemetry window of a node, Power tab: current state with plug, estimated charge level, voltage and uptime, next to it small charts for battery and voltage over seven days" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-telemetry-power-charging.png" />

The "Sensors" tab with one chart per reported value, here including soil moisture and radiation:
<img alt="Meshhessen Client – telemetry window of a node, Sensors tab: table of the environment values and below it one small chart per metric over seven days, among them soil moisture and radiation" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-telemetry-sensors-trend.png" />

The "Sensors" tab after a click on "Request now". Next to the button it says from when the new values are. The other buttons pause for ten seconds:
<img alt="Meshhessen Client – telemetry window of a node, Sensors tab: environment and air quality values with the current reading, time, minimum, maximum and average, and the Request now button with its feedback" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-telemetry-sensors.png" />

**📊 Telemetry dashboard** – freely configurable widgets with threshold alerts, auto-refresh and fullscreen:
<img alt="Meshhessen Client – telemetry dashboard with configurable widgets: gauges, heatmaps, mesh health and threshold alerts" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/telemetry-dashboard.png" />

## How-to: create a dashboard, set an alert, read the values

**Goal:** a dashboard that watches your solar router's battery and warns you before it runs dry overnight.

1. **Open:** 📊 button in the main window toolbar → on first open the window is empty; "+ New" creates your first dashboard (suggested name "Dashboard 1" — call it e.g. "Solar monitoring")
2. **Add a widget:** "+ Add Widget" → pick a type (for battery: **time series/line**), tick the node(s), metric **battery (%)**, range **7 days** (the default) → OK. On the finished card you can switch via the 1d/7d/14d/30d buttons, reorder via the ⠿ grip and resize via the grip in the lower right
3. **Set the alert:** in the widget editor under **"Thresholds & alerts"** set your bounds — for battery e.g. ⚠ warning low `30` and 🚨 alarm low `15`. The lines appear in the chart (orange/red), gauge and stat value color by zone; when the value **changes zone** on a refresh you get a **Windows toast** with severity (transition only — no constant nagging; returning to normal reports ✅)
4. **Keep it fresh:** auto-refresh top right (e.g. 30 s); if the node rarely sends on its own, add it to the polling plan via the **📥 Polling** button (max. 4 nodes, mesh-friendly)
5. **Success check & alert test:** the widget shows a curve with day/night shading; the last refresh time is shown at the bottom. Test the alert in two steps: first set the bounds so the current value sits in the normal zone and wait for one refresh — this first check silently records the baseline. Then move a bound past the current value and press "↺ Refresh" (or wait for the auto-refresh): now the toast fires
6. **Reading the values:** if the battery drops more than ~15–20 % overnight, see the chapter [Understanding the values](metrics.md) (night drop, voltage); SNR/RSSI interpretation lives there and in the [glossary](glossary.md)

**Typical pitfalls:**

* *Widget stays empty* → no data for this node/metric in the telemetry database yet (the node doesn't send that metric → enable polling or right-click "Request information")
* *No toast despite alarm bounds* → checks only happen on a **refresh** (auto-refresh, "↺" or saving in the editor), never while typing — and the very first check after opening silently records the baseline; only the next **zone transition** is reported. Also check: are Windows notifications allowed for apps?
* *Zoom keeps resetting* → zoom/pan survives auto-refresh; the manual "Refresh" button deliberately resets the view

The widget editor with the example from the how-to, warning at 30 % and alarm at 15 %:
<img alt="Meshhessen Client – widget editor of the telemetry dashboard: type, battery metric, time range, node selection and thresholds for warning and alarm" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/dashboard-widget-editor.png" />

Warning and alarm zone in the chart. A click on the curve shows node, time and value:
<img alt="Meshhessen Client – dashboard chart with warning and alarm zone and the value tooltip on the curve" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/dashboard-zones-tooltip.png" />

The Windows notification on entering the warning zone:
<img alt="Meshhessen Client – Windows notification of a threshold warning: metric, node, value and limit" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/dashboard-threshold-toast.png" />

## 📡 Radio echo: "Who's pinging us?"

Other stations constantly interact with your node without you noticing — they request NodeInfo, position or telemetry, trace the radio path to you or knock on the remote admin. The radio echo makes these invisible requests visible:

* **Radar in the status strip** (next to Mesh Health): on a request the little antenna mast emits a colored wave (color = request type, traceroute pulses twice), a counter collects unread events, and a message like *"🛰️ KELL is tracing the radio path to us!"* appears for a few seconds
* **Click opens the journal:** a chronological view of who asked what and when — request bursts from the same station are bundled as ×n, with a source badge (direct / n hops / ☁ MQTT); traceroute requests even show the inbound path ("via …"), telemetry requests the requested data group (environment, power, device metrics …)
* **Statistics tab:** requests, stations, traces, "What did the others want to know?" (with a telemetry breakdown by data group) and the most curious node
* **📡 Curiosity radar (retro sonar):** its own tab styled like a classic radar scope — black screen, phosphor-green rings, rotating sweep, your node glowing in the center, the requesting stations around it (the more curious, the closer, bigger and brighter). When a request arrives live, a sonar ping expands from the station to the center and gets "reflected" back. Clicking a station shows hourly request bars and the breakdown
* **🗺️ Situation map (Pip-Boy scope):** third tab — a coarse map in phosphor green, your position in the centre, fixed 76 km radius (rings at 25 and 50 km, last marking line at 75 km), no zoom. The window's filter bar applies to journal, radar and statistics only and is hidden on the situation map. It is built from the configured raster map (online, own or offline tiles from the cache), deliberately pixelated and inverted so land stays dark and roads/rivers glow. Every decoded packet lights up the sender at its position (short name, hop count; beyond the radius on the rim with its distance), requests to us play the sonar ping out and back, replies or DMs to us one ring towards us, an overheard exchange between two other nodes one ring per packet from sender to receiver (request there, reply back); traceroutes draw their path animated over the nodes involved, every station with its short name (reply: outbound solid, return dashed). Everything fades after the time set at the top (30–60 s); hearing the node again restarts it. The second slider "Map … %" dims the map underneath (default 25 %) — nodes, pings and lines always glow at full strength, the darker the map, the better they stand out. The "Routers" checkbox keeps routers, router-clients, repeaters and router-late nodes with a known position on the map permanently as diamonds with their short name, even without packets. Sliders and checkbox are saved. Requires an own position in the settings (map); nodes without a known position are only counted in the footer. Nothing is stored
* **Filters:** time range (24 h / 7 / 30 days), request type and node search; right-clicking an entry opens node info, map or DM — for traceroute requests the **request path can be drawn on the map**
* **Response airtime:** a statistics tile estimates how much transmit time your node's auto-replies cost (LoRa formula at the current modem preset). A request only costs your own airtime when your node actually answers; whether it did, the client cannot observe, so the tile counts the answers that are safely expected
* **Message style** switchable in the settings: casual ("KELL is tracing the path to us!") or factual ("Traceroute request received from KELL"); optional Windows toasts; right-clicking the radar icon toggles 🔕 quiet mode; the feature can be hidden entirely and locked in [kiosk mode](kiosk.md)
* **Honesty:** what is detected is the *request* — whether your node answers is derived from local configuration only, and the journal says so: "✓ reply expected", for position requests including the configured channel precision ("±2.9 km"), "✕ no reply (no position)", "? depends on sensors" or "🔐 only with admin authorization". The actual transmission is invisible to the client; replies to your own requests and overheard packets to third parties deliberately do not show up here
* **Dashboard integration:** the metric "📡 radio echo (requests to us/h)" is available as a time series in the telemetry dashboard — including warn/alarm zones

The radar in the status strip with the counter for unread requests:
<img alt="Meshhessen Client – radio echo in the status strip: antenna mast with a counter for unread requests" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-header.png" />

The journal with four kinds of request from the same station, all received directly:
<img alt="Meshhessen Client – radio echo journal: traceroute, telemetry, position and NodeInfo request of one station with source and expected reply" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-journal.png" />

The curiosity radar, the requesting station next to your own node:
<img alt="Meshhessen Client – radio echo radar in the style of a sonar scope with the requesting station" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-radar.png" />

The situation map: your own position in the centre, rings at 25, 50 and 75 km. Each station lights up as soon as a packet from it is heard, with its hop count next to it; what lies outside is listed at the rim with its distance:
<img alt="Meshhessen Client – radio echo situation map: phosphor-green map with your own position in the centre, range rings and the stations heard last" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-lagebild.png" />

The same view with a brighter map, the "Map" slider is at 70 % here:
<img alt="Meshhessen Client – radio echo situation map with a brighter map: roads and rivers stand out more" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-lagebild-hell.png" />

A traceroute on the situation map. The way out draws itself as a solid line from station to station, then the way back as a dashed one:
<img alt="Meshhessen Client – radio echo situation map, animation: a traceroute draws its path across five stations onto the map" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-lagebild-traceroute.gif" />

The flyout when a request arrives:
<img alt="Meshhessen Client – radio echo flyout in the status strip when a request arrives" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-pulse.png" />

## Node statistics & real RF neighbors

* **Node statistics window** – detailed analysis per node:
  * Day/night breakdown of reception quality
  * Time-series graphs for SNR, RSSI, packet rate and device data (battery, voltage)
  * **Real RF neighbors** – proven by direct reception, traceroute hop pairs and NeighborInfo packets, with SNR in both directions, per direction with time and source. "Measured" stands for own direct reception and traceroute, "reported" for NeighborInfo: that packet names node and SNR, but not when the neighbour measured. Two directions can therefore both be proven and still not be current at the same time (fills over time; classic "heard" list as automatic fallback until then)
  * **LocalStats** (newer firmware): noise floor, RX bad/duplicates, TX relay and more (routing tab)
* **"Net:" LED strip** in the main window — the state of your own radio surroundings at a glance. The three signal LEDs only evaluate packets your own radio received directly; details and thresholds are under [Metrics](metrics.md):
  * **ST-SNR** – does the short-term SNR of several direct neighbours fall at the same time (last 6 h)? That points to a common cause, often effects of the weather such as wet vegetation or moisture at the antenna
  * **LT-SNR** – does the long-term SNR of most direct neighbours fall together (last 7 days)? An indication of your own side (antenna, cable, position) or of an interferer, not a diagnosis
  * **Nbrs** – single neighbours whose SNR falls clearly faster than that of the others, and regular neighbours to which radio contact was lost. A neighbour that fell silent does not vanish from the rating
  * **Path** – paths: how much reserve the radio links from your own traceroutes have above the decoding limit of the modem preset, which link is the weakest, how many traceroutes were answered at all and how often the way to the same destination changed
  * **Radio** – your own radio as the firmware reports it: share of bad packets, noise floor, dropped transmissions, reboots and own transmit airtime against the duty-cycle limit, plus the age of the latest report
  * **Mesh Health** – overall score 0–100 % from six parts: radio links, path changes, reception rate, channel utilization, radio and own transmit airtime. A part without data does not count, which is why the data coverage stands next to it; without any data it shows "–". A critical condition such as failed reception is not averaged away: a ⚠ then stands behind the score, and the LED is never better than the condition. The tooltip also names hints from the readings taken together. The score describes the radio surroundings of the connected node, not the whole mesh. A click on it opens the [Mesh Observatory](#mesh-observatory)

## 🔭 Mesh Observatory

A click on **Mesh Health** in the header opens the Mesh Observatory: one window for the state of the mesh as far as it was observed. Mesh Health describes your own station. The observatory adds the structure: who hears whom, which nodes carry others and where observation is missing.

* **Four layers** over a map: Topology, Critical infrastructure, Coverage and Planning
* **Needs attention:** the findings, sorted by urgency, with the matching traceroute on a click
* **Simulate failure:** what a node carries and what happens without it, with a hop limit of your choice
* **Planning:** what a new node would reach and which sites connect two nodes
* **Data of the Hesse map** on request, including the antennas on record

All details are in the chapter of its own: **[Mesh Observatory](mesh-observatory.md)**.

<img alt="Meshhessen Client – Mesh Observatory with key figures, the map of radio links, the list of what needs attention and a selected router" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/mesh-observatory.png" />

## ⛰ Elevation profile per radio link

Real RF neighbors with SNR in both directions — a **right-click** on a neighbor (or a traceroute hop) opens the link's elevation profile:

![Meshhessen Client – real RF neighbors with SNR in both directions and elevation-profile context menu](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node_neighbors.png)

The elevation profile then shows the SRTM terrain profile of the radio link with line of sight and 60 % Fresnel zone (4/3 earth, frequency from the region of the connected node, about 869.5 MHz in EU_868), including a verdict whether the path is clear or terrain is in the way:
<img alt="Meshhessen Client – elevation profile of a Meshtastic radio link: SRTM terrain, line of sight and Fresnel zone" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/elevation-profile.png" />

**Limits of the model.** The elevation profile is a geometric estimate from the terrain, not a radio link simulation. A path that is clear in the model can be obstructed in reality, and the other way round:

* **Antenna height:** the client assumes 2.5 m above ground on each side unless another height is entered in the expert dialog of the triangulation. An antenna on a mast or roof sits considerably higher. The heights used are shown below the profile
* **Buildings and vegetation:** the elevation model describes the terrain on a grid of about 90 m. It does not reliably resolve single houses, rows of trees or forests
* **Position of the nodes:** the calculation uses the reported position. With reduced position precision it can be hundreds of metres away from the real site
* **Atmosphere:** the 4/3 earth curvature is an average. Real propagation changes with the weather
* **Frequency:** the Fresnel zone is calculated with the band centre of the region the connected node reports (or with its fixed frequency). Without a connection 869.5 MHz applies. The frequency used is shown below the profile

## More screenshots

Telemetry LED indicators in the main window:
<img width="516" height="162" alt="Meshhessen Client – Meshtastic telemetry LEDs for signal, neighbors, mesh health and weather" src="https://github.com/user-attachments/assets/a580cf69-ab10-4890-a17a-1c5086c19700" />

Telemetry time-series graph (SNR, RSSI, battery):
<img width="902" height="604" alt="Meshhessen Client – Meshtastic telemetry graph SNR RSSI battery time series OxyPlot" src="https://github.com/user-attachments/assets/a42d6a79-5b90-4f7a-8456-c74099c55c41" />

Node telemetry statistics window:
<img width="1278" height="889" alt="Meshhessen Client – Meshtastic node telemetry day/night statistics on Windows" src="https://github.com/user-attachments/assets/4821c996-c524-499a-8fba-f738fb051f88" />

Node telemetry overview (signal):

![Meshhessen Client – Meshtastic node telemetry overview: signal analysis, routing, airtime and neighbor statistics](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-telemetry.png)

Airtime analysis per node (own transmit airtime and channel utilization as the node reports them):

![Meshhessen Client – Meshtastic airtime analysis: TX airtime, RX airtime and channel utilization per node](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node_airtime.png)

Battery & voltage analysis (day/night profile, night drop):

![Meshhessen Client – Meshtastic battery analysis: voltage curve, day/night profile and night drop](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node_power.png)

Routing statistics (hop count, path stability, path change rate):

![Meshhessen Client – Meshtastic routing statistics: hop count, path stability and path change rate](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node_routing.png)

> 📖 What the individual metrics mean (SNR, RSSI, channel utilization, hop costs …) is explained in detail in the chapter [Understanding the values](metrics.md).
