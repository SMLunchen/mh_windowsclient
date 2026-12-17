# 📖 Glossar — Meshtastic-Begriffe kurz erklärt

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/glossary/)

**SNR (Signal-Rausch-Abstand, dB)**
: Wie weit das Nutzsignal über dem Rauschen liegt. LoRa dekodiert dank Spreizung auch Signale *unter* dem Rauschen, je nach Spreizfaktor des Modem-Presets nominell bis −7,5 dB (SF7) oder bis −20 dB (SF12). Ein SNR-Wert sagt deshalb erst zusammen mit dem Preset etwas: Bewertet wird die Reserve über der Dekodiergrenze, ab 10 dB gut, unter 5 dB grenzwertig (siehe [Messwerte](messwerte.md#snr-signal-rausch-abstand)).

**RSSI (Received Signal Strength Indicator, dBm)**
: Der vom Funkchip gemeldete Empfangspegel eines Pakets. Je nach Funkchip und Messverfahren gehen Rauschen und Störungen in den Wert ein. Typische LoRa-Werte liegen zwischen ≈ −60 dBm (sehr nah/stark) und ≈ −120 dBm; wo die Empfangsgrenze liegt, hängt von Bandbreite, Spreizfaktor und Empfänger ab. Ein hoher RSSI allein heißt noch nicht guter Empfang, erst RSSI und SNR zusammen ergeben das Bild.

**Noise Floor (dBm)**
: Grundrauschen am Empfänger (Umgebungsstörungen + Empfängerrauschen). Als grobe Orientierung gilt RSSI ≈ Noise Floor + SNR. Das stimmt nur, wenn der RSSI wirklich den Pegel des Nutzsignals wiedergibt und das Grundrauschen vergleichbar gemessen wurde. Bei Signalen unter dem Rauschen trifft das je nach Funkchip nicht zu, und beide Werte stammen nicht aus demselben Augenblick. Neuere Firmware meldet ihn in den LocalStats.

**Hop**
: Eine Weiterleitung durch einen Relay-Node (Meshtastic-Zählweise: **direkt = 0 Hops**). Jeder Hop erhöht Latenz und Airtime-Verbrauch. Das Hop-Limit (Standard 3, max. 7) begrenzt die Zahl der Weiterleitungen, nicht unmittelbar die Entfernung: Drei Hops können 5 km oder 150 km überbrücken. Nicht verwechseln mit der Zahl der Funkstrecken:

    | Verbindung | Hops (Relay-Weiterleitungen) | Funkstrecken |
    |---|---|---|
    | A → B | 0 | 1 |
    | A → R1 → B | 1 | 2 |
    | A → R1 → R2 → B | 2 | 3 |

**Airtime**
: Die Zeit, die eine Aussendung den Funkkanal belegt. Gemeinschaftsressource: Je länger das Modem-Preset und je mehr Pakete/Hops, desto weniger Kapazität bleibt für alle anderen.

**Channel Utilization (Kanalauslastung, %)**
: Anteil der letzten Minute, in dem der **physische Funkkanal** aus Sicht des meldenden Funkgeräts belegt war: eigene Aussendungen, gültig empfangene Pakete und fehlerhafte Empfänge. Die Firmware rechnet ihn aus der Dauer der Pakete, die ihr Funkgerät gesendet und erkannt hat. Es ist keine durchgehende Messung des Spektrums: Ein Störer, der nur rauscht, hebt den Wert nicht an. Der Wert gilt für die Frequenz, nicht für einen einzelnen Meshtastic-Kanal; alle Kanäle mit denselben Funkeinstellungen teilen sich die Kapazität. Ab 25 % hält die Firmware Telemetrie- und Positionspakete zurück, darüber kollidieren zunehmend Pakete.

**Modem-Preset (z. B. Short Slow, Long Fast)**
: Kombination aus Bandbreite, Spreizfaktor und Coderate (Fehlerkorrektur). „Short"-Presets = höhere Datenrate, kürzere Airtime, weniger Reichweite; „Long"-Presets umgekehrt. Alle Nodes eines Meshes müssen dasselbe Preset nutzen, ein Wechsel geht deshalb nur gemeinsam.

**MQTT**
: Protokoll, über das Gateways Pakete an einen Broker geben und von dort zurück ins Mesh. Meist verbindet es Mesh-Inseln über das Internet; ein Broker im eigenen Netz ohne Internet funktioniert genauso. Praktisch für Reichweite, aber ein „Nachbar via MQTT" ist kein Funk-Nachbar. Der Client kennzeichnet MQTT-Strecken deshalb getrennt.

**Direct Neighbors / echte HF-Nachbarn**
: Nodes, die nachweislich *direkt über Funk* gehört wurden (0 Hops, kein MQTT) — belegt durch eigenen Direktempfang, Traceroute-Teilstrecken oder NeighborInfo-Pakete. Jeder Beleg hat ein Alter: Die beiden Richtungen einer Strecke können zu verschiedenen Zeiten gemessen sein, die Tabelle nennt deshalb je Richtung Zeitpunkt und Quelle.

**NeighborInfo**
: Paket-Typ, mit dem ein Node selbst meldet, wen er direkt hört — eine der drei Beweisquellen für echte HF-Nachbarn. Das Paket nennt Node und SNR, aber nicht, wann der Node den Nachbarn gehört hat. Der Client zeigt deshalb den Zeitpunkt der Meldung und nennt ihn „gemeldet“, nicht „gemessen“.

**Traceroute**
: Diagnose-Anfrage, die den Pfad zu einem Ziel-Node aufzeichnet, auf dem Hin- und dem Rückweg. Stationen auf dem Weg tragen sich mit dem SNR ein, mit dem sie den vorherigen Hop gehört haben. Nicht jede Station kann oder muss sich eintragen: Unbekannte Hops und Teilstrecken ohne Messwert sind möglich. Bleibt die Antwort aus, heißt das nicht, dass die Anfrage das Ziel nicht erreicht hat.

**PKI (Public-Key-Infrastruktur)**
: Schlüsselpaare (X25519) für verschlüsselte Direktnachrichten und Admin-Zugriff. Der Client entschlüsselt PKI-DMs client-seitig (AES-256-CCM) und verwaltet bekannte Public Keys in `node_keys.csv`.

**NodeDB**
: Die Node-Datenbank eines Geräts: die Nodes, die das Gerät **aktuell verwaltet**, mit Namen, Position und Telemetrie-Ständen. Der Speicher ist begrenzt; ist er voll, verdrängt ein neuer Node den am längsten nicht gehörten. Der Client lädt die NodeDB beim Verbinden, reichert sie mit eigener Telemetrie-Historie an und hält Namen und Schlüssel verdrängter Nodes in seinem eigenen Speicher.

**LocalStats**
: Statistik-Telemetrie der Firmware über ihr eigenes Funkgerät: Noise Floor, RX gesamt/fehlerhaft/Duplikate, TX/Relay-Zähler, Nodes online. Die Firmware meldet sie alle 15 Minuten; der Client ruft sie zusätzlich alle fünf Minuten vom eigenen Node ab, ohne Sendezeit zu verbrauchen. Die Zähler laufen seit dem Start des Funkgeräts. Der Client wertet den Zuwachs zwischen zwei Meldungen aus und lässt ein Paar aus, wenn dazwischen ein Neustart lag. Grundlage für Raten (Pakete/h), die Funk-Overlays und die LED „Funk“.

**Fehlerhafte Pakete (RX bad)**
: Empfangene Pakete, die die Firmware als fehlerhaft zählt, als Anteil aller empfangenen: Prüfsummenfehler, beschädigte Paketköpfe und Pakete, die gegen das Protokoll verstoßen. Kollisionen und Störungen treiben den Anteil hoch. In unseren Langzeitmessungen lagen auch gut funktionierende Standorte um 20 %, das ist ein Erfahrungswert und standortabhängig; die LED „Funk“ wird über 30 % gelb.

**Verworfene Sendungen (TX dropped)**
: Pakete, die die Firmware verworfen hat, weil ihre Sendewarteschlange voll war. Ein Zeichen für Überlastung, vor allem bei Weiterleitern in einem vollen Kanal. Der Client wertet, was im aktuellen Fenster dazukam, nicht den Zählerstand seit dem Start.

**Dekodiergrenze (SNR-Limit)**
: Der SNR, unter dem ein LoRa-Empfänger ein Signal in der Regel nicht mehr lesen kann. Es ist ein nomineller Wert und keine harte Grenze: Knapp darüber gehen schon Pakete verloren, knapp darunter kommen einzelne noch an. Sie hängt vom Spreizfaktor des Modem-Presets ab: −7,5 dB bei SF7, −10 dB bei SF8 (ShortSlow), −17,5 dB bei SF11 (LongFast), −20 dB bei SF12. Die Reserve darüber bestimmt die Hop-Kosten.

**Duty-Cycle**
: Gesetzliche Obergrenze der eigenen Sendezeit je Stunde. Im Frequenzbereich, den Meshtastic in der Region EU_868 nutzt (869,4 bis 869,65 MHz), sind es 10 %; andere Teilbänder um 868 MHz haben andere Grenzen. Ab der Hälfte hält die Firmware Telemetrie- und Positionspakete zurück; die LED „Funk“ wird dann gelb.

**Mesh Health**
: Gesamtwert 0–100 % aus sechs Teilen: Hop-Kosten, Wegwechsel, Empfangsrate, Kanalauslastung, Funkgerät und eigene Sendezeit. Er beschreibt die Funkumgebung, die der verbundene Node beobachtet, nicht das ganze Mesh. Daneben steht die Datenabdeckung: der Anteil des Werts, für den Messdaten vorliegen. Kritische Einzelzustände nennt der Client getrennt, und die LED ist nie besser als sie: Empfangsausfall, Sendezeit an der Duty-Cycle-Grenze, überlaufende Sendewarteschlange. Einzelheiten unter [Messwerte](messwerte.md).

**Regelmäßiger Nachbar**
: Ein Node, den der Client in den letzten 30 Tagen an mindestens drei Tagen direkt gehört hat und an mindestens 60 % der Tage, an denen er aufgezeichnet hat. Nur für solche Nachbarn meldet der Client „seltener gehört“ oder „Funkkontakt verloren“ (siehe [Messwerte](messwerte.md#erreichbarkeit-der-nachbarn)).

**Mesh Observatory**
: Fenster hinter dem Mesh-Health-Wert der Kopfzeile: die beobachteten Funkstrecken auf der Karte, kritische Nodes, Handlungsbedarf und eine Ausfallsimulation. Es zeigt, was beobachtet wurde; eine fehlende Strecke ist nicht bewiesen abwesend. Einzelheiten unter [Telemetrie](telemetrie.md#mesh-observatory).

**Tragender Node**
: Ein Node, über den ein größerer Teil der Verbindungen im Mesh läuft: Ohne ihn erreichen sich mindestens 3 % der Node-Paare nicht mehr mit dem gewählten Hop-Limit, voreingestellt 3. Anders als bei einem kritischen Node wird dabei meist niemand ganz abgetrennt, die Wege werden nur zu lang. Typisch für Router auf Bergen. Das Mesh Observatory führt sie in der Ebene „Kritische Infrastruktur“.

**precision_bits (Positions-Genauigkeit)**
: Meshtastic kann Positionen bewusst vergröbert senden (z. B. 13 Bit ≈ ±2,9 km). Der Client zeigt und verrechnet diese Unschärfe (etwa bei der Standort-Schätzung).

**Fresnel-Zone**
: Ellipsenförmiger Raum um die Sichtlinie einer Funkstrecke, der für sauberen Empfang weitgehend frei sein muss (Faustregel: 60 % der 1. Zone). Ragt Gelände hinein, entsteht Zusatzdämpfung — das Höhenprofil des Clients zeigt genau das.
