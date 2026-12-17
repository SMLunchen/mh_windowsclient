<!-- Inhaltlich bewusst dupliziert von docs/index.html (#telemetrie) — die Hilfe
     soll auf Website UND im Handbuch stehen. Änderungen bitte an beiden Stellen
     nachziehen. -->
# 📈 Messwerte verstehen

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/metrics/)

Der Meshhessen Client speichert alle empfangenen Telemetrie-Daten in einer lokalen SQLite-Datenbank und wertet sie automatisch aus. Über das Node-Kontextmenü → *Telemetrie* öffnet sich das Analyse-Fenster für jeden Node; die LED-Ampeln im Hauptfenster zeigen den Gesamtzustand auf einen Blick. Dieses Kapitel erklärt, **was die Zahlen bedeuten** — wie du sie im Client findest, steht in [Telemetrie & Funkanalyse](telemetrie.md).

## 📶 Signal-Analyse: SNR & RSSI

### SNR – Signal-Rausch-Abstand

Gibt an, wie stark das Nutzsignal gegenüber dem Rauschen ist. LoRa dekodiert dank Spreizung auch Signale unterhalb des Rauschpegels. Wie weit, hängt vom Spreizfaktor des Modem-Presets ab: bis −7,5 dB bei ShortFast, bis −17,5 dB bei LongFast (Tabelle unter [Hop-Kosten](#hop-kosten)). Ein SNR-Wert allein sagt deshalb wenig. Entscheidend ist die **Reserve über der Dekodiergrenze**, und danach bewertet der Client jeden SNR: in der Node-Liste, in den Kacheln, an den Nachrichten und im Telemetrie-Fenster. Das Preset nimmt er aus der Konfiguration des verbundenen Nodes; bis die vorliegt, rechnet er mit LongFast.

| Reserve über der Dekodiergrenze | Bewertung | Farbe |
|---|---|---|
| 15 dB und mehr | Sehr gut | 🟢 grün |
| 10 bis unter 15 dB | Gut | 🟢 hellgrün |
| 5 bis unter 10 dB | Ausreichend | 🟡 gelb |
| 0 bis unter 5 dB | Grenzwertig, Paketverluste wahrscheinlich | 🟠 orange |
| unter 0 dB | Unter der nominellen Dekodiergrenze | 🔴 rot |

Derselbe Empfang mit −8 dB ist je nach Preset etwas anderes:

| Preset | Dekodiergrenze | Reserve bei −8 dB | Bewertung |
|---|---|---|---|
| ShortFast | −7,5 dB | −0,5 dB | unter der Grenze |
| ShortSlow | −10 dB | 2 dB | grenzwertig |
| MediumFast | −12,5 dB | 4,5 dB | grenzwertig |
| MediumSlow | −15 dB | 7 dB | ausreichend |
| LongFast | −17,5 dB | 9,5 dB | ausreichend |
| LongSlow | −20 dB | 12 dB | gut |

Die Stufen sind Faustwerte, keine zugesicherten Empfangsraten. Die Dekodiergrenzen sind typische Werte aus dem Datenblatt des Funkchips und keine scharfe Kante; ein einzelnes Paket kann auch knapp darunter noch ankommen. Farben und Stufen richten sich immer nach den aktuellen Funkeinstellungen des verbundenen Nodes, auch bei älteren Werten in Diagrammen und Tabellen.

### RSSI – Empfangspegel

Der vom Funkchip gemeldete Empfangspegel eines Pakets in dBm. Je nach Funkchip und Messverfahren gehen Rauschen und Störungen in den Wert ein. Ein hoher RSSI allein heißt deshalb noch nicht guter Empfang: Neben einer starken Störquelle kann der RSSI hoch und der SNR trotzdem schlecht sein. Erst RSSI und SNR zusammen ergeben das Bild.

* 🟢 **> −100 dBm** – Gut
* 🟡 **−100 bis −115 dBm** – Grenzwertig
* 🔴 **< −115 dBm** – Schwach

Auch das sind Faustwerte. Wo die Empfangsgrenze liegt, hängt von Bandbreite, Spreizfaktor und Empfänger ab.

### Signal-Trend

Der Client schätzt je direkt gehörtem Nachbarn zwei Trends: kurzfristig in dB pro Stunde (Standard: 6 Stunden) und langfristig in dB pro Tag (Standard: 7 Tage). Ein negativer Trend deutet auf eine sich verschlechternde Verbindung hin – z. B. durch wechselnde Wetterbedingungen oder Hindernisse.

* 🟢 **▲ Steigend** – Signal verbessert sich
* 🟡 **→ Stabil** – Kein signifikanter Trend
* 🔴 **▼ Fallend** – Signal verschlechtert sich

So wird gerechnet:

* **Nur Direktempfang.** Bei einem weitergeleiteten Paket misst das Funkgerät den letzten Weiterleiter, nicht den Absender. Solche Pakete und alles, was über MQTT kam, bleiben außen vor
* **Mediane statt Einzelwerte.** Der SNR einer Strecke schwankt von Paket zu Paket um mehrere dB, und ein Node sendet oft zwei, drei Pakete binnen Sekunden. Die Reihe wird deshalb erst zu einem Median je halber Stunde (kurz) bzw. je sechs Stunden (lang) verdichtet; die Steigung ist der Median aller paarweisen Steigungen (Theil-Sen), einzelne Ausreißer verfälschen sie kaum
* **Ein Trend braucht Daten über das Fenster verteilt.** Kurz: mindestens fünf Empfänge in drei halben Stunden über ein Viertel des Fensters. Lang: mindestens acht Empfänge in vier Abschnitten über ein Drittel des Fensters. Sonst gibt es für diesen Nachbarn keine Aussage
* **„Fallend“ heißt mehrere dB.** Der SNR einer Strecke streut binnen sechs Stunden von sich aus um 1 bis 2 dB. Kurzfristig gilt ein Nachbar erst als fallend, wenn er über das Fenster 6 dB verliert (bei 6 Stunden: 1 dB pro Stunde); langfristig ab 0,25 dB pro Tag
* **Der Trend sieht nur Pakete, die ankommen.** Wird eine Strecke schlechter, gehen zuerst die schwachen Pakete verloren, und was noch durchkommt, sind die starken. Der Median-SNR bleibt dann gleich oder steigt sogar, während die Verbindung einbricht. Der Client hält deshalb daneben fest, wie oft er jeden Nachbarn in den letzten 24 Stunden gehört hat, und vergleicht das mit dessen üblichem Anteil an allen direkten Empfängen. Liegt ein Nachbar unter 30 % davon, nennt ihn der Tooltip der NB-LED als „seltener gehört als üblich“. Das ist ein Hinweis und färbt keine LED: Der Nachbar kann auch seine Sendeintervalle geändert haben oder abgeschaltet sein

## 🔋 Batterie & Spannung

### Batteriestand (%)

* 🟢 **> 50 %** – Gut
* 🟡 **20 – 50 %** – Mittel
* 🔴 **< 20 %** – Niedrig, bald laden

### Nachtabfall

Gibt an, wie viele Prozentpunkte Batterie der Node in der Nacht (kein Solar) verliert. Der Wert hängt von zwei Dingen ab: vom Stromverbrauch und von der Größe des Akkus. 100 mA über zwölf Stunden sind 1,2 Ah. Bei einem Akku mit 3 Ah sind das 40 %, bei 30 Ah 4 %. Ein hoher Nachtabfall beweist also keinen erhöhten Ruhestrom, der Akku kann schlicht klein sein. Die Stufen sind eine Faustregel für übliche Solar-Nodes:

* 🟢 **< 5 %** – Unauffällig
* 🟡 **5 – 15 %** – Erhöht
* 🔴 **> 15 %** – Hoch: Verbrauch und Akkugröße prüfen

Den Batteriestand schätzt die Firmware je nach Hardware aus der Spannung. Bei LiFePO4-Akkus ist das wegen der flachen Entladekurve ungenau: Der Wert bleibt lange hoch und fällt dann schnell.

### Spannung (V)

Rohspannung des Akkus in Volt. Typische LiPo-Werte: 4,2 V = voll geladen, 3,7 V = Nennspannung, rund 3,2 V = untere Betriebsgrenze vieler Geräte. Das gilt für LiPo- und Li-Ion-Zellen; eine LiFePO4-Zelle hat 3,2 V Nennspannung und ist bei rund 3,65 V voll. Solarnodes: Spannung tagsüber deutlich höher als nachts.

## 📡 Kanalauslastung (Channel Utilization)

Die Kanalauslastung gibt an, wie viel Prozent der Zeit der **physische LoRa-Funkkanal** aus Sicht des meldenden Funkgeräts belegt war. Eingerechnet sind eigene Aussendungen, gültig empfangene Pakete und fehlerhafte Empfänge, also auch Störungen und fremde Signale auf der Frequenz. Der Wert gilt für die Funkfrequenz, nicht für einen einzelnen Meshtastic-Kanal: Alle Kanäle mit denselben Funkeinstellungen teilen sich diese Kapazität, ein privater Kanal und der Meshhessen-Kanal also dieselbe. Hohe Kanalauslastung erhöht die Wahrscheinlichkeit von Kollisionen und Paketverlusten. In den Mesh-Health-Wert gehen der eigene Node und seine direkt gehörten Nachbarn ein, jeder mit seinem letzten Wert aus den vergangenen 3 Stunden; der Tooltip nennt die fünf höchsten. Ab 25 % hält die Firmware selbst Telemetrie- und Positionspakete zurück, dort ist der Abzug im Mesh-Health-Wert voll.

| Auslastung | Bewertung | Empfehlung |
|---|---|---|
| 0 – 10 % | 🟢 Sehr gut | Viel Kapazität frei, keine Maßnahmen nötig |
| 10 – 25 % | 🟢 Gut | Normales, gesundes Mesh |
| 25 – 50 % | 🟡 Erhöht | Intervalle für Position und Telemetrie verlängern. Ein schnelleres Modem-Preset nur gemeinsam im ganzen Mesh |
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

Wert zwischen 0 und 1 aus den SNR-Werten, die Traceroutes auf den einzelnen Funkstrecken gemessen haben, auf dem Hin- und dem Rückweg. Entscheidend ist die **Reserve über der Dekodiergrenze**: Unterhalb dieser Grenze kann ein Empfänger das Signal in der Regel nicht mehr lesen. Sie ist ein typischer Wert und keine scharfe Kante, und sie hängt vom Modem-Preset ab.

| Preset | Spreizfaktor | Dekodiergrenze |
|---|---|---|
| ShortTurbo, ShortFast, NarrowFast, TinyFast | SF7 | −7,5 dB |
| ShortSlow, NarrowSlow, TinySlow | SF8 | −10 dB |
| MediumFast, MediumTurbo, LiteFast | SF9 | −12,5 dB |
| MediumSlow, LiteSlow | SF10 | −15 dB |
| LongFast, LongModerate, LongTurbo | SF11 | −17,5 dB |
| LongSlow *(seit Firmware 2.7 abgekündigt)* | SF12 | −20 dB |

Die Presets Lite, Narrow und Tiny gehören zu Regionen mit schmalen Kanälen, zum Beispiel EU_866 und die Amateurfunk-Bänder. Die Dekodiergrenze hängt nur vom Spreizfaktor ab, nicht von der Bandbreite.

Ein Median von −5 dB ist auf LongFast eine solide Strecke mit 12,5 dB Reserve, auf ShortSlow mit 5 dB Reserve eine knappe. Der Client nimmt das Preset aus der Konfiguration des verbundenen Nodes.

* 70 % der Hop-Kosten: die Reserve. Ab 15 dB Reserve sind es 0, an der Grenze 1
* 30 %: wie stark der SNR ein und derselben Strecke von Traceroute zu Traceroute schwankt

## 👥 Nachbarn (Neighbors)

Zeigt alle Nodes, die der ausgewählte Node direkt (0 Hops, ohne Relay) hört. Pro Nachbar wird der SNR der direkten Verbindung und der zeitliche Trend angezeigt. Viele stabile Nachbarn bedeuten eine gute Einbindung ins Mesh. Wenige Nachbarn können an der Reichweite liegen, ebenso aber daran, dass in der Umgebung wenige Nodes stehen. Instabile Nachbarn sprechen eher für knappe Funkstrecken.

Die Liste zeigt die **Empfangsrichtung**: Ein Node kann einen starken Router gut hören, ohne dass der Router ihn hört. Guter Empfang heißt also noch nicht gute Erreichbarkeit. Ob eine Strecke in beide Richtungen trägt, zeigen die „Echten HF-Nachbarn“ im [Telemetrie-Fenster](telemetrie.md) mit SNR in beide Richtungen. Die Gegenrichtung gilt als belegt, wenn der Nachbar den Node in seinen NeighborInfo-Paketen nennt oder ein Traceroute sie gemessen hat.

## ⏱️ Airtime

Der Client zeigt zwei Werte, die die Firmware des Nodes selbst meldet: die **Kanalauslastung** (siehe oben) und die **eigene Sendezeit** (Air Util TX), den Anteil der letzten Stunde, in dem der Node gesendet hat. Beide sind gemessen, nicht geschätzt. Eine Empfangszeit meldet die Firmware nicht als eigenen Wert, sie steckt in der Kanalauslastung. Nodes mit hoher Sendezeit erhöhen die Kanalauslastung für alle anderen Nodes im Bereich. Telemetrie-Intervalle und Broadcast-Häufigkeit sollten entsprechend angepasst werden.

## 📻 Eigenes Funkgerät (LED „Funk“)

Die Firmware zählt selbst mit, wie es ihrem Funkgerät geht (LocalStats). Der Client ruft diese Zähler direkt nach dem Verbinden und danach alle fünf Minuten vom eigenen Node ab. Die Anfrage bleibt im Node und kostet keine Sendezeit. Die LED „Funk“ wertet die letzten drei Stunden aus:

| Wert | Bedeutung | 🟡 Gelb | 🔴 Rot |
|---|---|---|---|
| **Fehlerhafte Pakete** | Anteil der empfangenen Pakete, die die Firmware als fehlerhaft zählt: Prüfsummenfehler, beschädigte Paketköpfe und Pakete, die gegen das Protokoll verstoßen. Kollisionen und Störungen treiben ihn hoch. In unseren Langzeitmessungen lagen auch gut funktionierende Standorte um 20 %; der Wert hängt von Standort und Gerät ab | über 30 % | über 40 % |
| **Grundrauschen** | Pegel auf dem leeren Kanal, verglichen mit dem üblichen Wert dieses Nodes | 4 dB darüber | 8 dB darüber |
| **Verworfene Sendungen** | Pakete, die das Funkgerät nicht loswurde | ab der ersten | – |
| **Eigene Sendezeit** | Anteil der Stunde, den der eigene Node gesendet hat, gegen die Duty-Cycle-Grenze der Region (Meshtastic-Region EU_868, 869,4 bis 869,65 MHz: 10 %) | ab der Hälfte der Grenze | ab 90 % der Grenze |

Dazu nennt der Tooltip zwei Werte ohne Wertung:

* **Mehrfach gehört:** Dasselbe Paket kam über mehrere Weiterleiter an. Das zeigt, dass mehrere Weiterleiter in Reichweite sind. Ein hoher Anteil heißt aber auch, dass im Mesh mehr weitergeleitet wird als nötig, zum Beispiel durch viele Nodes in Router-Rollen; das kostet Sendezeit
* **Abgebrochene Weiterleitungen:** Der Node wollte ein Paket weiterleiten, ein anderer war schneller. Bei den Router-Rollen bleibt der Zähler immer auf null, denn sie warten nicht auf andere. Null heißt dort also nicht, dass keine anderen Weiterleiter da sind

Ab der Hälfte der Duty-Cycle-Grenze hält die Firmware selbst Telemetrie- und Positionspakete zurück. Bewertet wird der Abstand zur gesetzlichen Grenze, nicht die Aufgabe des Nodes: Ein zentraler Weiterleiter sendet viel, weil er weiterleitet, und das ist kein Fehler des Geräts. Das Grundrauschen liefert nicht jede Firmware: Im Test kam es mit 2.8.1 und 2.8.3, mit 2.7.21 nicht. Ohne den Wert bleibt dieser Teil leer.

## 🔧 LED-Ampel „Netz:“ – Bedeutung auf einen Blick

Die Leiste **„Netz:“** im Hauptfenster bewertet die Funkumgebung des Nodes, mit dem der Client gerade verbunden ist. Wer mehrere eigene Geräte nutzt: Was ein anderes Gerät gehört hat, zählt nicht mit, und nach einem Gerätewechsel füllen sich die LEDs erst wieder. KT-SNR, LZ-SNR und NB stützen sich auf die direkt gehörten Nachbarn (siehe [Signal-Trend](#signal-trend)); grau heißt dort: weniger als zwei Nachbarn mit genug Daten.

<img alt="Meshhessen Client – LED-Leiste „Netz“ mit den Tooltips der Pfad-LED, der Funk-LED und des Mesh-Health-Werts samt Datenabdeckung" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/net-leds.png" />

| LED | 🟢 Grün | 🟡 Gelb | 🔴 Rot | ⚪ Grau |
|---|---|---|---|---|
| KT-SNR *(Kurzzeit-SNR, 6 h)* | Kein gemeinsamer Abfall | Mindestens ein Viertel der Nachbarn verliert 6 dB | Mindestens zwei Nachbarn und 40 % verlieren gleichzeitig 6 dB (gemeinsame Ursache, oft Wetterfolgen) | Zu wenig Nachbarn mit aktuellen Daten |
| LZ-SNR *(Langzeit-SNR, 7 Tage)* | Kein gemeinsamer Abwärtstrend | Median unter −0,5 dB/Tag und mindestens 60 % der Nachbarn fallen | Median unter −1 dB/Tag und mindestens 75 % fallen | Zu wenig Nachbarn mit Daten |
| NB *(einzelne Nachbarn)* | Kein Nachbar fällt aus der Reihe | Ein Nachbar verliert 9 dB und 5 dB mehr als die anderen | Zwei oder mehr, oder mehr als ein Viertel der Nachbarn | Zu wenig Nachbarn mit aktuellen Daten |
| PS *(Pfade aus eigenen Traceroutes)* | Strecken mit Reserve | Wenig Reserve oder wechselnde Wege | Strecken nahe an der Dekodiergrenze | Kein Traceroute im Fenster |
| Funk *(eigenes Funkgerät)* | Alles im üblichen Rahmen | Siehe Tabelle oben | Siehe Tabelle oben | Noch keine Meldung des Funkgeräts |
| Mesh Health *(Score 0–100 %)* | über 70 % | 40 bis 70 % | unter 40 % | Kein Teil hat Daten |

Die LED **KT-SNR** hieß bis Version 1.7.4.2 „Wetter/KT“. Sie misst kein Wetter, sondern ob der Kurzzeit-SNR mehrerer Nachbarn gleichzeitig fällt. Wetterfolgen sind dafür eine von mehreren Ursachen, ebenso kommen die eigene Antenne, ein Stecker oder eine Störquelle in Frage.

**Neue Funkeinstellungen, neuer Auswertungszeitraum.** Bekommt der Node eine andere Region, ein anderes Modem-Preset oder eine andere Frequenz, hört er danach ein anderes Funkumfeld: Der SNR derselben Strecke ändert sich mit der Bandbreite, die Dekodiergrenze mit dem Spreizfaktor, und nach einem Preset-Wechsel ist es ein anderes Mesh. Der Client merkt sich je eigenem Node die Funkeinstellungen und wertet für die LEDs nur aus, was seit der letzten Änderung aufgezeichnet wurde. Die LEDs werden nach einer Änderung grau und füllen sich neu, der Mesh-Health-Tooltip nennt den Zeitpunkt. Diagramme und Tabellen zeigen weiter den ganzen Verlauf.

**Antenne oder Störquelle?** Wird LZ-SNR gelb oder rot, nennt der Tooltip einen **Hinweis auf die Ursache**, keine Diagnose:

| Beobachtung | Spricht für | Was es nicht ausschließt |
|---|---|---|
| SNR fällt, Grundrauschen ist im selben Zeitraum gestiegen | Eine Störquelle in der Nähe: Die Nachbarn sind so laut wie vorher, die Umgebung ist lauter geworden | Ein Fehler am Empfänger, der das Rauschen anhebt |
| SNR fällt, Grundrauschen ist unverändert | Die eigene Seite oder den Ausbreitungsweg: Antenne, Kabel, Stecker, Standort | Bewuchs oder Bebauung im Weg, geänderte Ausbreitungsbedingungen, Frequenzabweichung, Änderungen an mehreren Gegenstationen zugleich |
| Kein Grundrauschen-Wert | Nichts | Alles |

Das Grundrauschen kennt der Client nur zu den Zeitpunkten, an denen das Funkgerät es gemeldet hat. Eine Störung, die zwischen zwei Meldungen kommt und geht, sieht er nicht.

**Mesh Health** setzt sich aus sechs Teilen zusammen:

| Teil | Gewicht | Voller Abzug bei |
|---|---|---|
| Hop-Kosten | 25 % | Strecken an der Dekodiergrenze |
| Wegwechsel | 5 % | jeder Traceroute nimmt einen anderen Weg |
| Empfangsrate | 25 % | Funkstille |
| Kanalauslastung | 20 % | 25 %, ab da hält die Firmware Pakete zurück |
| Funkgerät | 15 % | 40 % fehlerhafte Pakete oder 8 dB mehr Grundrauschen |
| Eigene Sendezeit | 10 % | Duty-Cycle-Grenze erreicht |

Ein Teil ohne Daten zählt nicht als „perfekt“, der Wert wird aus den übrigen Teilen gebildet. Deshalb steht neben dem Wert die **Datenabdeckung**: der Anteil des Gewichts, für den Messdaten vorliegen. Liegen nur Kanalauslastung und Funkgerät vor, sind das 35 %. „Mesh Health 94 % · Datenabdeckung 35 %“ sagt deutlich weniger als derselbe Wert mit voller Abdeckung. In der LED-Leiste steht die Abdeckung klein neben dem Wert, solange ein Teil fehlt; der Tooltip nennt die fehlenden Teile.

Die Datenabdeckung sagt, welche Teile Daten haben, nicht wie viele. Der Tooltip nennt deshalb auch die **Datenbasis**: über wie viele Tage der Node aufgezeichnet wurde, wie viele direkte Nachbarn im Fenster liegen, und bei den einzelnen Teilen die Zahl der Messungen. 94 % aus einem Tag mit zwei Nachbarn sind etwas anderes als 94 % aus 80 Tagen mit dreißig.

Zwei Dinge zur Einordnung:

* **Der Wert beschreibt die Funkumgebung, die der verbundene Node beobachtet**, nicht den Zustand des ganzen Meshes. Ein anderer Standort kommt für dasselbe Mesh zu einem anderen Wert
* **Die Teile hängen zusammen.** Ein ausgelasteter Kanal erhöht die Kanalauslastung, den Anteil fehlerhafter Pakete und oft auch die eigene Sendezeit. Eine einzelne Ursache zieht den Wert dann an mehreren Stellen herunter. Das ist gewollt, denn sie trifft den Node auch mehrfach; der Wert ist aber kein Maß mit unabhängigen Teilen

Die **Empfangsrate** vergleicht die per Funk empfangenen Pakete der letzten zwei Stunden mit dem üblichen Wert für den Tag bzw. die Nacht. Der übliche Wert ist der Median über die Stunden, in denen der Client aufgezeichnet hat; Stunden, in denen er nicht lief, verdünnen ihn nicht, und eine Pause zwischen zwei Sitzungen gilt nicht als Funkstille. Was der MQTT-Broker geliefert hat, zählt nicht. Bis 70 % des üblichen Werts gibt es keinen Abzug, denn so weit schwankt die Rate von sich aus. Kurz nach dem Verbinden und kurz nach Sonnenauf- oder -untergang wartet der Client, bis das aktuelle Fenster mindestens eine Viertelstunde umfasst. Ist der Client verbunden und hört nichts, sinkt die Rate auf null. Der übliche Wert läuft mit: Er stammt aus dem Langzeit-Fenster der Signal-Analyse, im Standard sieben Tage. Sinkt die Empfangsrate über Wochen langsam, sinkt der Vergleichswert mit, und dieser Teil bleibt unauffällig. Für solche schleichenden Veränderungen ist die Zeitreihe „Pakete/h“ im [Dashboard](telemetrie.md) über 30 oder 90 Tage das passende Werkzeug.

Die Grenzwerte sind an 80 Tagen Aufzeichnung einer Station geprüft, sie sind Erfahrungswerte und keine Meshtastic-Vorgaben. Sie stehen im Quelltext an einer Stelle (`MeshHealthThresholds`).

## 🛠️ Maßnahmen zur Fehlerbehebung

* **Schlechtes Signal (SNR/RSSI niedrig):** Antenne auf festen Sitz und Beschädigung prüfen. Standort erhöhen – freies Sichtfeld verbessert LoRa-Reichweite erheblich. Antennen-Polarisation beachten (vertikal). Relay-Node als Zwischenstation aufstellen.
* **Fallender Signal-Trend:** Regen selbst dämpft ein Signal bei 868 MHz kaum. Was nach Wetter aussieht, sind meist dessen Folgen: nasser Bewuchs im Ausbreitungsweg, Wasser in Antenne oder Steckern, verstimmte Antenne durch Nässe, Schnee oder Eis, dazu geänderte Ausbreitungsbedingungen in der Troposphäre. Erholt sich der SNR nach dem Abtrocknen, war es der Weg; bleibt er unten, Antenne und Stecker auf Wassereintritt prüfen (Outdoor-Nodes). Frequenz-Offset des Nodes überprüfen.
* **Hohe Kanalauslastung (> 25 %):** Zuerst am eigenen Node: Position-Update-Rate reduzieren (z. B. auf alle 10–30 Minuten), Telemetrie-Intervalle (Gerät, Umwelt) erhöhen, unnötige Broadcasts minimieren. Ein schnelleres Modem-Preset verkürzt die Sendezeit je Paket, hilft aber nur als **abgestimmte Umstellung des ganzen Meshes**: Wer seinen Node allein umstellt, hört das bisherige Mesh nicht mehr. Schneller heißt dabei kleinerer Spreizfaktor oder größere Bandbreite; von ShortFast auf ShortSlow zu wechseln wäre ein Schritt in die falsche Richtung.
* **Schwache Funkstrecken (PS gelb oder rot):** Die Reserve über der Dekodiergrenze ist klein. Mit [Traceroute](traceroute.md) die Strecke mit dem niedrigsten SNR suchen, dann Antenne und Standort des eigenen Nodes oder des schwächsten Weiterleiters verbessern. Wechselnde Wege allein sind kein Fehler.
* **LZ-SNR gelb oder rot:** Den Tooltip lesen. Nennt er eine Störquelle, gelten die Schritte unter „Grundrauschen gestiegen“. Nennt er die eigene Seite: Antenne, Kabel und Stecker auf festen Sitz und Wassereintritt prüfen, Standort prüfen.
* **Viele fehlerhafte Pakete (Funk gelb oder rot):** Meist Kollisionen in einem ausgelasteten Kanal: Kanalauslastung prüfen und die Schritte dort anwenden. Bleibt die Auslastung niedrig, stört etwas in der Nähe der Antenne.
* **Grundrauschen gestiegen:** Störquelle in der Nähe der Antenne suchen, zum Beispiel ein neues Schaltnetzteil, ein USB-3-Gerät, ein LED-Treiber oder ein Wechselrichter. Antenne weiter weg oder höher setzen. Bei einer dauerhaften Störung hilft ein Bandpassfilter für 868 MHz.
* **Eigene Sendezeit nahe der Duty-Cycle-Grenze:** Intervalle für Position und Telemetrie am eigenen Node verlängern und weniger Anfragen von Hand senden. Leitet der Node viel weiter, wirkt ein Preset mit kürzerer Sendezeit je Paket am stärksten, als gemeinsame Umstellung des ganzen Meshes.
* **Hoher Nachtabfall der Batterie:** Zuerst klären, ob der Akku für den Verbrauch groß genug ist (Rechnung unter [Nachtabfall](#nachtabfall)). Dann die Stromsparoptionen nach Rolle prüfen: Tracker und Sensoren profitieren von Power-Saving und Deep-Sleep; ein Node, der dauerhaft empfangen oder weiterleiten soll, kann nicht schlafen. Display-Timeout reduzieren. Netzteil, Solar-Panel und Ladecontroller prüfen.
* **Ein Nachbar wird seltener gehört als üblich (Tooltip der NB-LED):** Prüfen, ob der Node noch läuft und ob sich seine Sendeintervalle geändert haben. Wenn nicht, verliert die Strecke Pakete, auch wenn ihr SNR-Trend unauffällig aussieht: Antenne und Weg zu diesem Nachbarn prüfen und mit einem [Traceroute](traceroute.md) gegenprüfen.
* **Wenige oder keine Nachbarn:** Erst prüfen, ob in Reichweite überhaupt Nodes stehen. Dann die Funkeinstellungen (Region, Modem-Preset, Frequenz) mit den Nachbar-Nodes abgleichen. Antenne und Standort verbessern. Mesh-Dichte in der Region erhöhen (weiteren Node aufstellen).

> 📖 Kurzdefinitionen aller Begriffe stehen im [Glossar](glossar.md); wie du diese Werte als Dashboard überwachst, zeigt das [How-to im Telemetrie-Kapitel](telemetrie.md).
