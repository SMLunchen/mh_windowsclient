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
  * **Unabhängiges Fenster** – kann auf einem zweiten Monitor platziert werden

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

* **Kennzahlen** in fünf Kacheln:
    * **Mesh Health** der eigenen Station mit ihrer Datenabdeckung
    * **Gehörte Nodes**, getrennt nach Funk und nur MQTT
    * **Topologie-Abdeckung:** der Anteil der gehörten Nodes, für die mindestens eine Funkstrecke bekannt ist. Über den Rest können die Strukturwerte nichts sagen
    * **Funkstrecken**, davon in beide Richtungen belegt
    * **Kritische Nodes**, getrennt in belegt und offen
* **Karte:** die beobachteten Funkstrecken über der eingestellten Rasterkarte. Die Farbe einer Strecke folgt der SNR-Reserve ihrer schwächeren Richtung. Nodes ohne bekannte Position stehen nicht auf der Karte; ein Hinweis unten links nennt ihre Zahl und öffnet die Liste. Eine Richtantenne mit bekannter Richtung trägt einen kurzen Strich in ihre Hauptrichtung. Das Mausrad zoomt, Ziehen verschiebt, ein Klick wählt einen Node. **Strg+Klick** wählt weitere Nodes dazu oder nimmt sie wieder heraus
* **Handlungsbedarf:** eine Liste, nach Dringlichkeit sortiert. Sie übernimmt, was Mesh Health meldet, und ergänzt Befunde aus der Struktur. Ein Klick auf einen Eintrag zeigt die betroffenen Nodes auf der Karte. Schlägt ein Eintrag einen Traceroute vor und du löst ihn aus, steht dort statt des Knopfs sofort der Stand: läuft, beantwortet oder ohne Antwort. Das gilt 24 Stunden lang. Antwortet ein Nachbar, zu dem der Funkkontakt als verloren galt, wird aus der Warnung ein Hinweis: Der Node läuft und ist nur noch über andere Nodes erreichbar
* **Auswahl:** zum gewählten Node stehen Rolle, Genauigkeit der Position, die Zahl der Weiterleitungen bis zum eigenen Node und jede bekannte Strecke mit Richtung, SNR, Quelle und Alter. Sind mehrere Nodes gewählt, listet das Feld sie auf
* **Ausfall simulieren:** nimmt den gewählten Node aus dem Netz und zeigt, welche Nodes ihren bekannten Funkweg verlieren. Der betroffene Bereich erscheint auf der Karte als rot schraffierte Fläche mit fester Kante. Nodes, die verbunden bleiben, aber nur noch über mehr Weiterleitungen, als das Hop-Limit erlaubt, werden gelb und bekommen eine gestrichelte Fläche; gerechnet wird mit dem oben gewählten Hop-Limit. Auch der eigene Node lässt sich ausfallen lassen. Gesehen wird dann vom bestverbundenen Node aus, der bleibt. Mit mehreren gewählten Nodes spielt **Gemeinsamen Ausfall simulieren** durch, was passiert, wenn sie zusammen ausfallen. Das zeigt, was zwei Nodes gemeinsam tragen, auch wenn jeder für sich ersetzbar ist
* **Kachel „Kritische Nodes“:** Ein Klick zeigt alle kritischen Nodes auf der Karte und listet sie auf, die belegten zuerst. Ein Klick auf einen Eintrag spielt dessen Ausfall durch
* **Standort setzen:** Sendet ein Node keine Position, fehlt er auf der Karte. Kennst du seinen Standort, setzt du ihn mit diesem Knopf und einem Klick auf die Karte. Der gesetzte Standort gilt vor jeder gemeldeten Position und zählt als genau. Er wird nur lokal in der `telemetry.db` gespeichert und nirgends gesendet. **Gesetzten Standort entfernen** nimmt ihn zurück. Für den eigenen Node nimmt das Observatory die Position, die das Gerät gerade meldet
* **Nodes ohne Position:** Sie stehen nicht auf der Karte. Ein Node neben einem Nachbarn sähe aus wie ein Standort, und viele davon machen die Karte unlesbar. In allen Auswertungen zählen sie weiter mit. Der Hinweis **Nodes ohne Position** unten links in der Karte öffnet ihre Liste, ein Klick auf einen Eintrag zeigt den Node. Dort gibt es drei Wege zu einer Position:
    * **Position anfragen** schickt dem Node eine einzelne Anfrage über Funk, nur auf deinen Klick. Der Stand steht danach im Feld: angefragt, oder nach drei Minuten ohne Antwort. Ein Node antwortet nur, wenn er eine Position hat und sie auf dem Kanal freigibt. Kommt die Antwort, steht er kurz darauf auf der Karte
    * **Online-Quelle einschalten:** Kennt die Hessen-Karte den Node, übernimmt der Client dessen Position von dort
    * **Standort setzen**, wenn du weißt, wo er steht
* Hat dein **eigener Node** keine Position, fehlen seine Funkstrecken auf der Karte. Der Handlungsbedarf nennt das und bietet **Standort setzen** an

Über der Karte lässt sich umschalten, was sie zeigt:

| Ebene | Inhalt |
|---|---|
| **Topologie** | Die beobachteten Funkstrecken mit SNR-Reserve, Richtung und Alter |
| **Kritische Infrastruktur** | Zu jedem kritischen Node die Fläche, die an ihm hängt, und daneben die Zahl der abhängigen Nodes. Rot und durchgezogen heißt belegt, gelb und gestrichelt heißt offen. Jeder Node gehört nur zu einer Fläche: Liegt ein kritischer Node hinter einem anderen, zählen seine Nodes für den näheren. Die Zahl nennt trotzdem die ganze Abhängigkeit. Hängt fast alles, was du siehst, an einem einzigen Node, ist das dein eigener Zugang zum Mesh. Er behält Ring und Zahl, bekommt aber keine Fläche. Ein Klick auf einen kritischen Node zeigt, was sein Ausfall trennt. Violette Ringe markieren die **tragenden Nodes** mit ihrem Anteil; ein Node in einer Router-Rolle unter der Schwelle trägt einen dünnen gepunkteten Ring |
| **Funkversorgung** | Die **berechnete** Versorgung als Fläche und daneben die **gemessenen** Strecken als Linien. Beides steht getrennt da: Die Fläche ist eine Rechnung, die Linien sind Beobachtung. Die Ebene beginnt mit dem eigenen Node; ein Klick wählt einen anderen, Strg+Klick mehrere für eine gemeinsame Fläche. Grün heißt plausibel, gelb möglich, beide Bereiche haben eine Linie als Kante. Zum Rand der Rechnung hin blendet die Fläche aus: Dort endet die Rechnung, nicht das Signal |
| **Planung** | Ein Klick auf die Karte setzt einen geplanten Node. Antennenhöhe, Gewinn und Rolle lassen sich einstellen, auf Wunsch eine Richtantenne mit Öffnungswinkel und Ausrichtung. Das Feld nennt die Koordinaten des Standorts, **Koordinaten kopieren** legt sie als Dezimalgrad in die Zwischenablage |

**Kritisch und tragend sind zwei verschiedene Dinge.** Kritisch ist ein Node, an dem andere ganz hängen: Fällt er aus, haben sie keinen bekannten Funkweg mehr. In einem dichten Mesh trifft das auf die Router auf den Bergen oft nicht zu, denn es bleibt fast immer irgendein Weg. Trotzdem tragen sie das Netz. Ohne sie braucht ein Paket mehr Weiterleitungen, als das Hop-Limit erlaubt, und kommt nicht mehr an. Das misst das Observatory gesondert:

* **Was ein Node trägt:** Der Client zählt alle Node-Paare, die sich innerhalb des Hop-Limits erreichen, und zählt noch einmal ohne den Node. Der Anteil der Paare, die dann nicht mehr zusammenkommen, ist das, was er trägt. Gerechnet wird mit dem **Hop-Limit**, das du oben im Fenster wählst, von 3 bis 7. Voreingestellt ist 3, die Voreinstellung der Firmware, denn das Hop-Limit der anderen Nodes kennt der Client nicht. Das eigene Hop-Limit sagt darüber nichts: Mit 7 ist jeder Umweg erlaubt, und kaum ein Node trägt noch etwas. Die Auswahl zeigt, wie sich das Bild mit jedem weiteren Hop ändert. Betrachtet werden Gruppen ab zwölf Nodes
* **Tragend** heißt ein Node ab 3 % der Verbindungen. Ab 10 % steht er als Warnung im Handlungsbedarf
* **Router-Rollen:** Nodes in den Rollen Router, Router Late und Repeater stehen immer in der Liste, mit dem, was sie tragen. Ihr Betreiber hat sie als Infrastruktur eingerichtet: Sie leiten jedes Paket weiter, während jede andere Rolle ihre Weiterleitung verwirft, sobald sie eine fremde hört. Client Base tut das nur für seine Favoriten und zählt hier nicht als Router. Die Rolle allein macht einen Node nicht tragend, und ein tragender Node muss kein Router sein
* **Wo es steht:** in der Kachel „Kritische Nodes“, in der Liste der Ebene unter „Tragende Nodes“, im Handlungsbedarf und im Feld des gewählten Nodes. Die Ausfallsimulation zeigt die Folge aus Sicht des eigenen Nodes und rechnet mit demselben gewählten Hop-Limit
* Die Schwelle von 3 % ist am hessischen Mesh gewählt und damit ein Startwert. Wie bei allem hier gilt: gerechnet wird mit den beobachteten Strecken

**Was die Rechnung kann und was nicht.** Funkversorgung und Planung rechnen mit Entfernung und Gelände. Das Modell ist an den beobachteten Strecken des hessischen Meshes geprüft: Es ordnet echte Strecken zuverlässig vor andere Paare ein, den SNR einer Strecke kann es nicht vorhersagen. Das Ergebnis ist deshalb eine von drei Klassen und nie ein Pegel:

| Klasse | Bedeutung |
|---|---|
| **plausibel** | In diesem Bereich liegt die Hälfte aller beobachteten Strecken, aber nur jedes zwölfte Node-Paar |
| **möglich** | Strecken kommen hier vor, sind aber deutlich seltener |
| **unwahrscheinlich** | Hier wurde nur etwa jedes hundertste Paar beobachtet |

* **Antennenhöhe und Gewinn** nimmt der Client in dieser Reihenfolge: was du am Node eingetragen hast, sonst den Eintrag der Hessen-Karte, sonst 2 m und 2 dBi. Das ist ein Node im Gelände mit einer üblichen Stabantenne. Dieselbe Annahme gilt für die Gegenstelle der Funkversorgung. Bebauung ist nicht enthalten
* **Wald zählt an geplanten Standorten.** Der Client liest aus der Vektorkarte, ob ein geplanter Standort im Wald steht. Liegt die Antenne unter 20 m, verliert sie je nach Richtung bis zu 29 dB: viel, wo es weit durch die Bäume geht, wenig zum nahen Waldrand hin. Ab 20 m gilt sie als über den Baumkronen, der Abzug entfällt. Baumhöhen stehen nicht in der Karte, die 20 m sind eine Annahme. Der Schalter **Wald aus der Karte einrechnen** nimmt den Wald heraus, etwa für eine Lichtung, die die Karte nicht kennt. Bei bestehenden Nodes zählt Wald nicht: Ihre Position ist oft vergröbert, und ihre Strecken sind gemessen
* Die größte Fehlerquelle ist die vergröberte Position der anderen Nodes. Ab etwa 1,5 km Unschärfe zählt praktisch nur noch die Entfernung; die Planung nennt, wie viele Nodes das betrifft
* Ist für einen Node eine Antenne eingetragen, rechnet der Client mit ihrer Höhe und ihrem Gewinn. Diese Angaben gibt es über die Hessen-Karte: für MQTT-Gateways und für Nodes, deren Besitzer sie dort eingetragen haben
* **Richtantennen.** Ist eine Antenne als Richtantenne mit Öffnungswinkel und Ausrichtung eingetragen, gilt ihr Gewinn nur in der Hauptrichtung voll. Zur Seite fällt er ab: beim halben Öffnungswinkel um 3 dB, beim ganzen um 12 dB. Nach hinten rechnet der Client je nach Öffnungswinkel mit 15 bis 25 dB weniger: 15 dB ab 90°, 25 dB bei 30° und schmaler. Zeigt die Antenne eines geplanten Nodes gegen einen Hang, sagt das Ergebnis das dazu; die Fläche folgt dann nicht dem Keil. Das gilt für die Fläche, für die Strecken der Planung und für die Ausrichtung an Messungen, an beiden Enden einer Strecke. Ein gewählter Node zeigt seinen Sektor als Keil auf der Karte. Nebenkeulen und der Einfluss von Mast oder Wand stecken nicht in zwei Zahlen. Fehlt die Ausrichtung, rechnet der Client rundum
* Ohne Geländedaten für das Gebiet rechnet der Client nur mit der Entfernung und sagt das dazu
* **Feines Gelände für die Planung.** Ein geplanter Node und eine geplante Verbindung rechnen mit dem feinsten Gelände, das der Kachelserver für das Gebiet hat: in Hessen mit dem Bodenmodell der Landesvermessung (ATKIS-DGM1), sonst mit Copernicus in 30 m, und wo beides fehlt mit dem 90-m-Raster. Das Ergebnis nennt die Quelle. Das bestehende Mesh bleibt beim 90-m-Raster: Bei vergröberten Positionen ändert feineres Gelände dort nichts, das hat eine Probe gezeigt. Für geplante Standorte dagegen schon: Von neun auf 90 m geplanten Ketten verloren fünf auf 30 m an Marge, zwei davon 15 und 19 dB
* **Bodenmodell und Wald.** Copernicus und SRTM sind Oberflächenmodelle, die Baumkronen stecken dort teilweise schon in der Höhe. Das Bodenmodell zeigt den nackten Boden. Damit ein bewaldeter Rücken darauf nicht zu niedrig zählt, setzt der Client auf dem Bodenmodell den Wald zwischen den Enden einer Strecke als 20 m Gelände obenauf. Im Umkreis von 400 m um ein Ende tut er das nicht: Dort zählt der Wald schon über den Abzug am Standort
* **Ausrichtung an Messungen.** Hat ein Node mindestens drei gemessene Strecken zu Nodes mit genauer Position, richtet der Client seine Fläche daran aus und sagt, was er getan hat. Zuerst die Standorthöhe: Eine vergröberte Position setzt den Node irgendwo in sein Raster, oft an einen Hang unterhalb des echten Standorts, und das Modell sieht dann in jeder Strecke einen Berg. Erklärt eine höhere Antenne die Strecken um mindestens 6 dB besser, rechnet der Client mit der niedrigsten Höhe, die dafür reicht, bis 130 m. Danach die Reichweite: Liegt die bessere Hälfte der Strecken immer noch jenseits von „plausibel“, verschiebt er die Fläche um diesen Betrag, höchstens um 12 dB. Schlechter als das Modell wird ein Node dadurch nie gerechnet
* Gerechnet wird bis kurz hinter den fernsten Partner eines Nodes, mindestens 30 und höchstens 110 km

**Eine Verbindung zwischen zwei Nodes planen.** In der Ebene Planung führt **Zwei Nodes verbinden** durch die zwei Klicks; ein Band über der Karte nennt den nächsten Schritt. Genauso geht es mit Strg+Klick auf zwei Nodes und **Verbindung planen**. Der Client sucht Ketten von Nodes, die beide verbinden würden, und macht bis zu drei Vorschläge, wie ein Navi:

| Vorschlag | Was er bevorzugt |
|---|---|
| **Wenigste neue Nodes** | So wenige neue Standorte wie möglich, bestehende Nodes werden mitbenutzt |
| **Größte Marge** | Jede gerechnete Strecke mit möglichst viel Marge, für höchstens zwei Nodes mehr |
| **Ohne bestehende Nodes** | Eine eigene Kette, die auf keinen fremden Node angewiesen ist |
| **Andere Standorte** | Eine Ausweichroute, wenn sich die anderen Vorschläge decken |

* Zu jedem Vorschlag stehen die Zahl der neuen Nodes, die Weiterleitungen, die Gesamtlänge und die Marge der schwächsten gerechneten Strecke. Der gewählte Vorschlag listet jede Strecke mit Länge, Klasse und Marge und jeden neuen Standort mit Koordinaten und Geländehöhe. **Koordinaten kopieren** nimmt die ganze Kette mit, von Ende zu Ende, neue Standorte und bestehende Nodes. Die Funkversorgung aller Nodes zwischen den beiden Enden erscheint von selbst als Fläche auf der Karte, bestehende Nodes der Kette sind hervorgehoben
* Eine geplante Verbindung bleibt stehen, bis du sie entfernst. Ein Klick daneben führt nur zu ihr zurück
* **Marge** heißt: dB über der Grenze, an der Strecken in der Praxis enden. Bei 0 dB kommt kaum noch eine Strecke zustande, ab +15 dB gilt sie als plausibel. Die Marge ist eine Schätzung, kein gemessener Pegel und keine Zusage
* **Leistungsbilanz:** In die Marge gehen Sendeleistung und Kabeldämpfung der neuen Nodes ein, dazu die Antennengewinne und die Empfindlichkeit der Modem-Einstellung deines Nodes. Sendeleistung und Kabel stellst du am geplanten Einzelnode ein. Jedes dB dort verschiebt die Marge um ein dB. Eine Strecke muss in beide Richtungen tragen: Mehr Leistung an nur einem Ende hilft ihr nicht, weniger schadet. Bestehende Nodes rechnet der Client mit 22 dBm, denn ihre Einstellung kennt er nicht
* Der Pfadverlust dahinter ist nicht der Freiraumwert eines Lehrbuchs. Der ließe auf Strecken, die es im beobachteten Mesh nicht gibt, noch Dutzende dB übrig. Die Marge steht deshalb auf dem Modell, das an beobachteten Strecken angepasst ist. Der Aufbau der Bilanz folgt dem Meshtastic Site Planner
* Braucht ein Vorschlag mehr Weiterleitungen, als das gewählte Hop-Limit erlaubt, steht das dabei
* Neue Standorte sind die höchsten Punkte eines Rasters über dem Korridor zwischen den beiden Nodes. Das ist eine Vorauswahl nach Gelände und Wald, kein geprüfter Bauplatz
* **Deine neuen Nodes** stellst du direkt im Feld der Verbindung ein: Antennenhöhe, Gewinn, Sendeleistung, Kabel und ob Wald zählt. Voreingestellt sind 2 m und 2 dBi. Eine Änderung rechnet die Verbindung neu. Dieselben Werte gelten für einen geplanten Einzelnode
* Die beiden Enden rechnet er mit der Antenne, die auf der Hessen-Karte eingetragen ist, und nennt Höhe und Gewinn. Fehlt der Eintrag, nimmt er 2 m und 2 dBi an und sagt das dazu. Ein Klick auf die Zeile führt zum Node
* **Antenne eintragen:** Am gewählten Node lassen sich Höhe über Grund und Gewinn der Antenne von Hand eintragen. Der Eintrag gilt nur in diesem Client, geht vor dem der Karte und lässt sich wieder entfernen. Art und Richtung einer Richtantenne kommen weiter von der Karte
* Zwischen bestehenden Nodes zählen nur beobachtete Strecken. Eine Strecke, die niemand gesehen hat, nimmt der Client nicht an
* Gibt es keine Kette aus durchweg plausiblen Strecken, zeigt er Ketten mit Strecken der Klasse „möglich“ und sagt das dazu

**Ein geplanter Node** wird so bewertet: Der Client rechnet die Strecken zu allen Nodes mit Position, nimmt die plausiblen in den Graphen auf und vergleicht vorher und nachher. Er nennt, wie viele Nodes vom eigenen Node aus neu erreichbar werden und welche Nodes dadurch nicht mehr kritisch sind. Ein Node in der Rolle Client Mute leitet nicht weiter und ändert deshalb nichts an der Erreichbarkeit anderer. Gesendet wird nichts, der geplante Node existiert nur in diesem Fenster.

**Was das Fenster weiß und was nicht.** Eine Strecke entsteht aus drei Quellen: eigenem Direktempfang, einer Teilstrecke eines Traceroutes oder einem NeighborInfo-Paket mit SNR. Was nie beobachtet wurde, fehlt im Bild. Das heißt nicht, dass es fehlt. Darauf achten die Befunde:

| Begriff | Bedeutung |
|---|---|
| **Kritischer Node** | Fällt er aus, verlieren mindestens zwei andere Nodes ihren bekannten Funkweg. Ein einzelnes Blatt hinter einem Node ist der Rand des Meshes und kein Schwachpunkt |
| **Belegt** | Mindestens die Hälfte der abhängigen Nodes meldet ihre Nachbarn selbst und nennt keinen anderen Weg. Dann sagt die fehlende Alternative etwas |
| **Offen** | Wer die abhängigen Nodes sonst noch hört, wurde nie gemeldet. Ein Traceroute liefert nur den einen Weg, den ein Paket nahm. Der Eintrag bietet deshalb den Traceroute an, der die Frage klärt |
| **Gruppe ohne Funkweg** | Nodes, die sich untereinander hören, zu denen aber kein Weg vom eigenen Node beobachtet wurde |
| **Hinter dem Hop-Limit** | Über die bekannten Strecken wären mehr Weiterleitungen nötig, als der eigene Node erlaubt |

Gerechnet wird so, wie Meshtastic flutet: Jeder Node leitet weiter, außer in der Rolle Client Mute. Eine Strecke gilt als in beide Richtungen nutzbar, auch wenn nur eine Richtung beobachtet wurde, denn eine fehlende Gegenrichtung ist meist nur eine fehlende Meldung. Der Client sendet für das Observatory nichts. Einen vorgeschlagenen Traceroute löst du selbst aus.

**Daten der Hessen-Karte, auf Wunsch.** Eine einzelne Station sieht nur einen Teil der Strecken. Im Fuß des Fensters lässt sich deshalb eine Online-Quelle einschalten: die Knotendatei von map.meshhessen.de. Sie ist aus, bis du sie einschaltest, und der Client fragt vorher nach.

* **Reichweite:** Hessen, genauer alles, was die hessischen MQTT-Systeme erreicht. Für andere Regionen bringt sie nichts
* **Was geladen wird:** Namen, Rollen und Positionen der Nodes dort und die Liste „wer hört wen“ mit SNR. Die Strecken stammen aus NeighborInfo, Traceroutes und direktem Empfang an einem Gateway. Dazu kommt die eingetragene Antenne, mit Art, Gewinn, Höhe und Montageort, bei Richtantennen mit Öffnungswinkel und Ausrichtung. Der Client lädt dafür bei jedem Abruf die Antennenliste der Karte, eine einzige Abfrage. Ein neuer oder geänderter Eintrag kommt so mit dem nächsten Laden an
* **Was gesendet wird:** nichts außer der Abfrage selbst, etwa alle 30 Minuten. Der Client verbindet sich nicht mit MQTT
* **Wo es landet:** in eigenen Tabellen der `telemetry.db`, bis 90 Tage nach der letzten Sichtung. Die Daten erscheinen nur im Observatory. „Direktverbindung“, die echten HF-Nachbarn und die Netz-LEDs bleiben bei den eigenen Aufzeichnungen
* **Auf der Karte:** Strecken, die nur die Online-Quelle kennt, sind gestrichelt. Nodes, die der Client nie selbst gehört hat, sind grau
* **Ausschalten:** beendet das Laden und blendet die Kartendaten aus. Gelöscht wird dabei nichts: Beim nächsten Einschalten sind sie sofort wieder da, samt der gesammelten Historie, und der Client fragt nicht noch einmal. Löschen ist ein eigener Knopf: **Gespeicherte Kartendaten löschen** erscheint, solange die Quelle aus ist, und fragt vorher nach

<!-- SCREENSHOT-WUNSCH: mesh-observatory.png – Fenster mit Karte, Kennzahlen und Handlungsbedarf -->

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
