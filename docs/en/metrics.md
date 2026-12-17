<!-- Deliberately duplicated from docs/index.html (#telemetry) — the explainer
     lives on the website AND in the handbook. Keep both in sync. -->
# 📈 Understanding the Values

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/messwerte/)

The Meshhessen Client stores all received telemetry data in a local SQLite database and analyses it automatically. Open the analysis window for any node via the node context menu → *Telemetry*; the LED indicators in the main window give you an at-a-glance overview. This chapter explains **what the numbers mean** — where to find them in the client is covered in [Telemetry & radio analysis](telemetry.md).

## 📶 Signal analysis: SNR & RSSI

### SNR – signal-to-noise ratio

Shows how strong the wanted signal is compared with the noise. Thanks to spreading, LoRa decodes signals below the noise floor. How far below depends on the spreading factor of the modem preset: down to −7.5 dB on ShortFast, down to −17.5 dB on LongFast (table under [Hop cost](#hop-cost)). An SNR value alone therefore says little. What counts is the **reserve above the decoding limit**, and that is how the client rates every SNR: in the node list, on the tiles, on messages and in the telemetry window. It takes the preset from the configuration of the connected node; until that has arrived it assumes LongFast.

| Reserve above the decoding limit | Rating | Colour |
|---|---|---|
| 15 dB and more | Very good | 🟢 green |
| 10 to below 15 dB | Good | 🟢 light green |
| 5 to below 10 dB | Sufficient | 🟡 yellow |
| 0 to below 5 dB | Marginal, packet loss likely | 🟠 orange |
| below 0 dB | Below the nominal decoding limit | 🔴 red |

The same reception at −8 dB is a different thing on each preset:

| Preset | Decoding limit | Reserve at −8 dB | Rating |
|---|---|---|---|
| ShortFast | −7.5 dB | −0.5 dB | below the limit |
| ShortSlow | −10 dB | 2 dB | marginal |
| MediumFast | −12.5 dB | 4.5 dB | marginal |
| MediumSlow | −15 dB | 7 dB | sufficient |
| LongFast | −17.5 dB | 9.5 dB | sufficient |
| LongSlow | −20 dB | 12 dB | good |

The steps are rules of thumb, not guaranteed reception rates. The decoding limits are typical values from the data sheet of the radio chip and not a sharp edge; a single packet can still arrive slightly below them. Colours and steps always follow the current radio settings of the connected node, also for older readings in charts and tables.

### RSSI – received signal strength

The received level of a packet in dBm as the radio chip reports it. Depending on the chip and its measuring method, noise and interference enter into the value. A high RSSI alone therefore does not mean good reception: next to a strong interferer the RSSI can be high and the SNR still poor. Only RSSI and SNR together give the picture.

* 🟢 **> −100 dBm** – Good
* 🟡 **−100 to −115 dBm** – Marginal
* 🔴 **< −115 dBm** – Weak

These are rules of thumb as well. Where the reception limit lies depends on bandwidth, spreading factor and receiver.

### Signal trend

For every directly heard neighbour the client estimates two trends: short-term in dB per hour (default: 6 hours) and long-term in dB per day (default: 7 days). A negative trend indicates a deteriorating link – e.g. due to changing weather or new obstructions.

* 🟢 **▲ Rising** – Signal improving
* 🟡 **→ Stable** – No significant trend
* 🔴 **▼ Falling** – Signal deteriorating

How it is calculated:

* **Direct reception only.** For a relayed packet the radio measures the last relay, not the sender. Such packets and everything that came over MQTT are left out
* **Medians instead of single readings.** The SNR of a link scatters by several dB from packet to packet, and a node often sends two or three packets within seconds. So the series is first reduced to one median per half hour (short) or per six hours (long); the slope is the median of all pairwise slopes (Theil–Sen), which single outliers hardly distort
* **A trend needs data spread over the window.** Short: at least five receptions in three half hours across a quarter of the window. Long: at least eight receptions in four sections across a third of the window. Otherwise there is no statement for this neighbour
* **"Falling" means several dB.** The SNR of a link scatters by 1 to 2 dB within six hours on its own. Short-term a neighbour only counts as falling when it loses 6 dB across the window (with 6 hours: 1 dB per hour); long-term from 0.25 dB per day
* **The trend only sees packets that arrive.** When a link gets worse, the weak packets are lost first, and what still comes through are the strong ones. The median SNR then stays level or even rises while the link collapses. So the client also keeps track of how often it heard each neighbour in the last 24 hours and compares that with the neighbour's usual share of all direct receptions. If a neighbour is below 30 % of it, the tooltip of the Nbrs LED names it as "heard less often than usual". That is a hint and colours no LED: the neighbour may also have changed its sending intervals or be switched off

## 🔋 Battery & voltage

### Battery level (%)

* 🟢 **> 50 %** – Good
* 🟡 **20 – 50 %** – Medium
* 🔴 **< 20 %** – Low, charge soon

### Night-time drop

How many percentage points of battery the node loses overnight (no solar charging). The value depends on two things: the current draw and the size of the battery. 100 mA over twelve hours is 1.2 Ah. On a 3 Ah battery that is 40 %, on 30 Ah it is 4 %. A high night drop therefore does not prove an elevated idle current, the battery may simply be small. The steps are a rule of thumb for common solar nodes:

* 🟢 **< 5 %** – Unremarkable
* 🟡 **5 – 15 %** – Elevated
* 🔴 **> 15 %** – High: check consumption and battery size

Depending on the hardware, the firmware estimates the battery level from the voltage. With LiFePO4 batteries that is inaccurate because of the flat discharge curve: the value stays high for a long time and then drops quickly.

### Voltage (V)

Raw battery voltage in volts. Typical LiPo values: 4.2 V = fully charged, 3.7 V = nominal, about 3.2 V = lower operating limit of many devices. This applies to LiPo and Li-ion cells; a LiFePO4 cell has a nominal voltage of 3.2 V and is full at about 3.65 V. Solar nodes show significantly higher voltage during the day.

## 📡 Channel utilization

Channel utilization shows for what percentage of the time the **physical LoRa radio channel** was occupied, as seen by the reporting radio. It includes the node's own transmissions, validly received packets and bad receptions, so interference and foreign signals on the frequency as well. The value belongs to the radio frequency, not to a single Meshtastic channel: all channels with the same radio settings share this capacity, a private channel and the Meshhessen channel the same one. High channel utilization increases the probability of collisions and packet loss. The mesh health score takes your own node and its directly heard neighbours, each with its latest reading from the past 3 hours; the tooltip names the five highest. From 25 % on the firmware itself holds back telemetry and position packets, and there the deduction in the mesh health score is full.

| Utilization | Rating | Recommendation |
|---|---|---|
| 0 – 10 % | 🟢 Excellent | Plenty of capacity free, no action needed |
| 10 – 25 % | 🟢 Good | Normal, healthy mesh |
| 25 – 50 % | 🟡 Elevated | Lengthen the intervals for position and telemetry. A faster modem preset only together across the whole mesh |
| > 50 % | 🔴 Critical | Many packet losses expected; reduce telemetry intervals and broadcasts |

## 🔀 Routing & path stability

### Hop count

How often a packet was forwarded by relay nodes (Meshtastic counting: **direct = 0 hops**; the number of radio legs is hops + 1). Every forward adds latency and airtime.

* 🟢 **0 hops** – Direct link, optimal
* 🟢 **1–2 hops** – Normal
* 🟡 **3–5 hops** – High, heavy airtime use
* 🔴 **6–7 hops** – Maximum, very inefficient

### Path changes

The share of consecutive traceroutes to the same destination that took a different way back, for example "3 of 12 (25 %)". An unknown hop does not count as a change. The share does not depend on whether the traceroutes ran within minutes or spread over days.

A changing path is not a fault on a Meshtastic network: which relay forwards a packet first is decided anew for every packet. So the share only enters the rating with a small weight, and only from four comparisons on.

### Hop cost

A value between 0 and 1 from the SNR readings that traceroutes measured on the individual radio links, on the way out and on the way back. What counts is the **reserve above the decoding limit**: below that limit a receiver can usually no longer read the signal. It is a typical value and not a sharp edge, and it depends on the modem preset.

| Preset | Spreading factor | Decoding limit |
|---|---|---|
| ShortTurbo, ShortFast, NarrowFast, TinyFast | SF7 | −7.5 dB |
| ShortSlow, NarrowSlow, TinySlow | SF8 | −10 dB |
| MediumFast, MediumTurbo, LiteFast | SF9 | −12.5 dB |
| MediumSlow, LiteSlow | SF10 | −15 dB |
| LongFast, LongModerate, LongTurbo | SF11 | −17.5 dB |
| LongSlow *(deprecated since firmware 2.7)* | SF12 | −20 dB |

The Lite, Narrow and Tiny presets belong to regions with narrow channels, for example EU_866 and the amateur radio bands. The decoding limit depends on the spreading factor only, not on the bandwidth.

A median of −5 dB is a solid link with 12.5 dB of reserve on LongFast, and a tight one with 5 dB of reserve on ShortSlow. The client takes the preset from the configuration of the connected node.

* 70 % of the hop cost: the reserve. From 15 dB of reserve on it is 0, at the limit it is 1
* 30 %: how much the SNR of one and the same link varies from traceroute to traceroute

## 👥 Neighbors

Shows all nodes that the selected node hears directly (0 hops, no relay). Per neighbor the SNR of the direct link and its trend over time are displayed. Many stable neighbors indicate good integration into the mesh. Few neighbors can be a matter of range, but just as well of few nodes standing in the area. Unstable neighbors rather point to tight radio links.

The list shows the **receive direction**: a node can hear a strong router well without the router hearing it. Good reception therefore does not yet mean good reachability. Whether a link carries in both directions is shown by the "real RF neighbors" in the [telemetry window](telemetry.md) with the SNR in both directions. The opposite direction counts as proven when the neighbor names the node in its NeighborInfo packets or a traceroute measured it.

## ⏱️ Airtime

The client shows two values that the node's firmware reports itself: the **channel utilization** (see above) and the **own transmit airtime** (Air Util TX), the share of the last hour in which the node transmitted. Both are measured, not estimated. The firmware does not report a receive time as a value of its own, it is part of the channel utilization. Nodes with high transmit airtime increase channel utilization for all nodes in range. Telemetry intervals and broadcast frequency should be adjusted accordingly.

## 📻 Your own radio ("Radio" LED)

The firmware keeps count of how its radio is doing (LocalStats). The client fetches these counters from your own node right after connecting and then every five minutes. The request stays inside the node and costs no airtime. The "Radio" LED evaluates the last three hours:

| Value | Meaning | 🟡 Yellow | 🔴 Red |
|---|---|---|---|
| **Bad packets** | Share of received packets the firmware counts as bad: checksum errors, damaged packet headers and packets that violate the protocol. Collisions and interference drive it up. In our long-term recordings even well-working sites sat around 20 %; the value depends on site and device | above 30 % | above 40 % |
| **Noise floor** | Level on the empty channel, compared with this node's usual value | 4 dB above | 8 dB above |
| **Dropped transmissions** | Packets the radio could not get out | from the first | – |
| **Own transmit airtime** | Share of the hour your own node was transmitting, against the duty-cycle limit of the region (Meshtastic region EU_868, 869.4 to 869.65 MHz: 10 %) | from half the limit | from 90 % of the limit |

The tooltip adds two values without a rating:

* **Heard more than once:** the same packet arrived over several relays. That shows several relays are in reach. A high share also means that the mesh relays more than needed, for example through many nodes in router roles; that costs airtime
* **Cancelled relays:** the node wanted to relay a packet and another one was faster. For the router roles the counter always stays at zero, because they do not wait for others. Zero there does not mean that no other relays are around

From half the duty-cycle limit on the firmware itself holds back telemetry and position packets. What is rated is the distance to the legal limit, not the job of the node: a central relay transmits a lot because it relays, and that is no fault of the device. Not every firmware reports the noise floor: in the test it came with 2.8.1 and 2.8.3, not with 2.7.21. Without it this part stays empty.

## 🔧 "Net:" LED strip – quick reference

The **"Net:"** strip in the main window rates the radio surroundings of the node the client is connected to right now. If you use several devices of your own: what another device heard does not count, and after changing the device the LEDs take a while to fill again. ST-SNR, LT-SNR and Nbrs rest on the directly heard neighbours (see [Signal trend](#signal-trend)); grey there means: fewer than two neighbours with enough data.

<img alt="Meshhessen Client – the Net LED strip with the tooltips of the path LED, the radio LED and the Mesh Health score with its data coverage" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/net-leds.png" />

| LED | 🟢 Green | 🟡 Yellow | 🔴 Red | ⚪ Grey |
|---|---|---|---|---|
| ST-SNR *(short-term SNR, 6 h)* | No common drop | At least a quarter of the neighbours lose 6 dB | At least two neighbours and 40 % lose 6 dB at once (common cause, often effects of the weather) | Too few neighbours with recent data |
| LT-SNR *(long-term SNR, 7 days)* | No common downward trend | Median below −0.5 dB/day and at least 60 % of the neighbours falling | Median below −1 dB/day and at least 75 % falling | Too few neighbours with data |
| Nbrs *(single neighbours)* | No neighbour stands out | One neighbour loses 9 dB and 5 dB more than the others | Two or more, or more than a quarter of the neighbours | Too few neighbours with recent data |
| Path *(paths from your own traceroutes)* | Links with reserve | Little reserve or changing paths | Links close to the decoding limit | No traceroute in the window |
| Radio *(your own radio)* | Everything within the usual range | See the table above | See the table above | No report from the radio yet |
| Mesh Health *(score 0–100 %)* | above 70 % | 40 to 70 % | below 40 % | No part has data |

The **ST-SNR** LED was called "Weather/ST" up to version 1.7.4.2. It measures no weather but whether the short-term SNR of several neighbours falls at the same time. Effects of the weather are one of several causes; your own antenna, a plug or an interferer are possible just as well.

**New radio settings, new analysis period.** When the node gets another region, another modem preset or another frequency, it hears a different radio environment afterwards: the SNR of the same link changes with the bandwidth, the decoding limit with the spreading factor, and after a preset change it is a different mesh. The client remembers the radio settings per own node and, for the LEDs, only evaluates what was recorded since the last change. After a change the LEDs turn grey and fill up again, and the Mesh Health tooltip names the moment. Charts and tables keep showing the whole history.

**Antenna or interferer?** When LT-SNR turns yellow or red, the tooltip names an **indication of the cause**, not a diagnosis:

| Observation | Points to | What it does not rule out |
|---|---|---|
| SNR falls, the noise floor rose over the same period | An interferer nearby: the neighbours are as loud as before, the surroundings got louder | A receiver fault that raises the noise |
| SNR falls, the noise floor is unchanged | Your own side or the path: antenna, cable, plug, position | Vegetation or buildings in the path, changed propagation, frequency offset, changes at several remote stations at once |
| No noise floor reading | Nothing | Everything |

The client knows the noise floor only at the moments the radio reported it. Interference that comes and goes between two reports stays invisible.

**Mesh Health** consists of six parts:

| Part | Weight | Full deduction at |
|---|---|---|
| Hop cost | 25 % | links at the decoding limit |
| Path changes | 5 % | every traceroute takes a different path |
| Reception rate | 25 % | radio silence |
| Channel utilization | 20 % | 25 %, from there the firmware holds packets back |
| Radio | 15 % | 40 % bad packets or 8 dB more noise floor |
| Own transmit airtime | 10 % | duty-cycle limit reached |

A part without data does not count as "perfect"; the score is formed from the remaining parts. That is why the **data coverage** stands next to the score: the share of the weight that has readings behind it. With only channel utilization and radio it is 35 %. "Mesh Health 94 % · data coverage 35 %" says far less than the same score with full coverage. In the LED strip the coverage is shown small next to the score as long as a part is missing; the tooltip names the missing parts.

The data coverage says which parts have data, not how much. So the tooltip also names the **data basis**: over how many days the node has been recorded, how many direct neighbours the window holds, and for the single parts the number of readings. 94 % from one day with two neighbours is something else than 94 % from 80 days with thirty.

Two things to put the score into perspective:

* **The score describes the radio surroundings the connected node observes**, not the state of the whole mesh. Another site arrives at a different score for the same mesh
* **The parts are related.** A busy channel raises the channel utilization, the share of bad packets and often your own airtime as well. A single cause then pulls the score down in several places. That is intended, because it hits the node several times too; but the score is not a measure made of independent parts

The **reception rate** compares the packets received by radio in the last two hours with the usual value for the day or the night. The usual value is the median over the hours in which the client was recording; hours in which it was not running do not thin it out, and a break between two sessions does not count as silence. What the MQTT broker delivered does not count. Down to 70 % of the usual value nothing is deducted, because the rate varies that much on its own. Shortly after connecting and shortly after sunrise or sunset the client waits until the current window covers at least a quarter of an hour. If the client is connected and hears nothing, the rate drops to zero. The usual value moves along: it comes from the long window of the signal analysis, seven days by default. When the reception rate sinks slowly over weeks, the yardstick sinks with it and this part stays unremarkable. For such creeping changes the "packets/h" time series in the [dashboard](telemetry.md) over 30 or 90 days is the right tool.

The limits were checked against 80 days of recordings of one station; they are empirical values, not Meshtastic specifications. They sit in one place in the source code (`MeshHealthThresholds`).

## 🛠️ Troubleshooting

* **Poor signal (low SNR/RSSI):** check antenna for loose connections or damage. Raise the node – clear line of sight significantly extends LoRa range. Keep the antenna vertical. Add a relay node as an intermediate hop.
* **Falling signal trend:** rain itself hardly attenuates a signal at 868 MHz. What looks like weather is mostly its consequences: wet vegetation in the path, water in the antenna or in plugs, an antenna detuned by moisture, snow or ice, plus changed propagation in the troposphere. If the SNR recovers after things have dried, it was the path; if it stays down, check antenna and plugs for water ingress (outdoor nodes). Verify frequency offset of the node.
* **High channel utilization (> 25 %):** start at your own node: reduce the position update rate (e.g. every 10–30 minutes), increase telemetry intervals (device, environment), minimize unnecessary broadcasts. A faster modem preset shortens the airtime per packet, but it only helps as a **coordinated change of the whole mesh**: a node that is switched on its own no longer hears the mesh it was part of. Faster means a lower spreading factor or a wider bandwidth; going from ShortFast to ShortSlow would be a step in the wrong direction.
* **Weak radio links (Path yellow or red):** the reserve above the decoding limit is small. Use [traceroute](traceroute.md) to find the link with the lowest SNR, then improve antenna and position of your own node or of the weakest relay. Changing paths alone are not a fault.
* **LT-SNR yellow or red:** read the tooltip. If it names an interferer, follow the steps under "Noise floor has risen". If it names your own side: check antenna, cable and plug for a firm fit and for water, and check the position.
* **Many bad packets (Radio yellow or red):** mostly collisions on a busy channel: check the channel utilization and apply the steps there. If the utilization stays low, something near the antenna interferes.
* **Noise floor has risen:** look for an interferer near the antenna, for example a new switching power supply, a USB 3 device, an LED driver or an inverter. Move the antenna further away or higher up. Against a permanent interferer a band-pass filter for 868 MHz helps.
* **Own transmit airtime close to the duty-cycle limit:** lengthen the intervals for position and telemetry on your own node and send fewer manual requests. If the node relays a lot, a preset with shorter airtime per packet has the strongest effect, as a joint change of the whole mesh.
* **High night-time battery drop:** first check whether the battery is large enough for the consumption (calculation under [Night-time drop](#night-time-drop)). Then review the power-saving options per role: trackers and sensors benefit from power saving and deep sleep; a node that is meant to receive or relay all the time cannot sleep. Reduce display timeout. Check power supply, solar panel and charge controller.
* **A neighbor is heard less often than usual (tooltip of the Nbrs LED):** check whether the node is still running and whether its sending intervals changed. If not, the link is losing packets even though its SNR trend looks unremarkable: check antenna and path to this neighbor and cross-check with a [traceroute](traceroute.md).
* **Few or no neighbors:** first check whether there are nodes within range at all. Then verify that the radio settings (region, modem preset, frequency) match the neighboring nodes. Improve antenna and node placement. Increase mesh density by deploying another node.

> 📖 Short definitions of all terms live in the [glossary](glossary.md); how to monitor these values as a dashboard is shown in the [how-to in the telemetry chapter](telemetry.md).
