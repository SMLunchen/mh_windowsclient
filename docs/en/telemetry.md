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

A click on **Mesh Health** in the header opens the Mesh Observatory: one window for the state of the mesh as far as it was observed. Mesh Health describes your own station. The observatory adds the structure: who hears whom, which nodes carry others, and where observation is missing.

* **Key figures** in five tiles:
    * **Mesh Health** of your own station with its data coverage
    * **Nodes heard**, split into radio and MQTT only
    * **Topology coverage:** the share of the nodes heard for which at least one radio link is known. The structure figures cannot speak about the rest
    * **Radio links**, and how many are confirmed in both directions
    * **Critical nodes**, split into confirmed and open
* **Map:** the observed radio links over the configured raster map. The colour of a link follows the SNR reserve of its weaker direction. Nodes without a known position are not on the map; a note at the bottom left gives their number and opens the list. A directional antenna with a known heading carries a short stroke in its main direction. The wheel zooms, dragging pans, a click selects a node. **Ctrl+click** adds further nodes to the selection or takes them out again
* **Needs attention:** a list sorted by urgency. It takes over what Mesh Health reports and adds findings from the structure. A click on an entry shows the nodes concerned on the map. Where an entry suggests a traceroute and you start it, the entry shows the state at once in place of the button: running, answered or without an answer. That holds for 24 hours. If a neighbour answers whose radio contact counted as lost, the warning becomes a note: the node is running and can only be reached over other nodes now
* **Selection:** for the chosen node the role, the precision of its position, the number of relays to your own node, and every known link with direction, SNR, source and age. With several nodes selected the panel lists them
* **Simulate failure:** takes the chosen node out of the net and shows which nodes lose their known radio path. The area concerned appears on the map as a red hatched surface with a firm edge. Nodes that stay connected, but only over more relays than the hop limit allows, turn yellow and get a dashed surface; the hop limit chosen at the top is used. Your own node can fail as well. The mesh is then looked at from the best connected node that stays. With several nodes selected, **Simulate their joint failure** plays through what happens if they fail together. That shows what two nodes carry between them even though each one alone could be replaced
* **Tile "Critical nodes":** a click shows all critical nodes on the map and lists them, the confirmed ones first. A click on an entry plays through its failure
* **Set the site:** a node that sends no position is missing on the map. If you know where it stands, set its site with this button and a click on the map. The site you set outranks every reported position and counts as exact. It is stored only locally in `telemetry.db` and sent nowhere. **Remove the set site** takes it back. For your own node the Observatory uses the position the device reports right now
* **Nodes without a position:** they are not on the map. A node drawn next to a neighbour would look like a site, and many of them make the map unreadable. They still count in every evaluation. The note **nodes without a position** at the bottom left of the map opens their list, a click on an entry shows the node. There are three ways to a position from there:
    * **Request position** sends the node one single request over the radio, only on your click. The state is shown in the field afterwards: requested, or no answer after three minutes. A node only answers if it has a position and shares it on the channel. If the answer arrives, the node is on the map shortly after
    * **Switch on the online source:** if the Hesse map knows the node, the client takes its position from there
    * **Set the site**, if you know where it stands
* If your **own node** has no position, its radio links are missing on the map. The list "needs attention" says so and offers **Set the site**

Above the map you choose what it shows:

| Layer | Content |
|---|---|
| **Topology** | The observed radio links with SNR reserve, direction and age |
| **Critical infrastructure** | For every critical node the area that hangs on it, with the number of dependent nodes next to it. Red and solid means confirmed, yellow and dashed means open. Every node belongs to one area only: where one critical node lies behind another, its nodes count for the nearer one. The number still names the whole dependency. If nearly everything you see hangs on a single node, that is your own way into the mesh. It keeps its ring and number but gets no area. A click on a critical node shows what its failure cuts off. Violet rings mark the **load-bearing nodes** with their share; a node in a router role below the threshold carries a thin dotted ring |
| **Coverage** | The **computed** coverage as a surface and next to it the **measured** links as lines. The two stand apart: the surface is a computation, the lines are observation. The layer starts with your own node; a click chooses another one, Ctrl+click several for one joint surface. Green means plausible, yellow possible, and both ranges have a line as their edge. Towards the rim of the computation the surface fades out: that is where the computation ends, not the signal |
| **Planning** | A click on the map sets a planned node. Antenna height, gain and role can be set, and a directional antenna with beam width and heading if you want one. The field gives the coordinates of the site, **Copy coordinates** puts them on the clipboard as decimal degrees |

**Critical and load-bearing are two different things.** A node is critical when others hang on it entirely: if it fails, they have no known radio path left. In a dense mesh that is often not true of the routers on the hills, because some path nearly always remains. They carry the net all the same. Without them a packet needs more relays than the hop limit allows and no longer arrives. The Observatory measures that separately:

* **What a node carries:** the client counts all pairs of nodes that reach each other within the hop limit, and counts again without the node. The share of pairs that no longer meet is what it carries. The **hop limit** you choose at the top of the window is used, from 3 to 7. The preset is 3, the default of the firmware, because the client does not know the hop limit of the other nodes. Your own hop limit says nothing about that: with 7 every long way round is allowed, and hardly any node carries anything. The choice shows how the picture changes with every further hop. Groups of twelve nodes and more are looked at
* **Load-bearing** is a node from 3 % of the connections on. From 10 % on it is a warning in the list "needs attention"
* **Router roles:** nodes in the roles Router, Router Late and Repeater are always listed, with what they carry. Their operator set them up as infrastructure: they relay every packet, while every other role drops its own relay as soon as it hears another one. Client Base does that for its favourites only and does not count as a router here. The role alone does not make a node load-bearing, and a load-bearing node need not be a router
* **Where it is shown:** in the tile "Critical nodes", in the list of the layer under "Load-bearing nodes", in the list "needs attention" and in the field of the selected node. The failure simulation shows the consequence as seen from your own node and uses the same chosen hop limit
* The threshold of 3 % was chosen on the Hessian mesh and is a starting value. As with everything here: the computation uses the observed links

**What the computation can do and what it cannot.** Coverage and planning compute with distance and terrain. The model was checked against the observed links of the Hessian mesh: it ranks real links reliably ahead of other pairs, but it cannot predict the SNR of a link. So the result is one of three classes and never a level:

| Class | Meaning |
|---|---|
| **plausible** | Half of all observed links lie in this range, but only one pair of nodes in twelve |
| **possible** | Links occur here but are clearly rarer |
| **unlikely** | Only about one pair in a hundred was observed here |

* **Antenna height and gain** are taken in this order: what you entered at the node, otherwise the entry of the Hesse map, otherwise 2 m and 2 dBi. That is a node set out in the open with a common whip antenna. The same assumption holds for the other station of the coverage. Buildings are not included
* **Forest counts at planned sites.** The client reads from the vector map whether a planned site stands in a forest. With the antenna below 20 m it loses up to 29 dB depending on the direction: much where the way runs far through the trees, little towards a near edge of the forest. From 20 m on it counts as above the crowns and the deduction is dropped. Tree heights are not in the map, the 20 m are an assumption. The switch **Count forest from the map** takes the forest out, for a clearing the map does not know. For existing nodes forest does not count: their position is often blurred, and their links are measured
* The largest source of error is the blurred position of the other nodes. From about 1.5 km of blur on, practically only the distance counts; the planning says how many nodes that concerns
* Where an antenna is on record for a node, the client computes with its height and gain. That information comes from the Hesse map: for MQTT gateways and for nodes whose owners entered it there
* **Directional antennas.** Where an antenna is on record as directional with beam width and heading, its gain counts in full only in the main direction. To the side it falls off: by 3 dB at half the beam width, by 12 dB at the full beam width. To the back the client computes with 15 to 25 dB less depending on the beam width: 15 dB from 90° on, 25 dB at 30° and narrower. Where the antenna of a planned node points at a hill, the result says so; the surface then does not follow the wedge. That holds for the surface, for the links of the planning and for the alignment with measurements, at both ends of a link. A selected node shows its sector as a wedge on the map. Side lobes and what a mast or a wall does are not in two numbers. Without a heading the client computes all around
* Without terrain data for the area the client computes with distance alone and says so
* **Fine terrain for planning.** A planned node and a planned connection are computed with the finest terrain the tile server has for the area: in Hesse the ground model of the state survey (ATKIS-DGM1), elsewhere Copernicus at 30 m, and where both are missing the 90 m grid. The result names the source. The existing mesh stays on the 90 m grid: with blurred positions finer terrain changes nothing there, a probe showed that. For planned sites it does: of nine chains planned on 90 m, five lost margin on 30 m, two of them 15 and 19 dB
* **Ground model and forest.** Copernicus and SRTM are surface models, the crowns are partly in their heights already. The ground model shows bare ground. So that a wooded ridge does not count too low on it, the client puts the forest between the ends of a link back on the ground model as 20 m of terrain. Within 400 m of an end it does not: there the forest already counts through the deduction at the site
* **Aligned with measurements.** Where a node has at least three measured links to nodes with an exact position, the client aligns its surface with them and says what it did. First the site height: a blurred position puts the node somewhere within its cell, often on a slope below the real site, and the model then sees a hill in every path. If a higher antenna explains the links better by at least 6 dB, the client computes with the lowest height that is enough, up to 130 m. Then the reach: if the better half of the links still lies beyond "plausible", it shifts the surface by that amount, by 12 dB at most. A node is never computed worse than the model has it
* The computation runs to just beyond the farthest partner of a node, at least 30 and at most 110 km

**Planning a connection between two nodes.** In the planning layer **Connect two nodes** leads through the two clicks; a banner over the map names the next step. Ctrl+click on two nodes and **Plan a connection** does the same. The client looks for chains of nodes that would connect the two and makes up to three proposals, like a car navigation:

| Proposal | What it prefers |
|---|---|
| **Fewest new nodes** | As few new sites as possible, existing nodes are used along the way |
| **Largest margin** | Every computed link with as much margin as possible, for at most two more nodes |
| **Without existing nodes** | A chain of its own that depends on nobody else's node |
| **Other sites** | A way round when the other proposals coincide |

* Each proposal gives the number of new nodes, the relays, the total length and the margin of the weakest computed link. The chosen proposal lists every link with length, class and margin and every new site with coordinates and ground height. **Copy coordinates** takes the whole chain along, from end to end, new sites and existing nodes. The coverage of all nodes between the two ends appears by itself as a surface on the map, existing nodes of the chain stand out
* A planned connection stays until you remove it. A click beside it only leads back to it
* **Margin** means: dB above the limit where links practically end. At 0 dB hardly any link comes about, from +15 dB on it counts as plausible. The margin is an estimate, not a measured level and no promise
* **Link budget:** the margin takes in transmit power and cable loss of the new nodes, the antenna gains and the sensitivity of the modem setting of your node. You set transmit power and cable at the single planned node. Every dB there moves the margin by a dB. A link has to carry in both directions: more power at one end alone does not help it, less does harm. Existing nodes are computed with 22 dBm, because the client does not know their setting
* The path loss behind it is not the free-space figure of a textbook. That would leave tens of dB on links that do not exist in the observed mesh. So the margin stands on the model that was fitted to observed links. The structure of the budget follows the Meshtastic Site Planner
* Where a proposal needs more relays than the chosen hop limit allows, it says so
* New sites are the highest points of a grid over the corridor between the two nodes. That is a first choice by terrain and forest, not checked building ground
* **Your new nodes** are set right in the field of the connection: antenna height, gain, transmit power, cable and whether forest counts. The presets are 2 m and 2 dBi. A change computes the connection again. The same values hold for a single planned node
* The two ends are computed with the antenna on record at the Hesse map, and height and gain are named. Where there is no entry, 2 m and 2 dBi are assumed, and the client says so. A click on the line leads to the node
* **Enter antenna:** at the selected node the height above ground and the gain of its antenna can be entered by hand. The entry holds in this client only, outranks the one of the map and can be removed again. Kind and direction of a directional antenna still come from the map
* Between existing nodes only observed links count. The client does not assume a link nobody has seen
* Where there is no chain of plausible links throughout, it shows chains with links of the class "possible" and says so

**A planned node** is rated like this: the client computes the links to all nodes with a position, adds the plausible ones to the graph and compares before and after. It names how many nodes become newly reachable from your own node and which nodes are no longer critical because of it. A node in the role Client Mute does not relay and so changes nothing about the reach of others. Nothing is sent; the planned node only exists in this window.

**What the window knows and what it does not.** A link comes from three sources: own direct reception, a hop of a traceroute, or a NeighborInfo packet with an SNR. What was never observed is missing from the picture. That does not mean it is not there. The findings take that into account:

| Term | Meaning |
|---|---|
| **Critical node** | If it fails, at least two other nodes lose their known radio path. A single leaf behind a node is the edge of the mesh, not a weak point |
| **Confirmed** | At least half of the dependent nodes report their neighbours themselves and name no other path. Then the missing alternative means something |
| **Open** | Who else hears the dependent nodes was never reported. A traceroute only gives the one path a packet took. So the entry offers the traceroute that settles the question |
| **Group without a radio path** | Nodes that hear each other, but to which no path from your own node was observed |
| **Beyond the hop limit** | Over the known links more relays would be needed than your own node allows |

The computation follows the way Meshtastic floods: every node relays, except in the role Client Mute. A link counts as usable in both directions even when only one was observed, because a missing return direction is mostly just a missing report. The client sends nothing for the observatory. A suggested traceroute is started by you.

**Data of the Hesse map, if you want it.** A single station sees only part of the links. So the foot of the window offers an online source: the node file of map.meshhessen.de. It is off until you switch it on, and the client asks first.

* **Coverage:** Hesse, more exactly whatever reaches the Hessian MQTT systems. It adds nothing for other regions
* **What is loaded:** names, roles and positions of the nodes there and the list "who hears whom" with SNR. The links come from NeighborInfo, traceroutes and direct reception at a gateway. The antenna on record is added, with kind, gain, height and mounting place, and for directional antennas beam width and heading. For that the client loads the map's antenna list with every download, one single request. A new or changed entry arrives with the next download
* **What is sent:** nothing besides the request itself, about every 30 minutes. The client does not connect to MQTT
* **Where it ends up:** in tables of its own in `telemetry.db`, up to 90 days after it was last seen. The data only appears in the observatory. "Direct link", the real RF neighbors and the Net LEDs keep to your own recordings
* **On the map:** links only the online source knows are dashed. Nodes the client never heard itself are grey
* **Switching off:** ends the loading and hides the map data. Nothing is deleted by that: the next time you switch it on the data is back at once, with the history collected so far, and the client does not ask again. Deleting is a button of its own: **Delete stored map data** appears while the source is off, and asks first

<!-- SCREENSHOT-WUNSCH: mesh-observatory.png – window with map, key figures and the list "needs attention" -->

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
