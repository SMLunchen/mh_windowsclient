# 🚀 Schnellstart & Verbindung

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/getting-started/)

## Installation in 5 Schritten

1. **Download:** Neueste `MeshhessenClient.exe` aus den [Releases](https://github.com/SMLunchen/mh_windowsclient/releases) herunterladen — die EXE bringt die komplette .NET-Laufzeitumgebung bereits mit (self-contained), es muss **nichts installiert** werden
2. **Gerät anschließen:** Meshtastic-Device per USB anstecken (oder TCP/Bluetooth bereithalten)
3. **Starten:** Doppelklick auf `MeshhessenClient.exe` – die App läuft ohne Installer direkt los
4. **Verbinden:** Verbindungstyp wählen (Serial, TCP oder Bluetooth) → „Verbinden" klicken. Wer den Client immer mit demselben Gerät nutzt, schaltet unter Einstellungen → Verbindung „Beim Start automatisch mit dem zuletzt verwendeten Gerät verbinden“ ein – bei Bluetooth sucht der Client dafür beim Start erst nach Geräten
5. **Loslegen:** 3–10 Sekunden warten bis Kanäle geladen sind, dann Nachrichten senden

> Nur wer den Client [selbst aus dem Quellcode baut](technik.md#aus-quellcode-bauen), braucht das .NET 8 SDK.

> Die App ist vollständig offline-fähig. Keine Cloud, keine Registrierung, keine Telemetrie zum Entwickler.

### ⚠️ Windows SmartScreen

Beim ersten Start kann Windows SmartScreen warnen („Unbekannter Herausgeber") — das ist bei unsignierten Open-Source-Downloads normal: Die EXE ist nicht mit einem (kostenpflichtigen) Code-Signing-Zertifikat signiert. **„Weitere Informationen" → „Trotzdem ausführen"** startet die App. Wer auf Nummer sicher gehen will, lädt nur aus den offiziellen [GitHub-Releases](https://github.com/SMLunchen/mh_windowsclient/releases) und vergleicht die dort angegebene SHA-256-Prüfsumme (PowerShell: `Get-FileHash MeshhessenClient.exe`).

### Was die App auf die Platte legt

Alles bleibt im EXE-Verzeichnis (portabel, per USB-Stick mitnehmbar): `meshhessen-client.ini` (Einstellungen), `telemetry.db` (Telemetrie), `maptiles/` und `vectortiles/` (Kartencache), `logs/` (Nachrichten-Logs), `traceroutes/` (gespeicherte Traceroutes). Was davon vertraulich ist, steht unter [Datenspeicherung, Datenschutz und Weitergabe](#datenspeicherung-datenschutz-und-weitergabe).

## Verbindungstypen

| Typ | Transport | Besonderheiten |
|----|----|----|
| USB/Serial | COM-Port, 115200 baud | Wakeup-Sequenz, Geräte-Debug-Text wird erkannt und separat geloggt |
| TCP/WiFi | TCP-Socket | Hostname/IP + Port konfigurierbar |
| Bluetooth | BLE GATT | Direkte FromRadio/ToRadio-Pakete |

* **Letzte Verbindung merken** – Verbindungsart (Serial / BT / WiFi) und zuletzt genutztes BT-Gerät werden gespeichert und beim nächsten Start automatisch vorausgewählt
* **Netzwerk-Nodes (WiFi/LAN)** – das Feld „Host“ ist eine Liste: **★** gespeicherte Nodes mit eigenem Namen, **🕘** die zuletzt verbundenen Adressen (mit dem Namen des Nodes dahinter), **🔍** im lokalen Netz gefundene Nodes. Der Knopf ★ speichert die eingetragene Adresse unter einem Namen, benennt sie um oder entfernt sie. Der Knopf 🔍 sucht Meshtastic-Nodes im lokalen Netz, wie es die Handy-Apps tun (mDNS). Die Suche erreicht nur Nodes im selben Netz; manche Router und Gast-WLANs sperren sie

<img alt="Meshhessen Client – Verbindungsleiste: Host-Liste für Netzwerk-Nodes mit Favoriten-Knopf und Suche im lokalen Netz" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/connection-network-bar.png" />

* **Fensterposition** – Größe, Position und „maximiert“ des Hauptfensters werden gemerkt, ebenso für das Funk-Echo-Fenster und die [Karte im eigenen Fenster](karte.md#auf-der-karte). War eines der beiden beim Beenden offen, öffnet es sich beim nächsten Start wieder. Liegt die gemerkte Position auf einem nicht mehr angeschlossenen Bildschirm, startet das Fenster in der Standardgröße
* **Auto-Reconnect** – nach Einstellungsänderungen, die einen Geräte-Neustart erfordern
* **Per-Node-Stationsname** – pro verbundenem Node ein eigener Stationsname (✏-Button neben dem Verbinden-Button)

### Bluetooth bricht ständig ab?

Wenn der Client im Debug-Log immer wieder `[BLE] Device disconnected` meldet und danach 10–50 Sekunden lang nicht neu verbinden kann („Meshtastic service not found … Unreachable"), reißt die Funkverbindung ab – der Client beendet sie nicht. Nach dem dritten Abbruch innerhalb von 10 Minuten zeigt der Client dazu einen Hinweis.

Häufigste Ursache ist eine **zu schwache Funkstrecke**: Node auf dem Dachboden, PC ein oder zwei Etagen tiefer, ein schwacher Bluetooth-Adapter im PC oder 2,4-GHz-Störer (WLAN, USB-3-Geräte direkt neben dem Adapter). Typisch dafür: Der Abbruch kommt mitten im Datenstrom – etwa beim Laden der Node-Liste nach dem Verbinden – und der Node ist danach einige Sekunden nicht erreichbar, bis Windows ihn wieder findet. Abhilfe: Abstand verringern oder einen Bluetooth-Adapter mit externer Antenne nutzen.

Der Client federt das ab: Beim automatischen Neuverbinden mit demselben Node lädt er die Node-Liste nicht erneut, sondern nur Konfiguration und Kanäle (der lange Download war der Moment, in dem schwache Strecken meist abrissen), und die Pausen zwischen den Versuchen wachsen mit jedem Fehlversuch. Beim Verbinden schreibt er die Signalstärke des Nodes ins Log („Node signal during connect: −87 dBm“) – Werte unter etwa −85 dBm sind zu schwach. Zur Fehlersuche gibt es unter Einstellungen → Debug die Option „Node-Log über Bluetooth mitlesen“; sie braucht auf dem Node „Debug-Log über API“ in der Sicherheits-Konfiguration und belastet die Funkstrecke zusätzlich.

**Wie der Client liest:** Er liest den Node nur dann, wenn der Node etwas angekündigt hat (FROMNUM-Meldung) oder der Client gerade etwas gesendet hat – so wie die Android-App und die Python-CLI. Dazu kommt alle 1,5 Sekunden ein Sicherheits-Blick, falls Windows eine Meldung verschluckt. Beim Verbinden fordert er das schnellste Verbindungsintervall an, damit Konfiguration und Node-Liste zügig laden, und gibt es danach wieder frei; der Node darf dann sein eigenes, ruhigeres Intervall wählen. Die Einstellung **„Schonender Bluetooth-Modus“** (Einstellungen → Bluetooth) verzichtet von Anfang an auf das schnelle Intervall: Die Node-Liste lädt langsamer, dafür bekommt eine schwache Strecke mehr Luft. Nach wiederholten Abbrüchen bietet der Client diesen Modus im Hinweis-Dialog direkt an.

#### 📶 Bluetooth-Anzeige in der Kopfzeile

Bei einer Bluetooth-Verbindung steht neben dem grünen Verbindungspunkt **📶 −72 dBm**: die Signalstärke des Nodes, gemessen beim Verbindungsaufbau. Windows liefert für eine stehende Verbindung keinen Wert, deshalb ändert sich die Zahl erst beim nächsten Verbinden; „📶 –“ heißt, dass beim Verbinden kein Advertising-Paket gehört wurde. Mauszeiger darauf zeigt die Zähler der Verbindung, ein Klick öffnet sie als Fenster mit **„Kopieren“** – für eine Fehlermeldung einfach einfügen. Dieselben Zahlen stehen alle 10 Minuten und beim Trennen als `[BLE] Link stats` im Log.

| Zeile | Bedeutung |
|---|---|
| **Signal beim Verbinden** | Stärke der Advertising-Pakete des Nodes in dBm, dazu die Zahl der gehörten Pakete. Ab −70 dBm gut, bis −85 dBm mittel, darunter schwach – dann erklärt die Funkstrecke die Abbrüche. |
| **Modus · Phase** | *schnell* (Standard) oder *schonend* (Einstellung). *Initialisierung* = schnelles Intervall angefordert, solange Konfiguration und Node-Liste laden; *Dauerbetrieb* = Anforderung freigegeben, der Node wählt sein eigenes Intervall. |
| **Verbindungsintervall** | Das von Windows ausgehandelte Intervall in ms, dazu Latenz und Supervision-Timeout. Beim Laden etwa 15 ms, danach typisch 30–50 ms. Nur ab Windows 11 22H2; ältere Versionen melden es nicht. |
| **Verbunden seit** | Dauer der aktuellen Verbindung. |
| **Lesevorgänge** | Alle Abfragen des Nodes, davon Anteil leer, mit Daten und fehlgeschlagen. Ein hoher Leer-Anteil ist normal (Sicherheits-Poll). Fehler sollten bei 0 bleiben – drei in Folge gelten als abgerissene Verbindung. |
| **FROMNUM-Meldungen** | Wie oft der Node neue Daten angekündigt hat, und ob das Abo steht. Bleibt die Zahl bei stehender Verbindung lange bei 0, kommen die Meldungen auf diesem Adapter nicht an; dann trägt allein der Sicherheits-Poll. |
| **Leseläufe** | Wodurch gelesen wurde: nach Meldung, nach eigenem Senden, per Sicherheits-Poll (Intervall in Klammern). Im gesunden Betrieb überwiegen Meldung und Senden. |
| **Schreibvorgänge** | An den Node gesendete Pakete und davon fehlgeschlagene. |

**Kopplung:** Der Client entfernt eine Windows-Kopplung **nie ohne Rückfrage**. Ist der Node nicht erreichbar (aus, außer Reichweite, Neustart), versucht er es einfach weiter. Nur wenn der Node antwortet und die gespeicherte Kopplung nicht mehr zu ihm passt – typisch nach Firmware-Update, Werksreset oder Bluetooth-OTA –, fragt er, ob die Kopplung entfernt und neu aufgebaut werden soll; im automatischen Neuverbinden frühestens beim zweiten solchen Befund und nur einmal.

Zweite Ursache bei **nRF52-Geräten (RAK4631, T-Echo, ThinkNode M1/M6, T114, T1000-E …) mit Firmware vor 2.8.0**: Diese Firmware schaltet Bluetooth komplett ab, sobald ein serieller Client per USB die Meshtastic-Schnittstelle öffnet – Python-CLI, Web-Client, Handy am USB-Kabel oder eine zweite Client-Instanz. Bluetooth kommt erst zurück, wenn dieser Client trennt, spätestens nach 15 Minuten. Das betrifft nur Nodes, an deren USB-Buchse tatsächlich ein Rechner hängt – ein reines Netzteil zählt nicht. Abhilfe: USB-Datenverbindung trennen bzw. das andere Programm beenden – oder die Firmware auf **2.8.0 oder neuer** aktualisieren ([Firmware-Update](firmware-update.md)), dort ist das behoben. Der Meshhessen Client selbst meldet beim Trennen das Sitzungsende an den Node (`disconnect`), sodass nach einer seriellen Sitzung im Client Bluetooth sofort wieder frei ist.

## System & Oberfläche

* **Update-Check** – beim Start wird automatisch nach neuen Versionen gesucht; bei verfügbarem Update erscheint ein klickbarer Hinweis in der Statusleiste (offline-fähig: kein Fehler ohne Internet)
* **Multi-Sprache** – Deutsch und Englisch (umschaltbar in Einstellungen)
* **Einstellungen in sieben Seiten** – links die Navigation, in der Mitte die gewählte Seite: Allgemein (Sprache, Darstellung, Verbindung, Bluetooth, Zeitabgleich, Remote-Administration), Benachrichtigungen (mit Funk-Echo), Karte, Nachrichten, Daten und Analyse, Kiosk und Debug. „Einstellungen speichern“ gilt für alle Seiten zusammen; der Hinweis „Ungespeicherte Änderungen“ erscheint auch, wenn die geänderte Seite gerade nicht zu sehen ist. Rechts bleiben Node-Konfiguration und Geräteinfo stehen
* **Farbschema wählbar** unter Einstellungen → Allgemein: Light Mode, Dark Mode, Windows folgen und fünf Designs (Grau, Marine, Hellblau, Orange, Phosphor). Alle Fenster des Clients folgen dem gewählten Schema. Eine Farbe, die du einem Node gegeben hast, bleibt in jedem Design, die Schrift darauf passt sich an
* **Schriftgröße in fünf Stufen** (85 bis 150 %), ebenfalls unter Einstellungen → Allgemein: vergrößert Schrift und Bedienelemente in allen Fenstern, die Karte behält ihren Maßstab
* ModernWPF Fluent-Design
* **Automatisches Logging** aller Nachrichten (`logs/`)
* **Debug-Tab** mit Live-Log fürs Troubleshooting
* **Meshhessen-Schnellkonfiguration** – One-Click für Short Slow + EU868 + Meshhessen-Kanal

<img alt="Meshhessen Client – Einstellungen mit Navigation links, auf der Seite Allgemein die aufgeklappte Auswahl des Farbschemas mit acht Einträgen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/settings-pages.png" />

### Farbschema und Schriftgröße

Das Farbschema steht unter Einstellungen → Allgemein → Darstellung. Die Auswahl wirkt sofort und in allen offenen Fenstern, auch in Menüs, Meldungen und gezeichneten Diagrammen.

| Auswahl | Aussehen |
|---|---|
| **Light Mode (hell)** | heller Grund |
| **Dark Mode (dunkel)** | schwarzer Grund |
| **Windows folgen** | hell oder dunkel, wie in Windows eingestellt; wechselt mit, wenn Windows umschaltet |
| **Grau (dunkel)** | dunkelgrau, eine Stufe heller als der Dark Mode |
| **Marine (dunkelblau)** | dunkles Blau |
| **Hellblau** | hell, angelehnt an Windows XP und 7 |
| **Orange (dunkel)** | warmer dunkler Grund mit orangen Akzenten |
| **Phosphor (grün auf schwarz)** | grüne Schrift auf fast schwarzem Grund, wie ein Monochrom-Monitor |

Sechs der acht Einträge im Vergleich, jeweils der Reiter „Nodes“:
<img alt="Meshhessen Client – die sechs Designs Light Mode, Grau, Marine, Hellblau, Orange und Phosphor im Vergleich am Reiter Nodes, mit den festen Node-Farben in jedem Design" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/designs.png" />

Die Farbe, die du einem Node gegeben hast, bleibt in jedem Design dieselbe. Die Schrift darauf richtet sich nach der Farbe: schwarz auf Gelb, Cyan oder Grün, weiß auf Lila oder Braun. Die Chat-Blasen bleiben nahe an Grau, damit der Farbton eines Nodes darauf zu erkennen ist:
<img alt="Meshhessen Client – Chat mit getönten Blasen in den Designs Hellblau und Orange" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/designs-chat.png" />

Die Schriftgröße steht direkt darunter, in fünf Stufen: 85, 100, 115, 130 und 150 %. Sie vergrößert Schrift und Bedienelemente in allen Fenstern, Menüs und Tooltips. Die Karte behält ihren Maßstab. Reicht die Breite des Fensters nicht mehr, bricht die obere Leiste in mehrere Zeilen um:
<img alt="Meshhessen Client – Schriftgröße Normal (100 %) und Sehr groß (150 %) im Vergleich, bei 150 % bricht die obere Leiste um" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/text-size.png" />

## Nachrichten-Logs

Alle Nachrichten werden automatisch geloggt unter `[EXE-Verzeichnis]/logs/`:

* `Channel_0_Primary.log` – Kanalverläufe
* `DM_DEADBEEF_Alice.log` – Direktnachrichten

## Programm-Log

Der Client schreibt sein Protokoll nach `meshhessen-client.log` neben der EXE. Jede Zeile trägt Uhrzeit und Stufe: `INF` für das, was passiert ist, `WRN` für Warnungen, `ERR` für Fehler und `DBG` für Detailzeilen.

* **Schlanke Datei:** Standardmäßig stehen in der Datei Ereignisse, Warnungen und Fehler. Die Detailzeilen zu jedem Paket, Node und Schritt bleiben draußen, ein Verbindungsaufbau braucht so rund 50 statt 900 Zeilen
* **Nichts geht verloren:** Die letzten 300 Detailzeilen hält der Client im Speicher. Tritt eine Warnung oder ein Fehler auf, schreibt er sie davor ins Log, mit dem Kennzeichen `CTX` und ihrer eigenen Uhrzeit. Ein Problem kommt also weiter mit seiner Vorgeschichte an
* **„Ausführliches Log“** (Einstellungen → Debug) schreibt jede Detailzeile sofort in die Datei, wie früher
* **Der Debug-Tab** zeigt immer alle Zeilen live, unabhängig von diesem Schalter

* **Größe:** Eine Datei wird höchstens 5 MB groß. Dann wird sie zu `meshhessen-client.1.log`, ältere rücken auf `.2` und `.3`, die älteste entfällt. Zusammen sind das höchstens rund 20 MB, und auch eine lange Sitzung behält ihre Vorgeschichte
* **Schlüssel und Passwörter stehen nicht im Log.** Schreibt der Client Einstellungen ans Gerät, nennt das Log nur Art und Größe der Nachricht
* **Drei Debug-Schalter ändern das** (Einstellungen → Debug, alle standardmäßig aus):
    * **„Schlüssel und Passwörter ins Log schreiben“** – Admin-Nachrichten stehen vollständig im Log, mit WLAN-Passwort, MQTT-Passwort, Kanal-Schlüsseln, privatem Schlüssel und der Sicherheitsnummer einer Schlüsselprüfung
    * **„Serielle Daten-Debug (Hex-Dump)“** und **„Bluetooth-Debug“** – alles, was über die Verbindung geht, als Hex. Dazu gehört die Gerätekonfiguration und damit ebenfalls Schlüssel und Passwörter
* **Vor dem Weitergeben eines Logs:** Das Log vermerkt selbst, ab wann einer dieser Schalter an war, die Zeilen beginnen mit `[LOG]`. Logs aus Versionen bis 1.7.4 enthalten Konfigurations-Schreibvorgänge immer vollständig; dort die Zeilen mit `payload[` entfernen
* **Zweite Instanz:** Läuft der Client zweimal aus demselben Ordner, schreibt die zweite Instanz nach `meshhessen-client.pid<Nummer>.log`

Die Debug-Schalter auf der Seite „Debug“ der Einstellungen:
<img alt="Meshhessen Client – Debug-Schalter in den Einstellungen, darunter Schlüssel und Passwörter ins Log schreiben" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/settings-debug.png" />

## Datenspeicherung, Datenschutz und Weitergabe

Der Client legt alles im EXE-Verzeichnis ab und **verschlüsselt nichts davon**. Wer den Ordner oder den USB-Stick in die Hand bekommt, liest alles mit. Vor dem Weitergeben einer Kopie, vor dem Verleihen des Sticks und vor dem Hochladen eines Logs deshalb aussortieren:

| Datei oder Ordner | Inhalt | Schutzbedarf |
|---|---|---|
| `firmware\backups\` | Konfigurations-Backups als JSON: Kanalschlüssel, privater Schlüssel des Nodes, WLAN-Passwort, MQTT-Zugangsdaten | Sehr hoch. Wer diese Datei hat, kann den Node nachbauen und alle Kanäle mitlesen |
| `messages\` | Nachrichtenverlauf als Datenbank, auch entschlüsselte Direktnachrichten | Hoch |
| `logs\` | Nachrichten-Logs als Text, je Kanal und je Gesprächspartner | Hoch |
| `meshhessen-client.log` und ältere Log-Dateien | Programm-Log. Ab 1.7.4.1 ohne Schlüssel und Passwörter, solange der Debug-Schalter dafür aus ist; Logs aus älteren Versionen können sie enthalten | Je nach Inhalt hoch |
| `telemetry.db` | Telemetrie, Positionen und Positionsverlauf der Nodes, Traceroutes, Funkstrecken, Funk-Echo-Journal; bei eingeschalteter Online-Quelle des Mesh Observatory auch Nodes und Strecken aus der Hessen-Karte | Standort- und Infrastrukturdaten, je nach Anwendung hoch |
| `locationlogs\` | Positions-Log je Node als CSV, wenn eingeschaltet | Standortdaten |
| `traceroutes\` | Gespeicherte Traceroutes mit den beteiligten Nodes | Infrastrukturdaten |
| `node_keys.csv` | Öffentliche Schlüssel der gehörten Nodes mit ihren Namen | Die Schlüssel sind öffentlich, die Zuordnung zeigt aber, wen der Node kennt |
| `meshhessen-client.ini` | Einstellungen: eigene Kartenposition, zuletzt genutzte Adressen und Anschlüsse, Kiosk-Passwort als Hash | Mittel |
| `dashboards.json`, `telemetry_polling.json` | Dashboards und Abfragepläne mit Node-Nummern | Gering |
| `meshtasticd\` | Dateien des MeshStick-Assistenten | Gering |
| `maptiles\`, `vectortiles\`, `webview2-data\`, `firmware\` ohne `backups` | Karten-, Browser- und Firmware-Cache | Gering; zeigt, welche Gebiete angesehen wurden |

Die Schlüssel des verbundenen Nodes hält der Client nur im Arbeitsspeicher. Auf die Platte kommen sie allein über ein Konfigurations-Backup, oder über das Programm-Log, wenn der Debug-Schalter „Schlüssel und Passwörter ins Log schreiben“ an ist.

**Eine saubere Kopie zum Weitergeben** besteht aus der EXE allein. Beim ersten Start legt der Client alles andere neu an. Sollen Karten mitgehen, kommen `maptiles` und `vectortiles` dazu.

**Auf einem USB-Stick im Einsatz** gilt: Den Stick wie ein Funkgerät mit eingelegtem Schlüssel behandeln. Geht er verloren, ist der Nachrichtenverlauf in fremder Hand. Liegt ein Konfigurations-Backup darauf, gilt alles darin als bekannt: die Kanalschlüssel, der private Schlüssel des Nodes und die Zugangsdaten für WLAN und MQTT. Dann die Kanalschlüssel wechseln, am Node ein neues Schlüsselpaar erzeugen und die Passwörter für WLAN und MQTT ändern. War der Node als Admin anderer Nodes eingetragen, dort den alten öffentlichen Schlüssel aus den Admin-Schlüsseln entfernen. Mit Firmware 2.8 bekommt der Node mit dem neuen Schlüssel auch eine neue Nummer, und Gesprächspartner brauchen seinen neuen öffentlichen Schlüssel. Ein verschlüsselter Stick, zum Beispiel mit BitLocker To Go, nimmt dem Verlust die Schärfe.

## Bekannte Einschränkungen

* Getestet mit Firmware 2.x
* T-Deck: Channels werden nicht immer in der Config-Sequenz mitgesendet (Retry-Workaround aktiv) – das T-Deck ist fast schon mit sich selbst überfordert, daher dauert dort alles etwas länger…

## Weiterführend

* [🗺️ Karte & Offline-Nutzung](karte.md)
* [📨 Nachrichten & Kommunikation](nachrichten.md)
* [📊 Telemetrie & Funkanalyse](telemetrie.md)
* [🔧 Node-Verwaltung & Fernkonfiguration](node-verwaltung.md)
* [🖧 Virtual Node](virtual-node.md) · [🔧 T-Deck-Assistent](t-deck.md) · [🔒 Kiosk-Modus](kiosk.md)
* [🏗️ Technik & Protokoll](technik.md)
