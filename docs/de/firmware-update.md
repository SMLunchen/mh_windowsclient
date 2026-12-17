# ⬆️ Firmware-Update

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/firmware-update/)

Der Client aktualisiert die Firmware deines Nodes direkt – ohne Web-Flasher, ohne Kommandozeile – mit einem geführten Assistenten im **Tools-Tab** („⬆️ Firmware-Update starten …"). Er arbeitet wie die Meshtastic-Android-App: Firmware aus den offiziellen Releases, Gerätekatalog zur Prüfung, vier Übertragungswege. Es wird nichts an das Gerät gesendet, bevor die Prüfseite keinen roten Eintrag mehr zeigt.

!!! warning "Auf eigene Gefahr"
    Der Assistent prüft, was sich am PC prüfen lässt – Funkabbrüche, Stromausfall, ein ungeeigneter Bootloader oder Fehler in der Firmware selbst nicht. Schlägt ein Update fehl, muss das Gerät unter Umständen vor Ort neu gestartet oder per USB/Web-Flasher wiederhergestellt werden. Die Entwickler des Meshhessen Clients übernehmen dafür keine Haftung.

## Übertragungswege

| Weg | Geräte | Verbindung zum Client | Wie es funktioniert |
|---|---|---|---|
| **📶 WLAN-OTA** | ESP32 (Heltec V3/V4, T-Beam, T-Deck, Station G2 …) | beliebig; WLAN muss auf dem Node konfiguriert sein | Der Node startet in seinen OTA-Loader und nimmt die Firmware über TCP-Port 3232 entgegen. Die IP des Loaders wird per UDP-Beacon gefunden (PC im selben Netz). Der Loader prüft den SHA-256-Hash und aktiviert das Image nur bei Übereinstimmung. Die bisherige Firmware löscht er schon zu Beginn der Übertragung (siehe [Wiederherstellung](#wiederherstellung)). Schnellster Weg. |
| **🔵 Bluetooth-OTA** | ESP32 | Bluetooth; ab Firmware 2.8.3 auch USB oder Netzwerk | Gleicher Loader, aber über Bluetooth LE: ein Paket → eine Bestätigung. Dauert einige Minuten, braucht kein Netzwerk – ideal mit externem Stick und Richtantenne. |
| **🔵 Bluetooth-DFU** | nRF52 (RAK4631, T-Echo, Heltec T114, Nano G2 …) | Bluetooth | Nordic-DFU über den Adafruit-Bootloader. Der Client erkennt automatisch, ob der Bootloader **Legacy-DFU** (Standard bei RAK & Co.) oder **Secure-DFU** spricht, setzt bei Verbindungsabbruch fort bzw. wiederholt und räumt eine hängende DFU-Sitzung auf. Bei Abbruch bleibt das Gerät im Bootloader – nichts ist kaputt, einfach erneut starten. |
| **💾 USB-Laufwerk (UF2)** | nRF52, RP2040 | beliebig + USB-Kabel | Der Node startet als USB-Laufwerk (Bootloader); der Client kopiert die `.uf2` automatisch, der Bootloader prüft die Chip-Familie und startet neu. Der robusteste Weg: Das Gerät hängt am Kabel, und der Bootloader bleibt auch nach einem Abbruch erreichbar. |

**Nicht unterstützt:** ESP32 seriell flashen. Dafür WLAN auf dem Gerät aktivieren (dann WLAN-OTA) oder den offiziellen [Web-Flasher](https://flasher.meshtastic.org) nutzen – der Assistent verlinkt ihn. Ab Firmware 2.8.3 geht am USB-Kabel oder über das Netzwerk auch das Bluetooth-OTA: Das Gerät meldet seine Bluetooth-Adresse, der Assistent findet es damit nach dem Neustart in den Update-Modus. Der PC braucht dafür einen Bluetooth-LE-Adapter.

!!! note "Voraussetzung für ESP32-OTA"
    Das OTA-Loader-Protokoll (`ota_request`) gibt es ab Firmware **2.7.17**. Ältere ESP32-Nodes einmalig per Web-Flasher aktualisieren, danach geht alles aus dem Client.

## Die sechs Schritte

1. **Gerät & Katalog** – zeigt Hardware-Modell, Architektur, aktuelle Firmware, Build-Kennung (`pio_env`) und Verbindung. Der **Gerätekatalog** (api.meshtastic.org) wird geladen und lokal gecacht; offline arbeitet der Assistent aus dem Cache und sagt es, wenn keine Validierung möglich ist. Warnungen: Gerät nicht mehr aktiv unterstützt, Bootloader-Upgrade vor dem ersten BLE-Update nötig (mit Anleitungslink). **Bootloader-Version (nRF52, ab Firmware 2.8.3):** Meldet das Gerät sie, steht sie neben der neuesten Meshtastic-Bootloader-Version, zum Beispiel „2.6.1 · neueste Version 2.6.3“. Die Angabe 0.9.2 erscheint als „älter als 2.6.0“, weil alle früheren Bootloader denselben Wert melden. Ein neuerer Bootloader wird als Hinweis mit Anleitungslink angeboten; die Angabe sperrt kein Update. Meldet das Gerät einen Bootloader ab 2.6.0, entfällt die pauschale Warnung vor dem ersten BLE-Update. Darunter der **aktive Bluetooth-Adapter** – siehe Kasten unten.
2. **Übertragungsweg** – nur die für Gerät und Verbindung möglichen Wege sind wählbar; alle anderen zeigen den Grund.
3. **Firmware wählen** – **Stable** (empfohlen), **Alpha** (Vorabversionen, mit Warnung) oder **lokale Datei**. Release-Notes, Versionsvergleich (Update / gleiche Version / ⚠ Downgrade) und die Prüfung, ob das Release überhaupt einen Build für dein Gerät enthält. Lokale Dateien: `.bin` (ESP32), `-ota.zip` (nRF52-DFU), `.uf2` (USB).
4. **Prüfung & Start** – die Firmware wird heruntergeladen (oder gelesen) und geprüft: Manifest-MD5/Größe, ESP-Image-Header mit Chip-ID gegen die Gerätearchitektur, App-Deskriptor (kein Factory-Image), UF2-Family-ID, DFU-Manifest, Dateiname gegen Build-Kennung, Akkustand, Transporthinweise. Optional wird vorher die **Gerätekonfiguration als JSON** gesichert (`firmware\backups\` – enthält die Kanalschlüssel, den privaten Schlüssel des Nodes, das WLAN-Passwort und die MQTT-Zugangsdaten; wie ein Passwort behandeln). Rote Einträge blockieren den Start. Die MD5-Prüfsumme erkennt Übertragungsfehler und beschädigte Dateien. Eine Herkunftsprüfung ist sie nicht: Sie stammt aus derselben Quelle wie die Firmware. Dass die Datei vom Meshtastic-Projekt kommt, stützt sich auf den Download über HTTPS von der gewählten Quelle; bei einer selbst gewählten Datei prüft der Client die Herkunft nicht.
5. **Übertragung** – Fortschritt, Phase und Protokoll. Der Client trennt die Mesh-Verbindung absichtlich (kein Auto-Reconnect) und verbindet sich mit Loader bzw. Bootloader.
6. **Fertig** – Ergebnis; „Erneut verbinden" stellt die Verbindung wieder her und zeigt die vom Gerät gemeldete neue Firmware-Version. Nach einem **Bluetooth-OTA (ESP32)** entfernt der Client die Windows-Kopplung des Geräts automatisch (siehe unten) und koppelt beim Verbinden neu – Windows fragt dabei ggf. nach dem PIN des Nodes.

Schritt 1 an einem RAK3312 mit Firmware 2.8.3, verbunden über das Netzwerk. Die Zeile „Verbindung“ nennt auch die vom Gerät gemeldete Bluetooth-Adresse:
<img alt="Meshhessen Client – Firmware-Assistent Schritt 1: Gerät, Architektur, Firmware-Version, Verbindung mit Bluetooth-Adresse und Gerätekatalog" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/firmware-update-device.png" />

Schritt 2 mit den vier Übertragungswegen. Was für dieses Gerät nicht geht, ist ausgegraut und nennt den Grund:
<img alt="Meshhessen Client – Firmware-Assistent Schritt 2: Übertragungsweg wählen, WLAN-OTA und Bluetooth-OTA für ESP32" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/firmware-update-transfer.png" />

## Bluetooth-Adapter & Richtantenne

Windows nutzt für Bluetooth LE immer genau **einen** Adapter; eine Auswahl in der Anwendung ist technisch nicht möglich. Der Assistent zeigt den aktiven Adapter (Name und Adresse). Sind mehrere Bluetooth-Adapter eingebaut/eingesteckt, erscheint ein Hinweis: den nicht gewünschten Adapter im **Geräte-Manager deaktivieren**, Bluetooth kurz aus- und wieder einschalten und den Assistenten neu öffnen. So lässt sich gezielt ein externer Stick mit Richtantenne für weiter entfernte Nodes nutzen.

## Dateien & Cache

Alles liegt im Ordner `firmware\` neben der EXE: `deviceHardware.json` und `releases.json` (Katalog-Cache), pro Version ein Unterordner mit den heruntergeladenen Images (Prefetch – ein einmal geladenes Release lässt sich später offline flashen) und `backups\` mit den Konfigurations-Sicherungen. „Firmware-Ordner" im Assistenten öffnet ihn.

## Firmware vorab laden (offline flashen)

Für Einsätze ohne Internet: **„📥 Firmware vorab laden …"** (Tools-Tab, oder der Button neben der Release-Auswahl in Schritt 3) lädt ein Release für **beliebige Gerätetypen** herunter – auch für Nodes, die gerade nicht angeschlossen sind. Release (Stable/Alpha) wählen, Gerätetypen ankreuzen (Filterfeld, das verbundene Gerät ist vorausgewählt), „Herunterladen". Pro Gerät wird alles geholt, was der Assistent brauchen kann: ESP32 → OTA-Image (`.bin`), nRF52 → DFU-Paket (`-ota.zip`) **und** `.uf2`, RP2040 → `.uf2`. Die Dateien landen in `firmware\<Version>\firmware-<target>-<Version>.<ext>`.

Offline zeigt Schritt 3 die zwischengespeicherten Releases; Einträge, deren Datei für das verbundene Gerät bereits vorliegt, sind mit **💾 offline verfügbar** markiert und werden vorausgewählt. Alles andere würde beim Laden fehlschlagen.

<img alt="Meshhessen Client – Firmware vorab laden: Release wählen, Gerätetypen ankreuzen, herunterladen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/firmware-prefetch.png" />

## Eigene oder manuell heruntergeladene Firmware

In Schritt 3 **„Lokale Datei"** wählen. Welche Datei der jeweilige Weg erwartet:

| Weg | Datei | Woher |
|---|---|---|
| ESP32 WLAN-/Bluetooth-OTA | `firmware-<target>-<version>.bin` – das **Anwendungs-Image** (`app0`), nicht `*.factory.bin` und kein `littlefs-*.bin` | Release-Download, oder PlatformIO `.pio/build/<env>/firmware.bin` |
| nRF52 Bluetooth-DFU | `firmware-<target>-<version>-ota.zip` (Nordic-DFU-Paket mit `manifest.json`, `.dat`, `.bin`) | Release-Download, oder `adafruit-nrfutil dfu genpkg` bzw. Meshtastic-Build-Skript |
| UF2-Laufwerk | `firmware-<target>-<version>.uf2` | Release-Download, oder PlatformIO/`uf2conv.py` |

Der Assistent prüft die Datei unabhängig vom Namen: ESP-Image-Header mit Chip-ID gegen die Gerätearchitektur und Anwendungs-Deskriptor (eingebettete Version wird angezeigt), UF2-Chipfamilie, DFU-Manifest. Ein selbst gebautes `firmware.bin` erzeugt deshalb nur den Hinweis „Dateiname weicht ab (eigener Build?)" – maßgeblich sind die Chip- und Image-Prüfung. Diese Prüfung stellt die Chipfamilie fest, nicht das Board: Eine Firmware für ein anderes Gerät mit demselben Chip besteht sie und kann das Gerät trotzdem unbenutzbar machen. Bei einer lokalen Datei deshalb auf das richtige Ziel (Target) im Dateinamen achten. Wer eine manuell heruntergeladene Release-Datei nach dem Schema `firmware-<target>-<version>.<ext>` in `firmware\<version>\` ablegt, bekommt sie im Assistenten automatisch als 💾 offline verfügbar angeboten.

## Wiederherstellung

Ein abgebrochenes Update macht das Gerät nicht unbrauchbar: Bootloader und OTA-Loader bleiben erhalten. Die bisherige Firmware bleibt aber nicht in jedem Fall erhalten, und bis zum nächsten gelungenen Update funkt der Node dann nicht.

| Weg | Was nach einem Abbruch gilt | Wie es weitergeht |
|---|---|---|
| ESP32-OTA, Abbruch **vor** Beginn der Übertragung | Die bisherige Firmware ist unberührt. Der Node wartet im OTA-Loader | Ein Neustart (Reset-Taste oder Strom kurz trennen) bringt die bisherige Firmware zurück |
| ESP32-OTA, Abbruch **während** der Übertragung oder falsche Prüfsumme | Der Loader hat den Speicherbereich der Firmware zu Beginn der Übertragung gelöscht. Es gibt keine startfähige Firmware mehr, der Node bleibt im OTA-Loader, auch nach einem Neustart | Per USB neu flashen, zum Beispiel mit dem [Web-Flasher](https://flasher.meshtastic.org). Der Assistent braucht für einen neuen Versuch eine Mesh-Verbindung, und die gibt es ohne Firmware nicht |
| nRF52, Bluetooth-DFU | Die bisherige Anwendung kann schon überschrieben sein. Das Gerät bleibt im Bootloader | Den Assistenten **ohne** Mesh-Verbindung öffnen: Er bietet Bluetooth-DFU über die letzte Bluetooth-Adresse oder das UF2-Laufwerk mit einer lokalen Datei an |
| UF2 (nRF52, RP2040) | Die Anwendung wird beim Kopieren überschrieben. Nach einem Abbruch startet unter Umständen keine Firmware mehr, das Gerät bleibt im Bootloader | Die Datei erneut auf das UF2-Laufwerk kopieren. Das Laufwerk erscheint durch zweimaliges kurzes Drücken der RESET-Taste, beim RP2040 auch mit gedrückter BOOTSEL-Taste beim Einstecken |

Für abgesetzt montierte Nodes heißt das: Ein Update über Funk nur starten, wenn das Gerät im Notfall erreichbar ist.

## Typische Fehler

* **„Meshtastic-Dienst nicht gefunden" beim Verbinden nach einem Update** (Bluetooth): Windows speichert pro Bluetooth-Adresse die Dienstetabelle (GATT) des Geräts und aktualisiert sie bei gekoppelten Geräten nicht von selbst. Nach einem Bluetooth-OTA (der Loader lief unter derselben Adresse mit einer anderen Tabelle) oder wenn eine neue Firmware ihre Bluetooth-Dienste ändert, passt die gespeicherte Tabelle nicht mehr. Der Client prüft das beim Verbinden: Antwortet der Node, passt aber die gespeicherte Kopplung nicht mehr zu ihm (Dienstetabelle ohne Meshtastic-Dienst, Protokollfehler, Zugriff verweigert), fragt er per Ja/Nein-Dialog, ob die Kopplung entfernt und neu aufgebaut werden soll (Windows fragt ggf. nach dem PIN). Ist der Node gerade gar nicht erreichbar, behandelt der Client das nicht als Kopplungsproblem und versucht es weiter; ein Bluetooth-Abbruch kann viele Ursachen haben, die Kopplung ist nur eine davon. Ohne diese Rückfrage entfernt er eine Kopplung nie; einzige Ausnahme ist der Schritt „Fertig“ direkt nach einem Bluetooth-OTA, wenn Windows nachweislich die Tabelle des OTA-Loaders gespeichert hat (wird dort gemeldet). Manuell: Windows-Einstellungen → Bluetooth → Gerät entfernen, dann im Client erneut verbinden.
* **„Bluetooth-OTA-Dienst nicht erreichbar"** (ESP32): Der OTA-Loader meldet sich unter derselben Bluetooth-Adresse wie die Mesh-Firmware, kennt aber keine Verschlüsselung. Das Gerät bleibt bis zu einem Neustart (Reset-Taste) im OTA-Modus; danach erneut versuchen.
* **„Bootloader nicht gefunden"** (nRF52): Das Gerät ist nicht in den DFU-Modus gestartet – meist blockiert eine veraltete Windows-Kopplung den Auslöser. Gerät in den Windows-Bluetooth-Einstellungen entfernen, neu koppeln, erneut versuchen.
* **„OTA-Loader nicht erreichbar"** (WLAN): PC und Node im selben Netz? Firewall für UDP/TCP 3232? Bei der ersten Nutzung fragt Windows ggf. nach Netzwerkzugriff für den Client.
* **„Gerät lehnt den OTA-Modus ab"**: Die Firmware meldet den Grund (z. B. fehlende OTA-Partition oder ein Loader ohne BLE-Unterstützung). Die Mesh-Verbindung bleibt dabei bestehen.
* **Hash abgelehnt / Hash-Prüfung fehlgeschlagen**: Das Image wurde **nicht** aktiviert, die alte Firmware läuft weiter. Erneut versuchen.
