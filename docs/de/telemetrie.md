# 📊 Telemetrie & Funkanalyse

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/telemetry/)

## Telemetrie-Datenbank & Dashboard

* **Persistente Telemetrie-Datenbank** – empfangene Paket- und Gerätedaten werden lokal in einer SQLite-Datenbank gespeichert
  * **Zeitstempel = Empfangszeit des Nodes.** Der Node puffert Pakete, solange kein Programm verbunden ist. Dieser Rückstand wird mit der Zeit gespeichert, zu der der Node ihn gehört hat, nicht mit dem Verbindungszeitpunkt. Hat der Node keine gültige Uhrzeit, gilt die aktuelle Zeit
  * **Alle Telemetrie-Arten werden gespeichert:** Geräte- und Umweltwerte, Boden und Wasser, **Luftqualität** (Feinstaub PM1 bis PM10, Partikelzahlen, CO₂, VOC- und NOx-Index, Formaldehyd), **Strommessung** (Spannung und Strom der Kanäle 1 bis 3), **Gesundheit** (Puls, Sauerstoffsättigung, Körpertemperatur) und **Host-Werte** eines Linux-Nodes (Laufzeit, freier Speicher, Plattenplatz, Last). Alle stehen im Dashboard zur Auswahl; als Kartenebene nur die ortsbezogenen
  * **Eigene Pakete zählen nicht als Empfang:** Was der verbundene Node selbst erzeugt, wird ausgewertet, steht aber nicht in der Paketstatistik
* **Telemetrie-Dashboard** – frei konfigurierbares Widget-Dashboard mit benannten Dashboards (📊-Button in der Toolbar):
  * **14 Widget-Typen:** Linie, Fläche, Balken, Scatter, Gauge, Stat-Wert, Heatmap, Histogramm, Candlestick, State-Timeline, Ranking, Multi-Stat, Mesh-Health, Uhrzeit
  * Multi-Node-Support, alle Metriken: SNR, RSSI, Batterie, Spannung, Kanal-/TX-Auslastung, Temperatur, Luftfeuchtigkeit, Luftdruck, **Strahlung** (µR/h, auf Wunsch in µSv/h — Einstellung „Strahlung in µSv/h anzeigen"; umgerechnet wird mit 100 µR/h je µSv/h, einer groben Näherung, die von Strahlungsart und Energie abhängt), **⚡ Blitze/1 h und Gewitter-Distanz** (AS3935-Blitzsensor; für Gewitter-Alarme die *untere* Alarm-Grenze nutzen: „Alarm, wenn Distanz < 10 km"), **Bodenfeuchte und Boden-pH** (Boden-/Wassersonden), Pakete/h, Noise Floor, RX/TX-Statistiken, Funk-Echo
  * Boden-/Wasserchemie (pH, Leitfähigkeit, NPK, gelöster Sauerstoff, Trübung u. a.) wird vollständig erfasst und ist auch als Karten-Overlay wählbar
  * Widgets per Drag-and-Drop anordnen, frei skalierbar (Resize-Griff), editierbar, duplizierbar, Auto-Refresh
  * **Zoom/Pan auf der Zeitachse** (bleibt über den Auto-Refresh erhalten; Doppelklick setzt zurück), Tag/Nacht-Schattierung
  * **Warn- & Alarm-Zonen (Grafana-Stil):** pro Widget je eine Warn- und Alarm-Grenze nach oben und unten; Gauge/Stat/Charts färben sich grün/orange/rot nach Zone, **Windows-Toasts** melden jeden Zonen-Wechsel (inkl. ✅ Entwarnung)
  * **Export:** CSV (wahlweise für deutsches Excel), Widget als PNG, Bild in Zwischenablage, ganze Dashboards als JSON teilen (Export/Import)
  * **Vollbild-Modus (F11)** für Wandmonitore; Fensterposition und zuletzt aktives Dashboard werden gemerkt
  * **Automatische Telemetrie-Abfragen (📥):** bis zu 4 Nodes werden aktiv nach LocalStats/Umwelt-/Gerätedaten gefragt (mesh-schonend: LocalStats max. 1×/h, anderes max. alle 30 min); aus den Zähler-Deltas entstehen Raten in Pakete/h. Lag zwischen zwei Meldungen ein Neustart des Funkgeräts (die Betriebszeit fällt zurück oder der Zähler steht niedriger), liefert dieses Intervall keinen Wert
  * Dark & Light Mode, Theme-adaptiv, folgt Windows-Theme-Wechseln live; Persistenz in `dashboards.json`
* **Telemetrie-Fenster eines Nodes** (Rechtsklick auf einen Node → „Telemetrie“) – Tabs für Signal, Power, Airtime, Routing, Messwerte und Nachbarn:
  * **„Aktuell“ oben in jedem Tab:** der jüngste Wert mit Zeitpunkt und Alter, unabhängig vom gewählten Zeitraum: SNR und RSSI des letzten direkten Empfangs, Akku, Spannung und Uptime, Kanalauslastung und Sendezeit, Hops des letzten Pakets. Die Statistik darunter bleibt die Auswertung über den Zeitraum. Die Werte frischen sich bei offenem Fenster zweimal pro Minute auf
  * **Verlauf als kleine Plots:** neben der Statistik steht je Messwert ein kleiner Plot über den gewählten Zeitraum, im Tab „Messwerte“ unter jeder Gruppe. Einen Plot gibt es nur für Werte, die der Node wirklich gemeldet hat, bei mindestens zwei Messungen im Zeitraum. Das gilt für jeden Sensor, auch für Strahlung, Bodenfeuchte oder die Strom-Messkanäle. Die Linie bricht ab, wo der Node länger schwieg. Die Maus über dem Plot zeigt Wert und Uhrzeit der Messung darunter, ein Klick öffnet den großen Plot mit diesem Messwert
  * **Node lädt oder hängt am Netz:** In diesem Zustand meldet die Firmware keinen Ladestand, sondern den Wert 101. Der Tab „Power“ zeigt dann „🔌 lädt oder am Netz“, die gemeldete Spannung und einen daraus **geschätzten Ladestand**. Die Schätzung folgt der Tabelle der Firmware für eine Li-Ion-Zelle. Am Ladegerät liegt die Spannung höher als die der Zelle, der echte Stand ist dann niedriger. Solche Messungen zählen nicht in „Batterie Ø“, ihr Anteil steht in der Zeile „Am Netz oder beim Laden“
  * **Paxcounter:** Nodes mit Paxcounter-Modul melden, wie viele WLAN- und Bluetooth-Geräte sie in der Nähe gezählt haben. Die Werte stehen im Tab „Messwerte“ in der Gruppe Umwelt und lassen sich über „Informationen anfordern“ abrufen
  * **Tab „Messwerte“:** alle Sensorwerte, die der Node gemeldet hat, nach Art gruppiert: Umwelt, Luftqualität, Boden und Wasser, Strom-Messkanäle, Gesundheit und Host. Je Wert stehen der jüngste Stand mit Uhrzeit und Minimum, Maximum und Mittel im gewählten Zeitraum. Aus Temperatur und Luftfeuchte errechnet der Client den **Taupunkt**
  * **„🔄 Jetzt abfragen“ in jedem Tab:** fragt den Node direkt nach den aktuellen Werten des Tabs: Signal und Routing nach den LocalStats, Power und Airtime nach den Gerätedaten, Nachbarn nach der Nachbartabelle, im Tab „Messwerte“ je Gruppe. Der Knopf zeigt, wann gefragt wurde und wann die Antwort kam. Bleibt sie 90 Sekunden aus, steht das dort: Der Node hat diese Werte nicht, ist nicht erreichbar oder antwortet später
  * **Zehn Sekunden Pause:** Das Funkgerät nimmt vom Client nur eine Telemetrie-Abfrage alle zehn Sekunden an. Die Knöpfe pausieren deshalb nach jeder Abfrage gemeinsam. Lehnt das Gerät doch eine ab, etwa weil der Client selbst gerade abgefragt hat, steht der Grund neben dem Knopf
  * Auch der **eigene Node** lässt sich so abfragen. Das Funkgerät antwortet dem Client direkt, gesendet wird dabei nichts
  * **Unabhängiges Fenster** – kann auf einem zweiten Monitor platziert werden

Der Tab „Power“ eines Solar-Nodes, der gerade lädt: oben Stecker, geschätzter Ladestand und Spannung, rechts der Verlauf. Die Akku-Linie setzt in den Ladephasen aus, die Spannung läuft durch:
<img alt="Meshhessen Client – Telemetrie-Fenster eines Nodes, Tab Power: aktueller Stand mit Stecker, geschätztem Ladestand, Spannung und Uptime, daneben kleine Plots für Batterie und Spannung über sieben Tage" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-telemetry-power-charging.png" />

Der Tab „Messwerte“ mit einem Plot je gemeldetem Wert, hier auch Bodenfeuchte und Strahlung:
<img alt="Meshhessen Client – Telemetrie-Fenster eines Nodes, Tab Messwerte: Tabelle der Umweltwerte und darunter je Messwert ein kleiner Plot über sieben Tage, darunter Bodenfeuchte und Strahlung" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-telemetry-sensors-trend.png" />

Der Tab „Messwerte“ nach einem Klick auf „Jetzt abfragen“. Neben dem Knopf steht, von wann die neuen Werte sind. Die übrigen Knöpfe pausieren zehn Sekunden:
<img alt="Meshhessen Client – Telemetrie-Fenster eines Nodes, Tab Messwerte: Umwelt- und Luftqualitätswerte mit aktuellem Stand, Uhrzeit, Minimum, Maximum und Mittel, dazu der Knopf Jetzt abfragen mit Rückmeldung" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-telemetry-sensors.png" />

**📊 Telemetrie-Dashboard** – frei konfigurierbare Widgets mit Schwellwert-Alarmen, Auto-Refresh und Vollbild:
<img alt="Meshhessen Client – Telemetrie-Dashboard mit konfigurierbaren Widgets: Gauges, Heatmaps, Mesh-Health und Schwellwert-Alarmen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/telemetry-dashboard.png" />

## How-to: Dashboard anlegen, Alarm einrichten, Werte deuten

**Ziel:** Ein Dashboard, das die Batterie deines Solar-Routers überwacht und dich warnt, bevor er nachts leerläuft.

1. **Öffnen:** 📊-Button in der Toolbar des Hauptfensters → beim ersten Öffnen ist das Fenster leer; mit „+ Neu“ legst du dein erstes Dashboard an (Namensvorschlag „Dashboard 1“ — nenn es z. B. „Solar-Monitoring“)
2. **Widget hinzufügen:** „+ Widget hinzufügen“ → Typ wählen (für Batterie: **Zeitverlauf/Linie**), Node(s) anhaken, Metrik **Batterie (%)**, Zeitraum **7 Tage** (voreingestellt) → OK. Auf der fertigen Karte schaltest du per 1d/7d/14d/30d-Buttons um, sortierst per ⠿-Griff um und skalierst am Griff unten rechts
3. **Alarm einrichten:** Im Widget-Editor unter **„Schwellwerte & Alarme“** die Grenzen setzen — für die Batterie z. B. ⚠ Warnung tief `30` und 🚨 Alarm tief `15`. Die Linien erscheinen im Chart (orange/rot), Gauge und Stat-Wert färben sich nach Zone; **wechselt** der Wert bei einer Aktualisierung die Zone, kommt ein **Windows-Toast** mit Schweregrad (nur beim Übergang — kein Dauer-Gepiepe, Rückkehr in den Normalbereich meldet ✅)
4. **Aktuell halten:** Auto-Refresh oben rechts (z. B. 30 s); sendet der Node selbst zu selten, nimm ihn über den **📥 Abfragen**-Button in den Abfrageplan (max. 4 Nodes, mesh-schonend)
5. **Erfolgskontrolle & Alarm-Test:** Das Widget zeigt eine Kurve mit Tag/Nacht-Schattierung; unten steht die letzte Aktualisierungszeit. Den Alarm testest du in zwei Schritten: Grenzen erst so setzen, dass der aktuelle Wert im Normalbereich liegt, und eine Aktualisierung abwarten — dieser erste Check merkt sich still die Ausgangslage. Dann eine Grenze über/unter den aktuellen Wert schieben und „↺ Aktualisieren“ drücken (oder den Auto-Refresh abwarten): jetzt kommt der Toast
6. **Werte deuten:** Fällt die Batterie nachts um mehr als ~15–20 %, lohnt der Blick ins Kapitel [Messwerte verstehen](messwerte.md) (Nachtabfall, Spannung); die SNR/RSSI-Interpretation steht dort und im [Glossar](glossar.md)

**Typische Fehler:**

* *Widget bleibt leer* → für diesen Node/diese Metrik liegen noch keine Daten in der Telemetrie-Datenbank (der Node sendet die Metrik nicht → Polling aktivieren oder per Rechtsklick „Informationen anfordern“)
* *Kein Toast trotz Alarm-Grenze* → geprüft wird nur bei einer **Aktualisierung** (Auto-Refresh, „↺“ oder Editor-Speichern), nicht schon beim Eintippen — und der allererste Check nach dem Öffnen setzt stumm die Ausgangslage, gemeldet wird erst der nächste **Zonen-Wechsel**. Außerdem prüfen: Sind Windows-Benachrichtigungen für Apps erlaubt?
* *Zoom springt zurück* → Zoom/Pan bleibt beim Auto-Refresh erhalten; der manuelle „Aktualisieren“-Knopf setzt die Ansicht bewusst zurück

Der Widget-Editor mit dem Beispiel aus dem How-to, Warnung ab 30 % und Alarm ab 15 %:
<img alt="Meshhessen Client – Widget-Editor des Telemetrie-Dashboards: Typ, Metrik Batterie, Zeitraum, Node-Auswahl und Schwellwerte für Warnung und Alarm" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/dashboard-widget-editor.png" />

Warn- und Alarmzone im Diagramm. Ein Klick auf die Kurve zeigt Node, Zeit und Wert:
<img alt="Meshhessen Client – Dashboard-Diagramm mit Warn- und Alarmzone und Wert-Tooltip an der Kurve" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/dashboard-zones-tooltip.png" />

Die Windows-Benachrichtigung beim Wechsel in die Warnzone:
<img alt="Meshhessen Client – Windows-Benachrichtigung einer Schwellwert-Warnung: Metrik, Node, Wert und Grenze" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/dashboard-threshold-toast.png" />

## 📡 Funk-Echo: „Wer funkt mich an?“

Andere Stationen interagieren ständig mit deinem Node, ohne dass du es merkst — sie fragen NodeInfo, Position oder Telemetrie an, verfolgen per Traceroute den Funkweg zu dir oder klopfen an der Fernverwaltung an. Das Funk-Echo macht diese unsichtbaren Anfragen sichtbar:

* **Radar in der Statusleiste** (neben Mesh Health): Bei einer Anfrage sendet der kleine Funkmast eine farbige Welle aus (Farbe = Anfrageart, Traceroute pulst doppelt), ein Zähler sammelt Ungelesenes, und für ein paar Sekunden erscheint eine Meldung wie *„🛰️ KELL verfolgt den Funkweg zu uns!“*
* **Klick öffnet das Journal:** chronologische Übersicht, wer wann was angefragt hat — Anfrage-Serien derselben Station werden als ×n gebündelt, mit Quelle-Badge (direkt / n Hops / ☁ MQTT); bei Traceroute-Anfragen steht sogar der Hinweg („via …“), bei Telemetrie-Anfragen die angefragte Datengruppe (Umwelt-, Strom-, Gerätedaten …)
* **Statistik-Tab:** Anfragen, Stationen, Traces, „Was wollten die anderen wissen?“ (mit Telemetrie-Aufschlüsselung nach Datengruppe) und der neugierigste Node
* **📡 Neugier-Radar (Retro-Sonar):** eigener Tab im Stil eines klassischen Radarschirms — schwarzes Scope, phosphor-grüne Ringe, rotierender Sweep, dein Node leuchtet in der Mitte, die anfragenden Stationen drumherum (je neugieriger, desto näher, größer und heller). Trifft live eine Anfrage ein, breitet sich ein Sonar-Ping von der Station bis zur Mitte aus und wird „reflektiert“ zurückgeworfen. Klick auf eine Station zeigt stündliche Anfrage-Balken und die Aufschlüsselung
* **🗺️ Lagebild (Pip-Boy-Sichtgerät):** dritter Tab — eine grobe Karte in Phosphorgrün, dein Standort in der Mitte, fester Radius 76 km (Ringe bei 25 und 50 km, letzte Markierungslinie bei 75 km), nicht zoombar. Die Filterleiste des Fensters gilt nur für Journal, Radar und Statistik und ist auf dem Lagebild ausgeblendet. Grundlage ist die konfigurierte Rasterkarte (Online-, eigene oder Offline-Kacheln aus dem Cache), absichtlich verpixelt und invertiert, damit Land dunkel bleibt und Straßen/Flüsse leuchten. Jedes dekodierte Paket lässt den Absender an seinem Standort aufleuchten (Kurzname, Hop-Zahl; außerhalb des Radius am Rand mit Entfernung), Anfragen an uns spielen den Sonar-Ping hin und zurück, Antworten oder DMs an uns einen Ring zu uns, ein belauschter Austausch zwischen zwei anderen Nodes je Paket einen Ring vom Sender zum Empfänger (Anfrage hin, Antwort zurück); Traceroutes zeichnen ihren Weg animiert über die beteiligten Nodes, jede Station mit Kurznamen (Antwort: Hinweg durchgezogen, Rückweg gestrichelt). Alles verblasst nach der oben einstellbaren Zeit (30–60 s); erneutes Hören startet die Zeit neu. Der zweite Regler „Karte … %“ dimmt die Karte darunter (Standard 25 %) — Nodes, Pings und Linien leuchten immer voll, je dunkler die Karte, desto besser heben sie sich ab. Der Haken „Router“ zeigt Router, Router-Client, Repeater und Router-Late mit bekannter Position dauerhaft als Rauten mit Kurznamen, auch ohne Paket. Regler und Haken werden gespeichert. Voraussetzung: ein eigener Standort in den Einstellungen (Karte); Nodes ohne bekannte Position zählt die Fußzeile nur mit. Nichts davon wird gespeichert
* **Filter:** Zeitraum (24 h / 7 / 30 Tage), Anfrageart und Node-Suche; Rechtsklick auf einen Eintrag öffnet Node-Info, Karte oder DM — bei Traceroute-Anfragen lässt sich der **Anfrageweg als Linie auf der Karte** zeigen
* **Antwort-Airtime:** eine Statistik-Kachel schätzt, wie viel Sendezeit die Auto-Antworten deines Nodes kosten (LoRa-Formel mit dem aktuellen Modem-Preset). Eigene Sendezeit kostet eine Anfrage nur, wenn dein Node tatsächlich antwortet; ob er das getan hat, kann der Client nicht beobachten, die Kachel zählt die sicher erwarteten Antworten
* **Meldungsstil** in den Einstellungen umschaltbar: Locker („KELL verfolgt den Weg zu uns!“) oder Sachlich („Traceroute-Anfrage von KELL empfangen“); optional Windows-Toasts; Rechtsklick auf das Radar-Icon schaltet den 🔕 Ruhemodus; das Feature lässt sich komplett ausblenden und im [Kiosk-Modus](kiosk.md) sperren
* **Ehrlichkeit:** Erkannt wird die *Anfrage* — ob dein Node antwortet, leitet der Client nur aus der lokalen Konfiguration ab und sagt es dazu: „✓ Antwort erwartet“, bei Positionsanfragen inklusive der konfigurierten Kanal-Genauigkeit („±2,9 km“), „✕ keine Antwort (keine Position)“, „? je nach Sensorik“ oder „🔐 nur mit Admin-Berechtigung“. Die tatsächliche Aussendung ist im Client nicht sichtbar; Antworten auf deine eigenen Anfragen und mitgehörte Pakete an Dritte tauchen bewusst nicht auf
* **Dashboard-Anbindung:** die Metrik „📡 Funk-Echo (Anfragen an uns/h)“ steht im Telemetrie-Dashboard als Zeitreihe zur Verfügung — inklusive Warn-/Alarm-Zonen

Das Radar in der Statusleiste mit dem Zähler für ungelesene Anfragen:
<img alt="Meshhessen Client – Funk-Echo in der Statusleiste: Funkmast mit Zähler für ungelesene Anfragen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-header.png" />

Das Journal mit vier Anfragearten derselben Station, alle direkt empfangen:
<img alt="Meshhessen Client – Funk-Echo-Journal: Traceroute, Telemetrie-, Positions- und NodeInfo-Anfrage einer Station mit Quelle und erwarteter Antwort" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-journal.png" />

Das Neugier-Radar, die anfragende Station neben dem eigenen Node:
<img alt="Meshhessen Client – Funk-Echo-Radar im Stil eines Sonarschirms mit der anfragenden Station" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-radar.png" />

Das Lagebild: der eigene Standort in der Mitte, Ringe bei 25, 50 und 75 km. Jede Station leuchtet auf, sobald ein Paket von ihr gehört wird, mit ihrer Hop-Zahl daneben; was außerhalb liegt, steht mit Entfernung am Rand:
<img alt="Meshhessen Client – Funk-Echo-Lagebild: phosphorgrüne Karte mit dem eigenen Standort in der Mitte, Entfernungsringen und den zuletzt gehörten Stationen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-lagebild.png" />

Dieselbe Ansicht mit hellerer Karte, der Regler „Karte“ steht hier auf 70 %:
<img alt="Meshhessen Client – Funk-Echo-Lagebild mit hellerer Karte: Straßen und Flüsse treten deutlicher hervor" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-lagebild-hell.png" />

Ein Traceroute auf dem Lagebild. Der Hinweg zeichnet sich als durchgezogene Linie von Station zu Station, danach der Rückweg gestrichelt:
<img alt="Meshhessen Client – Funk-Echo-Lagebild, Animation: ein Traceroute zeichnet seinen Weg über fünf Stationen auf die Karte" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-lagebild-traceroute.gif" />

Die Einblendung beim Eintreffen einer Anfrage:
<img alt="Meshhessen Client – Funk-Echo-Einblendung in der Statusleiste beim Eintreffen einer Anfrage" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/funk-echo-pulse.png" />

## Node-Statistik & echte HF-Nachbarn

* **Node-Statistik-Fenster** – detaillierte Auswertung pro Node:
  * Tag/Nacht-Auswertung der Empfangsqualität
  * Zeitreihen-Graphen für SNR, RSSI, Paketrate und Gerätedaten (Batterie, Spannung)
  * **Echte HF-Nachbarn** – belegt durch Direktempfang, Traceroute-Teilstrecken und NeighborInfo-Pakete, mit SNR in beide Richtungen, je Richtung mit Zeitpunkt und Quelle. „Gemessen“ steht bei eigenem Direktempfang und Traceroute, „gemeldet“ bei NeighborInfo: Dieses Paket nennt Node und SNR, aber nicht, wann der Nachbar gemessen hat. Zwei Richtungen können deshalb beide belegt und doch nicht gleichzeitig aktuell sein (füllt sich mit der Zeit; bis dahin automatisch die klassische „gehört"-Liste)
  * **LocalStats** (neuere Firmware): Noise Floor, RX fehlerhaft/Duplikate, TX Relay u. v. m. (Routing-Tab)
* **LED-Ampel „Netz:“** im Hauptfenster — der Zustand der eigenen Funkumgebung auf einen Blick. Die drei Signal-LEDs werten nur Pakete aus, die das eigene Funkgerät direkt empfangen hat; Einzelheiten und Schwellen stehen unter [Messwerte](messwerte.md):
  * **KT-SNR** – fällt der Kurzzeit-SNR mehrerer direkter Nachbarn gleichzeitig (letzte 6 h)? Das spricht für eine gemeinsame Ursache, oft Wetterfolgen wie nasser Bewuchs oder Nässe an der Antenne
  * **LZ-SNR** – fällt der Langzeit-SNR der meisten direkten Nachbarn gemeinsam (letzte 7 Tage)? Ein Hinweis auf die eigene Seite (Antenne, Kabel, Standort) oder eine Störquelle, keine Diagnose
  * **NB** – einzelne Nachbarn, deren SNR deutlich stärker fällt als das der anderen, und regelmäßige Nachbarn, zu denen der Funkkontakt verloren ging. Ein verstummter Nachbar verschwindet nicht aus der Bewertung
  * **PS** – Pfade: wie viel Reserve die Funkstrecken aus den eigenen Traceroutes über der Dekodiergrenze des Modem-Presets haben, welche Strecke die schwächste ist, wie viele Traceroutes überhaupt beantwortet wurden und wie oft sich der Weg zum selben Ziel geändert hat
  * **Funk** – das eigene Funkgerät, wie es die Firmware meldet: Anteil fehlerhafter Pakete, Grundrauschen, verworfene Sendungen, Neustarts und eigene Sendezeit gegen die Duty-Cycle-Grenze, dazu das Alter der letzten Meldung
  * **Mesh Health** – Gesamt-Score 0–100 % aus sechs Teilen: Funkstrecken, Wegwechsel, Empfangsrate, Kanalauslastung, Funkgerät und eigene Sendezeit. Ein Teil ohne Daten zählt nicht mit, daneben steht deshalb die Datenabdeckung; ganz ohne Daten steht dort „–“. Ein kritischer Zustand wie ein Empfangsausfall wird nicht weggemittelt: Dann steht ein ⚠ hinter dem Wert, und die LED ist nie besser als der Zustand. Der Tooltip nennt außerdem Hinweise aus der Kombination der Werte. Der Wert beschreibt die Funkumgebung des verbundenen Nodes, nicht das ganze Mesh. Ein Klick darauf öffnet das [Mesh Observatory](#mesh-observatory)

## 🔭 Mesh Observatory

Ein Klick auf **Mesh Health** in der Kopfzeile öffnet das Mesh Observatory: ein Fenster für den Zustand des Meshes, so weit es beobachtet wurde. Mesh Health beschreibt die eigene Station. Das Observatory zeigt dazu die Struktur: wer wen hört, welche Nodes andere tragen und wo Beobachtung fehlt.

* **Vier Ebenen** über einer Karte: Topologie, Kritische Infrastruktur, Funkversorgung und Planung
* **Handlungsbedarf:** die Befunde, nach Dringlichkeit sortiert, mit dem passenden Traceroute auf Klick
* **Ausfall simulieren:** was ein Node trägt und was ohne ihn passiert, mit wählbarem Hop-Limit
* **Planung:** was ein neuer Node erreichen würde und welche Standorte zwei Nodes verbinden
* **Daten der Hessen-Karte** auf Wunsch, samt eingetragener Antennen

Alle Einzelheiten stehen im eigenen Kapitel **[Mesh Observatory](mesh-observatory.md)**.

<img alt="Meshhessen Client – Mesh Observatory mit Kennzahlen, Karte der Funkstrecken, Handlungsbedarf und einem gewählten Router" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/mesh-observatory.png" />

## ⛰ Höhenprofil pro Funkstrecke

Echte HF-Nachbarn mit SNR in beide Richtungen — der **Rechtsklick** auf einen Nachbarn (oder einen Traceroute-Hop) öffnet das Höhenprofil des Links:

![Meshhessen Client – Echte HF-Nachbarn mit SNR in beide Richtungen und Höhenprofil-Kontextmenü](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node_neighbors.png)

Das Höhenprofil zeigt dann das SRTM-Geländeprofil der Funkstrecke mit Sichtlinie und 60-%-Fresnel-Zone (4/3-Erdkrümmung, Frequenz aus der Region des verbundenen Nodes, in EU_868 rund 869,5 MHz) samt Einschätzung, ob die Strecke frei ist oder Gelände im Weg steht:
<img alt="Meshhessen Client – Höhenprofil einer Meshtastic-Funkstrecke: SRTM-Gelände, Sichtlinie und Fresnel-Zone" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/elevation-profile.png" />

**Grenzen des Modells.** Das Höhenprofil ist eine geometrische Abschätzung aus dem Gelände, keine Funkstreckensimulation. Eine im Modell freie Strecke kann in der Wirklichkeit gestört sein, und umgekehrt:

* **Antennenhöhe:** Der Client rechnet mit 2,5 m über Grund je Seite, solange im Experten-Dialog der Triangulation keine andere Höhe eingetragen ist. Eine Antenne auf einem Mast oder Dach liegt deutlich höher. Die verwendeten Höhen stehen unter dem Profil
* **Gebäude und Bewuchs:** Das Höhenmodell beschreibt das Gelände in einem Raster von rund 90 m. Einzelne Häuser, Baumreihen und Wälder löst es nicht zuverlässig auf
* **Position der Nodes:** Gerechnet wird mit der gemeldeten Position. Mit verringerter Positionsgenauigkeit kann sie Hunderte Meter neben dem wirklichen Standort liegen
* **Atmosphäre:** Die 4/3-Erdkrümmung ist ein Mittelwert. Die wirkliche Ausbreitung ändert sich mit dem Wetter
* **Frequenz:** Die Fresnel-Zone wird mit der Bandmitte der Region gerechnet, die der verbundene Node meldet (oder mit seiner fest eingestellten Frequenz). Ohne Verbindung gilt 869,5 MHz. Die verwendete Frequenz steht unter dem Profil

## Weitere Screenshots

Telemetrie-LED-Ampel im Hauptfenster:
<img width="516" height="162" alt="Meshhessen Client – Meshtastic Telemetrie-LEDs für Signal, Nachbarn, Mesh-Health und Wetter" src="https://github.com/user-attachments/assets/a580cf69-ab10-4890-a17a-1c5086c19700" />

Telemetrie-Zeitreihen-Graph (SNR, RSSI, Batterie):
<img width="902" height="604" alt="Meshhessen Client – Meshtastic Telemetrie-Graph SNR RSSI Batterie Zeitreihe OxyPlot" src="https://github.com/user-attachments/assets/a42d6a79-5b90-4f7a-8456-c74099c55c41" />

Node-Telemetrie-Statistik-Fenster:
<img width="1278" height="889" alt="Meshhessen Client – Meshtastic Node-Telemetrie Tag/Nacht-Auswertung Statistik Windows" src="https://github.com/user-attachments/assets/4821c996-c524-499a-8fba-f738fb051f88" />

Node-Telemetrie-Übersicht (Signal):

![Meshhessen Client – Meshtastic Node-Telemetrie-Übersicht: Signal-Analyse, Routing, Airtime und Nachbar-Statistik](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-telemetry.png)

Airtime-Auswertung pro Node (eigene Sendezeit und Kanalauslastung, wie sie der Node meldet):

![Meshhessen Client – Meshtastic Airtime-Analyse: TX-Airtime, RX-Airtime und Kanalauslastung pro Node](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node_airtime.png)

Batterie & Spannungs-Analyse (Tag/Nacht-Profil, Nachtabfall):

![Meshhessen Client – Meshtastic Batterie-Analyse: Spannungs-Verlauf, Tag/Nacht-Profil und Nachtabfall](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node_power.png)

Routing-Statistik (Hop-Anzahl, Pfad-Stabilität, Pfadwechsel-Rate):

![Meshhessen Client – Meshtastic Routing-Statistik: Hop-Anzahl, Pfad-Stabilität und Pfadwechsel-Rate](https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node_routing.png)

> 📖 Was die einzelnen Messwerte bedeuten (SNR, RSSI, Kanalauslastung, Hop-Kosten …) erklärt ausführlich das Kapitel [Messwerte verstehen](messwerte.md).
