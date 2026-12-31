# 🗺️ Karte & Offline-Nutzung

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/map/)

## Kartentypen & Vektorkarte

**Welcher Kartenstil zeigt was?**

| Stil | Was er zeigt | Wofür geeignet |
|---|---|---|
| **OSM Standard** | Klassische Straßenkarte: Orte, Straßen, Gebäude, POIs | Alltag & Navigation — der Allrounder |
| **OSM Dark Mode** | Dieselbe Karte in dunkler Darstellung | Nachtbetrieb, Funkraum/Wandmonitor, passend zum Dark Mode des Clients |
| **OpenTopoMap** | Topografische Karte mit Höhenlinien und Geländeschattierung | Standort- und Reichweitenplanung: Gelände zwischen den Nodes auf einen Blick |

Derselbe Ausschnitt in den drei Stilen: oben in der Übersicht, unten nah herangezoomt mit Bebauung, Wald und Feld. Beim Umschalten in den Einstellungen bleibt der Kartenausschnitt stehen:
<img alt="Meshhessen Client – Kartenstile im Vergleich in zwei Zoomstufen: OpenStreetMap Standard, OpenTopoMap und OpenStreetMap Dark, jeweils Übersicht und Nahansicht mit Ortsrand, Wald und Feldern" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-style-comparison.png" />

Alle drei Stile gibt es auf der Raster- wie auf der Vektorkarte. Die **Vektorkarte** (MapLibre GL) rendert sie gestochen scharf und bringt zusätzlich die zuschaltbaren Fach-Layer und das 3D-Gelände mit:
* **Vektorkarten** (umschaltbar in den Einstellungen, Raster bleibt Standard):
  * Gestochen scharf in jeder Zoomstufe (MapLibre GL), deutlich kleinere Offline-Daten, Kartenstil-Updates ohne Client-Update
  * **🚒 Feuerwehr-/Rettungs-Layer** zuschaltbar (siehe unten)
  * Layer-Auswahl in den Einstellungen und über „🗂️ Layer“ direkt auf der Karte; solange ein Layer aus ist, wird kein Byte dafür geladen
  * **Automatischer Offline-Cache:** online betrachtete Gebiete sind ohne Internet weiter nutzbar; zusätzlich **Vektor-Offlinepaket-Downloader** (Bundesland/eigene Bounding-Box, Topo-Extras und Zusatz-Layer als Opt-in)
  * Voller Funktionsumfang: Node-Pins, Traceroutes, Nachbar-Linien, Positionsverläufe und Rechtsklick-Menü auch auf der Vektorkarte
  * **⛰ 3D-Gelände** – echtes Höhenmodell mit Schummerung (SRTM-Daten vom Meshhessen-Höhenserver; der liefert Kacheln bis etwa 52° N, der SRTM-Datensatz selbst reicht bis etwa 60° N), zuschaltbar über das 🗂️-Layer-Popup; Strg+Ziehen neigt die Karte, bei gedrehter/geneigter Ansicht erscheint ein Nordpfeil (Klick = einnorden); einmal betrachtete Gebiete funktionieren auch offline
  * Benötigt die Microsoft-WebView2-Runtime (auf Windows 11 vorinstalliert); ohne sie fällt der Client automatisch auf Raster zurück

Die Vektorkarte (MapLibre GL) – gestochen scharf in jeder Zoomstufe, mit Node-Pins:
<img alt="Meshhessen Client – Vektorkarte (MapLibre GL) mit Meshtastic Node-Positionen unter Windows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/vector_in_action.png" />

**⛰ 3D-Gelände** – echtes Höhenmodell (SRTM) mit Schummerung auf der Vektorkarte, per Strg+Ziehen geneigt:
<img alt="Meshhessen Client – 3D-Gelände (SRTM-Höhenmodell) mit Schummerung auf der Meshtastic-Vektorkarte" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-with-dem-elevation-profile.png" />

## Karten-Modi

| Modus | Beschreibung | Abdeckung |
|----|----|----|
| **Offline (Standard)** | Vorher heruntergeladene Tiles vom Meshhessen-Server. Kein Internet erforderlich. | Deutschland, Österreich & Schweiz (DACH) |
| **Online – Meshhessen-Server (DACH)** | Tiles werden bei Bedarf von `tile.meshhessenclient.de` geladen und dauerhaft lokal gespeichert. Alle drei Stile. | Deutschland, Österreich & Schweiz (DACH) |
| **Online – eigener Tile-Server** | Wie oben, aber mit selbst konfigurierten Tile-URLs; öffentliche OSM-/OpenTopoMap-Server sind hier nicht zulässig (Tile-Usage-Policy). | je nach Server |
| **Online – OpenStreetMap (weltweit)** | Weltweite Abdeckung über `tile.openstreetmap.org`; nur Standardkarte; OSM-Policy-konform (kein Bulk-Download, Tiles lokal gecacht). | Weltweit |

> Der OSM-Online-Modus ist für Gebiete außerhalb Deutschlands gedacht. Der OSM-Tile-Server ist spendenfinanziert – bitte sparsam nutzen.

## Tiles herunterladen (Offline-Nutzung)

> ✅ **Vom Meshhessen-Server ist der Download ausdrücklich erwünscht** — `tile.meshhessenclient.de` steht genau dafür bereit; lade dir deine Region ruhig komplett herunter (mit Augenmaß bei Zoomstufe und Fläche). Gesperrt ist der Massen-Download nur von **öffentlichen Servern** wie OSM/OpenTopoMap — deren Tile-Policy verbietet Bulk-Downloads.

1. **Einstellungen → Karte / Tiles:** Karten-Modus **Offline** und Kartendarstellung **Raster** wählen — nur in dieser Kombination ist der Download-Button sichtbar (für die Vektorkarte gibt es den eigenen Vektor-Paket-Downloader, siehe oben)
2. **„Tiles herunterladen…"** klicken — der Download-Dialog öffnet sich; den Kartenstil wählst du direkt im Dialog:

   <img width="567" alt="Meshhessen Client – Offline-Karten-Tile-Downloader: Bounding Box, Zoomstufen und Fortschritt" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/tile_downloader.png" />

3. **Gebiet festlegen:** Bundesland aus der Liste wählen oder die Bounding Box manuell in die vier Felder **Nord / Süd / Ost / West** eintragen — Hessen ist vorausgefüllt (N 51,7 · S 49,4 · O 10,3 · W 7,8)
4. **Zoomstufen wählen** (Min/Max-Felder): bis `12` reicht für die Übersicht, bis `14` (Voreinstellung) für Ortslagen, ab `15` nur für kleine Gebiete — **jede weitere Stufe vervierfacht** die Kachelzahl
5. **Download starten** und den Fortschritt beobachten — bereits vorhandene Kacheln werden übersprungen, ein Abbruch + Neustart ist also völlig harmlos
6. Tiles landen unter `maptiles/`, sind dauerhaft offline verfügbar und portabel (per USB übertragbar)
7. **Offline-Test** nicht vergessen (siehe unten)

**Typische Stolpersteine:**

* **Download startet nicht / wird abgelehnt** → öffentliche OSM-/OpenTopoMap-Server sind für Bulk-Downloads gesperrt (Tile-Policy) — den Meshhessen-Server oder einen eigenen Tile-Server verwenden
* **Leere Flächen außerhalb der DACH-Region** → der Meshhessen-Server liefert Deutschland, Österreich und die Schweiz; für andere Gebiete den OSM-Online-Modus (nur Betrachten, kein Bulk-Download) nutzen
* **Download wird riesig** → Zoom-Obergrenze senken oder die Bounding Box verkleinern — Zoom 14 → 15 allein vervierfacht die Datenmenge

**Was im Vektor-Offlinepaket steckt.** Immer die Basiskarte bis Zoom 14, dazu die drei Kartenstile, Schriften und Symbole. Die Option **Topo- und Detail-Layer** lädt alles Weitere, was der OSM- und der OpenTopo-Stil zeichnen: Höhenlinien, Schummerung und Relief, Wald, Beschriftungen, Grenzen und weitere Details. Ohne sie zeigt eine Offline-Karte nur die Basiskarte. Das Paket kommt immer vom Meshhessen-Kartenserver. Mit einem eigenen Style-Server gibt es kein Paket; dort bleibt offline nutzbar, was du online angesehen hast.

**Leere Kacheln.** Sagt der Server zu einer Kachel „kein Inhalt“, merkt sich der Client das sieben Tage lang und fragt danach wieder nach. Ein „nicht gefunden“ merkt er sich gar nicht: So antwortet ein Server auch, während eine Ebene fehlt oder gestört ist, und die Kachel soll später noch ankommen.

**Wieviel Speicher brauche ich?** Grobe Richtwerte für die Rasterkarte: Hessen bis Zoom 14 ≈ 2–4 GB je Kartenstil; ganz Deutschland bis Zoom 14 ≈ 20–30 GB. Die Vektorkarte ist deutlich kompakter — das Vektor-Offlinepaket für ein Bundesland liegt meist unter 1 GB.

> ⚠️ **Auf SD-Karten die Zuordnungseinheit mitdenken** (z. B. fürs T-Deck): Viele Tiles sind nur wenige hundert Bytes groß, belegen aber je einen vollen Cluster. Mit Standard-Formatierung großer Karten (oft 128-KB-Cluster) vervielfacht sich der tatsächliche Platzbedarf gegenüber den Richtwerten oben. Deshalb exFAT mit **4096-Byte-Zuordnungseinheiten** formatieren — der [T-Deck-Assistent](t-deck.md) empfiehlt und erledigt genau das.

**Offline-Test:** Karten-Modus auf **Offline** stellen (oder kurz WLAN/LAN trennen) und die Zielregion durchzoomen — was jetzt sichtbar ist, ist wirklich lokal gespeichert. Fehlende Kacheln erscheinen als leere Flächen; dann den Download-Bereich/Zoom erweitern.

## Auf der Karte

* **Genauigkeitskreise** – eine eigene Ebene im Ebenen-Menü, standardmäßig aus. Ein Node, der seine Position absichtlich ungenau teilt, steht nicht dort, wo sein Punkt ist, sondern irgendwo im Umkreis. Der Kreis zeigt diesen Bereich, je nach Einstellung des Nodes von etwa 46 m bis 23 km Radius. Gezeichnet wird zurückhaltend: dünner Rand, sehr helle Füllung, unter den Markern. Überlappende Kreise addieren sich nicht zu einer Fläche, und Kreise, die im aktuellen Zoom nur wenige Pixel groß wären, entfallen. Der Client merkt sich die Genauigkeit eines Nodes über Neustarts hinweg

<img alt="Meshhessen Client – Karte mit der Ebene Genauigkeitskreise: um einige Nodes ein dünner Kreis in der Größe ihrer Positionsgenauigkeit" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-precision-circles.png" />

* **Karte im eigenen Fenster** – Rechtsklick auf den Reiter „Karte“ → „Eigenes Fenster“. Die Karte zieht mit Werkzeugleiste, Ebenen und Markierungen in ein eigenes Fenster um, praktisch für einen zweiten Bildschirm. Im Reiter steht dann „Zurückholen“; Schließen des Fensters legt die Karte ebenfalls zurück. Position und Größe werden gemerkt

<img alt="Meshhessen Client – Karte in einem eigenen Fenster mit Werkzeugleiste, Node-Positionen und Legende" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-own-window.png" />

* **Werkzeugleiste der Karte** – auf Raster- und Vektorkarte dieselben drei Knöpfe neben dem Zoom:
  * **🗂️ Layer** – alles, was sich auf der Karte schalten lässt: Nachbar-Linien mit ihren Optionen, Umweltdaten (Messwert-Boxen, Heatmap, Messgröße, Auswahl der Nodes) und auf der Vektorkarte die Zusatz-Layer samt 3D-Gelände
  * **📡 Traceroutes** – Traceroutes aus der Datenbank (mit Zeitraum, wahlweise ohne Duplikate) oder aus einer Datei auf die Karte laden; darunter die Liste der Traceroutes auf der Karte, jede einzeln oder alle zusammen entfernbar
  * **🧭 Legende** – liegt auf beiden Karten als Feld oben rechts auf der Karte und ist von Haus aus eingeblendet. Der Knopf bleibt gedrückt, solange sie zu sehen ist; das Kreuz im Feld blendet sie ebenfalls aus. Sie erklärt nur, zu schalten gibt es darin nichts:
    * die Pins der Nodes: Farbe des Nodes (rot ohne eigene Farbe), **grüner Rand** für Nodes, die Umweltdaten melden, der eigene Standort und die Beschriftung „Name +2“ für mehrere Nodes am selben Standort
    * die Linienarten eines Traceroutes, die Skala der Nachbar-Linien, solange sie gezeichnet werden, und die Farben der geladenen Traceroutes
    * auf der Vektorkarte die **Piktogramme der eingeschalteten Zusatz-Layer**: Ist „Feuerwehr / Rettung“ an, nennt die Legende alle Zeichen, die im Kartenausschnitt liegen (Hydrant Überflur und Unterflur, Defibrillator, Sammelplatz, Feuerwache …). Bevor die Zoomstufe erreicht ist, ab der die Ebene etwas zeigt, steht das dort

Das Menü „🗂️ Layer“ auf der Vektorkarte. Rechts die Legende mit den Piktogrammen des eingeschalteten Layers „Feuerwehr / Rettung“:
<img alt="Meshhessen Client – Vektorkarte mit geöffnetem Menü Layer: Nachbar-Linien, Umweltdaten, Zusatz-Layer und 3D-Gelände; rechts die Legende mit Piktogrammen der Feuerwehr-Ebene" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-layers-menu.png" />

Das Menü „📡 Traceroutes“ auf der Rasterkarte mit einem geladenen Traceroute. Die Legende nennt ihn ebenfalls, dazu die Skala der eingeschalteten Nachbar-Linien:
<img alt="Meshhessen Client – Rasterkarte mit geöffnetem Menü Traceroutes: Laden aus Datenbank oder Datei und Liste der Traceroutes auf der Karte; die Legende zeigt Nachbar-Linien und Traceroute" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-traceroutes-menu.png" />

* **Eigener Standort** – Rechtsklick in die Karte → „Eigenen Standort hier setzen“. Unter Einstellungen → Karte lässt sich stattdessen wählen: **„Standort des verbundenen Nodes als eigenen Standort verwenden“**. Dann richten sich Pin, Entfernungen, Richtungen und Tag/Nacht nach der Position, die der verbundene Node meldet (GPS oder feste Position). Meldet er keine, gilt weiter der im Client gesetzte Standort
* **Node-Positionen** als farbige Pins; Rechtsklick auf Node → Node-Info, DM senden, Farbe setzen, Notiz bearbeiten, anpinnen, Traceroute starten, Telemetrie/Positionsverlauf öffnen, Informationen anfordern
* **Mehrere Nodes am selben Standort** – Viele Nodes senden ihre Position mit verringerter Genauigkeit. Die Firmware setzt sie dann in die Mitte eines Rasterfelds, bei 13 Bit ist es rund 2,9 km breit. Alle Nodes eines Felds melden dieselben Koordinaten. Die Karte zeichnet dafür einen Pin; hinter dem Namen steht, wie viele Nodes dort noch stehen, etwa „StSP +3“. Ein Klick oder Rechtsklick auf den Pin listet alle Nodes dieses Standorts auf, der zuletzt gehörte steht oben und gibt dem Pin Farbe und Namen. Die Auswahl öffnet das gewohnte Menü des Nodes. Auch die Messwert-Box des Umwelt-Overlays gehört zum Standort: Sie nennt bis zu drei Nodes untereinander, den zuletzt gehörten zuerst, und darunter die Zahl der übrigen. Das gilt für Raster- und Vektorkarte

Ein Pin mit der Beschriftung „CLB1 +2“ und die Liste nach dem Klick:
<img alt="Meshhessen Client – Karte mit einem Pin für drei Nodes am selben Standort, Beschriftung CLB1 +2, und der Liste der drei Nodes" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-stacked-nodes.png" />

* **Node-Pfade** – GPS-Positionsverläufe aufzeichnen und anzeigen
* **Direkte Nachbar-Linien** – aktivierbar unter „🗂️ Layer“: Linien zu allen Nodes, die wir **direkt über HF (0 Hops, kein MQTT)** empfangen haben
  * Farbverlauf wählbar nach **SNR** (rot → gelb → grün) oder **Alter** der letzten direkten Verbindung (cyan → violett)
  * **Alle HF-Links (Nachbarinfo, Traceroute)** – zusätzlich die Funkstrecken zwischen anderen Stationen, wie sie aus Nachbarinfo-Antworten und -Broadcasts sowie Traceroute-Teilstrecken bekannt sind (letzte 24 h, mit „dauerhaft“ 30 Tage; je Paar eine Linie, Farbe = SNR). Mit „Informationen anfordern → Nachbarinfo“ lässt sich die Tabelle eines Nodes gezielt holen
  * Option **„Dauerhaft"** zeigt alle je direkt gehörten Nachbarn (statt nur der letzten 24 h)
* **Wegpunkte (Waypoints)** – empfangene Wegpunkte anzeigen; per Karte-Rechtsklick erstellen und senden. Ein Wegpunkt kann für einen Node gesperrt sein: Dann nimmt der Client Änderungen und Löschungen nur von diesem Node an und bietet das Löschen selbst nicht an
* **Umwelt- & Funk-Overlay** (unter „🗂️ Layer“, sobald die Umweltdaten in den Einstellungen eingeschaltet sind) – Messwert-Boxen an den Nodes und interpolierte Heatmap im Wetterdienst-Stil; neben allen Umweltmetriken (Temperatur, Feuchte, IAQ, Wind, Regen …) auch **SNR, RSSI und Noise Floor** als Flächen-Overlay. Die Funk-Flächen sind eine **interpolierte Darstellung beobachteter Messwerte, keine Abdeckungskarte**: SNR und RSSI gehören zu einer bestimmten Verbindung. Aufgetragen ist am Ort jedes Nodes, wie gut er hier empfangen wurde, und dazwischen wird geglättet. Ein Router mit guter Antenne, der aus 50 km mit +5 dB ankommt, sagt nichts darüber, wie ein Handgerät an derselben Stelle ankäme. Die Heatmap rechnet nur mit Werten der **letzten zwei Tage**, die Messwert-Boxen zeigen dagegen den letzten Wert eines Nodes samt Uhrzeit, egal wie alt er ist. Nach einer längeren Pause des Clients bleibt die Fläche deshalb leer, bis die Nodes wieder gemeldet haben. Das Menü „🗂️ Layer“ sagt das dann unter dem Haken für die Heatmap

### Umwelt- & Funk-Overlay in Bildern

Temperatur – Isothermen, Zonen-Beschriftung und Legende:
<img alt="Meshhessen Client – Temperatur-Heatmap-Overlay mit Isothermen auf der Meshtastic-Karte" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-environment-overlay-temp.png" />

Noise Floor – Funkqualität als Flächen-Overlay:
<img alt="Meshhessen Client – Noise-Floor-Heatmap-Overlay: Funkqualität als Fläche auf der Meshtastic-Karte" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-environment-overlay-noisefloor.png" />

Luftdruck:
<img alt="Meshhessen Client – Luftdruck-Heatmap-Overlay auf der Meshtastic-Karte" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map-environment-overlay-pressure.png" />

Mouse-Over-Messwert-Boxen direkt an den Nodes:
<img alt="Meshhessen Client – Mouse-Over-Messwert-Boxen des Umwelt-Overlays an den Meshtastic-Nodes" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/mouse-over-telemetry-environment-map.png" />

## 🚒 Feuerwehr-/Rettungs-Layer (Vektorkarte)

Zuschaltbarer Fach-Layer für Feuerwehr, Rettungsdienst und Katastrophenschutz – gedacht als Unterstützung im Einsatz- und Übungsfall (z. B. „Wo ist der nächste Hydrant / Rettungspunkt?"). Die Daten kommen **live aus OpenStreetMap** (tägliche Updates auf dem Meshhessen-Server) – die Abdeckung hängt also vom lokalen Mapping-Stand ab. Farbkonvention wie im Feuerwehrplan: **rot** = Löschmittel/Meldung, **blau** = Löschwasser-Vorrat, **grün** = Rettung, **orange** = Katastrophenschutz.

> ⚠️ **Keine amtlichen Daten.** Die Objekte stammen aus OpenStreetMap, sie sind von Freiwilligen erfasst und nicht behördlich geprüft. Der tägliche Abgleich auf dem Server übernimmt Änderungen aus OpenStreetMap, er prüft nichts vor Ort: Ein eingezeichneter Hydrant kann versetzt, stillgelegt oder nicht betriebsbereit sein, und ein fehlender Eintrag heißt nicht, dass dort keiner steht. Ohne Netz zeigt der Client den Stand, den er zuletzt geladen hat; ein Offline-Paket kann deutlich älter sein als der Bestand auf dem Server. Das Erfassungsdatum eines Objekts steht im Detail-Popup, soweit es in OpenStreetMap gepflegt ist. Im Einsatz gelten die Unterlagen der eigenen Organisation.

| Symbol | Objekttyp | sichtbar ab Zoom |
|---|---|---|
| 🔴 H (gefüllt = Überflur, Ring = **Unterflur**) | Hydrant | 15 |
| 🔴 Flamme + Name | Feuerwache | 13 |
| 🔴 Kreuz + Name | Rettungswache | 13 |
| 🔴 Sirene | Sirene | 13 |
| 🔴 Leiter | Anleiterstelle | 14 |
| 🔴 E / F / M / C / K | Einspeisung / Feuerlöscher / Feuermelder / Löschschlauch / Feuerwehrschlüsseldepot (FSD) | 16 |
| 🔵 S | Saugstelle | 14 |
| 🔵 T | Löschwasserbehälter | 14 |
| 🔵 L | Löschteich | 13 |
| 🔵 N | Notrufsäule | 15 |
| 🟢 Kreuz + **Nummer** | Rettungspunkt | 13 |
| 🟢 Sammelplatz | Sammelplatz / Evakuierungspunkt | 13 |
| 🟢 Herz (AED) | Defibrillator | 15 |
| 🟢 Kreuz | Erste-Hilfe-Kasten | 16 |
| 🟢 Rettungsring | Rettungsring / Wasserrettung | 14–16 |
| 🟠 Kreuz | Katastrophenschutz-Anlaufstelle | 13 |
| 🔴 Kreuz | Bergrettung | 13 |
| Helipad | Hubschrauberlandeplatz | 13 |

* **Klick auf ein Objekt** öffnet ein Detail-Popup mit allen in OSM gepflegten Attributen: Bauart (z. B. Unterflur/Überflur/Wandhydrant), Kupplungen, Durchfluss, Druck, Wasserquelle, Wasservolumen, Betreiber, Öffnungszeiten, Standortbeschreibung (bei Defis z. B. „Foyer, 1. OG") und Erfassungsdatum
* Icons überlappen bewusst („im Einsatz will man jeden Punkt sehen") und verdrängen keine Kartenbeschriftung
* **Offline nutzbar:** online betrachtete Gebiete landen automatisch im Cache; im Vektor-Offlinepaket-Downloader lässt sich der Layer gezielt für ein Gebiet mitladen
* Solange der Layer ausgeschaltet ist, wird **kein einziges Byte** dafür übertragen
* Die Architektur ist für weitere Fach-Layer vorbereitet (z. B. THW, Krankenhäuser)

Vergleich: klassische Rasterkarte – ohne zuschaltbare Fach-Layer:
<img alt="Meshhessen Client – klassische Rasterkarte ohne Feuerwehr-Layer (Vergleichsbild)" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/raster_wo_hydrant.png" />

Derselbe Ausschnitt als Vektorkarte mit aktivem 🚒 Feuerwehr-/Rettungs-Layer (Klick zeigt Details):
<img alt="Meshhessen Client – Vektorkarte mit Feuerwehr-Layer: Hydranten, Wachen und Rettungspunkte auf der Meshtastic-Karte" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/vector_w_hydrant.png" />

Klick auf einen Hydranten zeigt die Details – hier ein Unterflurhydrant (Ring-Symbol) mit Wasserquelle:
<img alt="Meshhessen Client – Hydranten-Detail-Popup auf der Vektorkarte: Unterflurhydrant mit Bauart und Wasserquelle" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/hydrant_unterflur.png" />

## Weitere Screenshots

Direkte HF-Nachbarn mit SNR-Farbverlauf auf der Vektorkarte:
<img alt="Meshhessen Client – Nachbar-Linien mit SNR-Farbverlauf auf der Vektorkarte (0-Hop HF)" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/vector_w_neighborlinks.png" />

Offline-Karte mit Node-Positionen und Entfernungsanzeige:
<img width="1250" height="813" alt="Meshhessen Client – Windows-App für Meshtastic-Geräte: Offline-Karte mit Node-Positionen (OSM)" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map.png" />

Direkte HF-Nachbarn als Linien auf der Rasterkarte (Farbverlauf nach SNR oder Alter):
<img alt="Meshhessen Client – Direkte Meshtastic-Nachbarn als farbige Linien auf der Karte (0-Hop HF, SNR-Farbverlauf)" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/map_neighbor_lines.png" />

Node-Standort-Verlauf (GPS-Track) auf der Karte:
<img width="967" height="411" alt="Meshhessen Client – Meshtastic Node-Standort-Verlauf GPS-Track auf Karte" src="https://github.com/user-attachments/assets/0415083a-9f22-44fc-b767-be66b69892cd" />
