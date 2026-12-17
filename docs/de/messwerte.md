<!-- Inhaltlich bewusst dupliziert von docs/index.html (#telemetrie) — die Hilfe
     soll auf Website UND im Handbuch stehen. Änderungen bitte an beiden Stellen
     nachziehen. -->
# 📈 Messwerte verstehen

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/metrics/)

Der Meshhessen Client speichert alle empfangenen Telemetrie-Daten in einer lokalen SQLite-Datenbank und wertet sie automatisch aus. Über das Node-Kontextmenü → *Telemetrie* öffnet sich das Analyse-Fenster für jeden Node; die LED-Ampeln im Hauptfenster zeigen den Gesamtzustand auf einen Blick. Dieses Kapitel erklärt, **was die Zahlen bedeuten** — wie du sie im Client findest, steht in [Telemetrie & Funkanalyse](telemetrie.md).

## 📶 Signal-Analyse: SNR & RSSI

### SNR – Signal-Rausch-Abstand

Gibt an, wie stark das Nutzsignal gegenüber dem Rauschen ist. LoRa dekodiert dank Spreizung auch Signale unterhalb des Rauschpegels – wie weit, hängt vom Modem-Preset ab (kurze Presets ≈ −7 dB, Long Slow bis ≈ −20 dB). Die folgenden Schwellen sind eine praxisnahe Orientierung für die hierzulande üblichen Presets, keine festen Grenzen:

* 🟢 **▲ > 5 dB** – Sehr gut, stabile Verbindung
* 🟢 **● 0 – 5 dB** – Gut, zuverlässige Verbindung
* 🟡 **● −5 – 0 dB** – Grenzwertig, Paketverluste möglich
* 🔴 **▼ < −5 dB** – Schlecht, häufige Paketverluste

### RSSI – Empfangspegel

Absoluter Empfangspegel in dBm. Gibt an, wie laut das Signal am Empfänger ankommt – unabhängig vom Rauschen. In Kombination mit SNR ergibt sich ein vollständiges Bild der Verbindungsqualität.

* 🟢 **> −100 dBm** – Gut
* 🟡 **−100 bis −115 dBm** – Grenzwertig
* 🔴 **< −115 dBm** – Schwach

### Signal-Trend

Der Client schätzt je direkt gehörtem Nachbarn zwei Trends: kurzfristig in dB pro Stunde (Standard: 6 Stunden) und langfristig in dB pro Tag (Standard: 7 Tage). Ein negativer Trend deutet auf eine sich verschlechternde Verbindung hin – z. B. durch wechselnde Wetterbedingungen oder Hindernisse.

* 🟢 **▲ Steigend** – Signal verbessert sich
* 🟡 **→ Stabil** – Kein signifikanter Trend
* 🔴 **▼ Fallend** – Signal verschlechtert sich

So wird gerechnet:

* **Nur Direktempfang.** Bei einem weitergeleiteten Paket misst das Funkgerät den letzten Weiterleiter, nicht den Absender. Solche Pakete und alles, was über MQTT kam, bleiben außen vor
* **Mediane statt Einzelwerte.** Der SNR einer Strecke schwankt von Paket zu Paket um mehrere dB, und ein Node sendet oft zwei, drei Pakete binnen Sekunden. Die Reihe wird deshalb erst zu einem Median je halber Stunde (kurz) bzw. je sechs Stunden (lang) verdichtet; die Steigung ist der Median aller paarweisen Steigungen (Theil-Sen), einzelne Ausreißer verfälschen sie nicht
* **Ein Trend braucht Daten über das Fenster verteilt.** Kurz: mindestens fünf Empfänge in drei halben Stunden über ein Viertel des Fensters. Lang: mindestens acht Empfänge in vier Abschnitten über ein Drittel des Fensters. Sonst gibt es für diesen Nachbarn keine Aussage
* **„Fallend“ heißt mehrere dB.** Der SNR einer Strecke streut binnen sechs Stunden von sich aus um 1 bis 2 dB. Kurzfristig gilt ein Nachbar erst als fallend, wenn er über das Fenster 6 dB verliert (bei 6 Stunden: 1 dB pro Stunde); langfristig ab 0,25 dB pro Tag

## 🔋 Batterie & Spannung

### Batteriestand (%)

* 🟢 **> 50 %** – Gut
* 🟡 **20 – 50 %** – Mittel
* 🔴 **< 20 %** – Niedrig, bald laden

### Nachtabfall

Gibt an, wie viel % Batterie der Node in der Nacht (kein Solar) verbraucht. Hoher Nachtabfall zeigt erhöhten Ruhestrom oder fehlende Deep-Sleep-Konfiguration.

* 🟢 **< 5 %** – Normal (Ruhestrom)
* 🟡 **5 – 15 %** – Leicht erhöht
* 🔴 **> 15 %** – Kritisch, Ursache prüfen

### Spannung (V)

Rohspannung des Akkus in Volt. Typische LiPo-Werte: 4,2 V = voll geladen, 3,7 V = Nennspannung, 3,2 V = Tiefentladungsgrenze. Solarnodes: Spannung tagsüber deutlich höher als nachts.

## 📡 Kanalauslastung (Channel Utilization)

Die Kanalauslastung gibt an, wie viel Prozent des LoRa-Zeitfensters auf dem gewählten Kanal belegt ist – durch eigene Pakete und empfangene Pakete fremder Nodes. Hohe Kanalauslastung erhöht die Wahrscheinlichkeit von Kollisionen und Paketverlusten. In den Mesh-Health-Wert gehen der eigene Node und seine direkt gehörten Nachbarn ein, jeder mit seinem letzten Wert aus den vergangenen 3 Stunden; der Tooltip nennt die fünf höchsten. Ab 25 % hält die Firmware selbst Telemetrie- und Positionspakete zurück, dort ist der Abzug im Mesh-Health-Wert voll.

| Auslastung | Bewertung | Empfehlung |
|---|---|---|
| 0 – 10 % | 🟢 Sehr gut | Viel Kapazität frei, keine Maßnahmen nötig |
| 10 – 25 % | 🟢 Gut | Normales, gesundes Mesh |
| 25 – 50 % | 🟡 Erhöht | Position-Update-Rate reduzieren, Short Slow prüfen |
| > 50 % | 🔴 Kritisch | Viele Paketverluste; Telemetrie-Intervalle und Broadcasts reduzieren |

## 🔀 Routing & Pfad-Stabilität

### Hop-Anzahl

Wie oft ein Paket von Relay-Nodes weitergeleitet wurde (Meshtastic-Zählweise: **direkt = 0 Hops**; die Zahl der Funkstrecken ist Hops + 1). Jede Weiterleitung erhöht Latenz und Airtime-Verbrauch.

* 🟢 **0 Hops** – Direktverbindung, optimal
* 🟢 **1–2 Hops** – Normal
* 🟡 **3–5 Hops** – Hoch, hoher Airtime-Verbrauch
* 🔴 **6–7 Hops** – Maximum, sehr ineffizient

### Wegwechsel

Anteil der aufeinanderfolgenden Traceroutes zum selben Ziel, die einen anderen Rückweg genommen haben, zum Beispiel „3 von 12 (25 %)“. Ein unbekannter Hop zählt nicht als Wechsel. Der Anteil hängt nicht davon ab, ob die Traceroutes binnen Minuten oder über Tage verteilt liefen.

Ein wechselnder Weg ist in einem Meshtastic-Netz kein Fehler: Welcher Weiterleiter ein Paket zuerst weitergibt, entscheidet sich bei jedem Paket neu. Der Anteil geht deshalb nur mit kleinem Gewicht in die Bewertung ein, und erst ab vier Vergleichen.

### Hop-Kosten

Wert zwischen 0 und 1 aus den SNR-Werten, die Traceroutes auf den einzelnen Funkstrecken gemessen haben, auf dem Hin- und dem Rückweg. Entscheidend ist die **Reserve über der Dekodiergrenze**: Unterhalb dieser Grenze kann ein Empfänger das Signal nicht mehr lesen, und sie hängt vom Modem-Preset ab.

| Preset | Spreizfaktor | Dekodiergrenze |
|---|---|---|
| ShortFast, ShortTurbo | SF7 | −7,5 dB |
| ShortSlow | SF8 | −10 dB |
| MediumFast | SF9 | −12,5 dB |
| MediumSlow | SF10 | −15 dB |
| LongFast, LongModerate | SF11 | −17,5 dB |
| LongSlow | SF12 | −20 dB |

Ein Median von −5 dB ist auf LongFast eine solide Strecke mit 12,5 dB Reserve, auf ShortSlow mit 5 dB Reserve eine knappe. Der Client nimmt das Preset aus der Konfiguration des verbundenen Nodes.

* 70 % der Hop-Kosten: die Reserve. Ab 15 dB Reserve sind es 0, an der Grenze 1
* 30 %: wie stark der SNR ein und derselben Strecke von Traceroute zu Traceroute schwankt

## 👥 Nachbarn (Neighbors)

Zeigt alle Nodes, die der ausgewählte Node direkt (0 Hops, ohne Relay) hört. Pro Nachbar wird der SNR der direkten Verbindung und der zeitliche Trend angezeigt. Viele stabile Nachbarn bedeuten eine gute Einbindung ins Mesh; wenige oder instabile Nachbarn zeigen Reichweitenprobleme.

## ⏱️ Airtime

Gibt an, wie viel Sendezeit (TX-Airtime) und Empfangszeit (RX-Airtime) der Node belegt. Nodes mit hoher TX-Airtime erhöhen die Kanalauslastung für alle anderen Nodes im Bereich. Telemetrie-Intervalle und Broadcast-Häufigkeit sollten entsprechend angepasst werden.

## 📻 Eigenes Funkgerät (LED „Funk“)

Die Firmware zählt selbst mit, wie es ihrem Funkgerät geht (LocalStats). Der Client ruft diese Zähler direkt nach dem Verbinden und danach alle fünf Minuten vom eigenen Node ab. Die Anfrage bleibt im Node und kostet keine Sendezeit. Die LED „Funk“ wertet die letzten drei Stunden aus:

| Wert | Bedeutung | 🟡 Gelb | 🔴 Rot |
|---|---|---|---|
| **Fehlerhafte Pakete** | Anteil der empfangenen Pakete mit Prüfsummenfehler. Kollisionen und Störungen treiben ihn hoch. Rund 20 % sind in einem belebten Mesh normal | über 30 % | über 40 % |
| **Grundrauschen** | Pegel auf dem leeren Kanal, verglichen mit dem üblichen Wert dieses Nodes | 4 dB darüber | 8 dB darüber |
| **Verworfene Sendungen** | Pakete, die das Funkgerät nicht loswurde | ab der ersten | – |
| **Eigene Sendezeit** | Anteil der Stunde, den der eigene Node gesendet hat, gegen die Duty-Cycle-Grenze der Region (EU868: 10 %) | ab der Hälfte der Grenze | ab 90 % der Grenze |

Dazu nennt der Tooltip zwei Werte ohne Wertung: **mehrfach gehört** (dasselbe Paket kam über mehrere Weiterleiter an, ein Zeichen guter Anbindung) und **abgebrochene Weiterleitungen** (ein anderer Node war schneller).

Ab der Hälfte der Duty-Cycle-Grenze hält die Firmware selbst Telemetrie- und Positionspakete zurück. Das Grundrauschen liefert nicht jede Firmware: Im Test kam es mit 2.8.1 und 2.8.3, mit 2.7.21 nicht. Ohne den Wert bleibt dieser Teil leer.

## 🔧 LED-Ampel „Netz:“ – Bedeutung auf einen Blick

Die Leiste **„Netz:“** im Hauptfenster bewertet die Funkumgebung des Nodes, mit dem der Client gerade verbunden ist. Wer mehrere eigene Geräte nutzt: Was ein anderes Gerät gehört hat, zählt nicht mit, und nach einem Gerätewechsel füllen sich die LEDs erst wieder. Wetter/KT, LZ-SNR und NB stützen sich auf die direkt gehörten Nachbarn (siehe [Signal-Trend](#signal-trend)); grau heißt dort: weniger als zwei Nachbarn mit genug Daten.

<img alt="Meshhessen Client – LED-Leiste „Netz“ mit den Tooltips der Pfad-LED und der Funk-LED" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/net-leds.png" />

| LED | 🟢 Grün | 🟡 Gelb | 🔴 Rot | ⚪ Grau |
|---|---|---|---|---|
| Wetter/KT *(Kurzzeit-SNR, 6 h)* | Kein gemeinsamer Abfall | Mindestens ein Viertel der Nachbarn verliert 6 dB | Mindestens zwei Nachbarn und 40 % verlieren gleichzeitig 6 dB (Wetter-Effekt) | Zu wenig Nachbarn mit aktuellen Daten |
| LZ-SNR *(Langzeit-SNR, 7 Tage)* | Kein gemeinsamer Abwärtstrend | Median unter −0,5 dB/Tag und mindestens 60 % der Nachbarn fallen | Median unter −1 dB/Tag und mindestens 75 % fallen | Zu wenig Nachbarn mit Daten |
| NB *(einzelne Nachbarn)* | Kein Nachbar fällt aus der Reihe | Ein Nachbar verliert 9 dB und 5 dB mehr als die anderen | Zwei oder mehr, oder mehr als ein Viertel der Nachbarn | Zu wenig Nachbarn mit aktuellen Daten |
| PS *(Pfade aus eigenen Traceroutes)* | Strecken mit Reserve | Wenig Reserve oder wechselnde Wege | Strecken nahe an der Dekodiergrenze | Kein Traceroute im Fenster |
| Funk *(eigenes Funkgerät)* | Alles im üblichen Rahmen | Siehe Tabelle oben | Siehe Tabelle oben | Noch keine Meldung des Funkgeräts |
| Mesh Health *(Score 0–100 %)* | über 70 % | 40 bis 70 % | unter 40 % | Kein Teil hat Daten |

**Antenne oder Störquelle?** Wird LZ-SNR gelb oder rot, nennt der Tooltip die wahrscheinliche Ursache. Ist das Grundrauschen im selben Zeitraum gestiegen, sind die Nachbarn so laut wie vorher und die Umgebung ist lauter geworden: eine Störquelle in der Nähe. Ist es unverändert, bleibt die eigene Seite: Antenne, Kabel, Stecker oder Standort. Ohne Grundrauschen-Werte lässt sich das nicht unterscheiden.

**Mesh Health** setzt sich aus sechs Teilen zusammen:

| Teil | Gewicht | Voller Abzug bei |
|---|---|---|
| Hop-Kosten | 25 % | Strecken an der Dekodiergrenze |
| Wegwechsel | 5 % | jeder Traceroute nimmt einen anderen Weg |
| Empfangsrate | 25 % | Funkstille |
| Kanalauslastung | 20 % | 25 %, ab da hält die Firmware Pakete zurück |
| Funkgerät | 15 % | 40 % fehlerhafte Pakete oder 8 dB mehr Grundrauschen |
| Eigene Sendezeit | 10 % | Duty-Cycle-Grenze erreicht |

Ein Teil ohne Daten zählt nicht als „perfekt“, der Wert wird aus den übrigen Teilen gebildet.

Die **Empfangsrate** vergleicht die per Funk empfangenen Pakete der letzten zwei Stunden mit dem üblichen Wert für den Tag bzw. die Nacht. Der übliche Wert ist der Median über die Stunden, in denen der Client aufgezeichnet hat; Stunden, in denen er nicht lief, verdünnen ihn nicht, und eine Pause zwischen zwei Sitzungen gilt nicht als Funkstille. Was der MQTT-Broker geliefert hat, zählt nicht. Bis 70 % des üblichen Werts gibt es keinen Abzug, denn so weit schwankt die Rate von sich aus. Kurz nach dem Verbinden und kurz nach Sonnenauf- oder -untergang wartet der Client, bis das aktuelle Fenster mindestens eine Viertelstunde umfasst. Ist der Client verbunden und hört nichts, sinkt die Rate auf null.

Die Grenzwerte sind an 80 Tagen Aufzeichnung einer Station geprüft. Sie stehen im Quelltext an einer Stelle (`MeshHealthThresholds`).

## 🛠️ Maßnahmen zur Fehlerbehebung

* **Schlechtes Signal (SNR/RSSI niedrig):** Antenne auf festen Sitz und Beschädigung prüfen. Standort erhöhen – freies Sichtfeld verbessert LoRa-Reichweite erheblich. Antennen-Polarisation beachten (vertikal). Relay-Node als Zwischenstation aufstellen.
* **Fallender Signal-Trend:** Wetterbedingungen beobachten (Feuchtigkeit, Regen dämpfen das Signal). Antenne auf Wassereintritt prüfen (Outdoor-Nodes). Frequenz-Offset des Nodes überprüfen.
* **Hohe Kanalauslastung (> 25 %):** Modem-Preset auf *Short Slow* setzen (höhere Datenrate durch niedrigeren Spreading Factor = kürzere Airtime pro Paket). Position-Update-Rate in der Firmware reduzieren (z. B. auf alle 10–30 Minuten). Telemetrie-Intervalle (Gerät, Umwelt) erhöhen. Unnötige Broadcasts (z. B. häufige Nachrichten) minimieren.
* **Schwache Funkstrecken (PS gelb oder rot):** Die Reserve über der Dekodiergrenze ist klein. Mit [Traceroute](traceroute.md) die Strecke mit dem niedrigsten SNR suchen, dann Antenne und Standort des eigenen Nodes oder des schwächsten Weiterleiters verbessern. Wechselnde Wege allein sind kein Fehler.
* **LZ-SNR gelb oder rot:** Den Tooltip lesen. Nennt er eine Störquelle, gelten die Schritte unter „Grundrauschen gestiegen“. Nennt er die eigene Seite: Antenne, Kabel und Stecker auf festen Sitz und Wassereintritt prüfen, Standort prüfen.
* **Viele fehlerhafte Pakete (Funk gelb oder rot):** Meist Kollisionen in einem ausgelasteten Kanal: Kanalauslastung prüfen und die Schritte dort anwenden. Bleibt die Auslastung niedrig, stört etwas in der Nähe der Antenne.
* **Grundrauschen gestiegen:** Störquelle in der Nähe der Antenne suchen, zum Beispiel ein neues Schaltnetzteil, ein USB-3-Gerät, ein LED-Treiber oder ein Wechselrichter. Antenne weiter weg oder höher setzen. Bei einer dauerhaften Störung hilft ein Bandpassfilter für 868 MHz.
* **Eigene Sendezeit nahe der Duty-Cycle-Grenze:** Intervalle für Position und Telemetrie am eigenen Node verlängern und weniger Anfragen von Hand senden. Leitet der Node viel weiter, wirkt ein Preset mit kürzerer Sendezeit je Paket am stärksten.
* **Hoher Nachtabfall der Batterie:** Stromsparoptionen rollenabhängig prüfen: Clients/Tracker profitieren von Power-Saving/Deep-Sleep, Router sollen dauerhaft empfangsbereit bleiben. Display-Timeout reduzieren. Netzteil / Solar-Panel prüfen. Ladecontroller auf korrekte Funktion überprüfen.
* **Wenige oder keine Nachbarn:** Kanal-Einstellungen (Frequenz, Modem-Preset) mit Nachbar-Nodes abgleichen. Antenne und Standort verbessern. Mesh-Dichte in der Region erhöhen (weiteren Node aufstellen).

> 📖 Kurzdefinitionen aller Begriffe stehen im [Glossar](glossar.md); wie du diese Werte als Dashboard überwachst, zeigt das [How-to im Telemetrie-Kapitel](telemetrie.md).
