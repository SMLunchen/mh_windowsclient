# 📨 Nachrichten & Kommunikation

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/messaging/)

* **Nachrichten** senden und empfangen (Broadcast & Direct Messages)
  * **Mehrzeilige Nachrichten:** Umschalt+Enter fügt einen Zeilenumbruch ein (wie in der Android-App), Enter allein sendet — das Eingabefeld wächst mit
* **Multi-Channel** – alle Kanäle deines Geräts automatisch geladen; Kanäle mit AEAD-Verschlüsselung (Firmware 2.8, experimentell) sind in der Kanalliste mit 🛡 markiert. Kanalnamen dürfen maximal 11 Byte lang sein (Umlaute zählen doppelt) — der „Kanal hinzufügen"-Dialog prüft das
* **Direktnachrichten (DMs)** mit separatem Chat-Fenster im Tabbed-Layout – mit denselben Zustell-Haken wie der Kanal-Chat
* **Uhrzeit = Empfangszeit deines Nodes** – jede empfangene Nachricht trägt die `rx_time` aus dem Paket, wie in der Android-App, nicht den Moment, in dem der Client sie verarbeitet. Das zählt vor allem nach dem Verbinden: Die Firmware hält Pakete für die App in einer Warteschlange, solange keine App verbunden ist, und datiert sie auf die echte Empfangszeit zurück – der Backlog erscheint also mit seinen richtigen Zeiten, einsortiert nach Zeit, und wird so auch im Verlauf gespeichert. Nachrichten von gestern zeigen „Gestern 08:31“, ältere das Datum; fehlt eine brauchbare Zeit im Paket, gilt die aktuelle
* **PKI-Entschlüsselung** – client-seitige Entschlüsselung von PKI-verschlüsselten DMs (X25519 + AES-256-CCM, firmware-konform); Private Key wird automatisch vom verbundenen Gerät geladen. Jede Direktnachricht trägt ein Schloss: 🔒 = Ende-zu-Ende verschlüsselt (PKI, nur Absender und Empfänger können lesen), 🔓 = nur mit dem Kanalschlüssel verschlüsselt (der sendende Node hatte keinen Public Key des Gegenübers – jeder im Kanal kann mitlesen). Mit dem Kanalschlüssel verschlüsselt heißt nicht vertraulich: Der Standardschlüssel eines Kanals ist öffentlich bekannt, und ein Kanal ganz ohne Schlüssel überträgt im Klartext. Ein 🔓 kommt nur noch von Nodes mit Firmware vor 2.8: Ab 2.8 sendet ein Node eine Direktnachricht ohne den Schlüssel des Empfängers gar nicht mehr (siehe [How-to](#how-to-erste-nachricht-verschlusselte-dm-senden)). Die Fußzeile einer DM nennt den Gesprächspartner; der Kanalname sagt bei DMs nichts über die Verschlüsselung, jede DM läuft auf Kanalindex 0
* **Signierte Nachrichten (🔏)** – hat dein Funkgerät die Signatur (XEdDSA) einer Nachricht gegen den Public Key des Absenders geprüft, trägt die Sprechblase ein 🔏: Die Nachricht stammt von dem Node, der diesen Schlüssel besitzt. Signiert wird nur, wenn der Absender Firmware 2.8 oder neuer mit der Signatur-Richtlinie „Ausgewogen“ oder „Strikt“ nutzt, und auch dann nicht alles: Direktnachrichten, Nachrichten in Kanälen mit AEAD und zu lange Nachrichten bleiben ohne Signatur. Ein fehlendes 🔏 ist also kein Warnzeichen. Das Kennzeichen bleibt im Verlauf erhalten
* **Automatisch gesendete Nachrichten (🤖)** – markiert das Programm des Absenders eine Nachricht als „von einem Bot oder Skript geschrieben“, trägt die Sprechblase ein 🤖 (Kanal-Chat und DM-Fenster, auch nach dem Laden aus der Datenbank). Die Angabe stammt vom Absender selbst und ist nicht überprüfbar. Der Client setzt das Kennzeichen nicht, er sendet nichts von selbst
* **Store & Forward** – schickt ein Store-&-Forward-Router seinen Verlauf (zum Beispiel nach „SF“ als Direktnachricht an den Router), erscheinen die wiederholten Nachrichten als normale Kanal- oder Direktnachrichten ihres ursprünglichen Absenders. Eine Nachricht, die schon live empfangen wurde oder aus einer früheren Sitzung im Verlauf steht, erscheint kein zweites Mal; Grundlage ist die ursprüngliche Paketnummer, die Router ab Firmware 2.8.3 mitliefern. Als Zeit steht der Empfang der Wiederholung, die ursprüngliche Sendezeit überträgt der Router nicht
* **Byte-Zähler** – neben dem Eingabefeld (Kanal-Chat und DM-Fenster). Die Grenze ist eine Zahl von Bytes, nicht von Zeichen: Eine Kanalnachricht fasst 228 Bytes Text. Eine Direktnachricht und eine Nachricht in einem Kanal mit AEAD fassen 220 Bytes, weil dort 12 Bytes für die Authentifizierung dazukommen; eine Antwort kostet 5 Bytes extra. Gezählt wird in UTF-8: ASCII 1 Byte je Zeichen, Umlaute, Hebräisch und Kyrillisch 2, ein einfaches Emoji 4, ein zusammengesetztes (Hautton, Flagge, Familie) 8 Bytes und mehr; eine Familie aus vier Personen braucht 25, eine feste Obergrenze gibt es nicht. Eine Signatur (ab Firmware 2.8) verkürzt die Nachricht nicht: Sie braucht 66 Bytes, und eine Kanalnachricht über 166 Bytes geht unsigniert raus. Zu lange Nachrichten werden mit Hinweis nicht abgeschickt, statt vom Funkgerät abgelehnt zu werden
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
  * **Pro-Kanal-Löschung** direkt im Kanäle-Tab: „Leeren …“ in der Spalte „Nachrichten“, mit Zeitraum-Dialog (Alle / 30 / 90 / 365 Tage). Gelöscht wird alles, was zu diesem Kanal gespeichert ist, auch Nachrichten aus der Zeit vor einer Umbenennung, und die Nachrichten verschwinden sofort aus der Ansicht. Die Statuszeile nennt die Anzahl
  * **Alles löschen** in den Einstellungen unter Nachrichten: „Kanal-DBs leeren“ und „Alle DM-Nachrichten leeren“ fragen vorher nach, räumen auch die Ansicht auf und nennen die Anzahl
  * Bestätigung vor dem Löschen einer DM-Konversation (kein versehentliches Wischen)
  * Aufbewahrungsdauer konfigurierbar (30 / 90 / 365 Tage / unbegrenzt — Standard: 90 Tage). Aufgeräumt wird beim Programmstart
* **Suche in allen Nachrichten** – das Suchfeld über den Nachrichten, auch mit Strg+F, durchsucht Text und Absender aller gespeicherten Kanäle und Direktnachrichten. Die Treffer stehen mit Gespräch und Uhrzeit darunter, die neuesten zuerst, höchstens 200. Ein Klick öffnet das Gespräch an dieser Stelle. Ist der Nachrichtenverlauf abgeschaltet, gibt es nichts zu durchsuchen

<img alt="Meshhessen Client – Nachrichtensuche: Suchfeld über dem Chat und darunter die Treffer mit Gespräch, Datum und Absender" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/messages-search.png" />

* **Stummschalten** – Rechtsklick auf einen Kanal oder einen DM-Partner: für 8 Stunden, für eine Woche oder bis zum Wiedereinschalten. Stumm heißt: keine Benachrichtigung, kein Ton, und das DM-Fenster öffnet sich nicht von selbst. Der Zähler für Ungelesenes zählt weiter, ein 🔕 zeigt den Zustand. Ein Alarm mit 🔔 kommt immer durch. Die Stummschaltung eines Kanals hängt an seinem Namen
* **Verpasste Nachrichten holen** – die Schaltfläche neben der Suche fragt einen Store-&-Forward-Server nach dem Verlauf. Der Client kennt einen Server, sobald er dessen Lebenszeichen gehört hat. Ist Store & Forward am eigenen Node eingeschaltet, fragt der Client nach dem Verbinden von selbst. Schon vorhandene Nachrichten erscheinen nicht doppelt. Auf dem öffentlichen Standardkanal liefern Server keinen Verlauf
* **Meldungen von Modulen** – Erkennungssensor, Alarm und Reichweitentest schicken Text. Er erscheint im Chat des Kanals mit einer Kennzeichnung davor, etwa „[Reichweitentest]“. Ein Alarm wird wie eine Nachricht mit Glocke behandelt
* **Nodes, die keine Direktnachrichten lesen** – ein Node kann sich als „nicht erreichbar für Nachrichten“ melden, das tun vor allem Router und Sensoren. Solche Nodes sind in der Node-Liste mit einem durchgestrichenen Brief markiert, und vor einer DM an sie fragt der Client nach

## How-to: erste Nachricht & verschlüsselte DM senden

**Ziel:** Eine Broadcast-Nachricht in den Kanal schicken und danach eine Ende-zu-Ende-verschlüsselte Direktnachricht an einen bestimmten Node.

1. **Kanal-Nachricht:** Nachrichten-Tab → links in der Seitenleiste „Kanäle“ den Kanal wählen → unten Text eintippen → Enter. Die eigene Nachricht erscheint rechtsbündig; Antworten laufen im selben Verlauf ein
2. **DM starten:** Rechtsklick auf den Ziel-Node (in der Node-Liste, auf der Karte oder direkt auf eine seiner Nachrichten) → **„💬 DM senden“** — die Konversation öffnet als eigener Tab im DM-Fenster (je nach Einstellung auch direkt im Hauptfenster im Chat-Stil)
3. **Verschlüsselung prüfen:** Die 🔑-Spalte in der Node-Liste zeigt, ob der öffentliche Schlüssel des Ziels bekannt ist. 🔑 = PKI-DMs können ver- und entschlüsselt werden (X25519 + AES-256-CCM). Bleibt die Zelle leer (Tabelle) bzw. zeigt 🔓 (Kachelansicht), ist der Key unbekannt. Was dann geschieht, hängt von der Firmware des eigenen Nodes ab: **vor 2.8** geht die Nachricht mit dem Kanalschlüssel verschlüsselt raus und ist für jeden im Kanal lesbar; **ab 2.8** sendet der Node sie nicht und meldet einen Fehler (⚠ mit `PKI_SEND_FAIL_PUBLIC_KEY`)
4. **Erfolgskontrolle:** Die gesendete Nachricht bekommt Zustell-Haken, und die bedeuten Verschiedenes:
    * **✓ gesendet** – an das eigene Funkgerät übergeben
    * **✓✓ grau, weitergeleitet** – ein anderer Node hat die Nachricht weitergegeben, der Empfänger hat noch nicht bestätigt. Der Tooltip nennt das Relais und ab Firmware 2.8.3 den Weg: „per Funk gehört“ oder „nur über MQTT gehört, die Funk-Wiederholungen laufen weiter“; im zweiten Fall kann später trotzdem ein MAX_RETRANSMIT folgen
    * **✓✓ grün, bestätigt** – eine Bestätigung (ACK) des Empfängers ist angekommen. Eine solche Bestätigung reist in der Regel mit dem Kanalschlüssel verschlüsselt und ist nicht gegen Fälschung gesichert: Wer den Kanalschlüssel kennt, könnte sie vortäuschen. Bei Empfängern mit Firmware vor 2.8.1 gibt es nichts Besseres
    * **✓✓🛡 grün, Zustellung belegt** – der Empfänger hat seiner Bestätigung einen Nachweis beigelegt, den nur er mit dem gemeinsamen Schlüssel der beiden Nodes erzeugen kann, und das eigene Funkgerät hat ihn geprüft. Das gibt es bei PKI-Direktnachrichten, wenn beide Nodes Firmware 2.8.1 oder neuer haben. Auf einem Weg über mehrere Hops kann eine früher gehörte Weiterleitung den Vorgang schon abgeschlossen haben; dann bleibt es beim grünen Doppelhaken, obwohl die Bestätigung echt war
    * **✓✓ grün, Nachweis nicht prüfbar** – der Bestätigung lag ein Nachweis bei, dem eigenen Funkgerät fehlt aber der Schlüssel des Empfängers, um ihn zu prüfen. Das zählt wie eine Bestätigung ohne Nachweis; der Tooltip nennt den Grund
    * **✓‼ rot, Nachweis ungültig** – der Bestätigung lag ein Nachweis bei, der nicht stimmt. Die Bestätigung ist möglicherweise gefälscht, und ob die Nachricht angekommen ist, ist nicht bekannt. Deshalb steht hier kein Doppelhaken. Das Funkgerät schließt den Vorgang trotzdem ab und wiederholt die Sendung nicht mehr; im Zweifel die Nachricht noch einmal senden
    * **⚠ nicht zugestellt** – der Tooltip nennt den Grund im Klartext, der Fehlername steht in Klammern dahinter, z. B. „Der Empfänger kennt deinen Schlüssel noch nicht. Dein Node hat ihm seine Node-Info nachgeschickt – einfach erneut senden. [PKI_UNKNOWN_PUBKEY]“ oder „… hat meist noch einen alten Schlüssel von dir [NO_CHANNEL]“ (diese beiden Antworten schickt der Empfänger ab Firmware 2.8.4 wieder; 2.8.0 bis 2.8.3 blieben stumm, die Nachricht endete dann mit MAX_RETRANSMIT)

    Auch die belegte Zustellung heißt nur: Das Funkgerät des Empfängers hat die Nachricht erhalten. Ob sie jemand gelesen hat, sagt kein Haken. Kanal-Nachrichten haben keinen einzelnen Empfänger, dort gilt schon die erste Weiterleitung als zugestellt. Die Antwort des Gegenübers erscheint im Tab; empfangene PKI-DMs entschlüsselt der Client selbst

5. **Extras:** Rechtsklick auf eine Nachricht → Emoji-Reaktion oder „Antworten“ (Zitat-Block); Texte sind markier- und kopierbar

**Typische Fehler:**

* *Kein 🔑 beim Ziel* → der öffentliche Schlüssel fehlt lokal: den Node einmal direkt empfangen oder per Rechtsklick „📥 Informationen anfordern → Benutzer-Info“ den Key ziehen (bei verschlüsselt empfangenen Nachrichten geht es auch über den 🔑-Button direkt an der Nachricht)
* *Kein ACK* → heißt nicht zwingend, dass die Nachricht nicht ankam: Auch die Bestätigung kann auf dem Rückweg verloren gehen. Sonst ist das Ziel gerade nicht erreichbar (mit [Traceroute](traceroute.md) testen) oder die Funkstrecke ausgelastet — kurz warten statt mehrfach senden (Airtime!)
* *Alte Konversation fehlt* → die Nachrichten-Datenbank ist standardmäßig aktiv; prüfen, ob sie in den Einstellungen („Nachrichten-Datenbank“) abgeschaltet wurde — ohne sie beginnt der Verlauf erst mit dem Verbinden

Eine Unterhaltung im DM-Fenster. Das Schloss an jeder Nachricht steht für die Verschlüsselung von Node zu Node, die beiden grünen Haken für die Bestätigung des Empfängers:
<img alt="Meshhessen Client – Direktnachrichten-Fenster mit verschlüsselter Unterhaltung, Schloss-Symbol und Zustell-Haken" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/dm-window-pki.png" />

## Kanäle verwalten

Der Tab **📡 Kanäle** listet alle belegten Kanal-Slots des verbundenen Geräts. Die Kopfzeile nennt, wie viele der 8 Slots belegt sind.

<img alt="Meshhessen Client – Kanäle-Tab: Slot, Name, Rolle, Art der Verschlüsselung, verdeckter Schlüssel mit Kopieren-Knopf, MQTT-Richtung und Positionsgenauigkeit je Kanal" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/channels-tab.png" />

| Spalte | Bedeutung |
|---|---|
| **Slot** | Platz des Kanals im Gerät, 0 bis 7. Der primäre Kanal ist grün. |
| **Name** | Kanalname. 🛡 markiert einen Kanal mit AEAD-Verschlüsselung. |
| **Rolle** | Primär oder Sekundär. |
| **Verschlüsselung** | Art des Schlüssels, siehe unten. |
| **Schlüssel (PSK)** | Standardmäßig verdeckt. Der Knopf daneben kopiert den Schlüssel in die Zwischenablage. |
| **MQTT** | Uplink leitet Empfangenes an den MQTT-Broker weiter, Downlink sendet Nachrichten vom Broker ins Mesh. Aktive Richtungen sind grün. |
| **Position** | Wie genau das Gerät seine Position auf diesem Kanal teilt: „Aus“, „Genau“ oder der Radius, auf den die Position verwischt wird. |
| **Nachrichten** | „Leeren …“ löscht die gespeicherten Nachrichten dieses Kanals, mit Zeitraum-Dialog. |

Die Spalte „Verschlüsselung“ unterscheidet:

* **🔒 AES-256 / AES-128** – eigener Schlüssel mit 32 oder 16 Byte.
* **🔑 Öffentlicher Standardschlüssel** – der Schlüssel `AQ==`, den jedes Meshtastic-Gerät kennt. Jeder in Reichweite kann mitlesen.
* **🔗 Schlüssel des Primärkanals** – ein sekundärer Kanal ohne eigenen Schlüssel. Das Gerät verschlüsselt ihn mit dem Schlüssel des primären Kanals.
* **🔓 Unverschlüsselt** – die Verschlüsselung ist abgeschaltet.

**Schlüssel anzeigen** rechts oben blendet die Schlüssel im Klartext ein. Der Haken ist nach jedem Start aus, damit ein Screenshot oder ein Blick über die Schulter keinen Schlüssel verrät. Kopieren geht in beiden Fällen, auch per Rechtsklick → „PSK kopieren“.

**Aus Liste…** öffnet die Liste bekannter Community-Kanäle, nach Region filterbar und mit Suche über Name, Region und Bemerkung. Jede Zeile zeigt Art der Verschlüsselung und ob die Liste MQTT für den Kanal empfiehlt. Kanäle, die das Gerät schon hat, sind grün markiert und lassen sich nicht doppelt hinzufügen. Ein Doppelklick fügt den Kanal hinzu. Die Liste kommt aktuell von GitHub; ohne Internet nimmt der Client die mitgelieferte.

<img alt="Meshhessen Client – Kanäle aus Liste: Community-Kanäle mit Region, Art der Verschlüsselung, MQTT-Empfehlung und Markierung der Kanäle, die das Gerät schon hat" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/channels-from-list.png" />

Unter der Liste stehen **Kanal hinzufügen** (Name und Schlüssel selbst eingeben), **Bearbeiten…**, **Kanal löschen**, **Aus Liste…** (Kanal-Browser mit bekannten Community-Kanälen), **Teilen…**, **Importieren…** und **Mesh-Hessen Kanal hinzufügen** (schreibt das Mesh-Hessen-Profil in einem Schritt). Rolle, MQTT-Richtung und Positionsgenauigkeit eines Kanals ändert die [Node-Konfiguration](node-verwaltung.md) unter „Kanäle“.

### Kanal bearbeiten

Ein Doppelklick auf einen Kanal oder **Bearbeiten…** öffnet Name, Schlüssel und die MQTT-Richtung. Für den Schlüssel gibt es eine Auswahl: eigener Schlüssel mit „Erzeugen“, der öffentliche Standardschlüssel, der Schlüssel des Primärkanals oder keine Verschlüsselung. „Keine Verschlüsselung“ ist eine eigene Auswahl mit Warnung, ein leeres Feld reicht dafür nicht. Positionsgenauigkeit und die übrigen Einstellungen des Kanals bleiben beim Bearbeiten erhalten.

Beim **Primärkanal** fragt der Client noch einmal nach, sobald Name oder Schlüssel sich ändern: Alle anderen Teilnehmer müssen dieselbe Änderung machen, sonst hört man sich nicht mehr. Ein Kanalname darf höchstens 11 Byte lang sein, Umlaute zählen doppelt. Ein längerer Name wird abgelehnt und nicht gekürzt.

Ein Kanal ist Name plus Schlüssel. Zwei Kanäle mit demselben Schlüssel und verschiedenen Namen sind auf der Luft verschiedene Kanäle, und der Client behandelt sie auch so.

### Kanäle teilen und einlesen

**Teilen…** zeigt die gewählten Kanäle als Link und als QR-Code, im Format der Meshtastic-Apps. „Link kopieren“ und „Bild speichern“ geben beides weiter.

<img alt="Meshhessen Client – Kanäle teilen: Auswahl der Kanäle, QR-Code, Link und der Hinweis, dass der Link die Kanalschlüssel enthält" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/channels-share.png" />

!!! warning "Der Link enthält die Schlüssel"
    Wer den Link oder den QR-Code hat, kann auf diesen Kanälen mitlesen und schreiben. Nur an Leute weitergeben, die mitmachen sollen.

Ohne den Primärkanal entsteht ein Link, der beim Empfänger nur Kanäle hinzufügt. Mit dem Primärkanal enthält der Link auch die LoRa-Einstellungen, also Region und Modem-Preset.

**Importieren…** nimmt einen eingefügten Link oder das Bild eines QR-Codes aus einer Datei. Eine Kamera braucht es nicht. Bevor etwas geschrieben wird, zeigt der Client, was der Link enthält: Kanalnamen, die Art des Schlüssels und die LoRa-Einstellungen. Den Schlüssel selbst zeigt er nicht.

<img alt="Meshhessen Client – Kanäle importieren: eingefügter Link, Inhalt des Links, Auswahl Hinzufügen oder Ersetzen und die Vorschau, welcher Kanal auf welchen Platz kommt" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/channels-import.png" />

* **Hinzufügen** hängt die Kanäle, die das Gerät noch nicht hat, an freie Plätze an. Primärkanal und LoRa-Einstellungen bleiben unberührt.
* **Ersetzen** überschreibt die ganze Kanalliste. Der erste Kanal des Links wird Primärkanal. Die LoRa-Einstellungen übernimmt der Client nur, wenn der Haken dafür gesetzt ist. Vor dem Schreiben fragt er noch einmal nach und nennt, was verloren geht.

Das Gerät hat acht Plätze. Passt nicht alles hinein, sagt die Vorschau, was wegbleibt. Nach dem Schreiben startet das Gerät neu, und der Client verbindet sich wieder.

## Screenshots

Nachrichtenansicht mit Kanal-Chat und Direktnachrichten:
<img width="1443" height="813" alt="Meshhessen Client – Meshtastic Nachrichten, Kanal-Chat und Direktnachrichten (DM) unter Windows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/new-chat-layout.png" />

Alert Bell / SOS-Notruf Anzeige:
<img width="1446" height="816" alt="Meshhessen Client – Alert Bell SOS-Notruf Signalisierung für Meshtastic-Geräte unter Windows" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/alert_bell.png" />
