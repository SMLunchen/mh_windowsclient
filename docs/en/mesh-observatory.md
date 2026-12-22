# 🔭 Mesh Observatory

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/mesh-observatory/)

The Mesh Observatory is a window of its own for the state of the mesh as far as it was observed. [Mesh Health](telemetry.md) describes your own station. The observatory adds the structure and answers three questions:

* **How does the mesh hang together?** Who hears whom, over which links, with how much reserve
* **Where are the weak points?** Which nodes carry others, what happens when one fails, where observation is missing
* **Where does a new node help?** What a planned site would reach and which sites connect two nodes

The client sends nothing for the observatory on its own. A traceroute and a position request only go out on your click. Everything else is an evaluation of what is already recorded.

<img alt="Meshhessen Client – Mesh Observatory with key figures, the map of radio links, the list of what needs attention and a selected router with its known links" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/mesh-observatory.png" />

## Opening it and finding your way

A click on **Mesh Health** in the header of the main window opens the observatory. The window has six areas:

| Area | Content |
|---|---|
| **Header** | **Period** of the evaluation: 24 hours, 7, 30 or 90 days. **Hop limit** from 3 to 7 for the computations on load-bearing nodes and failures. **Show all** fits the map to the whole mesh, **Refresh** evaluates again |
| **Key figures** | Five tiles, see below |
| **Layers** | Four buttons above the map: Topology, Critical infrastructure, Coverage, Planning |
| **Map** | The nodes and links over the raster map you have set |
| **Needs attention** and **Selection** | On the right: the findings at the top, below them everything about the selected node or the plan in progress |
| **Footer** | The switch for the data of the Hesse map, the legend and the state of the evaluation |

**The key figures:**

* **Mesh Health** of your own station with its data coverage
* **Nodes heard**, split into radio and MQTT only, plus the nodes that only the Hesse map knows
* **Topology coverage:** the share of the nodes heard for which at least one radio link is known. The structure figures can say nothing about the rest
* **Radio links**, and how many of them are confirmed in both directions
* **Critical nodes**, split into confirmed and open, plus the number of load-bearing nodes. A click on the tile shows them on the map

**Using the map:** the mouse wheel zooms, dragging moves, a click selects a node. **Ctrl+click** selects further nodes or takes them out again.

**What the marks mean:**

| Mark | Meaning |
|---|---|
| Green dot | Your node |
| Blue dot | Heard over the radio |
| Orange dot | Heard only over MQTT |
| Grey dot | Known only from the Hesse map, never heard by your station |
| Short stroke at the dot | Directional antenna and its heading |
| Red ring | Critical node, confirmed |
| Yellow dashed ring | Critical node, open |
| Violet ring | Load-bearing node |
| Solid line | Observed link, the colour follows the SNR reserve of its weaker direction |
| Dashed line | Link that only the Hesse map knows |
| Green and yellow surface | Computed coverage: plausible and possible |

## Where the data comes from

A link comes from three sources: your own direct reception, a segment of a traceroute, or a NeighborInfo packet with an SNR. What was never observed is missing in the picture. That does not mean it is not there. The same sentence stands at the top of the window, and every finding takes it into account.

A single station only sees part of the links. On request the observatory therefore adds the data of the Hesse map, see [Data of the Hesse map](#data-of-the-hesse-map-on-request). Without it the picture stays limited to your own recordings.

The computation follows the way Meshtastic floods: every node relays, except in the role Client Mute. A link counts as usable in both directions even when only one direction was observed, because a missing opposite direction is mostly just a missing report.

## Needs attention

The list at the top right is sorted by urgency. It takes over what Mesh Health reports and adds findings from the structure. A click on an entry shows the affected nodes on the map.

| Finding | What it says |
|---|---|
| **Radio contact to … lost** | A regular neighbour is no longer heard directly |
| **… can only be reached over other nodes now** | The same neighbour has answered a traceroute: the node is running, only the direct link is missing. The warning becomes a note |
| **All neighbours are heard less often** | A common drop points to a common cause: your own side with antenna, cable and site, or a source of interference. A hint, not a diagnosis |
| **… is the only known radio neighbour of your node** | Your access to the mesh hangs on one node |
| **N nodes depend on this node** | A critical node, confirmed. A second radio path or a safe power supply pays off here |
| **N nodes observed only through this node** | A critical node, open. The entry offers the traceroute that settles the question |
| **… carries X % of the connections in the mesh** | A load-bearing node from 10 % |
| **Groups without a known radio path to you** | Nodes that hear each other, but to which no path from your node was observed |
| **Nodes lie beyond the hop limit** | Over the known links more relays would be needed than your node allows |
| **Nodes arrived only over MQTT** | No radio path to you is confirmed for them |
| **Only N of M nodes heard have a known radio link** | The structure figures only speak about this part. Traceroutes to single nodes or the data of the Hesse map fill the gaps |
| **Your own node has no position** | Its radio links are missing on the map. The entry offers **Set the site** |

If an entry suggests a traceroute and you start it, the entry shows the state at once instead of the button: running, answered or no answer. That holds for 24 hours.

## Looking at a node

A click on a node fills the **Selection** panel:

* Name, id, role and how the node was heard
* The accuracy of its position. Coordinates are not shown there
* What the node carries, if it counts among the load-bearing nodes
* The antenna on record: type, gain, height, for directional antennas beam width and heading
* The number of relays to your node
* **Known links:** every link with direction, SNR, source and age

Below that are the buttons:

| Button | Effect |
|---|---|
| **Node info** | Opens the node info window |
| **Traceroute** | Opens the traceroute to this node |
| **Simulate failure** | Takes the node out of the network, see [Simulating a failure](#simulating-a-failure) |
| **Set the site** | Sets the site by hand, see [Nodes without a position](#nodes-without-a-position) |
| **Enter antenna …** | Records height and gain, see [Antenna data](#antenna-data) |
| **Request position** | Only for nodes without a position: sends a single request over the radio |

With several nodes selected the panel lists them and offers **Simulate their joint failure** and **Clear the selection**, with exactly two nodes also **Plan a connection**.

Where several nodes stand on exactly the same point, the click first asks which one is meant. That happens often: reduced position precision puts all nodes of a grid cell onto the same coordinates. On the map the point then carries one name and the number of the other nodes, for example “MHR7 +2”. On top is the selected node, otherwise a critical one, otherwise the one with the most links.

## Layer Topology

The basic view: all observed radio links with SNR reserve, direction and age. Here you see where the mesh is dense and where it hangs on single links. With a node selected its links stand out and the rest fades.

## Layer Critical infrastructure

The layer shows which nodes the mesh hangs on. You reach it with the button or with a click on the tile **Critical nodes**.

<img alt="Meshhessen Client – layer Critical infrastructure: critical nodes with the areas that depend on them, violet rings at load-bearing nodes and the list of critical nodes on the right" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-critical.png" />

* Every critical node shows the area that hangs on it and next to it the number of dependent nodes. Red and solid means confirmed, yellow and dashed means open
* Every node belongs to one area only: if a critical node lies behind another one, its nodes count for the nearer one. The number still states the whole dependency
* If almost everything you see hangs on a single node, that is your own access to the mesh. It keeps ring and number but gets no area
* Violet rings mark the load-bearing nodes with their share. A node in a router role below the threshold carries a thin dotted ring
* The **Selection** panel first lists the critical nodes, the confirmed ones first, and below them the load-bearing ones. A click on an entry plays through its failure

### Critical, confirmed, open

| Term | Meaning |
|---|---|
| **Critical node** | If it fails, at least two other nodes lose their known radio path. A single leaf behind a node is the edge of the mesh and not a weak point |
| **Confirmed** | At least half of the dependent nodes report their neighbours themselves and name no other path. Then the missing alternative says something |
| **Open** | Who else hears the dependent nodes was never reported. A traceroute only yields the one path a packet took. The entry therefore offers the traceroute that settles the question |

### Load-bearing nodes

Critical and load-bearing are two different things. A node is critical when others hang on it entirely. In a dense mesh that often does not apply to the routers on the hills, because almost always some path remains. They carry the network all the same: without them a packet needs more relays than the hop limit allows and no longer arrives. The observatory measures that separately.

<img alt="Meshhessen Client – list of the load-bearing nodes with their share of the connections and their role" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-load-bearing.png" />

* **What a node carries:** the client counts all pairs of nodes that reach each other within the hop limit, and counts again without the node. The share of the pairs that no longer come together is what it carries
* A node counts as **load-bearing** from 3 % of the connections. From 10 % it appears as a warning under "Needs attention". Groups from twelve nodes are looked at
* **Hop limit:** the computation uses the value you choose at the top of the window, from 3 to 7. The default is 3, the default of the firmware, because the client does not know the hop limit of the other nodes. Your own hop limit says nothing about it: with 7 every detour is allowed and hardly any node carries anything. The choice shows how the picture changes with every further hop
* **Router roles:** nodes in the roles Router, Router Late and Repeater are always in the list, with what they carry. Their operator set them up as infrastructure: they relay every packet, while every other role drops its relay as soon as it hears another one. Client Base does that only for its favourites and does not count as a router here. The role alone does not make a node load-bearing, and a load-bearing node need not be a router
* The threshold of 3 % was chosen on the mesh in Hesse and is therefore a starting value

### Simulating a failure

**Simulate failure** takes the selected node out of the network and shows the consequence. Nothing is sent.

<img alt="Meshhessen Client – simulated failure of a router: red the nodes without a known radio path, yellow the nodes beyond the hop limit, on the right the result in words" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-failure.png" />

1. Select a node and press **Simulate failure**. On the layer Critical infrastructure a click on a critical node is enough
2. **Red** are the nodes that lose their known radio path. Their area is hatched in red with a solid edge
3. **Yellow** are the nodes that stay connected, but only over more relays than the chosen hop limit allows. Their area is dashed
4. The **Selection** panel states the numbers, the affected nodes and whether the result is confirmed
5. **End simulation** restores the picture

* **Hop limit:** set another hop limit at the top and see how the yellow area changes
* **Your own node** can fail as well. The view is then taken from the best-connected node that remains
* **Several nodes:** nodes selected with Ctrl+click fail together through **Simulate their joint failure**. That shows what two nodes carry together even when each of them can be replaced on its own

## Layer Coverage

The layer shows the **computed** coverage of a node as a surface and next to it its **measured** links as lines. The two stand apart: the surface is a computation, the lines are observation.

<img alt="Meshhessen Client – computed coverage of a router on a hill: green surface plausible, yellow surface possible, plus the measured links as lines" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-coverage.png" />

* The layer starts with your own node. A click selects another one, Ctrl+click several for a joint surface
* Green means plausible, yellow possible. Both areas have a line as their edge
* Towards the rim of the computation the surface fades: that is where the computation ends, not the signal. It reaches a little beyond the farthest partner of a node, at least 30 and at most 110 km
* The **Selection** panel states the areas in km², the antenna the computation used and what the client aligned with measurements

### Three classes instead of a level

Coverage and planning compute with distance and terrain. The model was checked against the observed links of the mesh in Hesse: it reliably ranks real links ahead of other pairs, but it cannot predict the SNR of a link. The result is therefore one of three classes and never a level:

| Class | Meaning |
|---|---|
| **plausible** | Half of all observed links lie in this range, but only every twelfth pair of nodes |
| **possible** | Links occur here, but far more rarely |
| **unlikely** | Only about every hundredth pair was observed here |

### Alignment with measurements

If a node has at least three measured links to nodes with an exact position, the client aligns its surface with them and says what it did.

* **First the height of the site:** a blurred position puts the node somewhere in its grid cell, often on a slope below the real site, and the model then sees a hill in every link. If a higher antenna explains the links better by at least 6 dB, the client computes with the lowest height that is enough for that, up to 130 m
* **Then the reach:** if the better half of the links still lies beyond "plausible", it shifts the surface by that amount, by 12 dB at most
* A node is never computed worse than the model by this

### Directional antennas

If an antenna is on record as directional with beam width and heading, its gain counts in full only in the main direction. A selected node shows its sector as a wedge on the map.

<img alt="Meshhessen Client – coverage of a node with a directional antenna: the wedge shows beam width and heading, the surface reaches farthest in the main direction" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-directional.png" />

* To the side the gain falls off: by 3 dB at half the beam width, by 12 dB at the full beam width
* To the back the client computes with 15 to 25 dB less, depending on the beam width: 15 dB from 90°, 25 dB at 30° and narrower
* This applies to the surface, to the links of the planning and to the alignment with measurements, at both ends of a link
* If the antenna of a planned node points at a slope, the result says so. The surface then does not follow the wedge
* Side lobes and the influence of mast or wall are not contained in two numbers. Without a heading the client computes all around

## Layer Planning

The planning answers two questions: what does a node at this site bring? And which sites connect two nodes? A band above the map names the next step each time. Nothing is sent, planned nodes exist only in this window.

### Planning a node

<img alt="Meshhessen Client – layer Planning: planned node with an antenna at 22 m, computed coverage and links to the nodes around it, on the right antenna height, gain, role, transmit power, cable, forest and buildings" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-planning.png" />

1. Switch to the layer **Planning**
2. Click on the map. The planned node now stands there with its surface and the computed links
3. Set on the right what you want to put up. Every change computes again
4. Read the result in the panel below

| Setting | Choice | Note |
|---|---|---|
| **Antenna height above ground** | 2 to 40 m, default 2 m | A node in the field rarely hangs higher. From 20 m the antenna counts as above the tree crowns |
| **Antenna gain** | 2, 3, 5, 8, 10 or 13 dBi, default 2 dBi | 2 to 3 dBi match a common rod antenna |
| **Role** | Router, Client, Client Mute | Client Mute does not relay and therefore changes nothing about how others are reached |
| **Directional antenna** | Beam width 30, 45, 60, 90 or 120°, heading in steps of 5° | The wedge on the map shows the sector |
| **Transmit power** | 14, 17, 20, 22 or 27 dBm, default 22 dBm | Every dB shifts the margin by one dB |
| **Cable** | 0, 1, 2, 3 or 5 dB | The loss between radio and antenna |
| **Count forest from the map** | on or off | Switch it off for a clearing the map does not know, for example |
| **Count buildings from the map** | on or off | Buildings around the site shadow the antenna as long as it is below the roofs |

Below the settings are the coordinates of the site. **Copy coordinates** puts them on the clipboard as decimal degrees, **Remove the plan** takes the node away again.

**The result** states:

<img alt="Meshhessen Client – result of a planned node: number of plausible and possible links, areas, link budget and the links with distance, class and margin" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-planning-result.png" />

* How many links are plausible and how many possible
* How many nodes become **newly reachable** from your node and which nodes are **no longer critical** because of it. Only the plausible links enter this comparison
* The areas in km², whether forest or buildings count at the site, and the link budget
* Every computed link with distance, class and margin. "coarse position" marks partners whose position is blurred
* Which terrain the computation was based on

### Connecting two nodes

You name two nodes, the client looks for the chains of nodes that would connect them. It makes three proposals, like a car navigation system, where the corridor allows it.

<img alt="Meshhessen Client – planned connection between two nodes: a chain of one new site and one existing node, the coverage of the chain as a surface, the proposals on the right" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-route.png" />

1. On the layer Planning press **Connect two nodes …**
2. Click the first node, then the second. The band above the map leads through the two clicks, **Esc** cancels
3. The client computes and shows the proposals. The first one is selected and drawn on the map
4. A click on another proposal shows its chain

It works the same way with Ctrl+click on two nodes and **Plan a connection**.

| Proposal | What it prefers |
|---|---|
| **Fewest new nodes** | As few new sites as possible, existing nodes are used along the way |
| **Largest margin** | Every computed link with as much margin as possible, for at most two nodes more |
| **Without existing nodes** | A chain of its own that relies on nobody else's node |
| **Other sites** | A way around, until there are three proposals |

<img alt="Meshhessen Client – panel of a planned connection: the two ends with their antenna, the settings of the new nodes and three proposals with the number of new nodes, relays, length and margin" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-route-proposals.png" />

**What the panel shows:**

* **The connection at the top:** the distance as the crow flies and how the model rates the direct link. Below it the two ends with the antenna the computation uses. If there is no entry, the client assumes 2 m and 2 dBi and says so. A click on the line leads to the node, where the antenna can be entered
* **New nodes:** antenna height, gain, transmit power, cable and whether forest and buildings count. The defaults are 2 m and 2 dBi. A change computes the connection again. The same values apply to a single planned node
* **Per proposal:** the number of new nodes, the relays, the total length and the margin of the weakest computed link
* **The selected proposal** lists every link with length, class and margin and every site with coordinates and ground height. Observed links between existing nodes are shown in blue with their SNR. Existing nodes of the chain carry the addition "exists already"
* **Copy coordinates** takes the whole chain, from end to end, new sites and existing nodes

**On the map:** new sites are diamonds with the number from the list. Computed links are green when they are plausible and yellow when they are only possible. Observed links are blue. The coverage of all nodes between the two ends appears as a surface on its own, existing nodes of the chain are highlighted.

**Good to know:**

* A planned connection stays until you take it away with **Remove the planned connection**. A click beside it only leads back to it
* New sites are the highest points of a grid over the corridor between the two nodes. That is a preselection by terrain and forest, not a checked building site
* Between existing nodes only observed links count. The client does not assume a link nobody has seen
* If a proposal needs more relays than the chosen hop limit allows, it says so
* If there is no chain of plausible links throughout, the client shows chains with links of the class "possible" and says so
* **How the ways around come about:** the client closes what the proposals so far run over and searches again. First it closes only the surroundings of their new sites, then also the existing nodes they use. If no further plausible chain is found that way, it shows one with links of the class "possible" and marks it
* **Fewer than three proposals** only occur when there is no further chain in the corridor, or when the direct link already carries. The panel then says why
* **Buildings** count at new sites by the land-use class of the map: in residential and commercial areas a site loses up to 20 dB below the roofs. Single buildings are only computed for a single planned node

### Margin and link budget

**Margin** means: dB above the limit where links end in practice. At 0 dB hardly any link comes about, from +15 dB it counts as plausible. The margin is an estimate, not a measured level and not a promise.

* The margin takes in the transmit power and cable loss of the new nodes, the antenna gains and the sensitivity of your node's modem setting
* A link has to carry in both directions: more power at one end only does not help it, less does harm
* Existing nodes are computed with 22 dBm, because the client does not know their setting
* The path loss behind it is not the free-space value of a textbook. That would leave dozens of dB on links that do not exist in the observed mesh. The margin therefore rests on the model that was fitted to observed links. The structure of the budget follows the [Meshtastic Site Planner](https://github.com/meshtastic/meshtastic-site-planner)

### Terrain, forest and buildings

**Fine terrain for the planning.** A planned node and a planned connection compute with the finest terrain the tile server has for the area. The result names the source.

| Terrain | Area | Kind |
|---|---|---|
| **ATKIS-DGM1** | Hesse | Ground model of the state survey, the bare ground |
| **Copernicus, 30 m** | Germany, Austria, Switzerland | Surface model |
| **SRTM, 90 m** | where both are missing, and for the existing mesh | Surface model |

The existing mesh stays on the 90 m grid: with blurred positions finer terrain changes nothing there, a probe has shown that. For planned sites it does: of nine chains planned on 90 m, five lost margin on 30 m, two of them 15 and 19 dB.

**Forest counts at planned sites.** The client reads from the vector map whether a planned site stands in a forest.

* With the antenna below 20 m it loses up to 29 dB depending on the direction: much where the path runs far through the trees, little towards a near forest edge
* From 20 m it counts as above the tree crowns and the loss goes. Tree heights are not in the map, the 20 m are an assumption
* For existing nodes forest does not count: their position is often blurred, and their links are measured

The picture shows the same site in a forest twice: on the left with the antenna at 12 m below the crowns, on the right at 22 m above them.

<img alt="Meshhessen Client – the same planned site in a forest with an antenna height of 12 m and of 22 m: below the tree crowns a small surface remains, above them the coverage reaches far" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-forest.png" />

**Ground model and forest.** Copernicus and SRTM are surface models, the tree crowns are partly contained in the height there. The ground model shows the bare ground. So that a wooded ridge does not count too low on it, the client puts the forest between the ends of a link on top of the ground model as 20 m of terrain. Within 400 m of an end it does not: there the forest already counts through the loss at the site.

**Buildings count at planned sites.** If a planned node stands between houses, they shadow the antenna as long as it is below the roofs. The client loads the buildings of the map within 1 km of the site and computes by direction.

<img alt="Meshhessen Client – the same planned site in a town with an antenna height of 2 m and of 30 m: below the roofs a small surface remains, above them the coverage reaches the router on the hill" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-buildings.png" />

The result says what the computation rests on:

<img alt="Meshhessen Client – result of a planned node between buildings: loss by direction, number of clear directions and the share of buildings without a height on record" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-buildings-result.png" />

* **How much:** the diffraction over the roof edge that rises highest into the view of the antenna, 20 dB at most. In a town a signal also arrives by reflection and along the streets, hence the limit
* **By direction:** across a square, a river or along a street the way is clear. A tower narrower than five degrees shadows only its share
* **Elevation angle:** a roof counts with what it rises above the path to the other station. Towards a node at the same height, the row of houses 300 m away hides the horizon. Towards a router on a hill it lies below the path
* **On a building:** if the site lies on a footprint, the client compares the antenna height with the height of the building. Below it the antenna counts as shadowed all around. For an antenna on the roof set the height above the height of the building, the result names it
* **Building heights** come from OpenStreetMap, and they are often missing there: in the centre of Wiesbaden only about a sixth of the building area has a height, in the banking quarter of Frankfurt half of it. For buildings without a height the client takes the usual height of the buildings around that do have one, between 9 and 22 m. Where there are too few of those as well, 9 m counts. The result states the share and the value
* **Slopes:** where the ground model is available, that is in Hesse, the client takes the terrain height under the buildings into account. A site on a slope then looks over the roofs below it
* **Without building data** the client computes by the land-use class of the map: roofs of 9 m in residential areas, 15 m in commerce and industry. The connection planning computes that way as well
* **For existing nodes** buildings do not count. Their position is often blurred, their links are measured, and the model was fitted to links of nodes that mostly stand in towns themselves
* **What is missing:** street canyons, reflections and the shape of the roofs. The switch **Count buildings from the map** takes the buildings out

## Nodes without a position

Nodes without a known position are not on the map. A node placed next to a neighbour would look like a site, and many of them make the map unreadable. They still count in every evaluation.

<img alt="Meshhessen Client – list of the nodes without a position and the panel of such a node with the buttons Request position, Set the site and Enter antenna" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-unlocated.png" />

The note **nodes without a position · show the list** at the bottom left of the map opens their list. A click on an entry shows the node. There are three ways to a position there:

* **Request position** sends the node a single request over the radio, only on your click. The state then stands in the panel: requested, or no answer after three minutes. A node only answers if it has a position and shares it on the channel. When the answer arrives, the node is on the map shortly after
* **Switch on the online source:** if the Hesse map knows the node, the client takes its position from there
* **Set the site**, if you know where it stands: press the button, click on the map. The set site outranks every reported position and counts as exact. It is stored only locally in `telemetry.db` and sent nowhere. **Remove the set site** takes it back

If your **own node** has no position, its radio links are missing on the map. "Needs attention" names that and offers **Set the site**. Otherwise the observatory takes the position the device currently reports for your own node.

## Antenna data

Antenna height and gain have a say in every computation. The client takes them in this order:

1. What you entered at the node
2. Otherwise the entry of the Hesse map
3. Otherwise 2 m and 2 dBi. That is a node in the field with a common rod antenna

The same assumption applies to the other station of the coverage. Buildings count only around a planned site.

<img alt="Meshhessen Client – entering an antenna: fields for height above ground and gain at the selected node" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-antenna-form.png" />

* **Enter antenna …** at the selected node opens two fields: height above ground from 0 to 300 m and gain from −10 to 30 dBi. **Save** stores the entry, **Remove the entry** takes it back
* The entry holds in this client only and outranks the one of the map. Type and heading of a directional antenna still come from the map
* The Hesse map supplies antennas for MQTT gateways and for nodes whose owners entered them there: type, gain, height and mounting place, for directional antennas beam width and heading
* **Your new nodes** are set in the planning, not here

## Data of the Hesse map, on request

In the footer of the window an online source can be switched on: the node file of map.meshhessen.de. It is off until you switch it on, and the client asks first.

* **Reach:** Hesse, more exactly everything that reaches the MQTT systems in Hesse. For other regions it brings nothing
* **What is loaded:** names, roles and positions of the nodes there and the list "who hears whom" with SNR. The links come from NeighborInfo, traceroutes and direct reception at a gateway. On top of that comes the antenna list of the map, a single request per download. A new or changed entry therefore arrives with the next download
* **What is sent:** nothing but the request itself, about every 30 minutes. The client does not connect to MQTT. **Load now** fetches the data at once
* **Where it ends up:** in tables of its own in `telemetry.db`, up to 90 days after it was last seen. The data only appears in the observatory. "Direct connection", the real RF neighbours and the Net LEDs stay with your own recordings
* **On the map:** links that only the online source knows are dashed. Nodes the client has never heard itself are grey
* **Switching off:** ends the downloads and hides the map data. Nothing is deleted: when you switch it on again it is back at once, together with the collected history, and the client does not ask again
* **Deleting** is a button of its own: **Delete stored map data …** appears while the source is off and asks first

## Limits

* **Observed is not complete.** A missing link only means that nobody reported it. That is why the window separates confirmed from open
* **Blurred positions** are the largest source of error in the computation. From about 1.5 km of blur practically only the distance counts. The planning states how many nodes that affects
* **Buildings and forest** count only at planned sites. Building heights are often missing in the map and are then estimated
* **Without terrain data** for the area the client computes with the distance only and says so
* **Classes and margin** are estimates from a model that ranks links well. It promises no level
* **Sites of the connection planning** are a preselection. Whether a mast may stand there and whether there is power, the map does not know

## Frequently asked questions

**Why is a router on a hill not among the critical nodes?**
Because in a dense mesh another path almost always remains. Critical means: others lose their radio path entirely. What such a router does for the mesh shows in the list of load-bearing nodes and in the failure simulation with hop limit 3.

**Why is my node not on the map?**
It has no known position. Look at the list **nodes without a position** and set the site or request the position.

**An antenna is entered on the Hesse map, but the observatory does not show it.**
The antenna list arrives with the next download. **Load now** in the footer of the window fetches it at once.

**The surface of a directional antenna does not follow the wedge.**
Then terrain is in the way. For a planned node the result says so. The wedge shows the antenna, the surface shows what terrain and antenna leave together.

**My planned node in a town reaches almost nothing.**
At 2 m between houses that is to be expected: up to 20 dB less in every direction. Set the antenna height above the roofs and see how the surface opens up. If the site lies on a building, the result names its height.

**Why does the planning compute with 2 m?**
Because a node in the field rarely hangs higher, and an assumption of 10 m would flatter the result. If you know the height, set it: for new nodes in the planning, for existing ones through **Enter antenna …**.

**The message "Radio contact lost" stays after an answered traceroute.**
It becomes the note "can only be reached over other nodes now". The node is running, but it is still not heard directly. Once your node hears it directly again, the entry goes away.

**Is anything sent for the observatory?**
Only on a click: a traceroute or a position request. The online source is a request on the internet, no radio traffic and no MQTT.
