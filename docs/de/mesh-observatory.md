# 🔭 Mesh Observatory

[← Handbuch-Übersicht](../index.md) · [🇬🇧 English version](https://meshhessenclient.de/handbuch/en/mesh-observatory/)

Das Mesh Observatory ist ein eigenes Fenster für den Zustand des Meshes, so weit es beobachtet wurde. [Mesh Health](telemetrie.md) beschreibt deine eigene Station. Das Observatory zeigt dazu die Struktur und beantwortet drei Fragen:

* **Wie hängt das Mesh zusammen?** Wer hört wen, über welche Strecken, mit wie viel Reserve
* **Wo sind die Schwachpunkte?** Welche Nodes tragen andere, was passiert bei einem Ausfall, wo fehlt Beobachtung
* **Wo hilft ein neuer Node?** Was ein geplanter Standort erreichen würde und welche Standorte zwei Nodes verbinden

Der Client sendet für das Observatory nichts von selbst. Ein Traceroute und eine Positionsanfrage gehen nur auf deinen Klick hinaus. Alles andere ist Auswertung dessen, was schon aufgezeichnet ist.

<img alt="Meshhessen Client – Mesh Observatory mit Kennzahlen, Karte der Funkstrecken, Handlungsbedarf und einem gewählten Router mit seinen bekannten Strecken" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/mesh-observatory.png" />

## Öffnen und Aufbau

Ein Klick auf **Mesh Health** in der Kopfzeile des Hauptfensters öffnet das Observatory. Das Fenster hat sechs Bereiche:

| Bereich | Inhalt |
|---|---|
| **Kopf** | **Zeitraum** der Auswertung: 24 Stunden, 7, 30 oder 90 Tage. **Hop-Limit** von 3 bis 7 für die Rechnungen zu tragenden Nodes und Ausfällen. **Alles zeigen** stellt die Karte auf das ganze Mesh, **Aktualisieren** wertet neu aus |
| **Kennzahlen** | Fünf Kacheln, siehe unten |
| **Ebenen** | Vier Knöpfe über der Karte: Topologie, Kritische Infrastruktur, Funkversorgung, Planung |
| **Karte** | Die Nodes und Strecken über der eingestellten Rasterkarte |
| **Handlungsbedarf** und **Auswahl** | Rechts: oben die Befunde, unten alles zum gewählten Node oder zur laufenden Planung |
| **Fuß** | Schalter für die Daten der Hessen-Karte, die Legende und der Stand der Auswertung |

**Die Kennzahlen:**

* **Mesh Health** der eigenen Station mit ihrer Datenabdeckung
* **Gehörte Nodes**, getrennt nach Funk und nur MQTT, dazu die Nodes, die nur die Hessen-Karte kennt
* **Topologie-Abdeckung:** der Anteil der gehörten Nodes, für die mindestens eine Funkstrecke bekannt ist. Über den Rest können die Strukturwerte nichts sagen
* **Funkstrecken**, davon in beide Richtungen belegt
* **Kritische Nodes**, getrennt in belegt und offen, dazu die Zahl der tragenden Nodes. Ein Klick auf die Kachel zeigt sie auf der Karte

**Die Karte bedienen:** Das Mausrad zoomt, Ziehen verschiebt, ein Klick wählt einen Node. **Strg+Klick** wählt weitere Nodes dazu oder nimmt sie wieder heraus.

**Was die Zeichen bedeuten:**

| Zeichen | Bedeutung |
|---|---|
| Grüner Punkt | Dein Node |
| Blauer Punkt | Über Funk gehört |
| Oranger Punkt | Nur über MQTT gehört |
| Grauer Punkt | Nur aus der Hessen-Karte bekannt, nie selbst gehört |
| Kurzer Strich am Punkt | Richtantenne und ihre Hauptrichtung |
| Roter Ring | Kritischer Node, belegt |
| Gelber gestrichelter Ring | Kritischer Node, offen |
| Violetter Ring | Tragender Node |
| Durchgezogene Linie | Beobachtete Strecke, die Farbe folgt der SNR-Reserve ihrer schwächeren Richtung |
| Gestrichelte Linie | Strecke, die nur die Hessen-Karte kennt |
| Grüne und gelbe Fläche | Berechnete Funkversorgung: plausibel und möglich |

## Woher die Daten kommen

Eine Strecke entsteht aus drei Quellen: eigenem Direktempfang, einer Teilstrecke eines Traceroutes oder einem NeighborInfo-Paket mit SNR. Was nie beobachtet wurde, fehlt im Bild. Das heißt nicht, dass es fehlt. Dieser Satz steht auch oben im Fenster, und alle Befunde achten darauf.

Eine einzelne Station sieht nur einen Teil der Strecken. Auf Wunsch nimmt das Observatory deshalb die Daten der Hessen-Karte dazu, siehe [Daten der Hessen-Karte](#daten-der-hessen-karte-auf-wunsch). Ohne sie bleibt das Bild auf die eigenen Aufzeichnungen beschränkt.

Gerechnet wird so, wie Meshtastic flutet: Jeder Node leitet weiter, außer in der Rolle Client Mute. Eine Strecke gilt als in beide Richtungen nutzbar, auch wenn nur eine Richtung beobachtet wurde, denn eine fehlende Gegenrichtung ist meist nur eine fehlende Meldung.

## Handlungsbedarf

Die Liste rechts oben ist nach Dringlichkeit sortiert. Sie übernimmt, was Mesh Health meldet, und ergänzt Befunde aus der Struktur. Ein Klick auf einen Eintrag zeigt die betroffenen Nodes auf der Karte.

| Befund | Was er sagt |
|---|---|
| **Funkkontakt zu … verloren** | Ein regelmäßiger Nachbar wird nicht mehr direkt gehört |
| **… ist nur noch über andere Nodes erreichbar** | Derselbe Nachbar hat auf einen Traceroute geantwortet: Der Node läuft, nur die direkte Strecke fehlt. Aus der Warnung wird ein Hinweis |
| **Alle Nachbarn werden seltener gehört** | Ein gemeinsamer Rückgang spricht für eine gemeinsame Ursache: die eigene Seite mit Antenne, Kabel und Standort oder eine Störquelle. Ein Hinweis, keine Diagnose |
| **… ist der einzige bekannte Funknachbar deines Nodes** | Dein Zugang zum Mesh hängt an einem Node |
| **N Nodes hängen an diesem Node** | Ein kritischer Node, belegt. Ein zweiter Funkweg oder eine sichere Stromversorgung lohnt hier |
| **N Nodes nur über diesen Node beobachtet** | Ein kritischer Node, offen. Der Eintrag bietet den Traceroute an, der die Frage klärt |
| **… trägt X % der Verbindungen im Mesh** | Ein tragender Node ab 10 % |
| **Gruppen ohne bekannten Funkweg zu dir** | Nodes, die sich untereinander hören, zu denen aber kein Weg von deinem Node beobachtet wurde |
| **Nodes liegen hinter dem Hop-Limit** | Über die bekannten Strecken wären mehr Weiterleitungen nötig, als dein Node erlaubt |
| **Nodes kamen nur über MQTT an** | Für sie ist kein Funkweg zu dir belegt |
| **Nur N von M gehörten Nodes haben eine bekannte Funkstrecke** | Die Strukturwerte sprechen nur über diesen Teil. Traceroutes zu einzelnen Nodes oder die Daten der Hessen-Karte füllen die Lücken |
| **Dein eigener Node hat keine Position** | Seine Funkstrecken fehlen auf der Karte. Der Eintrag bietet **Standort setzen** an |

Schlägt ein Eintrag einen Traceroute vor und du löst ihn aus, steht dort statt des Knopfs sofort der Stand: läuft, beantwortet oder ohne Antwort. Das gilt 24 Stunden lang.

## Einen Node ansehen

Ein Klick auf einen Node füllt das Feld **Auswahl**:

* Name, Kennung, Rolle und wie der Node gehört wurde
* Genauigkeit der Position. Koordinaten stehen dort nicht
* Was der Node trägt, falls er zu den tragenden Nodes zählt
* Die eingetragene Antenne: Art, Gewinn, Höhe, bei Richtantennen Öffnungswinkel und Richtung
* Die Zahl der Weiterleitungen bis zu deinem Node
* **Bekannte Strecken:** jede Strecke mit Richtung, SNR, Quelle und Alter

Darunter stehen die Knöpfe:

| Knopf | Wirkung |
|---|---|
| **Node-Info** | Öffnet das Node-Info-Fenster |
| **Traceroute** | Öffnet den Traceroute zu diesem Node |
| **Ausfall simulieren** | Nimmt den Node aus dem Netz, siehe [Ausfall simulieren](#ausfall-simulieren) |
| **Standort setzen** | Setzt den Standort von Hand, siehe [Nodes ohne Position](#nodes-ohne-position) |
| **Antenne eintragen …** | Trägt Höhe und Gewinn ein, siehe [Antennendaten](#antennendaten) |
| **Position anfragen** | Nur bei Nodes ohne Position: schickt eine einzelne Anfrage über Funk |

Sind mehrere Nodes gewählt, listet das Feld sie auf und bietet **Gemeinsamen Ausfall simulieren** und **Auswahl aufheben** an, bei genau zwei Nodes auch **Verbindung planen**.

Stehen mehrere Nodes auf genau demselben Punkt, fragt der Klick zuerst, welcher gemeint ist. Das kommt oft vor: Eine verringerte Positionsgenauigkeit setzt alle Nodes eines Rasterfelds auf dieselben Koordinaten. Auf der Karte trägt der Punkt dann einen Namen und die Zahl der weiteren Nodes, etwa „MHR7 +2“. Oben liegt der gewählte Node, sonst ein kritischer, sonst der mit den meisten Strecken.

## Ebene Topologie

Die Grundansicht: alle beobachteten Funkstrecken mit SNR-Reserve, Richtung und Alter. Hier siehst du, wo das Mesh dicht ist und wo es an einzelnen Strecken hängt. Ist ein Node gewählt, treten seine Strecken hervor, der Rest wird blass.

## Ebene Kritische Infrastruktur

Die Ebene zeigt, an welchen Nodes das Mesh hängt. Du erreichst sie über den Knopf oder mit einem Klick auf die Kachel **Kritische Nodes**.

<img alt="Meshhessen Client – Ebene Kritische Infrastruktur: kritische Nodes mit ihren abhängigen Flächen, violette Ringe an tragenden Nodes und rechts die Liste der kritischen Nodes" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-critical.png" />

* Zu jedem kritischen Node steht die Fläche, die an ihm hängt, und daneben die Zahl der abhängigen Nodes. Rot und durchgezogen heißt belegt, gelb und gestrichelt heißt offen
* Jeder Node gehört nur zu einer Fläche: Liegt ein kritischer Node hinter einem anderen, zählen seine Nodes für den näheren. Die Zahl nennt trotzdem die ganze Abhängigkeit
* Hängt fast alles, was du siehst, an einem einzigen Node, ist das dein eigener Zugang zum Mesh. Er behält Ring und Zahl, bekommt aber keine Fläche
* Violette Ringe markieren die tragenden Nodes mit ihrem Anteil. Ein Node in einer Router-Rolle unter der Schwelle trägt einen dünnen gepunkteten Ring
* Das Feld **Auswahl** listet erst die kritischen Nodes, die belegten zuerst, und darunter die tragenden. Ein Klick auf einen Eintrag spielt dessen Ausfall durch

### Kritisch, belegt, offen

| Begriff | Bedeutung |
|---|---|
| **Kritischer Node** | Fällt er aus, verlieren mindestens zwei andere Nodes ihren bekannten Funkweg. Ein einzelnes Blatt hinter einem Node ist der Rand des Meshes und kein Schwachpunkt |
| **Belegt** | Mindestens die Hälfte der abhängigen Nodes meldet ihre Nachbarn selbst und nennt keinen anderen Weg. Dann sagt die fehlende Alternative etwas |
| **Offen** | Wer die abhängigen Nodes sonst noch hört, wurde nie gemeldet. Ein Traceroute liefert nur den einen Weg, den ein Paket nahm. Der Eintrag bietet deshalb den Traceroute an, der die Frage klärt |

### Tragende Nodes

Kritisch und tragend sind zwei verschiedene Dinge. Kritisch ist ein Node, an dem andere ganz hängen. In einem dichten Mesh trifft das auf die Router auf den Bergen oft nicht zu, denn es bleibt fast immer irgendein Weg. Trotzdem tragen sie das Netz: Ohne sie braucht ein Paket mehr Weiterleitungen, als das Hop-Limit erlaubt, und kommt nicht mehr an. Das misst das Observatory gesondert.

<img alt="Meshhessen Client – Liste der tragenden Nodes mit ihrem Anteil an den Verbindungen und ihrer Rolle" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-load-bearing.png" />

* **Was ein Node trägt:** Der Client zählt alle Node-Paare, die sich innerhalb des Hop-Limits erreichen, und zählt noch einmal ohne den Node. Der Anteil der Paare, die dann nicht mehr zusammenkommen, ist das, was er trägt
* **Tragend** heißt ein Node ab 3 % der Verbindungen. Ab 10 % steht er als Warnung im Handlungsbedarf. Betrachtet werden Gruppen ab zwölf Nodes
* **Hop-Limit:** Gerechnet wird mit dem Wert, den du oben im Fenster wählst, von 3 bis 7. Voreingestellt ist 3, die Voreinstellung der Firmware, denn das Hop-Limit der anderen Nodes kennt der Client nicht. Dein eigenes Hop-Limit sagt darüber nichts: Mit 7 ist jeder Umweg erlaubt, und kaum ein Node trägt noch etwas. Die Auswahl zeigt, wie sich das Bild mit jedem weiteren Hop ändert
* **Router-Rollen:** Nodes in den Rollen Router, Router Late und Repeater stehen immer in der Liste, mit dem, was sie tragen. Ihr Betreiber hat sie als Infrastruktur eingerichtet: Sie leiten jedes Paket weiter, während jede andere Rolle ihre Weiterleitung verwirft, sobald sie eine fremde hört. Client Base tut das nur für seine Favoriten und zählt hier nicht als Router. Die Rolle allein macht einen Node nicht tragend, und ein tragender Node muss kein Router sein
* Die Schwelle von 3 % ist am hessischen Mesh gewählt und damit ein Startwert

### Ausfall simulieren

**Ausfall simulieren** nimmt den gewählten Node aus dem Netz und zeigt die Folge. Gesendet wird dabei nichts.

<img alt="Meshhessen Client – simulierter Ausfall eines Routers: rot die Nodes ohne bekannten Funkweg, gelb die Nodes hinter dem Hop-Limit, rechts das Ergebnis in Worten" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-failure.png" />

1. Wähle einen Node und drücke **Ausfall simulieren**. In der Ebene Kritische Infrastruktur reicht ein Klick auf einen kritischen Node
2. **Rot** sind die Nodes, die ihren bekannten Funkweg verlieren. Ihr Bereich ist rot schraffiert mit fester Kante
3. **Gelb** sind die Nodes, die verbunden bleiben, aber nur noch über mehr Weiterleitungen, als das gewählte Hop-Limit erlaubt. Ihr Bereich ist gestrichelt
4. Das Feld **Auswahl** nennt die Zahlen, die betroffenen Nodes und ob das Ergebnis belegt ist
5. **Simulation beenden** stellt das Bild wieder her

* **Hop-Limit:** Stell oben ein anderes Hop-Limit ein und sieh, wie sich der gelbe Bereich ändert
* **Der eigene Node** lässt sich ebenfalls ausfallen lassen. Gesehen wird dann vom bestverbundenen Node aus, der bleibt
* **Mehrere Nodes:** Mit Strg+Klick gewählte Nodes fallen über **Gemeinsamen Ausfall simulieren** zusammen aus. Das zeigt, was zwei Nodes gemeinsam tragen, auch wenn jeder für sich ersetzbar ist

## Ebene Funkversorgung

Die Ebene zeigt die **berechnete** Versorgung eines Nodes als Fläche und daneben seine **gemessenen** Strecken als Linien. Beides steht getrennt da: Die Fläche ist eine Rechnung, die Linien sind Beobachtung.

<img alt="Meshhessen Client – berechnete Funkversorgung eines Routers auf einem Berg: grüne Fläche plausibel, gelbe Fläche möglich, dazu die gemessenen Strecken als Linien" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-coverage.png" />

* Die Ebene beginnt mit deinem eigenen Node. Ein Klick wählt einen anderen, Strg+Klick mehrere für eine gemeinsame Fläche
* Grün heißt plausibel, gelb möglich. Beide Bereiche haben eine Linie als Kante
* Zum Rand der Rechnung hin blendet die Fläche aus: Dort endet die Rechnung, nicht das Signal. Gerechnet wird bis kurz hinter den fernsten Partner eines Nodes, mindestens 30 und höchstens 110 km
* Das Feld **Auswahl** nennt die Flächen in km², die Antenne, mit der gerechnet wurde, und was der Client an Messungen ausgerichtet hat

### Drei Klassen statt eines Pegels

Funkversorgung und Planung rechnen mit Entfernung und Gelände. Das Modell ist an den beobachteten Strecken des hessischen Meshes geprüft: Es ordnet echte Strecken zuverlässig vor andere Paare ein, den SNR einer Strecke kann es nicht vorhersagen. Das Ergebnis ist deshalb eine von drei Klassen und nie ein Pegel:

| Klasse | Bedeutung |
|---|---|
| **plausibel** | In diesem Bereich liegt die Hälfte aller beobachteten Strecken, aber nur jedes zwölfte Node-Paar |
| **möglich** | Strecken kommen hier vor, sind aber deutlich seltener |
| **unwahrscheinlich** | Hier wurde nur etwa jedes hundertste Paar beobachtet |

### Ausrichtung an Messungen

Hat ein Node mindestens drei gemessene Strecken zu Nodes mit genauer Position, richtet der Client seine Fläche daran aus und sagt, was er getan hat.

* **Zuerst die Standorthöhe:** Eine vergröberte Position setzt den Node irgendwo in sein Raster, oft an einen Hang unterhalb des echten Standorts, und das Modell sieht dann in jeder Strecke einen Berg. Erklärt eine höhere Antenne die Strecken um mindestens 6 dB besser, rechnet der Client mit der niedrigsten Höhe, die dafür reicht, bis 130 m
* **Danach die Reichweite:** Liegt die bessere Hälfte der Strecken immer noch jenseits von „plausibel“, verschiebt er die Fläche um diesen Betrag, höchstens um 12 dB
* Schlechter als das Modell wird ein Node dadurch nie gerechnet

### Richtantennen

Ist eine Antenne als Richtantenne mit Öffnungswinkel und Ausrichtung eingetragen, gilt ihr Gewinn nur in der Hauptrichtung voll. Ein gewählter Node zeigt seinen Sektor als Keil auf der Karte.

<img alt="Meshhessen Client – Funkversorgung eines Nodes mit Richtantenne: der Keil zeigt Öffnungswinkel und Ausrichtung, die Fläche reicht in der Hauptrichtung am weitesten" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-directional.png" />

* Zur Seite fällt der Gewinn ab: beim halben Öffnungswinkel um 3 dB, beim ganzen um 12 dB
* Nach hinten rechnet der Client je nach Öffnungswinkel mit 15 bis 25 dB weniger: 15 dB ab 90°, 25 dB bei 30° und schmaler
* Das gilt für die Fläche, für die Strecken der Planung und für die Ausrichtung an Messungen, an beiden Enden einer Strecke
* Zeigt die Antenne eines geplanten Nodes gegen einen Hang, sagt das Ergebnis das dazu. Die Fläche folgt dann nicht dem Keil
* Nebenkeulen und der Einfluss von Mast oder Wand stecken nicht in zwei Zahlen. Fehlt die Ausrichtung, rechnet der Client rundum

## Ebene Planung

Die Planung beantwortet zwei Fragen: Was bringt ein Node an diesem Standort? Und welche Standorte verbinden zwei Nodes? Ein Band über der Karte nennt jeweils den nächsten Schritt. Gesendet wird nichts, geplante Nodes existieren nur in diesem Fenster.

### Einen Node planen

<img alt="Meshhessen Client – Ebene Planung: geplanter Node mit einer Antenne auf 22 m, berechneter Funkversorgung und Strecken zu den Nodes der Umgebung, rechts Antennenhöhe, Gewinn, Rolle, Sendeleistung, Kabel, Wald und Bebauung" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-planning.png" />

1. Wechsle in die Ebene **Planung**
2. Klicke auf die Karte. Dort steht jetzt der geplante Node mit seiner Fläche und den gerechneten Strecken
3. Stelle rechts ein, was du aufhängen willst. Jede Änderung rechnet neu
4. Lies das Ergebnis im Feld darunter

| Einstellung | Auswahl | Hinweis |
|---|---|---|
| **Antennenhöhe über Grund** | 2 bis 40 m, voreingestellt 2 m | Ein Node im Gelände hängt selten höher. Ab 20 m gilt die Antenne als über den Baumkronen |
| **Antennengewinn** | 2, 3, 5, 8, 10 oder 13 dBi, voreingestellt 2 dBi | 2 bis 3 dBi entsprechen einer üblichen Stabantenne |
| **Rolle** | Router, Client, Client Mute | Client Mute leitet nicht weiter und ändert deshalb nichts an der Erreichbarkeit anderer |
| **Richtantenne** | Öffnungswinkel 30, 45, 60, 90 oder 120°, Ausrichtung in 5°-Schritten | Der Keil auf der Karte zeigt den Sektor |
| **Sendeleistung** | 14, 17, 20, 22 oder 27 dBm, voreingestellt 22 dBm | Jedes dB verschiebt die Marge um ein dB |
| **Kabel** | 0, 1, 2, 3 oder 5 dB | Die Dämpfung zwischen Funkgerät und Antenne |
| **Wald aus der Karte einrechnen** | ein oder aus | Ausschalten etwa für eine Lichtung, die die Karte nicht kennt |
| **Bebauung aus der Karte einrechnen** | ein oder aus | Gebäude um den Standort schatten die Antenne ab, solange sie unter den Dächern liegt |

Unter den Einstellungen stehen die Koordinaten des Standorts. **Koordinaten kopieren** legt sie als Dezimalgrad in die Zwischenablage, **Planung entfernen** nimmt den Node wieder weg.

**Das Ergebnis** nennt:

<img alt="Meshhessen Client – Ergebnis eines geplanten Nodes: Zahl der plausiblen und möglichen Strecken, Flächen, Leistungsbilanz und die Strecken mit Entfernung, Klasse und Marge" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-planning-result.png" />

* Wie viele Strecken plausibel und wie viele möglich sind
* Wie viele Nodes von deinem Node aus **neu erreichbar** werden und welche Nodes dadurch **nicht mehr kritisch** sind. In diesen Vergleich gehen nur die plausiblen Strecken ein
* Die Flächen in km², ob am Standort Wald oder Bebauung zählt und die Leistungsbilanz
* Jede gerechnete Strecke mit Entfernung, Klasse und Marge. „Position grob“ markiert Gegenstellen, deren Position vergröbert ist
* Welches Gelände der Rechnung zugrunde lag

### Zwei Nodes verbinden

Du gibst zwei Nodes vor, der Client sucht die Ketten von Nodes, die beide verbinden würden. Er macht drei Vorschläge, wie ein Navi, wo der Korridor das hergibt.

<img alt="Meshhessen Client – geplante Verbindung zwischen zwei Nodes: Kette aus einem neuen Standort und einem bestehenden Node, die Funkversorgung der Kette als Fläche, rechts die Vorschläge" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-route.png" />

1. Drücke in der Ebene Planung **Zwei Nodes verbinden …**
2. Klicke den ersten Node an, danach den zweiten. Das Band über der Karte führt durch die zwei Klicks, **Esc** bricht ab
3. Der Client rechnet und zeigt die Vorschläge. Der erste ist gewählt und steht auf der Karte
4. Ein Klick auf einen anderen Vorschlag zeigt dessen Kette

Genauso geht es mit Strg+Klick auf zwei Nodes und **Verbindung planen**.

| Vorschlag | Was er bevorzugt |
|---|---|
| **Wenigste neue Nodes** | So wenige neue Standorte wie möglich, bestehende Nodes werden mitbenutzt |
| **Größte Marge** | Jede gerechnete Strecke mit möglichst viel Marge, für höchstens zwei Nodes mehr |
| **Ohne bestehende Nodes** | Eine eigene Kette, die auf keinen fremden Node angewiesen ist |
| **Andere Standorte** | Eine Ausweichroute, bis es drei Vorschläge sind |

<img alt="Meshhessen Client – Feld einer geplanten Verbindung: die beiden Enden mit ihrer Antenne, die Einstellungen der neuen Nodes und drei Vorschläge mit Zahl der neuen Nodes, Weiterleitungen, Länge und Marge" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-route-proposals.png" />

**Was im Feld steht:**

* **Oben die Verbindung:** die Luftlinie und wie das Modell die direkte Strecke einschätzt. Darunter die beiden Enden mit der Antenne, mit der gerechnet wird. Fehlt ein Eintrag, nimmt der Client 2 m und 2 dBi an und sagt das dazu. Ein Klick auf die Zeile führt zum Node, dort lässt sich die Antenne eintragen
* **Neue Nodes:** Antennenhöhe, Gewinn, Sendeleistung, Kabel und ob Wald und Bebauung zählen. Voreingestellt sind 2 m und 2 dBi. Eine Änderung rechnet die Verbindung neu. Dieselben Werte gelten für einen geplanten Einzelnode
* **Je Vorschlag:** die Zahl der neuen Nodes, die Weiterleitungen, die Gesamtlänge und die Marge der schwächsten gerechneten Strecke
* **Der gewählte Vorschlag** listet jede Strecke mit Länge, Klasse und Marge und jeden Standort mit Koordinaten und Geländehöhe. Beobachtete Strecken zwischen bestehenden Nodes stehen in Blau mit ihrem SNR. Bestehende Nodes der Kette tragen den Zusatz „besteht schon“
* **Koordinaten kopieren** nimmt die ganze Kette mit, von Ende zu Ende, neue Standorte und bestehende Nodes

**Auf der Karte:** Neue Standorte sind Rauten mit der Nummer aus der Liste. Gerechnete Strecken sind grün, wenn sie plausibel sind, und gelb, wenn sie nur möglich sind. Beobachtete Strecken sind blau. Die Funkversorgung aller Nodes zwischen den beiden Enden erscheint von selbst als Fläche, bestehende Nodes der Kette sind hervorgehoben.

**Gut zu wissen:**

* Eine geplante Verbindung bleibt stehen, bis du sie mit **Verbindungsplanung entfernen** wegnimmst. Ein Klick daneben führt nur zu ihr zurück
* Neue Standorte sind die höchsten Punkte eines Rasters über dem Korridor zwischen den beiden Nodes. Das ist eine Vorauswahl nach Gelände und Wald, kein geprüfter Bauplatz
* Zwischen bestehenden Nodes zählen nur beobachtete Strecken. Eine Strecke, die niemand gesehen hat, nimmt der Client nicht an
* Braucht ein Vorschlag mehr Weiterleitungen, als das gewählte Hop-Limit erlaubt, steht das dabei
* Gibt es keine Kette aus durchweg plausiblen Strecken, zeigt er Ketten mit Strecken der Klasse „möglich“ und sagt das dazu
* **So kommen die Ausweichrouten zustande:** Der Client sperrt, worüber die bisherigen Vorschläge laufen, und sucht erneut. Zuerst sperrt er nur die Umgebung ihrer neuen Standorte, danach auch die bestehenden Nodes, die sie benutzen. Findet sich so keine weitere plausible Kette, zeigt er eine mit Strecken der Klasse „möglich“ und kennzeichnet sie
* **Weniger als drei Vorschläge** gibt es nur, wenn im Korridor keine weitere Kette existiert, oder wenn schon die direkte Strecke trägt. Das Feld sagt dann, warum
* **Bebauung** zählt bei neuen Standorten nach der Flächenklasse der Karte: In Wohn- und Gewerbegebieten verliert ein Standort unter den Dächern bis 20 dB. Einzelne Gebäude rechnet der Client nur beim geplanten Einzelnode

### Marge und Leistungsbilanz

**Marge** heißt: dB über der Grenze, an der Strecken in der Praxis enden. Bei 0 dB kommt kaum noch eine Strecke zustande, ab +15 dB gilt sie als plausibel. Die Marge ist eine Schätzung, kein gemessener Pegel und keine Zusage.

* In die Marge gehen Sendeleistung und Kabeldämpfung der neuen Nodes ein, dazu die Antennengewinne und die Empfindlichkeit der Modem-Einstellung deines Nodes
* Eine Strecke muss in beide Richtungen tragen: Mehr Leistung an nur einem Ende hilft ihr nicht, weniger schadet
* Bestehende Nodes rechnet der Client mit 22 dBm, denn ihre Einstellung kennt er nicht
* Der Pfadverlust dahinter ist nicht der Freiraumwert eines Lehrbuchs. Der ließe auf Strecken, die es im beobachteten Mesh nicht gibt, noch Dutzende dB übrig. Die Marge steht deshalb auf dem Modell, das an beobachteten Strecken angepasst ist. Der Aufbau der Bilanz folgt dem [Meshtastic Site Planner](https://github.com/meshtastic/meshtastic-site-planner)

### Gelände, Wald und Bebauung

**Feines Gelände für die Planung.** Ein geplanter Node und eine geplante Verbindung rechnen mit dem feinsten Gelände, das der Kachelserver für das Gebiet hat. Das Ergebnis nennt die Quelle.

| Gelände | Gebiet | Art |
|---|---|---|
| **ATKIS-DGM1** | Hessen | Bodenmodell der Landesvermessung, der nackte Boden |
| **Copernicus, 30 m** | Deutschland, Österreich, Schweiz | Oberflächenmodell |
| **SRTM, 90 m** | wo beides fehlt, und für das bestehende Mesh | Oberflächenmodell |

Das bestehende Mesh bleibt beim 90-m-Raster: Bei vergröberten Positionen ändert feineres Gelände dort nichts, das hat eine Probe gezeigt. Für geplante Standorte dagegen schon: Von neun auf 90 m geplanten Ketten verloren fünf auf 30 m an Marge, zwei davon 15 und 19 dB.

**Wald zählt an geplanten Standorten.** Der Client liest aus der Vektorkarte, ob ein geplanter Standort im Wald steht.

* Liegt die Antenne unter 20 m, verliert sie je nach Richtung bis zu 29 dB: viel, wo es weit durch die Bäume geht, wenig zum nahen Waldrand hin
* Ab 20 m gilt sie als über den Baumkronen, der Abzug entfällt. Baumhöhen stehen nicht in der Karte, die 20 m sind eine Annahme
* Bei bestehenden Nodes zählt Wald nicht: Ihre Position ist oft vergröbert, und ihre Strecken sind gemessen

Das Bild zeigt denselben Standort im Wald zweimal: links mit der Antenne auf 12 m unter den Kronen, rechts auf 22 m darüber.

<img alt="Meshhessen Client – derselbe geplante Standort im Wald mit 12 m und mit 22 m Antennenhöhe: unter den Baumkronen bleibt eine kleine Fläche, darüber reicht die Funkversorgung weit" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-forest.png" />

**Bodenmodell und Wald.** Copernicus und SRTM sind Oberflächenmodelle, die Baumkronen stecken dort teilweise schon in der Höhe. Das Bodenmodell zeigt den nackten Boden. Damit ein bewaldeter Rücken darauf nicht zu niedrig zählt, setzt der Client auf dem Bodenmodell den Wald zwischen den Enden einer Strecke als 20 m Gelände obenauf. Im Umkreis von 400 m um ein Ende tut er das nicht: Dort zählt der Wald schon über den Abzug am Standort.

**Bebauung zählt an geplanten Standorten.** Steht ein geplanter Node zwischen Häusern, schatten sie die Antenne ab, solange sie unter den Dächern liegt. Der Client lädt dafür die Gebäude der Karte im Umkreis von 1 km um den Standort und rechnet je Richtung.

<img alt="Meshhessen Client – derselbe geplante Standort in einer Stadt mit 2 m und mit 30 m Antennenhöhe: unter den Dächern bleibt eine kleine Fläche, darüber reicht die Funkversorgung bis zum Router auf dem Berg" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-buildings.png" />

Das Ergebnis sagt, womit gerechnet wurde:

<img alt="Meshhessen Client – Ergebnis eines geplanten Nodes zwischen Gebäuden: Abzug je Richtung, Zahl der freien Richtungen und der Anteil der Gebäude ohne eingetragene Höhe" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-buildings-result.png" />

* **Wie viel:** Gerechnet wird die Beugung über die Dachkante, die am höchsten in den Blick der Antenne ragt, höchstens 20 dB. In einer Stadt kommt ein Signal auch über Reflexionen und entlang der Straßen an, deshalb die Grenze
* **Je Richtung:** Über einen Platz, einen Fluss oder eine Straße hinweg ist der Weg frei. Ein Hochhaus, das schmaler ist als fünf Grad, verschattet nur seinen Anteil
* **Höhenwinkel:** Ein Dach zählt mit dem, was es über den Weg zur Gegenstelle ragt. Zu einem Node auf gleicher Höhe verdeckt die Häuserzeile in 300 m Entfernung den Horizont. Zu einem Router auf dem Berg liegt sie unter dem Weg
* **Auf einem Gebäude:** Liegt der Standort auf einem Grundriss, vergleicht der Client die Antennenhöhe mit der Gebäudehöhe. Darunter gilt die Antenne als rundum verschattet. Für eine Antenne auf dem Dach stellst du die Höhe über die Gebäudehöhe, das Ergebnis nennt sie
* **Gebäudehöhen** kommen aus OpenStreetMap, und dort fehlen sie oft: In der Wiesbadener Innenstadt hat nur etwa ein Sechstel der Gebäudefläche eine Höhe, im Frankfurter Bankenviertel die Hälfte. Für Gebäude ohne Höhe nimmt der Client die übliche Höhe der Gebäude ringsum, die eine haben, zwischen 9 und 22 m. Wo auch davon zu wenig da ist, gelten 9 m. Das Ergebnis nennt den Anteil und den Wert
* **Hang:** Wo das Bodenmodell vorliegt, also in Hessen, rechnet der Client die Geländehöhe unter den Gebäuden mit. Ein Standort am Hang sieht dann über die Dächer unter ihm hinweg
* **Ohne Gebäudedaten** rechnet der Client nach der Flächenklasse der Karte: 9 m Dachhöhe in Wohngebieten, 15 m in Gewerbe und Industrie. So rechnet auch die Verbindungsplanung
* **Bei bestehenden Nodes** zählt Bebauung nicht. Ihre Position ist oft vergröbert, ihre Strecken sind gemessen, und das Modell ist an Strecken von Nodes angepasst, die meist selbst in Orten stehen
* **Was fehlt:** Straßenschluchten, Reflexionen und die Dachform. Der Schalter **Bebauung aus der Karte einrechnen** nimmt die Bebauung heraus

## Nodes ohne Position

Nodes ohne bekannte Position stehen nicht auf der Karte. Ein Node neben einem Nachbarn sähe aus wie ein Standort, und viele davon machen die Karte unlesbar. In allen Auswertungen zählen sie weiter mit.

<img alt="Meshhessen Client – Liste der Nodes ohne Position und das Feld eines solchen Nodes mit den Knöpfen Position anfragen, Standort setzen und Antenne eintragen" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-unlocated.png" />

Der Hinweis **Nodes ohne Position · Liste zeigen** unten links in der Karte öffnet ihre Liste. Ein Klick auf einen Eintrag zeigt den Node. Dort gibt es drei Wege zu einer Position:

* **Position anfragen** schickt dem Node eine einzelne Anfrage über Funk, nur auf deinen Klick. Der Stand steht danach im Feld: angefragt, oder nach drei Minuten ohne Antwort. Ein Node antwortet nur, wenn er eine Position hat und sie auf dem Kanal freigibt. Kommt die Antwort, steht er kurz darauf auf der Karte
* **Online-Quelle einschalten:** Kennt die Hessen-Karte den Node, übernimmt der Client dessen Position von dort
* **Standort setzen**, wenn du weißt, wo er steht: Knopf drücken, auf die Karte klicken. Der gesetzte Standort gilt vor jeder gemeldeten Position und zählt als genau. Er wird nur lokal in der `telemetry.db` gespeichert und nirgends gesendet. **Gesetzten Standort entfernen** nimmt ihn zurück

Hat dein **eigener Node** keine Position, fehlen seine Funkstrecken auf der Karte. Der Handlungsbedarf nennt das und bietet **Standort setzen** an. Sonst nimmt das Observatory für den eigenen Node die Position, die das Gerät gerade meldet.

## Antennendaten

Antennenhöhe und Gewinn entscheiden mit über jede Rechnung. Der Client nimmt sie in dieser Reihenfolge:

1. Was du am Node eingetragen hast
2. Sonst den Eintrag der Hessen-Karte
3. Sonst 2 m und 2 dBi. Das ist ein Node im Gelände mit einer üblichen Stabantenne

Dieselbe Annahme gilt für die Gegenstelle der Funkversorgung. Bebauung zählt nur um einen geplanten Standort.

<img alt="Meshhessen Client – Antenne eintragen: Felder für Höhe über Grund und Gewinn am gewählten Node" src="https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/img/observatory-antenna-form.png" />

* **Antenne eintragen …** am gewählten Node öffnet zwei Felder: Höhe über Grund von 0 bis 300 m und Gewinn von −10 bis 30 dBi. **Speichern** übernimmt den Eintrag, **Eintrag entfernen** nimmt ihn zurück
* Der Eintrag gilt nur in diesem Client und geht vor dem der Karte. Art und Richtung einer Richtantenne kommen weiter von der Karte
* Die Hessen-Karte liefert Antennen für MQTT-Gateways und für Nodes, deren Besitzer sie dort eingetragen haben: Art, Gewinn, Höhe und Montageort, bei Richtantennen Öffnungswinkel und Ausrichtung
* **Deine neuen Nodes** stellst du in der Planung ein, nicht hier

## Daten der Hessen-Karte, auf Wunsch

Im Fuß des Fensters lässt sich eine Online-Quelle einschalten: die Knotendatei von map.meshhessen.de. Sie ist aus, bis du sie einschaltest, und der Client fragt vorher nach.

* **Reichweite:** Hessen, genauer alles, was die hessischen MQTT-Systeme erreicht. Für andere Regionen bringt sie nichts
* **Was geladen wird:** Namen, Rollen und Positionen der Nodes dort und die Liste „wer hört wen“ mit SNR. Die Strecken stammen aus NeighborInfo, Traceroutes und direktem Empfang an einem Gateway. Dazu kommt die Antennenliste der Karte, eine einzige Abfrage je Abruf. Ein neuer oder geänderter Eintrag kommt so mit dem nächsten Laden an
* **Was gesendet wird:** nichts außer der Abfrage selbst, etwa alle 30 Minuten. Der Client verbindet sich nicht mit MQTT. **Jetzt laden** holt die Daten sofort
* **Wo es landet:** in eigenen Tabellen der `telemetry.db`, bis 90 Tage nach der letzten Sichtung. Die Daten erscheinen nur im Observatory. „Direktverbindung“, die echten HF-Nachbarn und die Netz-LEDs bleiben bei den eigenen Aufzeichnungen
* **Auf der Karte:** Strecken, die nur die Online-Quelle kennt, sind gestrichelt. Nodes, die der Client nie selbst gehört hat, sind grau
* **Ausschalten:** beendet das Laden und blendet die Kartendaten aus. Gelöscht wird dabei nichts: Beim nächsten Einschalten sind sie sofort wieder da, samt der gesammelten Historie, und der Client fragt nicht noch einmal
* **Löschen** ist ein eigener Knopf: **Gespeicherte Kartendaten löschen …** erscheint, solange die Quelle aus ist, und fragt vorher nach

## Grenzen

* **Beobachtet ist nicht vollständig.** Eine fehlende Strecke heißt nur, dass sie niemand gemeldet hat. Deshalb trennt das Fenster belegt von offen
* **Vergröberte Positionen** sind die größte Fehlerquelle der Rechnung. Ab etwa 1,5 km Unschärfe zählt praktisch nur noch die Entfernung. Die Planung nennt, wie viele Nodes das betrifft
* **Bebauung und Wald** zählen nur an geplanten Standorten. Gebäudehöhen fehlen in der Karte oft und sind dann geschätzt
* **Ohne Geländedaten** für das Gebiet rechnet der Client nur mit der Entfernung und sagt das dazu
* **Klassen und Marge** sind Schätzungen aus einem Modell, das Strecken gut einordnet. Einen Pegel verspricht es nicht
* **Standorte der Verbindungsplanung** sind eine Vorauswahl. Ob dort ein Mast stehen darf und Strom liegt, weiß die Karte nicht

## Häufige Fragen

**Warum steht ein Router auf dem Berg nicht unter den kritischen Nodes?**
Weil in einem dichten Mesh fast immer ein anderer Weg bleibt. Kritisch heißt: Andere verlieren ihren Funkweg ganz. Was ein solcher Router leistet, zeigt die Liste der tragenden Nodes und die Ausfallsimulation mit Hop-Limit 3.

**Warum steht mein Node nicht auf der Karte?**
Er hat keine bekannte Position. Sieh in der Liste **Nodes ohne Position** nach und setze den Standort oder frage die Position an.

**Eine Antenne ist auf der Hessen-Karte eingetragen, das Observatory zeigt sie nicht.**
Die Antennenliste kommt mit dem nächsten Abruf. **Jetzt laden** im Fuß des Fensters holt sie sofort.

**Die Fläche einer Richtantenne folgt nicht dem Keil.**
Dann steht Gelände im Weg. Bei einem geplanten Node sagt das Ergebnis das dazu. Der Keil zeigt die Antenne, die Fläche zeigt, was Gelände und Antenne zusammen übrig lassen.

**Mein geplanter Node in der Stadt erreicht fast nichts.**
Auf 2 m zwischen Häusern ist das zu erwarten: bis 20 dB Abzug in jede Richtung. Stell die Antennenhöhe über die Dächer und sieh, wie sich die Fläche öffnet. Liegt der Standort auf einem Gebäude, nennt das Ergebnis dessen Höhe.

**Warum rechnet die Planung mit 2 m?**
Weil ein Node im Gelände selten höher hängt und eine Annahme von 10 m das Ergebnis schönt. Kennst du die Höhe, stell sie ein: für neue Nodes in der Planung, für bestehende über **Antenne eintragen …**.

**Die Meldung „Funkkontakt verloren“ bleibt nach einem beantworteten Traceroute stehen.**
Sie wird zum Hinweis „nur noch über andere Nodes erreichbar“. Der Node läuft, direkt gehört wird er weiterhin nicht. Hört dein Node ihn wieder direkt, verschwindet der Eintrag.

**Wird für das Observatory etwas gesendet?**
Nur auf Klick: ein Traceroute oder eine Positionsanfrage. Die Online-Quelle ist eine Abfrage im Internet, kein Funkverkehr und kein MQTT.
