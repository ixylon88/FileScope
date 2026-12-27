# Leistung bei großen Listen

[FileScope & DuplicateFinder](../LIESMICH.md) · [English](PERFORMANCE.md)

In DuplicateFinder sank die Zeit zum Entfernen von 100.000 Suchordnern auf x64 von **17 min 2 s auf 54 ms** und auf ARM64 von **19 min 25 s auf 80 ms**. Früher löste ein Klick 100.000 Änderungen an der Tabelle aus. Heute genügt eine. Der Befehl bearbeitet die Liste in den Optionen. Die Ordner auf der Festplatte bleiben erhalten.

## Vorher und nachher

Alle Tabellen zeigen **Millisekunden** aus Windows-Tests mit Release-Builds. Auf jeder Architektur verwenden beide Läufe denselben WPF-Befehl, dieselben synthetischen Eingaben und dieselben Messpunkte. Der Faktor ergibt sich aus der früheren Zeit geteilt durch die spätere. Die Einzelmessungen auf GitHub-Runnern lassen keine Rückschlüsse auf die Geschwindigkeit der Festplatte, der Hashberechnung oder des Scanners zu.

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

Die Vergleichsläufe für FileScope sind [52142678271](https://github.com/ixylon88/FileScope/actions/runs/52142678271) → [52145842094](https://github.com/ixylon88/FileScope/actions/runs/52145842094), für das Hinzufügen von Ordnern [52153701866](https://github.com/ixylon88/FileScope/actions/runs/52153701866) → [52157788493](https://github.com/ixylon88/FileScope/actions/runs/52157788493) und für das Entfernen [52175859092](https://github.com/ixylon88/FileScope/actions/runs/52175859092) → [52186442627](https://github.com/ixylon88/FileScope/actions/runs/52186442627). Die verlinkten Pull Requests enthalten die Messwerte auch nach Ablauf der CI-Artefakte.
