# 🗺️ Map & Offline Use

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/karte/)

## Map styles & vector map

**Which map style shows what?**

| Style | What it shows | Best for |
|---|---|---|
| **OSM Standard** | Classic street map: places, roads, buildings, POIs | Everyday use & navigation — the all-rounder |
| **OSM Dark Mode** | The same map in a dark rendering | Night operation, radio room / wall monitor, matches the client's dark mode |
| **OpenTopoMap** | Topographic map with contour lines and terrain shading | Site and range planning: the terrain between nodes at a glance |

The same area in the three styles: an overview on top, a close-up with buildings, forest and fields below. Switching in the settings keeps the map view where it is:
<img alt="Meshhessen Client – map styles compared at two zoom levels: OpenStreetMap Standard, OpenTopoMap and OpenStreetMap Dark, each as overview and as close-up with the edge of a town, forest and fields" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-style-comparison.png" />

All three styles are available on the raster and the vector map alike. The **vector map** (MapLibre GL) renders them razor-sharp and additionally brings the optional special-purpose layers and 3D terrain:
* **Vector maps** (switchable in settings, raster remains the default):
  * Razor-sharp at every zoom level (MapLibre GL), much smaller offline data, style updates without a client update
  * **🚒 Fire service / rescue layer** (see below)
  * Layer selection in the settings and via "🗂️ Layers" directly on the map; while a layer is off, not a single byte is loaded for it
  * **Automatic offline cache:** areas viewed online keep working without internet; plus a **vector offline package downloader** (federal state / custom bounding box, topo extras and extra layers as opt-in)
  * Full feature set: node pins, traceroutes, neighbor lines, position tracks and the right-click menu also work on the vector map
  * **⛰ 3D terrain** – a real elevation model with hillshading (SRTM data from the Meshhessen elevation server; it serves tiles up to about 52° N, the SRTM data set itself reaches to about 60° N), toggled via the 🗂️ layer popup; Ctrl+drag tilts the map, a north arrow appears while rotated/tilted (click to re-north); areas viewed once keep working offline
  * Requires the Microsoft WebView2 runtime (pre-installed on Windows 11); without it the client falls back to raster automatically

The vector map (MapLibre GL) – razor-sharp at every zoom level, with node pins:
<img alt="Meshhessen Client – vector map (MapLibre GL) with Meshtastic node positions on Windows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/vector_in_action.png" />

**⛰ 3D terrain** – a real elevation model (SRTM) with hillshading on the vector map, tilted via Ctrl+drag:
<img alt="Meshhessen Client – 3D terrain (SRTM elevation model) with hillshading on the Meshtastic vector map" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-with-dem-elevation-profile.png" />

## Map modes

| Mode | Description | Coverage |
|----|----|----|
| **Offline (default)** | Pre-downloaded tiles from the Meshhessen server. No internet required. | Germany, Austria & Switzerland (DACH) |
| **Online – Meshhessen Server (DACH)** | Tiles fetched on demand from `tile.meshhessenclient.de` and stored permanently. All three styles. | Germany, Austria & Switzerland (DACH) |
| **Online – custom tile server** | Same, but with your own configured tile URLs; public OSM/OpenTopoMap servers are not allowed here (tile usage policy). | depends on server |
| **Online – OpenStreetMap (worldwide)** | Worldwide coverage via `tile.openstreetmap.org`; standard map only; OSM tile policy compliant. | Worldwide |

> The OSM online mode is intended for areas outside Germany. The OSM tile server is donation-funded – please use sparingly.

## Downloading tiles (offline use)

> ✅ **Downloading from the Meshhessen server is explicitly encouraged** — `tile.meshhessenclient.de` exists for exactly this purpose; feel free to grab your whole region (be sensible about zoom level and area). Bulk downloads are only blocked from **public servers** such as OSM/OpenTopoMap — their tile policies forbid them.

1. **Settings → Map / Tiles:** select map mode **Offline** and rendering **Raster** — the download button is only visible in this combination (the vector map has its own vector-package downloader, see above)
2. Click **"Download Tiles…"** — the download dialog opens; you pick the map style right in the dialog:

   <img width="567" alt="Meshhessen Client – offline map tile downloader: bounding box, zoom levels and progress" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/tile_downloader.png" />

3. **Define the area:** pick a federal state from the list or enter the bounding box manually into the four fields **North / South / East / West** — Hesse is pre-filled (N 51.7 · S 49.4 · E 10.3 · W 7.8)
4. **Pick zoom levels** (min/max fields): up to `12` is enough for an overview, up to `14` (the default) for towns, `15+` only for small areas — **every extra level quadruples** the tile count
5. **Start the download** and watch the progress — existing tiles are skipped, so aborting + restarting is completely harmless
6. Tiles land under `maptiles/`, stay available offline permanently and are portable via USB
7. Don't forget the **offline test** (see below)

**Typical pitfalls:**

* **Download refuses to start** → public OSM/OpenTopoMap servers are blocked for bulk downloads (tile policy) — use the Meshhessen server or your own tile server
* **Blank areas outside the DACH region** → the Meshhessen server covers Germany, Austria and Switzerland; use the OSM online mode (viewing only, no bulk download) elsewhere
* **Download gets huge** → lower the zoom cap or shrink the bounding box — going from zoom 14 to 15 alone quadruples the data

**What a vector offline package contains.** Always the base map up to zoom 14, plus the three map styles, fonts and symbols. The option **Topo and detail layers** loads everything else the OSM and the OpenTopo style draw: contour lines, hillshade and relief, forest, labels, boundaries and further details. Without it an offline map shows the base map only. The package always comes from the Meshhessen map server. With a style server of your own there is no package; there, what you looked at online stays usable offline.

**Empty tiles.** If the server says "no content" for a tile, the client remembers that for seven days and asks again afterwards. A "not found" it does not remember at all: a server also answers that while a layer is missing or faulty, and the tile should still arrive later.

**How much storage?** Rough raster-map figures: Hesse up to zoom 14 ≈ 2–4 GB per map style; all of Germany up to zoom 14 ≈ 20–30 GB. The vector map is far more compact — a vector offline package for a federal state is usually below 1 GB.

> ⚠️ **On SD cards, factor in the allocation unit size** (e.g. for the T-Deck): many tiles are only a few hundred bytes but each occupies a full cluster. With the default formatting of large cards (often 128 KB clusters) the real usage multiplies compared to the figures above. Format exFAT with **4096-byte allocation units** — the [T-Deck assistant](t-deck.md) recommends and does exactly that.

**Offline test:** switch the map mode to **Offline** (or briefly disconnect the network) and pan/zoom through your target region — whatever renders now is genuinely stored locally. Missing tiles show as blank areas; extend the download area/zoom in that case.

## On the map

* **Precision circles** – a layer of its own in the layer menu, off by default. A node that shares its position with reduced accuracy on purpose is not where its dot is, but somewhere around it. The circle shows that area, from about 46 m to 23 km radius depending on the node's setting. It is drawn with restraint: a thin outline, a very light fill, below the markers. Overlapping circles do not add up to a solid area, and circles that would be only a few pixels wide at the current zoom are left out. The client remembers a node's precision across restarts

<img alt="Meshhessen Client – map with the precision circles layer: a thin circle around some nodes, as large as their position precision" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-precision-circles.png" />

* **Map in its own window** – right-click the "Map" tab → "Own window". The map moves into a window of its own with toolbar, layers and markers, handy for a second monitor. The tab then shows "Bring back"; closing the window puts the map back as well. Position and size are remembered

<img alt="Meshhessen Client – map in a window of its own with toolbar, node positions and legend" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-own-window.png" />

* **Map toolbar** – the same three buttons next to the zoom on the raster and on the vector map:
  * **🗂️ Layers** – everything that can be switched on the map: neighbor lines with their options, environment data (value boxes, heatmap, metric, choice of nodes) and, on the vector map, the extra layers including 3D terrain
  * **📡 Traceroutes** – load traceroutes from the database (with a period, optionally without duplicates) or from a file onto the map; below it the list of traceroutes on the map, removable one by one or all together
  * **🧭 Legend** – a panel at the top right of the map on both maps, shown by default. The button stays down while it is shown; the cross in the panel hides it as well. It only explains, there is nothing to switch in it:
    * the pins of the nodes: the node's colour (red without one), a **green ring** for nodes that report environment data, your own position and the label "Name +2" for several nodes at the same location
    * the line types of a traceroute, the scale of the neighbor lines while they are drawn, and the colours of the loaded traceroutes
    * on the vector map the **pictograms of the extra layers that are on**: with "Fire service / rescue" switched on the legend names every sign that lies in the part of the map in view (hydrant pillar and underground, defibrillator, assembly point, fire station …). Until the zoom level from which the layer shows anything is reached, it says so

The "🗂️ Layers" menu on the vector map. On the right the legend with the pictograms of the "Fire service / rescue" layer that is switched on:
<img alt="Meshhessen Client – vector map with the Layers menu open: neighbor lines, environment data, overlay layers and 3D terrain; on the right the legend with pictograms of the fire service layer" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-layers-menu.png" />

The "📡 Traceroutes" menu on the raster map with one traceroute loaded. The legend names it as well, together with the scale of the neighbor lines that are switched on:
<img alt="Meshhessen Client – raster map with the Traceroutes menu open: loading from the database or a file and the list of traceroutes on the map; the legend shows neighbor lines and the traceroute" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-traceroutes-menu.png" />

* **Your own position** – right-click the map → "Set my position here". Under Settings → Map you can choose instead: **"Use the connected node's position as my position"**. Pin, distances, bearings and day/night then follow the position the connected node reports (GPS or fixed position). If it reports none, the position set in the client still applies
* **Node positions** as colored pins; right-click a node → node info, send DM, set color, edit note, pin, start traceroute, open telemetry/position track, request information
* **Several nodes at the same location** – Many nodes send their position with reduced precision. The firmware then puts them into the middle of a grid cell, about 2.9 km wide at 13 bits. All nodes of one cell report the same coordinates. The map draws one pin for them; behind the name it says how many more nodes stand there, for example “StSP +3”. A click or right-click on the pin lists all nodes at this location, the one heard last on top; it also gives the pin its colour and name. Picking one opens the node's usual menu. The value box of the environment overlay belongs to the location as well: it lists up to three nodes one below the other, the one heard last first, and below them the number of the rest. This applies to the raster and the vector map

A pin labelled "CLB1 +2" and the list after a click:
<img alt="Meshhessen Client – map with one pin for three nodes at the same location, labelled CLB1 +2, and the list of the three nodes" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-stacked-nodes.png" />

* **Node paths** – record and display GPS position history
* **Direct neighbor lines** – toggle under "🗂️ Layers": lines to every node received **directly over RF (0 hops, no MQTT)**; gradient by **SNR** or **age**; a **"Permanent"** option shows every neighbor ever heard directly
  * **All RF links (neighbor info, traceroute)** – additionally the radio links between other stations as known from neighbor-info replies/broadcasts and traceroute legs (last 24 h, 30 days with "permanent"; one line per pair, colour = SNR). "Request information → Neighbor info" fetches a node's table on demand
* **Waypoints** – show received waypoints; create and send via right-click on the map. A waypoint can be locked to a node: the client then accepts changes and deletions only from that node and does not offer to delete it itself
* **Environment & radio overlay** (under "🗂️ Layers", once environment data is switched on in the settings) – value boxes at the nodes and a weather-service-style interpolated heatmap; besides all environment metrics also **SNR, RSSI and noise floor** as surface overlays. The radio surfaces are an **interpolated view of observed readings, not a coverage map**: SNR and RSSI belong to one particular link. What is plotted at each node's place is how well it was received here, smoothed in between. A router with a good antenna that arrives with +5 dB from 50 km says nothing about how a handheld at the same spot would arrive. The heatmap only uses readings of the **last two days**, while the value boxes show a node's last reading with its time, however old it is. After the client has been off for a while the surface therefore stays empty until the nodes have reported again. The "🗂️ Layers" menu says so below the heatmap checkbox

### Environment & radio overlay in pictures

Temperature – isotherms, zone labels and legend:
<img alt="Meshhessen Client – temperature heatmap overlay with isotherms on the Meshtastic map" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-environment-overlay-temp.png" />

Noise floor – radio quality as a surface overlay:
<img alt="Meshhessen Client – noise floor heatmap overlay: radio quality as a surface on the Meshtastic map" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-environment-overlay-noisefloor.png" />

Barometric pressure:
<img alt="Meshhessen Client – barometric pressure heatmap overlay on the Meshtastic map" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-environment-overlay-pressure.png" />

Mouse-over value boxes right at the nodes:
<img alt="Meshhessen Client – mouse-over value boxes of the environment overlay at the Meshtastic nodes" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/mouse-over-telemetry-environment-map.png" />

## 🚒 Fire service / rescue layer (vector map)

An optional special-purpose layer for fire services, rescue services and civil protection – meant as support during operations and exercises ("where is the nearest hydrant / rescue point?"). Data comes **live from OpenStreetMap** (daily updates on the Meshhessen server) – coverage depends on the local mapping state. Colors follow fire-plan conventions: **red** = extinguishing/alerting, **blue** = water supply, **green** = rescue, **orange** = civil protection. Clicking an object opens a detail popup with all attributes maintained in OSM (type, couplings, flow, pressure, water source, operator, location description, survey date). Icons deliberately overlap ("during an operation you want to see every point"). Works offline for cached areas; while the layer is off, not a single byte is transferred.

> ⚠️ **Not official data.** The objects come from OpenStreetMap; they are recorded by volunteers and not verified by an authority. The daily sync on the server takes over changes from OpenStreetMap, it checks nothing on site: a hydrant on the map may have been moved, shut down or be out of service, and a missing entry does not mean there is none. Without a network the client shows the state it loaded last; an offline package can be considerably older than the data on the server. The survey date of an object is shown in the detail popup as far as it is maintained in OpenStreetMap. During an operation the documents of your own organisation apply.

Comparison: classic raster map – without the optional special-purpose layers:
<img alt="Meshhessen Client – classic raster map without the fire service layer (comparison)" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/raster_wo_hydrant.png" />

The same area as a vector map with the 🚒 fire service / rescue layer enabled (click shows details):
<img alt="Meshhessen Client – vector map with fire service layer: hydrants, stations and rescue points on the Meshtastic map" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/vector_w_hydrant.png" />

Clicking a hydrant shows its details – here an underground hydrant (ring symbol) with water source:
<img alt="Meshhessen Client – hydrant detail popup on the vector map: underground hydrant with type and water source" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/hydrant_unterflur.png" />

## More screenshots

Direct RF neighbors with SNR color gradient on the vector map:
<img alt="Meshhessen Client – neighbor lines with SNR color gradient on the vector map (0-hop RF)" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/vector_w_neighborlinks.png" />

Offline map with node positions and distance display:
<img width="1250" height="813" alt="Meshhessen Client – Windows app for Meshtastic devices: offline map with node positions (OSM)" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map.png" />

Direct RF neighbors as lines on the raster map (gradient by SNR or age):
<img alt="Meshhessen Client – direct Meshtastic neighbors as colored lines on the map (0-hop RF, SNR gradient)" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map_neighbor_lines.png" />

Node position history (GPS track) on the map:
<img width="967" height="411" alt="Meshhessen Client – Meshtastic node position history GPS track on map" src="https://github.com/user-attachments/assets/0415083a-9f22-44fc-b767-be66b69892cd" />
