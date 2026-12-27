# 📡 Traceroute

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/traceroute/)

* **Traceroute starten** – direkt aus dem Node-Kontextmenü (Nodes-Liste, Karte, Nachrichtenliste)
* **„Nur HF"-Modus** – sendet die Anfrage mit gelöschtem OK-to-MQTT-Bit (vorverschlüsseltes Paket): MQTT-Gateways leiten sie nicht weiter, die Route läuft ausschließlich über Funk. Hinweis: Die *Antwort* kann trotzdem über MQTT zurückkommen — das bestimmt der Ziel-Node.
* **Kennzeichnung je Teilstrecke:** Ein fehlender Funk-Messwert ist kein Beweis für eine MQTT-Brücke. Der Client unterscheidet deshalb vier Fälle:
    * **Funk** – ein SNR liegt vor, die Teilstrecke wurde per Funk gemessen
    * **MQTT** (belegt) – die Firmware des eigenen Nodes meldet, dass die Antwort bei ihm über MQTT ankam (Transportweg des Pakets, ab Firmware 2.7.5). Das lässt sich nur für die letzte Teilstrecke des Rückwegs sagen. Das Kennzeichen „über MQTT gelaufen“ allein reicht dafür nicht: Es bleibt gesetzt, wenn die Antwort früher auf ihrem Weg über MQTT lief und beim eigenen Node per Funk ankam
    * **MQTT?** (vermutet) – im Ergebnis steht der SNR 0. So trägt sich eine Station ein, die das Paket ohne Funk erhalten hat, meist über MQTT. Ein echter Messwert von genau 0 dB sieht gleich aus
    * **SNR ?** (unbekannt) – die Firmware trägt für Stationen, die sich nicht selbst eingetragen haben, „kein Messwert“ ein. Ob Funk oder MQTT, lässt sich daraus nicht sagen
    * Das Kopf-Badge „via MQTT" bedeutet: Die Antwort ist irgendwo auf ihrem Weg über MQTT gelaufen. Der Tooltip sagt, ob sie beim eigenen Node per Funk oder über MQTT ankam
* **Eigenes Fenster** pro Ziel-Node mit:
  * Hop-Tabelle in zwei Abschnitten wie in der Android-App: **„→ Hinweg (Anfrage)“** (Ich → Relays → Ziel) und **„← Rückweg (Antwort)“** (Ziel → Relays → Ich); je Zeile Node-Name, Entfernung, SNR (in dB) und die Kennzeichnung der Teilstrecke. Der SNR einer Zeile ist der Wert, mit dem *dieser* Node den vorherigen Hop gehört hat – die letzte Zeile des Hinwegs ist also das Ziel, die letzte Zeile des Rückwegs unser eigenes Funkgerät. Dieser letzte Wert ist der SNR des letzten Weiterleiters, nicht der des Ziels: Nur bei einem direkten Weg ohne Relais ist es zugleich der SNR, den die Node-Liste für das Ziel zeigt. Kam die Antwort über Relais, zeigt die Node-Liste für das Ziel die Hop-Zahl und keinen SNR
  * **Reserve-Zeile** über der Tabelle: Median der Reserve über der Dekodiergrenze des Modem-Presets, die schwächste Teilstrecke mit ihrer Station, die Zahl der grenzwertigen Teilstrecken unter 5 dB und die Zahl der Teilstrecken ohne Messwert. Ein Weg ist so gut wie seine schwächste Teilstrecke, ein guter Median sagt darüber nichts
  * **Schwächste Teilstrecke markiert:** Ihr SNR steht fett mit einem ▼ davor. Jeder SNR ist nach seiner Reserve eingefärbt, der Tooltip nennt die Reserve in dB. Fehlen Messwerte, kann die wirklich schwächste Teilstrecke unter den unbekannten liegen; die Reserve-Zeile nennt deshalb deren Zahl
  * Live-Status (Warten / Empfangen)
  * **⛰ Höhenprofil pro Hop** – Rechtsklick auf eine Hop-Zeile zeigt das Geländeprofil der Teilstrecke (SRTM, Sichtlinie, Fresnel-Zone)
* **Erfolgsquote:** Der Client merkt sich jede Anfrage, die er stellt, und ob binnen drei Minuten eine Antwort kam. Der Tooltip der PS-LED nennt, wie viele beantwortet wurden; bei weniger als der Hälfte wird die LED mindestens gelb (siehe [Messwerte](messwerte.md#schwachste-strecke-und-erfolgsquote)). Keine Antwort heißt nicht, dass die Anfrage das Ziel nicht erreicht hat
* **Karte:** Route mit Linien plotten
  * Durchgezogene Linie wo Positionen bekannt, gestrichelte wo Positionen fehlen
  * Richtungspfeile auf Segmenten; vermutete MQTT-Teilstrecken als Blitz-Zickzack, Teilstrecken ohne Messwert als graue Linie
  * Klick auf Segment → SNR-Popup für diesen Hop
  * Fallback auf eingestellte Kartenposition wenn eigene GPS fehlt
* **Mehrere Traceroutes gleichzeitig** auf der Karte – jede bekommt eine eindeutige Farbe
* **Speichern & Laden** – Traceroutes werden automatisch in `traceroutes/` gespeichert (JSON)
  * Pfade unterschiedlicher Zeitpunkte vergleichen, mehrere Dateien gleichzeitig laden
  * Historische Traceroutes direkt aus der Datenbank laden
* **Zeitreihenfilter** – Traceroutes nach Zeitraum filtern (3d / 7d / 14d / 30d / 90d / Alle)
* **Deduplizierung** – nur neueste Traceroute pro Node-Paar anzeigen (optional)
* **Menü „📡 Traceroutes“ auf der Karte** – lädt aus Datenbank oder Datei und listet alle Traces auf der Karte mit Farbe und ✕-Button zum Entfernen; die Legende nennt dieselben Farben

## Screenshots

Traceroute-Fenster mit Hop-Tabelle, der Reserve-Zeile und der markierten schwächsten Teilstrecke (▼). Dazu die Kennzeichnung je Teilstrecke: „MQTT?“ für eine vermutete MQTT-Teilstrecke, „SNR ?“ für eine ohne Messwert und „MQTT“ für die belegte letzte Teilstrecke des Rückwegs. Die Stationen im Bild sind erfunden:
<img alt="Meshhessen Client – Traceroute mit Hop-Tabelle für Hin- und Rückweg, Reserve-Zeile, markierter schwächster Teilstrecke und den Kennzeichnungen MQTT?, SNR ? und MQTT je Teilstrecke" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/traceroute-true-mqtt-labeling.png" />

Ein direkter Funkweg im dunklen Design, Hin- und Rückweg mit SNR:
<img alt="Meshhessen Client – Traceroute-Fenster mit Hin- und Rückweg zwischen zwei direkt verbundenen Nodes und SNR je Richtung" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/traceroute-window.png" />

Traceroute-Pfad auf der Karte:
<img width="1278" height="889" alt="Meshhessen Client – Meshtastic Traceroute-Pfad auf Offline-Karte visualisiert" src="https://github.com/user-attachments/assets/800925ef-0d4e-41ad-a7f2-56cdd06da6b7" />
