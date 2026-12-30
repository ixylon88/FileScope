# Leistung bei großen Listen

[FileScope & DuplicateFinder](../LIESMICH.md) · [English](PERFORMANCE.md)

In DuplicateFinder sank die Zeit zum Entfernen von 100.000 Suchordnern auf x64 von **17 min 2 s auf 54 ms** und auf ARM64 von **19 min 25 s auf 80 ms**. Früher löste ein Klick 100.000 Änderungen an der Tabelle aus. Heute genügt eine. Der Befehl bearbeitet die Liste in den Optionen. Die Ordner auf der Festplatte bleiben erhalten.

## Vorher und nachher

Alle Tabellen zeigen **Millisekunden** aus Windows-Tests mit Release-Builds. Auf jeder Architektur verwenden beide Läufe denselben WPF-Befehl, dieselben synthetischen Eingaben und dieselben Messpunkte. Der Faktor ergibt sich aus der früheren Zeit geteilt durch die spätere. Die Einzelmessungen auf GitHub-Runnern lassen keine Rückschlüsse auf die Geschwindigkeit der Festplatte, der Hashberechnung oder des Scanners zu.

Die Tabellen halten die Messwerte dauerhaft fest. Neben jeder Lauf-ID steht der damalige PR-Commit. Die Läufe `52234467493` und `52251268076` wurden abgebrochen, nachdem beide Windows-Jobs ihre Testberichte hochgeladen hatten.

| Vorgang | Einträge | x64 vorher | x64 nachher | Faktor | ARM64 vorher | ARM64 nachher | Faktor |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| FS · Dateien hinzufügen | 10.000 | 2.396 | 565 | 4,2× | 2.292 | 599 | 3,8× |
| FS · Dateien hinzufügen | 100.000 | 15.645 | 1.170 | 13,4× | 17.118 | 1.053 | 16,3× |
| DF · Ordner hinzufügen | 10.000 | 796 | 29 | 27,4× | 831 | 32 | 26,0× |
| DF · Ordner hinzufügen | 100.000 | 60.979 | 34 | 1.794× | 55.172 | 35 | 1.576× |
| DF · Ordner entfernen | 10.000 | 8.321 | 64 | 130× | 9.425 | 15 | 628× |
| DF · Ordner entfernen | 100.000 | 1.022.205 | 54 | 18.930× | 1.164.807 | 80 | 14.560× |

- **FileScope (FS)** · Beim [Hinzufügen von Dateien](../tests/FileScope.Ui.Tests/LargeSessionTests.cs) läuft die Uhr ab Übergabe der Dateipfade an den Befehl bis zum Ende der simulierten Analyse im Arbeitsspeicher. Enthalten sind Eingabeprüfungen und eine Pause bei 50 % Fortschritt. Bei 100.000 Dateien kam die letzte von acht Tabellenänderungen nach 519 ms auf x64 und 489 ms auf ARM64. Die Analyse lief danach noch weiter. [#118](https://github.com/ixylon88/FileScope/pull/118) → [#119](https://github.com/ixylon88/FileScope/pull/119)
- **DuplicateFinder (DF)** · Beim [Hinzufügen von Ordnern](../tests/DuplicateFinder.Ui.Tests/LargeIntakeTests.cs) enthält die Tabelle bereits eine bearbeitete Zeile. DF vergleicht die Pfade im Hintergrund exakt, bereitet die neuen Einträge in der gewählten Reihenfolge vor und aktualisiert die Tabelle einmal. Gezählt werden einzelne Suchordner. Ein einziger Ordner mit 100.000 Dateien ist ein anderer Anwendungsfall. [#120](https://github.com/ixylon88/FileScope/pull/120) → [#121](https://github.com/ixylon88/FileScope/pull/121)
- **DF** · Die Messung beim [Entfernen von Ordnern](../tests/DuplicateFinder.Ui.Tests/SearchFolderRemovalTests.cs) beginnt nach „Alle auswählen“. Die Auswahl von 100.000 Zeilen dauerte im späteren Lauf 71 ms auf x64 und 90 ms auf ARM64. Bei vollständiger Auswahl entfällt das Filtern. Bei großen Teilauswahlen ermittelt DF im Hintergrund, welche Zeilen in ihrer ursprünglichen Reihenfolge erhalten bleiben. Auch bearbeitete Prioritäten bleiben bestehen. Entfernt DF aus einer sortierten Liste nur wenige Zeilen (bis zu acht), aktualisiert es diese einzeln. So muss WPF die verbleibenden Zeilen nicht neu sortieren. [#122](https://github.com/ixylon88/FileScope/pull/122) → [#123](https://github.com/ixylon88/FileScope/pull/123)

Beide Ordnermessungen umfassen das WPF-Layout. Der Windows-Auswahldialog und das Speichern liegen außerhalb der Messung. Die Testumgebung prüft den Abschluss im Abstand von 10 ms. Daher lässt sich aus den 64 ms bei 10.000 und 54 ms bei 100.000 Ordnern auf x64 kein Vorteil für größere Listen ableiten.

## Wann reagiert das Fenster?

Direkt vor dem Befehl reiht der Test einen Aufruf mit WPF-Eingabepriorität ein. Die Tabelle zeigt, wie lange dieser Aufruf bei 100.000 Suchordnern warten musste.

| DF-Befehl | x64 vorher | x64 nachher | ARM64 vorher | ARM64 nachher |
| --- | ---: | ---: | ---: | ---: |
| Hinzufügen | 60.975,0 | 1,8 | 55.168,2 | 1,6 |
| Entfernen | 1.022.197,8 | 0,9 | 1.164.797,4 | 0,8 |

Früher sah der Aufruf bereits die fertige Tabelle. Jetzt enthält sie zu diesem Zeitpunkt noch die ursprünglichen Einträge, also eine Zeile beim Hinzufügen und 100.000 beim Entfernen. Wird der Dialog jetzt geschlossen, verwirft DF die ausstehende Änderung. Die Messung erfasst, wann der Dispatcher diesen Aufruf verarbeitet. Spätere Pausen können länger sein.

## DF · Dateien aus der Ergebnisliste entfernen

Die [WPF-Tests](../tests/DuplicateFinder.Ui.Tests/LargeRemovalTests.cs) verwenden künstliche Dateipaare aus Original und Kopie. Beim Entfernen aus der Sitzung beginnt die Messung nach der Zeilenauswahl mit dem Aufruf des Befehls. Beim Papierkorb beginnt sie mit der Rückgabe simulierter Ergebnisse. Beide Messungen schließen das WPF-Layout ein. Es werden keine Dateien verschoben. Die Pfeile vergleichen Einzelmessungen aus [#125](https://github.com/ixylon88/FileScope/pull/125) → [#126](https://github.com/ixylon88/FileScope/pull/126).

| Vorgang | Dateien | Auswahl bzw. Ergebnisse | Tabellenänderungen | x64 (ms) | Faktor | ARM64 (ms) | Faktor |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Aus Sitzung entfernen | 10.000 | 10.000 | 10.000 → 1 | 179 → 62 | 2,9× | 241 → 131 | 1,8× |
| Aus Sitzung entfernen | 10.000 | 5.000 | 5.000 → 1 | 78 → 38 | 2,1× | 74 → 68 | 1,1× |
| Aus Sitzung entfernen | 100.000 | 100.000 | 100.000 → 1 | 2.096 → 359 | 5,8× | 2.752 → 413 | 6,7× |
| Aus Sitzung entfernen | 100.000 | 50.000 | 50.000 → 1 | 1.091 → 496 | 2,2× | 1.256 → 304 | 4,1× |
| Papierkorb auswerten | 10.000 | 10.000 | 9.998 → 1 | 383 → 30 | 12,8× | 353 → 38 | 9,3× |
| Papierkorb auswerten | 10.000 | 5.000 | 15.000 → 1 | 287 → 56 | 5,1× | 341 → 40 | 8,5× |
| Papierkorb auswerten | 100.000 | 100.000 | 99.998 → 1 | 15.817 → 237 | 66,7× | 15.889 → 52 | 306× |
| Papierkorb auswerten | 100.000 | 50.000 | 150.000 → 1 | 13.959 → 134 | 104× | 14.195 → 175 | 81,1× |

Im gefilterten Sitzungstest sind nur die Kopien sichtbar und ausgewählt. Im Papierkorbtest mit einem Ergebnis pro Paar bleibt nach dem Verschieben der Kopie das Original als Einzeldatei übrig. Dafür entfernte die Tabelle früher erst die Kopie, dann das Original aus der Gruppe und fügte es als Einzeldatei wieder ein. Im Test mit einem Ergebnis pro Datei bleiben zwei Zeilen sichtbar, weil eine Übertragung abgewiesen wurde und eine weitere unbestätigt blieb.

Bei mehr als 64 ausgewählten Zeilen oder Ergebnissen bereitet DF Gruppen, Sortierung und Filter im Hintergrund vor und aktualisiert die Tabelle einmal. Bei kleineren Vorgängen aktualisiert DF die betroffenen Zeilen einzeln.

Beim Entfernen aller 100.000 Dateien sank die Wartezeit bis zur ersten verarbeiteten Eingabe auf x64 von 2.095,9 auf 5,8 ms und auf ARM64 von 2.743,2 auf 5,0 ms. Die Eingabe erreichte das Fenster bei noch vollständiger Tabelle. Die separat gemessene Auswahl aller Zeilen dauerte im zweiten Lauf 12.097 ms auf x64 und 12.514 ms auf ARM64. Der nächste Abschnitt zeigt die Messungen zu dieser Verzögerung aus [Issue #124](https://github.com/ixylon88/FileScope/issues/124).

Die Zeiten schwanken je nach Testrechner. In einem früheren x64-Lauf ([#126 · `25f3130`](https://github.com/ixylon88/FileScope/pull/126/commits/25f3130742cf9c7a1f5ba7213c58a566510d4edb), 52234467493) benötigte derselbe Anwendungscode 44 ms für die Übernahme von 100.000 Papierkorbergebnissen. In beiden Läufen änderte sich die Tabelle genau einmal.

Windows-Läufe im Release-Modus · [#125 · `2e01660`](https://github.com/ixylon88/FileScope/pull/125/commits/2e016606737f4e45df983d341d6422189b11abd3) (52190326608) → [#126 · `c20f1b8`](https://github.com/ixylon88/FileScope/pull/126/commits/c20f1b8435bcd1e98f7ded3551fbac0d1b49dbeb) (52237625326)

## DF · Zeilen auswählen und Gruppen aufklappen

Der [WPF-Test](../tests/DuplicateFinder.Ui.Tests/LargeGroupExpansionTests.cs) verwendet Duplikatpaare und zwei Einzeldateien. Beim Auf- und Zuklappen sind alle Zeilen blau ausgewählt und genau drei Dateien angehakt. Der sichtbare Ausschnitt liegt in der Listenmitte. Die Messung beginnt nach dem Scrollen und Auswählen und endet beim nächsten Leerlauf des WPF-Dispatchers. Die letzten drei Zeilen messen die Auswahl separat über die Schnittstelle des DataGrid. [#128](https://github.com/ixylon88/FileScope/pull/128) → [#129](https://github.com/ixylon88/FileScope/pull/129)

| Vorgang | Dateien | x64 (ms) | Faktor | ARM64 (ms) | Faktor |
| --- | ---: | ---: | ---: | ---: | ---: |
| Alle aufklappen | 10.000 | 914,3 → 31,1 | 29,4× | 886,2 → 37,6 | 23,6× |
| Alle zuklappen | 10.000 | 337,8 → 6,8 | 49,7× | 324,1 → 17,4 | 18,6× |
| Alle aufklappen | 100.000 | 99.877,5 → 249,0 | 401,1× | 103.440,3 → 240,3 | 430,5× |
| Alle zuklappen | 100.000 | 37.552,6 → 61,7 | 608,6× | 38.407,4 → 57,2 | 671,5× |
| Alle auswählen, Gruppen zugeklappt | 100.000 | 13.196,7 → 229,4 | 57,5× | 13.222,2 → 229,1 | 57,7× |
| Alle auswählen, Gruppen aufgeklappt | 100.000 | 12.834,6 → 199,0 | 64,5× | 13.030,3 → 211,2 | 61,7× |
| Zeile im letzten Paar zusätzlich auswählen | 100.000 | 12.558,9 → 31,9 | 393,7× | 13.069,5 → 33,7 | 387,8× |

Beim Aufklappen mit 100.000 ausgewählten Zeilen sank die Wartezeit bis zur ersten verarbeiteten Eingabe auf x64 von 87.425,0 auf 220,8 ms und auf ARM64 von 90.465,4 auf 214,0 ms. Schon vor der Änderung kehrte der Befehl selbst nach rund 2 ms zurück.

Um eine ausgewählte Zeile zu finden, zählt WPF die Dateien der davorliegenden Gruppen zusammen. Das wiederholt sich beim Layout auch für Zeilen außerhalb des sichtbaren Bereichs. Bei 100.000 Dateien bündelt DF die 50.000 Überschriften im Test in 98 Blöcken mit jeweils bis zu 512 aufeinanderfolgenden Gruppennummern. Die Blöcke haben keine eigene sichtbare Überschrift. Die Reihenfolge und die Bedienung über die Pfeiltasten bleiben erhalten.

Windows-Läufe im Release-Modus · [#128 · `d029d5f`](https://github.com/ixylon88/FileScope/pull/128/commits/d029d5f60c8bac4666bb5e5c94eddd9fa2b9ae66) (52251268076) → [#129 · `fd6dc6d`](https://github.com/ixylon88/FileScope/pull/129/commits/fd6dc6dcd06c20173b891b484bba31a8324f1cf5) (52261615120)

## DF · Mehrfachauswahl mit Tastatur und Maus

Der [WPF-Test](../tests/DuplicateFinder.Ui.Tests/LargeSelectionTests.cs) misst vom Auslösen der Aktion bis zum Leerlauf des Dispatchers. Die Dateien liegen in Paaren vor. Der Filter für Kopien zeigt genau eine Datei je Paar. Bei zugeklappten Gruppen startet Strg+A auf einer Gruppenüberschrift ohne Auswahl, bei aufgeklappten Gruppen in einer Zelle mit zwei ausgewählten Zeilen. Vor dem Strg+Klick ist das Scrollen abgeschlossen. Die drei Häkchen bleiben unabhängig von der Zeilenauswahl erhalten.

| Vorgang | 10.000 x64 | 10.000 ARM64 | 100.000 x64 | 100.000 ARM64 |
| --- | ---: | ---: | ---: | ---: |
| Strg+A, zugeklappt | 16,4 | 25,8 | 270,2 | 249,4 |
| Strg+A, aufgeklappt | 22,4 | 33,6 | 208,6 | 228,0 |
| Strg+A, nur Kopien, zugeklappt | 10,3 | 9,6 | 91,1 | 121,1 |
| Strg+A, nur Kopien, aufgeklappt | 13,2 | 16,4 | 101,6 | 127,2 |
| Strg+Klick auf die nächste Zeile | 17,6 | 5,2 | 17,8 | 3,7 |
| Strg+Klick auf die letzte Zeile nach dem Scrollen | 40,3 | 4,0 | 29,6 | 3,7 |
| 80 Zeilen einzeln per API auswählen | 166,9 | 168,7 | 2.432,2 | 2.678,6 |
| Filter nach Einzelauswahl zurücksetzen | 18,9 | 22,3 | 92,2 | 95,3 |
| Auf dieselben 80 Kopien filtern | 12,7 | 54,2 | 24,1 | 22,2 |
| Alle 80 gefilterten Zeilen auswählen | 1,1 | 1,7 | 1,1 | 1,0 |
| Filter nach Gesamtauswahl zurücksetzen | 47,3 | 24,5 | 100,6 | 91,7 |

Bei Strg+A mit 100.000 Dateien und zugeklappten Gruppen verarbeitete WPF die nächste eingereihte Eingabe nach 269,7 ms auf x64 und 248,9 ms auf ARM64. Die Auswahl war dann bereits vollständig. Bei jedem Filterwechsel verarbeitete WPF die Eingabe schon vor der Aktualisierung der Tabelle.

Die letzten fünf Zeilen zeigen zwei Wege zu denselben 80 Kopien am Listenende. Der Test ruft zunächst `SelectedItems.Add` 80-mal ohne Pause für zugeklappte Gruppen auf. Diese Schleife kommt nur im Test vor. Im zweiten Fall grenzt der Diagnosefilter die Liste auf die 80 Kopien ein. Einmal „Alle auswählen“ genügt. In beiden Fällen bleiben nach dem Zurücksetzen des Filters genau diese 80 Zeilen ausgewählt.

Windows-Lauf im Release-Modus · [#137 · `6ad019e`](https://github.com/ixylon88/FileScope/pull/137/commits/6ad019e07772dd3debdf64b8906d5c1dee1e4dd7) (52339460678)

## DF · Ergebnisfilter wechseln

Der [WPF-Test](../tests/DuplicateFinder.Ui.Tests/LargeResultFilterTests.cs) wechselt die Filter in der angegebenen Reihenfolge. Die 100.000 Dateien bilden 49.999 Paare und zwei Einzeldateien. Drei Dateien sind angekreuzt. Eine andere Zeile ist ausgewählt. [#130](https://github.com/ixylon88/FileScope/pull/130) → [#131](https://github.com/ixylon88/FileScope/pull/131)

Beide Messungen starten beim Filterwechsel. **Eingabe** misst die Zeit, bis WPF die erste wartende Eingabe verarbeitet. **Leerlauf** umfasst auch den Aufbau der Tabelle, das Layout und die regelmäßige Prüfung, ob der Filter fertig ist. Die Angaben zeigen vorher → nachher in Millisekunden.

| Filterwechsel | Eingabe x64 | Eingabe ARM64 | Leerlauf x64 | Leerlauf ARM64 |
| --- | ---: | ---: | ---: | ---: |
| Gruppen mit Häkchen | 14,1 → 2,1 | 9,2 → 1,9 | 14,7 → 23,0 | 9,5 → 25,8 |
| Duplikatgruppen | 107,8 → 1,2 | 120,9 → 2,0 | 112,4 → 127,7 | 126,5 → 110,3 |
| Online geprüfte Signatur | 109,1 → 1,4 | 151,0 → 1,7 | 116,3 → 111,8 | 153,5 → 94,0 |
| Ganze Gruppen | 120,5 → 1,5 | 235,7 → 1,5 | 127,8 → 148,0 | 238,7 → 130,8 |
| Nur Treffer | 71,2 → 1,2 | 48,8 → 1,5 | 78,1 → 180,9 | 51,5 → 105,0 |
| Ordnername im Textfeld | 1,3 → 1,3 | 0,9 → 1,8 | 360,7 → 355,1 | 283,2 → 410,8 |
| Ganze Gruppen mit Suchtext | 1,3 → 1,1 | 0,6 → 1,4 | 435,5 → 168,2 | 295,2 → 184,7 |
| Filter zurücksetzen | 132,5 → 2,2 | 63,7 → 2,3 | 140,2 → 142,9 | 66,9 → 116,5 |

Bei 100.000 Dateien und aktivem Signaturfilter reagierte „Ganze Gruppen“ auf beiden Architekturen nach **1,5 ms**. Die Zeit bis zum Leerlauf hing vom Filter ab. Der Wechsel zurück zu „Nur Treffer“ dauerte auf beiden Rechnern länger als zuvor. Mit eingegebenem Ordnernamen war der Wechsel zu „Ganze Gruppen“ früher abgeschlossen.

Bei mehr als 2.048 Zeilen erfasst der UI-Thread die aktuellen Daten in Blöcken von höchstens 2.048 Zeilen. Ein Hintergrundthread ermittelt Treffer, Gruppen, Hinweise und die Anzahl sichtbarer Häkchen. Die bisherige Ansicht bleibt sichtbar, bis DF die Tabelle in einem Schritt aktualisiert. Danach meldet DF geänderte Hinweise in Blöcken an WPF. Nur die Texteingabe wartet 200 ms auf weitere Zeichen. Der Wechsel zu „Ganze Gruppen“ startet auch mit Suchtext sofort.

Bei 10.000 und 100.000 Dateien verarbeitete WPF die Eingabe bei allen acht Wechseln vor der Aktualisierung der Tabelle. Der Test prüft auch, dass WPF zwischen den Benachrichtigungen zu den Vergleichshinweisen auf Eingaben reagiert. Weitere Tests halten die Berechnung gezielt an und ändern ein Häkchen, wechseln den Filter, setzen ihn zurück oder schließen das Fenster.

Windows-Läufe im Release-Modus · [#130 · `495f07f`](https://github.com/ixylon88/FileScope/pull/130/commits/495f07f6d0579f656b5abd8b04e9caad30485a6b) (52268320722) → [#131 · `eefd7e1`](https://github.com/ixylon88/FileScope/pull/131/commits/eefd7e1a4c807bc8db7bfefc888553cd1f315a0f) (52288399935)

## DF · Manuelles Verschieben in den Papierkorb bestätigen

Der [WPF-Test](../tests/DuplicateFinder.Ui.Tests/LargeManualRecycleTests.cs) öffnet „In den Papierkorb…“ mit bereits gesetzten Häkchen. Beide Zeiten beginnen beim Aufruf. **Erste Eingabe** misst, wann WPF eine wartende Eingabe verarbeitet. **Dialogstart** bezeichnet den Beginn des modalen Dialogs. Das erste Renderereignis folgt später. Alle Werte zeigen vorher → nachher in Millisekunden. [#132](https://github.com/ixylon88/FileScope/pull/132) → [#133](https://github.com/ixylon88/FileScope/pull/133)

| Dateien | Auswahl | Erste Eingabe x64 | Erste Eingabe ARM64 | Dialogstart x64 | Dialogstart ARM64 |
| ---: | --- | ---: | ---: | ---: | ---: |
| 10.000 | Alle angehakt | 47,9 → 2,0 | 43,7 → 4,4 | 23,1 → 23,6 | 40,0 → 53,9 |
| 10.000 | Alle Häkchen ausgeblendet | 59,2 → 1,8 | 38,1 → 3,1 | 42,6 → 22,3 | 37,7 → 34,8 |
| 10.000 | Kopien mit unklarem Status | 30,6 → 2,5 | 37,9 → 3,1 | 16,0 → 25,5 | 37,6 → 39,9 |
| 100.000 | Alle angehakt | 92,6 → 2,0 | 86,5 → 3,4 | 78,8 → 22,4 | 82,8 → 60,9 |
| 100.000 | Alle Häkchen ausgeblendet | 116,1 → 2,3 | 59,2 → 3,1 | 94,7 → 36,5 | 55,6 → 56,7 |
| 100.000 | Kopien mit unklarem Status | 81,1 → 1,6 | 84,2 → 3,1 | 59,8 → 42,7 | 64,2 → 61,2 |

In allen 24 Messungen in Release und Debug verarbeitete WPF die Eingabe **vor** dem Dialogstart. Zuvor gelang das immer erst **danach**. Der Dialog selbst öffnete sich in einigen Fällen später, etwa bei 10.000 angehakten Dateien auf ARM64. Bei 100.000 Häkchen brauchte DF zum Zählen der letzten Kopien auf x64 3,3 statt 53,2 ms und auf ARM64 4,1 statt 36,9 ms. Der Test misst diesen Schritt separat nach dem Abbrechen des Dialogs.

Der Filter zeigt nur Dateien aus dem zweiten Ordner. Sind alle 100.000 Dateien angehakt, umfasst die Warnung 49.999 vollständige Paare und zwei Einzeldateien. Sind nur die 49.999 ausgeblendeten Originale angehakt, bleibt von jedem eine bestätigte Kopie übrig. Im dritten Fall zählt DF sieben gefährdete Inhalte. Vier Kopien fehlen, wurden verändert oder ihre Verschiebung blieb unbestätigt. Hinzu kommen eine abweichende Datenstromvariante, ein vollständig angehaktes Paar und eine Einzeldatei.

Der UI-Thread erfasst den Status der Dateien und die Häkchen in Blöcken von höchstens 2.048 Zeilen. Nach jeder Eingabepause prüft er die Listenlänge erneut. Ein Hintergrundthread erstellt die Pfadliste und zählt im selben Durchlauf die gefährdeten Varianten. DF prüft den Datenstand vor dem Öffnen und nach der Bestätigung. Auch wenn die Anzahl der Häkchen gleich bleibt, macht der [Austausch einer angehakten Datei](../tests/DuplicateFinder.Ui.Tests/ManualRecyclePreparationTests.cs) die Bestätigung ungültig. Ein reiner Filterwechsel behält die Häkchen bei. Unmittelbar vor dem Verschieben prüft DF jede Datei erneut.

Windows-Läufe im Release-Modus · [#132 · `5b25c76`](https://github.com/ixylon88/FileScope/pull/132/commits/5b25c7600b9ee988653fda62d462dece3f0784f0) (52294330064) → [#133 · `a3bc27b`](https://github.com/ixylon88/FileScope/pull/133/commits/a3bc27b6f678999037c5c33d2d726619c5a68ef3) (52300258480)

## FS · Sprache und Hashformat wechseln

Der [WPF-Test](../tests/FileScope.Ui.Tests/LargeAppearanceTests.cs) wechselt in den geöffneten Optionen von Englisch auf Deutsch oder von der Hexadezimaldarstellung auf Base64url. Der Statusfilter zeigt abgeschlossene Dateien. Die Tabelle ist unsortiert. **Erste Eingabe** misst die Zeit von der Auswahl bis zum Aufruf einer mit Eingabepriorität eingereihten Testfunktion. **Bis Leerlauf** umfasst auch die Suche und endet, wenn der Dispatcher anschließend den Leerlauf erreicht. Währenddessen sind weitere Eingaben möglich. Alle Werte zeigen vorher → nachher in Millisekunden. [#134](https://github.com/ixylon88/FileScope/pull/134) → [#135](https://github.com/ixylon88/FileScope/pull/135)

| Dateien | Wechsel | Textsuche | Erste Eingabe x64 | Erste Eingabe ARM64 | Bis Leerlauf x64 | Bis Leerlauf ARM64 |
| ---: | --- | --- | ---: | ---: | ---: | ---: |
| 10.000 | Sprache | Nein | 51,5 → 25,1 | 72,6 → 53,9 | 54,1 → 26,2 | 74,5 → 54,8 |
| 10.000 | Sprache | Ja | 47,6 → 32,5 | 68,1 → 45,6 | 149,9 → 84,8 | 236,7 → 200,5 |
| 10.000 | Hashformat | Nein | 41,3 → 8,0 | 81,3 → 12,1 | 43,0 → 9,7 | 82,5 → 13,9 |
| 10.000 | Hashformat | Ja | 14,0 → 9,3 | 13,1 → 35,6 | 47,2 → 27,8 | 47,5 → 74,3 |
| 100.000 | Sprache | Nein | 118,9 → 60,9 | 159,8 → 87,4 | 121,3 → 62,0 | 161,3 → 88,1 |
| 100.000 | Sprache | Ja | 106,4 → 19,8 | 110,8 → 33,7 | 876,9 → 511,0 | 924,4 → 829,9 |
| 100.000 | Hashformat | Nein | 121,9 → 6,6 | 130,2 → 75,3 | 123,8 → 7,5 | 131,2 → 76,2 |
| 100.000 | Hashformat | Ja | 224,2 → 30,3 | 110,6 → 11,1 | 548,4 → 263,0 | 431,4 → 389,4 |

FileScope aktualisiert nur die von WPF bereitgestellten Tabellenzeilen und die ausgewählte Datei im Detailbereich. Alle übrigen Zeilen übernehmen das Format beim nächsten Zugriff. Ohne Textsuche bleibt die unsortierte Ansicht erhalten. Bei 100.000 Dateien sank die Zahl der Zeilenbenachrichtigungen vor der ersten Eingabe von 100.000 auf eine. Wie viele Zeilen WPF bereitstellt, hängt vom verfügbaren Platz ab. Der Test prüft deshalb zusätzlich die sichtbaren Zellen beim Scrollen mit eingeklapptem Menü.

Bei 100.000 Dateien konnte WPF in allen acht Fällen früher auf Eingaben reagieren. Bei 10.000 Dateien dauerte der Wechsel des Hashformats mit Textsuche auf ARM64 in diesem Lauf länger. Die Tests prüfen die Reihenfolge der Ereignisse und die Ergebnisse. Die Zeiten dienen dem Vergleich.

Die Textsuche findet zunächst die Hälfte der Dateien anhand ihres Namens. In der Vorschau findet sie die übrigen Dateien über den deutschen Signaturtext oder die Base64url-Prüfsumme. Der UI-Thread erfasst den Stand der Tabelle in Blöcken von bis zu 1.024 Zeilen. Ein Hintergrundthread durchsucht diese Kopie. FileScope übernimmt die Treffer und ihre Hinweise gemeinsam und aktualisiert die Ansicht einmal nach der ersten Eingabe. Der Test stellt sicher, dass ein verspätetes Ergebnis einer älteren Suche die neue Ansicht nicht überschreibt.

Ein separater Test filtert die Tabelle auf zwei Dateien, deren Prüfsummen je nach Format in umgekehrter Reihenfolge stehen. WPF sortiert weiterhin auf dem UI-Thread, nachdem dieser Eingaben verarbeiten konnte. Die Zeiten oben schließen keine vollständige Sortierung ein.

Windows-Läufe im Release-Modus · [#134 · `1a4f0bc`](https://github.com/ixylon88/FileScope/pull/134/commits/1a4f0bc2a0a86d3b9194c663a3dd54353a1d56a6) (52313955436) → [#135 · `0541392`](https://github.com/ixylon88/FileScope/pull/135/commits/05413922bcb948ce7346996b15298cce1eeb6ecc) (52322553740)

## DF · Sprache und Hashformat wechseln

Der [WPF-Test](../tests/DuplicateFinder.Ui.Tests/LargeAppearanceTests.cs) wechselt in den geöffneten Optionen von Englisch auf Deutsch oder von der Hexadezimaldarstellung auf Base64url. DF zeigt nur Duplikate und bei einer Textsuche nur die passenden Dateien. Eine Gruppe ist aufgeklappt, eine Datei ausgewählt und drei Dateien sind angehakt. **Erste Eingabe** misst die Zeit von der Auswahl in den Optionen bis zum Aufruf einer mit Eingabepriorität eingereihten Testfunktion. **Bis Leerlauf** umfasst auch die Suche, die Aktualisierung der Ansicht und die anschließenden Benachrichtigungen. Alle Werte zeigen vorher → nachher in Millisekunden. [#134](https://github.com/ixylon88/FileScope/pull/134) → [#136](https://github.com/ixylon88/FileScope/pull/136)

| Dateien | Wechsel | Textsuche | Erste Eingabe x64 | Erste Eingabe ARM64 | Bis Leerlauf x64 | Bis Leerlauf ARM64 |
| ---: | --- | --- | ---: | ---: | ---: | ---: |
| 10.000 | Sprache | Nein | 43,4 → 19,9 | 21,9 → 30,4 | 98,2 → 20,9 | 74,8 → 31,1 |
| 10.000 | Sprache | Ja | 15,3 → 24,3 | 26,3 → 26,3 | 106,2 → 135,0 | 147,4 → 136,8 |
| 10.000 | Hashformat | Nein | 3,8 → 2,4 | 3,5 → 2,6 | 4,2 → 3,0 | 3,8 → 2,9 |
| 10.000 | Hashformat | Ja | 4,2 → 2,5 | 38,8 → 2,8 | 110,7 → 63,0 | 118,0 → 73,3 |
| 100.000 | Sprache | Nein | 59,2 → 17,1 | 44,8 → 40,2 | 230,7 → 17,9 | 181,9 → 40,8 |
| 100.000 | Sprache | Ja | 18,0 → 15,4 | 41,0 → 21,5 | 534,9 → 367,4 | 563,3 → 569,2 |
| 100.000 | Hashformat | Nein | 44,0 → 2,2 | 80,2 → 2,7 | 44,5 → 2,6 | 80,6 → 2,9 |
| 100.000 | Hashformat | Ja | 78,3 → 2,6 | 90,9 → 2,9 | 500,2 → 478,8 | 414,6 → 335,1 |

Bei 100.000 Dateien löste der Hashformatwechsel vor der ersten Eingabe bisher 200.000 Zeilenbenachrichtigungen aus, je eine für Prüfsumme und Details. Im Messfenster waren es danach vier ohne Textsuche und zwei mit Textsuche. Beim Sprachwechsel sank die Zahl von 100.000 auf zwei beziehungsweise eine. Die genaue Zahl hängt vom sichtbaren Ausschnitt ab. DF aktualisiert die von WPF bereitgestellten Zeilen und Gruppenköpfe sowie die ausgewählte Datei im Detailbereich. Andere Zeilen übernehmen das Format beim nächsten Zugriff.

Ohne Textsuche bleibt die Ansicht erhalten. Bei 100.000 Dateien findet die Textsuche anfangs 49.999 Dateien anhand ihres Namens. In der Vorschau kommen 49.999 Treffer über den deutschen Signaturtext oder die Base64url-Prüfsumme hinzu. DF aktualisiert die Ansicht einmal nach der ersten Eingabe und meldet die geänderten Trefferhinweise in Blöcken von bis zu 2.048 Zeilen. Zwischen den Blöcken kann das Fenster Eingaben verarbeiten. Nach dem Abbrechen bleibt dieselbe Datei ausgewählt. Zwei der drei angehakten Dateien sind wieder ausgeblendet.

Der Sprachwechsel dauerte in einzelnen Fällen länger. Bei 100.000 Dateien mit Textsuche auf ARM64 reagierte das Fenster zwar früher, erreichte den Leerlauf aber erst nach 569,2 statt 563,3 ms. Die Tests prüfen die Reihenfolge der Ereignisse und den Endzustand. Die Zeiten dienen dem Vergleich.

Windows-Läufe im Release-Modus · [#134 · `1a4f0bc`](https://github.com/ixylon88/FileScope/pull/134/commits/1a4f0bc2a0a86d3b9194c663a3dd54353a1d56a6) (52313955436) → [#136 · `3c30686`](https://github.com/ixylon88/FileScope/pull/136/commits/3c30686d95294ac7dc65029bb8c526ac23c1c429) (52331617020)

## DF · Ordner im Prioritätenassistenten filtern

Bei 100.000 Dateien sank die Zahl der Meldungen über geänderte Unterordnerlisten pro Filterwechsel von **100.304 auf 25.102**. Bei 10.000 Dateien sank sie von 10.304 auf 2.602. In allen 24 Messungen auf x64 und ARM64 in Release und Debug verarbeitete WPF die nächste wartende Eingabe nach 2.048 Meldungen. Zuvor musste sie alle Meldungen abwarten. Der [WPF-Test](../tests/DuplicateFinder.Ui.Tests/LargePriorityEditorTests.cs) zählt die Meldungen auch für zugeklappte Zweige. Die Zahl der Bildschirmaktualisierungen lässt sich daraus nicht ablesen. [#139](https://github.com/ixylon88/FileScope/pull/139) → [#140](https://github.com/ixylon88/FileScope/pull/140)

Der Assistent bereitet beide Ansichten beim Aufbau des Baums im Hintergrund vor. Wenn ein Ordner in beiden Ansichten dieselben Unterordner hat, verwendet der Assistent die vorhandene Liste weiter. Beim Wechsel ist die neue Ansicht sofort abrufbar. WPF erhält die Änderungen in Paketen von höchstens 2.048 Ordnern. Ein neuer Wechsel oder das Schließen des Fensters stoppt die ausstehenden Pakete. Wird der ausgewählte Ordner ausgeblendet, bleibt seine Priorität erhalten.

Die Messung beginnt im geöffneten Assistenten. **Eingabe** misst die Zeit bis zur ersten wartenden Eingabe. **Leerlauf** schließt die restlichen Meldungen und das Layout ein. Alle Angaben zeigen vorher → nachher in Millisekunden.

| Ordnerfilter | Dateien | Eingabe x64 | Eingabe ARM64 | Leerlauf x64 | Leerlauf ARM64 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Alle Ordner zeigen | 10.000 | 118,7 → 21,4 | 33,0 → 50,9 | 135,2 → 24,9 | 48,7 → 51,8 |
| Nur Ordner mit Duplikaten | 10.000 | 28,3 → 22,6 | 26,1 → 37,6 | 48,7 → 24,1 | 60,8 → 38,5 |
| Erneut alle zeigen | 10.000 | 22,2 → 26,4 | 28,7 → 45,3 | 46,2 → 28,6 | 40,7 → 46,1 |
| Alle Ordner zeigen | 100.000 | 31,6 → 24,9 | 50,3 → 36,0 | 43,9 → 29,4 | 65,7 → 37,9 |
| Nur Ordner mit Duplikaten | 100.000 | 37,3 → 23,5 | 34,4 → 31,4 | 58,6 → 26,8 | 62,6 → 33,5 |
| Erneut alle zeigen | 100.000 | 24,5 → 23,8 | 24,0 → 39,7 | 40,3 → 27,9 | 35,2 → 41,7 |

Bei 100.000 Dateien erreichte WPF den Leerlauf in fünf der sechs Vergleiche früher. Beim erneuten Einblenden aller Ordner auf ARM64 dauerte es länger. Auch das [Öffnen des Assistenten](../tests/DuplicateFinder.Ui.Tests/FolderTreePreparationTests.cs) mit einem anderen Testbaum dauerte in diesem Lauf länger. Die Zeit vom Befehl bis zum Öffnen stieg bei 100.000 Dateien auf x64 von 356,0 auf 583,0 ms und auf ARM64 von 273,6 auf 405,5 ms. [#140](https://github.com/ixylon88/FileScope/pull/140) dokumentiert die Wiederholungsmessung.

Windows-Läufe im Release-Modus · [#139 · `93d2f4f`](https://github.com/ixylon88/FileScope/pull/139/commits/93d2f4fadd595e9fc5bb7ac8373e46f51f0e20af) (52347461612) → [#140 · `2503423`](https://github.com/ixylon88/FileScope/pull/140/commits/250342306cea1b47f6bdc316bc7534105b08c308) (52352775606)

## DF · Ordnerprioritäten eingeben

Bei 100.000 Dateien sank die Zahl der Meldungen über die Quelle der Priorität im zugeklappten Testzweig von **49.600 auf eine**. Bei 10.000 Dateien sank sie von 5.050 auf eine. Das gilt für die Eingabe von `1`, die Ergänzung zu `10` und das Wiederherstellen der Vererbung. Der [WPF-Test](../tests/DuplicateFinder.Ui.Tests/LargePriorityEditorTests.cs) erfasst diese Meldungen im gesamten Baum. [#140](https://github.com/ixylon88/FileScope/pull/140) → [#141](https://github.com/ixylon88/FileScope/pull/141)

Jede Änderung betrifft einen Eintrag im Entwurf. Der Assistent aktualisiert die Auswahl und bereits angezeigte Ordner, deren Prioritätsquelle sich ändert. Beim Aufklappen liest jeder weitere Ordner den aktuellen Wert entlang seines Pfads. Ein expliziter Wert beendet die Vererbung auch dann, wenn er dem Wert des übergeordneten Ordners entspricht.

Die Messung beginnt im geöffneten Assistenten. **Rückkehr** misst die synchrone Verarbeitung der Änderung. **Eingabe** misst die Zeit ab demselben Start bis zur ersten wartenden Eingabe in WPF. Alle Angaben zeigen vorher → nachher in Millisekunden.

| Änderung | Dateien | Rückkehr x64 | Rückkehr ARM64 | Eingabe x64 | Eingabe ARM64 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 eingeben | 10.000 | 0,8 → 0,5 | 1,2 → 0,6 | 2,3 → 3,5 | 4,3 → 3,4 |
| Zu 10 ergänzen | 10.000 | 0,8 → 0,8 | 0,8 → 0,6 | 2,2 → 2,8 | 3,2 → 3,4 |
| Vererbung wiederherstellen | 10.000 | 1,2 → 0,9 | 1,1 → 0,7 | 2,7 → 2,9 | 3,5 → 3,1 |
| Einzelnen Ordner ändern | 10.000 | 0,7 → 0,7 | 0,7 → 0,5 | 2,4 → 2,4 | 3,2 → 2,9 |
| Dreimal schnell ändern | 10.000 | 1,1 → 0,9 | 2,1 → 0,9 | 2,7 → 2,8 | 5,9 → 3,6 |
| 1 eingeben | 100.000 | 4,3 → 0,4 | 4,5 → 0,4 | 5,7 → 2,3 | 8,5 → 2,9 |
| Zu 10 ergänzen | 100.000 | 16,6 → 0,5 | 3,6 → 0,4 | 18,6 → 2,8 | 6,1 → 3,2 |
| Vererbung wiederherstellen | 100.000 | 6,4 → 0,6 | 2,9 → 0,5 | 8,3 → 2,9 | 5,3 → 3,0 |
| Einzelnen Ordner ändern | 100.000 | 2,8 → 0,5 | 3,1 → 0,4 | 4,5 → 2,5 | 5,7 → 3,0 |
| Dreimal schnell ändern | 100.000 | 5,6 → 0,6 | 8,7 → 0,7 | 7,6 → 2,9 | 11,4 → 3,4 |

Bei 100.000 Dateien kam die nächste Eingabe in allen zehn Vergleichen früher zum Zug. Bei 10.000 Dateien war das Ergebnis gemischt. Die Vorschau wartet weiterhin 150 ms auf weitere Eingaben. Erst dann berechnet ein Hintergrundthread die vollständige Zuordnung und den Bereinigungsplan. Bei 100.000 Dateien war „Übernehmen“ in neun Fällen nach 178,7 bis 224,6 ms verfügbar. Bei der ersten Ziffer auf ARM64 dauerte es 582,7 ms. Die nächste Eingabe kam dort bereits nach 2,9 ms zum Zug.

Ein zusätzlicher Test lädt vor der Messung ein Profil mit 100.000 inaktiven Pfaden bei 100.000 Dateien. Nach zwei schnellen Änderungen verarbeitete WPF die nächste Eingabe nach 2,2 ms auf x64 und 2,1 ms auf ARM64. Die Liste der inaktiven Pfade blieb erhalten. Für diesen Test gibt es keine frühere Vergleichsmessung.

Windows-Läufe im Release-Modus · [#140 · `c65d85d`](https://github.com/ixylon88/FileScope/pull/140/commits/c65d85dbf479748f3375537a5786a565b7abccf5) (52355365686) → [#141 · `9708e41`](https://github.com/ixylon88/FileScope/pull/141/commits/9708e4134ceaa9b198c1668788a5e33d87ceaa89) (52375072255)

## Weitere Messungen mit großen Dateilisten

Diese Tests verwenden synthetische Dateien. Beim Prioritätsbaum endet die Messung mit dem Öffnen des Dialogs. Beim Übernehmen der Prioritäten und beim Setzen der Häkchen läuft sie bis zur letzten Benachrichtigung. Beim Abbruch der erneuten Prüfung von 100.000 Dateien nach 50 % behielt FileScope genau 50.000 fertige Ergebnisse samt korrekter Bytensumme.

| Vorgang | 10.000 x64 | 10.000 ARM64 | 100.000 x64 | 100.000 ARM64 | Quelle |
| --- | ---: | ---: | ---: | ---: | ---: |
| DF · Prioritätsbaum öffnen | 105,6 | 98,2 | 390,7 | 288,7 | [#115](https://github.com/ixylon88/FileScope/pull/115) |
| DF · Prioritäten übernehmen | 143 | 155 | 425 | 318 | [#116](https://github.com/ixylon88/FileScope/pull/116) |
| DF · In der Prüfansicht alle markieren | 250 | 279 | 711 | 705 | [#117](https://github.com/ixylon88/FileScope/pull/117) |
| DF · Häkchen entfernen | 70 | 38 | 97 | 160 | [#117](https://github.com/ixylon88/FileScope/pull/117) |
| FS · Liste ersetzen und analysieren | 71 | 143 | 479 | 652 | [#118](https://github.com/ixylon88/FileScope/pull/118) |
| FS · Erneut prüfen und bei 50 % abbrechen | 185 | 184 | 283 | 273 | [#118](https://github.com/ixylon88/FileScope/pull/118) |
| FS · Liste leeren | 21 | 15 | 15 | 32 | [#118](https://github.com/ixylon88/FileScope/pull/118) |
| DF · Kandidatenübersicht vorbereiten | 71 | 64 | 203 | 159 | [#120](https://github.com/ixylon88/FileScope/pull/120) |
| DF · Ergebnis bis zur letzten Paarbestätigung | 14 | 11 | 30 | 28 | [#120](https://github.com/ixylon88/FileScope/pull/120) |
| DF · Erste Eingabe nach Pfadübergabe aus dem Explorer | 3,1 | 6,0 | 7,4 | 5,4 | [#120](https://github.com/ixylon88/FileScope/pull/120) |

### Dreimal hintereinander die Bereinigung öffnen

In [#114](https://github.com/ixylon88/FileScope/pull/114) öffnete der Test die Vorschau dreimal im selben Fenster. Jede Spalte zeigt Versuch 1 / 2 / 3. Der erste Abschnitt umfasst die Vorbereitung und den Aufbau des Dialogs. WPF meldet das erste Renderereignis gesondert.

| Windows, 100.000 Dateien | Befehl bis Dialog | Dialog bis `ContentRendered` | Renderereignis bis Eingabe |
| --- | ---: | ---: | ---: |
| x64 | 138,7 / 159,3 / 110,3 | 7,7 / 18,1 / 8,1 | 0,0 / 0,0 / 0,0 |
| ARM64 | 118,0 / 141,6 / 123,9 | 21,5 / 20,4 / 20,7 | 0,1 / 0,3 / 0,0 |

Bei allen 24 Öffnungen über beide Listengrößen, Architekturen und Build-Konfigurationen hinweg erreichte WPF das Renderereignis und verarbeitete die folgende Eingabe. Die Angabe 0,0 ist auf eine Zehntelmillisekunde gerundet. Die Ereignisse belegen nicht, welche Pixel auf dem ursprünglichen Windows-11-ARM64-Desktop erschienen. Die Ursache des gelegentlich weißen Dialogs aus [Issue #111](https://github.com/ixylon88/FileScope/issues/111) bleibt ungeklärt.

## Messungen wiederholen

Unter Windows mit dem [festgelegten SDK](../global.json) genügt der zur Architektur passende PowerShell-Befehl im Stammverzeichnis des Repositorys.

```powershell
.\Verify.ps1 -Runtime win-x64 -Restore
.\Verify.ps1 -Runtime win-arm64 -Restore
```

Die Ausgaben der UI-Tests stehen in den TRX-Berichten unter `artifacts/test-results`. Die [Testumgebung](../tests/FileScope.Ui.Tests/WpfTestHost.cs) verwendet den WPF-Dispatcher. Die Tests prüfen gemäß den [Projektregeln](../AGENTS.md) die Reihenfolge der Eingaben, die Anzahl der Tabellenänderungen, den Abbruch und den Endzustand unabhängig vom Tempo des Rechners.

Die Vergleichsläufe für FileScope sind [#118 · `53e2694`](https://github.com/ixylon88/FileScope/pull/118/commits/53e2694ac86ea9c3dd9e4b6727cad764e8af8631) (52142678271) → [#119 · `972c0ad`](https://github.com/ixylon88/FileScope/pull/119/commits/972c0ad2a8585f504938947cab1b06380d849670) (52145842094), für das Hinzufügen von Ordnern [#120 · `d26bdb7`](https://github.com/ixylon88/FileScope/pull/120/commits/d26bdb79d2a9ab011fccdcdd0fc2e2e0ec300bea) (52153701866) → [#121 · `c87bd26`](https://github.com/ixylon88/FileScope/pull/121/commits/c87bd2643f27a3adff80950ede99d0aa0c35f495) (52157788493) und für das Entfernen [#122 · `11ada5a`](https://github.com/ixylon88/FileScope/pull/122/commits/11ada5ae61abc4438c954404acfd69dccdd64865) (52175859092) → [#123 · `dbd2ad1`](https://github.com/ixylon88/FileScope/pull/123/commits/dbd2ad15c92d647160af9f2a444c665530e60dc8) (52186442627). Die verlinkten Pull Requests enthalten die Messwerte auch nach Ablauf der CI-Artefakte.
