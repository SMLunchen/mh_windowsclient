<!-- Deliberately duplicated from docs/index.html (#telemetry) — the explainer
     lives on the website AND in the handbook. Keep both in sync. -->
# 📈 Understanding the Values

[← Handbook home](index.md) · [🇩🇪 Deutsche Version](https://meshhessenclient.de/handbuch/de/messwerte/)

The Meshhessen Client stores all received telemetry data in a local SQLite database and analyses it automatically. Open the analysis window for any node via the node context menu → *Telemetry*; the LED indicators in the main window give you an at-a-glance overview. This chapter explains **what the numbers mean** — where to find them in the client is covered in [Telemetry & radio analysis](telemetry.md).

## 📶 Signal analysis: SNR & RSSI

### SNR – signal-to-noise ratio

Shows how strong the signal is relative to the noise. Thanks to spreading, LoRa decodes signals below the noise floor – how far depends on the modem preset (short presets ≈ −7 dB, Long Slow down to ≈ −20 dB). The thresholds below are a practical orientation for the presets common around here, not hard limits:

* 🟢 **▲ > 5 dB** – Excellent, stable link
* 🟢 **● 0 – 5 dB** – Good, reliable link
* 🟡 **● −5 – 0 dB** – Marginal, packet loss possible
* 🔴 **▼ < −5 dB** – Poor, frequent packet loss

### RSSI – received signal strength

Absolute received signal level in dBm. Shows how loud the signal arrives at the receiver regardless of noise. Combined with SNR it gives a complete picture of link quality.

* 🟢 **> −100 dBm** – Good
* 🟡 **−100 to −115 dBm** – Marginal
* 🔴 **< −115 dBm** – Weak

### Signal trend

For every directly heard neighbour the client estimates two trends: short-term in dB per hour (default: 6 hours) and long-term in dB per day (default: 7 days). A negative trend indicates a deteriorating link – e.g. due to changing weather or new obstructions.

* 🟢 **▲ Rising** – Signal improving
* 🟡 **→ Stable** – No significant trend
* 🔴 **▼ Falling** – Signal deteriorating

How it is calculated:

* **Direct reception only.** For a relayed packet the radio measures the last relay, not the sender. Such packets and everything that came over MQTT are left out
* **Medians instead of single readings.** The SNR of a link scatters by several dB from packet to packet, and a node often sends two or three packets within seconds. So the series is first reduced to one median per half hour (short) or per six hours (long); the slope is the median of all pairwise slopes (Theil–Sen), which single outliers do not distort
* **A trend needs data spread over the window.** Short: at least five receptions in three half hours across a quarter of the window. Long: at least eight receptions in four sections across a third of the window. Otherwise there is no statement for this neighbour
* **"Falling" means several dB.** The SNR of a link scatters by 1 to 2 dB within six hours on its own. Short-term a neighbour only counts as falling when it loses 6 dB across the window (with 6 hours: 1 dB per hour); long-term from 0.25 dB per day

## 🔋 Battery & voltage

### Battery level (%)

* 🟢 **> 50 %** – Good
* 🟡 **20 – 50 %** – Medium
* 🔴 **< 20 %** – Low, charge soon

### Night-time drop

How many % battery the node consumes overnight (no solar charging). A high night drop indicates elevated idle current or missing deep-sleep configuration.

* 🟢 **< 5 %** – Normal (standby current)
* 🟡 **5 – 15 %** – Slightly elevated
* 🔴 **> 15 %** – Critical, investigate

### Voltage (V)

Raw battery voltage in volts. Typical LiPo values: 4.2 V = fully charged, 3.7 V = nominal, 3.2 V = deep-discharge threshold. Solar nodes show significantly higher voltage during the day.

## 📡 Channel utilization

Channel utilization shows what percentage of the LoRa time slot on the selected channel is occupied – by the node's own packets and by received packets from other nodes. High channel utilization increases the probability of collisions and packet loss. The mesh health score takes your own node and its directly heard neighbours, each with its latest reading from the past 3 hours; the tooltip names the five highest. From 25 % on the firmware itself holds back telemetry and position packets, and there the deduction in the mesh health score is full.

| Utilization | Rating | Recommendation |
|---|---|---|
| 0 – 10 % | 🟢 Excellent | Plenty of capacity free, no action needed |
| 10 – 25 % | 🟢 Good | Normal, healthy mesh |
| 25 – 50 % | 🟡 Elevated | Reduce position update rate, consider Short Slow preset |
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

A value between 0 and 1 from the SNR readings that traceroutes measured on the individual radio links, on the way out and on the way back. What counts is the **reserve above the decoding limit**: below that limit a receiver cannot read the signal any more, and it depends on the modem preset.

| Preset | Spreading factor | Decoding limit |
|---|---|---|
| ShortFast, ShortTurbo | SF7 | −7.5 dB |
| ShortSlow | SF8 | −10 dB |
| MediumFast | SF9 | −12.5 dB |
| MediumSlow | SF10 | −15 dB |
| LongFast, LongModerate | SF11 | −17.5 dB |
| LongSlow | SF12 | −20 dB |

A median of −5 dB is a solid link with 12.5 dB of reserve on LongFast, and a tight one with 5 dB of reserve on ShortSlow. The client takes the preset from the configuration of the connected node.

* 70 % of the hop cost: the reserve. From 15 dB of reserve on it is 0, at the limit it is 1
* 30 %: how much the SNR of one and the same link varies from traceroute to traceroute

## 👥 Neighbors

Shows all nodes that the selected node hears directly (0 hops, no relay). Per neighbor the SNR of the direct link and its trend over time are displayed. Many stable neighbors indicate good integration into the mesh; few or unstable neighbors indicate range or configuration issues.

## ⏱️ Airtime

Shows how much transmit time (TX airtime) and receive time (RX airtime) the node uses. Nodes with high TX airtime increase channel utilization for all nodes in range. Telemetry intervals and broadcast frequency should be adjusted accordingly.

## 📻 Your own radio ("Radio" LED)

The firmware keeps count of how its radio is doing (LocalStats). The client fetches these counters from your own node right after connecting and then every five minutes. The request stays inside the node and costs no airtime. The "Radio" LED evaluates the last three hours:

| Value | Meaning | 🟡 Yellow | 🔴 Red |
|---|---|---|---|
| **Bad packets** | Share of received packets with a checksum error. Collisions and interference drive it up. Around 20 % is normal on a busy mesh | above 30 % | above 40 % |
| **Noise floor** | Level on the empty channel, compared with this node's usual value | 4 dB above | 8 dB above |
| **Dropped transmissions** | Packets the radio could not get out | from the first | – |
| **Own transmit airtime** | Share of the hour your own node was transmitting, against the duty-cycle limit of the region (EU868: 10 %) | from half the limit | from 90 % of the limit |

The tooltip adds two values without a rating: **heard more than once** (the same packet arrived over several relays, a sign of good connectivity) and **cancelled relays** (another node was faster).

From half the duty-cycle limit on the firmware itself holds back telemetry and position packets. Not every firmware reports the noise floor: in the test it came with 2.8.1 and 2.8.3, not with 2.7.21. Without it this part stays empty.

## 🔧 "Net:" LED strip – quick reference

The **"Net:"** strip in the main window rates the radio surroundings of the node the client is connected to right now. If you use several devices of your own: what another device heard does not count, and after changing the device the LEDs take a while to fill again. Weather/ST, LT-SNR and Nbrs rest on the directly heard neighbours (see [Signal trend](#signal-trend)); grey there means: fewer than two neighbours with enough data.

<img alt="Meshhessen Client – the Net LED strip with the tooltips of the path LED and the radio LED" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/net-leds.png" />

| LED | 🟢 Green | 🟡 Yellow | 🔴 Red | ⚪ Grey |
|---|---|---|---|---|
| Weather/ST *(short-term SNR, 6 h)* | No common drop | At least a quarter of the neighbours lose 6 dB | At least two neighbours and 40 % lose 6 dB at once (weather effect) | Too few neighbours with recent data |
| LT-SNR *(long-term SNR, 7 days)* | No common downward trend | Median below −0.5 dB/day and at least 60 % of the neighbours falling | Median below −1 dB/day and at least 75 % falling | Too few neighbours with data |
| Nbrs *(single neighbours)* | No neighbour stands out | One neighbour loses 9 dB and 5 dB more than the others | Two or more, or more than a quarter of the neighbours | Too few neighbours with recent data |
| Path *(paths from your own traceroutes)* | Links with reserve | Little reserve or changing paths | Links close to the decoding limit | No traceroute in the window |
| Radio *(your own radio)* | Everything within the usual range | See the table above | See the table above | No report from the radio yet |
| Mesh Health *(score 0–100 %)* | above 70 % | 40 to 70 % | below 40 % | No part has data |

**Antenna or interferer?** When LT-SNR turns yellow or red, the tooltip names the likely cause. If the noise floor rose over the same period, the neighbours are as loud as before and the surroundings got louder: an interferer nearby. If it is unchanged, your own side remains: antenna, cable, plug or position. Without noise floor readings the two cannot be told apart.

**Mesh Health** consists of six parts:

| Part | Weight | Full deduction at |
|---|---|---|
| Hop cost | 25 % | links at the decoding limit |
| Path changes | 5 % | every traceroute takes a different path |
| Reception rate | 25 % | radio silence |
| Channel utilization | 20 % | 25 %, from there the firmware holds packets back |
| Radio | 15 % | 40 % bad packets or 8 dB more noise floor |
| Own transmit airtime | 10 % | duty-cycle limit reached |

A part without data does not count as "perfect"; the score is formed from the remaining parts.

The **reception rate** compares the packets received by radio in the last two hours with the usual value for the day or the night. The usual value is the median over the hours in which the client was recording; hours in which it was not running do not thin it out, and a break between two sessions does not count as silence. What the MQTT broker delivered does not count. Down to 70 % of the usual value nothing is deducted, because the rate varies that much on its own. Shortly after connecting and shortly after sunrise or sunset the client waits until the current window covers at least a quarter of an hour. If the client is connected and hears nothing, the rate drops to zero.

The limits were checked against 80 days of recordings of one station. They sit in one place in the source code (`MeshHealthThresholds`).

## 🛠️ Troubleshooting

* **Poor signal (low SNR/RSSI):** check antenna for loose connections or damage. Raise the node – clear line of sight significantly extends LoRa range. Keep the antenna vertical. Add a relay node as an intermediate hop.
* **Falling signal trend:** monitor weather conditions (moisture and rain attenuate signal). Check outdoor nodes for water ingress in the antenna connector. Verify frequency offset of the node.
* **High channel utilization (> 25 %):** switch modem preset to *Short Slow* (higher data rate via a lower spreading factor = shorter airtime per packet). Reduce position update rate in firmware (e.g. every 10–30 minutes). Increase telemetry intervals (device, environment). Minimize unnecessary broadcasts.
* **Weak radio links (Path yellow or red):** the reserve above the decoding limit is small. Use [traceroute](traceroute.md) to find the link with the lowest SNR, then improve antenna and position of your own node or of the weakest relay. Changing paths alone are not a fault.
* **LT-SNR yellow or red:** read the tooltip. If it names an interferer, follow the steps under "Noise floor has risen". If it names your own side: check antenna, cable and plug for a firm fit and for water, and check the position.
* **Many bad packets (Radio yellow or red):** mostly collisions on a busy channel: check the channel utilization and apply the steps there. If the utilization stays low, something near the antenna interferes.
* **Noise floor has risen:** look for an interferer near the antenna, for example a new switching power supply, a USB 3 device, an LED driver or an inverter. Move the antenna further away or higher up. Against a permanent interferer a band-pass filter for 868 MHz helps.
* **Own transmit airtime close to the duty-cycle limit:** lengthen the intervals for position and telemetry on your own node and send fewer manual requests. If the node relays a lot, a preset with shorter airtime per packet has the strongest effect.
* **High night-time battery drop:** review power-saving options per device role: clients/trackers benefit from power saving/deep sleep, routers should stay receive-ready. Reduce display timeout. Check solar panel alignment and cleanliness. Verify charge controller operation.
* **Few or no neighbors:** verify channel settings (frequency, modem preset) match neighboring nodes. Improve antenna and node placement. Increase mesh density by deploying another node.

> 📖 Short definitions of all terms live in the [glossary](glossary.md); how to monitor these values as a dashboard is shown in the [how-to in the telemetry chapter](telemetry.md).
