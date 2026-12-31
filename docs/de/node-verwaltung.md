# 🔧 Node-Verwaltung & Fernkonfiguration

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/node-management/)

## Knoten-Übersicht

* **Alle dem Client bekannten Nodes** mit SNR, Batterie, Entfernung, Hop-Anzahl
  * **Kachelansicht (Fancy View)** – optional in Einstellungen → Darstellung aktivierbar: tauscht die Tabelle gegen eine responsive Kachel-Oberfläche (Spaltenanzahl wächst/schrumpft mit der Fensterbreite)
    * Pro Kachel: ShortName-Badge in Node-Farbe, 🔑/🔓 PKI-Status, voller Name, „vor X min", ⭐-Favoritenstern, 📡 Infrastruktur-, ☁ MQTT- und 🚫 Ignoriert-Symbol; ab Firmware 2.8 zusätzlich 📶 („per Funk gehört", beliebige Hop-Zahl, vom Gerät gemeldet) und 💬 mit dem Status-Text des Nodes
    * Strom (extern versorgt oder Batterie + Spannung), Entfernung + Höhe, Hops, RSSI/SNR mit Farbverlauf, Umwelt-Telemetrie (🌡/💧/🌬), Hardware-Modell · Geräterolle · Node-ID
    * Eigener Node immer ganz oben, virtualisiertes Scrolling auch bei 1000+ Nodes
  * **SNR/RSSI nur bei direktem Empfang** – Signalwerte werden nur angezeigt, wenn das letzte Paket des Nodes direkt (0 Hops, kein MQTT) bei uns ankam; bei Relay-Nodes zeigt die Spalte stattdessen die Hop-Anzahl, bei unbekannter Hop-Zahl (sehr alte Firmware ohne `hop_start`) „? Hops“ – unbekannt zählt nicht als direkt, wie in der Android-App
  * **Direktverbindung aus dem eigenen Gedächtnis** – ob ein Node als *direkt* gilt, entscheidet nicht das zuletzt gehörte Paket, sondern was der Client selbst gesehen hat: direkt gehörte Pakete (0 Hops, nicht über MQTT, mit RSSI), per Funk gehörte Pakete beliebiger Hop-Zahl, MQTT-Kopien, und Nachbarinfo-/Traceroute-Belege, dass der Node *uns* direkt hört (nur für Nodes, die wir selbst per Funk hören – eine MQTT-Kopie kann nie zum Direktkontakt werden). Funkkontakte zählen **48 Stunden**: eine zwischendurch über MQTT oder per Relais gehörte Kopie wirft einen Nachbarn nicht raus, ein Node, der nur noch über MQTT kommt, rotiert nach zwei Tagen raus. Dieses Wissen überlebt Neustarts (`telemetry.db`); die Node-DB des Geräts, deren Zeilen rotieren, dient nur als Ersatz, wenn der Client selbst nichts hat. Die SNR-Spalte zeigt weiter den Weg des *letzten* Pakets („7,5“, „2 Hops“, „4,5 / MQTT“); ihr Tooltip (auch an der Hop-Zeile der Kachel) nennt die Einstufung mit Alter und Quelle: „Direkt gehört vor 3 h (SNR 7,5)“, „Hört uns direkt …“, „Über Funk gehört … (2 Hops)“, „Nur über MQTT – letzter Funkkontakt …“
  * **Jedes dekodierte Paket zählt als Kontakt** – „Zuletzt gesehen“, SNR und RSSI folgen jedem Paket des Nodes (Textnachricht, Traceroute-Antwort, ACK …), wie in der Node-DB der Firmware und in der Android-App; der Direkt-SNR nur aus Paketen mit 0 Hops und nicht über MQTT. „Zuletzt gesehen“ nimmt dabei die Zeit, zu der das eigene Funkgerät das Paket empfangen hat (`rx_time`, wie die Firmware), nicht die Uhrzeit, zu der der Client es verarbeitet. Das zählt, wenn das Funkgerät Pakete zwischengespeichert hat, etwa während der Client nicht verbunden war: Beim Verbinden springen diese Nodes nicht auf „jetzt“. `rx_time` ist die Empfangszeit am eigenen Funkgerät, nicht die Sendezeit: Ein Paket, das verspätet über MQTT oder als Store-&-Forward-Wiederholung eintrifft, trägt die Zeit dieses Eintreffens. Meldet das Funkgerät keine gültige Zeit, nimmt der Client die eigene Uhr
  * **Filter bleiben erhalten** – „Gesehen“ (5 Min … 60 Tage), „MQTT ausblenden“, „nur Favoriten“, „nur direkt“ und „Ignorierte anzeigen“ werden gespeichert und beim nächsten Start wieder angewendet
  * **Spalte „Rolle“** – die Geräterolle (Client, Router, Client Mute, Repeater, …) direkt hinter der ID, sortierbar (bekannte Rollen zuerst, dann alphabetisch) und im Textfilter berücksichtigt; in der Kachelansicht auch als Sortieroption
  * **Akku-Spalte** – Prozent aus der Geräte-Telemetrie des Nodes; **🔌** steht für „extern versorgt oder ohne Akku“ (die Firmware meldet dafür Stufe 101) und sortiert über 100 %. Der Wert bleibt stehen, bis eine neue Messung kommt – ein Node-Info-Paket setzt ihn nicht zurück – und wird nach dem Start aus der Telemetrie-DB wiederhergestellt. Den Akku des **verbundenen** Nodes zeigt außerdem die Kopfzeile neben dem Verbindungsstatus (🔋 mit Prozent, unter 50 % gelb, unter 20 % rot; Tooltip mit Spannung). Lädt der Node oder hängt er am Netz, steht dort 🔌 mit der Spannung, und der Tooltip nennt einen daraus geschätzten Ladestand
  * **Nodes behalten ihre Geschichte, wenn sich ihre Nummer ändert (Firmware 2.8)** – seit 2.8 ist die Node-Nummer die CRC32 des Public Keys: Jeder Node bekommt mit dem Upgrade von 2.7 eine neue Nummer, ebenso nach Werksreset oder mit neuem Schlüssel. Der Client erkennt den Umzug (derselbe Public Key unter einer anderen Nummer, und die neue Nummer ist genau die CRC32 dieses Schlüssels) und zieht DM-Verlauf, Kanalnachrichten, Telemetrie, Link-Gedächtnis, Notiz, Farbe, Pin, Favorit, Dashboards und Abfrageplan auf die neue Nummer um; die Zeile in der Liste bleibt dieselbe. Die alte Nummer gilt als abgelöst und taucht nicht als Geister-Node wieder auf (eine veraltete Node-DB-Zeile des Geräts wird übergangen), bis jemand unter ihr einen *anderen* Schlüssel zeigt. Eine Nummer, die nur einen fremden Schlüssel kopiert, zieht nichts um. Beim **eigenen** Gerät folgt der Client zusätzlich der Verbindung: Meldet die Firmware mitten in der Sitzung eine neue Nummer oder hat dasselbe Gerät (Hardware-Kennung) beim nächsten Verbinden eine andere, ziehen die eigenen Nachrichten und der Telemetrie-Verlauf mit – auch nach einem neuen Schlüssel. Ein Hinweis unter dem Verbindungsstatus nennt alte und neue Nummer
  * **Namen überleben das Neuverbinden** – der Client merkt sich Kurz-/Langname, Hardware und Rolle jedes identifizierten Nodes lokal (`telemetry.db`); liefert die Node-DB des Geräts eine Zeile ohne User (der Node wurde nur per ID gehört, z. B. bei PKI-Paketen, die nur der Client entschlüsseln konnte), wird sie aus diesem Speicher benannt statt auf „Meshtastic abcd“ zurückzufallen
  * **Erweiterte Filter** – nach „zuletzt gesehen" (5 Min bis 60 Tage), **MQTT ausblenden** (blendet Nodes aus, die in den letzten 48 h *nur* über MQTT kamen – ein Node mit Funkkontakt in dieser Zeit bleibt, auch wenn seine SNR-Spalte gerade „x / MQTT“ zeigt), nur Favoriten, **nur Direktverbindungen** (direkter Funkkontakt in den letzten 48 h, siehe oben), **Ignorierte anzeigen** (🚫-Nodes sind sonst ausgeblendet), SNR-Einfärbung an/aus (Kachel-/Avatarfarbe nur bei direktem Funkkontakt in den letzten 48 h); Sortier-Dropdown im Kachelmodus
  * **Ignorieren und Löschen** (Rechtsklick in Liste und Kachel, nicht für den eigenen Node) – „🚫 Node ignorieren“ setzt wie die Android-App das Ignoriert-Flag am Gerät: die Firmware verwirft dann alle Pakete des Nodes schon im Router (keine Nachrichten, keine Updates, an keine verbundene App), der Node bleibt mit 🚫 in der Node-DB und verschwindet aus der Liste, bis „Ignorierte anzeigen“ gesetzt ist; „Nicht mehr ignorieren“ hebt das auf. „🗑 Aus Node-DB löschen“ entfernt den Node aus der Node-DB des Geräts (`remove_by_nodenum`) und aus Liste, Karte und dem lokalen Namensspeicher – Telemetrie-Verlauf und Nachrichten bleiben, und der Node kommt wieder, sobald er das nächste Mal gehört wird
  * **Sortierung folgt der Anzeige** – SNR/RSSI sortieren nach dem, was die Spalte zeigt: erst direkte Links nach Wert, dann Relays nach Hop-Zahl (weniger Hops = besser), dann MQTT, dann unbekannt. Bei aktiver Spaltensortierung bleiben nur der eigene Node und angepinnte Nodes oben. Die Kopfzeile der sortierten Spalte zeigt die Richtung: **▲** aufsteigend, **▼** absteigend
* **Informationen anfordern** – Rechtsklick-Untermenü (Liste, Kachel, Karte) fordert wie die Android-App gezielt Daten von einem Node an: Benutzer-Info, Position, Geräte-/Umwelt-/Luftqualität-/Strom-/Host-Metriken, Signalqualität/Mesh-Statistik, PAX-Zähler, **Nachbarinfo** (die Nachbartabelle des Nodes – wen er direkt per Funk hört, mit SNR; antwortet nur mit laufendem Nachbarinfo-Modul und höchstens alle 3 Minuten, die Antwort landet unter Rechtsklick → Nachbarn und in den HF-Links der Karte)
  * **Auf welchem Kanal?** Der Client sendet die Anfrage auf dem Kanal, auf dem er den Node zuletzt gehört hat, sonst auf dem primären. **„📥 Anfordern über Kanal“** direkt darunter schickt dieselben Anfragen über einen Kanal deiner Wahl: erst den Kanal wählen, dann die Art der Information. Zur Auswahl stehen alle eingerichteten Kanäle des verbundenen Nodes, also bis zu acht (0 bis 7). Es antwortet nur, wer diesen Kanal auch hat. Bei einer Positionsanfrage gilt die Positionsgenauigkeit, die der Node für diesen Kanal eingestellt hat. Benutzer-Info und Position gehen immer mit dem Kanalschlüssel auf die Reise; Telemetrie-Anfragen an einen Node mit bekanntem Schlüssel verschlüsselt aktuelle Firmware ohnehin direkt für den Empfänger

<img alt="Meshhessen Client – Informationen über einen gewählten Kanal anfordern: Kanal, dann Art der Anfrage; Sortierpfeil in der Kopfzeile der Node-Liste" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/request-over-channel.png" />

* **Node-Info-Fenster** – Rechtsklick auf einen Node (Liste, Kachel, Karte oder Nachricht) → „ℹ️ Node Info“: Hardware-Modell, Rolle, PKI-Status, Akku, Signal, Zuerst/Zuletzt gesehen und Position. Unter der Position stehen **Entfernung** und **Richtung** vom eigenen Standort zum Node, zum Beispiel „12,4 km“ und „47° NO“; fehlt eine der beiden Positionen, steht das dort. **„Position anfordern“** fragt den Node nach seiner aktuellen Position, die Anzeige aktualisiert sich, sobald die Antwort kommt. Welcher Standort als eigener gilt, legt die Einstellung unter [Karte](karte.md#auf-der-karte) fest. Die Firmware-Version des eigenen Geräts steht unter Einstellungen → Geräteinfo; die eines entfernten Nodes zeigt das Fernverwaltungs-Fenster:

<img alt="Meshhessen Client – Node-Info-Fenster mit Rolle, Akku, Signal, Zuerst/Zuletzt gesehen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-info-window.png" />

Mit Entfernung, Richtung und „Position anfordern“ (dunkles Design):
<img alt="Meshhessen Client – Node-Info-Fenster mit Koordinaten, Entfernung, Richtung und Knopf „Position anfordern“" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-info-window-distance.png" />

* **Node-Status (💬)** – Nodes mit Firmware ≥ 2.7.20 können einen Freitext-Status funken („Im Urlaub bis 20.11.", „Solar, Akku schwach"). Empfangene Statuses erscheinen in der Node-Liste (💬-Symbol mit Tooltip), in der Kachelansicht als eigene Zeile und als Banner im Node-Info-Fenster; der letzte Status je Node überlebt Client-Neustarts. **Eigenen Status setzen:** Status-Button in der Kopfzeile (neben dem Funk-Echo-Radar) → Text eingeben (max. 79 Byte, Umlaute zählen doppelt) → OK. Das Gerät übernimmt ohne Neustart und funkt den Status bei Änderung sowie ca. alle 12 Stunden; leeres Feld löscht ihn
* **PKI-Schlüssel-Indikator** – 🔑-Spalte zeigt, ob der Public Key des Nodes bekannt ist; **🔐** statt 🔑 heißt: Der Schlüssel wurde von Hand geprüft (siehe [Schlüssel prüfen](#schlussel-prufen)); **🔏** daneben heißt: der Node signiert seine Pakete (Firmware 2.8, Signatur-Richtlinie „Ausgewogen“ oder „Strikt“ auf seiner Seite) – vom Gerät gemeldet oder an einem geprüft signierten Paket erkannt
* **Node-Farben** – Nodes individuell einfärben (Karte + Listen)
* **Node-Notizen** – Freitext-Notizen pro Node
* **Nodes anpinnen** – Nodes in der Liste oben fixieren (unabhängig von Sortierung)
* **Favoriten** – Nodes als Favoriten markieren (★-Symbol, Rechtsklick-Menü); wird mit dem Gerät synchronisiert (`set_favorite_node` / `remove_favorite_node`); in der Standardreihenfolge erscheinen Favoriten oben in der Liste, bei aktiver Spaltensortierung sortieren sie mit

Node-Übersicht als Tabelle – mit Avatar, Signal-LEDs, Filtern und Sortierung:
<img alt="Meshhessen Client – Node-Übersicht als Tabelle mit Avatar, SNR, RSSI, Batterie und Signal-LEDs" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/nodelist_new.png" />

Nach SNR absteigend sortiert, die Kopfzeile zeigt **▼**:
<img alt="Meshhessen Client – Node-Liste nach SNR sortiert, Sortierpfeil in der Spaltenüberschrift" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/nodelist-sorted.png" />

Node-Übersicht als Kachelansicht (Fancy View) – mit Telemetrie, Strom und Signalqualität pro Kachel:
<img alt="Meshhessen Client – Node-Kachelansicht (Fancy View) mit Telemetrie, Batterie und Signalqualität pro Node" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/nodelist_new_tiles.png" />

## Fernverwaltung (Remote Admin)

Vollständige Remote-Admin-Oberfläche für Favoriten-Nodes — funktioniert auch über Relay- und MQTT-Strecken:

<img alt="Meshhessen Client – Remote Administration eines Meshtastic-Nodes: LoRa-Konfiguration über Funk" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-admin.png" />

### So administrierst du einen entfernten Node (Schritt für Schritt)

1. **Voraussetzungen:** Dein Public Key muss auf dem Ziel-Node als Admin-Schlüssel eingetragen sein (Security-Tab des Ziel-Nodes, Admin-Schlüssel 1–3) — oder du nutzt einen gemeinsamen Admin-Channel. Außerdem muss der Ziel-Node den Public Key deines Nodes kennen (PKI).
2. Ziel-Node als **Favorit** markieren (★ im Rechtsklick-Menü) — der Auswahl-Dialog der Fernverwaltung listet nur Favoriten
3. **„🛠️ Fernverwaltung"** öffnen (Rechtsklick in der Kachelansicht oder Einstellungen → Fernverwaltung) und im Dialog den Favoriten wählen — der Client handelt einen Session-Schlüssel aus und lädt die Konfiguration (wahlweise alles sofort oder pro Tab beim Öffnen). Nach dem ersten gültigen Zugriff markiert der Ziel-Node deinen Admin-Node übrigens automatisch als Favorit, damit dein Schlüssel dort nicht aus der Node-Datenbank verdrängt wird
4. Einstellungen ändern → **„Speichern"** schreibt nur die Abschnitte zurück, die sich von dem unterscheiden, was gelesen wurde, und jeden davon vollständig. Ohne Änderung wird nichts gesendet. Ein einzelner Abschnitt geht allein hinaus, und ob der Ziel-Node neu startet, hängt vom Abschnitt ab. Mehrere Abschnitte gehen zusammen hinaus, danach startet der Node immer neu. Der Client wartet auf die Antwort des Nodes zu **jeder** Änderung und meldet am Ende eines von dreien: *alle bestätigt*, *Teile abgelehnt* (mit Grund je Abschnitt, z. B. „Dein Schlüssel ist am Ziel-Node nicht als Admin-Schlüssel hinterlegt“) oder *Teile unbeantwortet* (Pakete oder Antworten gingen verloren – Werte neu laden und prüfen). Lehnt der Node schon den Beginn ab, wird nichts Weiteres gesendet; ein abgelaufener Sitzungsschlüssel (nach 300 Sekunden) wird einmal erneuert. Firmware ab 2.8.3 beantwortet eine abgelehnte Änderung mit einer Ablehnung samt Grund – ältere Firmware bestätigte sie wie eine angenommene; bei solchen Zielen weist der Client darauf hin, dass „bestätigt“ dort nur „angekommen“ heißt
5. **Typische Fehler:** Timeout ohne Antwort → Admin-Schlüssel fehlt auf dem Ziel oder der Node ist gerade nicht erreichbar (Traceroute testen); PKI-Fehler → Public Key des Ziels fehlt lokal (Node einmal direkt empfangen oder per „📥 Informationen anfordern → Benutzer-Info" den Key ziehen). Ablehnungen meldet der Client mit konkretem Grund statt still zu scheitern – auch bei Neustart, Herunterfahren, Node-DB-Reset und Favoriten.
6. Über mehrere Hops dauert jede Antwort einige Sekunden — der **Timeout** ist einstellbar (Standard 30 s; im Fenster live 5–300 s), einzelne Tabs lassen sich per „↻ Tab neu laden" wiederholen

Auch **Favoriten auf dem entfernten Gerät** lassen sich remote setzen/entfernen:
<img alt="Meshhessen Client – Favoriten-Node remote auf dem entfernten Meshtastic-Gerät setzen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-admin-set-favorite-node.png" />

Features im Überblick:

* Die wichtigsten Abschnitte als Reiter: Besitzer, Gerät, Position, LoRa, Bluetooth, Netzwerk, Anzeige, Kanäle, **Sicherheit**, Steuerung
* **Sicherheits-Reiter:** Public Key (read-only, Base64), Admin-Schlüssel 1–3 (Base64), Flags (Admin Channel, Managed Mode, Serial, Debug Log), Paket-Signatur-Richtlinie (Firmware 2.8: Kompatibel / Ausgewogen / Strikt)
* **Favoriten remote verwalten:** Knoten auf dem Remote-Gerät als Favorit setzen oder entfernen
* Session-Schlüssel-Handshake, konfigurierbarer Timeout, per-Channel Retry + Neu-laden
* **Lazy Loading:** Beim Öffnen wählen, ob alles sofort oder seitenweise geladen wird; „↻ Tab neu laden"-Button für gezielten Reload einzelner Reiter

### Alle Einstellungen und Module eines entfernten Nodes

**„Alle Einstellungen und Module…“** in der Fernverwaltung öffnet dasselbe Fenster wie für den eigenen Node, mit Energie, allen Modulen, Klingelton, vordefinierten Nachrichten und den MQTT-Schaltern der Kanäle.

<img alt="Meshhessen Client – Fernverwaltung eines Nodes mit dem Knopf Alle Einstellungen und Module und dem Hinweis, was dieses Fenster zeigt" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-admin-all-settings.png" />

Titel und eine farbige Zeile nennen den Node und sagen, dass es nicht der eigene ist. Beim Öffnen wird nichts gesendet.

<img alt="Meshhessen Client – Node-Konfiguration für einen entfernten Node: farbige Zeile mit Name, Kennung und Firmware, darunter der Hinweis, dass die Seite noch nicht gelesen ist, mit dem Knopf Jetzt lesen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-node-settings.png" />

* **Seitenweise lesen:** Eine Seite wird gelesen, wenn man sie in der Liste anklickt, die zuerst gezeigte über „Jetzt lesen“. Über jeder Seite steht ihr Zustand: nicht gelesen, wird gelesen, gelesen, oder nicht lesbar mit Grund und „Erneut versuchen“. „Alle Seiten lesen“ holt alles auf einmal, das sind rund 35 Anfragen über das Mesh.
* **Nicht gelesene Seiten** sind gesperrt und werden nie gespeichert. So landen keine Vorgabewerte auf dem Node.
* **Speichern** nennt vorher die Abschnitte. Wird einer abgelehnt oder bleibt ohne Antwort, sendet der Client die übrigen nicht mehr, schließt aber ab. Die Meldung sagt, was bestätigt wurde.
* **Danach neu lesen:** Geschriebene Seiten müssen neu gelesen werden, bevor man sie weiter bearbeitet, weil die Firmware Werte anpasst. Das gilt auch für Seiten, die die Firmware mitändert, etwa nach einem Rollenwechsel, und für das jeweils andere der beiden Fenster.

<img alt="Meshhessen Client – Node-Konfiguration für einen entfernten Node nach dem Speichern: Statuszeile Vom Node bestätigt und der Hinweis, die geschriebene Seite neu zu lesen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/remote-node-settings-written.png" />

Was beim entfernten Node anders ist:

* Der **private Schlüssel** wird nie übertragen und lässt sich nicht ändern.
* **WLAN- und MQTT-Passwort** erscheinen als „sekrit“. Stehen lassen heißt unverändert.
* Bei **Kanälen** lassen sich nur MQTT-Uplink, MQTT-Downlink und Positionsgenauigkeit ändern. Name und Schlüssel bleiben, sonst wäre der Node nicht mehr erreichbar.
* **Neustart, Ausschalten und Zurücksetzen** stehen im Reiter „Steuerung“ der Fernverwaltung. Ausschalten gibt es nur bei Geräten, die das melden, und der Node muss danach vor Ort eingeschaltet werden. Nach einer Werksrücksetzung sendet der Node nicht mehr und muss vor Ort neu eingerichtet werden.
* **Aussperren:** Lizenzierter Betrieb und das Entfernen des eigenen Admin-Schlüssels beenden die Fernverwaltung von diesem Client aus. Der Client fragt nach und speichert so etwas nur allein.

Was die Fernverwaltung im Hintergrund absichert:

* **Antworten gehören zu ihrer Anfrage.** Eine verspätete Antwort landet nicht mehr im nächsten Reiter oder beim falschen Kanal.
* **Sitzungsschlüssel:** Der Node nimmt Änderungen nur mit einem frischen Sitzungsschlüssel an. Der Client holt vor jedem Schreiben selbst einen neuen, wenn der vorhandene älter als zwei Minuten ist oder der Node inzwischen neu gestartet haben kann.
* **Verbindung des Clients:** Verliert der Client seinen eigenen Node, sind beide Fenster gesperrt. Nach dem Wiederverbinden müssen die Abschnitte neu gelesen werden, gesendet wird nichts von selbst.

## Node-Konfiguration (lokal)

Vollständige Gerätekonfiguration direkt aus dem Client, alle Module auf einer Seite:

* **Gerät & LoRa:** Region, Modem-Preset, TX-Power, Hop-Limit, Geräterolle, Rebroadcast-Modus. Das **Hop-Limit** gilt auch für alles, was der Client sendet: Nachrichten, Reaktionen, Traceroutes, Abfragen, Wegpunkte und Fernverwaltung. Steht dort 0, nimmt der Client 3. Bisher sendete er fest mit 7
* **Uhrzeit:** Der Client stellt die Uhr des Nodes über einen eigenen Befehl. Die Position des Nodes bleibt dabei unverändert, und es funktioniert auch bei fester Position. Bei Firmware vor 2.5 bleibt es beim alten Weg
* **Position:** GPS-Modus, Smart-Broadcast, feste Position mit Koordinaten-Eingabe; „Von Karte wählen" öffnet ein eigenes Kartenfenster (honoriert Offline-/Online-Einstellungen); „Eigener Kartenpin" übernimmt die per Rechtsklick gesetzte Position
* **Netzwerk:** WLAN SSID/PSK, DHCP/statische IP, Ethernet, NTP-Server, Syslog
* **Display:** Screen-Timeout, Carousel, Kompass, 12h-Uhr, metrisch/imperial, Display-Modus, OLED-Typ
* **MQTT:** Server, Zugangsdaten, TLS, JSON-Modus, Root-Topic, Proxy to Client mit eigenem Proxy im Client, **Verbindungstest**, Kartenreporting mit **Einwilligung**, Genauigkeit und Meldeintervall (beides siehe unten)
* **Telemetrie:** Geräte-, Umgebungs-, Luftqualitäts- und Energiemetrik-Intervalle, dazu je ein Schalter „ins Mesh senden“ (siehe unten)
* **Neu in dieser Fassung:** Bandbreite, Spreading Factor und Coding Rate, wenn kein Preset verwendet wird; feste IPv4-Adresse; Inhalt der Positionsmeldung; Summer-Modus; Server-Schalter für Store & Forward; Nachbarliste über LoRa; alle Ausgänge der externen Benachrichtigung mit Klingelton; vordefinierte Nachrichten und Drehgeber-Pins; Traffic Management (Firmware 2.8). Module, die in der Firmware des Geräts fehlen, sind ausgegraut. Veraltete Einträge sind als veraltet gekennzeichnet
* **Bluetooth:** Aktivieren, Pairing-Modus, fixer PIN; **BT-PIN ändern** direkt aus dem Client
* **Security:** Public Key anzeigen (read-only), Private Key anzeigen und ändern (siehe unten), Admin-Schlüssel, Managed Mode, Paket-Signatur-Richtlinie (Firmware 2.8). Sie steuert, ob das Gerät **signiert** und was es **annimmt**: *Kompatibel* (Standard) signiert nie und nimmt Unsigniertes an; *Ausgewogen* signiert Broadcasts, Node-Info und Position, nimmt Unsigniertes weiter an, übernimmt aber von einem Node, der schon signiert hat, keine unsignierte Namens- oder Rollenänderung; *Strikt* signiert und verwirft Unsigniertes – ausgenommen PKI-Direktnachrichten, AEAD-Kanäle, Bestätigungen, Traceroutes und die Schlüsselprüfung („Strikt" ignoriert damit Pakete älterer Nodes!). Die Signatur selbst hat 64 Byte, im Paket kostet sie mit ihrem Feldkopf 66 Byte; eine dafür zu lange Nachricht (Text über 166 Bytes) geht unsigniert raus. Empfehlung: Kompatibel, solange Relais mit Firmware vor 2.8 im Netz sind – die entfernen Signaturen beim Weiterleiten
* **Kanäle:** Alle 8 Kanäle – Rolle, Name, Uplink, Downlink, Positions-Genauigkeit (Bits 10–19, ~23 km bis ~45 m). Kanäle mit aktivierter AEAD-Verschlüsselung (Firmware 2.8, experimentell) zeigt die Kanalliste mit 🛡-Symbol
* **Weitere Module (volle Android-Parität):** Nachbar-Info, Store & Forward, Externe Benachrichtigung, Canned Messages, Range Test, Serial (alle Modi inkl. WS85, VE.Direct, MODBUS), Audio (Codec2-Sprachfunk), Remote Hardware, Ambient Lighting, Detection Sensor, Paxcounter, TAK/ATAK (FW 2.8) und **Mesh Beacon** (FW 2.8: Beacons empfangen/senden, Nachricht, Kanal-/Preset-Angebot — Achtung: Broadcast auf einem fremden Preset schaltet das Funkmodul um, währenddessen kein Empfang auf dem primären Preset; für Router ungeeignet). Mesh Beacon gibt es auch als eigenen Reiter in der Fernverwaltung

### Speichern schreibt, was geändert wurde

Der Client vergleicht jede Seite mit dem, was der Node gemeldet hat, und schreibt nur geänderte Seiten, jede vollständig. Vor dem Speichern nennt er die Seiten. Ohne Änderung passiert nichts, und der Node startet nicht neu.

<img alt="Meshhessen Client – Meldung nach Speichern ohne Änderung: Es wurde nichts geändert, der Node bleibt wie er ist und startet nicht neu" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-nothing-changed.png" />

Ein Rollenwechsel überschreibt damit nicht mehr die Werte, die die Firmware für die neue Rolle selbst setzt. Die feste Position geht immer zusammen mit der Positionsseite hinaus, so wie es die Meshtastic-App macht.

Bricht das Speichern mittendrin ab, schließt der Client den Vorgang am Node ab und nennt die geschriebenen Seiten. Danach die Konfiguration neu lesen und prüfen.

### Eingaben werden geprüft

Zahlen, Zeiten und Texte werden geprüft, bevor etwas gesendet wird. Die Meldung nennt das Feld und den erlaubten Bereich, und die Seite wird angezeigt. Bisher wurde eine unlesbare Eingabe als 0 gespeichert.

* **Zeiten:** 90, 90s, 15m, 1h30m, 1,5h, 2d oder „nie“. Alles andere wird abgelehnt.
* **Dezimalzahlen** wie Override-Frequenz, ADC-Faktor und Koordinaten gehen mit Komma und mit Punkt.
* **Texte** haben Grenzen in Bytes, etwa MQTT-Server, Benutzer, Passwort und Root-Topic. Ein zu langer Text ließ den Node die ganze Seite ohne Meldung verwerfen.
* **Admin-Schlüssel** gehen als Base64 oder Hex. Ein Tippfehler hält das Speichern an und löscht den Schlüssel nicht mehr.
* **WLAN-Passwort:** Das Feld enthält das gespeicherte Passwort. Unverändert lassen ändert nichts, leeren löscht es.

### Gerät: Neustart, Ausschalten, Werkseinstellungen

Der Knopf **„Gerät …“** unten im Fenster bietet vier Aktionen, jede mit Rückfrage:

<img alt="Meshhessen Client – Node-Konfiguration, Menü Gerät: Neustart, Ausschalten, Werkseinstellungen der Konfiguration und des ganzen Geräts" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-device-menu.png" />

* **Neustart:** Die Verbindung bricht ab und wird danach neu aufgebaut.
* **Ausschalten:** nur bei Geräten, die sich von Hand wieder einschalten lassen.
* **Werkseinstellungen (Konfiguration):** setzt die Einstellungen zurück. Das Schlüsselpaar bleibt.
* **Werkseinstellungen (ganzes Gerät):** löscht alles, auch die Schlüssel. Ab Firmware 2.8.3 hat der Node danach eine neue Node-Nummer. Der Client fragt zweimal und empfiehlt vorher ein [Backup](#konfiguration-sichern-wiederherstellen).

### Telemetrie ab Firmware 2.8

Firmware 2.8 hat beim Update alle Telemetrie-Sendungen ins Mesh einmal abgeschaltet. Ein Intervall allein sendet seitdem nichts. Für Gerätewerte, Umwelt, Luftqualität und Energie gibt es je einen Schalter „ins Mesh senden“. Ohne ihn gehen die Werte nur an den verbundenen Client.

<img alt="Meshhessen Client – Node-Konfiguration, Seite Telemetrie: Hinweis zu Firmware 2.8 und die Schalter Gerätewerte ins Mesh senden und Umwelt messen und ins Mesh senden mit ihren Intervallen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-telemetry-switches.png" />

Im Intervallfeld ist 0 der Standard der Firmware, nicht „aus“. Auf einem Standardkanal hebt die Firmware kurze Intervalle an.

### Rückfragen bei riskanten Einstellungen

* **Lizenzierter Betrieb:** Die Firmware entfernt den Schlüssel jedes Kanals, schaltet den Admin-Kanal und verschlüsselte Direktnachrichten ab und stellt die Weiterleitung auf LOCAL_ONLY. Das Abwählen bringt nichts davon zurück. Am eigenen Node erscheint ein Feld für das Rufzeichen mit höchstens 7 Zeichen, der Node heißt danach „RUFZEICHEN//Name“.
* **Managed Mode:** sperrt alle lokalen Einstellungen. Ohne eingetragenen Admin-Schlüssel lehnt der Client ihn ab, sonst käme man nicht mehr an das Gerät.
* **Router-Rollen:** fragen nach, wie in der Meshtastic-App.
* **LoRa ohne Preset:** Bandbreite, Spreading Factor und Coding Rate müssen zum Mesh passen. Bleibt einer 0, wird nicht gespeichert. Presets, die die Region nicht erlaubt, sind markiert und werden abgelehnt, weil die Firmware sie stillschweigend ersetzen würde. Dasselbe gilt für einen Frequenz-Slot, den es in der Region nicht gibt.

### Nach dem Neustart weiterarbeiten

Nach dem Speichern startet der Node neu, und der Client verbindet sich wieder. Das offene Fenster arbeitet mit der neuen Verbindung weiter und bietet „Neu lesen“ an. Hat es ungespeicherte Änderungen, fragt es vorher. Ohne Verbindung sind Speichern und die Geräteaktionen gesperrt, die Eingaben bleiben stehen.

Die Seite „LoRa“ der Node-Konfiguration:
<img alt="Meshhessen Client – Node-Konfiguration, Seite LoRa: Region, Modem-Preset, Hop-Limit, Senden aktiv und Sendeleistung" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-lora.png" />

!!! note "Namenslängen sind Byte-Grenzen"
    Das Funkprotokoll begrenzt Namen in **Bytes**, nicht Zeichen — Umlaute und Sonderzeichen zählen doppelt. Kanalnamen: max. 11 Byte. Node-Langname: max. 24 Byte ab Firmware 2.8 (ältere Firmware: 39), Kurzname: 4 Byte. Der Client prüft das beim Speichern und warnt, bevor das Gerät einen zu langen Namen still verwerfen würde.

### MQTT-Verbindung testen

Auf der Seite „MQTT“ zeigt **„Verbindung testen“** in wenigen Sekunden, woran eine MQTT-Verbindung hängt. Der Test nimmt die Werte aus dem Formular, auch ungespeicherte. Er veröffentlicht nichts und sendet nichts ins Mesh.

* **Der Broker von diesem PC aus:** Name auflösen, Port öffnen, TLS, Anmeldung. Jeder Schritt, der scheitert, wird benannt: Hostname nicht gefunden, Port antwortet nicht, TLS-Handshake fehlgeschlagen, Benutzername oder Passwort falsch. Bei Erfolg fragt der Test zusätzlich ein Abo auf `<Root-Topic>/#` an. Lehnt der Broker das ab, fehlt dem Benutzer das Leserecht auf dieses Topic.
* **Mit „Proxy to Client“** ist das der Weg, den die Daten nehmen, denn der Client hält die Verbindung zum Broker. Der Test zeigt dazu, ob der Proxy des Clients gerade verbunden ist.
* **Ohne Proxy** verbindet sich der Node selbst über WLAN oder Ethernet. Der Test von diesem PC aus zeigt dann nur, dass Broker und Zugangsdaten stimmen. Deshalb fragt der Client den Node nach seinem eigenen Stand: WLAN verbunden, Adresse, Signalstärke und ob seine MQTT-Verbindung steht. Diese Angaben gelten für die gespeicherte Konfiguration.
* **Die Verbindung steht, aber es kommt nichts an:** Der Test weist darauf hin, wenn MQTT nicht aktiviert ist oder kein Kanal Uplink oder Downlink hat.

<img alt="Meshhessen Client – Node-Konfiguration, Seite MQTT: Ergebnis des Verbindungstests mit Broker, Abo und dem Stand des Nodes, darunter das Kartenreporting mit Einwilligung, Genauigkeit und Meldeintervall" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/node-config-mqtt-test.png" />

### Kartenreporting braucht zwei Haken

Seit Firmware 2.6.8 sendet ein Node seine Kartenmeldung erst, wenn zwei Schalter gesetzt sind: „Kartenreporting“ und die **Einwilligung**, dass er seinen ungefähren Standort unverschlüsselt veröffentlicht. Die Meshtastic-Apps fragen diese Einwilligung in einem eigenen Schritt ab. Der Client setzte bis Version 1.7.4.5 nur den ersten Schalter. Ein hier eingerichteter Node erschien deshalb auf keiner Karte, obwohl das Kartenreporting angehakt war.

* Die Einwilligung steht direkt unter „Kartenreporting“, mit dem Hinweis, welche Daten der Node veröffentlicht: Node-ID, Namen, ungefährer Standort, Hardware, Rolle, Firmware-Version, Region, Modem-Preset und Name des Primärkanals.
* Ist das Kartenreporting angehakt und die Einwilligung nicht, speichert der Client nichts und sagt warum.
* **Genauigkeit:** vier Stufen von ~5.7km bis ~720m. Die Firmware nimmt nur diese an und ersetzt jeden anderen Wert stillschweigend durch ~1.4km.
* **Meldeintervall:** eine Stunde bis drei Tage. Öfter als einmal pro Stunde lässt die Firmware nicht zu.
* Der Node braucht außerdem eine Position und eine Verbindung zum Broker, selbst oder über den Proxy.

### Privaten Schlüssel ändern

Auf der Seite „Security“ lässt sich ein anderer privater Schlüssel eintragen: als Base64, so wie das Feld ihn anzeigt, oder als 64 Hex-Ziffern. Vor dem Speichern fragt der Client nach und zeigt den öffentlichen Schlüssel, der zum neuen privaten gehört.

* Ein neuer Schlüssel ist eine **neue Identität**. Andere Nodes müssen den neuen öffentlichen Schlüssel erst lernen, bis dahin schlagen Direktnachrichten an den Node fehl. Wo der Node als Admin eingetragen ist, muss der neue öffentliche Schlüssel eingetragen werden.
* **Ab Firmware 2.8.3 hängt die Node-Nummer am Schlüssel.** Der Node meldet sich nach dem Neustart unter einer neuen Nummer, die der Client vorher anzeigt. Eine feste Position geht dabei verloren und muss neu gesetzt werden.
* Text, der kein Schlüssel ist, lehnt der Client ab und speichert nichts.
* Der Node speichert den Schlüssel in der Form, in der das Verfahren ihn verwendet. Beim Zurücklesen können deshalb bis zu zwei Bytes anders aussehen als eingetippt. Es ist derselbe Schlüssel.

<img alt="Meshhessen Client – Rückfrage vor dem Ändern des privaten Schlüssels: neuer öffentlicher Schlüssel, Folgen für andere Nodes und die neue Node-Nummer ab Firmware 2.8.3" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/private-key-change.png" />

## Konfiguration sichern & wiederherstellen

Im **Tools-Tab** unter „💾 Konfiguration sichern & wiederherstellen":

* **Backup erstellen** schreibt die komplette Konfiguration des verbundenen Nodes als JSON-Datei (Vorschlag: `firmware\backups\node-<ID>-<Datum>.json`): Owner (Lang-/Kurzname), alle Config-Abschnitte (Gerät, Position, Energie, Netzwerk, Display, LoRa, Bluetooth, Sicherheit), alle Modul-Konfigurationen und alle 8 Kanäle **inklusive Schlüssel**, dazu die Koordinaten einer festen Position, den Klingelton und die Textbausteine. Die Datei enthält damit auch WLAN-Zugangsdaten und den privaten Schlüssel des Nodes – vertraulich behandeln. Der Firmware-Assistent legt dasselbe Backup optional vor jedem Update an.
* **Backup wiederherstellen** liest eine solche Datei ein, zeigt vorher eine Zusammenfassung (Quell-Node, Firmware-Versionen, enthaltene Abschnitte) und schreibt nach Bestätigung alles in einer Transaktion zurück – das Gerät startet danach einmal neu.

### Backup auf ein anderes Gerät übertragen

Stammt das Backup von einem anderen Node, fragt der Client, was übertragen werden soll:

| Auswahl | Was geschrieben wird | Wofür |
|---|---|---|
| **Ja: vollständig** | alles, auch privater Schlüssel und Admin-Schlüssel | Ersatzgerät für einen ausgefallenen Node |
| **Nein: nur Einstellungen** | Owner, LoRa, Kanäle, Module, feste Position | weiterer Node mit derselben Konfiguration |

* Mit dem Schlüssel übernimmt das Gerät die **Identität** des ursprünglichen Nodes. Andere Nodes erkennen es am Schlüssel wieder: Direktnachrichten und Admin-Rechte funktionieren weiter, ohne dass irgendwo ein Schlüssel neu eingetragen werden muss.
* **Ab Firmware 2.8.3 übernimmt es auch die Node-Nummer**, weil sie aus dem Schlüssel abgeleitet wird. Ältere Firmware behält die Nummer des Geräts. Der Client sagt vorher, unter welcher Nummer sich das Gerät danach meldet.
* Der ursprüngliche Node darf danach nicht mehr mit diesem Schlüssel ins Netz. Zwei Nodes mit derselben Identität stören sich gegenseitig.
* Wechselt die Node-Nummer, verwirft die Firmware beim Neustart die feste Position. Der Client schreibt sie deshalb nach, sobald das Gerät wieder verbunden ist. Lass ihn so lange offen.
* Nicht im Backup stehen die Node-Liste des Geräts mit ihren Favoriten, die Nachrichten, die Einstellungen der Geräteoberfläche und Dateien auf dem Gerät.

<img alt="Meshhessen Client – Rückfrage beim Wiederherstellen eines Backups von einem anderen Node: Inhalt der Datei, Hinweis auf die Übernahme der Identität und die Auswahl zwischen vollständiger Wiederherstellung und nur den Einstellungen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/config-restore-full.png" />

## Schlüssel prüfen

Ein Public Key sagt nur, dass *jemand* ihn besitzt. Ob er der Person gehört, mit der du schreiben willst, zeigt erst der Vergleich über einen zweiten Weg. Die Firmware hat dafür eine eigene Prüfung, die der Client führt. Beide Seiten müssen dabei sein und sich außerhalb des Meshs verständigen können, zum Beispiel persönlich oder am Telefon.

**Ablauf, wenn du die Prüfung startest:**

1. Rechtsklick auf den Node → **„🔐 Schlüssel prüfen…“**. Dein Node schickt die Anfrage.
2. Der andere Node zeigt eine sechsstellige **Sicherheitsnummer** an (am Display oder in seinem Client). Lass sie dir nennen und tippe sie ein.
3. Beide Seiten sehen jetzt einen achtstelligen **Prüfcode**. Sind die Codes Zeichen für Zeichen gleich, bestätige mit **„Codes sind gleich“**. Groß- und Kleinschreibung zählt.

**Ablauf, wenn der andere startet:** Das Fenster öffnet sich von selbst und zeigt deine Sicherheitsnummer. Nenne sie der Person, vergleiche danach den Prüfcode und bestätige oder lehne ab. Kennst du die Person nicht, brich ab.

* Nach der Bestätigung trägt der Node **🔐** in der Node-Liste. Das Gerät speichert die Prüfung und verwirft sie, sobald sich der Schlüssel des Nodes ändert.
* Die Sicherheitsnummer gehört nicht ins Mesh. Wer sie mitliest, kann sich zwischen euch setzen.
* Das Gerät beendet eine Prüfung nach **60 Sekunden** ohne Fortschritt und nimmt von außen höchstens eine Anfrage pro Minute an. Schließen des Fensters bricht ab.
* Eine falsche Nummer verwirft das Gerät kommentarlos. Der Client meldet das nach wenigen Sekunden und lässt dich neu eingeben.
* Bei einer selbst gestarteten Prüfung berechnet der Client den Prüfcode aus den bekannten Schlüsseln, denn das Gerät liefert ihn in dieser Rolle nicht mit. So lässt sich auch ein Node ohne Display prüfen. Kannte dein Node den Schlüssel des anderen vorher nicht, steht der Code nur am Display deines Geräts.
* Im lizenzierten Betrieb (Amateurfunk) gibt es keine Schlüsselprüfung.
* **Beide Nodes brauchen dieselbe Firmware-Generation.** Mit Firmware 2.8.0 hat sich der Ablauf der Prüfung geändert. Zwei Nodes ab 2.8 können sich prüfen, zwei Nodes mit 2.7 ebenfalls. Bei einem gemischten Paar zeigt die angefragte Seite zwar eine Sicherheitsnummer, die anfragende Seite wird aber nie nach ihr gefragt, und die Prüfung läuft nach 60 Sekunden ab. Der Client nennt diese Ursache in seiner Meldung.

Die drei Schritte im Bild: Nummer eingeben, Nummer weitergeben, Prüfcode vergleichen. Aufgenommen zwischen zwei Heltec V3 mit Firmware 2.7.21; den Prüfcode der anfragenden Seite hat der Client berechnet, er stimmt mit dem des Geräts überein:
<img alt="Meshhessen Client – Schlüsselprüfung in drei Schritten: Sicherheitsnummer eingeben, Sicherheitsnummer anzeigen, Prüfcode vergleichen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/key-verification-steps.png" />

## Meldungen des verbundenen Geräts

Die Firmware meldet der App, wenn sie etwas ablehnt oder korrigiert: Duty-Cycle-Limit erreicht, Traceroute gebremst, Kanal ohne Verschlüsselung, doppelt vergebener Schlüssel, MQTT-Server nicht erreichbar, eine Einstellung zurückgesetzt. Der Client zeigt diese Meldungen als Hinweis **unter dem Verbindungsstatus** (gelb = Warnung, grün = Info, rot = Fehler; Klick schließt), in der Statuszeile und als Windows-Benachrichtigung, wenn das Fenster gerade nicht aktiv ist.

* **Firmware ab 2.8.3** kennzeichnet jede Meldung mit einem Typ – der Client zeigt sie dann in der Sprache der Oberfläche; der Wortlaut des Geräts steht kleiner darunter, wo er Konkretes nennt (welcher Kanal, wie viele Minuten, welcher Node)
* **Ältere Firmware:** der englische Text des Geräts unter der Überschrift „Meldung vom Gerät“
* Dieselbe Meldung wird frühestens nach 30 Sekunden erneut angezeigt
* Auf demselben Weg meldet der Client, wenn der Node eine **eigene Anfrage ablehnt** (Position, Telemetrie, Traceroute zu schnell hintereinander: `RATE_LIMIT_EXCEEDED`, Firmware ab 2.8.3) – und wenn ein Node [unter einer neuen Nummer](#knoten-ubersicht) wiedererkannt wurde

## Geräte-Display spiegeln und fernbedienen (Firmware 2.8.3)

Der Client zeigt das Display des verbundenen Nodes live in einem Fenster und bedient es auf Wunsch von dort aus. Das hilft bei Geräten, die verbaut oder schwer erreichbar montiert sind.

<img alt="Meshhessen Client – gespiegeltes E-Ink-Display eines RAK-Nodes mit der Nachrichtenliste, Fernbedienung eingeschaltet" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/screen_mirror_rak_eink.png" />

**Öffnen:** Knopf **🖥** in der Kopfzeile neben dem Dashboard-Knopf, oder im **Tools-Tab** der Abschnitt „📺 Geräte-Display spiegeln“. Beide erscheinen nur, wenn das verbundene Gerät ein Display meldet.

**Voraussetzungen:**

* **Firmware 2.8.3 oder neuer** auf dem verbundenen Node. Ältere Firmware meldet kein Display, der Knopf fehlt dann
* **Ein Display mit der klassischen Oberfläche:** Mono-OLED, E-Ink oder TFT. Bei Geräten mit der Touch-Oberfläche MUI (zum Beispiel T-Deck) ist die Spiegelung in den Standard-Builds der Firmware nicht eingeschaltet, dort fehlt der Knopf
* **Direkte Verbindung** zu genau diesem Node über USB, Bluetooth oder Netzwerk. Über das Mesh oder die Fernverwaltung geht es nicht
* **Das Gerät ist nicht gesperrt** und hat einen Spiegel-Platz frei. Eine Ablehnung steht im Fenster

Das Bild wird pixelgenau skaliert; liefert ein Mono-Display eine Palette mit, erscheinen seine Farb-Zonen. Die Spiegelung endet mit dem Schließen des Fensters. Geprüft ist sie an einem RAK-Node mit E-Ink-Display (250 × 122 Pixel).

* **🎮 Fernbedienung** (im Fenster einschalten, sonst bleibt es reine Ansicht): Pfeiltasten navigieren, **Enter** wählt aus, **Esc** geht zurück, getippter Text landet als Tastatureingabe auf dem Gerät (Rückschritt und Tab inklusive). Bei Touch-Geräten und der Farb-Oberfläche tippt ein **Klick** ins Bild an dieser Stelle, ein **Rechtsklick** steht für langes Drücken. Dieselben Befehle gibt es als Tasten ◀ ▲ ▼ ▶ OK Zurück. Tastenkombinationen mit Strg/Alt bleiben bei Windows
* **⟳ Bild anfordern** holt ein einzelnes Bild, auch wenn sich auf dem Display nichts ändert
* **Rückmeldung:** Das Gerät beantwortet die Spiegel-Anfrage. Lehnt es ab (gesperrtes Gerät, alle Spiegel-Plätze belegt) oder antwortet es gar nicht (Firmware vor 2.8.3), steht das im Fenster

Dieselbe Spiegelung auf der Seite „LoRa Info“ des Geräts:
<img alt="Meshhessen Client – gespiegeltes E-Ink-Display mit der Seite LoRa Info: Rolle, Region, Frequenz und Kanalauslastung" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/screen_mirror_rak_eink_2.png" />
