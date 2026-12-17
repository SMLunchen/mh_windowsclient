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

## Neu aufzunehmen

| Datei | Was sich geändert hat | Seite |
|---|---|---|
| `net-leds.png` | Die erste LED heißt jetzt „ST-SNR“ statt „Weather/ST“; der Mesh-Health-Tooltip hat die Zeile zur Datenbasis | Messwerte DE/EN |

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
| `net-leds.png` (2026-12-17 neu, v1.7.4.2) | Dazu der Tooltip des Mesh-Health-Werts mit Datenabdeckung; Montage aus drei Aufnahmen am RAK | Messwerte DE/EN |
| `traceroute-true-mqtt-labeling.png` (neu, v1.7.4.2) | Traceroute mit allen vier Kennzeichnungen: Funk, „MQTT?“, „SNR ?“ und „MQTT“. Erfundene Stationen an einer Demo-Gegenstelle auf dem eigenen PC, kein Funkverkehr | Traceroute DE/EN |
| `elevation-profile.png` (neu, v1.7.4.2) | Höhenprofil mit der Zeile zu Frequenz und Antennenhöhen; Strecke zwischen zwei erfundenen Stationen, echtes Gelände. Das Bild steht auch in README und Website | Telemetrie DE/EN |
| `tools-virtual-node-connected.png` (neu, v1.7.4.2) | Virtual Node mit Sicherheitshinweis, laufend, ein Client von 127.0.0.1 | Virtual Node DE/EN |

Die neuen Aufnahmen zeigen die englische Oberfläche im dunklen Design, wie die beiden Mirror-Bilder.
