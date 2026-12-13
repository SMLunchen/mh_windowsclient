# 📨 Nachrichten & Kommunikation

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/messaging/)

* **Nachrichten** senden und empfangen (Broadcast & Direct Messages)
  * **Mehrzeilige Nachrichten:** Umschalt+Enter fügt einen Zeilenumbruch ein (wie in der Android-App), Enter allein sendet — das Eingabefeld wächst mit
* **Multi-Channel** – alle Kanäle deines Geräts automatisch geladen; Kanäle mit AEAD-Verschlüsselung (Firmware 2.8, experimentell) sind in der Kanalliste mit 🛡 markiert. Kanalnamen dürfen maximal 11 Byte lang sein (Umlaute zählen doppelt) — der „Kanal hinzufügen"-Dialog prüft das
* **Direktnachrichten (DMs)** mit separatem Chat-Fenster im Tabbed-Layout – mit denselben Zustell-Haken wie der Kanal-Chat
* **Uhrzeit = Empfangszeit deines Nodes** – jede empfangene Nachricht trägt die `rx_time` aus dem Paket, wie in der Android-App, nicht den Moment, in dem der Client sie verarbeitet. Das zählt vor allem nach dem Verbinden: Die Firmware hält Pakete für die App in einer Warteschlange, solange keine App verbunden ist, und datiert sie auf die echte Empfangszeit zurück – der Backlog erscheint also mit seinen richtigen Zeiten, einsortiert nach Zeit, und wird so auch im Verlauf gespeichert. Nachrichten von gestern zeigen „Gestern 08:31“, ältere das Datum; fehlt eine brauchbare Zeit im Paket, gilt die aktuelle
* **PKI-Entschlüsselung** – client-seitige Entschlüsselung von PKI-verschlüsselten DMs (X25519 + AES-256-CCM, firmware-konform); Private Key wird automatisch vom verbundenen Gerät geladen. Jede Direktnachricht trägt ein Schloss: 🔒 = Ende-zu-Ende verschlüsselt (PKI, nur der Empfänger kann lesen), 🔓 = nur mit dem Kanalschlüssel verschlüsselt (der sendende Node hatte keinen Public Key des Gegenübers – jeder im Kanal kann mitlesen). Die Fußzeile einer DM nennt den Gesprächspartner; der Kanalname sagt bei DMs nichts über die Verschlüsselung, jede DM läuft auf Kanalindex 0
* **Signierte Nachrichten (🔏)** – hat dein Funkgerät die Signatur (XEdDSA) einer Nachricht gegen den Public Key des Absenders geprüft, trägt die Sprechblase ein 🔏: Die Nachricht stammt von dem Node, der diesen Schlüssel besitzt. Signiert wird nur, wenn der Absender Firmware 2.8 mit der Signatur-Richtlinie „Ausgewogen“ oder „Strikt“ nutzt; ein fehlendes 🔏 ist also kein Warnzeichen. Das Kennzeichen bleibt im Verlauf erhalten
* **Automatisch gesendete Nachrichten (🤖)** – markiert das Programm des Absenders eine Nachricht als „von einem Bot oder Skript geschrieben“, trägt die Sprechblase ein 🤖 (Kanal-Chat und DM-Fenster, auch nach dem Laden aus der Datenbank). Die Angabe stammt vom Absender selbst und ist nicht überprüfbar. Der Client setzt das Kennzeichen nicht, er sendet nichts von selbst
* **Store & Forward** – schickt ein Store-&-Forward-Router seinen Verlauf (zum Beispiel nach „SF“ als Direktnachricht an den Router), erscheinen die wiederholten Nachrichten als normale Kanal- oder Direktnachrichten ihres ursprünglichen Absenders. Eine Nachricht, die schon live empfangen wurde oder aus einer früheren Sitzung im Verlauf steht, erscheint kein zweites Mal; Grundlage ist die ursprüngliche Paketnummer, die Router ab Firmware 2.8.3 mitliefern. Als Zeit steht der Empfang der Wiederholung, die ursprüngliche Sendezeit überträgt der Router nicht
* **Byte-Zähler** – neben dem Eingabefeld (Kanal-Chat und DM-Fenster): ein Paket fasst 233 Bytes Nutzdaten, also etwa 228 Zeichen ASCII; Umlaute, Hebräisch und Kyrillisch brauchen 2 Bytes je Zeichen, Emojis 4, eine Antwort 5 Bytes extra. Zu lange Nachrichten werden mit Hinweis nicht abgeschickt, statt vom Funkgerät abgelehnt zu werden
* **@-Erwähnungen** – „@“ tippen öffnet eine Vorschlagsliste aus der Node-Liste (Kurzname, Langname oder ID eintippen; ↑↓, Enter/Tab übernimmt, Esc schließt). Gesendet wird wie bei der Android-App die Node-ID (`@!ffccee11`), damit alle Apps die Erwähnung gleich erkennen; angezeigt wird der Name. Wer dich erwähnt: @-Markierung an der Sprechblase und ein eigener Toast
* **Emoji-Picker im Eingabefeld** – 😀-Knopf in der Formatierungsleiste (Kanal-Chat und DM-Fenster): kompletter Emoji-Katalog nach Kategorien, Suche nach dem englischen Namen, Schnellauswahl und zuletzt verwendete; fügt an der Schreibmarke ein
* **Node-Public-Key-Datenbank** – lokale CSV-Datei (`node_keys.csv`), die der Client automatisch mit den Public Keys empfangener Nodes pflegt (manuelle Änderungen werden beim nächsten Start eingelesen). Vor jeder Direktnachricht reicht der Client dem eigenen Node Identität und Schlüssel des Empfängers aus dieser Datei (ab Firmware 2.7.12 per `add_contact`, älter als Favorit) – wie die Android-App, damit eine DM an einen vom Gerät verdrängten Node nicht unverschlüsselt für den Kanal oder gar nicht rausgeht
* **Tap-Back Reaktionen** – auf Nachrichten mit Emoji reagieren (wie Android-App)
  * Rechtsklick auf Nachricht → Emoji-Picker (32 Schnellreaktionen, dazu der komplette Katalog mit Suche)
  * Reaktionen werden direkt an Sender/Kanal übermittelt und angezeigt
  * Funktioniert in Kanal-Chat und DMs
* **Antwort-Funktion** – auf einzelne Nachrichten antworten (Protokoll-Level)
  * Zitat-Block mit farblicher Hervorhebung der Originalnachricht
  * Funktioniert in Kanal-Chat und DMs
* **Nachrichten auswählbar & kopierbar** – Texte markieren, in Zwischenablage kopieren, Links anklicken
  * Rechtsklick auf beliebige Nachricht → „Nachricht kopieren" im Kontextmenü
  * Kopiert immer die angeklickte Nachricht (nicht die zuletzt selektierte)
* **🚨 Alert Bell Support** – Senden und Empfangen von Notrufen
  * 🚨 SOS-Button in Chat und DMs
  * Visuell: rote blinkende Umrandung + Notification-Bar mit „📍 Zur Karte"-Button
* **Persistente Nachrichten-Datenbank** – Kanal- und DM-Nachrichten dauerhaft in lokaler SQLite-DB (standardmäßig aktiv; abschaltbar in den Einstellungen unter „Nachrichten-Datenbank")
  * Letzten 24 Stunden beim Verbinden automatisch geladen; ältere Nachrichten per Hochscrollen nachladen – mit Hop-Anzahl („↪ N“) und bei Direktempfang SNR/RSSI, wie bei live empfangenen Nachrichten
  * **DM-History:** Alle Konversationen der letzten 24 h erscheinen beim Öffnen des DM-Fensters automatisch – und im Inline-Modus (DMs in der Seitenleiste) beim Verbinden in der Seitenleiste, die *alle* Unterhaltungen listet (neueste zuerst, je mit den letzten 20 Nachrichten); dort werden gesendete und empfangene DMs genauso gespeichert, beim Trennen leert sich die Seitenleiste mit dem Chat und wird beim Neuverbinden aus der Datenbank neu aufgebaut. Hochscrollen in einer offenen DM lädt ältere Nachrichten dieser Unterhaltung nach
  * **Chat ausblenden oder löschen (Inline-Modus):** Rechtsklick auf einen Namen in der Seitenleiste. **„Chat ausblenden“** nimmt den Chat nur aus der Seitenleiste, Verlauf und Log bleiben; das übersteht Neustart und erneutes Verbinden. Eine neue Nachricht holt den Chat zurück, die Nachrichten, die ihn zurückgeholt haben, tragen beim Öffnen kurz einen grünen Ring. **„Chat löschen“** entfernt den Verlauf im Client (Seitenleiste, Sitzung, Datenbank, lokale Logdatei); auf dem Node bleibt er. Eine spätere neue Nachricht beginnt den Chat neu
  * Jeder Kanal startet mit seinen neuesten 20 Nachrichten plus allem aus den letzten 24 h; älteres lädt nur echtes Hochscrollen nach
  * **Pro-Kanal-Löschung** direkt im Kanäle-Tab: „Nachrichten-DB leeren"-Spalte mit Zeitraum-Dialog (Alle / 30 / 90 / 365 Tage)
  * Bestätigung vor dem Löschen einer DM-Konversation (kein versehentliches Wischen)
  * Aufbewahrungsdauer konfigurierbar (30 / 90 / 365 Tage / unbegrenzt — Standard: 90 Tage)

## How-to: erste Nachricht & verschlüsselte DM senden

**Ziel:** Eine Broadcast-Nachricht in den Kanal schicken und danach eine Ende-zu-Ende-verschlüsselte Direktnachricht an einen bestimmten Node.

1. **Kanal-Nachricht:** Nachrichten-Tab → links in der Seitenleiste „Kanäle“ den Kanal wählen → unten Text eintippen → Enter. Die eigene Nachricht erscheint rechtsbündig; Antworten laufen im selben Verlauf ein
2. **DM starten:** Rechtsklick auf den Ziel-Node (in der Node-Liste, auf der Karte oder direkt auf eine seiner Nachrichten) → **„💬 DM senden“** — die Konversation öffnet als eigener Tab im DM-Fenster (je nach Einstellung auch direkt im Hauptfenster im Chat-Stil)
3. **Verschlüsselung prüfen:** Die 🔑-Spalte in der Node-Liste zeigt, ob der öffentliche Schlüssel des Ziels bekannt ist. 🔑 = PKI-DMs können ver- und entschlüsselt werden (X25519 + AES-256-CCM); bleibt die Zelle leer (Tabelle) bzw. zeigt 🔓 (Kachelansicht), ist der Key unbekannt — dann bleibt nur die Kanal-Verschlüsselung
4. **Erfolgskontrolle:** Die gesendete Nachricht bekommt Zustell-Haken: ✓ = gesendet, ✓✓ (grau) = weitergeleitet – ein anderer Node hat die Nachricht weitergegeben, der Empfänger hat noch nicht bestätigt (Tooltip nennt das Relais und ab Firmware 2.8.3 den Weg: „per Funk gehört“ oder „nur über MQTT gehört, die Funk-Wiederholungen laufen weiter“ – im zweiten Fall kann später trotzdem ein MAX_RETRANSMIT folgen), ✓✓ (grün) = vom Empfänger bestätigt (ACK, endgültig); die Antwort des Gegenübers erscheint im Tab. Ein ⚠ nennt im Tooltip den Grund im Klartext, der Fehlername steht in Klammern dahinter – z. B. „Der Empfänger kennt deinen Schlüssel noch nicht. Dein Node hat ihm seine Node-Info nachgeschickt – einfach erneut senden. [PKI_UNKNOWN_PUBKEY]“ oder „… hat meist noch einen alten Schlüssel von dir [NO_CHANNEL]“ (diese beiden Antworten schickt der Empfänger ab Firmware 2.8.4 wieder; 2.8.0 bis 2.8.3 blieben stumm, die Nachricht endete dann mit MAX_RETRANSMIT). Kanal-Nachrichten haben keinen einzelnen Empfänger, dort gilt schon die erste Weiterleitung als zugestellt. Empfangene PKI-DMs entschlüsselt der Client selbst. Ab Firmware 2.8 können Bestätigungen kryptografisch signiert sein: ✓✓🛡 = Bestätigung verifiziert, ✓✓‼ (rot) = Signatur ungültig — die Nachricht gilt weiter als zugestellt, aber die Bestätigung ist möglicherweise gefälscht (Tooltip zeigt Details)
5. **Extras:** Rechtsklick auf eine Nachricht → Emoji-Reaktion oder „Antworten“ (Zitat-Block); Texte sind markier- und kopierbar

**Typische Fehler:**

* *Kein 🔑 beim Ziel* → der öffentliche Schlüssel fehlt lokal: den Node einmal direkt empfangen oder per Rechtsklick „📥 Informationen anfordern → Benutzer-Info“ den Key ziehen (bei verschlüsselt empfangenen Nachrichten geht es auch über den 🔑-Button direkt an der Nachricht)
* *Kein ACK* → Ziel gerade nicht erreichbar (mit [Traceroute](traceroute.md) testen) oder die Funkstrecke ist ausgelastet — kurz warten statt mehrfach senden (Airtime!)
* *Alte Konversation fehlt* → die Nachrichten-Datenbank ist standardmäßig aktiv; prüfen, ob sie in den Einstellungen („Nachrichten-Datenbank“) abgeschaltet wurde — ohne sie beginnt der Verlauf erst mit dem Verbinden

<!-- SCREENSHOT-WUNSCH: DM-Fenster mit laufender Konversation + sichtbarem 🔑-Status in der Node-Liste -->

## Screenshots

Nachrichtenansicht mit Kanal-Chat und Direktnachrichten:
<img width="1443" height="813" alt="Meshhessen Client – Meshtastic Nachrichten, Kanal-Chat und Direktnachrichten (DM) unter Windows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/new-chat-layout.png" />

Kanal-Liste mit allen Meshtastic-Kanälen:
<img width="1443" height="814" alt="Meshhessen Client – Meshtastic Kanal-Liste (Multi-Channel) unter Windows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/channel_list.png" />

Alert Bell / SOS-Notruf Anzeige:
<img width="1446" height="816" alt="Meshhessen Client – Alert Bell SOS-Notruf Signalisierung für Meshtastic-Geräte unter Windows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/alert_bell.png" />
