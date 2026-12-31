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
* 🟡 **→ Stable** – The slope stays below the limits of this section. That is a threshold, not a statistical significance test
* 🔴 **▼ Falling** – Signal deteriorating

How it is calculated:

* **Direct reception only.** For a relayed packet the radio measures the last relay, not the sender. Such packets and everything that came over MQTT are left out
* **Medians instead of single readings.** The SNR of a link scatters by several dB from packet to packet, and a node often sends two or three packets within seconds. So the series is first reduced to one median per half hour (short) or per six hours (long); the slope is the median of all pairwise slopes (Theil–Sen), which single outliers hardly distort
* **A trend needs data spread over the window.** Short: at least five receptions in three half hours across a quarter of the window. Long: at least eight receptions in four sections across a third of the window. Otherwise there is no statement for this neighbour
* **"Falling" means several dB.** The SNR of a link scatters by 1 to 2 dB within six hours on its own. Short-term a neighbour only counts as falling when it loses 6 dB across the window (with 6 hours: 1 dB per hour); long-term from 0.25 dB per day
* **The trend only sees packets that arrive.** When a link gets worse, the weak packets are lost first, and what still comes through are the strong ones. The median SNR then stays level or even rises while the link collapses. A neighbour that falls silent altogether delivers no trend at all. So the client also keeps a record of how often it hears each regular neighbour (see [Availability of the neighbours](#availability-of-the-neighbours))

## 🔋 Battery & voltage

### Battery level (%)

* 🟢 **> 50 %** – Good
* 🟡 **20 – 50 %** – Medium
* 🔴 **< 20 %** – Low, charge soon

**There is no percentage while charging.** As long as a node is charging or externally powered, the firmware reports the value 101 instead of the battery level. A node without a battery reports the same. The client then shows 🔌 and the voltage, which the node keeps measuring. The telemetry window and the tooltip in the header add an **estimated charge level**. It is derived from the voltage, using the table the firmware applies to a single Li-ion cell. The estimate has two limits: on the charger the voltage is higher than the cell's own, so the real level is lower. And a device without a battery may still report a voltage. Outside 2.6 to 4.35 V the client estimates nothing.

### Night-time drop

How many percentage points of battery the node loses overnight (no solar charging). The value depends on two things: the current draw and the size of the battery. 100 mA over twelve hours is 1.2 Ah. On a 3 Ah battery that is 40 %, on 30 Ah it is 4 %. A high night drop therefore does not prove an elevated idle current, the battery may simply be small. The steps are a rule of thumb for common solar nodes:

* 🟢 **< 5 %** – Unremarkable
* 🟡 **5 – 15 %** – Elevated
* 🔴 **> 15 %** – High: check consumption and battery size

Depending on the hardware, the firmware estimates the battery level from the voltage. With LiFePO4 batteries that is inaccurate because of the flat discharge curve: the value stays high for a long time and then drops quickly.

### Voltage (V)

Raw battery voltage in volts. Typical LiPo values: 4.2 V = fully charged, 3.7 V = nominal, about 3.2 V = lower operating limit of many devices. This applies to LiPo and Li-ion cells; a LiFePO4 cell has a nominal voltage of 3.2 V and is full at about 3.65 V. Solar nodes show significantly higher voltage during the day.

## 📡 Channel utilization

Channel utilization shows for what percentage of the time the **physical LoRa radio channel** was occupied, as seen by the reporting radio. It includes the node's own transmissions, validly received packets and bad receptions, that is detected packets that could not be read. The value belongs to the radio frequency, not to a single Meshtastic channel: all channels with the same radio settings share this capacity, a private channel and the Meshhessen channel the same one. High channel utilization increases the probability of collisions and packet loss. From 25 % on the firmware itself holds back telemetry and position packets, and there the deduction in the mesh health score is full.

| Utilization | Rating | Recommendation |
|---|---|---|
| 0 – 10 % | 🟢 Excellent | Plenty of capacity free, no action needed |
| 10 – 25 % | 🟢 Good | Normal, healthy mesh |
| 25 – 50 % | 🟡 Elevated | Lengthen the intervals for position and telemetry. A faster modem preset only together across the whole mesh |
| > 50 % | 🔴 Critical | Many packet losses expected; reduce telemetry intervals and broadcasts |

**What the value is and what it is not.** The firmware derives the channel utilization from the radio activity its radio detected: for each transmission of its own and each detected packet it computes the airtime from the packet length and adds it up over the last minute, in six slots of ten seconds. That makes it a figure for detected LoRa traffic. It does not replace a continuous measurement of the spectrum and does not capture every interfering signal: an interferer that produces noise but no packets the receiver detects does not raise the value. The [noise floor](#your-own-radio-radio-led) is more likely to show it. A low channel utilization therefore means little detected traffic, not necessarily a free channel.

The readings of the radio diagnosis stand on different time bases:

| Reading | Time base | What it says |
|---|---|---|
| Channel utilization | about 60 seconds before the report | Detected radio activity, own and foreign |
| Own transmit airtime (Air Util TX) | rolling, about 60 minutes | Share of the time in which the node itself transmitted |
| Noise floor | reading of the firmware at the time of the report | Level on the empty channel |
| Bad packets, dropped transmissions | Counters since the radio started; the client evaluates what was added between two reports | Detected bad receptions, full transmit queue |
| Packets/h | Evaluation by the client from what it recorded | Observed packet traffic |

**How the value enters Mesh Health.** A node reports the utilization of one minute, and only every few minutes to hours. A single reading can be a short peak or two hours old. So your own node and its directly heard neighbours each enter the mesh health score with the **median of their reports from the past 3 hours**. The tooltip names the five highest, each with the number of reports and the age of the latest one. If the highest report of a node lies at least 10 percentage points above its median, it is shown next to it as the peak.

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

### Weakest link and success rate

The hop cost is an average over all measured links and only knows answered traceroutes. So there are two things it does not see.

**A path is as good as its weakest link.** Three links with 17 dB of reserve and one with 1 dB give a good median and still a shaky path. From two readings on, the tooltip of the Path LED therefore also names:

* the **weakest link**: the pair of nodes with the smallest reserve, taken from the median of its readings
* the **weakest tenth**: the reserve below which every tenth reading lies. If it is below 0 dB, packets regularly arrive under the decoding limit. From ten readings on the Path LED is then at least yellow, even with a good median

In the [traceroute window](traceroute.md) the weakest segment of a single traceroute is marked.

**Unanswered traceroutes count.** Twenty good answers to a hundred requests give a good hop cost and are not a good path. The client remembers every traceroute request it sends through the connected node. If no answer arrives within three minutes, the request counts as unanswered. The tooltip names the **success rate**, for example "Traceroutes: 4 of 12 answered (33 %)". From five requests in the window on, with fewer than half of them answered, the Path LED is at least yellow, even when the answered ones look good.

No answer does not mean the request did not reach its target: the answer can be lost on the way back as well, or the target is switched off right now. Recordings from older versions only know the answers; the rate fills up with new requests.

## 👥 Neighbors

Shows all nodes that the selected node hears directly (0 hops, no relay). Per neighbor the SNR of the direct link and its trend over time are displayed. Many stable neighbors indicate good integration into the mesh. Few neighbors can be a matter of range, but just as well of few nodes standing in the area. Unstable neighbors rather point to tight radio links.

The list shows the **receive direction**: a node can hear a strong router well without the router hearing it. Good reception therefore does not yet mean good reachability. Whether a link carries in both directions is shown by the "real RF neighbors" in the [telemetry window](telemetry.md) with the SNR in both directions. The opposite direction counts as proven when the neighbor names the node in its NeighborInfo packets or a traceroute measured it. The two directions can have been measured at different times, so the table names time and source per direction.

### Availability of the neighbours

The SNR trend says how well a neighbour arrives as long as it arrives. Whether it still arrives is a question of its own. The client answers it for every **regular neighbour**: a node it heard directly on at least three days of the last 30 and on at least 60 % of the days it was recording. A hiker with a handheld who passed by once is not among them and triggers nothing.

The last 24 hours are compared with the time before, related to the **hours in which the client was listening**. An hour counts when a packet arrived by radio in it or your own node delivered telemetry. Hours in which the client was off do not count. A break therefore does not look like a failure.

Three figures belong together:

| Figure | Question |
|---|---|
| Receptions of one neighbour per listening hour | Is this neighbour heard less often than before? |
| Receptions of all neighbours per listening hour | Are all of them heard less often? Then it is more likely your own reception |
| Deviation of the single one from the common course | Does this neighbour behave differently from the others? |

Comparing shares alone is not enough: if your own receive chain loses the same share of packets from every neighbour, each keeps its share and nothing stands out. So the client works with the absolute rate. Expected is the usual rate of the neighbour times the listening hours of the last 24 hours. If all neighbours together are heard less often, the client reduces the expectation by this common factor: the common drop is reported once and not charged to each neighbour separately.

| State | Condition | Effect |
|---|---|---|
| **Regular** | Receptions within the expected range | None |
| **Heard less often** | Fewer than 30 % of the expected receptions, with at least 8 expected | The tooltip of the Nbrs LED names the neighbour. The LED does not change colour: the node may also have changed its sending intervals |
| **Radio contact lost** | Not a single reception in 24 hours, with at least 4 expected | The Nbrs LED turns yellow. Red with two or more lost, or more than a quarter of the regular neighbours. The colour stays until the neighbour is heard again, at most seven days after the last reception |
| **Unknown** | Fewer than 6 listening hours in the last 24 hours, or fewer than 48 before that | No statement, not a good one either |
| **Common drop** | All neighbours together below 50 % of their usual rate | A line of its own in the tooltip: that points to your own reception rather than to single links |

A neighbour that has fallen silent delivers no SNR readings any more and drops out of the trends. Without this record the strip would look better after its failure than before.

"Radio contact lost" names no reason: the node may be switched off, moved or set to other radio settings. With four receptions expected, hearing none by chance is unlikely. It is not ruled out.

## ⏱️ Airtime

The client shows two values that the node's firmware reports itself: the **channel utilization** (see above) and the **own transmit airtime** (Air Util TX), the share of the last hour in which the node transmitted. The firmware computes both from the packets its radio sent and detected; the client adds no estimate of its own here. The firmware does not report a receive time as a value of its own, it is part of the channel utilization. Nodes with high transmit airtime increase channel utilization for all nodes in range. Telemetry intervals and broadcast frequency should be adjusted accordingly.

**A radio that transmits hears nothing.** A LoRa radio works in half duplex: while it transmits, it receives no packets. A relay with 10 % of own airtime cannot hear for a tenth of the time. If the reception rate falls while the own airtime rises, that need not be an antenna problem. From 2 % of own airtime on, the Mesh Health tooltip therefore also names the reception rate related to the time in which the radio could listen: packets per hour divided by the share of the time without a transmission of its own. That is an approximation for orientation; switching times are not included. The rating keeps using the measured rate.

## 📻 Your own radio ("Radio" LED)

The firmware keeps count of how its radio is doing (LocalStats). The client fetches these counters from your own node right after connecting and then every five minutes. The request stays inside the node and costs no airtime. The "Radio" LED evaluates the last three hours:

| Value | Meaning | 🟡 Yellow | 🔴 Red |
|---|---|---|---|
| **Bad packets** | Share of received packets the firmware counts as bad: checksum errors, damaged packet headers and packets that violate the protocol. Collisions and interference drive it up. In our long-term recordings even well-working sites sat around 20 %; the value depends on site and device | above 30 % | above 40 % |
| **Noise floor** | Level on the empty channel, compared with this node's usual value | 4 dB above | 8 dB above |
| **Dropped transmissions** | Packets the firmware dropped because its transmit queue was full (`num_tx_dropped`). What counts is what was added inside the window, not the counter reading: a packet from three months ago is no condition of today. The tooltip names the number, the time covered and the rate per hour | from the first | – |
| **Own transmit airtime** | Share of the hour your own node was transmitting, against the duty-cycle limit of the region (Meshtastic region EU_868, 869.4 to 869.65 MHz: 10 %) | from half the limit | from 90 % of the limit |

The tooltip adds two values without a rating:

* **Heard more than once:** the same packet arrived over several relays. That shows several relays are in reach. A high share also means that the mesh relays more than needed, for example through many nodes in router roles; that costs airtime
* **Cancelled relays:** the node wanted to relay a packet and another one was faster. For the router roles the counter always stays at zero, because they do not wait for others. Zero there does not mean that no other relays are around

From half the duty-cycle limit on the firmware itself holds back telemetry and position packets. What is rated is the distance to the legal limit, not the job of the node: a central relay transmits a lot because it relays, and that is no fault of the device. Not every firmware reports the noise floor: in the test it came with 2.8.1 and 2.8.3, not with 2.7.21. Without it this part stays empty.

**How the client reads the counters.** The LocalStats are counters that run up from the start of the radio. The client evaluates what was added between two consecutive reports:

* **Reboot:** if the uptime falls back or a counter stands lower than before, the radio has rebooted or the counter has wrapped. This pair is left out. Neither a negative nor an inflated rate results, not in the rates of the dashboard either. The tooltip names the reboots of the last 24 hours; from two on a hint at the power supply is added
* **Gap:** if two reports are more than two hours apart, the client was not connected. What was added in between cannot be assigned to a moment and is not rated
* **Missing fields:** if a firmware never reports a value, it counts as unknown and not as zero. That concerns the noise floor and the counter of packets heard more than once
* **Age:** below the readings the tooltip says how old the latest report of the radio is. From 20 minutes on it calls it stale: the readings then stand for that moment. A value that stopped moving is not a good value

## 🔧 "Net:" LED strip – quick reference

The **"Net:"** strip in the main window rates the radio surroundings of the node the client is connected to right now. If you use several devices of your own: what another device heard does not count, and after changing the device the LEDs take a while to fill again. ST-SNR, LT-SNR and Nbrs rest on the directly heard neighbours (see [Signal trend](#signal-trend)); grey there means: fewer than two neighbours with enough data.

<img alt="Meshhessen Client – the Net LED strip with the tooltips of the path LED, the radio LED and the Mesh Health score with its data coverage" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/net-leds.png" />

| LED | 🟢 Green | 🟡 Yellow | 🔴 Red | ⚪ Grey |
|---|---|---|---|---|
| ST-SNR *(short-term SNR, 6 h)* | No common drop | At least a quarter of the neighbours lose 6 dB | At least two neighbours and 40 % lose 6 dB at once (common cause, often effects of the weather) | Too few neighbours with recent data |
| LT-SNR *(long-term SNR, 7 days)* | No common downward trend | Median below −0.5 dB/day and at least 60 % of the neighbours falling | Median below −1 dB/day and at least 75 % falling | Too few neighbours with data |
| Nbrs *(single neighbours)* | No neighbour stands out, none has fallen silent | One neighbour loses 9 dB and 5 dB more than the others, or radio contact to a regular neighbour is lost | Two or more, or more than a quarter of the neighbours | Too few neighbours with recent data |
| Path *(paths from your own traceroutes)* | Links with reserve | Little reserve or changing paths; the weakest tenth of the readings below the decoding limit; fewer than half of the traceroutes answered | Links close to the decoding limit | No traceroute in the window |
| Radio *(your own radio)* | Everything within the usual range | See the table above | See the table above | No report from the radio yet |
| Mesh Health *(score 0–100 %)* | above 70 % | 40 to 70 %, or the transmit queue is overflowing | below 40 %, or a critical condition is present (see below) | No part has data |

Next to the LEDs and next to the Mesh Health score stands a small **arrow**: ↑ unremarkable, → slightly off, ↓ clearly off. It follows the LED, and its tooltip names the figure behind it. The arrow next to the Mesh Health score shows the reception rate against its usual value. Without data there is no arrow.

The **ST-SNR** LED was called "Weather/ST" up to version 1.7.4.2. It measures no weather but whether the short-term SNR of several neighbours falls at the same time. Effects of the weather are one of several causes; your own antenna, a plug or an interferer are possible just as well.

**New radio settings, new analysis period.** When the node gets another region, another modem preset or another frequency, it hears a different radio environment afterwards: the SNR of the same link changes with the bandwidth, the decoding limit with the spreading factor, and after a preset change it is a different mesh. The client remembers the radio settings per own node and, for the LEDs, only evaluates what was recorded since the last change. After a change the LEDs turn grey and fill up again, and the Mesh Health tooltip names the moment. Charts and tables keep showing the whole history.

**Antenna, path or interferer?** When LT-SNR turns yellow or red, the tooltip names an **indication of the cause**, not a diagnosis. For that it reads three levels together: the SNR, the received level of the packets (RSSI) and the noise floor. SNR and noise floor alone do not say whether the neighbours still arrive as loud as before; only the RSSI shows that.

| SNR | RSSI of the packets | Noise floor | Points to | What it does not rule out |
|---|---|---|---|---|
| falls | level or higher | rises | More interference power: an interferer nearby | A receiver fault that raises the noise |
| falls | falls | unchanged | Attenuation: antenna, cable, plug or the propagation path | Vegetation or buildings in the path, changed propagation, changes at several remote stations at once |
| falls | falls | falls | The receive chain itself: antenna, cable or preamplifier attenuate signal and noise alike | An interferer that disappeared over the same period |
| falls | unchanged | unchanged | Nothing clear: intermittent interference, frequency offset or measurement uncertainty | Everything else |
| falls | falls | no reading | Attenuation or the receive chain; not to be told apart without the noise floor | The propagation path |
| falls | no trend | unchanged | Against an interferer. Check antenna, cable, plug and position | The propagation path |
| falls | no trend | no reading | Nothing | Everything |

A level counts as "falls" or "rises" from 0.25 dB per day on. A risen noise floor only counts as an explanation when it accounts for at least half of what the SNR loses. The table is a rule of thumb and not an assignment: RSSI and noise floor do not come from the same moment, and depending on the radio chip the RSSI includes noise and interference. If all three levels stay unchanged, reception can still have become worse; the [availability of the neighbours](#availability-of-the-neighbours) shows that.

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

**Critical conditions come first.** The score is a weighted mean. A radio that hears nothing any more has an idle channel, no bad packets and little airtime of its own: with the reception rate at zero the mean would still come to about 75 % and a green LED. A critical single condition must not be evened out by the rest. So the client names it on its own, and the LED is never better than it:

| Condition | When | LED at least |
|---|---|---|
| **Radio reception has failed** | The client is connected and the reception rate is at 10 % of the usual value or below | 🔴 Red |
| **Own airtime at the duty-cycle limit** | From 90 % of the allowed airtime on | 🔴 Red |
| **Transmit queue is overflowing** | Dropped transmissions within the window of three hours | 🟡 Yellow |

When such a condition is present, a **⚠** stands behind the score in the strip, and the tooltip begins with it. The score itself stays what it is: a figure to compare over time.

**Hints from the readings taken together.** Some readings only mean something together. The tooltip then names a hint. Hints colour nothing and claim nothing; they say what the combination points to:

| Observation | Hint |
|---|---|
| More than 30 % bad packets with at least 15 % channel utilization | Probably collisions |
| More than 30 % bad packets with less than 15 % channel utilization | Collisions hardly explain that. Weak signals, an interferer or the receiver are possible |
| Dropped transmissions with high own airtime (from 5 % or from half of the duty-cycle limit on) | The node may be overloaded as a relay |
| Fewer than half of the traceroutes answered, own reception and measured links unremarkable | The problem lies rather in distant parts of the mesh or at the target |
| Below 40 % of the usual packets by radio, at least 70 % over MQTT | The node currently depends on the MQTT path |
| Two or more reboots of the radio in 24 hours | Check the power supply |

Together with the LEDs that gives four levels on which a problem can lie:

| Level | Question | Where to look |
|---|---|---|
| Radio | Does your own hardware work? | "Radio" LED: bad packets, dropped transmissions, reboots, own airtime |
| Radio surroundings | Has the situation at the site changed? | ST-SNR, LT-SNR with the indication of the cause, noise floor, channel utilization, reception rate |
| Single links | Which link is getting worse? | Nbrs with the availability of the neighbours, "real RF neighbors" in the telemetry window |
| Reachability in the mesh | Does anything get through the network? | Path: hop cost, weakest link, success rate of the traceroutes; hint at MQTT |

Two things to put the score into perspective:

* **The score describes the radio surroundings the connected node observes**, not the state of the whole mesh. Another site arrives at a different score for the same mesh
* **The parts are related.** A busy channel raises the channel utilization, the share of bad packets and often your own airtime as well. A single cause then pulls the score down in several places. That is intended, because it hits the node several times too; but the score is not a measure made of independent parts

The **reception rate** compares the packets received by radio in the last two hours with the usual value for the day or the night. The usual value is the median over the hours in which the client was recording; hours in which it was not running do not thin it out, and a break between two sessions does not count as silence. What the MQTT broker delivered does not count. Down to 70 % of the usual value nothing is deducted, because the rate varies that much on its own. Shortly after connecting and shortly after sunrise or sunset the client waits until the current window covers at least a quarter of an hour. If the client is connected and hears nothing, the rate drops to zero. The usual value moves along: it comes from the long window of the signal analysis, seven days by default. When the reception rate sinks slowly over weeks, the yardstick sinks with it and this part stays unremarkable. For such creeping changes the "packets/h" time series in the [dashboard](telemetry.md) over 30 or 90 days is the right tool.

The limits were checked against 80 days of recordings of one station; they are empirical values, not Meshtastic specifications. They sit in one place in the source code (`MeshHealthThresholds`).

## 🛠️ Troubleshooting

* **Poor signal (low SNR/RSSI):** check antenna for loose connections or damage. Raise the node – clear line of sight significantly extends LoRa range. Keep the antenna vertical. Add a relay node as an intermediate hop.
* **Falling signal trend:** rain itself hardly attenuates a signal at 868 MHz. What looks like weather is mostly its consequences: wet vegetation in the path, water in the antenna or in plugs, an antenna detuned by moisture, snow or ice, plus changed propagation in the troposphere. If the SNR recovers after things have dried, it was the path or a wet, detuned antenna; both dry off again. If it stays down, check antenna and plugs for water ingress (outdoor nodes). Verify frequency offset of the node.
* **High channel utilization (> 25 %):** start at your own node: reduce the position update rate (e.g. every 10–30 minutes), increase telemetry intervals (device, environment), minimize unnecessary broadcasts. A faster modem preset shortens the airtime per packet, but it only helps as a **coordinated change of the whole mesh**: a node that is switched on its own no longer hears the mesh it was part of. Faster means a lower spreading factor or a wider bandwidth; going from ShortFast to ShortSlow would be a step in the wrong direction.
* **Weak radio links (Path yellow or red):** the reserve above the decoding limit is small. Use [traceroute](traceroute.md) to find the link with the lowest SNR, then improve antenna and position of your own node or of the weakest relay. Changing paths alone are not a fault.
* **LT-SNR yellow or red:** read the tooltip. If it names an interferer, follow the steps under "Noise floor has risen". If it names your own side: check antenna, cable and plug for a firm fit and for water, and check the position.
* **Many bad packets (Radio yellow or red):** mostly collisions on a busy channel: check the channel utilization and apply the steps there. If the utilization stays low, collisions hardly explain it. Then weak signals at the limit of reception, an interferer or the receiver itself are possible. The noise floor and its course help to tell them apart.
* **Noise floor has risen:** look for an interferer near the antenna, for example a new switching power supply, a USB 3 device, an LED driver or an inverter. Move the antenna further away or higher up. A band-pass filter for 868 MHz only helps against strong signals **outside** its passband, for example a nearby mobile phone transmitter. It does not help against interference on your own frequency, because it lets that through.
* **Own transmit airtime close to the duty-cycle limit:** lengthen the intervals for position and telemetry on your own node and send fewer manual requests. If the node relays a lot, a preset with shorter airtime per packet has the strongest effect, as a joint change of the whole mesh.
* **High night-time battery drop:** first check whether the battery is large enough for the consumption (calculation under [Night-time drop](#night-time-drop)). Then review the power-saving options per role: trackers and sensors benefit from power saving and deep sleep; a node that is meant to receive or relay all the time cannot sleep. Reduce display timeout. Check power supply, solar panel and charge controller.
* **Radio contact to a neighbour lost (Nbrs yellow or red):** check whether the node is still running, for example over MQTT, the mesh map or its operator. If it runs, check the link: your own antenna, the path, the radio settings of the neighbour. If several neighbours fell silent at once or the tooltip reports a common drop, your own receive chain is the more likely cause.
* **Transmit queue is overflowing (dropped transmissions):** the node gets more packets to send than it can get out. For a relay on a full channel: lower the channel utilization, see above. Lengthen the intervals on your own node. Check whether the role fits the site.
* **Many traceroutes without an answer (Path yellow):** check a near target first, then a distant one. If the near one answers, distant parts of the mesh or the target are the more likely cause. Do not repeat traceroutes in quick succession: every request costs airtime along the whole path.
* **A neighbor is heard less often than usual (tooltip of the Nbrs LED):** check whether the node is still running and whether its sending intervals changed. If not, the link is losing packets even though its SNR trend looks unremarkable: check antenna and path to this neighbor and cross-check with a [traceroute](traceroute.md).
* **Few or no neighbors:** first check whether there are nodes within range at all. Then verify that the radio settings (region, modem preset, frequency) match the neighboring nodes. Improve antenna and node placement. Increase mesh density by deploying another node.

> 📖 Short definitions of all terms live in the [glossary](glossary.md); how to monitor these values as a dashboard is shown in the [how-to in the telemetry chapter](telemetry.md).
