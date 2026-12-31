# 📸 Screenshot-Wunschliste (Doku)

Offene Screenshots für Handbuch & Website — zum Abarbeiten und Nachreichen.
Ablage wie gehabt unter `img/` (Dateinamen-Vorschläge unten); die Einbau-Stellen
stehen als `<!-- SCREENSHOT-WUNSCH: … -->`-Kommentare bereits in den Kapiteln.
Auflösung wie bei den bisherigen Shots (~1600 px Fensterbreite, Handy nativ),
Dark Mode passend zur restlichen Galerie.

## Pflicht (Platzhalter stehen schon im Handbuch)

| # | Datei-Vorschlag (`img/…`) | Motiv | Was zu sehen sein muss | Einbau-Stelle |
|---|---|---|---|---|
| 5 | `phone-app-tcp-connect.png` | Meshtastic-App Netzwerk-Dialog | Handy-Screenshot: Geräteauswahl → Netzwerk/TCP mit eingetragener PC-IP + Port 4404 | `docs/de/virtual-node.md` + `docs/en/virtual-node.md` (How-to Schritt 3) |

## Optional / nice-to-have

| # | Datei-Vorschlag (`img/…`) | Motiv | Was zu sehen sein muss | Einbau-Stelle |
|---|---|---|---|---|
| 8 | `handbuch-hero.png` | Handbuch-Startseite | Neues Handbuch live mit Logo/Favicon und Dark Mode (für README/Website) | README / `docs/index.html` |

## Erledigt ✅

| Datei (`img/…`) | Motiv | Eingebaut in |
|---|---|---|
| `dashboard-widget-editor.png` | Widget-Editor mit Metrik Batterie, Warnung 30, Alarm 15 (war Nr. 1 der Pflichtliste) | `docs/de/telemetrie.md` + `docs/en/telemetry.md` |
| `dashboard-zones-tooltip.png` | Diagramm mit Warn-/Alarmzone und Wert-Tooltip | `docs/de/telemetrie.md` + `docs/en/telemetry.md` |
| `screen_mirror_rak_eink.png`, `screen_mirror_rak_eink_2.png` | Geräte-Display spiegeln (RAK, E-Ink) | Node-Verwaltung DE/EN, README |
| `request-over-channel.png` | Kontextmenü „Anfordern über Kanal“ mit Sortierpfeil | Node-Verwaltung DE/EN |
| `nodelist-sorted.png` | Node-Liste, nach SNR sortiert | Node-Verwaltung DE/EN |
| `node-info-window-distance.png` | Node-Info mit Entfernung, Richtung, „Position anfordern“ | Node-Verwaltung DE/EN |
| `firmware-update-device.png`, `firmware-update-transfer.png` | Firmware-Assistent Schritt 1 und 2 (RAK3312, Firmware 2.8.3) | Firmware-Update DE/EN |
| `map-own-window.png` | Karte im eigenen Fenster | Karte DE/EN |
| `connection-network-bar.png` | Verbindungsleiste mit Host-Liste, ★ und 🔍 | Schnellstart DE/EN |
| `dm-window-pki.png` | DM-Fenster mit verschlüsselter Unterhaltung und Zustell-Haken (war Nr. 3, ohne Node-Liste) | Nachrichten DE/EN |
| `tools-virtual-node-connected.png` | Virtual Node aktiv mit einem verbundenen Client (war Nr. 4; der Client ist eine zweite Instanz am selben PC, daher 127.0.0.1) | Virtual Node DE/EN |
| `funk-echo-journal.png`, `funk-echo-radar.png`, `funk-echo-header.png` | Funk-Echo: Journal mit vier Anfragearten (war Nr. 9), Radar, Zähler in der Statusleiste | Telemetrie DE/EN |
| `key-verification-steps.png` | Schlüsselprüfung in drei Schritten, zwischen zwei Heltec V3 | Node-Verwaltung DE/EN |
| `node-config-lora.png` | Node-Konfiguration, Seite LoRa | Node-Verwaltung DE/EN |
| `node-config-mqtt-test.png` | Node-Konfiguration, Seite MQTT: Verbindungstest und Kartenreporting mit Einwilligung (WLAN-Name und Adresse übermalt) | Node-Verwaltung DE/EN |
| `node-telemetry-power-charging.png` | Telemetrie-Fenster, Tab Power: Node am Ladegerät mit Stecker, geschätztem Ladestand, Spannung und den kleinen Plots (erfundene Demodaten) | Telemetrie DE/EN |
| `node-telemetry-sensors-trend.png` | Telemetrie-Fenster, Tab Messwerte: Tabelle und je Messwert ein kleiner Plot, mit Bodenfeuchte und Strahlung (erfundene Demodaten) | Telemetrie DE/EN |
| `channels-share.png` | Kanäle teilen: Auswahl, QR-Code, Link und Warnung (Demo-Node, erfundene Schlüssel) | Nachrichten DE/EN |
| `channels-import.png` | Kanäle importieren: eingefügter Demo-Link, Inhalt, Hinzufügen oder Ersetzen, Vorschau | Nachrichten DE/EN |
| `messages-search.png` | Nachrichtensuche mit Treffern (Demo-Chat) | Nachrichten DE/EN |
| `map-precision-circles.png` | Karte mit der Ebene Genauigkeitskreise (Demo-Stationen um Fulda) | Karte DE/EN |
| `remote-admin-all-settings.png` | Fernverwaltung mit dem Knopf „Alle Einstellungen und Module…“ (Demo-Station) | Node-Verwaltung DE/EN |
| `remote-node-settings.png` | Node-Konfiguration für einen entfernten Node: Zeile mit dem Ziel, Seite noch nicht gelesen (Demo-Station) | Node-Verwaltung DE/EN |
| `remote-node-settings-written.png` | Dasselbe Fenster nach dem Speichern: bestätigt, Seite neu lesen (Demo-Station) | Node-Verwaltung DE/EN |
| `node-config-telemetry-switches.png` | Node-Konfiguration, Seite Telemetrie mit den Schaltern „ins Mesh senden“ | Node-Verwaltung DE/EN |
| `node-config-device-menu.png` | Node-Konfiguration, Menü „Gerät …“ | Node-Verwaltung DE/EN |
| `node-config-nothing-changed.png` | Meldung „Es wurde nichts geändert“ | Node-Verwaltung DE/EN |
| `private-key-change.png` | Rückfrage vor dem Ändern des privaten Schlüssels | Node-Verwaltung DE/EN |
| `config-restore-full.png` | Rückfrage beim Wiederherstellen eines Backups von einem anderen Node | Node-Verwaltung DE/EN |
| `traceroute-window.png` | Traceroute-Fenster, direkter Funkweg | Traceroute DE/EN |
| `meshstick-assistant-step1.png` | MeshStick-Assistent Schritt 1 | MeshStick DE/EN |
| `firmware-prefetch.png` | Firmware vorab laden | Firmware-Update DE/EN |
| `dashboard-threshold-toast.png` | Windows-Benachrichtigung einer Schwellwert-Warnung (war Nr. 2, nur der Toast) | Telemetrie DE/EN |
| `kiosk-locked.png` | Hauptfenster im gesperrten Kiosk-Zustand (war Nr. 6) | Kiosk DE/EN |
| `funk-echo-pulse.png` | Funk-Echo-Einblendung in der Statusleiste (war Nr. 10) | Telemetrie DE/EN |
| `settings-debug.png` | Debug-Schalter, Seite „Debug“ der Einstellungen mit Navigation (2026-12-17 neu aufgenommen) | Schnellstart DE/EN |
| `map-style-comparison.png` | Kartenstile im Vergleich, Montage aus sechs Aufnahmen: drei Stile, je Übersicht und Nahansicht mit Ortsrand, Wald und Feld (war Nr. 7) | Karte DE/EN |
| `funk-echo-lagebild.png`, `funk-echo-lagebild-hell.png` | Funk-Echo-Lagebild mit sechs Stationen, Standort Frankfurt Innenstadt, einmal mit hellerer Karte | Telemetrie DE/EN |
| `funk-echo-lagebild-traceroute.gif` | Animation: ein Traceroute zeichnet seinen Weg über fünf Stationen auf das Lagebild (36 Bilder, 115 KB) | Telemetrie DE/EN |
| `channels-tab.png` | Kanäle-Tab im neuen Stil, Schlüssel verdeckt; ersetzt `channel_list.png` im Handbuch | Nachrichten DE/EN |
| `channels-from-list.png` | Fenster „Kanäle aus Liste“ im neuen Stil, mit markierten Kanälen des Geräts | Nachrichten DE/EN |
| `settings-pages.png` | Einstellungen mit Navigation, Seite Allgemein | Schnellstart DE/EN |
| `net-leds.png` | LED-Leiste „Netz“ mit der neuen LED „Funk“, Tooltips der Pfad-LED und der Funk-LED | Messwerte DE/EN |
| `net-leds.png` (2026-12-17 neu, v1.7.4.3) | LED-Leiste mit der umbenannten LED „ST-SNR“; Tooltips von Pfad-LED, Funk-LED und Mesh-Health-Wert mit Datenabdeckung und Datenbasis; Montage aus drei Aufnahmen am RAK | Messwerte DE/EN |
| `traceroute-true-mqtt-labeling.png` (neu, v1.7.4.2) | Traceroute mit allen vier Kennzeichnungen: Funk, „MQTT?“, „SNR ?“ und „MQTT“. Erfundene Stationen an einer Demo-Gegenstelle auf dem eigenen PC, kein Funkverkehr | Traceroute DE/EN |
| `elevation-profile.png` (neu, v1.7.4.2) | Höhenprofil mit der Zeile zu Frequenz und Antennenhöhen; Strecke zwischen zwei erfundenen Stationen, echtes Gelände. Das Bild steht auch in README und Website | Telemetrie DE/EN |
| `tools-virtual-node-connected.png` (neu, v1.7.4.2) | Virtual Node mit Sicherheitshinweis, laufend, ein Client von 127.0.0.1 | Virtual Node DE/EN |
| `net-leds.png` (2026-12-17 neu, dritte Durchsicht) | Dieselbe Montage mit den neuen Tooltip-Zeilen: Neustarts und Alter der letzten Meldung beim Funkgerät, Kanalauslastung je Node als Median mit Zahl und Alter der Meldungen; die Trendpfeile neben den LEDs sind wieder Pfeile | Messwerte DE/EN |
| `traceroute-true-mqtt-labeling.png` (2026-12-17 neu, dritte Durchsicht) | Traceroute-Fenster mit Reserve-Zeile und markierter schwächster Teilstrecke (▼), dazu die vier Kennzeichnungen. Erfundene Stationen an der Demo-Gegenstelle | Traceroute DE/EN |
| `mesh-observatory.png` | Mesh Observatory: Kennzahlen, Karte, Handlungsbedarf und ein gewählter Router mit seinen Strecken (war Nr. 11). Testinstanz am RAK mit Daten der Hessen-Karte, Fenster 1560 x 1040 | Mesh Observatory DE/EN, Telemetrie DE/EN |
| `observatory-critical.png`, `observatory-failure.png`, `observatory-load-bearing.png` | Ebene Kritische Infrastruktur, simulierter Ausfall eines Routers mit Hop-Limit 3, Liste der tragenden Nodes (aus mehreren Aufnahmen zusammengesetzt) | Mesh Observatory DE/EN |
| `observatory-coverage.png`, `observatory-directional.png` | Berechnete Funkversorgung eines Routers und eines Nodes mit Richtantenne samt Keil | Mesh Observatory DE/EN |
| `observatory-planning.png`, `observatory-planning-result.png`, `observatory-forest.png` | Geplanter Node im Vogelsberg mit Einstellungen und Fläche, dazu das Ergebnisfeld und ein Vergleich desselben Waldstandorts mit 12 m und 22 m Antennenhöhe (Montage aus zwei Aufnahmen). Der Ausschnitt liegt bewusst östlich von Frankfurt: Eine erste Aufnahme zeigte die Labels eigener Nodes und wurde ersetzt | Mesh Observatory DE/EN |
| `observatory-route.png`, `observatory-route-proposals.png` | Geplante Verbindung zwischen zwei Community-Nodes mit zwei neuen Standorten und einem bestehenden Node; das Feld mit den drei Vorschlägen ist aus mehreren Aufnahmen zusammengesetzt | Mesh Observatory DE/EN |
| `observatory-buildings.png`, `observatory-buildings-result.png` (2026-12-19) | Bebauung: derselbe Standort in Fulda mit 2 m und 30 m Antennenhöhe (Montage aus zwei Aufnahmen), dazu das Ergebnisfeld mit den Zeilen zur Bebauung. Fulda statt Wiesbaden, damit keine eigenen Nodes im Ausschnitt liegen | Mesh Observatory DE/EN |
| `observatory-planning.png`, `observatory-planning-result.png`, `observatory-route.png`, `observatory-route-proposals.png` (2026-12-19 neu) | Neu aufgenommen mit dem Schalter „Bebauung“ und den neuen Zeilen; die Verbindung zeigt jetzt Vorschlag 3 mit einem neuen Standort und einem bestehenden Node | Mesh Observatory DE/EN |
| `observatory-unlocated.png`, `observatory-antenna-form.png` | Liste der Nodes ohne Position mit dem Feld eines solchen Nodes (Montage aus zwei Aufnahmen), Formular „Antenne eintragen“ | Mesh Observatory DE/EN |
| `designs.png`, `designs-chat.png`, `text-size.png` (2026-12-27, v1.7.4.5) | Sechs Designs am Reiter Nodes, Chat in Hellblau und Orange, Schriftgröße 100 % und 150 % (Montagen); Demo-Node mit erfundenen Stationen um Fulda | Schnellstart DE/EN |
| `settings-pages.png` (2026-12-27 neu) | Einstellungen → Allgemein mit aufgeklappter Auswahl des Farbschemas | Schnellstart DE/EN |
| `node-telemetry-sensors.png` (2026-12-27) | Telemetrie-Fenster, Tab „Messwerte“ nach „Jetzt abfragen“ | Telemetrie DE/EN |
| `map-layers-menu.png`, `map-traceroutes-menu.png`, `map-stacked-nodes.png` (2026-12-27) | Menü „Layer“ auf der Vektorkarte mit Legende und Feuerwehr-Piktogrammen, Menü „Traceroutes“ auf der Rasterkarte, Pin „CLB1 +2“ mit Liste (Fenster und Menü je einzeln aufgenommen und zusammengesetzt) | Karte DE/EN |
| `map-own-window.png` (2026-12-27 neu) | Karte im eigenen Fenster mit der neuen Werkzeugleiste und Legende | Karte DE/EN |

Die neuen Aufnahmen zeigen die englische Oberfläche im dunklen Design, wie die beiden Mirror-Bilder.

## Nicht im Bild (dritte Durchsicht)

Diese Anzeigen brauchen einen Zustand, den die Testgeräte nicht hergeben. Sie sind über Tests abgesichert, ein Bild fehlt:

| Anzeige | Was dafür nötig wäre |
|---|---|
| ⚠ hinter dem Mesh-Health-Wert und der kritische Zustand im Tooltip | Ein Node mit ausgefallenem Empfang, Sendezeit an der Duty-Cycle-Grenze oder überlaufender Sendewarteschlange |
| „Funkkontakt verloren“ und „seltener gehört“ im Tooltip der NB-LED | Eine Station mit mehreren regelmäßigen Nachbarn und mindestens zwei Tagen Aufzeichnung |
| Hinweise aus der Kombination der Werte | Je nach Hinweis: voller Kanal, überlasteter Weiterleiter, unbeantwortete Traceroutes |
| „Echte HF-Nachbarn“ mit Zeitpunkt und Quelle je Richtung | Ein Node mit belegten Strecken in beide Richtungen; `node_neighbors.png` zeigt noch die alte Tabelle |
