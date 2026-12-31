# Changelog

Alle nennenswerten Änderungen an diesem Projekt werden in dieser Datei dokumentiert.

Das Format basiert auf [Keep a Changelog](https://keepachangelog.com/de/1.0.0/),
und dieses Projekt folgt [Semantic Versioning](https://semver.org/lang/de/).

---

## [Unreleased]

Drei Runden in einem Stand.

Die erste galt den Einstellungen des Nodes: Kartenreporting, MQTT-Verbindungstest, privater Schlüssel und eine vollständige Wiederherstellung auf ein anderes Gerät. Schlüsseländerung, Backup und vollständige Wiederherstellung sind an einem RAK3312 mit Firmware 2.8.3 durchgespielt, der Verbindungstest zusätzlich an einem Heltec V3 mit Firmware 2.7.21.

Die zweite galt dem Telemetrie-Fenster (#132): Anzeige beim Laden, aktuelle Werte und kleine Plots.

Die dritte ist ein Abgleich des ganzen Clients mit Firmware 2.8.3 und der Meshtastic-App. Sie hat Stellen gefunden, an denen der Client etwas anderes schrieb, als er zeigte, Eingaben stillschweigend verwarf oder eine Einstellung fehlte, die die Firmware braucht. Dazu kommen neue Funktionen: Kanäle teilen und einlesen, Nachrichtensuche, Stummschalten, Geräteaktionen, alle Module in der Fernverwaltung und Genauigkeitskreise auf der Karte.

An Hardware geprüft ist aus der dritten Runde: Speichern ohne Änderung an RAK3312 (2.8.3) und Heltec V3 (2.7.21), eine einzelne Änderung mit Rücklesen und Zurückstellen am RAK, Neustart über das Geräte-Menü, Kanal einlesen, bearbeiten und löschen am RAK, der Zeitabgleich an beiden. Fernverwaltung und das Einstellungsfenster für entfernte Nodes sind gegen einen nachgebauten Node am selben PC geprüft, nicht über Funk: Beide Testgeräte senden nicht. Alles Übrige ist durch Tests abgesichert.

### 🐛 Fehlerbehebungen

- **Akkustand beim Laden nicht sichtbar (#132):** Solange ein Node lädt oder extern versorgt wird, meldet die Firmware keinen Ladestand, sondern den Wert 101. Kopfzeile und Telemetrie-Fenster zeigten dann nur den Stecker. Jetzt steht neben dem Stecker die Spannung, die der Node weiter misst. Der Tooltip der Kopfzeile und der Tab „Power“ nennen dazu einen aus der Spannung geschätzten Ladestand, als Schätzung gekennzeichnet.
- **„Batterie Ø“ lag zu hoch:** Der Wert 101 zählte als Prozentwert in die Durchschnitte. Messungen beim Laden bleiben jetzt draußen, ihr Anteil steht in der neuen Zeile „Am Netz oder beim Laden“. Die Energie-LED des Fensters zeigt für einen Node am Netz Grün statt „keine Daten“.
- **Messwerte mit dem Wert 0 gingen verloren:** Umweltwerte wurden nur gespeichert, wenn sie ungleich null waren. Kein Regen, Windstille, Wind aus Nord, Dunkelheit, 0,0 °C oder trockener Boden fehlten deshalb in Tabelle, Plots und Dashboard. Die Felder sind im Protokoll optional, jetzt entscheidet, ob der Node den Wert gesendet hat. Dasselbe galt für einen Akku bei 0 %.
- **Sensorfelder, die gar nicht ankamen:** Infrarotlicht, Windflaute, die acht Analogeingänge eines ADS1x15 und die acht 1-Wire-Temperaturen wurden verworfen. Sie werden jetzt gespeichert und im Tab „Messwerte“ gezeigt, mit Plot.
- **Region konnte beim Speichern auf „Unset“ fallen:** Die Regionsliste der Node-Konfiguration endete bei SG_923. Hatte der Node eine der 19 neueren Regionen, etwa EU_866 oder EU_N_868, blieb die Auswahl leer und das nächste Speichern schrieb „Unset“. Der Node sendete dann nicht mehr. Die Liste ist vollständig.
- **Fernverwaltung schrieb falsche Regionen:** In der Regionsliste der Fernverwaltung fehlte LORA_24, alle Regionen danach trugen die Nummer ihres Vorgängers. „UA_433“ schrieb LORA_24, „SG_923“ schrieb MY_919. Die Liste folgt jetzt dem Protokoll.
- **Unbekannte Listenwerte wurden überschrieben:** Kannte eine Auswahlliste den Wert des Nodes nicht, stand dort der erste Eintrag und wurde beim nächsten Speichern geschrieben. Das betraf Region, Rolle, Displaytyp, Positionsgenauigkeit eines Kanals und weitere. Ein solcher Wert steht jetzt als Zahl in der Liste und bleibt beim Speichern erhalten.
- **Serielle Baudrate 921600 setzte 576000:** Der Eintrag trug die Nummer der falschen Baudrate. Beide Raten stehen jetzt richtig in der Liste.
- **MQTT und Besitzer nach einem Lade-Timeout:** Antwortete der Node beim Öffnen der Node-Konfiguration nicht auf diese beiden Abschnitte, schrieb „Speichern“ leere Werte: Server, Zugangsdaten und Root-Topic waren weg. Abschnitte, die nicht geladen wurden, schreibt der Client jetzt nicht, wie bei allen anderen schon.
- **Einstellungsdatei beim Start überschrieben:** Mit „DMs im Hauptfenster“ schrieb jeder Start eine Datei mit Standardwerten, bevor die geladenen Einstellungen übernommen waren. Im Speicher stimmten sie, die Datei wurde beim nächsten Speichern repariert. Ein Absturz dazwischen hätte Notizen, Farben, Favoriten und das Kiosk-Passwort gekostet.
- **Kartenreporting meldete nichts:** Der Client setzte nur „Kartenreporting“, nicht die Einwilligung `should_report_location`. Ohne sie sendet die Firmware seit 2.6.8 keine Kartenmeldung. Ein hier eingerichteter Node erschien auf keiner Karte. Ist das Kartenreporting angehakt und die Einwilligung nicht, speichert der Client jetzt nichts und sagt warum.
- **Privater Schlüssel ließ sich nicht ändern:** Das Feld zeigte den Schlüssel als Base64, beim Speichern wurden aber 64 Hex-Ziffern erwartet. Ein Schlüssel in der angezeigten Form wurde ohne Meldung übergangen. Der Client liest jetzt beide Formen, lehnt Text ab, der kein Schlüssel ist, und fragt vor dem Speichern nach. Der neue Schlüssel geht mit seinem passenden öffentlichen Schlüssel an den Node: Firmware 2.8 behält sonst den alten öffentlichen Schlüssel neben dem neuen privaten.
- **Veralteter Hinweis beim Proxy:** Die Beschreibung von „Proxy to Client“ behauptete, der Client unterstütze den Proxy nicht. Er tut es seit Längerem.
- **Node-Einstellungen:** Speichern schreibt nur noch die Seiten, auf denen etwas geändert wurde, jede davon vollständig. Ein Rollenwechsel überschreibt damit nicht mehr die Werte, die die Firmware für die neue Rolle selbst setzt.
- **Node-Einstellungen:** Ohne Änderung wird nichts gesendet, und der Node startet nicht neu.
- **Node-Einstellungen:** Zahlenfelder: Eine Eingabe, die sich nicht lesen lässt oder außerhalb des erlaubten Bereichs liegt, wurde bisher als 0 gespeichert. Jetzt bricht das Speichern vorher ab und nennt Feld und erlaubten Bereich.
- **Node-Einstellungen:** Dezimalzahlen (Override-Frequenz, ADC-Faktor, Koordinaten) werden mit Komma und mit Punkt richtig gelesen. Auf einem deutschen Windows wurde „869.525“ bisher zu 869525.
- **Node-Einstellungen:** Override-Frequenz und ADC-Faktor wurden gerundet angezeigt und gerundet zurückgeschrieben (869,4625 wurde zu 869,463).
- **Node-Einstellungen:** Zeitangaben wie „5 Stunden“ oder „1h30“ wurden falsch oder als 0 übernommen. Erlaubt sind 90, 90s, 15m, 1h30m, 1,5h, 2d; alles andere wird abgelehnt. Der Wert „nie“ der Firmware erscheint als Wort.
- **Node-Einstellungen:** Ein Tippfehler in einem Admin-Schlüssel hat den Schlüssel beim Speichern gelöscht. Jetzt wird das Speichern abgebrochen.
- **Node-Einstellungen:** Zu lange Texte (MQTT-Server, Benutzer, Passwort, Root-Topic, NTP, Zeitzone, Namen) werden vor dem Senden abgelehnt. Der Node verwarf sonst die ganze Seite ohne Meldung.
- **Node-Einstellungen:** Feste Position: Koordinaten werden nur gesendet, wenn sie geändert wurden. Wird der Haken entfernt, löscht der Node die feste Position wirklich. Ein Haken ohne Koordinaten wird abgelehnt.
- **Node-Einstellungen:** Bricht das Speichern mittendrin ab, bleibt der Node nicht mehr in einem offenen Bearbeitungszustand: Der Client schließt ab und sagt, welche Seiten geschrieben wurden.
- **Node-Einstellungen:** Bluetooth-PIN mit führenden Nullen wird vollständig angezeigt.
- **Node-Einstellungen:** Viele Hilfetexte stimmten nicht mit der Firmware überein und sind berichtigt (Display-Timeout, NodeInfo-Intervall, Positions-Intervall, Schlafzeiten, Paxcounter, Range Test, serieller Modus, lizenzierter Betrieb, „nicht erreichbar“).
- **Node-Einstellungen:** Nach dem Laden nennt die Statuszeile die Seiten, die nicht geantwortet haben.
- **Fernverwaltung:** Antworten werden ihrer Anfrage zugeordnet. Eine verspätete Antwort landet nicht mehr im nächsten Reiter oder beim falschen Kanal.
- **Fernverwaltung:** Ein Abschnitt, der nicht gelesen werden konnte, wird als solcher angezeigt (mit Grund und „Erneut versuchen“), ist gesperrt und wird nicht gespeichert. Bisher standen dort Vorgabewerte, die beim Speichern auf den Node geschrieben wurden.
- **Fernverwaltung:** „Speichern“ schreibt nur noch die Abschnitte, die geändert wurden. Ohne Änderung wird nichts gesendet und der Node startet nicht neu.
- **Fernverwaltung:** Zahlenfelder, Koordinaten und Admin-Schlüssel werden vor dem Senden geprüft. Ein Tippfehler im Admin-Schlüssel löscht den Schlüssel nicht mehr.
- **Fernverwaltung:** Ein Modem-Preset, das die Region nicht erlaubt, wird abgelehnt. Bisher verwarf der Node die LoRa-Einstellung stillschweigend, während der Client „gespeichert“ meldete.
- **Fernverwaltung:** Der Sitzungsschlüssel wird vor Speichern, Neustart, Herunterfahren, Zurücksetzen und Favoriten erneuert, wenn er zu alt ist. Bisher konnten solche Befehle mit abgelaufenem Schlüssel verloren gehen.
- **Fernverwaltung:** Nach einem Verbindungsabbruch des Clients bleibt das Fenster benutzbar und sagt, was neu gelesen werden muss. Bisher konnten Klicks den Client beenden.
- **Fernverwaltung:** Die Texte „0 = nie“ beim NodeInfo-Intervall und beim Display-Timeout stimmten nicht und sind korrigiert.
- **Zeitabgleich:** Uhrzeit setzen überschreibt die Position des Nodes nicht mehr und funktioniert auch bei fester Position (ab Firmware 2.5 über den dafür vorgesehenen Befehl).
- **Traceroute:** Ein Traceroute, den ein anderer Node zu dir schickt, wird nicht mehr als eigenes Traceroute-Ergebnis gespeichert. Dadurch entstanden falsche Funkstrecken ("hört uns direkt").
- **Traceroute:** Nachrichten, Reaktionen, Traceroutes, Anfragen, Wegpunkte und Fernwartung verwenden jetzt das Hop-Limit, das am Node eingestellt ist, statt fest 7 (Wegpunkte 3).
- **Hop-Limit:** Die automatische Anfrage nach Benutzer-Infos unbekannter Absender erreichte nur direkte Nachbarn. Sie geht jetzt mit dem Hop-Limit des Nodes raus.
- **Wegpunkte:** Gesperrte Wegpunkte können nur noch von dem Node geändert oder gelöscht werden, für den sie gesperrt sind. Der Client schickt für fremde gesperrte Wegpunkte keine Löschung mehr und erhält die Sperre beim Senden.
- **Senden:** Lehnt der Node ein Paket schon bei der Übergabe ab (Senden abgeschaltet, Region nicht gesetzt, Sendewarteschlange voll), wird es nicht mehr als gesendet angezeigt.
- **Wegpunkte:** Eine vom Node abgelehnte Reaktion oder ein abgelehnter Wegpunkt (zu viele Pakete in kurzer Zeit) wird gemeldet.
- **Verbindung:** Startet der Node während des Verbindungsaufbaus neu, fragt der Client die Konfiguration erneut ab, statt 15 Sekunden zu warten. Ein Neustart bei bestehender serieller Verbindung führt zum sauberen Neuverbinden.
- **Kanäle:** Ein Akkustand von 0 % und die Kanalauslastung aus den Funk-Statistiken gehen nicht mehr verloren.
- **Zeitabgleich:** Der Sync-Schwellwert galt nur bis zur ersten Verbindung, danach immer 300 Sekunden.
- **Einstellungen:** Mehrzeilige Node-Notizen wurden nach einem Neustart abgeschnitten und konnten Einstellungen überschreiben.
- **Einstellungen:** Schlug das Speichern der Einstellungen fehl, meldete der Client trotzdem „gespeichert“. Jetzt sagt er es, und die alte Datei bleibt unversehrt.
- **Einstellungen:** Eine nicht lesbare Einstellungsdatei wurde beim nächsten Speichern mit Standardwerten überschrieben. Jetzt bleibt eine Kopie erhalten.
- **Kiosk:** Im gesperrten Kiosk-Modus hob ein Speichern die Admin-Sperre des Virtual Node auf.
- **Karte:** Ein geleertes Tile-Server-Feld wurde bei jedem Kartenstil durch die OSM-Standardadresse ersetzt.
- **Kiosk:** Das Kiosk-Passwort wurde von „Einstellungen speichern“ nicht übernommen. Der Kiosk-Modus konnte ohne Passwort eingeschaltet bleiben.
- **Einstellungen:** Die Auswahl „Signalfarben“ in der Node-Liste ging beim Neustart teilweise verloren.
- **Einstellungen:** Einstellungen einer neueren Version gingen verloren, sobald eine ältere Version speicherte.
- **Kanäle:** Kanalliste: Zwei Einträge mit demselben Schlüssel blockierten sich gegenseitig. Ein Kanal ist Name plus Schlüssel.
- **Kanäle:** Zu lange Kanalnamen werden abgelehnt statt stillschweigend gekürzt.
- **Node-Einstellungen:** Die Hinweise zu einem nicht abgeschlossenen Speichern nannten die falsche Firmware-Version und ein Verhalten, das es so nicht gibt.

### ✨ Neu

- **Aktuelle Werte im Telemetrie-Fenster (#132):** Die Tabs Signal, Power, Airtime und Routing zeigen oben den jüngsten Wert mit Zeitpunkt und Alter, unabhängig vom gewählten Zeitraum. Bisher standen dort nur Durchschnitte. Die Werte frischen sich bei offenem Fenster zweimal pro Minute auf.
- **Kleine Plots im Telemetrie-Fenster:** Jeder Tab zeigt den Verlauf seiner Messwerte als kleine Plots, der Tab „Messwerte“ je Gruppe. Einen Plot gibt es nur für Werte, die der Node wirklich gemeldet hat, bei jedem Sensor, auch Strahlung, Bodenfeuchte oder Strom-Messkanäle. Die Linie bricht ab, wo der Node länger schwieg. Die Maus zeigt Wert und Uhrzeit, ein Klick öffnet den großen Plot mit diesem Messwert und demselben Zeitraum. Der große Plot nimmt dafür auch Sensorwerte und die Paketraten der LocalStats an.
- **MQTT-Verbindungstest:** Auf der Seite „MQTT“ der Node-Konfiguration prüft „Verbindung testen“ den Broker von diesem PC aus mit den Werten des Formulars, auch mit ungespeicherten: Name, Port, TLS und Anmeldung. Jeder Schritt, der scheitert, wird benannt. Bei Erfolg fragt der Test ein Abo auf das Root-Topic an und zeigt, ob der Broker es erlaubt. Mit „Proxy to Client“ ist das der Weg der Daten, dazu kommt der Stand des Proxys im Client. Ohne Proxy wird der Node zusätzlich nach seinem eigenen Stand gefragt: WLAN oder Ethernet, Adresse, Signalstärke und ob seine MQTT-Verbindung steht. Der Test weist darauf hin, wenn MQTT nicht aktiviert ist oder kein Kanal Uplink oder Downlink hat. Er veröffentlicht nichts und sendet nichts ins Mesh.
- **Einwilligung zum Kartenreporting:** Unter „Kartenreporting“ steht jetzt die Einwilligung, die die Firmware seit 2.6.8 verlangt, mit dem Hinweis, welche Daten der Node veröffentlicht. Dazu kommt das Meldeintervall von einer Stunde bis drei Tagen.
- **Vollständige Wiederherstellung auf ein anderes Gerät:** Stammt ein Backup von einem anderen Node, fragt der Client, ob er alles übertragen soll, auch den privaten Schlüssel und die Admin-Schlüssel, oder nur die Einstellungen. Mit dem Schlüssel übernimmt das Gerät die Identität des ursprünglichen Nodes, ab Firmware 2.8.3 auch dessen Node-Nummer. Der Client sagt vorher, unter welcher Nummer sich das Gerät danach meldet.
- **Backup mit fester Position, Klingelton und Textbausteinen:** Die Koordinaten einer festen Position stehen nicht in der Konfiguration, sondern in der Node-Liste des Geräts. Sie stehen jetzt im Backup und werden mit zurückgeschrieben. Klingelton und Textbausteine fragt der Client beim Sichern vom Node ab. Wechselt bei der Wiederherstellung die Node-Nummer, schreibt der Client die Position nach dem Neustart, weil die Firmware sie beim Wechsel verwirft.
- **Node-Einstellungen:** Gerät: Neustart, Ausschalten, Werkseinstellungen (Konfiguration) und Werkseinstellungen (ganzes Gerät), jeweils mit Rückfrage.
- **Node-Einstellungen:** Telemetrie: Schalter „ins Mesh senden“ für Gerätewerte und Luftqualität, Anzeige auf dem Display, Gesundheitswerte. Firmware 2.8 sendet ohne diese Schalter nichts.
- **Node-Einstellungen:** LoRa: Bandbreite, Spreading Factor und Coding Rate, wenn kein Preset verwendet wird; Presets, die die Region nicht erlaubt, sind markiert; Frequenzkorrektur, LNA und Lüfter der Endstufe.
- **Node-Einstellungen:** Netzwerk: feste IPv4-Adresse, Mesh über UDP, IPv6.
- **Node-Einstellungen:** Position: Inhalt der Positionsmeldung (Höhe, DOP, Satelliten, Geschwindigkeit …).
- **Node-Einstellungen:** Gerät und Display: Summer-Modus, lange Node-Namen, Sprechblasen, Radar.
- **Node-Einstellungen:** Module: Klingelton, vordefinierte Nachrichten, Drehgeber-Pins, alle Ausgänge der externen Benachrichtigung, Server-Schalter für Store & Forward, Nachbarliste über LoRa, Traffic Management (Firmware 2.8).
- **Node-Einstellungen:** Module, die in der Firmware des Geräts fehlen, sind ausgegraut.
- **Fernverwaltung:** Zurücksetzen auf Werkseinstellungen (Einstellungen oder ganzes Gerät), mit deutlicher Rückfrage.
- **Fernverwaltung:** Nach dem Speichern steht dort, was geschrieben wurde, was unverändert blieb und was nicht gelesen war, und ob der Node neu startet.
- **Fernverwaltung:** Rückfrage, bevor der Amateurfunk-Betrieb eingeschaltet oder der eigene Admin-Schlüssel entfernt wird.
- **Paxcounter:** Paxcounter: Antworten und regelmäßige Meldungen werden angezeigt (Messwerte, Gruppe Umwelt: WLAN- und Bluetooth-Geräte) und als Verlauf gespeichert.
- **Kanäle:** Meldungen von Erkennungssensor, Alarm und Reichweitentest erscheinen als Nachrichten im Chat ihres Kanals. Ein Alarm löst die Alarmglocke aus.
- **Store & Forward:** Store & Forward: Der Client fragt einen bekannten Server nach dem Verbinden nach verpassten Nachrichten, wenn Store & Forward am eigenen Node eingeschaltet ist.
- **Verbindung:** Das Geräteprotokoll des Nodes wird über USB und Netzwerk auch nach dem Verbindungsaufbau mitgeschrieben (Geräte-Debug im Client an, "Debug-Log über API" am Node an).
- **Kanäle:** Kanäle lassen sich als Link und QR-Code teilen, für alle oder ausgewählte Kanäle. Der Hinweis, dass der Link die Schlüssel enthält, steht dabei.
- **Kanäle:** Kanäle lassen sich aus einem Link oder aus dem Bild eines QR-Codes übernehmen. Vor dem Schreiben zeigt der Client, was der Link enthält. Hinzufügen lässt Primärkanal und LoRa-Einstellungen unberührt, Ersetzen fragt nach und nennt, was verloren geht.
- **Kanäle:** Vorhandene Kanäle lassen sich bearbeiten: Name, Schlüssel, MQTT-Uplink und -Downlink. Positionsgenauigkeit und Moduleinstellungen bleiben erhalten.
- **Kanäle:** Suche über alle gespeicherten Nachrichten (Kanäle und Direktnachrichten), auch mit Strg+F. Ein Klick auf einen Treffer öffnet das Gespräch an dieser Stelle.
- **Kanäle:** Kanäle und DM-Partner lassen sich stummschalten: für 8 Stunden, eine Woche oder dauerhaft. Ein Alarm 🔔 kommt weiter durch.
- **Store & Forward:** Schaltfläche „Verpasste Nachrichten holen“ fragt einen Store-&-Forward-Server nach dem Verlauf.
- **Nachrichten:** Nodes, die keine Direktnachrichten lesen, sind in der Node-Liste markiert. Vor einer DM an sie fragt der Client nach.
- **Karte:** Genauigkeitskreise als eigene Ebene im Ebenen-Menü, standardmäßig aus.
- **Fernverwaltung:** „Alle Einstellungen und Module…“ öffnet das vollständige Einstellungsfenster für den entfernten Node, mit Energie, allen Modulen, Klingelton, vordefinierten Nachrichten und den MQTT-Schaltern der Kanäle.
- **Node-Einstellungen:** Das Fenster zeigt deutlich, welcher Node bearbeitet wird und dass es nicht der eigene ist.
- **Fernverwaltung:** Entfernte Nodes werden seitenweise gelesen: Eine Seite wird erst abgefragt, wenn sie geöffnet wird. „Alle Seiten lesen“ holt alles auf einmal.
- **Node-Einstellungen:** Über jeder Seite steht, ob sie gelesen ist, gerade gelesen wird oder nicht gelesen werden konnte, mit Grund und „Erneut versuchen“.
- **Node-Einstellungen:** Lizenzierter Betrieb am eigenen Node wird mit Rufzeichen eingeschaltet, wie in der Meshtastic-App.
- **Node-Einstellungen:** LoRa: Ein Frequenz-Slot, den es in der Region mit dem gewählten Preset nicht gibt, wird vor dem Speichern abgelehnt.

### 🔧 Geändert

- **Karte:** Der Client merkt sich die Positionsgenauigkeit eines Nodes über Neustarts hinweg. Die Node-Liste des Geräts liefert sie nicht mit, die Genauigkeitskreise blieben sonst nach jedem Verbinden zunächst leer.
- **Mesh-Hessen-Profil:** Der Kanal gilt als vorhanden, wenn Name und Schlüssel stimmen. Bisher reichte der Schlüssel.
- **Info-Tab:** ZXing.Net ist als Komponente genannt, die Bibliothek für die QR-Codes.
- **Genauigkeit der Kartenmeldung:** Die Liste bietet nur noch die vier Stufen an, die die Firmware annimmt, von ~5.7km bis ~720m. Jeden anderen Wert ersetzt die Firmware stillschweigend durch ~1.4km.
- **MQTT-Proxy:** Ist kein Server eingetragen, nimmt der Proxy wie die Firmware den öffentlichen Broker mit dessen öffentlichen Zugangsdaten. Proxy und Verbindungstest lesen das Adressfeld an einer Stelle.
- **Schlüssel und Sicherheitsabschnitt wandern zuletzt:** Bei der Wiederherstellung wird der Sicherheitsabschnitt als letzter Schritt vor dem Abschluss geschrieben, zusammen mit dem öffentlichen Schlüssel, der zum privaten gehört. So wechselt die Identität erst beim Neustart und nicht mitten in der Übertragung.
- **Node-Einstellungen:** Lizenzierter Betrieb, Managed Mode und Router-Rollen fragen vor dem Speichern nach und sagen, was die Firmware dabei tut. Managed Mode ohne Admin-Schlüssel wird abgelehnt.
- **Node-Einstellungen:** Veraltete Einträge (REPEATER, ROUTER_CLIENT, ALL_SKIP_DECODING, UA_868, CODEC2_700/700B, MQTT-JSON, „Kompass nach Norden“) sind als veraltet gekennzeichnet.
- **Node-Einstellungen:** Abgeschaltete Kanäle lassen sich in der Kanalliste der Node-Einstellungen nicht mehr ankreuzen.
- **Fernverwaltung:** Rollen und Display-Typen zeigen alle Werte der Firmware unter ihrem Protokollnamen; veraltete sind markiert.
- **Fernverwaltung:** „Herunterfahren“ gibt es nur bei Geräten, die das können; die Rückfrage sagt, dass der Node danach von Hand eingeschaltet werden muss.
- **Fernverwaltung:** Geschriebene Abschnitte müssen neu gelesen werden, bevor sie weiter bearbeitet werden.
- **Fernverwaltung:** Die Schalter „Serielle Konsole“, „Debug-Logging“ (Reiter Gerät) und „Access-Point-Modus“ sind entfernt. Sie hatten keine Wirkung; die ersten beiden stehen im Reiter Sicherheit.
- **Fernverwaltung:** „Alles laden“ hält beim ersten Abschnitt an, der nicht antwortet, und fragt, ob es weitergehen soll.
- **Kanäle:** Anfragen an Nodes, die nur der Node selbst kennt, gehen auf dem Kanal raus, auf dem er sie zuletzt gehört hat.
- **Kanäle:** „Keine Verschlüsselung“ ist beim Anlegen eines Kanals eine eigene Auswahl mit Warnung.
- **Nachrichten:** Design, Textgröße, Kachelansicht und „verschlüsselte Nachrichten anzeigen“ werden sofort gespeichert. Die Markierung „ungespeichert“ erscheint nur noch für Einstellungen, die wirklich auf „Speichern“ warten.
- **Einstellungen:** Beim Beenden fragt der Client, wenn Einstellungen noch nicht gespeichert sind.
- **Einstellungen:** Bei den Aufbewahrungszeiten steht jetzt, dass erst beim Programmstart aufgeräumt wird.
- **Einstellungen:** Zahlenfelder zeigen nach dem Speichern den Wert, der wirklich gilt. Korrigierte Eingaben werden genannt.
- **Zeitabgleich:** Der Sync-Schwellwert nimmt 0 für „kein Drift-Check“, sonst 60 bis 86400 Sekunden.
- **Node-Einstellungen:** Nach einem Neustart des Nodes arbeitet das offene Fenster mit der neuen Verbindung weiter und bietet „Neu lesen“ an. Bisher schlug ein zweites Speichern fehl.
- **Node-Einstellungen:** Ohne Verbindung sind Speichern und die Geräteaktionen gesperrt; die Eingaben bleiben stehen.
- **Node-Einstellungen:** Das Fenster und das Einstellungsfenster senden nie gleichzeitig. Was eines schreibt, muss das andere neu lesen.

### 📖 Handbuch und Doku

- **Node-Verwaltung, dritte Runde:** Neue Abschnitte zum Speichern, zur Eingabeprüfung, zu den Geräteaktionen, zur Telemetrie ab Firmware 2.8, zu den Rückfragen bei riskanten Einstellungen und zum Einstellungsfenster für entfernte Nodes, mit sechs Bildern. Der Satz, der Ziel-Node starte „bei Bedarf“ neu, ist berichtigt.
- **Nachrichten und Karte:** Kanal bearbeiten, Kanäle teilen und einlesen, Suche, Stummschalten, verpasste Nachrichten holen, Genauigkeitskreise und gesperrte Wegpunkte, mit vier Bildern.
- **Telemetrie und Messwerte:** Das Telemetrie-Fenster ist um „Aktuell“, die kleinen Plots und den Zustand beim Laden ergänzt, mit zwei Bildern. Das Kapitel Messwerte erklärt, warum es beim Laden keinen Prozentwert gibt und was die Schätzung taugt.
- **Node-Verwaltung:** Neue Abschnitte „MQTT-Verbindung testen“, „Kartenreporting braucht zwei Haken“, „Privaten Schlüssel ändern“ und „Backup auf ein anderes Gerät übertragen“, mit drei Bildern.

### 🧪 Tests

- **427 Tests aus der dritten Runde**, zusammen 1600, grün mit deutscher und englischer Systemsprache: jede Seite der Node-Konfiguration schreibt bei einer Änderung genau ihren vollständigen Abschnitt und ohne Änderung nichts, Eingabeprüfung für Zahlen, Zeiten, Dezimaltrenner und Textlängen, Zuordnung der Fernverwaltungs-Antworten, Alter des Sitzungsschlüssels, das Einstellungsfenster gegen einen nachgestellten entfernten Node, Traceroute-Anfragen, Zeitabgleich, Hop-Limit, Paxcounter, Wegpunkt-Sperre, Verlauf vom Store-and-Forward-Server, Kanal-Links gegen von Hand gebaute Bytes, QR-Code hin und zurück, Suche mit Sonderzeichen, Ablauf der Stummschaltung, die Einstellungsdatei bei Schreib- und Lesefehlern und die Verdrahtung der Pakete untereinander.
- **34 Tests aus der zweiten Runde**, zusammen 1173: Anzeige am Ladegerät und die Schätzung aus der Spannung, jüngste Werte je Messwert, Durchschnitte ohne die Lade-Kennung, Lücken, Ausdünnen und Zeiger der kleinen Plots, Plots nur für gemeldete Sensorwerte, das Telemetrie-Fenster mit und ohne Daten, der große Plot mit vorgewähltem Messwert, gemeldete Nullwerte und jedes Feld der Umweltdaten. Dazu die Auswahllisten der Node-Konfiguration gegen die Protokolldefinition: Regionen in beiden Fenstern, Baudraten und der Erhalt unbekannter Werte.
- **58 neue Tests** aus der Runde zu den Einstellungen: Schlüssel als Base64 und Hex, der abgeleitete öffentliche Schlüssel gegen den Prüfwert aus RFC 7748, die beiden Schalter der Kartenmeldung bis auf die Leitung, das Adressfeld des Brokers, der Verbindungstest gegen einen kleinen Broker im Test mit angenommener und abgelehnter Anmeldung, abgelehntem Abo, geschlossenem Port, stummem Port und nicht auflösbarem Namen, jede Zeile des Testergebnisses, die Abfragen an den Node, Inhalt des Backups und die Reihenfolge der Wiederherstellung.

---

## [1.7.4.5] - 2026-12-27

Drei Stränge in einer Version. Das Mesh Observatory zeigt das beobachtete Mesh als Karte, mit Ausfallsimulation, Funkversorgung und Planung. Der Client bekommt ein wählbares Farbschema mit fünf Designs, eine einstellbare Schriftgröße und ein Farbvokabular, dem jedes Fenster folgt. Dazu kommt die dritte fachliche Durchsicht von außen, diesmal mit dem Blick auf die Funkdiagnose. Drei Regeln ziehen sich durch die Änderungen: Ein fehlender Messwert ist kein guter Messwert. Eine ausgefallene Strecke darf nicht aus der Bewertung verschwinden. Ein kritischer Einzelzustand darf nicht in einem guten Mittelwert untergehen.

### 🐛 Fehlerbehebungen

- **Deutsche Texte in der englischen Oberfläche:** 215 Texte standen fest in Fenstern oder im Code und blieben beim Wechsel der Sprache stehen, die meisten deutsch. Betroffen waren vor allem Meldungen des Hauptfensters, der Dialog zum Schlüsselkonflikt, das Plot-Fenster, die Kachel-Downloader mit den Bundesländern, der Mesh-Hessen-Profildialog und Statuszeilen des MQTT-Proxys. Sie liegen jetzt in beiden Sprachdateien. Namen aus dem Meshtastic-Protokoll wie Rollen, Regionen und Presets bleiben unübersetzt. In der deutschen Oberfläche heißt es nun „Seriell“ statt „Serial“, „WLAN“ statt „WiFi“ und „Ohne Duplikate“ statt „Dedupe“.
- **Mehrzeilige Texte ohne Zeilenumbruch:** 24 Texte mit Absätzen oder Aufzählungen standen als ein Block da, weil ihre Umbrüche beim Laden verloren gingen. Am deutlichsten war das im ersten Schritt des T-Deck-Assistenten, dazu in Tooltips der Netz-Leiste und in der Zusammenfassung vor dem Wiederherstellen einer Konfiguration.
- **Statuszeile beim Start auf Deutsch:** Der Pfad der Log-Datei erschien in der Statuszeile, bevor die Sprache gesetzt war, in der englischen Oberfläche also als „Log-Datei:“.
- **Positionsauswahl hieß „Höhenprofil“:** Das Fenster, in dem man für die Positionsschätzung einen Punkt auf der Karte wählt, trug den Titel des Streckenprofils.
- **Verbinden-Knopf bei schmalem Fenster abgeschnitten:** Die obere Leiste des Hauptfensters schnitt ihren linken Teil ab, sobald beide Teile nicht mehr nebeneinander passten. Der linke Teil endet mit dem Knopf zum Verbinden und Trennen. Die Leiste bricht jetzt in zwei Zeilen um. Aufgefallen ist das mit der größeren Schrift. Bei 150 % ist der linke Teil allein breiter als ein Fenster in Standardbreite; er bricht deshalb auch in sich um, das Kürzel des Nodes hinter dem Knopf rutscht in die nächste Zeile.
- **Nachrichten aus dem Verlauf ohne Node-Farbe:** Eine aus der Datenbank geladene Nachricht trug die Farbe, die beim Speichern galt. Wer einem Node später eine Farbe gab, sah sie in alten Nachrichten erst nach dem nächsten NodeInfo dieses Nodes. Beim Laden gilt jetzt die aktuelle Farbe.
- **Mesh Health blieb bei ausgefallenem Empfang grün:** Ein Funkgerät, das nichts mehr hört, hat einen leeren Kanal, keine fehlerhaften Pakete und wenig eigene Sendezeit. Das gewichtete Mittel kam so noch auf rund 75 %. Drei Zustände gehen jetzt vor: ausgefallener Empfang und Sendezeit an der Duty-Cycle-Grenze machen die LED rot, eine überlaufende Sendewarteschlange mindestens gelb. In der Leiste steht dann ein ⚠ hinter dem Wert, der Tooltip beginnt mit dem Zustand. Der Wert selbst bleibt als Vergleichszahl unverändert.
- **Verstummte Nachbarn verschwanden aus der Bewertung:** Ein Nachbar, der gar nicht mehr gehört wird, liefert keinen SNR-Trend und fiel aus der NB-LED heraus. Die Leiste sah nach seinem Ausfall besser aus als vorher. Regelmäßige Nachbarn, von denen 24 Stunden lang nichts kam, meldet die NB-LED jetzt als „Funkkontakt verloren“: gelb, ab zwei oder mehr als einem Viertel rot, längstens sieben Tage nach dem letzten Empfang.
- **„Seltener gehört“ rechnete nur mit Anteilen:** Verlor die eigene Empfangsanlage bei allen Nachbarn gleich viele Pakete, behielt jeder seinen Anteil, und nichts fiel auf. Der Client rechnet jetzt mit Empfängen je Stunde, in der er zugehört hat. Werden alle Nachbarn zusammen seltener gehört, meldet er das einmal als gemeinsamen Rückgang und lastet es nicht jedem einzeln an. Stunden ohne Aufzeichnung zählen nicht als Ausfall, und nur regelmäßig gehörte Nachbarn werden beurteilt.
- **Pfad-LED kannte nur beantwortete Traceroutes:** Zwanzig gute Antworten auf hundert Anfragen ergaben gute Hop-Kosten. Der Client merkt sich jetzt jede eigene Anfrage und ob binnen drei Minuten eine Antwort kam. Ab fünf Anfragen mit weniger als der Hälfte Antworten wird die LED mindestens gelb, auch ohne jede Antwort.
- **Ein guter Median verdeckte eine schlechte Teilstrecke:** Der Pfad-Tooltip nennt jetzt die schwächste Strecke und die Reserve des schwächsten Zehntels aller Messungen. Liegt dieses unter der Dekodiergrenze, wird die LED mindestens gelb.
- **Zähler des Funkgeräts nach einem Neustart:** Ein Neustart wurde nur erkannt, wenn ein Zähler danach niedriger stand. Ein belebter Node kann nach dem Neustart schon höher stehen als vorher. Der Client zeichnet jetzt die Betriebszeit mit auf und lässt das Zählerpaar aus, wenn sie zurückfällt, auch in den Raten des Dashboards. Lücken von mehr als zwei Stunden zwischen zwei Meldungen werden nicht mehr als ein langes Intervall gewertet.
- **Verworfene Sendungen wurden erst ab 20 empfangenen Paketen gewertet.** Eine volle Sendewarteschlange zählt jetzt unabhängig davon, und gewertet wird, was im Fenster dazukam, nicht der Zählerstand seit dem Start.
- **Kanalauslastung: ein einzelner Wert stand bis zu drei Stunden für einen Node.** Ein Node meldet die Auslastung einer Minute. In Mesh Health geht jetzt der Median seiner Meldungen aus drei Stunden ein; der Tooltip nennt Zahl und Alter der Meldungen und eine Spitze, wenn sie deutlich darüber liegt.
- **Ursachenhinweis der LZ-SNR-LED folgerte zu viel:** Aus fallendem SNR und unverändertem Grundrauschen allein lässt sich nicht sagen, ob die Nachbarn noch so laut ankommen. Der Hinweis liest jetzt auch den Empfangspegel der Pakete mit und unterscheidet Störleistung, Dämpfung, Empfangsanlage und „nicht ablesbar“.
- **Trendpfeile in der Netz-Leiste zeigten seit Juni ein Fragezeichen:** Die kleinen Pfeile neben den LEDs und neben dem Mesh-Health-Wert sollen ↑, ↓ oder → zeigen. Eine als ANSI gespeicherte Datei hatte alle drei durch „?“ ersetzt, die Leiste zeigte seitdem für jeden Zustand ein Fragezeichen. Die Pfeile sind zurück, und ein Test fängt diesen Fall künftig ab. Der Pfeil der NB-LED folgt jetzt der LED: Bei einem verstummten Nachbarn zeigt er nach unten und nennt ihn.
- **Nachrichten standen in falscher Reihenfolge, ganze Blöcke rückwärts:** In einem Kanal standen die ersten Nachrichten des Verlaufs direkt über den neuesten, jeder Block von unten nach oben. Vier Dinge kamen zusammen. Ein Kanal hat oft zwei Datenbankdateien, weil Nachrichten, die vor der Kanalliste ankommen, unter „Kanal 0“ abgelegt werden; die Startnachrichten wurden je Datei geholt statt je Kanal, die älteste Nachricht auf dem Schirm lag deshalb Wochen vor dem Rest. Das Nachladen setzte unter der ältesten sichtbaren Nachricht an und übersprang alles dazwischen. Jede nachgeladene Seite landete rückwärts im Speicher. Und ein Klick auf einen Kanal oder eine Direktnachricht baute die Liste auf, ohne sie zu sortieren. Jetzt merkt sich der Client je Unterhaltung, bis wohin der Verlauf lückenlos gelesen ist, holt die Startnachrichten je Kanal und füllt die Liste nur noch an einer Stelle, immer nach Zeit sortiert.
- **Nachrichten derselben Sekunde gingen beim Nachladen verloren oder tauschten die Plätze:** Endete eine Seite mitten in einer Sekunde, kamen die übrigen Nachrichten dieser Sekunde nie mehr. Betroffen waren vor allem ältere Verläufe, in denen ein Verbindungsaufbau ein Dutzend Nachrichten mit derselben Zeit abgelegt hat. Eine Seite nimmt ihre letzte Sekunde jetzt immer ganz mit, und Nachrichten einer Sekunde bleiben in der Reihenfolge, in der sie gespeichert wurden.
- **Ein Klick auf einen kurzen Kanal lud den Verlauf eines anderen nach:** Füllt ein Kanal das Fenster nicht, holt der Client eine Seite Verlauf dazu. Er holte sie für alle Kanäle, bei jedem Klick weitere 50 Nachrichten des belebten Kanals. Nachgeladen wird jetzt nur die geöffnete Unterhaltung.
- **Mehrere Nodes am selben Standort waren auf der Karte nicht erreichbar (#128):** Nodes mit verringerter Positionsgenauigkeit melden die Mitte ihres Rasterfelds, alle Nodes eines Felds also dieselben Koordinaten. Die Karten zeichneten sie übereinander, zu sehen und anzuklicken war nur einer, die Namen überlagerten sich. Raster- und Vektorkarte zeichnen jetzt einen Pin je Standort mit der Zahl der weiteren Nodes hinter dem Namen, etwa „StSP +3“. Ein Klick oder Rechtsklick listet alle Nodes des Standorts auf, die Auswahl öffnet das gewohnte Menü. Im Mesh Observatory gilt dasselbe: ein Name je Punkt, der Klick fragt nach dem gemeinten Node. Die Messwert-Boxen des Umwelt-Overlays lagen an einem solchen Standort ebenfalls übereinander. Jetzt gibt es eine Box je Standort mit bis zu drei Nodes untereinander und der Zahl der übrigen, in beiden Anzeigearten „immer“ und „beim Überfahren“.
- **Mesh Observatory zeigte „!ffffffff“ als Node:** Das ist die Broadcast-Adresse. Die Firmware trägt sie außerdem in einen Traceroute ein, wenn ein Weiterleiter sich nicht selbst eingetragen hat. Der Client legte die Strecke von und zu diesem unbekannten Hop als Funkstrecke ab, im Observatory stand er dann als Node mit Verbindungen zu allem, was je über einen unbekannten Hop erreicht wurde. Solche Strecken werden nicht mehr gespeichert, vorhandene beim nächsten Start entfernt, und das Observatory nimmt die Adresse aus keiner Quelle mehr als Node an.
- **Ein nie gemeldeter Zähler galt als null:** Meldet eine Firmware die mehrfach gehörten Pakete nie, zeigt der Funk-Tooltip dazu jetzt nichts statt 0 %.

### ✨ Neu

- **Telemetrie-Fenster: Tab „Messwerte“ (#129).** Das Telemetrie-Fenster eines Nodes zeigte Signal, Batterie, Airtime, Routing und Nachbarn, aber keine Sensorwerte. Der neue Tab listet alles, was der Node gemeldet hat, nach Art gruppiert: Umwelt, Luftqualität, Boden und Wasser, Strom-Messkanäle, Gesundheit und Host. Je Wert stehen der jüngste Stand mit Uhrzeit sowie Minimum, Maximum und Mittel im gewählten Zeitraum. Aus Temperatur und Luftfeuchte errechnet der Client den Taupunkt.
- **„🔄 Jetzt abfragen“ in jedem Tab des Telemetrie-Fensters (#129).** Der Knopf fragt den Node direkt nach den aktuellen Werten: Signal und Routing nach den LocalStats, Power und Airtime nach den Gerätedaten, Nachbarn nach der Nachbartabelle, im Tab „Messwerte“ je Gruppe. Neben dem Knopf steht, wann gefragt wurde und wann die Antwort kam. Kommt binnen 90 Sekunden keine, steht auch das dort. Die Firmware nimmt vom Client nur eine Telemetrie-Abfrage alle zehn Sekunden an und lehnt die nächste ab. Die Knöpfe eines Fensters pausieren deshalb gemeinsam, und eine Ablehnung des Funkgeräts erscheint mit ihrem Grund neben dem Knopf. Auch der eigene Node lässt sich abfragen, er antwortet dem Client, ohne zu senden.
- **Farbschema wählbar: Light Mode, Dark Mode oder Windows folgen (#130).** Statt des Hakens „Dark Mode“ steht unter Einstellungen → Allgemein eine Auswahl. Der Haken kannte nur „dunkel“ und, ohne Haken, „wie Windows“: Wer Windows dunkel eingestellt hat, bekam den Client nach jedem Start wieder dunkel und konnte ihn nicht dauerhaft hell schalten. Bestehende Einstellungen behalten ihr Aussehen, mit Haken wird „Dark Mode“, ohne Haken „Windows folgen“. Bei „Windows folgen“ wechselt der Client mit, wenn Windows umschaltet. Die Messwert-Boxen der Karte zeichnen sich bei einem Wechsel des Farbschemas jetzt neu.
- **Fünf Designs: Grau, Marine, Hellblau, Orange, Phosphor.** Die Auswahl des Farbschemas kennt neben Light Mode, Dark Mode und „Windows folgen“ fünf Designs. Grau ist eine dunkle Abstufung zum Schwarz des Dark Mode, Marine ein dunkles Blau, Hellblau lehnt sich an Windows XP und 7 an, Orange setzt orange Akzente auf einen warmen dunklen Grund, Phosphor zeigt grüne Schrift auf fast schwarzem Grund wie ein Monochrom-Monitor. Ein Design greift sofort in allen offenen Fenstern, auch in Menüs und Auswahllisten. Jedes besteht aus vier Farben in einer Zeile Code, alles Weitere wird daraus errechnet.
- **Schriftgröße einstellbar.** Unter Einstellungen → Allgemein gibt es fünf Stufen von 85 bis 150 %. Die Stufe vergrößert Schrift und Bedienelemente in allen Fenstern, Menüs und Tooltips und wirkt sofort. Fenster, die in fester Größe aufgehen, wachsen mit. Die Rasterkarte behält ihren Maßstab, damit sie scharf bleibt.
- **Node-Farben gewinnen in jedem Design.** Die Farbe, die du einem Node gegeben hast, bleibt als Fläche, wie sie ist. Die Schrift darauf richtet sich nach ihr: schwarz auf Gelb, Cyan oder Grün, weiß auf Lila oder Braun. Bisher war sie immer weiß, auf Gelb also kaum zu lesen. Das gilt für das Kürzel in der Node-Liste, in der Kachelansicht und im Node-Info-Fenster. Die Chat-Blasen bleiben in jedem Design nahe an Grau, damit der Farbton eines Nodes darauf sichtbar bleibt.
- **Mesh Observatory, erste Stufe.** Ein Klick auf Mesh Health in der Kopfzeile öffnet ein Fenster für den Zustand des Meshes, so weit es beobachtet wurde:
  - **Karte** der beobachteten Funkstrecken über der eingestellten Rasterkarte, Farbe nach SNR-Reserve. Nodes ohne Position stehen nicht auf der Karte, sondern in einer eigenen Liste.
  - **Kennzahlen:** Mesh Health der eigenen Station, gehörte Nodes, Topologie-Abdeckung, Funkstrecken, kritische Nodes.
  - **Handlungsbedarf:** eine Liste aus den Meldungen von Mesh Health und aus der Struktur. Ein kritischer Node ist „belegt“, wenn die abhängigen Nodes ihre Nachbarn selbst melden, sonst „offen“. Offene Einträge bieten den Traceroute an, der die Frage klärt.
  - **Ausfall simulieren:** zeigt, welche Nodes ihren bekannten Funkweg verlieren, wenn ein Node ausfällt. Gerechnet wird mit Weiterleitung durch jeden Node außer Client Mute.
  - **Daten der Hessen-Karte, auf Wunsch:** Im Fenster lässt sich die Knotendatei von map.meshhessen.de einbeziehen. Das ist aus, bis man es einschaltet, und der Client fragt vorher. Abgedeckt ist Hessen. Der Client lädt nur herunter, verbindet sich nicht mit MQTT und hält die Daten getrennt von den eigenen Aufzeichnungen. Ausschalten blendet die Daten nur aus und löscht nichts; das Löschen ist ein eigener Knopf.
  - **Vier Kartenebenen:** Topologie, kritische Infrastruktur, Funkversorgung und Planung.
  - **Funkversorgung:** die berechnete Versorgung als Fläche mit Kantenlinien, daneben die gemessenen Strecken als Linien. Die Ebene beginnt mit dem eigenen Node. Zum Rand der Rechnung hin blendet die Fläche aus.
  - **Funkversorgung an Messungen ausgerichtet:** Ab drei gemessenen Strecken eines Nodes passt der Client erst die Standorthöhe an, dann die Reichweite, und nennt beides. Eine vergröberte Position setzt einen Node oft an einen Hang unterhalb des echten Standorts; die Fläche reichte deshalb nicht bis zu Partnern, die nachweislich gehört werden. Gerechnet wird bis kurz hinter den fernsten Partner statt fest 40 km.
  - **Planung:** Ein Klick auf die Karte setzt einen geplanten Node mit Antennenhöhe, Gewinn und Rolle. Der Client rechnet, welche Nodes er voraussichtlich erreicht, wie viele dadurch neu erreichbar werden und welche Nodes nicht mehr kritisch sind.
  - **Die Rechnung liefert Klassen, keinen Pegel:** plausibel, möglich, unwahrscheinlich. Das Modell aus Entfernung und Gelände ist an den beobachteten Strecken des hessischen Meshes geprüft. Es ordnet Strecken gut ein, den SNR kann es nicht vorhersagen.
  - **Antennendaten** aus der Hessen-Karte gehen in die Rechnung ein und stehen in der Auswahl: für Gateways und für Nodes, deren Besitzer sie dort eingetragen haben. Der Client lädt dafür bei jedem Abruf die Antennenliste der Karte in einer einzigen Abfrage; ein neuer Eintrag kommt mit dem nächsten Laden an.
  - **Richtantennen werden eingerechnet:** Der Gewinn gilt nur in der Hauptrichtung voll, zur Seite fällt er ab, nach hinten je nach Öffnungswinkel um 15 bis 25 dB. Zeigt die Antenne eines geplanten Nodes gegen einen Hang, steht das im Ergebnis. Das gilt für Funkversorgung, Planung und die Ausrichtung an Messungen. Ein gewählter Node zeigt seinen Sektor als Keil, jede Richtantenne trägt einen kurzen Strich in ihre Richtung. In der Planung lässt sich eine Richtantenne mit Öffnungswinkel und Ausrichtung wählen. Die Planung zeigt die Koordinaten des Standorts und kopiert sie auf Knopfdruck.
  - **Nodes ohne Position:** Ein Hinweis in der Karte nennt ihre Zahl und öffnet die Liste. Für einen Node lässt sich die Position per Funk anfragen, eine einzelne Anfrage auf Klick, mit Stand im Fenster. Die Online-Quelle liefert Positionen, die die Hessen-Karte kennt. Hat der eigene Node keine Position, nennt das der Handlungsbedarf und bietet „Standort setzen“ an.
  - **Verbindung zwischen zwei Nodes planen:** Zwei Nodes mit Strg+Klick wählen, dann „Verbindung planen“. Der Client schlägt bis zu drei Ketten vor, wie ein Navi: wenigste neue Nodes, größte Marge, ohne bestehende Nodes. Zu jedem Vorschlag stehen neue Nodes, Weiterleitungen, Länge und die Marge der schwächsten Strecke, zu jedem neuen Standort Koordinaten und Geländehöhe. In der Planung führt „Zwei Nodes verbinden“ durch die zwei Klicks. Die Funkversorgung aller Nodes zwischen den beiden Enden erscheint von selbst als Fläche, bestehende Nodes der Kette sind hervorgehoben, und „Koordinaten kopieren“ nimmt die ganze Kette mit. Ein Klick neben die Kette verwirft die Planung nicht mehr. Für beide Enden steht dabei, mit welcher Antennenhöhe gerechnet wurde: laut Hessen-Karte, von Hand eingetragen oder angenommen mit 2 m und 2 dBi. Höhe und Gewinn der Antenne lassen sich am Node eintragen, nur lokal gespeichert.
  - **Eine Regel für Antennenhöhe und Gewinn:** eigener Eintrag am Node, sonst Hessen-Karte, sonst 2 m und 2 dBi. Das gilt überall im Observatory, auch für einen geplanten neuen Node und die Gegenstelle der Funkversorgung. Höhe, Gewinn, Sendeleistung und Kabel der neuen Nodes lassen sich direkt in der Verbindungsplanung einstellen. Bisher rechnete das Modell mit 8 m; an den beobachteten Strecken nachgemessen, bleiben die Grenzen der Klassen gleich.
  - **Feines Gelände für die Planung:** Geplante Nodes und geplante Verbindungen rechnen mit den neuen Geländemodellen des Kachelservers: Bodenmodell Hessen (ATKIS-DGM1), sonst Copernicus 30 m, sonst wie bisher 90 m. Das Ergebnis nennt die Quelle. Auf dem Bodenmodell zählt Wald zwischen den Enden einer Strecke als Gelände. Die Namensnennung für Copernicus steht im Ergebnis und unter Info.
  - **Leistungsbilanz in der Planung:** Sendeleistung und Kabeldämpfung eines geplanten Nodes lassen sich einstellen. Zusammen mit Antennengewinn und der Empfindlichkeit der Modem-Einstellung ergibt das je Strecke eine Marge in dB: 0 dB ist die Grenze, an der Strecken in der Praxis enden, ab +15 dB gilt eine Strecke als plausibel. Aufbau angelehnt an den Meshtastic Site Planner, Namensnennung unter Info.
  - **Wald an geplanten Standorten:** Der Client liest aus der Vektorkarte, ob ein geplanter Standort im Wald steht. Unter 20 m Antennenhöhe kostet das je nach Richtung bis zu 29 dB, darüber nichts. Ein Schalter nimmt den Wald heraus.
  - **Tragende Nodes:** Ein Router auf einem Berg trennt bei seinem Ausfall oft niemanden ganz ab und galt deshalb nicht als kritisch. Das Observatory misst jetzt gesondert, was ein Node trägt: den Anteil der Verbindungen, die mit dem gewählten Hop-Limit zustande kommen und ohne ihn nicht mehr. Das Hop-Limit der Rechnung lässt sich oben im Fenster von 3 bis 7 wählen, voreingestellt ist 3. Ab 3 % ist ein Node tragend, ab 10 % eine Warnung. Nodes in den Rollen Router, Router Late und Repeater stehen immer in der Liste. Die Ebene „Kritische Infrastruktur“ markiert sie mit einem violetten Ring.
  - **Ausfallsimulation mit Hop-Limit:** Nodes, die verbunden bleiben, aber nur noch über mehr Weiterleitungen, als das gewählte Hop-Limit erlaubt, werden gelb und stehen im Ergebnis. Auch der Ausfall des eigenen Nodes lässt sich simulieren; gesehen wird dann vom bestverbundenen Node aus, der bleibt.
  - **Ausfallsimulation mit roter Fläche:** Der Bereich, der seinen Funkweg verliert, erscheint als eine schraffierte Fläche mit fester Kante. Die Kachel „Kritische Nodes“ ist klickbar und listet sie auf.
  - **Kritische Infrastruktur als Flächen:** Zu jedem kritischen Node zeigt die Ebene die Fläche, die an ihm hängt, mit der Zahl der abhängigen Nodes. Jeder Node gehört nur zu einer Fläche. Der eigene Zugang zum Mesh bekommt keine Fläche.
  - **Mehrfachauswahl:** Strg+Klick wählt mehrere Nodes. Daraus wird ein gemeinsamer Ausfall oder eine gemeinsame Funkversorgung.
  - **Standort setzen:** Für einen Node ohne gemeldete Position lässt sich der Standort per Klick auf die Karte setzen. Er wird nur lokal gespeichert. Für den eigenen Node gilt die Position, die das Gerät meldet.
  - **Vorgeschlagener Traceroute:** Nach dem Start steht im Eintrag statt des Knopfs der Stand: läuft, beantwortet oder ohne Antwort. Antwortet ein Nachbar, dessen Funkkontakt als verloren galt, wird aus der Warnung ein Hinweis „nur noch über andere Nodes erreichbar“.
  - **Bebauung an geplanten Standorten:** Ein Marker mitten in einer Stadt bekam bisher eine Funkversorgung wie auf freiem Feld. Jetzt lädt der Client die Gebäude der Karte im Umkreis von 1 km und rechnet je Richtung, was die Dächer verdecken: die Beugung über die höchste Dachkante im Blick der Antenne, höchstens 20 dB. Ein Dach zählt mit dem, was es über den Weg zur Gegenstelle ragt, zu einem Router auf dem Berg also weniger als zu einem Node auf gleicher Höhe. Liegt der Standort auf einem Gebäude, nennt das Ergebnis dessen Höhe; mit der Antenne darunter gilt sie als rundum verschattet. Gebäudehöhen fehlen in OpenStreetMap oft (Wiesbaden Mitte: bei fünf Sechsteln der Gebäudefläche). Dafür gilt die übliche Höhe der Gebäude ringsum, die eine haben, sonst 9 m; das Ergebnis nennt Anteil und Wert. In Hessen geht die Geländehöhe unter den Gebäuden mit ein. Ohne Gebäudedaten und in der Verbindungsplanung rechnet der Client nach der Flächenklasse der Karte. Neuer Schalter „Bebauung aus der Karte einrechnen“. Bei bestehenden Nodes zählt Bebauung nicht.
  - **Verbindungsplanung findet öfter drei Vorschläge:** Lief der erste Vorschlag nur über bestehende Nodes, gab es bisher keine Ausweichroute, und eine erfolglose Suche wurde mit denselben Sperren wiederholt. Jetzt sperrt der Client erst die Umgebung der neuen Standorte, dann auch die benutzten bestehenden Nodes, und sucht jeweils neu. Bleibt keine weitere plausible Kette, zeigt er eine mit Strecken der Klasse „möglich“ und kennzeichnet sie. Gibt es trotzdem weniger als drei, sagt das Feld warum.
  - Eine Aktualisierung lässt Kartenausschnitt, Auswahl und laufende Simulation stehen. Die Ebenen zeigen beim ersten Klick sofort etwas, ein Band über der Karte nennt den nächsten Schritt.
  - Ein Traceroute lässt sich auch zu einem Node öffnen, den das Gerät nicht mehr führt. Der Client kennt dann noch Nummer und Namen.
  - Der Client sendet für das Observatory nichts von sich aus.
- **Hinweise aus der Kombination der Werte** im Mesh-Health-Tooltip: fehlerhafte Pakete bei hoher oder bei niedriger Kanalauslastung, verworfene Sendungen bei hoher Sendezeit, unbeantwortete Traceroutes bei unauffälligem Empfang, Funkempfang eingebrochen bei stabilem MQTT-Verkehr, mehrere Neustarts des Funkgeräts. Hinweise färben nichts.
- **Traceroute-Fenster: Reserve-Zeile und schwächste Teilstrecke.** Über der Tabelle stehen Median der Reserve, schwächste Teilstrecke, Zahl der grenzwertigen und der Teilstrecken ohne Messwert. Die schwächste Teilstrecke ist mit ▼ markiert, jeder SNR nach seiner Reserve eingefärbt.
- **Echte HF-Nachbarn: Zeitpunkt und Quelle je Richtung.** Bei NeighborInfo steht „gemeldet“, denn das Paket nennt nicht, wann der Nachbar gemessen hat.
- **Funk-Tooltip:** Alter der letzten Meldung, ab 20 Minuten als veraltet gekennzeichnet; Neustarts der letzten 24 Stunden; verworfene Sendungen mit erfasster Zeit und Rate je Stunde.
- **Empfangsrate bezogen auf die Hörzeit:** Ab 2 % eigener Sendezeit nennt der Mesh-Health-Tooltip zusätzlich die Rate, bezogen auf die Zeit ohne eigene Aussendung. Wer sendet, hört nichts.
- **Aufzeichnung:** Betriebszeit und freier Speicher des Funkgeräts werden mitgeschrieben. Der freie Speicher wird noch nicht ausgewertet.

### 🔧 Geändert

- **Alle Farben an einer Stelle, jedes Fenster folgt dem Farbschema.** Rund 800 Stellen in 62 Dateien trugen eine Farbe als Zahl oder Namen und folgten deshalb keinem Design. Mesh Observatory, Telemetrie-Dashboard, Funk-Echo und der Display-Spiegel führten eigene Farbtabellen für Hell und Dunkel, neun ältere Fenster blieben in jedem Schema weiß. Der Client nimmt seine Farben jetzt aus zwei Quellen: einem Farbvokabular mit 34 Schlüsseln für Flächen, Schrift, Zustände, Lampen und Hinweiskästen, das jedes Schema setzt, und benannten Datenfarben für das, was eine eigene Bedeutung trägt (Signalskala, Node-Farben, Diagrammreihen, Linien auf der Karte). Ein Wechsel des Schemas greift in allen offenen Fenstern sofort, auch in gezeichneten Diagrammen. Ein Test liest die Quelltexte und schlägt bei jeder Farbe fehl, die außerhalb dieser beiden Stellen steht.
- **Werkzeugleiste der Karte neu geordnet.** Neben dem Zoom stehen auf Raster- und Vektorkarte dieselben drei Knöpfe. „Layer“ sammelt alles, was sich auf der Karte schalten lässt: Nachbar-Linien mit ihren Optionen, Umweltdaten und auf der Vektorkarte die Zusatz-Layer. Die Schalter der Nachbar-Linien standen bisher in der Legende, die Umweltdaten hinter einem eigenen Knopf, und den Layer-Knopf gab es nur auf der Vektorkarte. „Traceroutes“ fasst die fünf Bedienelemente zum Laden und Löschen zusammen, die bisher die halbe Leiste füllten, und listet die Traceroutes auf der Karte. Die Legende erklärt nur noch, zu schalten gibt es darin nichts.
- **Legende auf beiden Karten fest eingeblendet, mit mehr Inhalt.** Die Legende liegt jetzt auch auf der Vektorkarte als Feld auf der Karte, statt nur am Knopf aufzuklappen, und ist von Haus aus zu sehen. Ihr Knopf bleibt gedrückt, solange sie eingeblendet ist; die Wahl wird gemerkt. Neu erklärt sie die Pins: die Farbe eines Nodes, den grünen Rand der Nodes mit Umweltdaten, den eigenen Standort und die Beschriftung für mehrere Nodes am selben Standort. Auf der Vektorkarte nennt sie die Piktogramme der eingeschalteten Zusatz-Layer: Bei „Feuerwehr / Rettung“ stehen dort alle Zeichen, die im Kartenausschnitt liegen, mit ihrem Namen. Ein Abschnitt erscheint nur, solange das Erklärte auf der Karte ist.
- **Meldungsfenster im Farbschema.** Die rund 150 Hinweise, Rückfragen und Fehlermeldungen des Clients kamen als Dialog von Windows und folgten weder Farbschema noch Schriftgröße. Sie erscheinen jetzt in einem eigenen Fenster des Clients. Am Verhalten ändert sich nichts: gleiche Knöpfe, Enter drückt den Standardknopf, eine Ja/Nein-Frage lässt sich nicht ohne Antwort schließen, Strg+C kopiert den Text.
- **Kleine sichtbare Folgen der Umstellung:** Die Legenden auf der Karte sind im hellen Schema hell statt dunkel. Die Legende der Heatmap war im Dark Mode weiß auf weiß und ist jetzt lesbar. Diagramme in Dashboard, Plot-Fenster und Streckenprofil teilen sich eine Reihenfolge der Linienfarben, die auf hellem Grund nachgedunkelt wird, bis sie sich abhebt. Das Plot-Fenster zeichnet auf dem Grund des Schemas statt auf Weiß. Die Kopfbänder der Assistenten und die Knöpfe des Dashboards tragen die Akzentfarbe des Schemas.
- **Klick auf einen Node der Rasterkarte:** Ein Linksklick zeigt jetzt wie auf der Vektorkarte Entfernung und letzte Sichtung in der Statuszeile. Der Code dafür war vorhanden, aber nie angeschlossen.
- **Werkzeugleiste der Karte bricht um, Statuszeile mit eigenem Platz:** Im Vektormodus waren die Knöpfe breiter als das Fenster. Der Knopf für die Umweltdaten war abgeschnitten, der Statustext dahinter gar nicht zu sehen. Die Knöpfe gehen jetzt bei Bedarf in eine zweite Zeile. Der Statustext steht in einer eigenen schmalen Zeile darunter, zu langer Text endet mit Auslassungspunkten und steht ganz im Tooltip.
- **Messwert-Box auf der Rasterkarte hängt unter dem Pin:** Bisher lag ihre Unterkante knapp unter dem Pin, die Box wuchs nach oben und verdeckte Pin und Namen. Sie beginnt jetzt unter dem Pin, wie auf der Vektorkarte.
- **Leere Heatmap sagt, warum sie leer ist:** Die Heatmap der Umweltdaten rechnet nur mit Werten der letzten zwei Tage, die Messwert-Boxen zeigen den letzten Wert eines Nodes in jedem Alter. Nach einigen Tagen Pause standen also Boxen auf der Karte, die Fläche fehlte, und nichts erklärte das. Unter dem Haken „Heatmap-Überlagerung“ steht jetzt, dass für die gewählte Messgröße keine Werte aus den letzten zwei Tagen vorliegen. Der nie mehr gezeigte Hinweis, die Heatmap gebe es nur auf der Vektorkarte, ist entfernt.
- **Vektor-Offlinepaket lädt alle Ebenen der Stile:** Der Kartenserver hat seit dem ersten Paket neun Quellen dazubekommen (Relief, Wald, Beschriftungen, Grenzen und weitere Details). Der Paket-Downloader kannte sie nicht, eine Offline-Karte zeigte deshalb nur die Basiskarte. Die Option heißt jetzt „Topo- und Detail-Layer“ und lädt sie mit, jede über ihre eigenen Zoomstufen. Das Paket wird dadurch deutlich größer.
- **„Nicht gefunden“ wird nicht mehr gemerkt:** Bisher legte der Client für jede Kachel, die der Server mit 404 beantwortete, eine bleibende Notiz an und fragte sie nie wieder an. Hatte der Server gerade ein Problem oder kam eine Ebene erst später dazu, fehlten diese Kacheln für immer. Jetzt merkt sich der Client nur noch „kein Inhalt“ (204), und auch das nur sieben Tage, solange der Server erreichbar ist. Offline gilt die Notiz weiter. Der Preis: mehr 404-Anfragen am Kartenserver, etwa für Schummerung jenseits von Zoom 11 bei jedem Paket-Download.
- **Tooltip der Einstellung „Strahlung in µSv/h“:** Die Umrechnung mit 100 µR/h je µSv/h ist als grobe Näherung benannt.

### 📖 Handbuch und Doku

- **Messwerte:** neue Abschnitte „Erreichbarkeit der Nachbarn“ und „Schwächste Strecke und Erfolgsquote“; kritische Zustände, Hinweise und die vier Ebenen der Diagnose bei Mesh Health; Ursachentabelle mit drei Pegeln; wie der Client die Zähler des Funkgeräts liest.
- **Kanalauslastung ist kein Spektrumanalysator:** Die Firmware rechnet sie aus der Dauer der Pakete, die ihr Funkgerät gesendet und erkannt hat, über etwa eine Minute. Ein rauschender Störer hebt sie nicht an. Der Satz „Beide sind gemessen, nicht geschätzt“ ist ersetzt, dazu eine Tabelle der Zeitbasen.
- **Korrekturen:** Ein Bandpassfilter hilft nur gegen Signale außerhalb seines Durchlassbereichs. Erholt sich der SNR nach dem Abtrocknen, kann es auch die Antenne gewesen sein. Viele fehlerhafte Pakete bei niedriger Auslastung müssen kein Störer in Antennennähe sein. „Stabil“ beim Signal-Trend ist ein Schwellwert und kein Signifikanztest. Verworfene Sendungen sind Pakete aus einer vollen Sendewarteschlange.
- **Glossar:** Die Dekodiergrenze ist ein nomineller Wert. Bei einem Traceroute trägt sich nicht jede Station ein. `RSSI ≈ Noise Floor + SNR` gilt nur eingeschränkt. Neu: verworfene Sendungen, regelmäßiger Nachbar.
- **Datenschutz:** Nach dem Verlust eines Sticks mit Konfigurations-Backup auch den privaten Schlüssel des Nodes erneuern und die Zugangsdaten für WLAN und MQTT ändern.
- **Strahlung:** Die Umrechnung zwischen µR/h und µSv/h ist eine grobe Näherung.
- **Eigene Fehlerseite:** Eine unbekannte Adresse auf meshhessenclient.de zeigt jetzt eine Seite im Design des Clients, auf Deutsch oder Englisch, mit Links zu Handbuch, Startseite und Download.
- **Neu: Kapitel „Mesh Observatory“** in beiden Sprachen, mit fünfzehn Bildern: Aufbau des Fensters, Handlungsbedarf, die vier Ebenen, Ausfallsimulation, tragende Nodes, Planung eines Nodes und einer Verbindung Schritt für Schritt, Marge und Leistungsbilanz, Gelände und Wald, Nodes ohne Position, Antennendaten, die Online-Quelle, Grenzen der Rechnung und häufige Fragen. Das Kapitel Telemetrie verweist darauf.
- **Bilder zu Version 1.7.4.5:** die sechs Designs im Vergleich, Chat-Blasen in zwei Designs, Schriftgröße 100 und 150 %, die Auswahl des Farbschemas in den Einstellungen, der Tab „Messwerte“ mit „Jetzt abfragen“, die Menüs „Layer“ und „Traceroutes“ der Karte mit der neuen Legende und ein Pin für mehrere Nodes am selben Standort. Das Bild der Karte im eigenen Fenster ist neu aufgenommen. Der Schnellstart hat einen Abschnitt „Farbschema und Schriftgröße“ mit einer Tabelle der acht Einträge.

### 🧪 Tests

- **Feste Texte:** 2 Tests lesen die Quelltexte und melden deutsche Texte, die in einem Fenster oder im Code statt in den Sprachdateien stehen.
- **Meldungsfenster:** 4 Tests dafür, dass das eigene Meldungsfenster dieselben Knöpfe und dieselben Antworten liefert wie das von Windows.
- **Feste Farben:** 2 Tests lesen die Quelltexte des Clients und melden jede Farbe, die als Zahl oder Name außerhalb des Farbvokabulars und der Datenfarben steht.
- **Designs und Schriftgröße:** 22 Tests dafür, dass jedes Design lesbar bleibt (Schrift auf Hintergrund und Flächen, Akzent, Chat-Blasen, markierte Zeile), dass die Palette nur Farben nennt, die die Oberflächenbibliothek kennt, für die Schrift auf den acht Node-Farben, die umbrechende obere Leiste, die Stufen der Schriftgröße und dafür, dass jedes Schema das ganze Farbvokabular setzt.
- **Telemetrie-Fenster und Farbschema:** 4 Tests für die Messwerte je Node mit eigener Uhrzeit und Spanne, die Zeilen des Tabs samt Taupunkt, die Erkennung einer Antwort und die gemeinsame Pause der Telemetrie-Abfragen sowie für das Farbschema mit alten Einstellungsdateien.
- **Nachrichtenverlauf:** 13 Tests für das Nachladen ohne Lücke bei zwei Dateien je Kanal, ganze Sekunden an der Seitengrenze, die feste Reihenfolge innerhalb einer Sekunde und die Lesemarke je Unterhaltung.
- **Nodes am selben Standort und Legende:** 8 Tests für die Gruppierung nach Standort, die Reihenfolge und Beschriftung, die gemeinsame Messwert-Box, die Liste im Mesh Observatory und dafür, dass die Broadcast-Adresse weder als Node noch als Strecke entsteht und alte Einträge verschwinden.
- **Vektor-Offlinepaket:** 5 Tests für die Quellen und Zoomstufen des Pakets und dafür, was der Cache von einer leeren Antwort behält.
- **Bebauung und Vorschlagssuche:** 15 Tests für den Leser der Flächenklassen und Gebäude mit ganzen Zahlen, Gleitkommawerten und fehlenden Höhen, die geschätzte Gebäudehöhe, die Abschattung je Richtung und Höhenwinkel, schmale Hochhäuser, Standorte auf einem Dach und am Hang, die Wirkung auf Strecken, Fläche und Verbindungsplanung, das Fenster samt Schalter, und die Ausweichrouten.
- **Mesh Observatory:** rund 70 Tests für Graph, Vorhersage, Funkversorgung, Planung, Strukturanalyse, Befunde, den Leser der Knotendatei mit fremden und beschädigten Eingaben, den lokalen Speicher, die Kartenzeichnung als Pixeltest und das Fenster samt Ausfallsimulation.
- **Störungsbilder als Testreihen:** 29 Tests bauen je eine Woche Normalbetrieb und brechen dann eine Sache: Antennenschaden, lokale Störquelle, gleichmäßiger Empfangsverlust, einzelner Nachbarausfall, kompletter Empfangsausfall, MQTT verdeckt einen Funkausfall, überlasteter Weiterleiter, Neustart, Aufzeichnungslücke, schleichender Ausfall, neuer aktiver Node, unbeantwortete Traceroutes, veraltete Meldung, Normalbetrieb.

---

## [1.7.4.3] - 2026-12-17

Zweite fachliche Durchsicht des Handbuchs von außen. Zwei Aussagen waren sachlich falsch und standen auch in Meldungen des Clients: was ein abgebrochenes Firmware-Update hinterlässt, und dass eine Nachricht mit ungültigem Zustellnachweis als zugestellt gilt. Dazu Korrekturen an Traceroute und Netz-LEDs und ein neuer Handbuch-Abschnitt zu lokal gespeicherten Daten.

### 🐛 Fehlerbehebungen

- **Firmware-Update: „die alte Firmware bleibt erhalten“ stimmte nicht.** Beim ESP32 löscht der OTA-Loader den Speicherbereich der Firmware schon zu Beginn der Übertragung. Bricht sie danach ab oder stimmt die Prüfsumme nicht, gibt es keine startfähige Firmware mehr, und das Gerät bleibt im OTA-Loader. Die Meldung nach einer fehlgeschlagenen Prüfsumme behauptete das Gegenteil; sie und die allgemeine OTA-Fehlermeldung sagen jetzt, was gilt und dass per USB neu geflasht werden muss. Geprüft am Quelltext des Meshtastic-OTA-Loaders, an einem Gerät nicht nachgestellt.
- **Ungültiger Zustellnachweis galt als zugestellt:** Lag einer Bestätigung ein Nachweis bei, der nicht stimmt, zeigte die Nachricht den Doppelhaken mit rotem Ausrufezeichen und „Zugestellt“. Eine solche Bestätigung ist möglicherweise gefälscht, ob die Nachricht ankam, ist also nicht bekannt. Die Nachricht zeigt jetzt „✓‼“ ohne Doppelhaken, und der Tooltip sagt das. Das Funkgerät wiederholt die Sendung in diesem Fall von sich aus nicht mehr.
- **Traceroute: „MQTT“ galt als belegt, obwohl die Antwort per Funk ankam.** Das Kennzeichen `via_mqtt` eines Pakets heißt nur, dass es irgendwo auf seinem Weg über MQTT lief. Der Client nimmt jetzt den Transportweg, über den die Antwort beim eigenen Node ankam (ab Firmware 2.7.5). Das Kopf-Badge „via MQTT“ sagt im Tooltip, ob die Antwort per Funk oder über MQTT ankam.
- **Netz-LEDs verglichen über einen Wechsel der Funkeinstellungen hinweg:** Nach einem Wechsel von Region, Modem-Preset oder Frequenz hört ein Node ein anderes Funkumfeld. Trends, Vergleichswerte und Hop-Kosten rechneten trotzdem mit den Werten von davor. Der Client merkt sich jetzt je eigenem Node die Funkeinstellungen und beginnt bei einer Änderung einen neuen Auswertungszeitraum. Die LEDs werden dann grau und füllen sich neu, der Mesh-Health-Tooltip nennt den Zeitpunkt. Diagramme zeigen weiter den ganzen Verlauf.
- **Telemetrie-Datenbank schloss beim Beenden die Verbindungen aller Datenbanken:** Sie gibt jetzt nur ihre eigenen frei. In den Tests war das die Ursache für gelegentliche, wandernde Fehler; eine zweite Ursache dafür, eine zeitabhängige Prüfung von Oberflächentexten, ist ebenfalls behoben.

### ✨ Neu

- **Hinweis auf seltener gehörte Nachbarn:** Der SNR-Trend sieht nur Pakete, die ankommen. Bricht eine Strecke ein, kommen nur noch die starken Pakete durch, und der Trend sieht stabil aus. Der Tooltip der NB-LED nennt jetzt Nachbarn, die in den letzten 24 Stunden deutlich seltener gehört wurden, als ihr üblicher Anteil erwarten ließe. Das ist ein Hinweis und färbt keine LED.
- **Mesh Health nennt die Datenbasis:** Der Tooltip sagt, über wie viele Tage aufgezeichnet wurde und wie viele direkte Nachbarn im Fenster liegen.

### 🔧 Geändert

- **Die LED „Wetter/KT“ heißt jetzt „KT-SNR“,** in der englischen Oberfläche „ST-SNR“. Sie misst kein Wetter, sondern ob der Kurzzeit-SNR mehrerer Nachbarn gleichzeitig fällt.
- **Tooltip bei nicht prüfbarem Zustellnachweis:** Er sagt jetzt, dass der Schlüssel des Empfängers fehlt und die Bestätigung wie eine ohne Nachweis zählt.
- **Pfad-Tooltip:** „Messungen: 1“ statt „1 Messungen“.

### 📖 Handbuch und Doku

- **Neu: Datenspeicherung, Datenschutz und Weitergabe** im Schnellstart. Eine Tabelle aller Dateien im EXE-Verzeichnis mit Inhalt und Schutzbedarf. Der Client verschlüsselt nichts davon; ein Konfigurations-Backup enthält Kanalschlüssel, privaten Schlüssel, WLAN-Passwort und MQTT-Zugangsdaten.
- **Firmware-Update:** Die Wiederherstellung steht als Tabelle je Übertragungsweg da. Die Chip-Prüfung einer lokalen Datei stellt die Chipfamilie fest, nicht das Board.
- **Nachrichten:** Die Zustell-Haken haben einen sechsten Fall, den nicht prüfbaren Nachweis. Kein ACK heißt nicht zwingend, dass die Nachricht nicht ankam. PKI-Nachrichten lesen Absender und Empfänger. Zusammengesetzte Emojis haben keine feste Obergrenze.
- **Messwerte:** Die Reserve-Stufen überschneiden sich nicht mehr. RSSI ist unabhängig vom Funkchip formuliert. Die Nachbarliste zeigt die Empfangsrichtung, nicht die Erreichbarkeit in beide Richtungen. Der Vergleichswert der Empfangsrate läuft mit und verdeckt schleichende Veränderungen. Die 3,2 V gelten für LiPo und Li-Ion, nicht für LiFePO4.

---

## [1.7.4.2] - 2026-12-17

Eine fachliche Durchsicht des Handbuchs von außen: Wo der Client aus einem Messwert mehr geschlossen hat, als der Wert hergibt, sagt er jetzt, was Messwert, was Hinweis und was belegt ist. Dazu ein behobener Fehler bei langen Direktnachrichten und eine gemeinsame Quelle für die Versionsangabe.

### 🐛 Fehlerbehebungen

- **Lange Direktnachricht kam als „zu groß“ zurück:** Eine Direktnachricht ist verschlüsselt und trägt 12 Bytes für die Authentifizierung, ebenso eine Nachricht in einem Kanal mit AEAD. Der Byte-Zähler rechnete für alle Nachrichten mit 228 Bytes Text. Eine Direktnachricht mit 221 bis 228 Bytes ließ er durch, und das Funkgerät lehnte sie ab. Die Grenze liegt dort jetzt bei 220 Bytes, als Antwort bei 215. Kanalnachrichten ohne AEAD bleiben bei 228. Am RAK3312 mit Firmware 2.8.3 nachgestellt: Eine Direktnachricht mit 221 und eine mit 225 Bytes lehnt das Funkgerät mit `TOO_LARGE` ab. Dass 220 Bytes passen, folgt aus der Rechnung im Firmware-Quelltext.
- **SNR-Farben passten nicht zum Modem-Preset:** Node-Liste und Kacheln nannten alles unter −5 dB schlecht, die Pfad-LED rechnete für dieselbe Strecke mit der Reserve über der Dekodiergrenze. Auf LongFast war ein Empfang mit −8 dB rot und zugleich eine solide Strecke. Alle SNR-Farben richten sich jetzt nach der Reserve: Node-Liste, Kacheln, Nachrichten und Telemetrie-Fenster. Die Kachel nennt die Stufe in der Sprache der Oberfläche, vorher stand dort immer Englisch.
- **Traceroute: fehlender Messwert galt als MQTT.** Für Stationen, die sich nicht selbst eingetragen haben, trägt die Firmware „kein Messwert“ ein. Der Client zeigte dafür das MQTT-Badge und auf der Karte die Blitzlinie. Jetzt unterscheidet er vier Fälle: Funk, MQTT belegt, MQTT vermutet und unbekannt. Belegt ist MQTT nur für die letzte Teilstrecke des Rückwegs, dort meldet es die Firmware des eigenen Nodes.
- **Karten-Popup einer Traceroute-Teilstrecke:** Zwei Pfeile und ein Zeichen waren zu Fragezeichen geworden, „Aktuell“ stand auch in der englischen Oberfläche auf Deutsch.
- **Höhenprofil rechnete immer mit 868 MHz.** Die Fresnel-Zone richtet sich jetzt nach dem Band der Region, die der verbundene Node meldet: 433 MHz, 868 MHz, 915 MHz oder 2,4 GHz. Unter dem Profil stehen die verwendete Frequenz und die Antennenhöhen, dazu der Satz, dass Gebäude und Bewuchs im Höhenmodell fehlen.
- **Website nannte Version 1.6.4.7.** Website und Handbuch nehmen die Version jetzt aus der Projektdatei (`python tools/sync_version.py`). Ein Test und ein Schritt im Handbuch-Workflow lassen den Lauf scheitern, wenn eine Stelle abweicht.

### ✨ Neu

- **Mesh Health mit Datenabdeckung:** Der Wert wird aus den Teilen gebildet, für die Daten vorliegen. Daneben steht jetzt, wie viel seines Gewichts das ist, zum Beispiel „94 % · Datenabdeckung 35 %“. Der Tooltip nennt die Teile ohne Daten und sagt, dass der Wert die Funkumgebung des verbundenen Nodes beschreibt und nicht das ganze Mesh.
- **Sicherheitshinweis am Virtual Node:** Im Tools-Tab und im Handbuch steht jetzt, was der Virtual Node offenlegt. Er spricht das Meshtastic-Protokoll, und das kennt weder Anmeldung noch Verschlüsselung der Verbindung. Wer den Port erreicht, liest mit, sendet im Namen des Nodes und erhält die Konfiguration samt Kanalschlüsseln und privatem Schlüssel. Am Verhalten ändert sich nichts.

### 🔧 Geändert

- **Tooltips der Netz-LEDs nennen Hinweise statt Ursachen.** „Antenne oder Störquelle“ sagt jetzt, wofür die Beobachtung spricht und was sie nicht ausschließt. Die Wetter-LED spricht von einem gemeinsamen Abfall und nennt Wetterfolgen als häufigen Auslöser: nasser Bewuchs, Wasser in Antenne oder Stecker. Regen selbst dämpft bei 868 MHz kaum. „Mehrfach gehört“ gilt nicht mehr als Zeichen guter Anbindung, ein hoher Anteil heißt auch, dass mehr weitergeleitet wird als nötig.

### 📖 Handbuch und Doku

- **Messwerte:** SNR nach Reserve mit Tabelle und Beispiel je Preset. RSSI ist nicht unabhängig vom Rauschen. Die Kanalauslastung gilt für den physischen Funkkanal und zählt fehlerhafte Empfänge mit. Fehlerhafte Pakete sind mehr als Prüfsummenfehler, und die 20 % sind ein eigener Erfahrungswert. Der Nachtabfall der Batterie hängt auch von der Akkugröße ab. Die Preset-Tabelle kennt die neuen Presets und nennt LongSlow als abgekündigt. Ein Preset-Wechsel bei hoher Auslastung steht nur noch als gemeinsame Umstellung des ganzen Meshes da.
- **Nachrichten:** Ohne Schlüssel des Empfängers sendet ein Node ab Firmware 2.8 keine Direktnachricht mehr, davor ging sie kanalverschlüsselt raus. Die Zustell-Haken stehen als Liste mit ihrer Bedeutung: Der grüne Doppelhaken ist eine Bestätigung, aber nicht fälschungssicher; erst der Schild ab Firmware 2.8.1 belegt die Zustellung. Emojis brauchen 4 bis 25 Bytes.
- **Weitere Korrekturen:** „Zuletzt gesehen“ ist die Empfangszeit am eigenen Funkgerät, nicht die Sendezeit. Die NodeDB enthält die Nodes, die das Gerät gerade verwaltet. Das Höhenprofil nennt die Grenzen seines Modells. Die Funk-Heatmaps sind keine Abdeckungskarte. Der Feuerwehr-Layer trägt den Hinweis, dass es keine amtlichen Daten sind. Die Höhendaten bis 52° N sind eine Grenze des Meshhessen-Servers, nicht des SRTM-Datensatzes. Das T-Deck-Kapitel nennt die Ordner aller drei Kartenstile und warnt vor dem Datenverlust beim Formatieren. Die MD5-Prüfung im Firmware-Update ist keine Herkunftsprüfung. Glossar: Modem-Preset mit Coderate, MQTT auch mit lokalem Broker, Hop-Limit, Duty-Cycle für 869,4 bis 869,65 MHz.

---

## [1.7.4.1] - 2026-12-17

Vier Issues (#114, #117, #118, #119), mehrere Funde aus einem Hardwaretest mit drei Geräten (RAK3312 mit Firmware 2.8.3, zwei Heltec V3 mit 2.7.21), ein neu gestalteter Kanäle-Tab, Einstellungen in sieben Seiten, eine Durchsicht der Netz-LEDs mit mehreren behobenen Rechenfehlern und einer neuen LED für das eigene Funkgerät, ein behobener Fehler beim Leeren der Nachrichten-Datenbank, Log-Stufen für das Programm-Log und eine Runde durch Doku und Handbuch mit vielen neuen Bildern.

**An Hardware bestätigt:** Display-Spiegelung mit Fernbedienung (RAK mit E-Ink), verschlüsselte Direktnachrichten mit Zustellbestätigung zwischen 2.8.3 und 2.7.21, Schlüsselprüfung zwischen zwei Nodes mit 2.7.21 samt übereinstimmendem Prüfcode, Funk-Echo, Traceroute, Virtual Node mit verbundenem Client, Anfordern von Informationen, die gemeldete Bluetooth-Adresse im Firmware-Assistenten und die Karte im eigenen Fenster.

### 🐛 Fehlerbehebungen

- **Absturz nach dem Schließen des Kartenfensters:** War in der Karte im eigenen Fenster ein Tooltip offen und wurde das Fenster dann ohne Mausbewegung geschlossen, zum Beispiel mit Alt+F4, beendete sich der Client bei der nächsten Mausbewegung. Die Ursache liegt in WPF: Ein Tooltip merkt sich das Fenster, in dem er aufging. Beim Schließen zieht die Karte in den Reiter zurück, der Tooltip zeigte danach auf ein Fenster, das es nicht mehr gab, und jede Mausbewegung warf „Ungültiges Fensterhandle“. Nach sechs solchen Fehlern in Folge gab der Client auf. Jetzt schließt er offene Tooltips, bevor die Karte das Fenster wechselt (`ToolTipGuard`), und wertet genau diesen Fehler auch an anderer Stelle nicht mehr als Grund zum Beenden.
- **Diagramm-Tooltip im dunklen Design unlesbar (#117):** Der Tooltip mit Node, Zeit und Wert war hellgelb mit weißer Schrift. Er nimmt jetzt die Farben des Designs. Das gilt für alle Diagramme: Dashboard, Telemetrie-Diagramm, Funk-Echo, Höhenprofil und Teilstrecken-SNR.
- **Deutsche Metrik-Namen in der englischen Oberfläche:** Die Metrik-Liste im Widget-Editor des Dashboards („Batterie (%)“, „Kanal-Auslastung (%)“, „Pakete pro Stunde“ und 21 weitere) stand fest auf Deutsch im Code, ebenso „Batterie“ und „Spannung“ als Reihen-Namen im Telemetrie-Diagramm. Beides kommt jetzt aus den Sprachdateien.
- **Log enthielt Passwörter und Schlüssel:** Jede Admin-Nachricht stand als Hex-Folge im Log, gesendete wie empfangene. Beim Laden und Speichern der Node-Konfiguration landeten so WLAN-Passwort, MQTT-Passwort, Kanal-Schlüssel und der private Schlüssel des Nodes in `meshhessen-client.log`, bei der Schlüsselprüfung die Sicherheitsnummer. Das Log nennt für solche Nachrichten jetzt nur noch Art und Größe. Wer die Bytes zur Fehlersuche braucht, schaltet sie selbst ein, siehe „Neu“. **Ältere Log-Dateien enthalten diese Zeilen noch:** vor dem Weitergeben löschen oder die Zeilen mit `payload` entfernen.
- **Nach dem Speichern der Konfiguration blieb der Client minutenlang „verbunden“:** Das Gerät startet 7 Sekunden nach dem Speichern neu. Über eine Netzwerkverbindung bemerkte der Client das nicht, die Verbindung blieb scheinbar offen, bis der Verbindungswächter nach Minuten eingriff. Jetzt weiß der Client, dass ein Neustart folgt, trennt die alte Verbindung zum passenden Zeitpunkt und verbindet neu. Gemessen an einem RAK3312 über WLAN: nach rund 30 Sekunden wieder verbunden, vorher etwa drei Minuten. Dasselbe gilt nach „Neustart“, NodeDB-Reset und Werksreset des eigenen Nodes.
- **Programm-Log wuchs unbegrenzt und wurde beim Start gelöscht:** Die Log-Datei wuchs während einer Sitzung ohne Grenze und wurde beim nächsten Start komplett gelöscht, sobald sie über 5 MB lag. Nach einem Absturz in einer langen Sitzung war die Vorgeschichte damit weg. Jetzt rolliert das Log: 5 MB je Datei, drei ältere Dateien bleiben erhalten (`meshhessen-client.1.log` bis `.3.log`), zusammen höchstens rund 20 MB. Eine zweite Instanz aus demselben Ordner schrieb bisher gar kein Log, sie bekommt jetzt eine eigene Datei.
- **Log-Ansicht im Debug-Tab bremste die Oberfläche:** Jede Log-Zeile ging einzeln an die Oberfläche, und ab 10.000 Zeilen wurde bei jeder weiteren der ganze Text kopiert und zerlegt. Die Zeilen werden jetzt gesammelt und einige Male pro Sekunde eingefügt, gekürzt wird in größeren Schritten.
- **Positions-Log:** Ein Semikolon oder Zeilenumbruch im Node-Namen verschob die Spalten der CSV-Datei, und zwei gleichzeitige Einträge konnten sich gegenseitig verdrängen.
- **Kartenstil wechseln sprang auf die Weltkarte:** Wer in den Einstellungen die Kartenquelle wechselte (Standard, OpenTopoMap, Dark) oder den Kartenmodus, fand die Rasterkarte danach ganz herausgezoomt vor. Der Ausschnitt bleibt jetzt stehen. Bei jedem solchen Wechsel hängte sich außerdem die Mausbehandlung der Karte ein weiteres Mal ein; das ist behoben.
- **Node-Liste im dunklen Design:** Beim Überfahren einer Zeile lag ein grauer Balken über ihrer oberen Kante, und eine markierte Zeile war fast weiß mit weißer Schrift. Die Zeilen nutzten die Windows-Vorlage mit festem weißem Glanz. Sie haben jetzt eine eigene Vorlage mit Glanz und Verlauf in den Farben des Designs. Das helle Design sieht aus wie zuvor.
- **Node-Konfiguration im dunklen Design:** Die Kopfbalken der Abschnitte und die schreibgeschützten Schlüsselfelder waren hell hinterlegt. Sie folgen jetzt dem Design.
- **Weitere deutsche Texte in der englischen Oberfläche:** „(Quelle)“ im Traceroute-Fenster sowie „Speichern...“, „Gespeichert! …“ und die Fehlermeldungen beim Laden und Speichern der Node-Konfiguration.
- **Traceroute zählte Stationen als Hops:** Ein direkter Funkweg stand als „2 Hops“ da, gezählt wurden Start und Ziel. Die Zeile heißt jetzt „2 Stationen · Positionen bekannt: 1“.
- **Deutsche Texte im Kanäle-Tab und auf der Karte:** Die Meldungen beim Hinzufügen und Löschen von Kanälen und die Beschriftung „Ich“ am eigenen Standort der Rasterkarte standen fest auf Deutsch im Code. Sie kommen jetzt aus den Sprachdateien.
- **Netz-LEDs werteten weitergeleitete Pakete als Signal des Absenders:** Wetter/KT, LZ-SNR und NB rechneten mit allen Paketen, die einen SNR trugen. Bei einem weitergeleiteten Paket misst das Funkgerät aber den letzten Weiterleiter, nicht den Absender. So galten Nodes mit mehreren Hops als „Nachbarn“, und ihr „Trend“ war der Wechsel zwischen Weiterleitern. In der Testdatenbank waren 13 von 14 ausgewerteten Nodes keine direkten Nachbarn. Die drei LEDs werten jetzt nur noch Direktempfang aus. Dasselbe gilt für Trend, SNR-Statistik und Nachbarliste im Telemetrie-Fenster eines Nodes.
- **Trend aus Paket-Häufungen:** Sendet ein Node drei Pakete binnen Sekunden, machte die Ausgleichsgerade aus 2 dB Unterschied eine Steigung von Dutzenden dB pro Stunde und meldete einen „Problem-Nachbarn“. Der Trend wird jetzt aus Medianen je Zeitabschnitt mit dem Theil-Sen-Schätzer gebildet und zählt erst, wenn die Daten einen echten Teil des Fensters abdecken.
- **LZ-SNR gab der eigenen Antenne die Schuld für einen einzelnen Nachbarn:** Die LED nahm den Mittelwert aller Langzeit-Trends. Ein Nachbar, der umgezogen ist, zog ihn ins Rote. Jetzt zählt der Median, und die meisten Nachbarn müssen gemeinsam fallen. Mit weniger als zwei auswertbaren Nachbarn bleiben Wetter/KT, LZ-SNR und NB grau und sagen im Tooltip, wie viele Nachbarn genug Daten haben.
- **Empfangsrate brach bei jedem Sonnenauf- und -untergang ein:** Im Zwei-Stunden-Fenster zählten nur die Pakete seit dem Wechsel, geteilt wurde durch volle zwei Stunden. Zehn Minuten nach Sonnenuntergang stand die Rate bei rund 8 %. Das Fenster beginnt jetzt frühestens beim Wechsel und wird erst nach einer Viertelstunde bewertet.
- **Empfangsrate: Vergleichswert verdünnt, MQTT mitgezählt:** Der übliche Wert teilte die Pakete durch alle Stunden des Zeitraums, auch durch die, in denen der Client nicht lief. In der Testdatenbank lagen Daten in 10 von 168 Stunden vor, der Vergleichswert war damit um den Faktor 17 zu klein und ein Einbruch nie zu sehen. Jetzt zählt der Median über die Stunden mit Aufzeichnung. Außerdem zählten Pakete vom MQTT-Broker mit, dort 56 % aller Pakete; ein Funkausfall blieb unsichtbar, solange der Broker lieferte. Gezählt wird jetzt nur Funkempfang. Ist der Client verbunden und hört nichts, sinkt die Rate auf null; ist er nicht verbunden, gibt es keine Aussage. Eine Pause zwischen zwei Sitzungen zählt nicht als Funkstille.
- **Kanalauslastung im Mesh-Health-Wert:** Gemittelt wurde der letzte Wert jedes Nodes der vergangenen Tage, auch von Nodes, die nur über MQTT kamen und einen ganz anderen Kanal messen. In der Testdatenbank waren das 129 Nodes, von denen 2 einen Wert aus den letzten drei Stunden hatten. Es zählen jetzt der eigene Node und seine direkt gehörten Nachbarn mit Werten der letzten 3 Stunden.
- **Mesh Health zeigte 100 % ohne Daten:** Ein Teil ohne Daten zählte als fehlerfrei. Ohne Traceroutes konnte der Wert nicht unter 60 % fallen, ganz ohne Daten stand „100 %“ in Grün da. Der Wert wird jetzt aus den Teilen gebildet, die Daten haben; ohne Daten steht dort „–“ und die LED ist grau.
- **Pfad-LED rechnete mit falschen Werten:** Ein unbekannter SNR im Traceroute (Kennwert −128) ging als −32 dB in die Hop-Kosten ein, ebenso die 0 eines MQTT-Abschnitts. Die Streuung wurde über alle Strecken zusammen gebildet, verschiedene Strecken galten also als Unruhe. Die letzte Strecke zum eigenen Node und direkte Verbindungen fehlten ganz. Die Hop-Kosten kommen jetzt aus den sauber zugeordneten Streckenmessungen, die Streuung je Strecke. Ein Traceroute, dessen Antwort direkt zurückkam, obwohl der Hinweg über Relais lief, hinterließ gar keine Zeile. Bei den Wegwechseln wurden Traceroutes verschiedener eigener Nodes zum selben Ziel miteinander verglichen.
- **SNR von genau 0,0 dB wurde verworfen:** Der Wert galt als „keine Messung“. Er ist ein gültiger Messwert und wird jetzt gespeichert, sobald ein RSSI dabei ist.
- **Mesh-Health-Widget im Dashboard:** Die Kacheln je Node zeigten für jeden Node fast dasselbe, nämlich die Auswertung aller anderen Nodes. Sie beschreiben jetzt die Verbindung zu genau diesem Node. Der Tooltip des Gesamtwerts war fest deutsch und nannte nachts die Tag-Baseline; beides ist behoben, auch in der Leiste des Hauptfensters.
- **„Nachrichten-DB leeren“ ließ Nachrichten zurück (Nutzermeldung):** Der Knopf im Kanäle-Tab leerte nur die Datei, die nach dem aktuellen Kanalnamen benannt ist. Ein Kanal hat aber mehrere Dateien: Nachrichten, die vor dem Laden der Kanalliste eintreffen, landen unter dem Platzhalter „Kanal 1“, und eine Umbenennung lässt die alte Datei stehen. Beim Start liest der Client alle Dateien, die „gelöschten“ Nachrichten waren also wieder da. In der Testinstanz lagen 56 von 66 Nachrichten eines Kanals in der zweiten Datei. Der Knopf leert jetzt alles, was zu diesem Kanal gespeichert ist. Dazu verschwinden die Nachrichten sofort aus der Ansicht, die Statuszeile nennt die Anzahl, und der Zeitraum-Dialog folgt dem dunklen Design. Auch das Nachladen älterer Nachrichten beim Hochscrollen liest jetzt alle Dateien des Kanals.
- **„Kanal-DBs leeren“ und „Alle DM-Nachrichten leeren“ ohne Rückfrage und ohne Rückmeldung:** Beide Knöpfe in den Einstellungen löschten sofort und zeigten nichts an. Sie fragen jetzt nach, räumen auch die Ansicht auf und nennen die Anzahl. Ist die Nachrichten-Datenbank abgeschaltet, sagen sie das, statt nichts zu tun.
- **Traceroutes wurden unvollständig gespeichert:** Gespeichert wurden nur die Weiterleiter des Rückwegs, jeweils mit dem Hinweg-SNR gleicher Position. Das stimmt bei einem Weiterleiter und ist bei jedem längeren Weg falsch zugeordnet. Die letzte Strecke beider Richtungen fehlte, eine direkte Verbindung hatte gar keinen SNR. Jetzt werden beide Richtungen gespeichert, je eine Zeile pro Empfänger mit dem SNR, den er gemessen hat. „Traceroutes aus DB laden“ zeigt damit Hin- und Rückweg so, wie sie gemeldet wurden, auch direkte Verbindungen. Ältere Zeilen bleiben lesbar. Die SNR-Statistik und der SNR-Verlauf einer Teilstrecke auf der Karte kommen jetzt aus den Streckenmessungen und nicht mehr aus der Position in der Tabelle.
- **Netz-LEDs mischten die Daten mehrerer eigener Geräte:** Eine `telemetry.db` dient allen Geräten, mit denen der Client nacheinander verbunden ist. Was ein Node am einen Standort hörte, ging in die Trends, den Empfangs-Vergleichswert und die Pfade des anderen ein. Ein Gerätewechsel sah dadurch aus wie ein Signaleinbruch. Jeder Empfang nennt jetzt den Node, der ihn gehört hat, und die LEDs werten nur noch den verbundenen aus. Bei den Pfaden zählen nur dessen eigene Traceroutes. Zeilen aus älteren Versionen nennen keinen Empfänger und zählen wie bisher für jedes Gerät, bis sie aus dem Zeitfenster gefallen sind.
- **Netz-LEDs rechneten nur alle zehn Minuten neu:** Sie rechnen jetzt alle fünf Minuten und zusätzlich, sobald das eigene Funkgerät seine Zähler meldet.

### ✨ Neu

- **Informationen über einen gewählten Kanal anfordern (#114):** „📥 Informationen anfordern“ sendet auf dem Kanal, auf dem der Node zuletzt gehört wurde, sonst auf dem primären. Direkt darunter steht jetzt **„📥 Anfordern über Kanal“**: erst den Kanal wählen, dann die Art der Information. Es antwortet nur, wer den Kanal auch hat. Bei einer Positionsanfrage gilt die Positionsgenauigkeit, die der Node für diesen Kanal eingestellt hat. Das Menü gibt es überall, wo es das bisherige gibt: Node-Liste, Kachelansicht, Karte, Nachricht und Chat-Liste. Die Statuszeile nennt den Kanal. Benutzer-Info und Position gehen immer mit dem Kanalschlüssel auf die Reise; Telemetrie-Anfragen an einen Node mit bekanntem Schlüssel verschlüsselt aktuelle Firmware ohnehin direkt für den Empfänger.
- **Sortierpfeil in der Node-Liste (#118):** Die Kopfzeile der sortierten Spalte zeigt ▲ für aufsteigend und ▼ für absteigend. Die Spaltenüberschriften bleiben für Bildschirmleser benannt.
- **Kanalliste: Bodensee (#119):** Der Kanal „Bodensee“ (Baden-Württemberg, Region Bodensee) steht in `CHANNELS.csv` und damit im Kanal-Browser.
- **Schlüsselprüfung nennt die Firmware als Ursache:** Der Hardwaretest zeigte, dass die Prüfung zwischen einem Node mit 2.8.3 und einem mit 2.7.21 nie zustande kommt. Die Firmware hat den Ablauf mit 2.8.0 geändert: Die anfragende Seite erwartet seither den Schlüssel der Gegenseite in der Antwort und verwirft die Antwort älterer Nodes. Die angefragte Seite zeigt eine Sicherheitsnummer, die anfragende wird nie nach ihr gefragt. Die Meldungen „Keine Antwort“ und „Prüfung abgelaufen“ nennen das jetzt: beide Nodes ab 2.8 oder beide mit 2.7.
- **Debug-Schalter „Schlüssel und Passwörter ins Log schreiben“:** In den Einstellungen unter Debug, standardmäßig aus. Eingeschaltet stehen Admin-Nachrichten wieder vollständig im Log. Die beiden Schalter für Rohdaten („Serielle Daten-Debug“ und „Bluetooth-Debug“) sagen jetzt im Namen, dass ihr Mitschnitt Schlüssel und Passwörter enthält. Das Log vermerkt mit einer `[LOG]`-Zeile, ab wann einer dieser Schalter an war, damit man einem weitergegebenen Log ansieht, was darin steht.
- **Log-Stufen und schlanke Log-Datei:** Der Logger kennt jetzt vier Stufen: Detail (`DBG`), Ereignis (`INF`), Warnung (`WRN`) und Fehler (`ERR`). Jede Zeile trägt ihre Stufe. Alle 805 Aufrufstellen sind eingestuft; rund 80 davon sind Detailzeilen zu einzelnen Paketen, Nodes und Schritten. Diese Zeilen stehen standardmäßig nicht mehr in der Datei: Ein Verbindungsaufbau braucht rund 50 statt 900 Zeilen, im laufenden Betrieb kommen nur noch Ereignisse hinzu. Verloren geht dabei nichts: Die letzten 300 Detailzeilen bleiben im Speicher und werden vor einer Warnung oder einem Fehler nachgetragen (Kennzeichen `CTX`, höchstens alle 30 Sekunden). Der neue Schalter **„Ausführliches Log“** unter Einstellungen, Debug schreibt wieder jede Zeile sofort. Der Debug-Tab zeigt in beiden Fällen alle Zeilen live. Zeilen hinter den bisherigen Debug-Schaltern (Nachrichten-Debug, Hex-Dump, Device-Log, Bluetooth-Debug) erscheinen unverändert, sobald ihr Schalter an ist.
- **Kanäle-Tab im Stil der Node-Liste:** Der Tab war der letzte im alten Tabellen-Look. Jede Zeile zeigt jetzt den Slot als Abzeichen (der primäre Kanal grün), den Namen, die Rolle und die Art der Verschlüsselung: AES-256, AES-128, öffentlicher Standardschlüssel, Schlüssel des Primärkanals oder unverschlüsselt. Dazu die MQTT-Richtung (Uplink, Downlink) und die Positionsgenauigkeit des Kanals, zum Beispiel „≈ 2,9 km“. Die Kopfzeile nennt die belegten Slots, eine leere Liste sagt, warum sie leer ist.
- **Kanalschlüssel standardmäßig verdeckt:** Die Schlüssel standen bisher im Klartext in der Liste und damit in jedem Screenshot. Sie sind jetzt verdeckt, bis „Schlüssel anzeigen“ angehakt wird; der Haken gilt bis zum Beenden. Ein Knopf neben jedem Schlüssel kopiert ihn in die Zwischenablage, auch verdeckt. „PSK kopieren“ im Rechtsklick-Menü bleibt.
- **Einstellungen in sieben Seiten:** Der Reiter war eine einzige Spalte mit 18 Gruppen über etwa fünf Bildschirmhöhen. Links steht jetzt eine Navigation: Allgemein, Benachrichtigungen, Karte, Nachrichten, Daten und Analyse, Kiosk, Debug. Verbindung und Bluetooth stehen damit vorn statt fast am Ende. Alle Schalter behalten Namen und Funktion. Umgezogen sind nur drei: Funk-Echo hat eine eigene Gruppe, die Strahlungseinheit µSv/h steht bei den Umweltdaten, „Direktnachrichten im Client anzeigen“ bei den Nachrichten. „Einstellungen speichern“ gilt weiter für alles zusammen, und „Ungespeicherte Änderungen“ erscheint auch für Seiten, die gerade nicht zu sehen sind.
- **„Kanäle aus Liste“ im neuen Stil:** Das Fenster nutzt dieselben Zeilen und Chips wie der Kanäle-Tab. Jede Zeile zeigt Region, Art der Verschlüsselung und ob die Liste MQTT empfiehlt. Kanäle, die das Gerät schon hat, sind grün markiert und lassen sich nicht doppelt hinzufügen; bisher kam die Meldung erst nach der Auswahl. Neu sind die Suche über Name, Region und Bemerkung in einem Feld, der Doppelklick zum Hinzufügen und die Statuszeile mit Trefferzahl und Herkunft der Liste. Die Meldungen des Fensters waren fest deutsch.
- **LED „Funk“: das eigene Funkgerät aus Sicht der Firmware.** Die Firmware führt Zähler über ihr Funkgerät (LocalStats) und meldet sie von sich aus alle 15 Minuten. Der Client hat sie gespeichert, aber nicht ausgewertet. Er ruft sie jetzt direkt nach dem Verbinden und danach alle fünf Minuten selbst vom eigenen Node ab; die Anfrage bleibt im Node und kostet keine Sendezeit. Am Heltec V3 mit Firmware 2.8.1 kam die Antwort Sekunden nach dem Verbinden. Die neue LED neben „PS“ zeigt für die letzten drei Stunden den Anteil fehlerhafter Pakete (gelb über 30 %, rot über 40 %), das Grundrauschen gegen den üblichen Wert dieses Nodes (gelb ab 4 dB, rot ab 8 dB darüber) und verworfene Sendungen. Der Tooltip nennt dazu, wie viele Pakete mehrfach gehört wurden und wie viele Weiterleitungen der Node abgebrochen hat, weil ein anderer schneller war.
- **Antenne oder Störquelle:** Wird LZ-SNR gelb oder rot, sagt der Tooltip jetzt, woran es wahrscheinlich liegt. Steigt das Grundrauschen im selben Zeitraum, ist es eine Störquelle in der Nähe. Bleibt es gleich, ist es die eigene Seite: Antenne, Kabel, Stecker oder Standort.
- **Eigene Sendezeit gegen die Duty-Cycle-Grenze:** Die LED „Funk“ wird gelb ab der Hälfte der Grenze der Region (EU868: 10 % pro Stunde), ab da hält die Firmware selbst Pakete zurück, und rot ab 90 %. Die Sendezeit geht mit 10 % in den Mesh-Health-Wert ein.
- **Pfad-LED kennt das Modem-Preset:** Die Hop-Kosten maßen den SNR auf einer festen Skala bis −20 dB. Wie viel ein SNR wert ist, hängt aber vom Preset ab: ShortSlow dekodiert bis etwa −10 dB, LongFast bis −17,5 dB. Die Kosten richten sich jetzt nach der Reserve über der Dekodiergrenze des Presets, das der verbundene Node meldet. Der Tooltip nennt Median, Reserve und Grenze.
- **Wegwechsel als Anteil statt pro Stunde:** „Änderungen pro Stunde“ nannte zehn Traceroutes binnen zehn Minuten instabil und dieselben zehn über eine Woche verteilt ruhig. Jetzt zählt der Anteil der Traceroutes, die einen anderen Rückweg nahmen, zum Beispiel „3 von 12 (25 %)“. Weil wechselnde Wege in einem Flutungs-Mesh normal sind, zählt der Anteil nur noch mit 5 % statt 30 % zum Mesh-Health-Wert und erst ab vier Vergleichen.
- **Mesh Health aus sechs Teilen:** Funkstrecken 25 %, Wegwechsel 5 %, Empfangsrate 25 %, Kanalauslastung 20 %, Funkgerät 15 %, eigene Sendezeit 10 %.
- **Grenzwerte an Felddaten geprüft:** Gegen 80 Tage Aufzeichnung einer Station waren mehrere Grenzen zu empfindlich. Ein Fünftel aller 6-Stunden-Fenster lag unter der alten Grenze für „fallend“ von −0,5 dB/h, und 31 % aller 7-Tage-Fenster unter der roten Grenze von −0,2 dB/Tag. Neu: kurzfristig fallend ab 6 dB Verlust über das Fenster (−1 dB/h bei 6 Stunden), Problem-Nachbar ab 9 dB, LZ-SNR gelb ab −0,5 und rot ab −1 dB/Tag. Die Empfangsrate zieht erst unter 70 % des üblichen Werts Punkte ab, weil jedes dritte Zwei-Stunden-Fenster von sich aus unter 80 % lag. Alle Grenzen stehen jetzt an einer Stelle im Quelltext.

### 📖 Handbuch und Doku

- **Display spiegeln:** Abschnitt neu gegliedert in Öffnen, Voraussetzungen und Bedienung, mit zwei Aufnahmen von einem RAK mit E-Ink-Display. Neu steht dort, dass die Spiegelung bei Geräten mit der Touch-Oberfläche MUI in den Standard-Builds der Firmware nicht eingeschaltet ist.
- **Neue Bilder:** Anfordern über Kanal, sortierte Node-Liste, Node-Info mit Entfernung und Richtung, Node-Konfiguration, Schlüsselprüfung in drei Schritten, DM-Fenster, Funk-Echo mit Journal, Radar und Zähler, Traceroute-Fenster, Virtual Node mit verbundenem Client, MeshStick-Assistent, Firmware-Assistent Schritt 1 und 2, Firmware vorab laden, Karte im eigenen Fenster, Widget-Editor und Diagramm mit Warn- und Alarmzone, Verbindungsleiste mit Netzwerk-Nodes. Dazu Schwellwert-Benachrichtigung, Kiosk im gesperrten Zustand, Funk-Echo-Einblendung, Funk-Echo-Lagebild, die drei Kartenstile im Vergleich und die Debug-Schalter. Von der Screenshot-Wunschliste sind nur noch der Verbindungsdialog der Handy-App und das Bild der Handbuch-Startseite offen.
- **Schlüssel prüfen:** Der Abschnitt nennt jetzt die Firmware-Generation als Voraussetzung.
- **Programm-Log:** Neuer Abschnitt im Schnellstart: Stufen und nachgetragene Detailzeilen, Größe und Rollieren, was im Log steht und was nicht, die Debug-Schalter, worauf vor dem Weitergeben zu achten ist.
- **Korrektur:** Bluetooth-Adresse und nRF52-Bootloader-Version meldet schon Firmware 2.8.3, nicht erst 2.8.4. Das Handbuch nannte 2.8.4; belegt am RAK3312 mit 2.8.3 und im Firmware-Quelltext des Tags.
- **README und Website:** Display-Spiegelung, Schlüsselprüfung, Netzwerk-Nodes und Firmware-Assistent ergänzt; das Dashboard hat 14 Widget-Typen, dort standen noch 11.
- **Kanäle verwalten:** Neuer Abschnitt auf der Seite „Nachrichten“: die Spalten des Kanäle-Tabs, die Arten der Verschlüsselung, verdeckte Schlüssel und die Knöpfe unter der Liste, mit neuem Bild. Das alte Bild der Kanalliste zeigte Schlüssel im Klartext und ist aus dem Handbuch entfernt.
- **Kartenstile im Vergleich, zwei Zoomstufen:** Das Vergleichsbild zeigt die drei Stile jetzt in der Übersicht und in einer Nahansicht mit Ortsrand, Wald und Feldern.
- **Lagebild in Bewegung:** Eine kurze Animation zeigt, wie ein Traceroute seinen Weg über fünf Stationen auf das Lagebild zeichnet.
- **Netz-LEDs und Mesh Health:** Die Seite „Messwerte“ beschreibt Trendrechnung, Hop-Kosten, Pfad-Wechselrate, Empfangsrate und die Schwellen jeder LED neu. Die Hop-Kosten standen dort als „Durchschnitt der Hop-Anzahl“; sie kommen aus den SNR-Werten der Strecken. Die Tabelle der LED-Farben nannte Regeln, die es im Programm nie gab.
- **Einstellungen und Kanäle aus Liste:** Beide mit neuem Bild, die Seiten der Einstellungen stehen im Schnellstart.
- **Messwerte:** Neuer Abschnitt zum eigenen Funkgerät mit den Grenzen der LED „Funk“, die Dekodiergrenze je Modem-Preset als Tabelle, die sechs Teile des Mesh-Health-Werts mit Gewicht, und ein Bild der LED-Leiste mit den neuen Tooltips. Dazu Abhilfen für jede neue Anzeige: schwache Funkstrecken, viele fehlerhafte Pakete, gestiegenes Grundrauschen, Sendezeit nahe der Duty-Cycle-Grenze.
- **Website und Glossar:** Die Messwerte-Hilfe auf der Startseite der Website stand noch auf dem alten Stand und ist in beiden Sprachen nachgezogen. Das Glossar erklärt neu: fehlerhafte Pakete, Dekodiergrenze, Duty-Cycle und Mesh Health.

---

## [1.7.4] - 2026-12-13

Nachzug zu Firmware 2.8.3 und dem 2.8.4-Nightly, dazu drei Beiträge von chrishaef (#110, #111, #112) und zwei Wünsche aus den Issues (#107, #113). Die Firmware-Funktionen sind noch nicht gegen ein Gerät mit 2.8.3 getestet.

### 🐛 Fehlerbehebungen

- **Akku-Spalte der Node-Liste:** Drei Fehler. (1) Extern versorgte Nodes standen mit „101%“ da – die Firmware meldet Stufe 101 für „am Netz oder ohne Akku“; jetzt steht dort 🔌, und die Sortierung setzt sie über 100 %. (2) Jedes Node-Info-Paket (und jede Node-DB-Zeile ohne Messwerte) setzte die Spalte auf „-“ zurück, bis die nächste Telemetrie kam. (3) Nach dem Start blieb die Spalte leer, obwohl der Wert aus der Telemetrie-DB bekannt war und der Akku-Punkt schon farbig leuchtete. Text, Kachel und Punkt hängen jetzt an einem einzigen Wert (`BatteryValue`); eine Node-DB-Zeile ohne Akkustand zeigt „-“ statt „0%“.
- **Wegpunkte und Zeitabgleich nach dem Verbinden:** Der Protokoll-Dienst wird bei jedem Verbinden neu angelegt, die Abos für „Wegpunkt empfangen/gelöscht“ und „Uhr des Nodes weicht ab“ hingen aber nur am ersten Exemplar. Live empfangene Wegpunkte erschienen deshalb erst nach einem Neustart auf der Karte, der automatische Zeitabgleich lief nie. Solche Abos liegen jetzt an einer Stelle (`WireSharedProtocolEvents`), die alle drei Verbindungswege aufrufen.
- **Remote Admin meldete „gespeichert“, ohne dass der Node geantwortet hatte:** siehe „Bestätigte Schreibvorgänge“ unten.
- **Telemetrie-Datenbank stempelte mit der Verarbeitungszeit:** Geräte- und Umweltwerte, Funkstatistik, Paketempfang, Funkstrecken, Positionen, Traceroutes und Wegpunkte bekamen die Uhrzeit, zu der der Client das Paket verarbeitete. Ein Rückstand nach dem Verbinden landete damit gesammelt auf dem Verbindungszeitpunkt. Jetzt zählt die Empfangszeit des Nodes (`rx_time`), sofern sie plausibel ist; sonst wie bisher die aktuelle Zeit. Das Verbindungsgedächtnis („zuletzt direkt gehört“) läuft nur noch vorwärts, ein altes Paket aus dem Rückstand überschreibt keinen frischeren Kontakt. Funk-Echo führt Anfragen aus dem Rückstand mit ihrer echten Zeit im Journal, blendet dafür aber weder Hinweis noch Toast ein; das gilt nur noch für Anfragen der letzten drei Minuten.
- **Luftqualität, Strom-, Gesundheits- und Host-Messwerte wurden nicht gespeichert:** Der Client forderte diese Telemetrie-Arten an und zeigte sie im Telemetriefenster, legte sie aber nirgends ab, auch nicht bei Paketen aus dem Mesh. Jetzt landen alle sechs Arten in der Datenbank: Feinstaub (PM1, PM2.5, PM4, PM10, Partikelzahlen), CO₂, VOC- und NOx-Index, Formaldehyd, Spannung und Strom der Kanäle 1 bis 3, Puls, Sauerstoffsättigung, Körpertemperatur sowie Laufzeit, freier Speicher, Plattenplatz und Last eines Linux-Hosts. Die 44 neuen Messgrößen stehen im Dashboard zur Auswahl. Als Kartenebene gibt es nur die ortsbezogenen (Feinstaub, CO₂, VOC, NOx, Formaldehyd). Weil jede Telemetrie-Art als eigene Zeile gespeichert wird, setzt sich der „aktuelle Messwert“ eines Nodes jetzt je Messgröße aus dem neuesten Wert der letzten sechs Stunden zusammen.
- **Eigene Pakete zählten in der Paketstatistik mit:** Was der verbundene Node selbst erzeugt und nur ans Programm reicht (eigene Telemetrie, eigene Position), stand als „empfangenes Paket“ in der Statistik. Diese Pakete werden weiter ausgewertet, aber nicht mehr als Empfang gezählt. Bereits gespeicherte Zeilen des eigenen Nodes werden beim Verbinden entfernt.
- **„(veraltet)“ an den Modem-Presets war fest deutsch:** Die Markierung an LONG_SLOW und VERY_LONG_SLOW kommt jetzt aus den Sprachdateien und richtet sich nach den Protobufs. Ein dort neu als veraltet markiertes Preset wird ohne weiteres Zutun gekennzeichnet, auch im MeshStick-Assistenten, der bisher keine Markierung hatte.
- **Abmelden beim Trennen hing an einem freien Hintergrund-Thread:** Beim Trennen meldet sich der Client beim Gerät ab und wartet darauf höchstens 1,5 Sekunden. Die Abmeldung lief über den gemeinsamen Thread-Pool. Waren dort alle Threads beschäftigt, verstrich die Frist, bevor überhaupt gesendet wurde, und das Gerät hielt die Sitzung bis zu 15 Minuten offen. Sie läuft jetzt auf einem eigenen Thread.

### ✨ Neu

- **Nodes behalten ihre Geschichte, wenn sich ihre Nummer ändert (Firmware 2.8):** Seit 2.8 ist die Node-Nummer die CRC32 des Public Keys. Jeder Node bekommt also beim ersten Start nach dem Upgrade von 2.7 eine neue Nummer, ebenso nach einem Werksreset oder mit neuem Schlüssel. Bisher erschien so ein Node als Fremder, sein DM-Verlauf, seine Telemetrie, Notiz, Farbe und sein Favorit blieben an der alten Nummer hängen. Jetzt erkennt der Client den Umzug – derselbe Public Key unter einer anderen Nummer, **und** die neue Nummer ist genau die CRC32 dieses Schlüssels – und zieht alles um: Nachrichten-DBs (Absender, Empfänger, DM-Partner), telemetry.db (Pakete, Telemetrie, Positionen, RF-Links, Link-Gedächtnis), Schlüssel-Datei, Farbe/Notiz/Pin/Favorit/Stationsname, Dashboards, Abfrageplan, die offene Unterhaltung. Die Zeile in der Node-Liste bleibt dieselbe und zeigt nur die neue Nummer. Die alte Nummer gilt als abgelöst: Ihre veraltete Node-DB-Zeile kommt nicht als Geist zurück; präsentiert jemand unter ihr einen *anderen* Schlüssel, ist sie wieder frei. Eine Nummer, die nur einen fremden Schlüssel kopiert, ohne dessen CRC zu sein, bewegt nichts – sonst könnte jeder per Node-Info einen fremden Verlauf an sich ziehen. Das **eigene Gerät** wird zusätzlich über die Verbindung verfolgt: an einer zweiten `my_info` in derselben Sitzung (so meldet die Firmware den Wechsel ab 2.8.2) und an der Hardware-Kennung (`device_id`) über Verbindungen hinweg – das deckt auch einen neuen Schlüssel ab. Die Android-App verfährt in ihrer Datenbank nach denselben Regeln.
- **Meldungen des Geräts werden angezeigt, in der Sprache der Oberfläche:** Die Firmware schickt Warnungen und Ablehnungen an die App – Duty-Cycle-Limit, gebremster Traceroute, Kanal ohne Verschlüsselung, doppelt vergebener Schlüssel, MQTT-Server nicht erreichbar, abgelehnte Einstellungen. Der Client schrieb sie bisher nur ins Log. Jetzt erscheinen sie als Hinweis unter dem Verbindungsstatus (gelb = Warnung, grün = Info, rot = Fehler), in der Statuszeile und als Windows-Benachrichtigung, wenn das Fenster nicht aktiv ist. Ab Firmware 2.8.3 trägt jede Meldung einen Typ; für alle 49 Typen gibt es deutschen und englischen Text, der Wortlaut der Firmware steht darunter, wo er Konkretes nennt (welcher Kanal, wie viele Minuten). Ältere Firmware: der englische Text des Geräts. Dieselbe Meldung wiederholt sich frühestens nach 30 Sekunden.
- **Remote Admin – bestätigte Schreibvorgänge:** „Speichern“ meldete Erfolg, sobald die Pakete draußen waren. Jetzt wird jede Änderung verfolgt und am Ende steht, was der Ziel-Node geantwortet hat: alles bestätigt, Teile abgelehnt (mit Grund je Abschnitt) oder Teile unbeantwortet. Der Beginn der Änderung wird abgewartet – lehnt der Node dort ab (kein Admin-Schlüssel), geht nichts Weiteres raus. Ein abgelaufener Sitzungsschlüssel (der Node behält ihn 300 Sekunden, beim Bearbeiten schnell überschritten) wird einmal erneuert und der Vorgang wiederholt. Hintergrund: Firmware ab 2.8.3 beantwortet eine abgelehnte Änderung mit einem NAK samt Grund; ältere Firmware bestätigte sie wie eine angenommene – der Client weist bei solchen Zielen darauf hin. Neustart, Herunterfahren, Node-DB-Reset und Favoriten zeigen ebenfalls die Antwort des Nodes.
- **Abgelehnte eigene Anfragen:** Firmware 2.8.3 beantwortet eine zu früh wiederholte Positions-, Telemetrie- oder Traceroute-Anfrage mit `RATE_LIMIT_EXCEEDED`, statt sie still zu verwerfen. Der Client zeigt das als Hinweis mit dem Namen des Ziels.
- **Nicht zugestellt – mit Grund im Klartext:** Der Tooltip am ⚠ nannte nur den Fehlernamen. Jetzt steht dort für alle Routing-Fehler ein Satz, der Name bleibt in Klammern dahinter. Wichtig für Direktnachrichten ab Firmware 2.8.4: `PKI_UNKNOWN_PUBKEY` („der Empfänger kennt deinen Schlüssel noch nicht – dein Node hat ihm seine Node-Info nachgeschickt, einfach erneut senden“) und `NO_CHANNEL` (der Empfänger hat einen veralteten Schlüssel von dir). Firmware 2.8.0 bis 2.8.3 antwortete in diesen Fällen gar nicht. Dieselben Texte nutzt Remote Admin.
- **Weg der Weiterleitung:** Der graue Doppelhaken sagt jetzt, wie die Kopie gehört wurde – „per Funk gehört“ oder „nur über MQTT gehört, die Funk-Wiederholungen laufen weiter“ (ab Firmware 2.8.3 trägt die Bestätigung den Übertragungsweg). Das erklärt den Fall, dass eine weitergeleitete Nachricht später trotzdem `MAX_RETRANSMIT` meldet.
- **Signierte Pakete (🔏):** Hat das Funkgerät die XEdDSA-Signatur einer Nachricht gegen den Schlüssel des Absenders geprüft, trägt die Sprechblase ein 🔏 (Kanal-Chat und DM-Fenster, auch nach dem Laden aus der Datenbank). In der Node-Liste steht 🔏 in der Schlüsselspalte, im Node-Info-Fenster „signiert seine Pakete“.
- **Display-Spiegelung mit Fernbedienung, Knopf im Kopf:** Der Knopf 🖥 neben dem Dashboard-Knopf öffnet die Spiegelung, sobald das verbundene Gerät ein Display meldet (Firmware 2.8.3). Neu im Fenster: „🎮 Fernbedienung“ reicht Pfeiltasten, Enter (Auswählen), Esc (Zurück), getippten Text und – bei Touch-Geräten und der Farb-Oberfläche – Klicks ins Bild an das Gerät weiter (Rechtsklick = langes Drücken); dazu Tasten ◀ ▲ ▼ ▶ OK Zurück und „Bild anfordern“. Die Anfrage geht jetzt mit Bestätigung raus: Lehnt das Gerät ab (gesperrt, alle Spiegel-Plätze belegt) oder antwortet es nicht, steht das im Fenster statt „Warte auf erstes Bild“. Es öffnet nur noch ein Spiegel-Fenster.
- **Akku des verbundenen Nodes im Kopf:** Neben Verbindungsstatus und Bluetooth-Signal steht 🔋 mit Prozent oder 🔌 bei externer Versorgung, unter 50 % gelb, unter 20 % rot; der Tooltip nennt die Spannung.
- **Signatur-Richtlinie richtig beschrieben:** Die Richtlinie steuert auch das Signieren. „Kompatibel“ signiert nie; „Ausgewogen“ und „Strikt“ signieren Broadcasts, Node-Info und Position (64 Byte, eine dafür zu lange Nachricht geht unsigniert raus). Die Auswahltexte und die Erklärung nannten bisher nur das Annehmen.
- **Protobufs auf dem Stand des 2.8.4-Nightly** (`baf8ce9`): neue Hardware-Namen (Meshnology W15, M5Stack SolarNode), Sensortypen INA228, MAX31865 und SGP40, Typen der Geräte-Meldungen, BLE-Adresse und nRF52-Bootloader-Version in den Metadaten.
- **MeshStick-Assistent:** Das offizielle Meshtastic-Release führt ab 2.8.3 die Windows-MSI (`meshtasticd-2.8.3-x64.msi`); die Quelle „Offizielle Meshtastic-Releases“ liefert damit Builds. Paketierung, Dienstname, Pfade und Konfiguration sind von 2.8.2 bis 2.8.4 unverändert – die Logik des Assistenten passt weiter. Standardquelle bleibt der Meshhessen-Build.
- **Netzwerk-Nodes: Favoriten, Verlauf und Suche im lokalen Netz (#113):** Das Feld „Host“ ist jetzt eine Liste. Sie zeigt gespeicherte Nodes mit eigenem Namen (★), die zuletzt verbundenen Adressen mit dem Namen des Nodes dahinter (🕘) und Nodes, die auf eine Suche im lokalen Netz antworten (🔍). Der Knopf ★ speichert die eingetragene Adresse unter einem Namen, benennt sie um oder entfernt sie. Der Knopf 🔍 sucht per mDNS nach Meshtastic-Nodes, wie es die Handy-Apps tun; die Firmware meldet dabei Kurzname und Node-ID. Die Suche erreicht nur Nodes im selben Netz.
- **Eigener Standort wählbar (#107):** Unter Einstellungen → Karte gibt es „Standort des verbundenen Nodes als eigenen Standort verwenden“. Pin, Entfernungen, Richtungen und Tag/Nacht richten sich dann nach der Position, die der verbundene Node meldet. Meldet er keine, gilt der im Client gesetzte Standort. Die Voreinstellung bleibt der im Client gesetzte Standort.
- **Fensterposition merken, Karte im eigenen Fenster (#109, PR #112 von chrishaef):** Das Hauptfenster merkt sich Größe, Position und „maximiert“, ebenso das Funk-Echo-Fenster. Ein Rechtsklick auf den Reiter „Karte“ bietet „Eigenes Fenster“: Die Karte zieht in ein eigenes Fenster um und lässt sich „Zurückholen“. Waren Echo- oder Kartenfenster beim Beenden offen, öffnen sie sich beim nächsten Start wieder. Eine gemerkte Position auf einem nicht mehr angeschlossenen Bildschirm wird verworfen. Behoben dabei: Das Funk-Echo-Fenster ließ sich nach dem Schließen nicht erneut öffnen. Bei der Übernahme ergänzt: Das Kartenfenster bekommt Rahmen und Hintergrund des Farbschemas, sonst stünde die Werkzeugleiste im dunklen Modus hell auf Weiß.
- **Node-Info: Entfernung, Richtung und Positionsanfrage (PR #111 von chrishaef):** Unter der Position stehen Entfernung und Richtung vom eigenen Standort zum Node, zum Beispiel „47° NO“. Der Knopf „Position anfordern“ fragt den Node, die Anzeige aktualisiert sich mit der Antwort. Bei der Übernahme angepasst: Als eigener Standort gilt, was die neue Einstellung aus #107 festlegt, damit das Fenster dieselbe Entfernung zeigt wie die Node-Liste.
- **Chat in der Seitenleiste ausblenden oder löschen (PR #110 von chrishaef):** Im WhatsApp-Stil bietet ein Rechtsklick auf einen Namen „Chat ausblenden“ und „Chat löschen“. Ausblenden nimmt den Chat nur aus der Seitenleiste und übersteht Neustart und erneutes Verbinden; eine neue Nachricht holt ihn zurück und trägt beim Öffnen kurz einen grünen Ring. Löschen entfernt den Verlauf im Client, auf dem Node bleibt er. Bei der Übernahme geändert: Eine neue Nachricht ohne Zeitstempel des Nodes wurde bei ausgeblendetem Chat verworfen, also weder angezeigt noch gespeichert. Das trifft Nodes ohne gültige Uhrzeit. Solche Nachrichten gelten jetzt als neu, sofern sie nicht schon im Verlauf stehen.
- **Schlüssel prüfen (🔐):** Im Kontextmenü eines Nodes startet „🔐 Schlüssel prüfen…“ die manuelle Schlüsselprüfung der Firmware. Der Dialog führt durch beide Rollen. Selbst gestartet: auf die Antwort des anderen Nodes warten, dessen sechsstellige Sicherheitsnummer eintippen, den achtstelligen Prüfcode vergleichen. Vom anderen Node gestartet: Das Fenster öffnet sich von selbst, zeigt die eigene Sicherheitsnummer und danach den Prüfcode. Die Nummer gehört auf einen zweiten Weg (persönlich, Telefon), nicht ins Mesh. Nach „Codes sind gleich“ trägt der Node 🔐 statt 🔑 in der Node-Liste, und das Gerät merkt sich die Prüfung. Bisher zeigte der Client nur die Meldungen dazu und verwies auf die Meshtastic-App. Bei einer selbst gestarteten Prüfung berechnet der Client den Prüfcode aus den bekannten Schlüsseln, weil das Gerät ihn in dieser Rolle nicht mitliefert; damit lässt sich auch ein Node ohne Display prüfen. Das Gerät beendet eine Prüfung nach 60 Sekunden ohne Fortschritt, Schließen des Fensters bricht sie ab.
- **Firmware-Assistent – Bootloader-Version (nRF52):** Meldet das Gerät seine Bootloader-Version (Firmware 2.8.4), steht sie in der Geräteübersicht neben der neuesten Meshtastic-Bootloader-Version: „2.6.1 · neueste Version 2.6.3“. Die Angabe 0.9.2 heißt nur „älter als 2.6.0“, denn alle früheren Bootloader melden denselben Wert. Ist ein neuerer Bootloader verfügbar, gibt es einen Hinweis mit Link zur Anleitung. Die Angabe sperrt nichts: Firmware-Updates laufen unabhängig davon. Die pauschale Warnung „dieses Gerät kann meist kein Bluetooth-Update“ entfällt, sobald das Gerät einen Bootloader ab 2.6.0 meldet.
- **Firmware-Assistent – Bluetooth-Update für ESP32 auch aus einer USB- oder Netzwerkverbindung:** Firmware 2.8.4 meldet die eigene Bluetooth-Adresse. Damit findet der Assistent das Gerät nach dem Neustart in den Update-Modus, ohne dass vorher eine Bluetooth-Verbindung bestand. Ein ESP32 am USB-Kabel ohne WLAN ließ sich bisher nur über den Web-Flasher aktualisieren. Für nRF52 bleibt das Bluetooth-Update an eine Bluetooth-Verbindung gebunden, weil der Start des Updates dort eine gekoppelte Verbindung braucht; am USB-Kabel steht UF2 bereit.
- **Store & Forward – wiederholte Nachrichten werden angezeigt:** Schickt ein Store-&-Forward-Router seinen Verlauf (zum Beispiel nach „SF“ als Direktnachricht an den Router), kamen die Nachrichten im Client nicht an: Sie reisen in einem eigenen Pakettyp, den der Client verwarf. Jetzt erscheinen sie als normale Kanal- oder Direktnachrichten ihres ursprünglichen Absenders. Dubletten werden gefiltert: Eine Nachricht, die schon live empfangen wurde oder aus einer früheren Sitzung im Verlauf steht, erscheint kein zweites Mal. Grundlage ist die ursprüngliche Paketnummer, die Router ab Firmware 2.8.3 mitliefern. Als Zeit steht der Empfang der Wiederholung, die ursprüngliche Sendezeit überträgt der Router nicht.
- **Automatisch gesendete Nachrichten (🤖):** Die Protobufs kennen ein Kennzeichen, mit dem ein Programm seine Nachricht als „von einem Bot oder Skript geschrieben“ markiert. Solche Nachrichten tragen ein 🤖 in der Sprechblase, im Kanal-Chat und im DM-Fenster, auch nach dem Laden aus der Datenbank. Die Angabe stammt vom Absender selbst und ist nicht überprüfbar. Der Client setzt das Kennzeichen nicht, er sendet nichts von selbst.

---

## [1.7.3.8] - 2026-12-07

### 🐛 Fehlerbehebungen

- **#95 Virtual-Node-Port sprang bei jedem Start auf 4404:** Beim Laden der Einstellungen wurde die Checkbox „Virtual Node aktivieren“ vor dem Port-Feld gesetzt; ihr Checked-Handler speicherte sofort und las den Port aus dem noch leeren Feld (Fallback 4404) – daher „Settings saved“ beim Start, 4405 im Tools-Tab, aber 4404 in der INI und beim Verbinden. Jetzt: Port und Admin-Haken werden vor der Checkbox gesetzt, der Handler schweigt während des Ladens, und der Fallback ist der gespeicherte Port
- **#96 Node-Filter werden gespeichert:** „Gesehen“, „MQTT ausblenden“, „nur Favoriten“ und „nur direkt“ landen in der INI (`NodeFilterLastSeenMinutes`, `NodeFilterHideMqtt`, `NodeFilterOnlyFavorites`, `NodeFilterOnlyDirect`) und werden beim Start wieder angewendet
- **#97 „Zuletzt gesehen“ zeigte die Verbindungszeit:** Die Node-DB-Zeilen beim Verbinden nahmen zwar `last_heard`, aber jedes danach verarbeitete Paket stempelte den Node mit der Uhrzeit des Clients – auch Pakete, die über MQTT oder Store-and-Forward verspätet ankommen, und davon kommt beim Verbinden ein ganzer Schwung. Jetzt gilt wie in der Node-DB der Firmware (`last_heard = rx_time`) die Empfangszeit aus dem Paket, wenn sie plausibel ist (kein 0/1970, nicht in der Zukunft); damit zeigt auch der „Gesehen: 1 Std“-Filter nach dem Reconnect wieder die richtigen Nodes. Test in `NodeIdentityTests`
- **#98 DM-Fenster ohne Zustell-Haken, zu lange Nachrichten gingen als „gesendet“ durch:** Das separate DM-Fenster hatte nie einen Zustellstatus – nur der Inline-Chat. Jetzt zeigt es dieselben Haken (… ✓ ✓✓ grau/grün ⚠ mit Grund im Tooltip, ↻ erneut senden), der Zustell-Timeout greift ebenfalls. Zweiter Teil: Die Eingabe war auf 200 *Zeichen* begrenzt, die Firmware erlaubt aber 233 *Bytes* für das ganze Datenpaket – Hebräisch, Kyrillisch und Umlaute brauchen 2 Bytes je Zeichen, Emojis 4, also ging eine 400-Byte-Nachricht durch und kam als TooLarge-NAK zurück, den der Client ignorierte. Jetzt rechnet `TextMessageBudget` wie die Android-App mit dem kodierten Paket (228 Bytes Text, 223 bei einer Antwort), ein Byte-Zähler neben beiden Eingabefeldern zeigt den Verbrauch, zu lange Nachrichten werden mit Hinweis nicht abgeschickt. Tests: `TextMessageBudgetTests`
- **Community-Rückmeldung zu 1.7.3.7 (alte Nachrichten „von selbst“, verschwundene DM-Unterhaltungen, DMs mit „LongFast“ beschriftet):** (1) Der Nachlader für ältere Nachrichten feuerte bei jedem Scroll-Ereignis, solange die Liste oben stand – eine kurze oder leere Liste (ruhiger Kanal, nichts in den letzten 24 h) steht aber *immer* oben, also wurde Seite um Seite die ganze Datenbank geladen (Nachrichten vom 15.11. und 28.11. nach dem Start am 30.11.). Jetzt lädt nur echtes Hochscrollen in einer scrollbaren Liste nach (`MessageHistory.ShouldLoadOlder`, mit Tests), jede Unterhaltung hat dabei ihre eigene Untergrenze statt der globalen ältesten Zeit, und jeder Kanal startet mit seinen neuesten 20 Nachrichten plus allem aus den letzten 24 h, damit ein ruhiger Kanal nicht leer ist. Füllen die Startnachrichten einer Unterhaltung das Fenster nicht (dann gibt es nichts zu scrollen), holt der Client beim Öffnen genau eine weitere Seite – einmalig, nicht in Schleife, und merkt sich, wenn nichts mehr da ist. (2) Die DM-Seitenleiste wurde beim Verbinden nur aus den DMs der letzten 24 h aufgebaut – ältere Unterhaltungen „verschwanden“. Jetzt kommen die neuesten 20 Nachrichten *jeder* Unterhaltung mit (`LoadDmNewestPerPartner`), die Seitenleiste listet alle Partner, neueste zuerst. (3) „LongFast“ an DMs war nur der Name von Kanalindex 0, auf dem jede DM läuft – ob der Kanalschlüssel oder PKI benutzt wurde, konnte man daran nicht sehen. Jetzt nennt die Fußzeile einer DM den Gesprächspartner, und ein Schloss zeigt die Verschlüsselung: 🔒 Ende-zu-Ende (PKI), 🔓 Kanalschlüssel (der sendende Node hatte keinen Public Key des Gegenübers – jeder im Kanal kann mitlesen). Die Information kommt vom `pki_encrypted`-Flag der Firmware bzw. der eigenen Entschlüsselung und wird in der Nachrichten-DB gespeichert (neue Spalte `is_pki`, alte Zeilen ohne Schloss). Ein Löschen der Datenbanken war dafür nicht nötig. Tests in `DmPersistenceTests`, `MessageHistoryTests`
- **Backlog-Nachrichten trugen alle die Verbindungszeit:** Jede empfangene Nachricht wurde mit der Uhrzeit beim Verarbeiten gestempelt. Die Firmware hält Pakete für das Handy aber in einer Warteschlange, solange keine App verbunden ist, und rechnet deren `rx_time` auf die echte Empfangszeit zurück – nach dem Verbinden stand trotzdem an jeder Nachricht „10:20“. Jetzt gilt wie in der Android-App die `rx_time` aus dem Paket (wenn plausibel, sonst die aktuelle Zeit): Anzeige, Sortierung, der Toast-Schutz für alte Nachrichten und der gespeicherte Zeitstempel in der Nachrichten-DB folgen ihr; liegt die Zeit nicht am selben Tag, zeigt die Nachricht „Gestern 08:31“ bzw. das Datum wie beim Verlauf. Tests: `MessageTimestampTests`
- **#101 Mouseover auf Reaktionen im Stil der Reaktionen:** Der Tooltip „wer hat womit reagiert“ war der nackte System-Tooltip. Jetzt ist er eine abgerundete Blase in den Farben der Sprechblasen, eine Zeile je Emoji (Farb-Emoji in Chip-Größe, dahinter die Namen), im Kanal-Chat und im DM-Fenster. Test: `ReactionLinesTests`

### ✨ Neu

- **#99 Automatisch verbinden beim Start:** Einstellungen → Verbindung → „Beim Start automatisch mit dem zuletzt verwendeten Gerät verbinden“. Gilt für den zuletzt benutzten Typ: Seriell (Port muss in der Liste sein), Bluetooth (der Client sucht erst Geräte und wählt das letzte vor), WLAN/TCP (gespeicherter Host). Standard aus
- **#94 / #92 Emoji-Picker:** 😀-Knopf in der Formatierungsleiste des Kanal-Chats und des DM-Fensters fügt ein Emoji an der Schreibmarke ein. Der Picker zeigt den kompletten Emoji-Katalog von Emoji.Wpf (Unicode 15, dieselben Daten, mit denen die Sprechblasen rendern) nach Kategorien, eine Suche nach dem englischen Namen, die 32 Schnellreaktionen und die zuletzt verwendeten; derselbe Picker ersetzt die feste 32er-Liste bei den Tap-Back-Reaktionen. Tests: `EmojiCatalogTests`
- **#93 @-Erwähnungen:** „@“ im Eingabefeld öffnet eine Autovervollständigung über die Node-Liste (Kurzname, Langname, ID; ↑↓ Enter/Tab Esc). Gesendet wird wie bei der Android-App die Node-ID (`@!ffccee11`, meshtastic/design#21), damit alle Apps es gleich erkennen; angezeigt wird der Name (eigener Node hervorgehoben, ID im Tooltip). Wer dich erwähnt: @-Markierung an der Sprechblase und ein eigener Toast „… hat dich erwähnt“. Tests: `MentionTests`
- **#100 Virtual Node spielt PC-Nachrichten ans Handy:** Was am PC getippt wurde (Kanalnachrichten, DMs, Reaktionen), erschien in einer über den Virtual Node verbundenen Handy-App nicht – die Firmware spiegelt eigene Pakete eines Clients nur dann an die anderen Clients, wenn sie an den Node selbst adressiert sind. Der Client schickt jetzt nach jedem Senden eine Kopie des Pakets an alle Virtual-Node-Clients, gestempelt wie vom Gerät (Absender = eigener Node, `rx_time`, `pki_encrypted` bei Ende-zu-Ende-DMs, damit die Android-App sie in der PKI-Unterhaltung ablegt); die Paket-ID bleibt dieselbe, also sieht das Handy auch die Zustell-Haken aus den Routing-ACKs. Tests: `LocalEchoTests`
- **#103 Node aus der Node-DB löschen:** Rechtsklick (Liste und Kachel) → „🗑 Aus Node-DB löschen“ schickt wie die Android-App `remove_by_nodenum` ans Gerät und entfernt den Node aus Liste, Karte und dem lokalen Namensspeicher; Telemetrie-Verlauf und Nachrichten bleiben. Der Node kommt wieder, sobald er das nächste Mal gehört wird. Nicht für den eigenen Node
- **#104 Node ignorieren (wie Android):** Rechtsklick → „🚫 Node ignorieren“ / „Nicht mehr ignorieren“ setzt `set_ignored_node` / `remove_ignored_node` am Gerät; die Firmware verwirft dann alle Pakete des Nodes schon im Router (keine Nachrichten, keine Updates, an keine App). Das Flag `is_ignored` wird aus der Node-DB übernommen, ignorierte Nodes tragen 🚫 und sind in der Liste ausgeblendet, bis der neue Filter „Ignorierte anzeigen“ (gespeichert, `NodeFilterShowIgnored`) gesetzt ist; selbst entschlüsselte Pakete (MQTT-Proxy) ignorierter Nodes bleiben ebenfalls draußen. Tests: `NodeIgnoreRemoveTests`
- **Direktverbindung aus dem eigenen Gedächtnis statt aus dem letzten Paket:** Bisher entschied allein das zuletzt gehörte Paket, ob ein Node „direkt“ war – eine über MQTT oder per Relais hereingekommene Kopie warf einen Nachbarn sofort aus dem Filter, und beim Verbinden galt nur, was die Node-DB des Geräts noch wusste (deren Zeilen rotieren raus). Jetzt führt der Client je Node eine eigene Link-Einstufung (`NodeInfo.Link`: direkt / Funk / nur MQTT / unbekannt) aus dem, was *er selbst* gesehen hat: direkt gehörte Pakete (0 Hops, nicht MQTT, mit RSSI), per Funk gehörte Pakete beliebiger Hop-Zahl, MQTT-Kopien, und Nachbarinfo-/Traceroute-Belege, dass der Node *uns* direkt hört (nur für Nodes, die wir selbst per Funk hören – eine MQTT-Kopie kann nie zum Direktkontakt werden). Funkkontakte zählen 48 Stunden; ein Node, der nur noch über MQTT kommt, rotiert danach raus. Beim Verbinden wird dieses Wissen aus `telemetry.db` (`packet_rx` mit neuer Spalte `via_mqtt`, `rf_links`) wiederhergestellt, die Node-DB des Geräts dient nur noch als Ersatz, wenn wir selbst nichts haben. Folgen: Filter „Nur Direktverbindungen“, „MQTT ausblenden“ (blendet jetzt *nur-MQTT*-Nodes aus), Kachel-/Avatarfarbe und Nachbarlinien der Karte (48 h statt 24 h, auch für „hört uns“) folgen dieser Einstufung; die SNR-Spalte zeigt weiter den Weg des letzten Pakets („7,5“, „2 Hops“, „4,5 / MQTT“) und erklärt im Tooltip die Einstufung samt Alter und Quelle. **Unbekannte Hop-Zahl zählt nicht mehr als direkt** (wie in der Android-App): die Spalte zeigt „? Hops“ statt eines Signalwerts, die Telemetrie-Abfragen für SNR/RSSI werten nur noch Pakete mit 0 Hops und nicht über MQTT; das 📶 der Firmware 2.8 ist Funk-, kein Direkt-Beleg (Tooltip korrigiert). Tests: `LinkClassTests`, `LinkEvidenceTests`, `NodeSortKeysTests` angepasst

---

## [1.7.3.7] - 2026-11-29

### 🐛 Fehlerbehebungen

- **Zugestellte Nachricht (✓✓) sprang später auf „nicht zugestellt“ (rot):** Jedes Routing-ACK wurde als Bestätigung des Empfängers gelesen und jeder NAK als Fehlschlag – egal von wem. Die Firmware erzeugt aber schon einen *impliziten* ACK (Absender: unser eigener Node, `relay_node` = der Weiterleiter), sobald irgendein Node unser Paket wiederholt; wird diese Wiederholung über MQTT statt LoRa gehört, laufen die eigenen Wiederholungen weiter und enden mit MAX_RETRANSMIT – aus ✓✓ wurde rot. Jetzt wie in der Android-App (`handleAckNak`): ACK vom adressierten Node = zugestellt (✓✓ grün, endgültig); ACK von jemand anderem = neuer Zustand **„weitergeleitet“** (✓✓ grau, Tooltip mit Kennung des Relais); MAX_RETRANSMIT nach einem Relais-ACK wird ignoriert; andere NAKs (NO_CHANNEL, PKI_UNKNOWN_PUBKEY vom Empfänger, PKI_FAILED vom eigenen Node) setzen weiter auf fehlgeschlagen und nennen den Grund im Tooltip; ein verspäteter Empfänger-ACK holt eine per Timeout rot gewordene Nachricht zurück; Ereignisse zu einer durch „Erneut senden“ abgelösten Paket-ID werden ignoriert; eine Signaturprüfung (FW 2.8) bleibt stehen, wenn später ein ungeprüfter ACK kommt. Broadcasts gelten beim impliziten ACK weiter als zugestellt. Remote-Admin-Favoriten warten jetzt auf den ACK des Zielgeräts statt auf den ersten Relais-ACK. Tests: `DeliveryStateTests`
- **#90 Antwort auf eine Direktnachricht ging in den Primärkanal:** „Antworten“ wechselte immer auf den Kanal der Nachricht – DMs tragen Kanalindex 0, also landete die Auswahl auf dem Primärkanal und die „private“ Antwort ging öffentlich raus. Antworten auf eine DM bleiben jetzt in dieser DM-Unterhaltung (bzw. öffnen sie)
- **#89 Zur zitierten Nachricht springen:** Klick auf das Zitat einer Antwort (Kanal-Chat und DM-Fenster) scrollt zur zitierten Nachricht und markiert sie; liegt sie in einer anderen Unterhaltung (DM statt Kanal, anderer Kanal), wird die erst geöffnet. Nicht geladene Nachrichten (älter als der Verlauf) melden das in der Statuszeile
- **Traceroute-Fenster minimierte beim Schließen das Hauptfenster** (#53 zum dritten Mal): Dem Fenster fehlte der `Closing → Owner.Activate()`-Handler, den jedes mit `Owner = this` geöffnete Fenster braucht. Audit aller Owner-Fenster: auch Node-Konfiguration und Plot-Fenster (beide modeless) hatten ihn nicht – alle drei ergänzt; die übrigen sind modale Dialoge und nicht betroffen
- **Traceroute-Fenster: rechte Spalten schlecht lesbar, Rückweg kaum abgesetzt:** Die Badge-Spalte war „Auto“-breit, deshalb rutschten Entfernung und SNR in Zeilen mit Badge nach links und klebten in Zeilen ohne Badge am Scrollbalken. Jetzt feste Spaltenbreiten (Entfernung/SNR je 96 px, Badges 64 px), Fenster standardmäßig 860×540 statt 780×460. Die beiden Richtungen bekommen Abschnittsbalken (getönte Leiste mit Titel), der Rückweg zusätzlich einen 4 px starken Akzentrand mit Abstand darüber. Geprüft über eine Render-Probe (`TracerouteWindowRenderProbe`, läuft nur mit `MH_TR_PROBE_PNG`)

### ✨ Neu

- **Funk-Echo: neuer Reiter „🗺️ Lagebild“** – ein Fallout-/Pip-Boy-artiges Sichtgerät: unser Standort in der Mitte, fester Radius 76 km, nicht zoombar, alles in Phosphorgrün. Die Karte ist die konfigurierte Rasterkarte (Online-/eigene-/Offline-Kacheln aus dem Cache), einmal pro Fenstergröße geholt und absichtlich grob gemacht: Kontrast wird automatisch gespreizt (Helligkeits-Perzentile im Kreis), damit auch blasse Stile mit grauen Beschriftungen wie die Meshhessen-Kacheln voll leuchten; helle Karten werden invertiert (Land dunkel, Linien und Ortsnamen leuchten), dunkle behalten ihre Polarität; 6-stufige Grünrampe, Kacheln in voller Auflösung und bis 2-fach blockig vergrößert (Pixel-Look, Ortsnamen bleiben auch bei großem Fenster lesbar), Vignette, Kreisausschnitt; Entfernungsringe bei 25 und 50 km (gestrichelt) und ein Kreis bei 75 km als letzte Markierungslinie, Nordmarke, unser Mast. Jedes dekodierte Paket lässt den Absender an seinem Standort aufleuchten (Punkt + Kurzname + Hop-Zahl; außerhalb des Radius am Rand mit Entfernung), Anfragen an uns spielen den Sonar-Ping wie im Radar (Ring hin, Ring zurück, Blip), Traceroutes zeichnen ihren Weg über die beteiligten Nodes – animiert: der Strich läuft vom Start zum Ziel (Dash-Offset-Trick, ~300 px/s, 0,7–3 s), jeder Relais-Punkt poppt auf, wenn der Strich ihn erreicht, bei einer Antwort startet der gestrichelte Rückweg erst, wenn der Hinweg angekommen ist, und jede Station auf dem Weg trägt ihren Kurznamen; Blips poppen ebenfalls auf. Ringe gibt es für jedes gerichtete Paket: Anfrage an uns = Ring hin, „reflektiert“ zurück, Blip; Antwort oder DM an uns = ein Ring zu uns; belauschter Austausch zwischen zwei anderen Nodes mit bekannten Positionen = je Paket ein Ring vom Sender zum Empfänger (Anfrage hin, Antwort zurück); Broadcasts nur ein kurzer Puls am Absender. Alles verblasst nach der oben einstellbaren Zeit (30–60 s, Standard 45; erneutes Hören startet neu). Zweiter Regler „Karte {0} %“ dimmt die Karte darunter (20–100 %, Standard 25), Nodes, Pings und Linien leuchten immer voll – nach den ersten Runden war die Karte so hell, dass sie die Nodes schluckte; beide Regler werden in den Einstellungen gespeichert (`FunkEchoScopeTtl`, `FunkEchoScopeBrightness`), das Dimmen rechnet nur das zwischengespeicherte Kachelbild neu, ohne neu zu laden. Haken „Router“ (Standard an, gespeichert): Router, Router-Client, Repeater und Router-Late mit bekannter Position stehen dauerhaft als Rauten mit Kurznamen auf dem Lagebild, auch ohne Paket; an solchen Routern erscheint der Name nicht doppelt (Blip und Traceroute-Punkt zeigen dort nur die Hop-Zahl, bei ausgeschaltetem Haken wie gehabt mit Namen). Die Filterleiste (Zeitraum, Typ, Suche) gilt nur für Journal, Radar und Statistik und wird auf dem Lagebild ausgeblendet. Zwei Fehler aus dem ersten Test behoben: Eine Traceroute-Antwort von einem Node ohne bekannte Position wurde verworfen, bevor der Weg gezeichnet war (nur Traceroutes zu verorteten Zielen erschienen) – der Weg wird jetzt immer durch die bekannten Stationen gezeichnet; und unser eigener Node ist auf dem Weg immer der Mittelpunkt, statt aus der Node-Liste geholt zu werden, wo er ohne GPS keine Position hat. Datenquelle: neues Event `PacketObserved` im Protokoll-Service (`PacketObservation` mit Hops, Adressierung, Traceroute-Pfad), nichts wird gespeichert. Projektion (Web-Mercator, Zoomwahl, Kachelbereich, Randklemmung) als `ScopeProjection` mit Tests; Render-Probe `ScopeRenderProbe` (nur mit `MH_SCOPE_PROBE_PNG`)
- **„Nachbarinfo anfordern“** im Rechtsklick-Menü (Liste, Kachel, Karte, Nachricht, DM): fragt wie die Android-App per NEIGHBORINFO_APP mit `want_response` die Nachbartabelle eines Nodes an (wen er direkt per Funk hört, mit SNR); der eigene Node bekommt wie bei Android ein „Dummy“-Paket (ein Nachbar 0/0 dB, das die Firmware erkennt und ignoriert). Die Firmware antwortet nur mit laufendem Nachbarinfo-Modul und höchstens alle 3 Minuten. Die Antwort landet wie bisher in der HF-Link-Tabelle und damit unter Rechtsklick → Nachbarn
- **Karte: „Alle HF-Links (Nachbarinfo, Traceroute)“** unter den Nachbar-Linien: zusätzlich zu den eigenen Funkstrecken die Links zwischen anderen Stationen, wie sie aus Nachbarinfo-Antworten/-Broadcasts und Traceroute-Teilstrecken bekannt sind (24 h, mit „dauerhaft“ 30 Tage; je Paar eine Linie, Farbe = SNR), auf Raster- und Vektorkarte
- **Remote-Favoriten wie Android:** Der Kontakt geht nur mit bekanntem Public Key raus (sonst Hinweis – ein leerer Schlüssel löschte bei älterer Firmware den Schlüssel beim Ziel), `set_favorite_node` erst nach bestätigtem `add_contact` (das Ziel ignoriert Favoriten für unbekannte Nodes) statt nach fester 750-ms-Pause, und die Meldung nennt das echte Ergebnis (bestätigt / NAK / Timeout). Technisch: Remote-Writes liefern ihre Paket-ID, `WaitForAckAsync` wartet auf die Routing-Bestätigung des Zielgeräts
- **Kontakt vor jeder DM an den eigenen Node (wie Android):** Vor einer Direktnachricht schickt der Client dem eigenen Node per lokalem `add_contact` die Identität und den Public Key des Empfängers aus unserer Schlüsseldatei – die Android-App macht das vor jeder DM, weil die App mehr Schlüssel kennt als das Funkgerät noch hält. Ohne das ging eine DM an einen vom Gerät verdrängten Node kanalverschlüsselt über den Primärkanal raus (für alle dort lesbar) oder scheiterte mit PKI_SEND_FAIL. Firmware ab 2.7.12 bekommt `add_contact`, ältere Firmware wie bei Android den Favoriten als Verdrängungsschutz; ohne bekannten Schlüssel passiert nichts, Broadcasts sind nicht betroffen, höchstens einmal je Node und 10 Minuten. Tests in `DmContactPushTests`

---

## [1.7.3.6] - 2026-11-27

### 🐛 Fehlerbehebungen

- **Direktnachrichten im Inline-Modus gingen beim Trennen verloren:** Im WhatsApp-Stil (DMs in der Seitenleiste) wurden empfangene und gesendete DMs nie in `dm.db` geschrieben – nur das separate DM-Fenster speicherte. Beim Trennen blieb der Eintrag in der Seitenleiste stehen (Kanäle und Nachrichten wurden geleert, die DM-Liste nicht), nach dem Neuverbinden war die Unterhaltung leer, weil beim Laden der letzten 24 h nur die Kanal-Datenbanken gelesen wurden. Jetzt: Inline-DMs werden wie im Fenster-Modus unter dem Partner gespeichert (eingehend beim Empfang, ausgehend nach dem Senden, noch unentschlüsselte PKI-DMs mit Chiffrat – die nachträgliche Entschlüsselung aktualisiert die Zeile), beim Trennen wird die DM-Seitenleiste mit geleert, beim Verbinden werden die DMs der letzten 24 h zusammen mit der Kanal-Historie geladen und die Seitenleiste daraus neu aufgebaut; Hochscrollen in einer offenen DM lädt ältere Nachrichten dieser Unterhaltung nach. Der Partnername kommt dabei aus der aktuellen Node-Liste (der gespeicherte Absendername kann ein Platzhalter von vor der Identifizierung sein). Tests: `DmPersistenceTests`
- **Node-Namen fielen nach dem Neuverbinden auf „Node-xxxx“ zurück:** Ein frisch gelernter Node (NodeInfo empfangen, DMs ausgetauscht) stand nach einem Reconnect wieder als Platzhalter in Liste und Chat. Ursachen: (1) Liefert die Node-DB des Geräts die Zeile ohne User (der Node hat ihn nur per ID gehört – typisch bei PKI-Paketen, die nur der Client entschlüsseln konnte – oder die Firmware hat den User verloren), erzeugte der Client einen Platzhalter und ersetzte damit den Eintrag in der Liste; (2) ein User-Paket mit leeren Namen überschrieb beim Zusammenführen die bekannten Namen mit „“ (Protobuf-Strings sind nie null, die `??`-Fallbacks griffen nicht); (3) bei einer neuen Verbindung gab es keine lokale Quelle für Namen, die das Gerät nicht mehr kennt. Jetzt: `NodeInfo.IsPlaceholderName` erkennt alle Platzhalter („Unknown“, „!hex“, „Node-…“, „Meshtastic abcd“); Namen werden nur noch aus einem echten User übernommen; neue Tabelle `node_identity` in `telemetry.db` merkt sich Kurz-/Langname, Hardware und Rolle jedes identifizierten Nodes (live einzeln, die Node-DB beim Verbinden in einer Transaktion), und eine Node-DB-Zeile ohne User bekommt die gespeicherte Identität – sofort beim Eintreffen und nochmal nach „Init complete“. Chat-Absender und DM-Seitenleiste folgen dem Node-Namen, ein Platzhalter ersetzt dort aber nie einen echten Namen; der Platzhalter selbst heißt jetzt überall wie in den Apps „Meshtastic abcd“ statt „Node-…“. Tests: `NodeIdentityTests`
- **#85 Traceroute: SNR der Rückantwort fehlte, Node-Liste blieb stehen:** Das Fenster zeigte nur `snr_towards` (wie jeder Hop die Anfrage gehört hat), die Rückrichtung `snr_back` gar nicht – bei einer Direktverbindung also nur den Wert des Ziels, unser eigener fehlte („Ich (Quelle): –“). Jetzt zwei Abschnitte wie in der Android-App: „→ Hinweg (Anfrage)“ und „← Rückweg (Antwort)“, jede Zeile mit dem SNR, mit dem dieser Node den vorherigen Hop gehört hat; die letzte Zeile des Rückwegs ist unser eigenes Funkgerät (Semantik gegen `TraceRouteModule::appendMyIDandSNR` geprüft, `TraceroutePath` mit Tests). Zweite Hälfte: Die Node-Liste aktualisierte SNR/RSSI/„Zuletzt gesehen“ nur bei Position-, Telemetrie- und User-Paketen – eine Textnachricht oder eine Traceroute-Antwort ließ die Zeile stehen. Jetzt zählt jedes dekodierte Paket als Kontakt (wie in der Node-DB der Firmware und in Android): letzter Kontakt, SNR und RSSI werden gesetzt, Direkt-SNR nur bei 0 Hops und nicht über MQTT, und die Liste wird für alle Ports ohne eigenen Handler aktualisiert
- **#87 Vollständige Versionsnummer:** Titelzeile und Fußzeile zeigten nur drei Stellen (1.7.3), die Hotfix-Stelle stand allein im Info-Tab. Jetzt überall v1.7.3.6
- **Hops, SNR und RSSI fehlten an Nachrichten aus der Historie:** Die Sprechblase zeigt „↪ N“ und bei Direktempfang SNR/RSSI nur an live empfangenen Nachrichten – die Nachrichten-Datenbank hatte dafür keine Spalten, nach jedem Reconnect (und bei den jetzt wiederhergestellten DMs) fehlten die Werte in Kanälen wie in DMs. Neue Spalten `hop_count`, `rx_snr`, `rx_rssi` (Migration beim Öffnen der DB), Kanal-Historie, Inline-DMs und DM-Fenster übernehmen sie beim Laden; alte Zeilen bleiben ohne Hop-Angabe. Tests in `DmPersistenceTests` (Round-Trip, Migration einer alten DB)
- **„Benutzerinfo anfordern“ löschte beim Gegenüber unseren Namen:** Die manuelle Anfrage (Rechtsklick → Informationen anfordern → Benutzerinfo) schickte auf NODEINFO_APP ein leeres Payload mit `want_response`. Die Firmware dekodiert das als User mit leeren Namen und schreibt ihn ungeprüft in ihre Node-DB (`NodeDB::updateUser` kopiert Namen, Hardware und Rolle unbedingt) – beim Gegenüber standen wir danach ohne Namen und Hardware da, bis unser nächster NodeInfo-Broadcast kam. Einzige Bremse war ein bereits bekannter Public Key (dann „Public Key mismatch, drop“), also genau nicht der Fall, für den der Knopf da ist. Jetzt geht wie bei Android unser eigener User mit (ID, Namen, Hardware, Rolle, Public Key): ein echter Austausch, der Gegenüber bekommt unseren Schlüssel gleich mit. Zweiter Fehler dahinter: Beim Verbinden wurde aus der Node-DB-Zeile des eigenen Nodes nur das Hardware-Modell übernommen, nie die Namen (`my_info` enthält keine) – deshalb schickte auch die automatische Anfrage nur „!id“/„ddc8“. Jetzt kommen die eigenen Namen aus der Node-DB-Zeile, ersatzweise aus dem bekannten eigenen Node (Config-only-Reconnect ohne Node-DB-Download). Tests in `NodeIdentityTests`

### ✨ Neu

- **#86 Rolle in der Node-Liste:** neue Spalte „Rolle“ (Client, Router, Client Mute, Repeater, …) hinter der ID, sortierbar (bekannte Rollen zuerst, dann alphabetisch), im Textfilter berücksichtigt; die Kachelansicht bekommt „Rolle“ in der Sortier-Box (die Kachel zeigte die Rolle schon)
- **Funk-Echo: neuer Reiter „🗺️ Lagebild“** – ein Fallout-/Pip-Boy-artiges Sichtgerät: unser Standort in der Mitte, fester Radius 70 km, nicht zoombar, alles in Phosphorgrün. Die Karte ist die konfigurierte Rasterkarte (Online-/eigene-/Offline-Kacheln aus dem Cache), einmal pro Fenstergröße geholt und absichtlich grob gemacht: Kontrast wird automatisch gespreizt (Helligkeits-Perzentile im Kreis), damit auch blasse Stile mit grauen Beschriftungen wie die Meshhessen-Kacheln voll leuchten; helle Karten werden invertiert (Land dunkel, Linien und Ortsnamen leuchten), dunkle behalten ihre Polarität; 6-stufige Grünrampe, Kacheln in voller Auflösung und bis 2-fach blockig vergrößert (Pixel-Look, Ortsnamen bleiben auch bei großem Fenster lesbar), Vignette, Kreisausschnitt; Entfernungsringe bei 23/47/70 km, Nordmarke, unser Mast. Jedes dekodierte Paket lässt den Absender an seinem Standort aufleuchten (Punkt + Kurzname + Hop-Zahl; außerhalb des Radius am Rand mit Entfernung), Anfragen an uns spielen den Sonar-Ping wie im Radar (Ring hin, Ring zurück, Blip), Traceroutes zeichnen ihren Weg über die beteiligten Nodes – animiert: der Strich läuft vom Start zum Ziel (Dash-Offset-Trick, ~300 px/s, 0,7–3 s), jeder Relais-Punkt poppt auf, wenn der Strich ihn erreicht, bei einer Antwort startet der gestrichelte Rückweg erst, wenn der Hinweg angekommen ist, und jede Station auf dem Weg trägt ihren Kurznamen; Blips poppen ebenfalls auf. Ringe gibt es für jedes gerichtete Paket: Anfrage an uns = Ring hin, „reflektiert“ zurück, Blip; Antwort oder DM an uns = ein Ring zu uns; belauschter Austausch zwischen zwei anderen Nodes mit bekannten Positionen = je Paket ein Ring vom Sender zum Empfänger (Anfrage hin, Antwort zurück); Broadcasts nur ein kurzer Puls am Absender. Alles verblasst nach der oben einstellbaren Zeit (30–60 s, Standard 45; erneutes Hören startet neu). Zweiter Regler „Karte {0} %“ dimmt die Karte darunter (20–100 %, Standard 55), Nodes, Pings und Linien leuchten immer voll – nach der ersten Runde war die Karte so hell, dass sie die Nodes schluckte; beide Regler werden in den Einstellungen gespeichert (`FunkEchoScopeTtl`, `FunkEchoScopeBrightness`), das Dimmen rechnet nur das zwischengespeicherte Kachelbild neu, ohne neu zu laden. Haken „Router“ (Standard an, gespeichert): Router, Router-Client, Repeater und Router-Late mit bekannter Position stehen dauerhaft als Rauten mit Kurznamen auf dem Lagebild, auch ohne Paket. Zwei Fehler aus dem ersten Test behoben: Eine Traceroute-Antwort von einem Node ohne bekannte Position wurde verworfen, bevor der Weg gezeichnet war (nur Traceroutes zu verorteten Zielen erschienen) – der Weg wird jetzt immer durch die bekannten Stationen gezeichnet; und unser eigener Node ist auf dem Weg immer der Mittelpunkt, statt aus der Node-Liste geholt zu werden, wo er ohne GPS keine Position hat. Datenquelle: neues Event `PacketObserved` im Protokoll-Service (`PacketObservation` mit Hops, Adressierung, Traceroute-Pfad), nichts wird gespeichert. Projektion (Web-Mercator, Zoomwahl, Kachelbereich, Randklemmung) als `ScopeProjection` mit Tests; Render-Probe `ScopeRenderProbe` (nur mit `MH_SCOPE_PROBE_PNG`)

---

## [1.7.3.5] - 2026-11-27

### 📶 Bluetooth: ruhiger lesen, nie ungefragt entkoppeln, Signal in der Kopfzeile

Anlass: Rückmeldungen aus der Community, Bluetooth sei im Client unzuverlässiger als in der Android-App und der Client entferne Geräte ungefragt aus der Windows-Kopplungsliste; mit 1.7.2.2 waren die Abbrüche weniger. Abgleich mit Firmware (NimBLE/nRF52), Android-App (Kable) und Python-CLI:

- **Lesen wie Android und Python-CLI:** Bisher las ein Thread FROMRADIO in einer Dauerschleife mit 1 ms Pause, dazu zwei weitere Leser (FROMNUM-Handler, nach jedem Senden) – der Kommentar „aggressiv wie Python“ stimmte nicht, Python liest nur nach Ankündigung. Auf ESP32 parkt jeder leere Read den NimBLE-Task in einer Warteschleife und weckt die Hauptschleife, bis sie „nichts da“ meldet; bei 15 ms Intervall rund 60-mal pro Sekunde, die ganze Sitzung lang. Jetzt gibt es **einen** Leser (`BleReadPump`): Er liest nach FROMNUM-Meldung und nach jedem Senden, bis der Node ein leeres Paket liefert (nach dem Senden mit 3 Wiederholungen à 100 ms wie die Python-CLI, weil nRF52 die Anfrage manchmal noch nicht verarbeitet hat), dazu ein Sicherheits-Poll alle 1,5 s (250 ms, falls das FROMNUM-Abo scheitert). Drei Lesefehler in Folge gelten als abgerissene Verbindung → sauberer Disconnect → normaler Reconnect, statt auf einer toten Verbindung weiterzuhämmern. Frames kommen damit auch wieder garantiert in Reihenfolge an (bisher konnten drei Leser gleichzeitig `DataReceived` feuern)
- **Verbindungsintervall nur noch beim Laden schnell:** ThroughputOptimized wird jetzt nur für Konfiguration und Node-Liste angefordert und nach „Init complete“ wieder freigegeben (Sicherheitsnetz: nach 120 s automatisch). Danach greift der Wunsch der Firmware (30–50 ms, Latenz 2 – `requestLowerPowerConnection`), so wie Android nach 30 s auf „Balanced“ wechselt. Bisher hielt der Client die schnellste Rate die gesamte Sitzung
- **Neue Einstellung „Schonender Bluetooth-Modus“** (Einstellungen → Bluetooth): fordert von Anfang an nur „Balanced“ an – Node-Liste lädt langsamer, schwache Strecken bekommen Luft. Der Hinweis nach drei Abbrüchen in 10 Minuten bietet den Wechsel direkt als Ja/Nein an; „Ja“ speichert die Einstellung und gilt für den bereits laufenden Reconnect
- **Kopplung wird nie mehr ohne Rückfrage entfernt** (seit 1.7.3 passierte das an zwei Stellen automatisch, und eine davon feuerte auch bei „Unreachable“, also bei einem Node im Neustart oder außer Reichweite – in der Reconnect-Schleife war das Gerät damit nach dem ersten Fehlversuch aus der Windows-Liste, und jeder weitere Versuch öffnete den Kopplungsdialog). Neu: `BleStaleBondClassifier` – „Unreachable“ ist nie ein Kopplungsproblem (→ `BleUnreachableException`, einfach weiter versuchen); nur wenn der Node antwortet und die gespeicherte Kopplung nicht passt (Dienstetabelle ohne Meshtastic-Dienst, Protokollfehler, Zugriff verweigert) → `BleStaleBondException` mit Befund, und das Fenster **fragt** – beim Verbinden sofort, im automatischen Reconnect erst beim zweiten Befund und nur einmal pro Schleife. „Nein“ behält die Kopplung, der Client versucht es weiter. Die Firmware-Update-Prüfung nach einem Bluetooth-OTA bleibt (eindeutiger Fall, wird auf der Fertig-Seite gemeldet)
- **Zähler ohne Debug-Flag:** Lesevorgänge (leer/mit Daten/Fehler), FROMNUM-Meldungen, Leseläufe nach Auslöser, Schreibvorgänge, Parameter-Anfrage und -Status, ausgehandeltes Verbindungsintervall (Windows 11 22H2+, `GetConnectionParameters`, Änderungen per Event), Signal beim Verbinden – alle 10 Minuten und beim Trennen als `[BLE] Link stats` im Log
- **📶 in der Kopfzeile:** neben dem Verbindungspunkt steht bei Bluetooth die Signalstärke vom Verbindungsaufbau; Mouseover zeigt die Zähler live, Klick öffnet sie als Popup mit „Kopieren“ für Fehlermeldungen
- Entfernt: die experimentelle FROMRADIO-Notify-Subscription (die Firmware setzt die Eigenschaft nicht, der Code lief nie)
- Tests: `BleReadPumpTests` (Drain bis leer, Reihenfolge, Retry nach Senden, Link-lost nach 3 Fehlern, Run-Loop mit Signal und Poll, Signal-Koaleszenz, Log-Zeile), `BleStaleBondClassifierTests` (Unreachable nie Kopplungsproblem, Befund-Texte)
- Handbuch (Schnellstart → „Bluetooth bricht ständig ab?“): Lesemodell, schonender Modus, 📶-Anzeige, Kopplungsregel

### 😀 Emojis in Nachrichten: bunt und aktuell

- **Nachrichtentext zeigt Emojis jetzt farbig:** Bisher rendert WPF Emojis im Nachrichtentext einfarbig (keine COLR-Schriften); Namen und Reaktionen nutzten bereits Emoji.Wpf. Jetzt werden die Emoji-Sequenzen im fertigen Nachrichtendokument (Kanal-Chat und DM-Fenster) durch Emoji.Wpf-Inlines ersetzt – Fettdruck, Links und Monospace bleiben erhalten
- **Emoji.Wpf 0.3.3 → 0.3.4:** Emoji-Daten 13.1 → 15.0. Neuere Emojis wie 🫡 (Unicode 14) waren der Bibliothek unbekannt und blieben Schwarz-Weiß-Text, auch in Node-Namen und Reaktionen. Voraussetzung für die Darstellung bleibt die Systemschrift Segoe UI Emoji (Windows 11 kennt 🫡, Windows 10 nicht)
- Tests: `EmojiInlineTests` (Emoji-Daten kennen Unicode 14/15; gebundenes Nachrichtendokument bekommt Emoji-Inlines, Text/Fett/Links bleiben erhalten)

### 🐛 Fehlerbehebungen (GitHub-Issues)

- **#83 Sortierung nach SNR und RSSI:** Die Spalten zeigen seit der Node-Liste von 1.6 `SnrDisplay`/`RssiDisplay` („2 Hops“, „MQTT“, „7,5 / MQTT“ bzw. leer bei Relay/MQTT), die Sortierung griff aber weiter auf die Rohwerte zu – ein Node mit „3 Hops“ stand nach dem SNR seines letzten weitergeleiteten Pakets einsortiert, die sichtbare Reihenfolge wirkte zufällig. Neue `NodeSortKeys` sortieren nach dem, was die Spalte zeigt, SNR und RSSI mit denselben Gruppen: erst direkte Links nach Wert, dann Relays nach Hop-Zahl (weniger Hops = besser), dann MQTT mit/ohne früherem Direkt-SNR, dann unbekannt. Zahlen werden kulturtolerant gelesen („12,5“ und „12.5“), was auch Entfernung und Akku betrifft. Gilt für Listen-Spaltenköpfe und die Sortier-Box der Kachelansicht. Zweite Ursache: Favoriten wurden immer als Block nach oben gezogen – mit einem Dutzend Favoriten verdeckte das jede Spaltensortierung. Bei aktiver Spaltensortierung bleiben jetzt nur der eigene Node und angepinnte Nodes oben, Favoriten sortieren mit (in der Standardreihenfolge ohne Spaltensortierung bleibt der Favoriten-Block). Mit Tests
- **Node-Liste: Filter „Nur Direktverbindungen“** (neben „MQTT ausblenden“/„Favoriten“): Nodes, die der eigene Node selbst per Funk gehört hat – letztes Paket mit 0 Hops und nicht über MQTT, also genau die Zeilen, deren SNR-Spalte einen Wert statt „N Hops“/„MQTT“ zeigt. Das 📶-Flag der Firmware 2.8 („über eigenes Funkgerät gehört“) zählt bewusst nicht, es ist auch bei weitergeleiteten Paketen gesetzt. Nebenbei: `hops_away` aus der Node-DB wird nur noch übernommen, wenn die Firmware es wirklich gesetzt hat (vorher wurde „unbekannt“ zu „0 Hops“), und ein Snapshot ohne Hop-Info überschreibt keine live gezählten Hops mehr
- **#82 Dark Mode im Firmware-Update-Assistenten (unlesbar):** Das Fenster hatte keinen ModernWpf-Fensterstil und feste helle Farben (`#666`-Text, helle Hinweisboxen, Schwarz im Code-Behind). Jetzt `UseModernWindowStyle`, Theme-Pinsel für Sekundärtext, Fehlerfarbe und Fußzeile, Hinweis-/Warnboxen als Alpha-Tönung; Code-Behind setzt statt Schwarz keine Farbe (erbt das Theme). Der MeshStick-Assistent hatte denselben Aufbau und ist mit umgestellt. Nicht umgestellt (gleiches Muster, noch ungeprüft): LinkProfile-, MapPick(er)-, NodeKeyMismatch-, SegmentSnr-, TDeck*- und WaypointCreate-Fenster
- **#81 „Benutzerinfo anfordern“ ging immer auf Kanal 0:** Die manuelle Info-Anfrage (Benutzerinfo, Position, Telemetrie …) sendete fest auf dem Primärkanal. Teilt der Gegenüber mit uns nur einen Sekundärkanal (bei ihm Index 0, bei uns Index 1), konnte er die Anfrage nicht entschlüsseln und antwortete nie – der Public Key blieb auf beiden Seiten gelb. Jetzt geht die Anfrage wie die automatischen auf den Kanal, auf dem zuletzt ein Paket dieses Nodes entschlüsselt wurde; das Log nennt den Kanal. Die automatische Anfrage („unknown channel sender“) nutzte schon den Paketkanal – meldet der Reporter weiterhin `ch=0`, brauchen wir sein Debug-Log mit der auslösenden Nachricht
- **#73 DMs erschienen auch im Primärkanal:** Im Inline-DM-Modus liegen DMs mit in der Nachrichtenliste und tragen einen Kanalindex (meist 0). Der Kanal-Wechsel filterte sie heraus, der Neuaufbau der Ansicht (History aus der DB, Kanalnamen-Refresh) nicht – danach standen alle DMs im Kanal 0 („LongFast“). Der Neuaufbau filtert jetzt gleich: offene DM → nur dieser Partner, offener Kanal → keine DMs

---

## [1.7.3.4] - 2026-11-24

### 🔌 MeshStick-Assistent (Tools-Tab)
- **Elecrow MeshStick am PC einrichten:** Der USB-Stick (CH341A-USB-SPI-Bridge + SX1262, ohne eigenen Prozessor) läuft als Node auf dem Rechner – mit `meshtasticd`, der nativen Meshtastic-Firmware, als Windows-Dienst. Neuer geführter Assistent: Voraussetzungen (Internet, Adminrechte) → CH341PAR-Treiber (WCH-Downloadseite, Datei aus dem Download-Ordner installieren, EXE oder ZIP per `pnputil`; Gerätestatus alle 3 s neu geprüft) → meshtasticd-MSI beschaffen (Meshhessen-Build aus `SMLunchen/mh_firmware`, offizielle Releases sobald sie ein Windows-MSI führen, oder lokale Datei) → `config.yaml` mit der MeshStick-Pinbelegung und TCP-Port nach `%ProgramData%\Meshtastic` schreiben, MSI installieren und Dienst starten (eine UAC-Abfrage) → Verbindung per TCP `127.0.0.1:4403` → LoRa-Einstellungen mit **Meshhessen-Button** (EU868, ShortSlow, Hop 7, Kanal „Mesh Hessen“) oder manuell → fertig
- **CH341PAR-Treiber wird mitgeliefert:** Das WCH-Paket (Version 2.6.2025.4, WHQL-signiert, unveränderter Ordner „WIN 1X“ aus CH341PAR.EXE) steckt als Ressource in der EXE; der Assistent installiert es per `pnputil /add-driver` mit einer UAC-Abfrage und ohne WCH-Dialog. Hintergrund: Die WCH-Downloadseiten sind reine Script-Seiten ohne stabile Datei-URL, der Microsoft Update Catalog führt nur eine Version von 2009 ohne die DLL, und die WCH-EXE (WinRAR-SFX mit GUI-Setup) kennt keinen Silent-Modus. Neuere WCH-Pakete lassen sich weiterhin aus dem Download-Ordner installieren
- **Dienst ohne Adminrechte startbar:** Ein Meshtastic-Neustart (jedes Speichern) beendet den Prozess des Nodes. Der Assistent gibt angemeldeten Benutzern Start/Stopp-Rechte am Dienst (`sc sdset`); der Client startet den Dienst beim Verbinden mit `127.0.0.1` selbst, wenn der Port nicht antwortet – auch im automatischen Reconnect
- **Konfiguration vor dem MSI, „Daemon testen“:** Das MSI startet den Dienst sofort nach dem Kopieren und behält eine vorhandene config.yaml. Mit seiner eigenen Standard-Config (`Module: auto`) findet meshtasticd den Stick, sucht dann den Linux-Ordner available.d und beendet sich – Windows Installer nimmt daraufhin alles zurück (Error 1920 → 1603, so beim ersten Gerätetest). Der Assistent schreibt die Konfiguration jetzt vor der Installation, hängt die Fehlerzeilen des MSI-Logs ins Protokoll und hat einen Knopf „Daemon testen“: meshtasticd 12 s im Vordergrund mit genau dieser Konfiguration, die EXE dafür ohne Adminrechte per `msiexec /a` aus dem MSI geholt – die Konsolenausgabe ist der einzige Ort, an dem der Daemon sagt, warum er nicht startet
- Neue Einstellungen `MeshStickApiPort` (4403) und `MeshStickMirrorRepo`; Downloads und Einrichtungsprotokoll im Ordner `meshtasticd\` neben der EXE
- Handbuch-Kapitel „MeshStick-Assistent“ (DE/EN); Meshhessen-Profil aus dem Kanäle-Tab in eine dialogfreie Kernfunktion ausgelagert, die der Assistent mitnutzt

---

## [1.7.3.2] - 2026-11-17

### 🐛 Behoben
- **Nachrichten aus dem Primärkanal landeten im Sekundärkanal (und umgekehrt):** Betroffen waren Nachrichten, die der Node noch verschlüsselt weiterreicht (über MQTT relayt) und die der Client selbst entschlüsselt. Sie behielten den 8-Bit-Kanal-Hash als Kanal statt des Kanal-Index: Hash 0–7 wurde als Index gelesen (falscher Tab), alles andere – etwa 8 für den unbenannten Standard-Primärkanal („LongFast“, Standard-PSK) – wurde zu „Anderer Kanal“ und rutschte durch jeden Filter in den gerade geöffneten Tab. Nach dem Entschlüsseln trägt das Paket jetzt den Index des passenden Kanals; teilen sich zwei Kanäle einen Hash, gewinnt nur der, dessen Klartext ein gültiges Paket ergibt. Nachträglich entschlüsselte Nachrichten (Schlüssel kam später) bekommen den Index ebenfalls
- **Primärkanal ohne Namen konnte einen Zufallsnamen bekommen:** Beim Auslesen des Kanalnamens galt das erste Byte 0x1A irgendwo in den rohen Einstellungen als Namensfeld – bei einem unbenannten Kanal traf das ein Byte im PSK. Es zählt jetzt nur das geparste Namensfeld, sonst der Preset-Name
- **Primärkanal war nach dem Verbinden nicht vorausgewählt:** Der Rollenvergleich prüfte auf „PRIMARY“, die Rolle kommt aber als „Primary“ an – gewählt wurde der zuerst eingetroffene Kanal
- **Direktnachrichten in den ersten Sekunden nach dem Verbinden konnten als Kanalnachricht gespeichert werden**, weil die eigene Node-ID der Oberfläche erst nach allen Node-Events bekannt war; sie wird jetzt direkt vom Protokolldienst bezogen
- **Bluetooth: Hinweis bei ständigen Verbindungsabbrüchen:** Analyse eines Nutzer-Logs (ThinkNode M6, Firmware 2.7.26, 140 Abbrüche an einem Abend – 66 davon Folgefehler der Reconnect-Schleife): Windows meldet den Abbruch jeweils ~2 s nach den letzten Daten, gehäuft mitten im Node-Listen-Download, danach ist der Node 10–50 s nicht erreichbar; der Node hängt fest auf dem Dachboden und ist nur per Bluetooth angebunden – das Bild einer zu schwachen Funkstrecke. Der Client kann das nicht reparieren, benennt es aber jetzt: nach dem dritten unerwarteten Abbruch innerhalb von 10 Minuten erscheint einmalig ein Hinweis mit den typischen Ursachen (Funkstrecke, Adapter, 2,4-GHz-Störer, zweiter Client, Node-Neustart; bei nRF52 + Firmware vor 2.8 zusätzlich: ein serieller USB-Client schaltet dort BLE komplett ab, Firmware-PR #10349 behebt das ab 2.8.0 – Update über Tools → Firmware-Update). Dazu ein Abschnitt im Handbuch (Schnellstart → „Bluetooth bricht ständig ab?")
- **Sitzungsende wird dem Node gemeldet:** Beim Trennen (Button, Schließen, Firmware-Update, Verbindungswächter) sendet der Client jetzt `ToRadio.disconnect` wie Python-CLI und Android-App. Bisher blieb die API-Sitzung auf dem Node bis zum 15-Minuten-Timeout offen – auf nRF52 mit Firmware < 2.8 war Bluetooth nach einer seriellen Sitzung im Client genauso lange tot
- **Client-Absturz beim Schließen mit aktiver Bluetooth-Verbindung:** Das Trennen lief synchron auf dem UI-Thread (Reader-Thread-Join + WinRT-Freigabe) und konnte den Prozess ohne Spur beenden (Log endete nach „[BLE] Disconnecting..."). Das Fenster wird jetzt sofort ausgeblendet, die Verbindung im Hintergrund mit 5-Sekunden-Limit abgebaut, danach beendet sich die App
- **BLE-Reader-Thread startete vor dem Verbunden-Flag** und konnte sich sofort wieder beenden bzw. eine gesunde Verbindung selbst kappen („Reader thread stopped unexpectedly, forcing disconnect"); Reihenfolge korrigiert. Ein Verbindungsabbruch, den Windows noch während des Verbindungsaufbaus meldet, wird nicht mehr als Teardown behandelt („Cannot access a disposed object" im Reconnect)
- **Initialisierung lief auf toter Verbindung weiter:** Nach einem Verbindungsabbruch mitten im Config-Download meldete die alte Protokollinstanz noch „Init complete", feuerte alle Node-Events und startete den Heartbeat – parallel zum Reconnect. Die Protokollschicht wird jetzt beim Verlust des Transports sofort gestoppt
- **Mehrfaches gleichzeitiges Trennen** (Geräte-Event, Reader-Thread, Benutzer) läuft jetzt nur noch einmal durch
- Geräte-Architektur-Erkennung (Firmware-Assistent): Hardware-Namen in Enum-Schreibweise (`ThinknodeM6`) werden erkannt, ThinkNode M3–M9/G3 ergänzt, längster Treffer gewinnt (PICOMPUTER war fälschlich RP2040)

### ✨ Verbindung
- **Reconnect ohne Node-Listen-Download:** Beim automatischen Neuverbinden mit demselben Node fordert der Client nur noch Konfiguration und Kanäle an (`want_config_id` 69420, Firmware ≥ 2.6.8) und behält die Node-Liste der Sitzung – sie bleibt während des Reconnects auch sichtbar. Meldet sich ein anderer Node (Gerät gewechselt), wird alles neu geladen. Auf schwachen Bluetooth-Strecken war der 40-Sekunden-Download der Moment, in dem die Verbindung meist wieder abriss
- **Reconnect mit Backoff:** Nach fünf schnellen Versuchen (3 s Abstand) wächst der Abstand auf 6, 12, 24, 48 und 60 s; bei gehäuften Bluetooth-Abbrüchen startet der erste Versuch später (bis 60 s). Das Fenster für den automatischen Wiederaufbau wächst so von 45 Sekunden auf rund 7 Minuten
- **Signalstärke beim Verbinden:** Während des Bluetooth-Verbindungsaufbaus hört der Client die Advertising-Pakete des Nodes mit und schreibt die Signalstärke ins Log („Node signal during connect: −87 dBm“); der Hinweis bei wiederholten Abbrüchen nennt sie ebenfalls. Kostet keine Wartezeit
- **Debug-Option „Node-Log über Bluetooth mitlesen“:** Zeigt das Debug-Log des Nodes als `[NODE]`-Zeilen im Client-Log (Firmware-Characteristic LOGRADIO; der Node braucht „Debug-Log über API“ in der Sicherheits-Konfiguration). Standardmäßig aus, weil jede Zeile zusätzlich über die Funkstrecke geht

### 🔧 Diagnose
- Log-Kopf enthält jetzt Client-Version, .NET-Laufzeit und Windows-Version
- Unbehandelte Ausnahmen (UI-Thread, Hintergrund-Tasks, AppDomain) werden mit vollständigem Stacktrace ins Log geschrieben; einzelne UI-Ausnahmen beenden die App nicht mehr sofort

---

## [1.7.3] - 2026-11-10

### ⬆️ Firmware-Update-Assistent (Tools-Tab)
- **Neuer geführter Assistent** zum Aktualisieren der Node-Firmware direkt aus dem Client – wie in der Android-App: Gerät & Katalog → Übertragungsweg → Firmware → Prüfung → Übertragung → Fertig
- **Vier Übertragungswege:** ESP32 **WLAN-OTA** (Unified-OTA-Loader über TCP 3232, IP per UDP-Beacon), ESP32 **Bluetooth-OTA** (ACK-getaktet, Hash-geprüft), nRF52 **Bluetooth-DFU** (Nordic Legacy- *und* Secure-DFU über den Adafruit-Bootloader, automatische Erkennung, Resume/Retry, Stale-Session-Reset) sowie **UF2-Laufwerk** für nRF52/RP2040 (Gerät startet als USB-Laufwerk, Datei wird automatisch kopiert). ESP32 seriell wird bewusst nicht unterstützt (Hinweis auf den Web-Flasher)
- **Firmware-Quellen:** offizielle Releases von api.meshtastic.org (**Stable und Alpha**) mit Release-Notes, Versionsvergleich (Update/gleich/Downgrade-Warnung) und Prüfung, ob das Release einen Build für das Gerät enthält – oder **lokale Dateien** (.bin / -ota.zip / .uf2). Downloads werden im Ordner `firmware/` zwischengespeichert (Prefetch) und per Manifest-MD5/Größe verifiziert
- **Gerätekatalog offline:** Katalog und Release-Liste werden lokal gecacht; ohne Netz arbeitet der Assistent aus dem Cache und zeigt an, wenn keine Validierung möglich ist
- **Firmware vorab laden:** eigener Dialog (Tools-Tab und Schritt 3), der ein Release für beliebige Gerätetypen in `firmware/<Version>/` herunterlädt – ESP32 OTA-.bin, nRF52 -ota.zip + .uf2, RP2040 .uf2 –, damit Nodes später ohne Internet aktualisiert werden können; Schritt 3 markiert Releases mit vorhandener Datei als „💾 offline verfügbar" und wählt sie offline vor. Eigene Builds (PlatformIO `firmware.bin`/`.uf2`) laufen über „Lokale Datei" und werden anhand von Chip-ID/Image-Header statt Dateiname geprüft
- **Absicherung vor dem Start:** Dateiprüfung (ESP-Image-Header und Chip-ID vs. Architektur, App-Deskriptor statt Factory-Image, UF2-Family-ID, DFU-Manifest), Dateiname vs. Build-Kennung, Akkustand, Support-Status („activelySupported", Bootloader-Upgrade-Hinweis), Firmware ≥ 2.7.17 für ESP32-OTA; optionales **Konfigurations-Backup als JSON** vor dem Update
- **Bluetooth-Adapter:** Anzeige des aktiven Adapters; Windows erlaubt keine Adapterwahl – bei mehreren Adaptern erscheint ein Hinweis, den anderen im Geräte-Manager zu deaktivieren (z. B. für einen Stick mit Richtantenne)
- **Wiederherstellung:** Ein Gerät, das bereits im Bootloader steckt, kann ohne Mesh-Verbindung per UF2 oder Bluetooth-DFU geflasht werden
- Nach dem Update: Ein-Klick-Reconnect mit Anzeige der neuen Firmware-Version
- Bluetooth-Verbindung allgemein: Veraltete Windows-Kopplungen werden jetzt **aktiv erkannt** – vor jedem BLE-Connect fragt der Client die von Windows gespeicherte GATT-Tabelle des gekoppelten Geräts ab; fehlt darin der Meshtastic-Dienst (typisch nach einem Firmware-Update oder einem Bluetooth-OTA, bei dem der Loader unter derselben Adresse lief), wird die Kopplung automatisch entfernt und neu aufgebaut. Schlägt die Dienstsuche trotzdem fehl, folgt ein zweiter Versuch mit frischer Kopplung; erst danach erscheint der Ja/Nein-Dialog zum manuellen Entkoppeln
- Gerätemetadaten (Firmware-Version, Hardware-Modell) werden jetzt direkt aus dem Verbindungs-Handshake übernommen – bisher nur per nachgelagerter Admin-Abfrage, die bei TCP-Verbindungen leer bleiben konnte
- Fenster-Fix: Firmware-Assistent, Display-Spiegelung und Höhenprofil minimieren beim Schließen nicht mehr das Hauptfenster
- Protokoll: `ota_request`, `enter_dfu_mode_request` und `ClientNotification` werden jetzt unterstützt

### 💾 Konfiguration sichern & wiederherstellen (Tools-Tab)
- **Backup erstellen:** komplette Gerätekonfiguration als JSON (Owner, alle Config-/Modul-Abschnitte, alle 8 Kanäle inkl. Schlüssel), Vorschlag `firmware\backups\node-<ID>-<Datum>.json`; derselbe Export läuft optional im Firmware-Assistenten vor dem Update
- **Backup wiederherstellen:** Datei wählen → Zusammenfassung (Quell-Node, Firmware-Versionen, enthaltene Abschnitte) → Bestätigung → alle Abschnitte werden in einer `begin_edit_settings`/`commit_edit_settings`-Transaktion geschrieben (ein Neustart). Stammt das Backup von einem anderen Node, bleibt der Sicherheits-Abschnitt (Schlüssel) außen vor – kein Identitäts-Klon, aber Ersatzgeräte lassen sich damit komplett einrichten

### 🐛 Behoben
- **Verbindung schlief nach ~2 Stunden ein (seriell/TCP), keine neuen Pakete mehr:** Die Meshtastic-Firmware schließt ihre Client-Schnittstelle 15 Minuten nach der letzten vom Client *gesendeten* Nachricht (`SERIAL_CONNECTION_TIMEOUT` / `TCP_IDLE_TIMEOUT_MS`) und liefert dann still keine Pakete mehr – der Port bleibt offen, deshalb griff kein Reconnect. Solange der Client Node-Info-Anfragen oder Reaktionen schickte, blieb die Verbindung zufällig am Leben; in den Logs riss der Datenstrom exakt 15 Minuten nach der letzten eigenen Sendung ab. Der Client sendet jetzt wie Python-CLI und Android-App alle 5 Minuten ein `heartbeat`
- **Verbindungswächter:** Firmware ≥ 2.8 beantwortet jeden Heartbeat mit einem `queueStatus`; bleiben zwei Antworten in Folge aus (bei älterer Firmware: 45 Minuten gar kein Frame), gilt die Verbindung als tot und wird automatisch neu aufgebaut – auch wenn Port oder Socket noch offen sind

---

## [1.7.2] - 2026-11-09

### 🛠️ Node-Konfiguration komplettiert (Android-Parität)
- **GPS-Festposition wird wieder vorbefüllt:** Die Koordinatenfelder der lokalen Node-Konfiguration blieben leer — sie werden jetzt wie in der Android-App (und wie im Remote Admin) aus dem NodeDB-Eintrag des eigenen Geräts geladen.
- **Sechs fehlende Module ergänzt** (Abgleich mit der Android-App): **Audio (Codec2-Sprachfunk)**, **Remote Hardware** (GPIO übers Mesh, inkl. Sicherheitshinweis), **Ambient Lighting** (RGB-LEDs), **Detection Sensor** (Türkontakt/Bewegungsmelder mit Trigger-Typ, Pull-up, Glocke), **Paxcounter** (WLAN/BLE-Personenzählung) und **TAK/ATAK** (Team + Rolle, Firmware 2.8) — alle mit Clone-and-Update, sodass unbekannte Felder nie gelöscht werden.
- **🏮 Mesh Beacon (Firmware 2.8) komplett neu:** Empfangen/Senden/Legacy-Split, Beacon-Nachricht (max. 60 Byte, byte-genau geprüft), Intervall (min. 1 h), Kanal-Angebot aus der Kanaltabelle (mit PSK-Warnhinweis), Preset-/Frequenz-Slot-Angebot — **auch im Remote Admin als eigener Reiter** (z. B. für Router), dort mit „unverändert lassen"-Option fürs Kanal-Angebot. Mit deutlicher Warnung: Broadcast auf einem fremden Modem-Preset schaltet das Funkmodul um — währenddessen kein Empfang auf dem primären Preset (für Router ungeeignet!).
- **Serielle Modi vervollständigt:** WS85 (Wetterstation), VE.Direct (Victron), MS_CONFIG, LOG, LOGTEXT und MODBUS ergänzt.
- **Modem-Presets vervollständigt** (lokal + Remote Admin): Short Turbo, Long Turbo, Lite/Narrow/Tiny Fast+Slow, Medium Turbo; Long Slow/Very Long Slow als veraltet markiert.
- Mesh Beacon und TAK werden nur bei Firmware ≥ 2.8 abgefragt (kein Lade-Timeout auf älteren Geräten; Hinweis im Panel).

### 📦 Protobuf-Update auf v2.8.2
- **Offizielle Meshtastic-Protobufs von v2.7.26+ auf v2.8.2 gezogen** (Submodule `ffd5ad4`). Drop-in: keine Code-Brüche, alle Tests grün. Neue Hardware-Modelle (Heltec Mesh Pocket V2, T-Connect Pro, MeshPager X2, Nodara u. a.) werden damit korrekt benannt.

### 💬 Node-Status (StatusMessage-Modul, FW 2.7.20+)
- **Eigener Status per Klick:** Neuer Status-Button in der Kopfzeile neben dem Funk-Echo-Radar — Freitext (max. 79 Byte, Byte-Zähler im Dialog), wird vom Gerät ohne Neustart übernommen und ins Mesh gefunkt (bei Änderung + ca. alle 12 h). Leer = Status löschen.
- **Status anderer Nodes sichtbar:** Port-36-Broadcasts werden jetzt dekodiert — Anzeige in der Node-Liste (💬 mit Tooltip, in der Kachel-Ansicht als eigene Zeile) und als Banner im Node-Info-Fenster. Letzter Status je Node wird lokal gespeichert und nach dem Neustart wiederhergestellt (Statuses funken nur alle 12 h).

### 📡 Funk & Kanäle
- **AEAD-Kanäle (FW 2.8, experimentell) voll unterstützt:** Kanäle mit `use_aead` (AES-CCM, 12-Byte-Auth-Tag statt CTR) bekommen ein 🛡-Badge in der Kanalliste, und der Client kann sie jetzt selbst **ent- und verschlüsseln** (MQTT-Fallback-Decrypt, „Nur HF"-Traceroute) — Schema exakt nach Firmware-Quelle (Nonce aus Paket-ID+Absender, AAD aus Absender+Ziel), mit Manipulations-Erkennung und Tests.
- **„Direkt per Funk gehört" (FW 2.8):** Das Gerät meldet jetzt pro Node, ob es ihn über das eigene Funkgerät auf dem aktuellen LoRa-Slot gehört hat — als 📶 in Node-Liste und Kachel (nur bei Geräten mit 2.8er-Firmware; vorher ist das Bit nicht unterscheidbar und bleibt aus).
- **Funk-Echo-Airtime-Tabelle vervollständigt:** Alle aktuellen Modem-Presets (LongTurbo, MediumTurbo, Lite/Narrow/Tiny Fast+Slow) aus der Firmware übernommen — vorher blieb die Airtime-Quittung auf diesen Presets stumm.
- **Namens-Limits byte-genau durchgesetzt:** Firmware 2.8 kappt lange Node-Namen auf 24 UTF-8-Byte (vorher 39). Node-Konfiguration und Fernverwaltung prüfen jetzt vor dem Speichern byte-genau gegen die Firmware-Version des Zielgeräts (Umlaute zählen doppelt); Kurzname max. 4 Byte.

### 🔐 Firmware-2.8-Features (erscheinen nur mit unterstütztem Gerät)
- **Authentifizierte Empfangsbestätigungen:** Firmware 2.8 kann ACKs kryptografisch signieren (`ack_proof`). Der Client zeigt das jetzt am Zustellstatus: ✓✓🛡 = Bestätigung verifiziert, ✓✓‼ in Rot = Signatur UNGÜLTIG (möglicherweise gefälscht), jeweils mit Tooltip. Grundsatz: **nur flaggen, nie blocken** — die Zustellung selbst wird dadurch nie verändert; ältere Firmware zeigt wie bisher ✓✓.
- **Paket-Signatur-Richtlinie einstellbar:** Neues Feld im Security-Panel (Node-Konfiguration **und** Fernverwaltung): Kompatibel (Standard) / Ausgewogen / Strikt — mit Warnhinweis, dass Strikt ältere Nodes ausblendet. Durchsetzung ist Sache der Firmware.
- **📺 Geräte-Display spiegeln:** Meldet das verbundene Gerät ein Display in seinen Metadaten (Firmware 2.8), erscheint im Tools-Tab ein neuer Abschnitt — ein Klick zeigt den Geräte-Bildschirm live im Client (nur lokale Verbindung). Unterstützt Mono-OLEDs (inkl. Farb-Palette für Zonen-Einfärbung) und TFT/Farb-Displays (RGB565-Teilbild-Updates), pixelgenau skaliert. Schließen beendet die Spiegelung.

### 🌡 Telemetrie, Dashboard & Karte
- **Strahlung wahlweise in µSv/h:** Neue Einstellung „Strahlung in µSv/h anzeigen" (Umrechnung 1 µSv/h = 100 µR/h) — gilt für Karten-Infoboxen und Dashboard (Werte, Achsen, Zonen-Grenzen); gespeichert wird weiterhin in µR/h.
- **Blitzsensor (AS3935):** `Blitze/1 h` und `Gewitter-Distanz (km)` werden erfasst — als Dashboard-Metriken (mit Warn-/Alarm-Zonen, z. B. „Alarm wenn Gewitter näher als 10 km" über die Tief-Grenze) und im Karten-Overlay/Info-Boxen.
- **Boden-/Wasser-Sonden (neue Telemetrie-Variante):** pH (Boden/Wasser), Leitfähigkeit, Salzgehalt, NPK, gelöster Sauerstoff, ORP, CSB/BSB, Trübung, Nitrat, Ammonium, Sonneneinstrahlung — gespeichert, im Karten-Overlay wählbar; Boden-pH und Bodenfeuchte zusätzlich als Dashboard-Metriken. Im Funk-Echo laufen solche Anfragen bewusst als „Umweltdaten".
- **Strahlung (µR/h) als Dashboard-Metrik** nachgerüstet (wurde bereits erfasst und auf der Karte gezeigt, fehlte aber im Dashboard).

---

## [1.7.1] - 2026-11-09

### 📻 Kanäle
- **Kanalnamen-Limit wird jetzt durchgesetzt:** Die Firmware erlaubt für Kanalnamen maximal **11 UTF-8-Byte** (Umlaute/Sonderzeichen zählen doppelt) — längere Namen ließen das Gerät den kompletten Kanal-Schreibvorgang verwerfen, der Client ließ die Eingabe aber zu. Jetzt: Eingabefeld im „Kanal hinzufügen"-Dialog auf 11 Zeichen begrenzt + Byte-genaue Prüfung mit Hinweis (Umlaute!), und der Schreibpfad kappt Namen aus allen Quellen (Dialog, Import, Presets) sicher an der Zeichengrenze — ein Umlaut oder Emoji wird nie halbiert. Mit Unit-Tests.

### 📨 Nachrichten
- **DMs tauchten im aktiven Kanal auf:** Das Gegenstück zum vorigen Fix (Kanal-Nachrichten im DM-Bereich): Beim Kanalwechsel baute die Seitenleiste die sichtbare Liste nur nach Kanal-Index neu auf — eingehende Inline-DMs reiten transporttechnisch aber ebenfalls auf einem Kanal-Index (meist 0) und rutschten so in den Primärkanal. Der Neuaufbau schließt Direktnachrichten jetzt explizit aus (gleiche Unicast-Regel wie der Live-Empfangspfad, als gemeinsamer Helper).
- **Mehrzeilige Nachrichten mit Umschalt+Enter (#72):** Im Nachrichteneingabefeld (Hauptfenster und DM-Fenster) fügt **Umschalt+Enter** jetzt einen Zeilenumbruch ein — wie in der Android-App. **Enter** allein sendet weiterhin. Das Eingabefeld wächst dabei bis zu einer Maximalhöhe mit und zeigt dann einen Scrollbalken.

### 🛠️ Node-Konfiguration
- **Kanalnamen wurden beim Speichern gelöscht (#69, kritisch):** Wer in der Node-Konfiguration Positions-Genauigkeit oder MQTT-Up-/Downlink eines Kanals speicherte, verlor dabei die **Kanalnamen** auf dem Gerät (nach dem Neustart nur noch „Channel 1, 2, …"). Ursache: `set_channel` ersetzt den **kompletten** Kanal auf dem Gerät, der Client baute die Nachricht aber nur aus den im Dialog bearbeiteten Feldern zusammen — Name (und weitere Felder wie die Kanal-ID) fehlten und wurden damit geleert. Jetzt wird der vom Gerät geladene Original-Kanal geklont und nur die drei tatsächlich bearbeiteten Felder geändert; ohne geladenen Original-Kanal wird sicherheitshalber gar nicht geschrieben. Mit Regressionstests bis auf die Funk-Schnittstelle (Name/PSK/ID bleiben im gesendeten Paket erhalten).

---

## [1.7.0] - 2026-10-23

_Hinweis: enthält auch alle Änderungen der nie veröffentlichten 1.6.4.7 (Abschnitte ab „📍 Standort-Triangulation" unten)._

### 📡 Funk-Echo: „Wer funkt mich an?" (V1, #66)
- **Unsichtbare Anfragen sichtbar gemacht:** Wenn eine andere Station gezielt etwas von deinem Node wissen will (NodeInfo, Position, Telemetrie, Traceroute — jeweils mit `want_response` — sowie Admin-Pakete), erkennt der Client das jetzt und zeigt es an. Grundlage: Die Firmware reicht jedes empfangene Paket an den Client weiter — nur ihre eigenen Auto-Antworten nicht, deshalb gibt es ehrlich nur „Anfrage erkannt" (kein erfundenes „beantwortet"). Antworten auf *eigene* Anfragen und mitgehörte Fremd-Pakete werden sauber ausgefiltert (request_id/Adressat), ebenso der Verbindungs-Backlog.
- **Radar in der Statusleiste:** Neues Funkmast-Element (nach dem Vorbild von `img/HF_ICON.svg`) neben Mesh Health — bei einer Anfrage läuft eine farbige Welle nach außen (Farbe = Anfrageart, Traceroute pulst doppelt), dazu ein Zähler-Badge und für ein paar Sekunden ein Flyout wie „🛰️ KELL verfolgt den Funkweg zu uns!". Meldungsstil umschaltbar **Locker/Sachlich** (Einstellungen), das ganze Feature abschaltbar.
- **Journal & Statistik:** Klick öffnet „📡 Wer funkt mich an?" — chronologisches Journal (nach Tagen gruppiert; Anfrage-Bursts derselben Station werden als ×n gebündelt statt 30 Einzelzeilen; Quelle-Badge direkt/n Hops/☁ MQTT; bei Traceroute-Anfragen sogar der Hinweg „via …") und 7-Tage-Statistik (Anfragen/Stationen/Traces, Typ-Balken, „Neugierigster Node"). Persistiert in `telemetry.db` (Tabelle `request_echo`, unterliegt der Telemetrie-Aufbewahrung). Mit Unit-Tests (Klassifizierung + Burst-Aggregation).
- **Telemetrie-Anfragen nach Datengruppe unterschieden:** Die angefragte Variante (Gerätedaten, Umweltdaten, Luftqualität, Strom, Mesh-Statistiken, Host, Gesundheit) wird aus dem Anfrage-Payload gelesen und in Meldung („🔎 FELD fragt nach unseren Umweltdaten."), Journal und Aggregation getrennt geführt — eine Umwelt- und eine Strom-Anfrage derselben Station bleiben zwei Einträge.
- **V2 — Filter, Toasts, Ruhemodus, Kiosk, „Antwort erwartet" & Dashboard-Metrik:**
  - **Filter im Fenster:** Zeitraum (24 h / 7 / 30 Tage — gilt für Journal und Statistik), Anfrageart und Node-Suche (Name/Kurzname/!hex)
  - **Statistik mit Telemetrie-Subcharts:** unter dem Telemetrie-Balken zeigt eine eingerückte Aufschlüsselung, welche Datengruppen gefragt waren (Umwelt, Strom, Gerätedaten …)
  - **„Antwort erwartet" ehrlich aus der lokalen Konfig abgeleitet** und im Journal angezeigt: NodeInfo/Traceroute/Gerätedaten → ✓; Positionsanfragen zeigen die konfigurierte Kanal-Genauigkeit („✓ Antwort erwartet (±2,9 km)" — Datenschutz-Transparenz) bzw. „✕ keine Antwort (keine Position)"; Sensor-Telemetrie „? je nach Sensorik"; Admin „🔐 nur mit Berechtigung". Die tatsächliche Aussendung der Firmware ist für den Client unsichtbar — deshalb bewusst keine „beantwortet"-Behauptung
  - **Journal-Kontextmenü:** Rechtsklick auf einen Eintrag → Node-Info, auf Karte zeigen, DM senden
  - **Optionale Windows-Toasts** bei neuen Anfragen (Einstellungen, gebündelt über die bestehende Toast-Drosselung) und **🔕 Ruhemodus** per Rechtsklick auf das Statusleisten-Radar (Puls/Flyout/Toast aus, Journal läuft weiter)
  - **Kiosk-Modus** kann Funk-Echo jetzt mit sperren
  - **Neue Dashboard-Metrik „📡 Funk-Echo (Anfragen an uns/h)":** wer wie oft anfragt, als Zeitreihe im Telemetrie-Dashboard — inkl. Warn-/Alarm-Zonen
- **V3 — Neugier-Radar, Karten-Integration & Airtime-Quittung:**
  - **📡 Radar-Tab (Retro-Sonar):** Schwarzes Scope mit Phosphor-grünen Entfernungsringen, Fadenkreuz und **rotierendem Sweep** — dein Node als leuchtender Funkmast in der Mitte, drumherum die anfragenden Stationen (je neugieriger, desto näher, größer und heller; log-skaliert, Glow inklusive); Stationen behalten ihren Platz über Aktualisierungen (Winkel aus der Node-ID). Tooltip zeigt Name + Typ-Aufschlüsselung; die Filter (Zeitraum/Typ/Suche) wirken mit. **Trifft live eine Anfrage ein, läuft ein Sonar-Ping wie im Film:** ein Ring breitet sich von der sendenden Station bis zur Mitte aus, wird „reflektiert", läuft zurück — und die Station blitzt auf
  - **Fix:** „📍 Auf Karte zeigen" zentrierte die Karte, wechselte aber nicht auf den Karten-Tab — sah aus, als passiere nichts
  - **Drilldown pro Station:** Klick auf eine Station öffnet unten die Detail-Leiste — stündliche Anfrage-Balken („Um 03:00 kamen 24 Telemetrie-Anfragen") plus Typ-/Datengruppen-Aufschlüsselung; Rechtsklick bietet wie im Journal Node-Info/Karte/DM
  - **🛰️ Anfrageweg auf der Karte:** Traceroute-Anfragen speichern den Hinweg — per Rechtsklick (Journal oder Radar) wird die Relais-Kette vom Anfrager bis zu dir als Traceroute-Layer auf die Karte gezeichnet (Legende, per ✕ entfernbar), die Ansicht springt zum Karten-Tab
  - **Antwort-Airtime-Quittung:** Neue Statistik-Kachel schätzt, wie viel Sendezeit die Auto-Antworten deines Nodes auf diese Anfragen kosten — Semtech-LoRa-Formel mit den Preset-Parametern der Firmware (SF/BW/CR je Modem-Preset, 16-Symbol-Präambel, 16-Byte-OTA-Header), gezählt werden nur sicher erwartete Antworten. Mit Unit-Tests abgesichert. Die experimentelle ACK-Heuristik („Antwort beobachtet") bleibt bewusst draußen — zu unsicher für eine ehrliche Anzeige

### 📊 Telemetrie-Dashboard (Grafana-Runde, #49/#50)
- **Warn- & Alarm-Zonen statt Einzel-Schwellwert:** Pro Widget lassen sich jetzt vier Grenzen setzen — ⚠ Warnung tief/hoch und 🚨 Alarm tief/hoch (leer = aus). Konfiguriert wird im Widget-Editor (✎); das Schwellwert-Feld auf der Widget-Karte ist weg. Bestehende Schwellwerte werden automatisch als „Alarm hoch" übernommen. Windows-Toasts melden jeden **Zonen-Wechsel** mit Schweregrad (🚨/⚠/✅ Entwarnung), weiterhin übergangsbasiert ohne Dauer-Gepiepe. Mit Unit-Tests abgesichert.
- **Gauge & Stat färben nach Zone:** Wert und Bogen zeigen grün/orange/rot je nach Zone; ein äußerer Zonen-Ring am Gauge markiert, wo die Grenzen auf der Skala liegen (Grafana-Stil). Die alte „tief=rot → hoch=grün"-Rampe war für „hoch ist schlecht"-Metriken (z. B. Kanalauslastung) schlicht falsch — ohne konfigurierte Grenzen ist der Gauge jetzt neutral gefärbt. In Linien-/Flächen-/Scatter-/Candlestick-Charts erscheinen die Grenzen als orange/rote Linien plus rote Alarm-Zone, im Balken-/Histogramm-Chart als vertikale Linien.
- **Node-Auswahl im Widget-Editor neu:** Checkbox-Liste statt Klick-Markierung — ausgewählte Nodes bleiben oben angepinnt sichtbar (auch wenn der Suchfilter sie nicht trifft), dazu „Alle/Keine", ein „n ausgewählt"-Zähler und kein stilles Auto-Anwählen des ersten Nodes mehr. Bei Einzel-Node-Widgets verhält sich die Liste wie Radio-Buttons.
- **Zoom aufgeräumt:** Zeit-Charts zoomen nur noch auf der Zeitachse (die Werteachse bleibt fix — kein diagonales Verzerren mehr), Doppelklick setzt die Ansicht zurück (Tooltip erklärt's). Heatmap, Histogramm, Balken und State-Timeline sind nicht mehr zoombar — dort erzeugte der Zoom nur Unsinn wie eine Stunden-Achse von −24 h bis +42 h.
- **Heatmap:** Farbskala folgt jetzt dem tatsächlichen Datenbereich statt der theoretischen Metrik-Spanne (−20…20 dB machten typische SNR-Werte fast einfarbig); die X-Achse zeigt Datumsangaben statt eines Tag-Index.
- **Histogramm:** Klassen über den echten Datenbereich statt der Metrik-Spanne — vorher quetschten sich alle RSSI-Werte in zwei Balken auf einer fast leeren Achse.
- **Candlestick entflackert:** Kerzen werden nach **lokalen** Kalendertagen gebildet (vorher UTC — der Schnitt um 1/2 Uhr nachts ließ Mitternachts-Rauschen die Farbe quasi zufällig rot/grün kippen); Kerzen ohne echte Richtung (Open ≈ Close) sind jetzt neutral grau.
- **⌀ MA-Button nur noch dort, wo er wirkt** (Linie/Fläche) — auf Heatmap & Co. schaltete er bisher eine Einstellung ohne jede sichtbare Wirkung.

### 📨 Nachrichten
- **Fix: Kanal-Nachrichten rutschten in offene Inline-DM-Chats.** War im Hauptfenster eine Direktnachrichten-Konversation geöffnet, wurden live eintreffende Kanal-Nachrichten (z. B. ein Public-Post des DM-Partners) in die sichtbare DM-Ansicht eingefügt — der Kanal-Anzeigefilter stand noch auf dem zuletzt offenen Kanal. Beim Ansichtswechsel verschwanden sie wieder (DB war korrekt). Jetzt rendern Kanal-Nachrichten nie in eine offene DM-Ansicht; stattdessen zählt der Ungelesen-Badge des Kanals in der Seitenleiste hoch.

### 🧭 Node-Liste
- **Fix: Positionen bekannter Nodes verschwanden immer wieder.** Zwei Ursachen, kein Timer: (1) Jeder NodeInfo-**Broadcast** über Funk (reines User-Paket, enthält nie eine Position) ersetzte den Node-Listeneintrag durch ein frisches Objekt ohne Koordinaten — ebenso jeder NodeDB-Eintrag des Geräts beim (Re-)Connect, wenn das Gerät die Position gerade nicht (mehr) kannte (NodeDB-Eviction/Neustart). NodeInfo-Schnappschüsse werden jetzt **gemergt statt ersetzt**: Eine bekannte Position wird nur noch von einer echten neuen Position überschrieben, nie auf „leer" zurückgesetzt (gleiches gilt für Batterie, Hardware, SNR, Favoriten-Flag & Co.). (2) Zusätzlich **füllt der Client nach dem Verbinden fehlende Positionen aus der eigenen Telemetrie-Datenbank zurück** (letzter gespeicherter Fix der vergangenen 30 Tage) — das Gerät vergisst, der Client nicht. Mit Regressionstests abgesichert.

### 🛠️ Fernverwaltung
- **Fix:** Das Schließen des Fernverwaltungs-Fensters konnte das Hauptfenster in die Taskleiste minimieren (gleiche Win32-Eigenheit wie zuvor beim Telemetrie-Fenster) — der Owner wird jetzt vor dem Schließen aktiviert. (#53)

### 🗺️ Karte
- **Abdeckungstexte auf DACH korrigiert:** Die In-App-Texte zu Karten-Modi, Tile-Download und T-Deck-Assistent sagten noch „nur Deutschland" — der Meshhessen-Tile-Server liefert aber Deutschland, Österreich und die Schweiz (DACH). Alle betroffenen Strings (de/en) aktualisiert; der veraltete Downloader-Hinweis auf OSM-Ratenlimits wurde durch den tatsächlichen Stand ersetzt (öffentliche OSM-/OpenTopoMap-Server sind für Downloads gesperrt, geladen wird vom Meshhessen- oder eigenen Server).

### 📍 Standort-Triangulation (Easteregg)
- **Standort-Triangulation (Easteregg):** Dreifachklick auf die „Analyse der letzten X Tage"-Zeile im Telemetriefenster blendet den Button „📍 Standort triangulieren" ein. Der schätzt die Position eines Nodes ohne GPS aus seinen HF-Nachbarn: Signal → Distanz über ein Log-Distance-Pfadverlust-Modell (868 MHz, RSSI@1 km ≈ −90 dBm, Exponent 2,5; SNR wird über den Noise Floor des Ankers in Pseudo-RSSI umgerechnet, beim eigenen Node zählt der gemessene RSSI), dann gewichtete Least-Squares-Trilateration. Auf der Karte (Raster + Vektor) erscheinen gestrichelte **Triangulationskreise** um die Anker (inkl. Distanz-Label) und die geschätzte Position — bewusst als grobe Schätzung dargestellt, das Gelände dominiert LoRa-Links. Der Layer hängt in der Traceroute-Legende und ist dort per ✕ entfernbar. Mindestens 2 Anker mit Position und Signalwert nötig; mit Unit-Tests abgesichert.
- **Triangulation: selbstkalibrierendes Distanzmodell.** Das Signal→Distanz-Modell kalibriert sich bei jeder Triangulation automatisch aus den eigenen Mesh-Daten: Alle HF-Links der letzten 30 Tage, bei denen *beide* Enden eine GPS-Position haben, liefern (echte Distanz, Signalwert)-Paare; daraus werden RSSI@1 km und Pfadverlust-Exponent per Regression gefittet (statt der Schreibtischwerte −90 dBm / 2,5). Schutzmechanismen: mindestens 8 Stichproben, ausreichende Distanz-Spreizung, physikalische Plausibilität, Begrenzung auf sinnvolle HF-Bereiche — sonst Fallback aufs Standardmodell. Das verwendete Modell steht im Log.
- **Triangulation: Modell-Wahl vor jeder Schätzung.** Sobald eine Selbstkalibrierung verfügbar ist, fragt der Client, ob das selbstkalibrierte oder das Standardmodell verwendet werden soll — beide Parametersätze werden im Dialog angezeigt. Hintergrund: Die gesammelten Links sind anfangs survivorship-verzerrt (nur funktionierende Links landen in der Datenbank), der Fit kann daher zunächst ungenauer sein als das Standardmodell und wird mit wachsender Datenlage besser.
- **Triangulation: Unschärfe-Region, Alternativposition & ehrlichere Modelle.** (1) Um die geschätzte Position erscheint jetzt eine **Unschärfe-Region** (gefüllter Kreis, ±km im Label), berechnet aus der tatsächlichen Kostenlandschaft — bei einseitiger Anker-Geometrie (z. B. Router ohne Abdeckung nach Norden) wird sie automatisch groß und zeigt ehrlich, wie wenig die Daten die Position festlegen. (2) Hat die Lösung **zwei plausible Regionen** (klassische Spiegel-Mehrdeutigkeit bei einseitigen/kollinearen Ankern), wird die **Alternativposition** als zweiter, halbtransparenter Marker angezeigt. (3) Die Selbstkalibrierung hat ein **Qualitäts-Gate** bekommen: Fits ohne echte Distanz-Korrelation (R² &lt; 0,2) werden verworfen statt absurde Mini-Kreise zu erzeugen; die Rest-Streuung des Fits (σ in dB) wird als **Unschärfe-Band** (zweiter, gepunkteter Kreis) an jedem Anker dargestellt — nie besser als ±50 % Distanz.
- **Triangulation: klare optische Trennung & Modell-Wahl mit Qualitätsangabe.** Ziel-Elemente sind jetzt eindeutig von den HF-Anker-Kreisen unterscheidbar: Anker = dünne gestrichelte/gepunktete Ringe, Unschärfe-Region = **durchgezogene, dickere Umrandung mit Füllung**, geschätzte Position = **großes Dreieck** mit weißem Rand und fetter Beschriftung, Alternativposition = kleineres halbtransparentes Dreieck. Die Modell-Abfrage erscheint wieder **immer**, wenn ein Fit existiert — das R²-Gate verwirft nicht mehr still, sondern der Dialog zeigt Fit-Qualität (R², Streuung σ) samt Empfehlung, und du entscheidest.
- **Triangulation: Vektorkarte zieht optisch gleich.** Auf der Vektorkarte waren alle Kreise durchgezogen und die Schätzung nur ein Punkt — jetzt gelten dort dieselben Stile wie auf der Rasterkarte: Anker-Kreise gestrichelt, Unschärfe-Region gefüllt mit durchgezogener Umrandung (neuer Polygon-Fill-Layer im Vektor-Renderer), Schätzung und Alternative als Dreiecks-Marker (getönter SDF-Pfeil).
- **Triangulation: gemeldete Positions-Unschärfe fließt ein (precision_bits).** Meshtastic-Positionen tragen eine Genauigkeitsangabe (viele Nodes senden bewusst vergröbert, z. B. 13 Bit ≈ ±2,9 km) — der Client erfasst sie jetzt pro Node und nutzt sie dreifach: (1) Anker mit unscharfer Position bekommen im Kostenmodell eine **Dead-Zone** (innerhalb des Positionsfehlers keine Strafe) und weniger Gewicht, ihr Unschärfe-Band auf der Karte wird entsprechend breiter (Label zeigt „±x km"). (2) Meldet der **Ziel-Node selbst** eine (grobe) Position, geht sie als stark gewichteter **Prior** ein — die Funk-Anker verfeinern dann nur noch innerhalb/nahe der gemeldeten Zelle, die als eigener Kreis erscheint. (3) Die **Selbstkalibrierung** verwendet nur noch Links zwischen präzise positionierten Nodes als Ground Truth (vergröberte Positionen verfälschen die Distanz-Stichproben).
- **Triangulation: getrimmter Median statt „letzter Messwert".** Die Signal-Werte pro Link-Richtung sind jetzt robuste Mediane über die Mess-Historie der letzten 30 Tage (5 %-Percentile oben/unten getrimmt) statt des zufällig zuletzt gemessenen Werts: eigener Direktempfang aus allen 0-Hop-Paketen (`packet_rx`, SNR *und* RSSI), Traceroute-/NeighborInfo-Beweise aus einer neuen Beobachtungs-Historie (`rf_link_obs`, füllt sich ab jetzt mit jeder Messung; bis dahin Fallback auf den letzten Wert). Nebenbei behoben: Lieferten mehrere Quellen (z. B. `rx` und `traceroute`) einen SNR für dieselbe Richtung, war bisher **unbestimmt**, welcher Wert in der Nachbar-Tabelle und Triangulation gewann — jetzt gewinnt deterministisch der neueste.
- **Triangulation: robuste Schätzung — ein Ausreißer-Anker kann nicht mehr dominieren.** Zwei Änderungen am Kostenmodell: (1) Residuen werden durch die **eigene 1-σ-Unschärfe der Distanzschätzung** geteilt (aus der dB-Streuung des Modells) — ein 5-km-Kreis darf kilometerweise danebenliegen, ein 1-km-Kreis nicht; vorher zählte jeder km-Fehler gleich. (2) **Huber-Verlust** statt reinem Quadrat: Jenseits von 1,5 σ steigen die Kosten nur noch linear — ein einzelner grob falscher Anker (Modell-Müll, unbekanntes Relay, falsche Position) zieht die Lösung nicht mehr kilometerweit weg, die konsistente Mehrheit gewinnt (mit Test abgesichert). (3) **Evidenzqualität skaliert die σ-Breite**: direkt gemessener RSSI = scharf (×1,0), SNR aus beiden Richtungen = weicher (×1,3), Einzel-Richtungs-SNR = weich (×1,7), plus Aufschlag (×+0,3) wenn der Noise Floor nur der −105-Default war — eine lügende Einzel-SNR-Distanz kann damit die falsche Seite einer Spiegel-Mehrdeutigkeit nicht mehr „bestätigen". Das Log zeigt die Evidenz pro Kreis (`[rssi]`, `[snr2]`, `[snr1+nf?]`). Außerdem: Läuft die Selbstkalibrierung gegen ihre physikalischen Grenzwerte (z. B. Exponent am Anschlag 1,8 — degenerierter Fit mit absurden Mini-Kreisen), wird das im Modell-Dialog als ⚠ ausgewiesen, die Empfehlung ist dann das Standardmodell **und Enter wählt die Empfehlung** (vorher war Ja/gefittet immer der Default-Knopf).
- **Triangulation: Geländemodell (DEM) fließt ein.** Der Client lädt Terrain-RGB-Höhenkacheln vom eigenen Tile-Server (Mapbox-Encoding, SRTM 90 m, z5–10) über die bestehende Vektor-Kachel-Infrastruktur (Cache in `vectortiles/`, funktioniert offline für einmal geladene Gebiete) und dekodiert sie in ein zusammenhängendes Höhen-Grid. Für jede Kandidatenzelle × Anker wird das Geländeprofil abgetastet (4/3-Erdkrümmung, 60 % Fresnel-Zone bei 868 MHz): Steht ein Höhenzug im Weg, wird der Knife-Edge-Mehrverlust über den Pfadverlust-Exponenten in Signal-Distanz umgerechnet — verdeckte Kandidaten passen dann nicht mehr zur gemessenen Distanz und verlieren. Wichtig: Es zählt nur der **Mehrverlust gegenüber einer flachen Strecke** — die typische Bodennähe-Dämpfung steckt bereits im empirischen Distanzmodell und würde sonst doppelt zählen (Deckel 25 dB; SRTM-90-Analyse rechtfertigt nicht mehr). Antennenhöhen: Standard **2,5 m über Grund** (Nodes hängen typisch 2–3 m hoch), pro Node überschreibbar im Experten-Dialog (neue Spalte). Ohne Höhendaten (offline ohne Cache, außerhalb der Abdeckung > 52° N) läuft alles wie bisher flach.
- **Triangulation (Experte): Sendeleistung & Antennengewinn aller beteiligten Nodes fließen ein.** Zweiter Button neben der Triangulation (gleiches Easteregg): Ein Dialog fragt Sendeleistung (dBm, mit Live-Watt-Anzeige) und Antennengewinn (dBi, Standard 1) **für jeden Node in einem Fenster ab — den Ziel-Node und jeden Nachbarn (Anker)**, denn die analysierten Funkstrecken laufen zwischen beiden Enden. Voreingestellt anhand des Hardware-Modells (RAK4631 22 dBm, RAK WisMesh 27 dBm = 0,5 W → überschreibbar auf 30 dBm = 1 W, Heltec V3 21 dBm, Station 30 dBm, …), immer überschreibbar — im schlechtesten Fall kennt man vom Ziel-Node nur das Gerätemodell, und genau dafür reichen die Presets; Eingaben werden pro Node für die Sitzung gemerkt. Die Werte gehen pro Link als **richtungsbewusstes Link-Budget-Delta** zur Modell-Referenz (22 dBm + 1 dBi je Ende) in die Distanzschätzung ein: Pro Richtung zählen Sendeleistung + Antenne des *sendenden* Endes und der Antennengewinn des *empfangenden* Endes. Mit Referenzwerten ist der Experten-Modus identisch zum normalen. Nebenbei präzisiert: Die SNR→Pseudo-RSSI-Umrechnung nutzt jetzt pro Richtung den Noise Floor des tatsächlichen Empfängers. Außerdem pro Zeile: Antennenhöhe über Grund (Standard 2,5 m, für die Gelände-Analyse) und ein Haken **„Pos. exakt"** — ist die Node-Position exakt bekannt, wird die gemeldete Positions-Unschärfe (precision_bits) ignoriert, und über den **📍-Knopf** lässt sich die exakte Position **per Hand markieren/verifizieren**: Es öffnet sich ein kleines Karten-Popup (gleiche Kachel-Quelle/Cache wie die Rasterkarte) mit orangem Marker an der bisher bekannten Position — ein Klick setzt die Koordinaten, Ziehen/Zoomen bleibt normal nutzbar, Abbrechen/Esc verwirft; gewählte Positionen und Haken werden pro Sitzung gemerkt. Das Fenster ist breiter und hat jetzt Spaltenüberschriften.

### ⛰ Gelände (DEM)
- **3D-Gelände auf der Vektorkarte:** Neuer Haken „⛰ 3D-Gelände" im Layer-Popup der Karte. Der Client hängt die Terrain-RGB-Quelle zur Laufzeit als `raster-dem` in MapLibre ein (`setTerrain` + Hillshade-Layer, Strg+Ziehen zum Neigen) — der Karten-Style selbst bleibt unangetastet, alte Clients sehen weiter 2D. Kacheln laufen über den normalen Interceptor (Cache/Offline/Auth wie jede andere Kachel); außerhalb der DEM-Abdeckung (> 52° N) antwortet der Server mit 204 → flach, kein Fehler-Spam. Einstellung wird gespeichert. Sobald die Karte gedreht oder geneigt ist, erscheint ein **Nordpfeil** (Klick = wieder einnorden; bei Nord-oben blendet er sich aus).
- **Höhenprofil pro Link:** Rechtsklick auf einen Nachbarn im Telemetriefenster oder auf einen Hop im Traceroute-Fenster → „⛰ Höhenprofil des Links". Zeigt das SRTM-Geländeprofil (mit 4/3-Erdkrümmung), die Sichtlinie zwischen den Antennen und die 60-%-Fresnel-Zone bei 868 MHz, dazu das Verdikt: Sichtverbindung frei (mit Reserve in m) oder Gelände im Weg (mit Knife-Edge-Zusatzdämpfung in dB und Position der engsten Stelle). Antennenhöhen aus dem Experten-Dialog, sonst 2,5 m.

### 🐛 Behoben / ✨ Verbessert
- **Traceroute: ehrliche MQTT-Kennzeichnung pro Teilstrecke.** Bisher stempelte das Traceroute-Fenster *jeden* Hop mit dem via-MQTT-Flag des Antwort-Pakets — absurd bei Routen, deren Hinweg nachweislich rein über Funk lief (echte per-Hop-SNRs, aber überall MQTT-Badges). Jetzt gilt: Das Kopfzeilen-Badge „via MQTT" sagt nur noch „die *Antwort* hat uns über MQTT erreicht" (Tooltip erklärt das; den Rückweg bestimmt der antwortende Node über sein eigenes OK-to-MQTT-Bit, das können wir nicht steuern). Pro Hop erscheint das MQTT-Badge nur noch, wenn für die Teilstrecke **keine Funk-Messung** existiert — und das heißt neben dem Sentinel −128 auch **SNR genau 0**: Die Firmware hängt bei MQTT-/API-Empfang ungefiltert `rx_snr = 0` an (TraceRouteModule), eine echte 0,0-dB-Messung ist dagegen extrem selten. Gleiche Logik jetzt auch für die Blitz-Zickzack-Segmente auf Raster- und Vektorkarte.
- **rf_links: MQTT-Brücken flogen als falsche „0-dB-Funklinks" in die Datenbank.** Folgefund derselben Analyse: Die Traceroute-Beweiskette übersprang nur Sentinel-SNRs, nicht die 0-Werte gebrückter Segmente — solche Paare haben sich u. U. nie über Funk gehört, standen aber als RF-Nachbarn mit 0 dB in `rf_links` (und damit in Nachbar-Tabelle, Triangulation und Selbstkalibrierung). Jetzt: 0-SNR-Segmente erzeugen keine Traceroute-Links mehr, SNR 0 wird generell als „keine Messung" gespeichert (Link-Beweis bleibt, Wert wird NULL), und eine idempotente Startup-Bereinigung entfernt bereits vergiftete Altdaten (Traceroute-0-Links gelöscht, übrige 0-Werte genullt).
- **Encoding-Altschäden repariert + Canary-Test:** Ein Commit vom Juni (b2c1ada) hatte `MainWindow.xaml.cs`/`Map.cs` einmal durch einen ANSI-Encoder gespeichert — alle Nicht-cp1252-Zeichen wurden still zu `?`: der ✕-Button der Traceroute-Legende, der 📡-Live-Indikator, 🚨-Notruf-/🔔-Update-Texte, 📍-Wegpunkt-Symbole und →-Pfeile. Alle Glyphen aus der Historie wiederhergestellt (der Legenden-Tooltip ist dabei auch lokalisiert). Damit das nicht zum dritten Mal passiert, wacht jetzt ein **Encoding-Canary-Test** über die Quellen: schlägt an bei Mojibake-Sequenzen (kaputt dekodierte Umlaute/Gedankenstriche), bei Fragezeichen-Resten zerstörter Emojis und wenn definierte Schlüssel-Glyphen aus Dateien verschwinden.
- **Heatmap-Overlay auf der Vektorkarte war manchmal hart abgeschnitten** (senkrechte Kante mitten in der Fläche, Konturen/Labels liefen weiter): MapLibres `updateImage` behält die Texturgröße des ersten Bildes — ändert sich die Pixelgröße des Heatmap-Bilds mit der Node-Bounding-Box, wurde das breitere Bild an der alten Kante geclippt. Der Client schickt jetzt die Bildmaße mit und legt die Image-Source bei Größenwechsel gezielt neu an (unterhalb der Konturlinien). Zweite Ursache: Bei aktivem **3D-Gelände** rendert MapLibre Image-Sources pro Gelände-Kachel (Render-to-Texture) und schneidet sie an Kachelgrenzen hart ab — solange die Heatmap angezeigt wird, wird die 3D-Drapierung daher automatisch ausgesetzt (die Hillshade-Optik bleibt) und danach wieder aktiviert.
- **Telemetriefenster-Schließen minimierte manchmal den ganzen Client:** Win32-Eigenheit — wird das aktive „owned" Fenster zerstört, sucht Windows das nächste zu aktivierende Fenster und schickte dabei gelegentlich das Hauptfenster in die Taskleiste (besonders mit besitzerlosen Geschwister-Fenstern wie dem Dashboard). Das Hauptfenster wird jetzt vor dem Schließen aktiviert.
- **Node-Info: „Zuerst/Zuletzt gesehen".** Das Node-Info-Fenster zeigt jetzt, wann ein Node zum ersten und zum letzten Mal gehört wurde — „Zuerst gesehen" kommt aus der Telemetrie-Datenbank (frühestes je empfangenes Paket) und überlebt damit Client-Neustarts.

---

## [1.6.4.6] - 2026-10-19

### 📡 Funk-Analyse: Nachbarn, Overlays, LocalStats, HF-only-Traceroute
- **Nachbar-Ansicht dynamisch (zeitbasiert):** Das Telemetriefenster wechselt automatisch von der alten „gehörte Nodes"-Liste auf die echten HF-Nachbarn — sofort ab 3 belegten Links, bei 1–2 Links sobald die Link-Sammlung insgesamt eine Woche läuft (abgelegene Nodes haben legitim wenige Nachbarn — das ist dann ein Befund, kein Datenmangel). Nur Nodes ganz ohne Link-Beweise bleiben bei der alten Liste. Der Sammlungs-Start wird in der DB markiert.
- **SNR-Farben zeigten Falsches an (rote Nodes in der Liste):** Drei Lücken behoben — (1) der Farbwert `SnrValue` wurde von *jedem* Paket gesetzt, auch Multi-Hop (= SNR des letzten Relays!) und MQTT; jetzt nur noch bei Direktempfang. (2) Die Avatar-Farbe der Listenansicht prüfte die Hop-Zahl nicht (die Kachel-Ansicht tat es). (3) Der SNR-Restore aus der Datenbank beim Start lud Werte ohne Hop-Filter — genau die vermuteten „Alt-Daten". Multi-Hop-/MQTT-Nodes sind jetzt neutral grau.
- **SNR-/RSSI-Zeitreihen generell nur noch aus Direktempfang** (Hop 0): betrifft Dashboard-Charts, Telemetrie-Plots und Heatmaps — vorher mischten sich Relay-SNRs in die Kurven ferner Nodes.
- **Umwelt-Overlay-Karte kann jetzt Funkqualität:** Die Metrik-Auswahl enthält zusätzlich **SNR (Empfang)**, **RSSI (Empfang)** und **Noise Floor** — als interpolierte Fläche im Wetterdienst-Stil über dem Gebiet, aus den Direktempfangs-Daten bzw. den Noise-Floor-Meldungen der Nodes.
- **LocalStats-Telemetrie wird erfasst** (neuere Firmware): Noise Floor, RX gesamt/fehlerhaft/Duplikate, TX gesamt/verworfen, Relay gesendet/abgebrochen, Nodes online/gesamt. Sichtbar im Telemetriefenster (neuer Abschnitt, erscheint sobald der Node meldet — aktiv abfragbar über „Info anfordern → LocalStats"), als Dashboard-Metriken (Noise Floor, RX fehlerhaft, RX Duplikate, TX Relay u. a.) und als Karten-Overlay (Noise Floor).
- **Kanal-Hash für unbenannte Kanäle korrigiert:** Die Firmware hasht bei Kanälen ohne Namen den Preset-Namen („ShortSlow", „LongFast", „LongMod" …) — der Client hashte den Leerstring. Dadurch war das Hash-Byte für jeden Default-benannten Kanal falsch: Der HF-only-Traceroute wurde vom Empfänger verworfen, und die clientseitige Kanal-Entschlüsselung (ChanDec-Fallback) konnte Pakete solcher Kanäle nie per Hash zuordnen. Traceroute-Fenster außerdem verbreitert (Start-Button/Statuszeile waren abgeschnitten).
- **Automatische Telemetrie-Abfragen (Polling-Plan):** Neuer „📥 Abfragen"-Button im Dashboard. Ausgewählte Nodes werden aktiv nach Werten gefragt, die sie nicht von selbst senden (LocalStats, Umwelt-/Geräte-/Luftqualitäts-/Strom-Metriken). Mesh-schonende Limits fest verdrahtet: max. 4 Nodes, LocalStats höchstens 1×/Stunde, andere Werte höchstens alle 30 min, nie mehr als eine Abfrage pro Minute (Scheduler verteilt automatisch). Läuft app-weit, solange verbunden — auch bei geschlossenem Dashboard; Plan in `telemetry_polling.json`, Zeitstempel überleben Neustarts (kein Abfrage-Burst nach Start).
- **Delta-Raten aus LocalStats-Zählern:** Aus den kumulativen Zählern (RX, TX, fehlerhaft, Duplikate, Relay) werden zwischen den Abfragen automatisch Raten in Pakete/h abgeleitet — Reboot-Resets werden erkannt und übersprungen. Als Dashboard-Metriken (RX-Rate, TX-Rate, RX fehlerhaft/h …) und live im Telemetriefenster (≈-Wert neben den Zählern).
- **Traceroute „Nur HF":** Neuer Haken im Traceroute-Fenster. Die Anfrage wird dann als **vorverschlüsseltes Paket** mit gelöschtem OK-to-MQTT-Bit gesendet — die Firmware erzwingt das Bit nur bei Klartext-Paketen von der App, bei vorverschlüsselten lässt sie die Payload unangetastet. MQTT-Gateways (auf öffentlichen Brokern, auch Meshhessen) leiten das Paket dann nicht ins Internet weiter: Die Route läuft ausschließlich über Funk. Relays können sich weiterhin eintragen (Kanal-Schlüssel). Falls das Paket nicht gebaut werden kann (kein Kanal-Schlüssel o. ä.), fällt der Client automatisch auf den normalen Traceroute zurück.

### 📡 Telemetrie: Nachbarn = echte HF-Nachbarn
- **Die „Nachbarn"-Tabelle im Telemetriefenster zeigt jetzt nur noch direkte HF-Verbindungen** des gewählten Nodes — vorher listete sie schlicht alle *gehörten* Absender (inkl. Multi-Hop und MQTT) und schrieb dabei dem Ursprungs-Node die SNR der *letzten Relay-Teilstrecke* zu.
- **Drei Beweisquellen speisen eine neue Link-Datenbank (`rf_links`):** (1) eigener **Direktempfang** (0 Hops, kein MQTT), (2) **Traceroute-Teilstrecken** — benachbarte Nodes im Pfad haben sich per Definition direkt gehört, inkl. der per-Hop-SNR aus `snr_towards`/`snr_back` (MQTT-Brücken-Segmente ohne Funk-SNR werden verworfen), (3) **NeighborInfo-Pakete** (Portnum 71, wurde bisher gar nicht ausgewertet) — ein Node meldet darin selbst, wen er direkt hört. Die Liste füllt sich dadurch mit der Zeit, auch für entfernte Nodes.
- **Beide Richtungen sichtbar:** „Hört mit (SNR)" (der gewählte Node hört den Partner) und „Wird gehört mit (SNR)" (der Partner hört ihn), dazu Quelle(n) und letzter Nachweis; der Zeitraum-Filter des Fensters gilt mit.
- Die Nachbar-LED der Signal-Analyse und die Mesh-Health-Bewertung bleiben bewusst unverändert (basieren weiter auf den Empfangs-Trends).

### 🔔 Toast-Benachrichtigungen überarbeitet
- **Klick auf einen Toast holt die Anwendung in den Vordergrund** — bisher passierte beim Anklicken schlicht nichts (die Aktivierung war nie verdrahtet).
- **Nachrichten-Fluten werden gebündelt:** Trafen viele Nachrichten auf einmal ein (z. B. nachgeladener Chat-Verlauf), erschien pro Nachricht ein eigener Toast, sekundenweise nacheinander, nicht abbrechbar. Jetzt: Nachrichten innerhalb eines kurzen Sammel-Fensters werden zu **einem** Sammel-Toast zusammengefasst („N neue Nachrichten" mit Absender-Liste), und alle Toasts teilen sich einen Tag — ein neuer **ersetzt** den vorherigen im Info-Center statt sich zu stapeln.
- **Nachgeladene/alte Nachrichten toasten gar nicht mehr:** Nachrichten, die älter als ein paar Minuten sind (Backlog-Replay, Store-and-Forward), erzeugen keine Einzel-Benachrichtigungen.

### ✨ Telemetrie-Dashboard — Charts & Bedienung (Ausbau-Paket)

#### Charts
- **Zoom bleibt beim Auto-Refresh erhalten:** Charts lassen sich per Mausrad/Ziehen zoomen und pannen — bisher sprang die Ansicht bei jedem Refresh-Zyklus auf den Gesamtbereich zurück. Die Nutzer-Ansicht wird jetzt über den Refresh hinweg wiederhergestellt (Reset wie in OxyPlot üblich mit Taste „A").
- **Zeitachsen zeigen Lokalzeit statt UTC** — die Timestamps kamen als UTC aus der DB und wurden unkonvertiert geplottet (1–2 h Versatz). Betrifft Linien-, Flächen-, Scatter- und Candlestick-Charts sowie Stat-Zeitstempel und CSV-Export.
- **Tag/Nacht-Schattierung:** Linien-, Flächen- und Scatter-Charts hinterlegen die Nachtstunden (Sonnenuntergang→-aufgang, eigene Position) dezent — nächtliche SNR-/Temperaturmuster sind sofort erkennbar (bei Zeiträumen bis ~1 Monat).
- **Downsampling:** Linien-/Flächen-Serien nutzen OxyPlots Decimator — „Gesamt"-Charts mit zehntausenden Punkten rendern flüssig.
- **Adaptive Zeitachse:** 1 Tag → `HH:mm`, bis 7 Tage → `dd.MM HH:mm`, darüber → `dd.MM` statt immer demselben gequetschten Format.
- **Gleitender Durchschnitt ist jetzt zeitbasiert** (Fenster = 1/24 des sichtbaren Bereichs, 30 min–24 h) statt „letzte 12 Messpunkte", was je nach Messdichte mal Stunden, mal Tage glättete.
- **Leere Charts** zeigen einen „Keine Daten"-Hinweis statt eines nackten Koordinatensystems.
- **Stat-Widget:** zeigt den Zeitstempel des Werts; Werte älter als 24 h werden ausgegraut — ein toter Node sieht nicht mehr kerngesund aus.

#### Bedienung & Fenster
- **Node-Liste: Kontextmenü-Aktionen (Telemetrie, Node-Info, …) schlagen nicht mehr sporadisch fehl.** Zusätzlich zum Rechtsklick-Selektions-Fix (unten): Die Node-Liste sortiert sich bei eintreffenden Updates laufend neu und konnte die Auswahl **zwischen Menü-Öffnen und Klick** wieder verwerfen; der Menüpunkt tat dann still nichts. Der geklickte Node wird jetzt beim Öffnen als Objektreferenz eingefangen (wie in der Kachel-Ansicht) und übersteht Listen-Neuaufbauten.
- **Schwellwert-Alarme als Windows-Toast:** Über-/unterschreitet der letzte Messwert eines Nodes den Widget-Schwellwert, kommt eine Benachrichtigung (nur bei Zustandswechsel, kein Spam beim Öffnen).
- **Dashboard-Export/-Import als JSON** (Toolbar) — Dashboards lassen sich in der Community teilen; beim Import werden Widget-IDs neu vergeben und Namenskonflikte aufgelöst.
- **Vollbild-Modus** per F11 oder ⛶-Button (Esc beendet) — fürs Mesh-Monitoring am Wandmonitor.
- **Fensterposition, -größe und zuletzt aktives Dashboard werden gemerkt** und beim nächsten Öffnen wiederhergestellt.
- **Widget duplizieren** (Kontextmenü) — erspart beim Aufbau ähnlicher Widgets den Dialog.
- **Widget als PNG speichern / Bild kopieren** (Kontextmenü, 2×-Auflösung) — funktioniert für alle Widget-Typen.
- **CSV-Export in zwei Varianten:** „Excel (Semikolon, Dezimal-Komma)" und „international (Komma, Dezimal-Punkt)" — vorher erzeugte der Export auf deutschen Systemen kaputte Spalten (Dezimal-Komma in Komma-CSV); Felder werden jetzt korrekt ge-quotet.
- **Doppelklick auf den Karten-Header** öffnet den Bearbeiten-Dialog.
- **Theme-Wechsel zur Laufzeit:** Wechselt Windows zwischen Hell/Dunkel, färbt sich das offene Dashboard sofort um (vorher bis zum Neuöffnen im alten Look).

### 🐛 Behoben / ✨ Verbessert — Telemetrie-Dashboard (Komplett-Review)
- **Timer-Leck beim Schließen:** Auto-Refresh- und Uhr-Timer liefen nach dem Schließen des Dashboards für die restliche App-Laufzeit weiter (inkl. DB-Abfragen alle 30 s) und hielten das Fenster im Speicher — jedes Öffnen/Schließen stapelte einen weiteren Satz. Beim Schließen werden jetzt alle Timer gestoppt.
- **Timer-Leck beim Auto-Refresh:** Der In-Place-Refresh erzeugte für Uhr-Widgets bei jedem Zyklus einen neuen Sekunden-Timer, ohne den alten zu stoppen (~120 verwaiste Timer/Stunde). Der alte Timer wird jetzt vor dem Ersetzen gestoppt.
- **UI blockiert nicht mehr beim Laden:** Alle Widget-Datenabfragen (SQLite) laufen jetzt in einem Hintergrund-Prefetch; der UI-Aufbau bedient sich aus dem Cache. Vorher fror die Oberfläche beim Öffnen und bei jedem Auto-Refresh spürbar ein, sobald DB und Widget-Anzahl wuchsen. Überholende Refreshes werden über einen Generationszähler verworfen.
- **„Gesamt" bedeutet jetzt überall dasselbe:** Gauge/Stat/Ranking/MultiStat interpretierten Zeitraum 0 still als 7 Tage, der CSV-Export als 30 Tage — jetzt heißt „Gesamt" konsistent „alle Daten" (Heatmap/Stateline als Raster-Widgets: 30/14 Tage, Mesh-Health: 7-Tage-Analysefenster, jeweils dokumentiert).
- **Y-Achsen schneiden keine Ausreißer mehr ab:** Liegen Messwerte oder die Schwellwert-Linie außerhalb des festen Achsenbereichs (z. B. Temperatur über 60 °C), wird die Achse automatisch aufgeweitet statt die Daten unsichtbar abzuschneiden.
- **Heatmap: „keine Daten" ≠ „Minimum":** Leere Zellen wurden bisher auf den Minimalwert gemappt und sahen aus wie echte Messwerte — sie erscheinen jetzt in neutralem Grau außerhalb der Farbskala.
- **Auto-Refresh-Intervall wird gespeichert** (dashboards.json) statt bei jedem Öffnen auf 30 s zurückzuspringen.
- **MultiStat:** doppelte DB-Abfrage pro Node entfernt.
- **CSV-Export:** Widget-Titel mit Sonderzeichen (`:`, `/` …) ließen den Datei-Dialog abstürzen — Dateiname wird jetzt bereinigt.
- **i18n nachgezogen:** Mesh-Health-Detailzeile („Ø Pfad/Routen/Empfang/Kanal"), „Export fehlgeschlagen" und die Einheit „Pakete/h" waren hartkodiert deutsch; das Uhr-Datum folgt jetzt der Systemsprache.
- **Kosmetik:** Der Refresh-Punkt leuchtet, während tatsächlich geladen wird (vorher davor); Charts mit nur einer Serie zeigen keine überflüssige Legende mehr über den Daten.

### 🐛 Behoben / ✨ Verbessert
- **Node-Liste: Rechtsklick-Menü zielt jetzt zuverlässig auf die geklickte Zeile.** WPF-ListViews selektieren beim Rechtsklick nicht — „Node Info" & Co. arbeiteten daher mit einer veralteten oder fehlenden Auswahl und öffneten manchmal gar nichts (oder den falschen Node). Die rechtsgeklickte Zeile wird jetzt beim Öffnen des Menüs selektiert (gleicher Fix wie im Nachrichten-Chat). Alle übrigen Kontextmenüs wurden auditiert: Dasselbe Problem steckte auch in der **Kanal-Liste**, wo „PSK kopieren" still den PSK eines anderen (zuvor selektierten) Kanals kopieren konnte — ebenfalls behoben. Kachel-Ansicht, DM-Sidebar, Karte, Nachrichten-Chat und DM-Fenster waren bereits korrekt.
- **Dashboard: Toolbar-Texte im Dark-Mode lesbar (Issue #47).** Die Buttons „Neu/Umbenennen/Löschen/Aktualisieren" und die Stift-Icons nutzten eigene Templates ohne `Foreground` und fielen damit auf das WPF-Standard-Schwarz zurück — im Dark-Mode unlesbar. Die Styles beziehen Vorder- und Rahmenfarbe jetzt aus theme-abhängigen Ressourcen, die das Fenster beim Start passend zu Hell/Dunkel setzt.
- **Node-Info-Fenster komplett überarbeitet (Issue #46).** Neues Layout mit Avatar in Node-Farbe, Rollen-Badge und Info-Karten (Gerät / Status / Position) statt der alten Label-Tabelle. Zeigt jetzt auch **Rolle**, **Akku** (inkl. 🔌 bei externer Versorgung), **Signal** (SNR/RSSI bzw. Hops/MQTT). Alle Beschriftungen sind lokalisiert (de/en) und theme-fest — vorher waren sie hartkodiert englisch.
- **Info-Tab zeigt die volle Versionsnummer** (z. B. v1.6.4.6) — Titelzeile und Statusbar behalten die Kurzversion (v1.6.4).
- **Node-Rolle wurde intern nie als Infrastruktur erkannt:** Die Rolle wird als C#-Enum-Name gespeichert („RouterLate"), die Prüfungen verglichen aber mit „ROUTER_LATE" — `IsInfrastructure` und die hübschen Rollen-Namen griffen daher für die gespeicherte Schreibweise nicht. Beide Schreibweisen werden jetzt normalisiert (mit Unit-Tests abgesichert). Die Rolle `CLIENT_BASE` wird als „Client Base" angezeigt.

---

## [1.6.4.5] - 2026-10-03

### 🐛 Behoben / ✨ Verbessert
- **Remote Admin: Ablehnungen (NAK) werden jetzt gemeldet statt still in den Timeout zu laufen.** Lehnte der Ziel-Node oder die Route eine Admin-Anfrage ab (z. B. `ADMIN_PUBLIC_KEY_UNAUTHORIZED` = unser Key ist drüben nicht als Admin-Key eingetragen, `PKI_FAILED` = Schlüsselproblem am lokalen Node, `MAX_RETRANSMIT` = Paket kam über Funk nicht durch), wurde der Routing-NAK bisher nur ins Log geschrieben — das Fenster zeigte nach 30 s kommentarlos „Timeout". Jetzt bricht die Anfrage sofort ab und das Fenster nennt den konkreten Fehlergrund samt Hinweis, was zu prüfen ist.
- **Remote Admin: Pakete werden explizit als PKI markiert (Android-Parität).** Wenn der Public Key des Ziel-Nodes bekannt ist, wird `pki_encrypted` + Key gesetzt — wie in der Android-App. Vorteil: Kann die Firmware nicht per PKI verschlüsseln (Key fehlt in der NodeDB des lokalen Nodes oder stimmt nicht überein), gibt sie sofort einen sichtbaren NAK zurück, statt das Paket still kanalverschlüsselt zu senden, das der Ziel-Node dann kommentarlos verwirft.
- **Remote Admin: funktionierte nur zu direkt erreichbaren Nodes (hop_limit=0).** Die Remote-Admin-Pakete (Requests **und** Writes) wurden ohne `hop_limit` und ohne `want_ack` gesendet. Die Firmware füllt das Standard-Hop-Limit bei Paketen von der App aber **nur** auf, wenn `want_ack` gesetzt ist (`Router.cpp`, `sendLocal`) — die Pakete gingen also mit **0 Hops** auf die Luft und wurden nie weitergeleitet. Folge: Remote Admin klappte nur bei Nodes in direkter Funkreichweite, über Multi-Hop- oder MQTT-Strecken lief jede Anfrage in den Timeout (die Android-App setzt `hop_limit`/`want_ack` explizit und war deshalb nicht betroffen). Der Client sendet Admin-Pakete jetzt wie alle anderen Remote-Pakete mit `hop_limit=7`, `want_ack=true` und Priorität *Reliable* (inkl. Firmware-Retransmits auf verlustreichen Strecken).

---

## [1.6.4.3] - 2026-09-18

### 🐛 Behoben / ✨ Verbessert
- **Mesh-Hessen-Button: reboot-sicher, gestaged, mit Rücklesung + automatischem Nachziehen.** Der Button schreibt das Profil jetzt in einer **einzigen Edit-Transaktion** (`BeginEditSettings`/`CommitEditSettings`), sodass das Gerät nur **einmal am Ende** neu startet — vorher rebootete es schon nach dem Modem-Preset/Region-Wechsel, wodurch der anschließende Kanal-Write verloren ging. Reihenfolge: **1.** Modem-Preset ShortSlow + Region EU868, **2.** Kanal „Mesh Hessen" (Uplink+Downlink), **3.** MQTT + Hop-Limit 7. Die LoRa-Config wird dabei **zweimal** geschrieben (vor und nach dem Kanal): Der erste Write löst die Firmware-Coercion aus (EU868 mit Duty-Cycle → `ignore_mqtt` wird zwangsweise `true`), der zweite Write lässt die Region unverändert → keine Coercion → `ok_to_mqtt=1` / `ignore_mqtt=0` bleiben stehen (Fund aus `ignore-mqtt-eu868-coercion.md`, jetzt auch im Full-Client). **Vorher wurden `ok_to_mqtt`/`ignore_mqtt` gar nicht gesetzt.** Nach dem Commit wartet der Client reboot-sicher auf die automatische Neuverbindung und **liest alle Werte zurück** (Region/Preset/Hop/MQTT/Kanal). Fehlt danach noch etwas, wird es in einem **zweiten Durchlauf automatisch nachgezogen**; das Endergebnis wird mit ✓/✗ angezeigt. Der Button ist außerdem nutzbar, solange das Profil noch nicht vollständig gesetzt ist (z. B. zum Nachbessern der MQTT-Werte).

---

## [1.6.4.2] - 2026-09-17

### 🐛 Behoben
- **Virtueller Node: Verbindung mit der Meshtastic-Android-App stabilisiert.** Die App nutzt einen **zweistufigen** `want_config`-Handshake mit zwei festen Spezial-Nonces: `69420` = „nur Config" (my_info, Metadata, Config, ModuleConfig, Kanäle) und `69421` = „nur Nodes" (ausschließlich NodeInfos). Der vNode hat bisher **beide** Anfragen mit dem vollständigen Dump inkl. `my_info` beantwortet. Dadurch setzte Androids `handleMyInfo` in Stufe 2 den Handshake-Zustand zurück, das `config_complete` von Stufe 2 wurde verworfen, die App wurde nie „verbunden" und lief in eine Reconnect-Schleife (2 Replays pro Versuch, 4 Versuche, dann Abbruch). Der vNode **verzweigt jetzt nach Nonce**: auf `69420` nur die Config (ohne Nodes), auf `69421` nur die Nodes (ohne my_info/Config/Kanäle); jede andere Nonce erhält weiterhin den vollständigen Einstufen-Dump. Zusätzlich loggt der vNode jetzt Nonce und Stufe pro Replay.

---

## [1.6.4] - 2026-09-10

### ✨ Hinzugefügt

#### 💬 Nachrichten-Übersicht mit Seitenleiste (WhatsApp-Stil)
- Neue **Seitenleiste** im Nachrichten-Tab: links die Auswahl (Kanäle **und** Direktnachrichten), rechts der Chat. Das bewährte **Kontextmenü** und die farbigen Bubbles bleiben unverändert — die **Node-Farbe** wird weiterhin je Bubble berücksichtigt.
- **Ungelesen-Badge** (grüne Blase mit Zähler) an Kanälen und DMs, die nicht gerade geöffnet sind.

#### ✅ Zustellstatus & erneutes Senden
- Gesendete Nachrichten zeigen jetzt **Statushaken**: … (wird gesendet) → ✓ (gesendet) → ✓✓ (zugestellt, grün) bzw. ⚠ (fehlgeschlagen, rot). Basiert auf `want_ack` und der Routing-Bestätigung der Firmware (Android-Parität).
- **Erneut-senden-Button** (↻) an fehlgeschlagenen Nachrichten.

#### 🔔 Direktnachrichten wahlweise inline oder im Fenster
- In den Einstellungen umschaltbar: DMs **wie bei WhatsApp direkt im Client** (inline in der Übersicht) **oder** im separaten Fenster (Standard bleibt Fenster).

#### 🔔 Toast-Benachrichtigungen
- Optionale **Windows-Toast-Benachrichtigungen** bei neuen Nachrichten (in den Einstellungen aktivierbar), nur wenn das Fenster nicht im Vordergrund ist.

#### 🚀 Verbindung
- **BLE-Durchsatz optimiert**: bevorzugte Verbindungsparameter (`ThroughputOptimized`) werden angefordert — spürbar schnellerer Datenaustausch über Bluetooth.
- **BLE-Reconnect** stabilisiert: GATT-Session/-Service und Verbindungsparameter werden beim Trennen sauber freigegeben, sodass ein erneutes Verbinden zuverlässig funktioniert.

> ℹ️ Diese Version hebt das Windows-SDK-Ziel auf `10.0.22621` an (für die BLE-Durchsatz-API). Mindest-Windows-Version bleibt unverändert.

### 🐛 Behoben
- **Toast-Spam bei verschlüsselten Nachrichten**: Für unentschlüsselbare Nachrichten (Platzhalter „Verschlüsselte Nachricht – PSK erforderlich") wird **kein** Toast mehr angezeigt.
- **„DM senden" springt jetzt in den Chat**: Der „DM senden"-Button an der Node-Liste respektiert nun den Inline/Fenster-Schalter — im Inline-Modus wird direkt in den Nachrichten-Tab gesprungen statt zusätzlich das DM-Fenster zu öffnen; im Fenster-Modus wird der passende Chat direkt geöffnet und aktiviert.
- **„Info anfordern" im Chat**: Das Nachrichten-Kontextmenü (Rechtsklick auf eine Nachricht) hat jetzt das vollständige **„Info anfordern"**-Untermenü (Nutzer-Info, Position, Geräte-/Umwelt-/Luftqualitäts-/Power-Metriken, LocalStats, HostMetrics, PaxCounter) — zielt auf den Absender. Funktioniert auch bei **noch unbekannten Nodes** (nur die Node-ID ist nötig — genau so lernt man einen unbekannten Node kennen). Zusätzlich hat die **Chatliste selbst** (Direktnachrichten-Einträge) jetzt ein Rechtsklick-Menü mit „Node-Info", „Auf Karte zeigen" und „Info anfordern".
- **Kanalauswahl-Dropdown neben dem Eingabefeld entfernt**: Der Sende-Kanal folgt jetzt der Auswahl in der Seitenleiste — das separate Dropdown war doppelt und ist weg. Mehr Platz fürs Eingabefeld.
- **Chat startet unten (neueste Nachricht) statt oben**: Beim Start bzw. Kanal-/DM-Wechsel wird jetzt zuverlässig ans Ende gescrollt. Zuvor landete man im Back-Scroll ganz oben, weil das Nachladen älterer Nachrichten schon beim ersten Layout-Durchlauf (Scroll-Position 0) auslöste; das ist jetzt bis nach dem ersten Scroll-to-Bottom gesperrt.
- **Chatliste und angezeigte Nachrichten stimmen beim Start überein**: Beim Start war in der Seitenleiste zwar ein Kanal (z. B. „short slow") ausgewählt, angezeigt wurden aber die Nachrichten eines anderen Kanals — erst ein erneuter Klick schaltete um. Ursache: der versteckte alte Kanal-Filter (ComboBox) überschrieb beim Befüllen die Auswahl der Seitenleiste mit „Alle Kanäle". Die Seitenleiste ist jetzt alleinige Filterquelle; der versteckte ComboBox kann sie nicht mehr überschreiben.
- **Serielle Verbindung hängt nicht mehr beim Trennen**: Verband man sich versehentlich mit einem COM-Port, der kein Meshtastic-Node ist, und trennte sofort, konnte der Client einfrieren. Ursache: unendlicher Write-Timeout ließ Schreibvorgänge auf dem toten Port ewig blockieren, wodurch `SerialPort.Close()` beim Trennen deadlockte. Jetzt: finiter Write-Timeout (2 s), das Schließen läuft zeitlich begrenzt auf einem eigenen Thread, der Trenn-Vorgang ist reentranz-sicher, die Config-Wartephase bricht beim Trennen sofort ab, und die Oberfläche gibt nach spätestens 8 s garantiert wieder frei.

---

## [1.6.3] - 2026-08-31

### ✨ Hinzugefügt

#### 🌡️ Umweltdaten auf der Karte
- Neues, in den Einstellungen aktivierbares Feature: Nodes, die Umwelt-Telemetrie liefern, zeigen ihre Messwerte direkt auf der Karte. Funktioniert für **Raster- und Vektor-Karte**.
- **Messwert-Boxen** unter dem jeweiligen Node-Marker (leicht gelbe Box mit themenabhängigem Rand – weiß bei Nacht, schwarz bei Tag) mit allen gemeldeten Werten plus Datum/Uhrzeit der Messung.
- **Heatmap / interpolierte Wertefläche** (Vektor **und** Raster-Karte) für die gewählte Metrik — im **Wetterdienst-Stil**: die Farbe entspricht dem **tatsächlichen Messwert** auf einer kalibrierten, saturierten Skala (nicht der Punktdichte), mit **Legende** am Kartenrand. Zwischen den Sensoren wird per IDW (inverse Distanzgewichtung, ~30 km Reichweite) interpoliert; jenseits der Reichweite bleibt die Fläche transparent. Weiche, ineinander verlaufende Kanten (bilinear hochgerechnetes Bild) plus **Isobaren** an den Bandgrenzen und einer **Außenumrandung** des Gebiets. Ältere Messwerte zählen weniger (exponentieller Zeit-Abfall), veraltete Sensoren verlieren an Gewicht. Funktioniert für **alle Metriken** (Temperatur, IAQ, Feuchte, …). Die Karte bleibt darunter sichtbar.
- **Voller Sensorsatz**: Temperatur, Feuchte, Luftdruck, IAQ, Gas-Widerstand, Beleuchtung/Weißlicht/UV, Wind (Geschw./Richtung/Böe), Regen (1 h/24 h), Bodenfeuchte/-temperatur, Strahlung, Distanz, Gewicht. Die Telemetrie-DB wird dafür automatisch migriert (bisher wurden nur Temperatur/Feuchte/Luftdruck/IAQ gespeichert).
- **Einzelne Nodes abwählbar** (falls einer Unsinn misst): über den 🌡️-Button an der Karte, wirkt auf Boxen **und** Heatmap.
- Steuerung komplett über den neuen 🌡️-Button (Box-Modus, Heatmap an/aus, Metrik-Auswahl, Node-Liste); Einstellungen bleiben erhalten.
- **Box-Modus konfigurierbar**: Aus / Immer sichtbar / Beim Überfahren (Hover). Nodes, die Umweltdaten liefern, sind am **grünen Marker-Ring** erkennbar.
- **Abgestufte Legende** (z. B. 5-°C-Schritte bei Temperatur) mit diskreten Farbbändern statt weichem Verlauf — die Band-Grenzen sind als sichtbare Kontur in der Fläche erkennbar.
- **Z-Reihenfolge** korrigiert: eigener Standort liegt über den Node-Markern, Messwert-Boxen über den Markern.

---

## [1.6.2.5] - 2026-08-30

### 🐛 Behoben

#### 🗺️ Tile-Download ignorierte den Karten-Modus (nutzte immer die Tile-Server-URL)
- Beim Offline-Laden von Kacheln wurde **immer** die im Feld „Tile-Server URL" stehende Adresse verwendet — unabhängig vom gewählten Karten-Modus und der Quell-Auswahl (osm/topo/dark). In Meshhessen-/Offline-Modus lud der Download so von der Custom-URL statt vom quellenrichtigen offiziellen Server.
- Jetzt gilt: Die Custom-URL ist **nur** im Modus „Eigener Tile-Server" (`online-custom`) aktiv — dort weiterhin auch der ungespeicherte Wert aus dem Textfeld, damit man ohne Speichern laden kann. In allen anderen Modi nutzt der Download den zum Quell-Dropdown passenden Server (`online-own`/offline → offizielle Meshhessen-Server, `online-osm` → public OSM, für Bulk ohnehin gesperrt). Damit sind Download und Kartenabfrage konsistent.

---

## [1.6.2.4] - 2026-08-22

### 🐛 Behoben

#### 🔢 Kanal-Anzeige: Backlog zeigte „Kanal N" statt Kanalname
- Nachrichten aus dem Backlog (DB) zeigten teils „Kanal 0"/„Kanal 1" statt „Mesh Hessen" o.ä., während Live-Nachrichten den Namen zeigten. Ursache: der Backlog nutzt den **gespeicherten** Kanalnamen — der stand als „Kanal N" fest, wenn die Nachricht empfangen/gespeichert wurde, **bevor** die Kanäle vom Gerät kamen. Jetzt wird `ChannelName` einheitlich aus dem **aktuellen Kanal-Index** aufgelöst (observable) und beim Eintreffen von Kanälen sowie nach dem Backlog-Laden neu berechnet.

#### ↩️ Reply wechselt jetzt auf den Kanal der Nachricht
- „Antworten" auf eine Kanalnachricht schaltete den aktiven Kanal nicht mehr um — die Antwort ging auf dem gerade gewählten Kanal raus. Jetzt wird beim Reply der aktive Kanal auf den umgestellt, auf dem die Nachricht empfangen wurde (Live **und** Backlog, da Live-Nachrichten jetzt auch den `ChannelIndex` tragen).

#### 🖱️ Debug-Log Auto-Scroll sprang nach oben
- Bei aktivem Auto-Scroll sprang das Debug-Log nach oben statt dem Ende zu folgen: Ab 10000 Zeilen wurde `DebugLogTextBox.Text` neu gesetzt (Trim), was die Scroll-Position auf den Anfang zurücksetzt — und das passierte **nach** `ScrollToEnd()`. Bei viel Traffic (ständiges Trimmen) wurde die Ansicht so bei jeder Zeile nach oben gerissen. Jetzt wird erst getrimmt, dann als letzte Aktion ans Ende gescrollt.

---

## [1.6.2.3] - 2026-08-16

### ✨ Hinzugefügt / 🔧 Geändert

#### 🗄️ NodeDB-Reset: Abfrage-Dialog mit Optionen
- Der Button „NodeDB zurücksetzen" (Geräte-Einstellungen **und** Remote-Admin) öffnet jetzt einen Dialog mit zwei Häkchen statt einer simplen Ja/Nein-Abfrage:
  - **Favoriten ebenfalls löschen** — steuert das `nodedb_reset`-Bool: Standard behält Favoriten (`true`), angehakt löscht sie (`false`). Firmware-Abgleich ergab: der Bool-Wert ist genau `keepFavorites` in `resetNodes()`. Hinweis im Dialog: Router/Client-Base behalten Favoriten firmwareseitig immer.
  - **Interne Node-DB dieses Clients ebenfalls zurücksetzen** — leert zusätzlich die lokale Node-Liste (In-Memory) + Karten-Pins; Nachrichten-/Telemetrie-History bleibt.
- **Korrektur der Beschreibungen:** Texte sagten „alle bekannten Nodes werden vergessen", obwohl Favoriten erhalten blieben — jetzt korrekt formuliert. Der Geräte-Reset löst wie zuvor einen **Reboot** aus (kein Shutdown).
- Der hartcodierte Dialogtext wurde durch i18n-Strings (DE/EN) ersetzt.

### 🐛 Behoben

#### 🗺️ „Auf Karte zeigen" zentrierte die Vector-Map nicht
- Bei aktiver **Vector-Map** (MapLibre/WebView2) öffnete „Auf Karte zeigen" zwar die Karte, sprang aber **nicht** auf die Node-Position — die Zentrierung lief nur über die Mapsui-**Rastermap**. Jetzt zentriert ein gemeinsamer Helfer (`CenterMapOnNode`) **beide** Karten (Raster via `CenterOnAndZoomTo`, Vector via `setCenter`). Betrifft alle drei Einstiege (Node-Kontextmenü, Nachrichten-Kontextmenü, Alert-Button). Öffnet der Klick die Vector-Map erstmalig, wird das Ziel gepuffert und nach dem Laden angewandt.

#### 🔔 Alert Bell: ASCII-BEL (0x07) wird wieder gesendet
- Der Alert-Bell-Button hat den **Hardware-Alert nie ausgelöst**: gesendet wurde nur das 🔔-Emoji, die Firmware triggert aber ausschließlich über das **ASCII-Steuerzeichen `0x07`** (`ExternalNotificationModule`: `ASCII_BELL = 0x07`, scannt den Payload). Zusätzlich war im Kanal-Fenster das Emoji durch eine Nicht-UTF-8-Speicherung zu `??` zerstört.
- Jetzt senden Kanal **und** DM `0x07` + `🔔` (zentral in `EmojiPalette.AlertPrefix`, codepunkt-/char-basiert → korruptionssicher). Empfangserkennung und Anzeige-Stripping nutzen dieselben Konstanten. Abgesichert durch 4 neue Tests.
- Zusätzlich: Der Kanal-Alert-Bell tauchte im eigenen Chat gar nicht auf — er hat die gesendete Nachricht (anders als der normale Sendepfad) nie lokal angezeigt. Jetzt erscheint sie als eigene Nachricht mit Glocken-Markierung (0x07 für die Anzeige entfernt, 🔔 bleibt).
- Der sofortige client-seitige PKI-Entschlüsselungsversuch war an `packet.PkiEncrypted` gekoppelt. Die Firmware setzt dieses Flag aber auf `false`, sobald der **eigene** Node nicht entschlüsseln konnte (Router.cpp:814) — z.B. nach einem **NodeDB-Reset**, wenn dessen nodedb den Sender-Key nicht mehr hat. Dadurch wurden PKI-DMs gepuffert und nicht entschlüsselt, **obwohl der Client den Key besitzt**.
- Jetzt versucht der Client PKI-Entschlüsselung für **jede DM an uns**, sobald Private- und Sender-Key vorliegen — unabhängig vom Flag (sicher, da AES-CCM tag-verifiziert ist). Telemetrie/DMs von Nodes, deren Key wir kennen (der Node aber nach Reset nicht), gehen so sofort auf statt im Puffer zu landen.

#### 📨 Request-Antworten werden nach Portnum verarbeitet (nicht mehr als „verschlüsselte DM")
- Antworten auf `want_response`-Anfragen (UserInfo/Position/Telemetrie/PaxCounter) kommen teils verschlüsselt zurück: **Telemetrie/Pax** PKI-verschlüsselt (der Node hat unseren Key aus der Anfrage, uns fehlt seiner → Henne-Ei), **NodeInfo/Position** kanal-verschlüsselt (Firmware schließt diese Portnums von PKI aus, Router.cpp:1053). Konnte unser Node sie nicht entschlüsseln, landeten sie pauschal als „[Encrypted message]" im Chat und wurden beim Entschlüsseln nur akzeptiert, wenn es Text war.
- Jetzt: ein gepuffertes Paket wird nach Entschlüsselung **nach Portnum geroutet** (`DispatchLateDecrypted` → `RouteDecodedData`) — NodeInfo/Position/Telemetrie/… gehen in die normale Verarbeitung (Node/Key/Telemetrie werden übernommen), nur echter Text (Portnum 1) erscheint als DM.
- **Zusätzlich:** Kommt eine verschlüsselte Antwort kurz nach einer **expliziten** Info-Anfrage an denselben Node (≤30 s), wird sie als Request-Antwort erkannt, gepuffert und **nicht** mehr als Chat-Platzhalter angezeigt (und löst keine weitere NodeInfo-Anfrage aus). Hinweis: `pki=False` im Log ist irreführend — die Firmware setzt das Flag zurück, sobald der eigene Node nicht entschlüsseln konnte (Router.cpp:814).

#### 📏 Node-Namen-Spalte folgt jetzt der Spaltenbreite
- Die Namensspalte in der Node-Tabelle war hart auf 155 px gedeckelt (`MaxWidth`) und saß in einem `StackPanel` — beim Verbreitern der Spalte wurde der Name trotzdem abgeschnitten. Das Cell-Template nutzt jetzt ein `Grid` (Auto + `*`) ohne `MaxWidth`, und die Zeilen strecken sich auf die Spaltenbreite (`HorizontalContentAlignment=Stretch`). Der Name folgt jetzt der Spaltenbreite (Ellipsis) und zeigt per Tooltip den vollen Namen.

---

## [1.6.2.1] - 2026-08-13

### ✨ Hinzugefügt

#### 🌈 Bunte Emoji in Node-Namen und Chat
- Emoji in Node-Namen werden jetzt **farbig** dargestellt — in der Node-Kachelansicht, der Node-Tabelle, der Kanal-Tabelle sowie als Absendername im Kanal-Chat und in DM-Blasen (via `Emoji.Wpf.TextBlock` statt einfachem `TextBlock`).

### 🐛 Behoben

#### 😀 Emoji-Picker zeigte „??" statt Emojis
- Beim Rechtsklick → Reagieren erschienen im Emoji-Picker nur noch „??"-Kästchen. Ursache war eine Nicht-UTF-8-Speicherung, die die Emoji-Literale im Quelltext zerstörte. Die Emoji-Liste liegt jetzt zentral in `Helpers/EmojiPalette.cs` und wird aus **Unicode-Codepoints** aufgebaut (reiner ASCII-Quelltext) — sie kann so nicht mehr kaputtgehen. Genutzt vom Picker im Kanal-Chat **und** im DM-Fenster.

---

## [1.6.2] - 2026-08-11

### 🐛 Behoben

#### 🪪 DM-Absendername übersteht Neustart
- Wurde ein DM-Absender nach Empfang auf den echten Node-Namen aufgelöst, stand nach einem Neustart wieder nur die Node-ID da: Die Auflösung landete nur im Speicher, nicht in der DB. Beim Laden der DM-History wird der Absender jetzt aus der **aktuellen Node-Liste** aufgelöst (der DB-Name ist nur Fallback) — Absender **und** Tab-Name stimmen sofort.

#### 🖱️ DM-Fenster: Scroll-Position
- Beim **Tab-Wechsel** springt die Nachrichtenliste jetzt ans **Ende** (neueste Nachricht) statt oben zu bleiben.
- Auto-Scroll folgt nur noch, wenn die **neueste** Nachricht dazukommt — das Einfügen älterer Nachrichten (History/Sortierung) reißt die Ansicht nicht mehr nach oben.

#### 📡 MQTT-Nachrichten client-seitig per Kanal-PSK entschlüsseln
- **Über MQTT relayte Pakete** (Kanal-Chat **und** schlüssellose DMs) reicht das Gerät **noch verschlüsselt** an den Client weiter — es entschlüsselt nur seinen eigenen Funkverkehr. Der Client entschlüsselt sie jetzt **selbst per Kanal-PSK** (AES-CTR), wenn er einen Kanal mit passendem Hash hat. Zuvor blieben diese Nachrichten als „[Encrypted message]" stehen, obwohl der Kanalschlüssel vorlag.
- Kanal-Hash + PSK-Expansion 1:1 aus der Firmware nachgebaut (`Channels::generateHash`/`getKey`); greift live (exakter Hash-Match) wie beim 🔑-Retry gepufferter/aus der DB restaurierter DMs (dort per Brute-Force über alle Kanäle mit Parse-Validierung, da DMs den Kanal bisher als 0 speicherten). DMs persistieren ab jetzt den echten Kanal-Hash.
- Abgesichert durch 2 neue Tests (AES-CTR-Roundtrip mit passendem Kanal; bleibt verschlüsselt bei unbekanntem Kanal).

#### 🔐 PKC-Entschlüsselung korrekt implementiert (AES-CCM statt CTR)
- **Wurzelursache gefunden:** Unser `PkiDecryptionService` nutzte **AES-CTR** mit fester Null-Nonce und behandelte das ganze Paket als Ciphertext. Meshtastics echte Public-Key-Crypto ist aber **AES-CCM** (L=2, 8-Byte-Auth-Tag, kein AAD) mit einem **übertragenen 4-Byte-`extraNonce`** am Paketende. Damit konnte client-seitige PKI-Entschlüsselung **reale Firmware-Pakete nie** entschlüsseln (Ergebnis war Müll → „parse failed").
- Jetzt exakt nach Firmware (`CryptoEngine::decryptCurve25519` + `aes-ccm`) umgesetzt: `key = SHA256(X25519(privat, öffentlich))`, Blob = `[ciphertext][tag 8B][extraNonce 4B]`, 13-Byte-CCM-Nonce = `[packetId low32][extraNonce][fromNode]`. Ein Treffer ist **tag-verifiziert** — kein Müll/Fehlparsen mehr, nur garantiert korrekter Klartext.
- Betrifft die nachträgliche DM-Entschlüsselung (auch MQTT-relayte PKI-DMs).

#### 🔓 Verschlüsselte MQTT-Direktnachrichten erkennen
- Eine **über MQTT relayte** verschlüsselte DM an uns trägt oft **kein** `pki_encrypted`-Flag — dadurch griff die nachträgliche Entschlüsselung nicht. Jetzt wird **jede verschlüsselte DM an den eigenen Node** als PKI-Kandidat behandelt (Ciphertext puffern + NodeInfo anfordern); Nicht-PKI-Ciphertext scheitert bei der Tag-Prüfung → sicher. Broadcasts bleiben ausgeschlossen. Plus Diagnose-Zeile beim Empfang.

### ✨ Hinzugefügt

#### 🏷️ „Meshtastic abcd" statt „Unknown"
- Ein noch unbekannter Absender heißt im Chat jetzt **„Meshtastic abcd"** (abcd = letzte 4 Hex-Stellen der Node-ID) statt „Unknown"/„!hex" — wie in den Meshtastic-Apps. Gilt für Kanal-Chat, DM-Blasen, DM-Tabtitel und Reaction-Tooltips; sobald die echte NodeInfo eintrifft, wird der Platzhalter durch den echten Namen ersetzt.

#### 🪪 Unbekannte Node in Chat → NodeInfo still anfordern
- Erscheint ein Absender im Chat als „Unknown", fordert der Client dessen NodeInfo jetzt **automatisch und still** an (löst Name auf und – bei PKI – den öffentlichen Schlüssel). DM an uns: sofort. Channel/Broadcast: mit globalem Burst-Schutz (min. 8 s Abstand) plus Rate-Limit pro Node, damit ein voller Channel das Mesh nicht flutet.
- **Nachträgliche Namensauflösung:** Sobald die NodeInfo eintrifft, werden bereits angezeigte „Unknown"-Nachrichten (Kanal **und** DM) **in place** auf den echten Absendernamen aktualisiert – inkl. Kurzname/Farbe und DM-Titel.
- **Auf dem richtigen Kanal (gültiger Index, kein Hash):** Die NodeInfo-Anfrage geht auf dem Kanal raus, auf dem wir den Node zuletzt **entschlüsselt** gehört haben (Index 0–7). Ein nicht entschlüsselbares Paket trägt nur den Kanal-**Hash** (z. B. 117) — den als Index zu senden ließ das eigene Gerät mit `NAK NoChannel` ablehnen. Jetzt wird ein Hash (>7) durch den letzten gültigen Kanal-Index des Nodes ersetzt (sonst Primär 0). So erreicht die Anfrage auch nur über **MQTT** gehörte Nodes.
- **Eigener Public Key wird mitgesendet:** Die Anfrage enthält unsere NodeInfo inkl. Public Key (aus SecurityConfig, sonst aus dem Private Key abgeleitet), damit der Zielnode uns direkt PKI-verschlüsselte DMs schicken kann.
- **Nachvollziehbarkeit:** NodeInfo-Anfragen werden geloggt (`[NodeInfoReq] sent → !… (ch=…, reason: …)`); übersprungene/aufgeschobene Anfragen (Rate-Limit, Burst-Schutz) erscheinen im Debug-Log (`DebugDevice`). Retroaktive Auflösung: `[Chat] Resolved N message(s) from !… → "Name"`.

#### 😀 Reaction-Tooltip zeigt Absender
- Der Tooltip auf einer Reaction listet jetzt **wer** womit reagiert hat (z. B. „👍  Anna, Max") statt nur das Emoji zu wiederholen.

#### 🖱️ Debug-Log: Auto-Scroll abschaltbar
- Checkbox „Auto-Scroll" im Debug-Tab: abgeschaltet bleibt die Ansicht stehen (auch die Zeilen-Begrenzung reißt sie dann nicht mehr nach unten), sodass man in Ruhe hochscrollen und lesen kann.

### 🐛 Behoben

#### 🕒 Chat-Sortierung beim Verbinden/History-Laden
- Beim Connect mischten sich Live-Nachrichten und nachgeladene History durcheinander (neue oben, alte drunter). `MessageItem` hat jetzt einen echten `SortTime`; Kanal **und** DM werden konsequent **chronologisch** einsortiert (neueste unten) — egal in welcher Reihenfolge live/History eintreffen.

---

## [1.6.1.3] - 2026-08-11

### ✨ Hinzugefügt

#### 📍 Positionen unbekannter Nodes puffern statt verwerfen
- Kommt eine Position von einem Node, zu dem wir noch keine NodeInfo haben, wird sie jetzt **zwischengespeichert** (statt „position discarded") — inkl. Persistenz in der Positions-DB. Sobald die NodeInfo eintrifft, wird die gepufferte Position automatisch übernommen und der Node erscheint sofort mit Standort auf der Karte (TTL 6 h, Limit 500 Nodes).

### 🐛 Behoben / 🔍 Diagnose

#### 🔑 „Schlüssel anfordern"-Button klarer
- Der Button erscheint jetzt **nur noch**, wenn wirklich ein Ciphertext zum Entschlüsseln vorliegt (`CanRetryDecrypt`) — bei channel-verschlüsselten oder alt-importierten Nachrichten ohne gespeicherten Ciphertext taucht er nicht mehr auf (er hätte dort ohnehin nichts tun können).
- **Explizites Logging**: Klick schreibt jetzt immer eine `[PKI] Manual key request clicked …`-Zeile (inkl. `hasCipher`), und ein Skip am Guard wird als `[PKI] Retry skipped …` protokolliert — so ist sofort sichtbar, ob der Klick ankam und warum ggf. nichts passiert. Zusätzlich kurze Status-Rückmeldung im DM-Fenster.

---

## [1.6.1.2] - 2026-08-11

### ✨ Hinzugefügt / 🐛 Behoben

#### 🔓 Nachträgliche DM-Entschlüsselung: robuster (Persistenz + manueller Anstoß)
- **Übersteht jetzt Neustarts:** Der Ciphertext einer unentschlüsselbaren PKI-DM wird mit der Nachricht **persistiert** (neue `cipher`-Spalte in der Nachrichten-DB, automatische Migration). Beim nächsten Öffnen des DM-Fensters werden solche Nachrichten automatisch erneut angestoßen — entschlüsselt, sobald der Schlüssel bekannt ist, sonst wird die NodeInfo erneut angefragt.
- **Manueller Anstoß:** Verschlüsselte DM-Sprechblasen haben jetzt einen 🔑-Button, der den Schlüssel des Absenders **sofort** anfordert (ohne Rate-Limit) und die Nachricht bei Erfolg direkt entschlüsselt.
- **Ordering-Robustheit:** Kommt der Schlüssel des Absenders **vor** unserem eigenen Private Key an, wird nach dem Laden des Private Keys automatisch ein Nachzieh-Durchlauf für alle gepufferten DMs mit bereits bekanntem Schlüssel gemacht.
- **Fix:** Der verschlüsselte Platzhalter setzte bisher keine Paket-`Id` — dadurch wäre die PKI-Nonce beim Nachentschlüsseln falsch gewesen; jetzt korrekt gesetzt (wichtig auch für Dedup/Persistenz).
- Abgesichert durch zwei zusätzliche Tests (Sofort-Entschlüsselung bei bekanntem Schlüssel; Schlüssel-Anforderung bei unbekanntem Schlüssel).

---

## [1.6.1.1] - 2026-08-11

### ✨ Hinzugefügt

#### 🔓 Verschlüsselte Direktnachrichten nachträglich entschlüsseln
- Eine per PKI verschlüsselte **Direktnachricht**, für die uns noch der öffentliche Schlüssel des Absenders fehlt (oder er rotiert wurde), wird jetzt erkannt und **gepuffert** statt nur als „[Encrypted message]" abgelegt.
- Der Client **fordert aktiv die NodeInfo des Absenders an** (`NODEINFO_APP` mit `want_response`, rate-limitiert pro Node), um dessen Public Key zu bekommen.
- Sobald der Schlüssel eintrifft, wird die Nachricht **nachträglich entschlüsselt** und die bereits angezeigte Sprechblase **in place** auf den Klartext aktualisiert (`MessageItem.Message`/`IsEncrypted` sind jetzt beobachtbar); der gespeicherte DB-Eintrag wird per `UpdateDmMessage(packetId, …)` korrigiert.
- **Nur für Direktnachrichten** (`packet.To == eigener Node`, `PkiEncrypted`). Kanal-/Broadcast-Nachrichten sind bewusst ausgenommen — PKI ist 1:1.
- Absicherung durch einen End-to-End-Test mit echtem X25519-Roundtrip (RFC-7748-Testvektoren): unentschlüsselbare DM → NodeInfo-Anforderung geprüft → nach Schlüsselempfang entschlüsselt und Event ausgelöst.

---

## [1.6.1.0] - 2026-08-08

### ✨ Hinzugefügt

#### 📝 Text-Formatierung in Nachrichten (Meshtastic-Markup)
- Nachrichten unterstützen jetzt das Meshtastic-Formatierungs-Subset — **im Rendering** für Kanal-Chat *und* DMs (empfangene wie eigene Nachrichten): `**fett**`, `*kursiv*`, `~~durchgestrichen~~`, `` `monospace` `` und `[Linktext](https://…)`. Die Marker-Zeichen sind Teil des gesendeten Textes und zählen weiter zum Längenlimit — nur die Darstellung ändert sich.
- **Format-Leiste am Eingabefeld** (Kanal + DM): Buttons **B** / *I* / ~~S~~ / `</>` / 🔗 umschließen den markierten Text mit den passenden Markern (oder fügen sie am Cursor ein). Respektiert `MaxLength` (kein Überschreiten des Zeichenlimits).
- Parser verschachtelt Formatierungen (z. B. fett + kursiv) und lässt Marker in Monospace-Spannen wörtlich; nackte http(s)-URLs bleiben klickbar.

---

## [1.6.0.1] - 2026-07-31

### 🐛 Behoben

#### 🔀 Virtuelle Node: Node-/Kanalliste erreicht verbundene Apps zuverlässig
- **BLE lieferte an die vNode dauerhaft 0 Kanäle / 0 Nodes.** Der Replay-Cache wurde nur aus live mitlaufenden, *gerahmten* Rohframes befüllt — und diese wurden ausschließlich auf Serial/TCP gefeuert, nie auf BLE. Über BLE blieb der Cache damit für immer leer.
- **Auch auf Serial füllte sich der Cache erst verspätet** (erster Client `0/0`, vollständige `8/80` erst nach einem Watchdog-Recovery-Reconnect): der einmalige Init-Config-Strom wurde verpasst, wenn die vNode nicht exakt währenddessen schon lauschte.
- **Fix:** Der `MeshtasticProtocolService` führt jetzt einen **transportunabhängigen Snapshot** (my_info, metadata, configs, module configs, channels, nodes) über *jedes* geparste `FromRadio` — Serial, BLE **und** TCP, im Init wie bei späteren Live-Updates — und hält ihn für die gesamte Verbindung vor. Die virtuelle Node replayt beim Client-Connect diesen Snapshot, unabhängig davon, **wann** sie aktiviert wurde. Späteres Einschalten funktioniert damit; ist noch kein vollständiger Gerätestand erfasst, kommt ein klarer Hinweis (ggf. neu verbinden).
- BLE feuert nun ebenfalls `RawFrameReceived`, sodass auch der Live-Broadcast (Nachrichten nach dem Connect) an verbundene Apps über BLE funktioniert.
- **Eigener Node im Replay abgesichert:** Liefert das Gerät keinen `NodeInfo`-Eintrag für sich selbst, synthetisiert der Snapshot ihn aus `my_info` + bekannten Geräteinfos. Android braucht den eigenen Node in der DB, um Node-Liste und Senden freizuschalten — greift nur, wenn er tatsächlich fehlt, und wird durch den echten Eintrag ersetzt, sobald er eintrifft (mögliche Ursache für „Nodes (0)/kein Senden" trotz vollem Replay).
- Abgesichert durch 6 neue Tests (Snapshot-Befüllung Serial/TCP **und** BLE, BLE-Frame-Fire, Node-Dedup, Eigen-Node-Synthese vorhanden/fehlend).

---

## [1.6.0] - 2026-07-30

### 🔧 Geändert (intern)

#### 📦 Offizielle Meshtastic-Protobufs statt selbstgebauter
- **Umstieg von den handgeschriebenen Proto-Dateien auf die offiziellen Meshtastic-Protobufs**, eingebunden als **git-Submodule** (`protobufs/`, gepinnt auf `v2.7.26-140-g6ceceae`). Beseitigt die wiederkehrende Fehlerklasse falscher Feldnummern/Typen an der Wurzel und hält uns im Gleichschritt mit der Firmware; Version wird über den Submodule-Commit festgehalten und bewusst gebumpt.
- `Data.portnum` ist jetzt korrekt das `PortNum`-Enum (war `uint32`); Config-/ModuleConfig-Untertypen sind wie im Original verschachtelt (`Config.Types.LoRaConfig` usw.). Aufrufseiten bleiben über globale Alias-Usings (`GlobalUsings.cs`) weitgehend unverändert.
- Absicherung durch die neuen Protokoll-Decode-Tests (Text/Reaktion/NodeInfo/Framing) + CI, die jetzt gegen die offiziellen Protos laufen.

#### 🧪 Tests & CI
- **Neues Testprojekt `MeshhessenClient.Tests`** (xUnit, 35 Tests): Protokoll-Decode über einen Fake-Transport, **Gerätekonfig-Write über den Draht** (LoRa-Config serialisieren → entframen → zurückparsen, prüft die Enum-Werte), Settings-Round-Trip, Tile-Mathematik, Overlay-Registry, Vektor-Cache-Pfade, AppSettings-Defaults.
- **CI führt Tests bei jedem Push/PR aus**; Release-Build hängt per `needs: test` daran (kein Release ohne grüne Tests).

#### 🧱 Aufräumen
- `MainWindow` in partial classes aufgeteilt (Karte, Kiosk, NodeList, NodeCommands); `AppSettings` auf init-Properties umgestellt (behebt u. a. einen latenten „Speichern während des Ladens"-Bug bei der Sprache).

---

## [1.5.14] - 2026-07-15

### ✨ Hinzugefügt

#### 🗺️ Vektorkarten (Vorschau)
- **Neue Kartendarstellung „Vektor"** in den Einstellungen umschaltbar – Raster bleibt Standard und wird voll weiter unterstützt; Beschreibung der Vor-/Nachteile direkt in den Einstellungen
- **Rendering mit MapLibre GL JS** im eingebetteten WebView2: gestochen scharf in jeder Zoomstufe, alle drei Kartenstile (OSM, OpenTopo mit Höhenlinien+Relief, Dark) vom Meshhessen-Vektorserver; Stil-Updates kommen ohne Client-Update an
- **Alle vier Karten-Modi** wie bei Raster: Offline / Meshhessen-Server / eigener Server (Style-URL konfigurierbar) – im OSM-Online-Modus wird automatisch die Rasterkarte verwendet (kein öffentlicher Vektorserver)
- **Automatischer Offline-Cache:** online betrachtete Gebiete werden unter `vectortiles/` gespeichert (Tiles, Styles, Schriften, Symbole, Relief) und sind ohne Internet weiter nutzbar; deutlich kleinere Datenmengen als Raster
- **🚒 Feuerwehr-/Rettungs-Layer** per Checkbox in der Karten-Toolbar zuschaltbar: Hydranten (ab Zoom 15, Überflur/Unterflur unterscheidbar), Wachen, Sirenen, Löschteiche, Saugstellen, Rettungspunkte, Defibrillatoren u. v. m. (ab Zoom 13). Solange ausgeschaltet, wird **kein Byte** dafür geladen. Architektur vorbereitet für weitere Fach-Layer (z. B. THW, Krankenhäuser)
- **Klick auf ein Feuerwehr-Objekt** öffnet ein Detail-Popup: Bauart, Kupplungen, Durchfluss, Druck, Wasserquelle, Betreiber, Standort, Erfassungsdatum u. a. (zweisprachig DE/EN)
- **Voller Karten-Funktionsumfang auch im Vektor-Modus:** Node-Pins (Farben, Notizen, Emoji-Labels), eigener Standort, Waypoints, Traceroutes mit allen Linientypen (Richtungspfeile, MQTT-Blitz-Zickzack, unbekannte Route gestrichelt mit „?", klickbare Segment-Punkte mit SNR-Popup), Nachbar-Linien mit SNR-/Alter-Farbverlauf, Positionsverläufe mit Richtungspfeilen sowie das komplette Rechtsklick-Kontextmenü (Position setzen, Waypoint anlegen, DM/Info/Farbe/Traceroute/Telemetrie je Node)
- **🧭 Legende auf der Vektorkarte:** eigener Legende-Button in der Karten-Toolbar öffnet die bekannte Legende inkl. Nachbar-Linien-Schalter und Traceroute-Liste (WPF-Overlays sind über der Vektorkarte technisch unsichtbar – daher als Popup)
- **Layer-Auswahl:** Zusatz-Layer in den Einstellungen an-/abwählbar und zusätzlich über den 🗂️-Button direkt auf der Karte (Auswahl-Popup); Registry vorbereitet für weitere abonnierbare Layer
- **Vektor-Offlinepaket-Downloader:** Bundesland-Presets oder eigene Bounding-Box, wählbarer Detail-Zoom (12–17), OpenTopo-Extras (Höhenlinien + Relief) und Zusatz-Layer als Opt-in; lädt Styles, Schriften und Symbole automatisch mit; bereits vorhandene Kacheln werden übersprungen (Wiederaufnahme möglich); Abbruch stoppt sauber ohne die Oberfläche zu blockieren
- **Automatischer Rückfall auf Raster** mit Hinweis, falls die WebView2-Runtime fehlt
- **Pflicht-Attribution** „© OpenMapTiles © OpenStreetMap contributors" in der Vektorkarte; neue Lizenz-Einträge im Info-Tab: OpenMapTiles (CC-BY/ODbL), MapLibre GL JS (BSD-3-Clause), Noto Sans (SIL Open Font License 1.1)

---

## [1.5.13] - 2026-06-11

### ✨ Hinzugefügt

#### 🗺️ Direkte Nachbar-Linien auf der Karte
- **Aktivierbar im Legenden-Feld:** zieht Linien von der eigenen Position zu allen Nodes, die wir **direkt über HF empfangen** haben (0 Hops, kein MQTT)
- **Farbverlauf** wählbar nach **SNR** (rot → gelb → grün, −20…+10 dB) oder nach **Alter** der letzten direkten Verbindung (cyan → violett, jetzt…24 h) – echter Gradient statt Stufen
- **Option „Dauerhaft"** zeigt alle je direkt gehörten Nachbarn statt nur der letzten 24 h; historische 0-Hop-Kontakte werden aus der Telemetrie-DB (`packet_rx`, `hop_count=0`) wiederhergestellt
- Dunkler Umriss unter jeder Linie für gute Sichtbarkeit auch auf der Topo-Karte
- Eigener Layer unterhalb der Node-Pins; aktualisiert sich live bei neuen Paketen

#### 🔧 Node-Kachelansicht (Fancy View)
- **Optionale Kachel-Oberfläche** statt Tabelle (Einstellungen → Darstellung): responsive, Spaltenanzahl wächst/schrumpft mit der Fensterbreite
- **Pro Kachel:** ShortName-Badge in Node-Farbe, 🔑/🔓 PKI-Status, voller Name, „vor X min", ⭐-Favoritenstern (klickbar), 📡 Infrastruktur- und ☁ MQTT-Symbol
  - Stromzeile: extern versorgt **oder** Batterie % + Spannung
  - Entfernung + Höhe ü. MSL, Hop-Anzahl, RSSI/SNR mit Farbverlauf + Qualitätslabel
  - Umwelt-Telemetrie (🌡 Temp / 💧 Feuchte / 🌬 Druck), Hardware-Modell · Geräterolle · Node-ID
- **Eigener Node immer ganz oben**, virtualisiertes Pixel-Scrolling auch bei 1000+ Nodes (kein Einfrieren)
- Eigener Node erscheint jetzt zuverlässig in der Liste und ist anheftbar

#### 📥 Informationen anfordern (wie Android-App)
- **Rechtsklick-Untermenü** in Node-Liste, Kachel und Karte: fordert gezielt Daten von einem Node an (`want_response`)
- Typen: Benutzer-Info, Position austauschen, Geräte-/Umwelt-/Luftqualität-/Strom-/Host-Metriken, Signalqualität/Mesh-Statistik, PAX-Zähler
- Proto erweitert um `AirQualityMetrics`, `PowerMetrics`, `LocalStats`, `HealthMetrics`, `HostMetrics`, `Paxcount` + `Telemetry`-oneof

#### 🔧 Erweiterte Node-Listen-Filter
- Filter nach **zuletzt gesehen** (5 Min / 15 Min / 30 Min / 1 Std / 6 Std / 24 Std / 7–60 Tage)
- **MQTT-Nodes ausblenden**, **nur Favoriten**, **SNR-Einfärbung** an/aus
- **Sortier-Dropdown** im Kachelmodus (Name, SNR, Entfernung, Batterie, zuletzt gesehen)

#### 💬 Signalwerte in Nachrichten
- **SNR + RSSI direkt in der Nachrichten-Bubble** bei Direktempfang (0 Hops, kein MQTT) – farbig gemäß Signalqualitäts-Gradient (rot → gelb → grün)

#### 🔒 Kiosk-/Trainingsmodus
- **Für geteilte Stationen** (Vereinslokal, Schulung, Veranstaltung): sperrbare UI als Versehens-Schutz
- **Aktivierung in den Einstellungen** mit Passwort (PBKDF2-Hash, kein Klartext in der INI)
- **Konfigurierbar, was im gesperrten Zustand ausgeblendet wird:** Tabs (Nodes, Kanäle, Einstellungen, Info, Tools, Debug), Node-Konfiguration, Fernverwaltung, Telemetrie-Dashboard, SOS-Button, Meshhessen-Schnellkonfiguration – Nachrichten- und Karten-Tab bleiben immer sichtbar
- **🔒-Schloss in der Fußleiste** zum Sperren/Entsperren; nur sichtbar wenn ein Passwort gesetzt ist; App startet im Kiosk-Modus immer gesperrt
- **VNode-Härtung:** bei aktiver Sperre werden Admin-Befehle von Virtual-Node-Clients erzwungen blockiert
- **Passwort vergessen:** `KioskModeEnabled=False` in `meshhessen-client.ini` setzen (dokumentiert in der README)

### 🐛 Behoben

#### 🧩 Protobuf-Definitionen mit Original abgeglichen
- **`Position.ground_speed` / `ground_track`** lagen auf Feld 14/15 statt **15/16** → GPS-Geschwindigkeit/Kurs wurden falsch dekodiert
- **`Region`-Enum** ab Wert 13 verschoben (UA_868/MY_919/SG_923/LORA_24 falsch) → korrigiert + `EU_433` und vollständige Liste ergänzt; ComboBox-Tags angepasst
- **`MQTTConfig` Feld 11** war `uint32 map_report_precision` statt der verschachtelten `MapReportSettings`-Message → Map-Report-Genauigkeit lesen/schreiben repariert
- **`TelemetryConfig`** Felder 3–9 waren verschoben → Telemetrie-Modul-Konfig (Mess-/Anzeige-Flags, Intervalle) jetzt korrekt
- **`CannedMessageConfig`** Felder verschoben (`inputbroker_pin_a/b` fehlten) → `send_bell` u.a. jetzt auf korrekter Feldnummer
- **`ModemPreset`** um `SHORT_TURBO`, `LONG_TURBO`, `LITE_FAST/SLOW`, `NARROW_FAST/SLOW` (8–13) ergänzt

#### 🔡 Sonstige Fixes
- **Signal-Anzeige:** RSSI/SNR werden nur noch bei direktem Empfang gezeigt (0 Hops, kein MQTT); bei Relay-Nodes zeigt die Spalte die Hop-Anzahl. RSSI/SNR erscheinen jetzt konsistent zusammen
- **Encoding:** ~90 kaputte Umlaute (U+FFFD) in Log-/Dialog-Texten repariert; Logging-Pipeline durchgängig UTF-8
- **DM-Freeze behoben:** Node-Refresh bei Paket-/DM-Verkehr wird jetzt immer gebündelt (700 ms), nicht mehr nur im Kachelmodus → kein UI-Einfrieren beim Schreiben von DMs
- LED-Tooltip „Wetter-Effekt": literaler `\n` durch echten Zeilenumbruch ersetzt
- Karten-Legende „Dauerhaft" jetzt mehrsprachig; Alter-Gradient-Grau kollidiert nicht mehr mit dem Lora-Hop-Grau
- Map-Topbar aufgeräumt (Trenner + deskriptive Button-Namen); PKI-Schlüssel-Spalte verbreitert; Startfenster breiter
- **Tile-Downloader:** Rate-Limit (2 Anfragen/s) für eigene/benutzerdefinierte Tile-Server entfernt; Massen-Downloads von öffentlichen OSM-/OpenTopoMap-Servern werden stattdessen mit klarer Fehlermeldung abgelehnt (Tile-Usage-Policy) – gilt für Tile-Downloader und T-Deck-Assistent
- **Neuer vierter Karten-Modus „Online – eigener Tile-Server":** lädt Kacheln on-demand von den selbst konfigurierten Tile-URLs (mit dauerhaftem lokalem Cache); der Meshhessen-Modus nutzt jetzt immer fest die offiziellen Server. Öffentliche OSM-/OpenTopoMap-URLs werden im Custom-Modus abgelehnt
- **Nachrichten:** Scrollbar überdeckt die Chat-Bubbles nicht mehr (Innenabstand rechts)
- **Kachelmodus:** „Farbe setzen"-Kontextmenü zeigte zwei leere Einträge (fehlende Resource-Keys) → Farbliste an Tabellen-Menü angeglichen (Braun/Pink/Cyan + „Farbe entfernen")
- Einstellungen: Kachelansicht-Option deskriptiver benannt + Performance-Hinweis ergänzt

---

## [1.5.12] - 2026-06-09

### ✨ Hinzugefügt

#### 🏷️ Per-Node-Stationsname
- **Pro verbundenem Node ein eigener Stationsname** – ✏-Button neben dem Verbinden-Button öffnet einen Eingabedialog
- **Auflösungsreihenfolge:** globaler Name (Einstellungen) → node-spezifischer Name → ShortName des Nodes; Label-Farbe zeigt die Quelle (rot/orange/grau)
- Persistenz pro Node in `meshhessen-client.ini` (`NodeStationName_<id>`)

### 🐛 Behoben
- **MQTT-Proxy-Statusleiste:** zeigte dauerhaft „MQTT Proxy gestoppt" auch wenn der Proxy nie gestartet war → Status wird nur noch gemeldet, wenn der Proxy tatsächlich lief

---

## [1.5.11] - 2026-05-24

### ✨ Hinzugefügt

#### 💬 Nachrichten – Kanal-Filter synct Send-Dropdown
- **Kanal filtern** → **Senden-Dropdown** werden jetzt synchronisiert: wählt man im Filter-Dropdown einen bestimmten Kanal, springt der Sende-Kanal automatisch auf denselben Kanal mit; „Alle Kanäle" lässt den Sende-Kanal unverändert

#### 🔧 Remote Admin – Lazy Loading & Tab-Reload
- **Lade-Modus-Dialog** beim Öffnen des Remote-Admin-Fensters: Benutzer wählt ob alle Einstellungen sofort geladen werden sollen (~30–60 s) oder seitenweise
  - **Seitenweise-Modus:** Jeder Reiter wird erst beim ersten Anklicken geladen (kein unnötiger Funkverkehr)
  - Bereits geladene Reiter werden nicht erneut abgerufen
- **Neuer Button „↻ Tab neu laden"** in der Buttonleiste – lädt nur den aktuell sichtbaren Reiter komplett neu (ohne den Rest anzufassen)

#### 🔧 Lokaler Admin – Sequentielles Laden
- **Echtes sequentielles Config-Loading** in der Node-Konfiguration (lokaler Admin):
  - Bisher: alle 17 Konfigurations-Requests feuern und auf Events warten (fire-and-forget)
  - Jetzt: senden → auf Antwort-Event warten → nächste senden; 8 s Timeout pro Konfiguration
  - Verhindert Queue-Overflow auf langsamen Boards (z.B. Heltec) – vorher Abbruch bei 4–5/17
  - Falls eine Konfiguration nicht antwortet (z.B. nicht unterstütztes Modul), wird nach 8 s automatisch weitergemacht; fehlende Configs werden am Ende angezeigt

#### 🖧 Virtual Node (Tools-Tab)
- **Virtual Node TCP-Proxy-Server** – wandelt den Meshhessen Client in einen Meshtastic-kompatiblen TCP-Server um
  - Meshtastic-Apps (Android, iOS, andere Clients) können sich mit dem Client verbinden, als wäre er ein echtes Gerät
  - Konfigurierbar in **Tools → Virtual Node**: Port (Standard: 4404), aktivieren/deaktivieren, Admin-Befehle blockieren (optional)
  - Startet automatisch beim Verbinden mit dem physischen Node (wenn aktiviert); stoppt bei Disconnect
  - **Config-Replay**: Verbindende Apps erhalten sofort MyNodeInfo, alle Kanäle, Gerätekonfig und bekannte Nodes
  - **Bidirektionale Nachrichtenweiterleitung**: In der App geschriebene Nachrichten erscheinen in den verbundenen Apps und umgekehrt (über den physischen Node)
  - **Multi-Client-Support**: Beliebig viele Clients gleichzeitig verbindbar
  - Message-Queue mit 10 ms Delay zwischen Paketen schützt den physischen Node vor Überflutung
  - Status-Anzeige im Tools-Tab: läuft/gestoppt, Client-Anzahl, verbundene IPs
  - Einstellungen werden sofort in INI gespeichert
  - Neue INI-Keys: `VirtualNodeEnabled`, `VirtualNodePort`, `VirtualNodeBlockAdmin`

#### 🔧 T-Deck Karten-Assistent (neuer Tools-Tab)
- **Neuer Reiter „Tools"** im Hauptfenster mit zwei Funktionen:
  - **T-Deck Karten-Assistent** – geführter 6-Schritt-Wizard zur Vorbereitung einer SD-Karte mit Offline-Karten
  - **Tile-Export** – lokale Tiles als ZIP exportieren (je nach Kartentyp oder alle)
- **Schritt 1 – Willkommen:** Erklärung des Workflows, Hinweis dass nur Deutschland abgedeckt ist
- **Schritt 2 – SD-Karte wählen:** Listet nur Wechseldatenträger auf, zeigt Gesamtgröße, freier Speicher und Dateisystem
- **Schritt 3 – Formatierung prüfen:**
  - Prüft ob das Laufwerk exFAT oder FAT32 ist
  - Empfiehlt exFAT mit 4096-Byte-Zuordnungseinheiten (erklärt warum: kleine Tiles ~100 Bytes, große AU = Platzverschwendung)
  - Bietet Formatierung per PowerShell `Format-Volume` mit UAC-Elevation an
  - Doppelte Bestätigungsdialoge vor dem unwiderruflichen Formatieren
  - Auswahl: exFAT 4096 Bytes (Standard/empfohlen) oder FAT32 512 Bytes (Ältere Geräte)
  - Formatierung kann übersprungen werden
- **Schritt 4 – Bereich auswählen** (drei Modi):
  - **Nach Bundesland:** alle 16 Bundesländer als Checkboxen mit Alles/Keine-Schnellauswahl; kombinierte BBox wird berechnet
  - **Ganz Deutschland:** feste BBox N 55.10° S 47.27° W 5.87° E 15.04°
  - **Freestyle:** Mapsui-Kartenfenster, Klicken-und-Ziehen zum Zeichnen eines Rechteck-Auswahlbereichs
- **Schritt 5 – Zoom & Kartentyp:**
  - Maximale Zoom-Stufe: 8 / 10 / 12 / 14 (empfohlen) / 16 / 17 (Maximum)
  - Warnhinweise bei Zoom ≥ 14 und ≥ 16 (Laufzeit, Speicherplatz)
  - Kartentyp: OSM Standard / OSM Dark / OpenTopoMap
  - Live-Schätzung: Tile-Anzahl und Speicherplatzbedarf; Warnung wenn SD-Speicher knapp
- **Schritt 6 – Download & Übertragung:**
  - Zusammenfassung aller Einstellungen
  - **Additiver Transfer:** SD-Tile vorhanden → überspringen; lokal vorhanden → kopieren; sonst → herunterladen vom Tile-Server und gleichzeitig lokal cachen
  - Fortschrittsbalken mit Tile-Zähler und aktueller Zoom/X/Y-Angabe
  - Abbrechen jederzeit möglich
- **SD-Karten-Verzeichnisstruktur:** `{Laufwerk}:\maps\OSM\{z}\{x}\{y}.png` (bzw. `OpenTopo`, `OSMDark`)
- **Tile-Export-Dialog:** Exportiert lokale Tiles (alle oder gefiltert nach Kartentyp) als ZIP
- Vollständig mehrsprachig (Deutsch / Englisch) über bestehende i18n-Infrastruktur

#### Remote-Verwaltung – Sicherheits-Tab & Favoriten
- **Neuer „Sicherheit"-Reiter** in der Fernverwaltung (Remote Admin) für `Config.SecurityConfig`
  - **Öffentlicher Schlüssel** (Public Key) read-only als Base64 (wie Meshtastic-App)
  - **Admin-Schlüssel 1–3** (Base64) editierbar — autorisierte Admin-Geräte
  - **Flags:** Legacy Admin Channel, Managed Mode, Serial Console, Debug Log API
  - Wird automatisch beim Öffnen mit geladen (GetConfigRequest = SecurityConfig)
  - Wird mit „Speichern" an das Remote-Gerät übertragen
- **Favoriten auf Remote-Knoten verwalten** – neuer Abschnitt im Steuerung-Reiter:
  - ComboBox mit allen bekannten Knoten
  - „Als Favorit setzen" / „Favorit entfernen" – sendet `set_favorite_node` / `remove_favorite_node` an den Remote-Node
  - Bestätigung per MessageBox nach erfolgtem Senden

#### Telemetrie-Dashboard
- **Dashboard-Button in der Hauptleiste** (📊 Toolbar) – Dashboard direkt ohne Umweg über das Telemetrie-Kontextmenü öffnen
- **Dashboard ist jetzt ein unabhängiges Fenster** – schließt sich nicht mehr mit dem Telemetrie-Fenster; kann auf einem zweiten Monitor platziert werden

#### Persistente Nachrichten-Datenbank
- **SQLite-Nachrichtenspeicher** für Kanal- und DM-Nachrichten (optional, in Einstellungen aktivierbar)
  - Je Kanal eine eigene DB-Datei (`messages/channel_{index}_{name}.db`), DMs in `messages/dm.db`
  - WAL-Modus, Insert/LoadSince/LoadBefore/ClearAll/ClearOlderThan, per `partner_id` filterbar
- **Automatisches Laden** der letzten 24 h nach dem Verbinden; älteres Nachladen per Hochscrollen (Lazy Load)
- **DM-History:** Beim Öffnen des DM-Fensters werden alle gespeicherten Konversationen der letzten 24 h automatisch als Tabs wiederhergestellt
- **Pro-Kanal-Löschung** im Kanäle-Tab: neue Spalte „Nachrichten-DB leeren" mit Button pro Zeile
  - Klick öffnet Dialog mit Zeitraum-Auswahl (Alle / Älter als 30 / 90 / 365 Tage)
- **Bestätigung** vor dem Leeren einer DM-Konversation (versehentliches Löschen verhindert)
- **Aufbewahrungsdauer** konfigurierbar (30 / 90 / 365 Tage), Retention wird beim Start angewendet
- Neue Einstellungen: `EnableMessageDb`, `MessageDbRetentionDays`

#### Verbindung merken
- **Letzte Verbindungsart** (Serial / Bluetooth / WiFi) wird in der INI gespeichert und beim Start automatisch vorausgewählt
- **Letztes BT-Gerät** wird gespeichert; nach BT-Scan wird es automatisch in der Geräteliste vorausgewählt
- Neue Einstellungen: `LastConnectionType`, `LastBtDevice`

#### Alert Bell Support
- **🚨 Notruf-Funktion** integriert (Meshtastic Alert Bell Character)
  - SOS-Button in Hauptchat und DM-Fenstern
  - Emoji-basiert (🔔) für Kompatibilität mit Android/Web-Apps
  - **Visuelle Benachrichtigung**: Rote blinkende Umrandung (6 Blinks über 3 Sekunden)
  - **Akustische Benachrichtigung**: Sirenen-Sound (WAV-generiert, funktioniert auch bei stummen System-Sounds)
  - **Notification-Bar**: Erscheint oben im Fenster mit Absender-Name
  - **"Zur Karte springen" Button**: Springt direkt zur Node-Position auf der Karte (Zoom Level 12)
    - Button wird nur angezeigt wenn Position des Nodes bekannt ist
    - Wechselt automatisch zum Karten-Tab und zentriert auf Node
  - Notification verschwindet automatisch nach 30 Sekunden oder manuell schließbar
  - 🔔 Icon in Nachrichtenlisten für empfangene Alert Bells

#### Karten-Erweiterungen
- **OSM Dark Mode**: Dunkle Kartenansicht für bessere Sicht bei Nacht
- **OpenTopoMap**: Topografische Karte mit Höhenlinien
- **Drei Kartentypen** wählbar in Einstellungen: OSM Standard, OSM Dark, OpenTopoMap
- **Eigener Tile-Server**: Umstellung auf eigenen Server (tile.schwarzes-seelenreich.de)
  - OSM-Policy verbietet Offline-Downloads für unsere Nutzung
  - Eigener Server erlaubt explizit Offline-Downloads
  - Tile-Server-URL individuell konfigurierbar in Einstellungen
- **Rate-Limiting** nur für externe Server (nicht für eigene Server)
- **Copyright-Hinweise** auf der Karte (unten rechts)
  - Dynamischer Text je nach Kartenquelle (OSM, OpenTopoMap)
  - Verlinkung zu Datenquellen
- **Support für weitere Bundesländer**: Offline-Tiles für ganz Deutschland und angrenzende Gebiete

### 🐛 Behoben

#### 🔧 Remote Admin – Channel-Ladefehler
- **`GetChannelRequest` ist 1-basiert** (1 = Kanal 0, 2 = Kanal 1 …): War 0-basiert → Kanal 0 lud nie (Timeout), alle anderen Kanäle um eins verschoben
- **Channel-Reihenfolge:** Stale-Response-Validierung via `ch.Index` entfernt – Firmware setzt das Feld oft nicht (Protobuf-Default 0), was alle Kanäle außer 0 als "falsche Antwort" klassifizierte und dreifach neu anforderte

#### 🔧 Remote Admin – Favoriten (Proto-Feldnummern falsch)
- `add_favorite_node = 36` war veraltet; aktuelle Firmware erwartet `set_favorite_node = 39`
  - Feld 36 ist in aktueller Firmware `set_canned_message_module_messages` → Favorites-Anfragen landeten still beim falschen Handler
- `remove_favorite_node` korrigiert von Feld 37 auf Feld 40
- `admin.proto` im Projekt auf aktuelle Feldnummern aktualisiert; alle C#-Referenzen auf `SetFavoriteNode` umgestellt
- **FavoriteButton Fire-and-forget behoben:** Fehler beim Setzen/Entfernen wurden still ignoriert; jetzt proper `async void` mit Fehlermeldung und UI-Revert bei Fehler

#### 🔧 Admin – Key-Anzeige
- **Public Key und Private Key** wurden als Hex angezeigt; Meshtastic-App und Firmware nutzen Base64 → beide Admin-Fenster (lokal & remote) zeigen Keys jetzt in Base64

#### 🗺️ Karte – Emoji-Node-Namen
- **Emoji-Kurzname (z.B. 🔥, 📶)** wurden auf der Karte als □ angezeigt, weil SkiaSharp/Mapsui kein Emoji-Fallback hat
- Alle vier `LabelStyle`-Stellen in MainWindow auf `Font { FontFamily = "Segoe UI Emoji" }` gesetzt

#### 🖧 Virtual Node – Traceroute-Telemetrie
- **Traceroute-Requests des VNode-Clients** wurden fälschlicherweise in die eigene Telemetrie eingespeist: Android-App löst Traceroute aus → Request-Paket (`WantResponse=true`, Portnum=70) wurde als Traceroute-Ergebnis mit `DestinationNodeId = myNodeId` gespeichert
- Fix: `ProcessExternalPacket` filtert ausgehende Traceroute-Requests heraus; die Antwort kommt ohnehin über den physischen Funkweg

#### ⚙️ Sonstige Bugfixes
- **Zombie-Prozess beim Beenden**: App beendet sich jetzt sauber mit `Application.Current.Shutdown()`
  - Synchroner Disconnect statt asynchron
  - Keine hängenden Prozesse mehr nach Fenster-Schließen
- **Tab-Navigation**: "Zur Karte" Button springt jetzt korrekt zum Karten-Tab (nicht zur Node-Liste)

### 🔄 Geändert

- **Alert Bell Format**: Umstellung von ASCII Control Character (0x07) auf Emoji (🔔)
  - Kompatibel mit Android und Web-Apps
  - Emoji wird beim Empfang automatisch aus Nachrichtentext entfernt
  - Unterstützt beide Varianten beim Empfang (ASCII + Emoji)

---

## [1.0-Beta] - 2026-02-08

### ✨ Hinzugefügt

#### Direct Messages (DMs)
- **Separates DM-Fenster** mit Tab-System für verschiedene Konversationen
- **Automatische Benachrichtigungen** bei neuen DMs:
  - Fenster wird automatisch angezeigt und in den Vordergrund gebracht
  - Taskbar blinkt bei neuer Nachricht (Windows API Integration)
  - System-Sound Benachrichtigung
- **Orange Hervorhebung** und **fette Schrift** für ungelesene Nachrichten in Tabs
- **Rechtsklick-Menü** in Knoten-Tab: "💬 DM senden" öffnet direkt Chat
- **Gesendete DM-Nachrichten** werden jetzt korrekt im Chat angezeigt
- DM-Button in Toolbar mit Bold-Markierung bei neuen ungelesenen Nachrichten

#### Message-Logging
- **Automatisches Logging** aller Nachrichten (Kanal + DMs)
- **Separate Log-Dateien** pro Kanal: `logs/Channel_[Index]_[Name].log`
- **Separate Log-Dateien** pro DM-Partner: `logs/DM_[NodeID]_[Name].log`
- **Speicherort**: Direkt neben der EXE im Ordner `logs/`
- **Log-Format**: `[yyyy-MM-dd HH:mm:ss] Absender: Nachricht`
- **UTF-8 Encoding** für korrekte Umlaute und Sonderzeichen
- **Thread-sicheres Schreiben** mit Lock-Mechanismus
- **Automatische Sanitisierung** von Dateinamen (ungültige Zeichen werden ersetzt)
- MessageLogger Service für zentralisierte Logging-Logik

#### UI-Verbesserungen
- **Dark Mode**: Umschaltbar in Einstellungen-Tab
  - Vollständige Unterstützung durch ModernWPF Theme
  - Einstellung wird live angewendet
- **Kanalfilter mit Buffering**:
  - Dropdown über Nachrichtenliste zum Filtern nach Kanal
  - "Alle Kanäle" zeigt alle Nachrichten
  - Nachrichten werden in separater Liste gepuffert und bleiben beim Filterwechsel erhalten
- **Kanalnamen statt Nummern**:
  - Nachrichten zeigen Kanalnamen (z.B. "Primary", "LongFast")
  - Fallback auf "Kanal [X]" wenn Name nicht verfügbar
- **Intuitivere Kanalauswahl**:
  - Kanal-Dropdown jetzt direkt neben Senden-Button
  - Logischer Workflow: Kanal wählen → Nachricht eingeben → Senden
  - Toolbar aufgeräumt (Kanalauswahl entfernt)
- **Verbindungsstatus-Anzeige**:
  - **Grau**: Nicht verbunden
  - **Gelb**: Verbinde...
  - **Orange**: Initialisiere... (Config wird geladen)
  - **Grün**: Verbunden und bereit
- **Quietscheentchen-Icon** 🦆: Freies Icon für EXE
- **Meshhessen.de Branding**: Im Footer mit Link-Farbe hervorgehoben

#### Technische Features
- DirectMessagesWindow.xaml/.cs für DM-Verwaltung
- DirectMessageConversation Model für Konversationsverwaltung
- MessageLogger Service mit thread-sicherer Datei-Verwaltung
- Windows API Integration für Taskbar-Benachrichtigungen (FlashWindow)
- Verbesserte ConnectionStatus Enum mit mehr Zuständen

### 🐛 Behoben

- **Filter-Buffering**: Nachrichten verschwinden nicht mehr beim Filtern
  - Separate `_allMessages` Liste speichert alle Nachrichten ungefiltert
  - `_messages` zeigt nur gefilterte Ansicht
  - Beim Filterwechsel werden Nachrichten aus `_allMessages` neu gefiltert
- **DM gesendete Nachrichten**: Eigene DMs werden jetzt im Chat angezeigt
- **Thread-Sicherheit**: Alle Message-Logs sind thread-sicher implementiert
- **Verbindungsstatus**: Stabilere und aussagekräftigere Status-Anzeige

### 🔄 Geändert

- **Kanalauswahl** von Toolbar nach unten zu Nachrichten-Eingabe verschoben
- **Log-Speicherort** von `%LocalAppData%` zu `[EXE-Verzeichnis]/logs/`
- **Toolbar-Layout**: Reduziert auf 2 Spalten (Connection Controls | Status)
- **MessageItem Model**: Neue Felder `ChannelName`, `FromId`, `ToId`, `IsEncrypted`
- **Ready-Status Farbe**: Von LightGreen zu LimeGreen (kräftigeres Grün)

### 📝 Dokumentation

- README komplett überarbeitet mit allen neuen Features
- Neue Sektion "Message-Logging" mit Beispielen
- Erweiterte "Verwendung" Sektion mit DM-Anleitung
- Detaillierter Changelog (diese Datei)
- Aktualisierte Projekt-Struktur in README
- Screenshots-Beschreibungen hinzugefügt

---

## [0.1-Alpha] - 2025-12-XX

### ✨ Hinzugefügt

#### Basis-Funktionalität
- **Serielle USB-Verbindung**
  - Automatische COM-Port-Erkennung
  - Framing-Protokoll (0x94 0xC3)
  - Protobuf-Parsing (FromRadio/ToRadio)
- **Nachrichten senden/empfangen**
  - Text-Nachrichten über TEXT_MESSAGE_APP
  - Broadcast-Nachrichten
  - Verschlüsselte Nachrichten Erkennung
- **Multi-Channel-Support**
  - Automatisches Laden aller Channels (0-7)
  - Channel-Auswahl in Toolbar
  - PRIMARY/SECONDARY Rollen
  - PSK-Anzeige (Base64)
- **Knoten-Übersicht**
  - Liste aller Nodes im Mesh
  - Node-ID, Name, SNR, Distanz
  - Batteriestatus
  - Letzte Aktivität
- **Geräteeinstellungen**
  - LoRa-Config auslesen (Region, Modem Preset)
  - Device-Info anzeigen
  - Hardware-Model und Firmware-Version
- **Debug-Modus**
  - Intensives Logging
  - DebugView-Kompatibilität
  - Live-Log im Debug-Tab
  - Log-Export Funktionen

#### Technische Basis
- WPF Application mit ModernWPF UI
- SerialPortService für Low-Level Serial I/O
- MeshtasticProtocolService für Protobuf-Handling
- Logger Service für Debug-Ausgaben
- Models: MessageItem, NodeInfo, ChannelInfo, DeviceInfo
- Protobuf-Definitionen (mesh.proto, portnums.proto, admin.proto)

---

## Geplante Features

### v1.1 - Persistence
- SQLite-Datenbank für Message-History
- History beim Start laden
- Message-Suche
- Export/Import von Nachrichten

### v1.2 - Config-Management
- Config-Bearbeitung und Speichern
- Kanal hinzufügen/bearbeiten/löschen
- PSK-Generator
- Device-Remote-Config

### v1.3 - Erweiterte Features
- PSK-Entschlüsselung
- Karten-Ansicht (GPS-Positionen)
- Mesh-Visualisierung (Graph)
- Waypoints
- Telemetrie-Dashboard

### v2.0 - Pro Features
- Firmware-Update über Client
- Multi-Device-Support
- Remote-Node-Verwaltung
- Erweiterte Statistiken
- Mehrsprachigkeit

---

## Legende

- ✨ **Hinzugefügt** - Neue Features
- 🐛 **Behoben** - Bug-Fixes
- 🔄 **Geändert** - Änderungen an bestehenden Features
- ⚠️ **Veraltet** - Bald zu entfernende Features
- 🗑️ **Entfernt** - Entfernte Features
- 🔒 **Sicherheit** - Sicherheits-relevante Änderungen
- 📝 **Dokumentation** - Dokumentations-Änderungen

---

**Projekt**: Meshtastic Windows Client
**Lizenz**: GNU General Public License v3.0 (GPL-3.0)
**Website**: Meshhessen.de
**Entwickelt mit**: Claude AI
