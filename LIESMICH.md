# FileScope & DuplicateFinder

[English](README.md) · **Deutsch**

FileScope und DuplicateFinder laufen unter Windows auf x64 und ARM64. Beide Anwendungen sind auf Englisch, Deutsch und vereinfachtem Chinesisch verfügbar.

| Handbuch | Was du mit der Anwendung machen kannst |
| --- | --- |
| **[FileScope](docs/FILESCOPE.de.md)** | Prüfsummen berechnen, Signaturen prüfen, Programmheader untersuchen und Ergebnisse als CSV oder JSON exportieren. |
| **[DuplicateFinder](docs/DUPLICATEFINDER.de.md)** | Identische Dateien in mehreren Ordnern finden, Kopien vergleichen und anhand von Ordnerprioritäten entscheiden, welche bleiben sollen. |

**Beide zusammen nutzen.** Markiere in DuplicateFinder die gewünschten Tabellenzeilen und wähle im Kontextmenü **In FileScope analysieren**. Die ausgewählten Dateien öffnen sich in einem neuen FileScope-Fenster. Die Häkchen für die Bereinigung haben auf diese Auswahl keinen Einfluss.

[Starten](#starten) · [Gemeinsame Funktionen](#gemeinsame-funktionen) · [Leistung](docs/LEISTUNG.md) · [Architektur](#architektur) · [Build und Tests](#entwicklung-und-tests) · [Diagnose](#diagnose)

## Starten

**Fertige Anwendung starten.** Öffne einen erfolgreichen [CI-Lauf](https://github.com/ixylon88/FileScope/actions/workflows/ci.yml) und wähle unter **Artifacts** das [Paket](#github-ci) für die gewünschte Anwendung und Windows-Architektur. Entpacke das gesamte ZIP und starte `FileScope.App.exe` oder `DuplicateFinder.App.exe`. Ein Self-contained-Paket enthält die Laufzeitumgebung. Das kleinere Framework-dependent-Paket benötigt die passende **.NET 10 Desktop Runtime**.

Starte beide Anwendungen mit normalen Benutzerrechten. Windows kann das Ziehen von Dateien aus dem Explorer in eine mit Administratorrechten gestartete Anwendung blockieren.

## Gemeinsame Funktionen

Beide Anwendungen lesen Dateien zur Analyse, ohne sie auszuführen. Du kannst die Ergebnisse filtern, sortieren und kopieren, bevor du über das Verschieben von Dateien entscheidest. Jede Anwendung speichert ihre Einstellungen für Sprache, Design und Fenstergröße separat.

Unter **Optionen → Spaltenreihenfolge** kannst du Spalten einblenden, ausblenden und verschieben. Der Dateiname bleibt sichtbar. Verschieben kannst du alle Spalten, auch die ausgeblendeten. **Breiten neu anpassen** misst die Überschriften und sichtbaren Inhalte erneut. Ist die automatische Breite für den Pfad ausgeschaltet, bleibt seine manuelle Breite erhalten. **Abbrechen** stellt die vorherige Ansicht wieder her. Jede App merkt sich ihre eigenen Einstellungen. Ziehst du eine Überschrift direkt in der Tabelle an eine andere Stelle, wird die neue Position sofort gespeichert.

Ein Rahmen in Akzentfarbe und ein Trichter neben der Beschriftung des Suchfelds zeigen einen aktiven Textfilter an, auch nach dem Wechsel zur Tabelle. Lösche den Text, um die anderen Filter beizubehalten, oder wähle **Filter zurücksetzen**, um alle drei aufzuheben.

### Was durchsucht der Textfilter?

Der Filter über der Ergebnistabelle durchsucht die vorhandenen Werte, auch in ausgeblendeten Spalten. Der Dateiname hat Vorrang. So findet `test` sowohl `test.txt` als auch `test2\asdf.txt`. Nur vor `asdf.txt` erscheint ein farbiges Ordnersymbol, weil der Treffer im Ordnernamen steckt.

**Halte den Mauszeiger über das Symbol.** Ein Tooltip nennt das Feld und unterstreicht die Fundstelle im angezeigten Ausschnitt. Passen mehrere Felder, siehst du das erste passende Feld. Die Legende findest du auch unter **F1 → Schnellübersicht**.

| Symbol | Suchfeld | FileScope | DuplicateFinder |
| --- | --- | :---: | :---: |
| Ohne Symbol | Dateiname einschließlich Endung | ✓ | ✓ |
| Ordner | Vollständiger Pfad einschließlich Ordnernamen | ✓ | ✓ |
| Raute `#` | Vorhandene Prüfsummen der Datei (MD5, SHA-1, SHA-256, SHA-384, SHA-512) | ✓ | ✓ |
| Schild | Status, Code und Herausgeber der eingebetteten Signatur | Ausgewählte Signatur | Primäre Signatur |
| Schild | Bezeichnung der Signatur in der Auswahlliste, Hashalgorithmus und Zeitstempel | ✓ | |
| Schild | Zertifikatsinhaber, Aussteller, Seriennummer, Gültigkeitsdaten, Signaturalgorithmus, SHA-1- und SHA-256-Fingerabdruck, Windows-Vertrauenscode | ✓ | |
| Schild | Katalogpfad und Katalogherausgeber | ✓ | ✓ |
| Schild | Katalogstatus und Codes, Registrierung, Mitgliedskennung, Vertrauenscode und Katalogdiagnosen | ✓ | |
| Info ⓘ | Angezeigte Dateigröße, Änderungsdatum und Analysestatus | ✓ | |
| Info ⓘ | Dateibeschreibung, Sprache, Typ und Version, Produktname und -version, Hersteller, Originaldateiname, interner Name, Copyright, Marken und Kommentare | ✓ | |
| Info ⓘ | Architektur, PE-Format und .NET-Plattform | ✓ | |
| Dreieck | Dateidiagnosen und Hinweis auf eine unvollständige Katalogsuche | ✓ | ✓ |
| Dreieck | Analysefehler und Diagnosen zu Signaturen, Dateieigenschaften und PE-Kopf | ✓ | |
| Dreieck | Fehlermeldungen beim Verschieben in den Papierkorb | | ✓ |

Prüfsummen und Fingerabdrücke kannst du als Hexwert oder im gewählten Anzeigeformat suchen. Bei Base64 und Base64url zählt die Groß- und Kleinschreibung.

Der **graue Pfeil ↳** in DuplicateFinder kennzeichnet eine Vergleichskopie. Bei **Ganze Gruppen** genügt es, dass eine andere Kopie alle aktiven Filter erfüllt. [Beispiel für beide Ansichten](docs/DUPLICATEFINDER.de.md#ergebnisse-und-bedienung)

### Einbindung in den Windows-Explorer

Unter **Optionen → Einstellungen → Kontextmenü des Windows-Explorers** kannst du jede Anwendung für dein Windows-Konto im Explorer registrieren. Nach einem Umzug wählst du am neuen Speicherort **Diese Programmkopie für den Explorer verwenden** und dann **Speichern**. Unter Windows 11 findest du die Befehle unter **Weitere Optionen anzeigen**. Jeder Befehl öffnet die ausgewählten Dateien und Ordner in einem neuen Fenster.

### Tastenkürzel

Der Knopf **Tastenkürzel** und **F1** öffnen in FileScope und DuplicateFinder dieselbe Übersicht. F1 funktioniert auch bei eingeklapptem Menü. Beide Apps gruppieren ihre Befehle in Aktionen, Tabellennavigation und Auswahl/Kopieren. Im Reiter **Schnellübersicht** erklärt **Textsuche, Ordnerpfade und Symbole**, welche Felder die App durchsucht und wie du dir die Fundstelle anzeigen lässt. **Dateien verschieben** erläutert das jeweilige Ziel, Dateisperren und Volumegrenzen. In FileScope enthält **Dateiaufnahme (Regex)** fünf kopierbare Muster, mit denen du Dateien anhand ihres Namens ein- oder ausschließt. In DuplicateFinder zeigt **Bereinigen** beide Vergleichsregeln an einem Beispiel. Die Liste lässt sich bei einem kleinen Fenster scrollen. Der Hinweis auf **Esc** und **Enter** bleibt neben **Schließen** sichtbar. Sprache und Design folgen der Anwendung auch im geöffneten Fenster.

Im Hauptfenster beider Apps bricht **Esc** oder **Abbrechen** den Auftrag ab und lässt das Fenster offen. Mit **Alt+F4** oder **×** brichst du den Auftrag ab und schließt das Fenster. Einmal drücken genügt. Ein laufender Windows-Aufruf kann noch zurückkehren. Danach beginnt kein weiterer Transfer. Beide Apps warten auf das Ende des Auftrags und das Speichern der Einstellungen. Ein noch ausstehender Verschiebebericht erscheint beim nächsten Start.

Hat die Ergebnisliste den Tastaturfokus, gelten in beiden Apps diese Kürzel.

| Tastenkürzel | Funktion |
| --- | --- |
| **Strg+Pos1 / Strg+Ende** | Zur ersten oder letzten Zelle der Tabelle springen. |
| **BildAuf / BildAb** | In der Ergebnisliste nach oben oder unten blättern. |
| **Pos1 / Ende** | Zur ersten oder letzten Zelle der aktuellen Zeile springen. |
| **Pfeil auf/ab** | Zur vorherigen oder nächsten Zeile wechseln. |
| **Umschalt+Pfeil auf/ab** | Die Zeilenauswahl erweitern oder verkleinern. |
| **Strg+A** | Alle Zeilen der aktuellen gefilterten Ansicht auswählen. |
| **Strg+C** | Die ausgewählten Zeilen mit Spaltenüberschriften kopieren. |

In Textfeldern gelten die üblichen Tastenkürzel. So kopiert **Strg+C** in den Dateidetails den markierten Text.

### Helles und dunkles Design

Unter **Optionen → Design** lässt sich während der Sitzung zwischen Hell und Dunkel wechseln. Die geöffneten Fenster, Hinweisfarben und Status-Badges passen sich an. Nach **Speichern** startet die Anwendung wieder im gewählten Design. Die Vorschau erhält Analyseergebnisse, Filter und Spaltenreihenfolge. Fehlt in älteren Einstellungen ein gültiger Designwert, bleibt das aktuelle Anwendungsdesign erhalten, beim regulären Start standardmäßig Hell.

### Dateiherkunft aus Zone.Identifier

Ist genau eine Datei ausgewählt und ihr Detailfeld aufgeklappt, lesen FileScope und DuplicateFinder den benannten Datenstrom `Zone.Identifier` im Hintergrund. Der Hauptdatenstrom wird dafür nicht erneut geöffnet. Die Angaben stehen im kopierbaren Detailtext. Beim erneuten Aufklappen liest die App den aktuellen Stand.

Zuerst erscheinen `ReferrerUrl` und `HostUrl`, danach vorhandene Angaben zu `ZoneId`, `HostIpAddress`, `LastWriterPackageFamilyName` und `AppDefinedZoneId`. Weitere und mehrfach vorhandene Felder bleiben sichtbar. `ReferrerUrl` kann auch auf ein lokales Quellarchiv verweisen. Die Angaben stammen vom schreibenden Programm. [Microsoft zu Downloadquellen](https://techcommunity.microsoft.com/blog/microsoftthreatprotectionblog/hunting-tip-of-the-month-browser-downloads/220454) · [Microsoft zum Format](https://learn.microsoft.com/en-us/previous-versions/windows/internet-explorer/ie-developer/platform-apis/mt243886(v=vs.85))

Fehlt der Strom, entfällt der Herkunftsblock. Bei einem Lesefehler oder einem Strom größer als 1 MiB erscheint ein Hinweis. Die Größenbegrenzung gilt für die Textanzeige.

### Signaturstatus filtern

Im Dropdown **Signaturstatus** von FileScope und DuplicateFinder gibt es zehn Sammelfilter. Mit **Alle Signaturergebnisse** schränkt der Signaturstatus die Tabelle nicht ein. Für **Gültige Signaturen**, **Alles außer gültigen Signaturen** und **Prüfbedarf** stehen jeweils **Eingebettet**, **Katalog** und **Beide Quellen** zur Wahl. In FileScope zählt die in der Zeile ausgewählte eingebettete Signatur, in DuplicateFinder die primäre.

| Sammelfilter | Wann eine Datei erscheint |
| --- | --- |
| Gültige Signaturen | Mindestens ein Ergebnis der gewählten Quelle ist gültig. Bei „Beide Quellen“ genügt ein gültiger Nachweis aus einer der beiden Quellen. |
| Alles außer gültigen Signaturen | Für die gewählte Quelle liegt kein gültiger Nachweis vor. Hier erscheinen auch ungeprüfte Dateien. |
| Prüfbedarf | Mindestens ein Ergebnis der gewählten Quelle ist gelb oder rot. Dazu zählt auch eine unvollständige Katalogsuche. |

Die **26 Einzelcodes** entsprechen den farbigen Statusanzeigen in der Tabelle. Jeder unterschiedliche Katalogcode erscheint einmal pro Datei. So kann eine Datei sowohl `11` (gültiger Treffer) als auch `1D` (Suche unvollständig) tragen. Beide Einzelcodes finden die Datei. Die Details nennen weiterhin jeden Katalogpfad und jedes Mitglied. Alle Filter verwenden die vorliegenden Analyseergebnisse.

Die Hexcodes gelten in allen drei Sprachen und erscheinen in der Kopierausgabe und im FileScope-Export. Der Windows-Vertrauenscode ist ein separater nativer Rückgabewert. Das [FileScope-Handbuch](docs/FILESCOPE.de.md#dateien-nach-signaturergebnis-verschieben) ordnet den eingebetteten Codes die Zielordner zu.

| Eingebettet | Katalog | Farbe | Signaturstatus |
| --- | --- | --- | --- |
| `0` | `10` | Grau | Nicht geprüft |
| `1` | `11` | Grün | Gültig · Online-Sperrprüfung |
| `2` | `12` | Grün | Gültig · Sperrprüfung aus Cache |
| `3` | `13` | Grau | Datei bzw. gefundener Katalog ohne eigene Signatur |
| `4` | `14` | Rot | Ungültige Signatur / Prüfsumme |
| `5` | `15` | Gelb | Nicht vertrauenswürdig |
| `6` | `16` | Rot | Zertifikatszeitraum ungültig |
| `7` | `17` | Rot | Zertifikat gesperrt |
| `8` | `18` | Gelb | Sperrstatus unbekannt |
| `9` | `19` | Gelb | Signaturformat nicht unterstützt |
| `A` | `1A` | Gelb | Windows erforderlich |
| `B` | `1B` | Rot | Signaturprüfung fehlgeschlagen |
| — | `1C` | Grau | Suche abgeschlossen, kein passender Katalog gefunden |
| — | `1D` | Gelb | Katalogsuche unvollständig |

### Was die Zertifikatsprüfung aussagt

Mit `WinVerifyTrust` prüft Windows die Integrität der signierten Inhalte und die Vertrauenskette des Unterzeichners nach der Authenticode-Richtlinie. Ein auslesbares Zertifikat allein belegt keine gültige Signatur. Windows berücksichtigt dabei auch unterstützte Signaturzeitstempel. Ein aktuell abgelaufenes Unterzeichnerzertifikat kann bei gültigem Zeitstempel trotzdem zu einer gültigen Signatur gehören.

**Bei PE-Dateien wie EXE und DLL schützt Authenticode nur bestimmte Bereiche.** Unter anderem sind das PE-Prüfsummenfeld und die Zertifikatstabelle vom Signatur-Hash ausgenommen. Zwei gültig signierte EXE-Dateien können sich daher byteweise unterscheiden, etwa durch unterschiedliche Signaturzeitstempel. Die SHA-256-Prüfsumme erfasst in beiden Anwendungen jedes Byte des Hauptdatenstroms, einschließlich der eingebetteten Signatur. [Microsoft Learn zur Signatur von PE-Dateien](https://learn.microsoft.com/en-us/windows/win32/secbp/understanding-pe-signatures)

- **Gültig · Sperrprüfung aus Cache:** Windows hat unter der lokalen Vertrauensrichtlinie und den vorhandenen Cache-Daten erfolgreich geprüft. Dies ist keine Zusicherung aktueller Online-Sperrinformationen.
- **Gültig · Online-Sperrprüfung:** Netzwerkzugriff für die Prüfung ist erlaubt. Windows darf trotzdem noch gültige Cache-Daten nutzen; eine frische Netzabfrage wird nicht erzwungen.
- Meldet Windows `TRUST_E_BAD_DIGEST` (`0x80096010`), weicht der berechnete Hashwert vom signierten Wert ab. Beide Anwendungen zeigen dafür „Ungültige Signatur / Prüfsumme“ an.
- **Sperrstatus unbekannt:** Die benötigten Sperrinformationen fehlen oder sind nicht erreichbar. Dies wird nicht als „gültig“ dargestellt.
- **Keine eingebettete Signatur** und **Signaturformat nicht unterstützt** bleiben getrennte Ergebnisse.
- Fehlerhafte, nicht vertrauenswürdige, gesperrte und zeitlich ungültige Zertifikate erhalten getrennte Statuswerte. Der originale Windows-Rückgabecode wird als Hexwert angezeigt.

### Verschieben und Abschlussbericht

[FileScope](docs/FILESCOPE.de.md#dateien-nach-signaturergebnis-verschieben) kann Dateien in einen Statusunterordner ihres bisherigen Verzeichnisses verschieben. [DuplicateFinder](docs/DUPLICATEFINDER.de.md#bereinigung) verschiebt bestätigte Kopien in den Windows-Papierkorb. Beide melden das Ergebnis für jede Datei einzeln. Prüfe nach einer Unterbrechung den Bericht, bevor du einen neuen Auftrag startest.

#### Dateisperren und Volumegrenzen

Ein Editor oder Virenscanner kann das Lesen erlauben und das Verschieben blockieren. Beide Anwendungen melden den betroffenen Pfad und fahren ohne automatische Wiederholung fort. Beim Umbenennen auf demselben Volume müssen in der Regel keine Dateiinhalte kopiert werden. Über Volumegrenzen hinweg kann es nötig sein, die Datei zu kopieren und anschließend das Original zu löschen. Prüfe bei einem unklaren Ergebnis den Ausgangsordner und das vorgesehene Ziel.

## Architektur

Im Zentrum definiert `FileScope.Contracts` die gemeinsamen Datentypen und Schnittstellen. Der mittlere Ring trennt Dateianalyse (Core), Aufbereitung der Ergebnisse (Presentation) und WPF-Steuerelemente (UI). Im äußeren Ring setzen die beiden Anwendungen diese Bausteine zusammen.

<p align="center">
  <a href="docs/ArchitectureLayers.svg"><img src="docs/ArchitectureLayers.svg" width="600" alt="Contracts im Zentrum, umgeben von UI, Presentation und den beiden Core-Bibliotheken. FileScope.App und DuplicateFinder.App bilden den äußeren Ring." /></a>
</p>

Der einzige Verweis innerhalb eines Rings führt von `DuplicateFinder.Core` zu `FileScope.Core`. DuplicateFinder nutzt so die Prüfsummenberechnung und Signaturprüfung von FileScope.

| Projekt / Komponente | Aufgabe |
| --- | --- |
| [`FileScope.App`](src/FileScope.App) | WPF-Fenster, gruppiertes Menüband aus nativen Controls, DataGrid, ViewModels, Commands, Lokalisierung, Dateiauswahldialog und Drag-and-drop-Behavior. |
| [`DuplicateFinder.App`](src/DuplicateFinder.App) | WPF-Fenster für die Auswahl der Suchordner, die Prüfung von Kandidaten und Duplikatgruppen sowie die Bestätigung der Bereinigung. |
| [`FileScope.Contracts`](src/FileScope.Contracts) | Records, Enums und Schnittstellen für Analyseergebnisse, Vorgangsjournale, Darstellung, Suchtreffer und übersetzte Texte. Keine Projektabhängigkeiten. |
| [`FileScope.Presentation`](src/FileScope.Presentation) | Bereitet Prüfsummen, Signaturcodes, Katalogergebnisse und Diagnosen auf. Wertet Tabellenfilter aus und ermittelt Feld und Textbereich eines Suchtreffers. |
| [`FileScope.UI`](src/FileScope.UI) | WPF-Steuerelemente und Dialoge, Fluent-Stile, Designs, Fensterpositionen und Schließverhalten, gemeinsame Übersetzungen und Sprachwechsel. |
| [`FileScope.Core`](src/FileScope.Core) | Modelle, Analysevertrag, Ordnersuche, Streaming-Prüfsummen, Strategiefabrik, Dateieigenschaften, PE-Header und Windows-Signaturprüfung. Keine WPF-Abhängigkeit. |
| [`DuplicateFinder.Core`](src/DuplicateFinder.Core) | Gruppiert Kandidaten nach Größe, vergleicht Dateiinhalte und Datenströme, berücksichtigt Aufbewahrungsprioritäten und prüft Dateien vor der Bereinigung erneut. |

### Projektverweise

Jeder Pfeil zeigt auf ein direkt referenziertes Projekt. Beide Apps verweisen auf UI und Presentation. Diese beiden Bibliotheken verweisen jeweils nur auf Contracts.

[![Beide Apps verweisen auf ihren eigenen Kern, FileScope.UI und FileScope.Presentation. DuplicateFinder.Core verweist auf FileScope.Core. FileScope.Core, UI und Presentation hängen nur von FileScope.Contracts ab.](docs/ProjectDependencies.svg)](docs/ProjectDependencies.svg)

Der Compiler sieht auch indirekte Abhängigkeiten. So erreicht `DuplicateFinder.App` über `DuplicateFinder.Core` auch `FileScope.Core`. Die [Testprojekte und Build-Werkzeuge](#überprüfung) sind separat aufgeführt.

[`WindowPlacement`](src/FileScope.UI/Infrastructure/WindowPlacement.cs) und [`WindowJob`](src/FileScope.UI/Infrastructure/WindowJob.cs) koordinieren Abbruch und Schließen für beide Apps. Die Apps übergeben den laufenden Auftrag und eine Funktion zum Speichern ihrer Einstellungen. Dateivorgänge und Berichte bleiben in der jeweiligen App.

**Anwendungsdienste.** Beide Apps kompilieren dieselben Quellen aus [AppServices](src/AppServices) für Dateizugriffe, Einstellungen, Explorer-Integration und Absturzbehandlung. Wir pflegen jeden Ablauf an einer Stelle. Der Code läuft in der jeweiligen App. Deshalb hat AppServices weder eine eigene Assembly noch einen eigenen Knoten in der Grafik.

| Anwendungscode | Aufgabe |
| --- | --- |
| `FileDetailsLoader` | Wartet mit dem Lesen der Herkunftsdaten, bis die Auswahl stabil ist. Bricht veraltete Anfragen beim Auswahlwechsel oder Zuklappen ab. DuplicateFinder kann gleichzeitig Hardlinks prüfen. |
| `JournalRecovery` | Listet unterbrochene Vorgänge auf, hält einen Bericht während der Anzeige geöffnet und quittiert ihn erst nach Bestätigung. `FileScope.UI` erstellt die Dialoge aus den Übersichten und Einzelergebnissen. |
| `ExplorerMenuSettings` | Vergleicht den registrierten Programmpfad mit der aktuellen Kopie und beachtet dabei die Regeln des Dateisystems zur Groß- und Kleinschreibung. Speichert Änderungen am Explorer-Menü zusammen mit den Programmeinstellungen. |

Bei der Suche nach `test` in `test2\asdf.txt` liegt der Treffer zum Beispiel im Ordnernamen. Presentation liefert über `ISearchHit` den Pfad und den passenden Textbereich. UI hebt diesen Bereich hervor und stellt über `ILocalizedStrings` die Texte für den Tooltip bereit. Beim Sprachwechsel ändert sich die Überschrift, ohne die Suche erneut auszuführen.

Wenn du die Bibliotheken direkt verwendest, ersetze den Verweis auf `FileScope.Shared` durch die benötigten Projekte, importiere für die gemeinsamen Typen `FileScope.Contracts` und kompiliere dein Projekt neu. `MissingPath.From` ist eine statische Erweiterung in `FileScope.Core.Files`. `ZoneIdentifier.Read` liefert jetzt ein `ZoneIdentifierResult`. Die Formate für Einstellungen und Vorgangsjournale bleiben gleich.

Die Prüfsummenberechnung funktioniert auch außerhalb von Windows. Die native Authenticode-Prüfung meldet dort `UnsupportedPlatform`.

### Architekturprüfungen

Bei einem Verstoß gegen eine der fünf Regeln aus [#85](https://github.com/ixylon88/FileScope/issues/85) schlägt der Build fehl. [FileScope.Analyzers](build/FileScope.Analyzers) prüft beim Kompilieren alle Produktionsprojekte. Die CI kontrolliert, dass weder der Analyzer noch Roslyn-DLLs in den Paketen landen.

| Regel | Schweregrad | Was Roslyn meldet |
| --- | --- | --- |
| `FSARCH001` | **Fehler** | Code in `FileScope.UI` oder `FileScope.Presentation` ruft Core-Methoden auf oder übergibt sie als Delegates, etwa an `Task.Run`. |
| `FSARCH002` | **Fehler** | Ein Projekt verweist auf eine unzulässige Schicht. Der Compiler sieht dabei auch indirekte Referenzen, die er für die jeweilige Zielplattform erhält. |
| `FSARCH003` | **Fehler** | Eine Methode, ein Konstruktor oder ein Eigenschaftszugriff in `FileScope.Contracts` hat eine eigene Implementierung. Standardwerte für optionale Parameter sind zulässig. |
| `FSARCH004` | **Fehler** | Code in UI oder Presentation greift über die geprüften `System.IO`-APIs auf Dateien oder Ordner zu. Das gilt für alle Namespaces. |
| `FSARCH005` | **Fehler** | Eine portable Schicht verweist auf `PresentationCore`, `PresentationFramework` oder `System.Xaml`. |

[FileScope.Architecture.Tests](tests/FileScope.Architecture.Tests) prüft die Regeln und ihre Schweregrade. Die Tests gleichen auch beide Grafiken mit den Projektdateien ab. In [ArchitectureLayers.svg](docs/ArchitectureLayers.svg) prüfen sie die Zuordnung der Projekte zu den Ringen und die Verweise innerhalb eines Rings. In [ProjectDependencies.svg](docs/ProjectDependencies.svg) prüfen sie Projektnamen, Zielframeworks und direkte Verweise. Beide Sprachfassungen verwenden dieselben Grafiken.

Mit diesem Befehl prüft der Compiler die gesamte Projektmappe.

```powershell
dotnet build FileScope.sln -c Release --no-incremental
```

Mit `./Verify.ps1` laufen unter Windows zusätzlich die Tests. Sie prüfen auch die Verweise der kompilierten Bibliotheken und die Zuordnung der Dienste zu beiden Anwendungen.

### Gemeinsame Dienste

**Prüfsummen.** `StreamChecksumService` liest Blöcke von bis zu 128 KiB und übergibt jeden Block an alle ausgewählten Algorithmen. FileScope berechnet die gewünschten Prüfsummen in einem Durchlauf. DuplicateFinder berechnet Prüfsummen für Größenkandidaten und bestätigt Treffer mit einem byteweisen Inhaltsvergleich.

**Dateiauswahl zwischen den Anwendungen übergeben.** DuplicateFinder startet FileScope mit einer Übergabe-ID. `FileSelectionTransfer` übermittelt die ausgewählten Pfade als JSON über eine Named Pipe, die auf das aktuelle Windows-Konto beschränkt ist. Die Pfade stehen damit nicht in der Befehlszeile.

### Vorgangsjournal

Beide Anwendungen verwenden ein gemeinsames Vorgangsjournal aus `FileScope.Core`. Vor der ersten Verschiebung übernimmt der jeweilige Dienst die Auswahl in eine eigene Liste. Aus ihr schreibt er die Quellpfade ins Journal und arbeitet sie in derselben Reihenfolge ab. Bei der automatischen Bereinigung hält DuplicateFinder in dieser Liste auch die vorgesehenen Vergleichsdateien fest. Unmittelbar vor dem Dateisystem- oder Papierkorbaufruf schreibt sie den aktuellen Eintrag und nach der Rückkehr das Ergebnis. Jede dieser Schreiboperationen leert auch den Dateipuffer. Bei einem Schreibfehler stoppt der Stapel vor der nächsten Datei. FileScope speichert pro bearbeiteter Datei auch den Ergebniscode und den vom Verschiebedienst gemeldeten Zielpfad. Beim Wiederöffnen erscheint der Grund in der aktuellen Sprache. Bei älteren übersprungenen Einträgen zeigt der Bericht den gespeicherten Quellpfad. Eine unvollständige letzte Zeile lässt die früheren Einträge gültig.

Jeder Auftrag hat eine eigene Datei unter `%LOCALAPPDATA%\FileScope\Operations` beziehungsweise `%LOCALAPPDATA%\DuplicateFinder\Operations`. Ein exklusiver Lese- oder Schreibzugriff schützt aktive Aufträge und bereits geöffnete Berichte vor anderen Instanzen. Suchen, Hashen und Vergleichen benötigen kein Journal.

### Einfache Infrastruktur

Beide Anwendungen folgen dem KISS-Prinzip. Schnittstellen trennen WPF von der Fachlogik, machen Analyseverfahren austauschbar und erlauben es, in Tests eigene Dienste einzusetzen. Der vollständige Quelltext liegt bei. Beide Anwendungen kommen zur Laufzeit ohne zusätzliche Bibliothekspakete aus.

- **Abhängigkeiten:** Konstruktor-Injektion und die direkte Zusammenstellung in `App.OnStartup` machen die Abhängigkeiten sichtbar. Dafür werden weder ein DI-Container noch ein Generic Host benötigt.
- **Fehlerdiagnose:** Ein Logging-Framework wird derzeit nicht verwendet. Analysefehler und optionale Metadatenprobleme erscheinen in den Ergebniszeilen und Diagnosedetails; Einstellungsfehler werden im Optionsfenster gemeldet. So bleiben diese Fehler unmittelbar bei der betreffenden Aktion sichtbar.

Automatisierte Tests und Logging erfüllen unterschiedliche Aufgaben: Tests prüfen bekannte Fälle und schützen vor Regressionen. Ein Laufzeitprotokoll kann zusätzlich helfen, zeitabhängige oder rechnerspezifische Fehler nachzuvollziehen, die sich in der Testumgebung nicht reproduzieren lassen. Auch umfangreiche Tests ersetzen diese Beobachtungsmöglichkeit nicht. Gezieltes Logging lässt sich ergänzen, sobald ein konkreter Diagnosebedarf dies rechtfertigt.

MVVM trennt View, ViewModel und Domänenmodelle. Code-behind beschränkt sich auf Darstellungsaufgaben: Fensterlebenszyklus einschließlich Größenwiederherstellung, Öffnen der Options- und Infodialoge, Anzeige fester Programminformationen und Sichtbarhalten der ausgewählten Listenzeile. Der Infodialog benötigt dafür kein zusätzliches ViewModel; Browseraufrufe liegen hinter `IExternalLinkService`. `INotifyPropertyChanged` sowie `ICollectionView` aktualisieren und filtern die Darstellung.

In FileScope und DuplicateFinder binden Aktionsschaltflächen an `ICommand`. `CanExecute` steuert die Verfügbarkeit eines Befehls auch für zugehörige Tastenkürzel. Beide Apps verwenden die gemeinsamen Klassen `RelayCommand` und `AsyncRelayCommand` sowie vorhandene WPF-Befehle wie `ApplicationCommands.Help`. Befehle für das Öffnen und Schließen eines Dialogs können im Fenster liegen. Auswahlwechsel und Fensterereignisse bleiben bei den zuständigen WPF-Steuerelementen.

Das Menüband ist eine gruppierte native WPF-Befehlsleiste im Fluent-Stil, **kein zusätzlicher Ribbon-Control-Anbieter**. Der WPF-Tabellentyp heißt `DataGrid`; `DataGridView` gehört zu Windows Forms.

### Gemeinsame Komponenten

| Projekt / Komponente | Aufgabe |
| --- | --- |
| `IChecksumStrategy` / Factory | Strategy und Factory für inkrementelle Hashberechnungen. Pro Datei werden neue, anschließend entsorgte Strategieinstanzen erzeugt. |
| `ISignatureInspector` | Austauschschnittstelle für Signaturprüfung; implementiert durch `WindowsAuthenticodeInspector`. |
| `App.xaml.cs` | Composition Root: Abhängigkeiten werden per Konstruktor injiziert. Kein Service Locator und kein DI-Container erforderlich. |
| `RelayCommand` / `AsyncRelayCommand` | Command Pattern; asynchrone Ausführung mit Fehlerbehandlung und Schutz vor Mehrfachstart. |
| `AboutWindow` / `IExternalLinkService` | Reine Programminformationen, Version aus der App-Assembly und eingebetteter Lizenztext. Ein kleiner austauschbarer Dienst öffnet HTTPS-Projektlinks; UI-Prüfungen ersetzen ihn, ohne einen Browser zu starten. |
| `ShortcutsDialog` | Gemeinsame lokalisierte Übersicht und Bindung an `ApplicationCommands.Help` für Knopf und F1. Jede App ergänzt ihre eigenen Aktionen. Beide Ergebnistabellen verwenden denselben WPF-Stil für Zeilenauswahl und Kopieren mit Spaltenüberschriften. |
| `ColumnOrderEditor` / `ColumnLayoutBehavior` | Beide Apps verwenden denselben Reiter in `FileScope.UI` für Sichtbarkeit, Reihenfolge und Breite der Spalten. Jede App liefert ihre Spalten-IDs und legt fest, wann eine Spalte verfügbar ist. |
| `IThemeService` / `ThemeService` | WPF-unabhängiger Vertrag für das Design; die konkrete Implementierung koordiniert die Farbpalette mit dem nativen Fluent-`ThemeMode`. |
| `SignatureGroup` | Gemeinsame, WPF-unabhängige Zuordnung für feste Statuscodes, lokalisierte Anzeige und Verschiebegruppen; unterscheidet gültige Online-/Cache-Ergebnisse. |
| `IFileMoveReportService` / `ReportDialog` | Der Dienst öffnet den gemeinsamen Berichtsdialog aus `FileScope.UI` und lässt sich im UI-Test ersetzen. FileScope zeigt einen frei markierbaren Berichtstext, DuplicateFinder eine virtualisierte Liste der betroffenen Pfade. Beim manuellen Verschieben in den Papierkorb fordert der Dialog eine ausdrückliche Bestätigung. |
| `IFileShellService` / `FileShellService` | Öffnet Dateien, die App-Auswahl oder Eigenschaften, markiert Dateien im Explorer und kopiert Pfade. UI-Tests ersetzen den Dienst. |
| `StatusBadge` / `StatusToneConverter` | Wiederverwendbares UI-Element mit Text und Farbrolle. Eine zentrale Zuordnung übersetzt Verarbeitungs- und Signaturzustände in diese Rollen; Rundung, Abstände und Palette sind im gemeinsamen Control definiert. |

Bei `AboutWindow.Create(width: 800, height: 640)` und `ShortcutsWindow.Create(height: 600)` lässt sich die Startgröße pro Aufruf in WPF-Einheiten wählen. Ohne gespeicherte Nutzergröße gilt pro Maß die Vorgabe am Aufruf, bei ausgelassenen Maßen der XAML-Standard. Sobald der Nutzer einen Dialog in der Größe ändert oder maximiert, hat seine Einstellung beim nächsten Öffnen Vorrang. Beide Apps speichern „Über“ und „Tastenkürzel“ getrennt. Die Fenster berücksichtigen ihre Mindestgröße und den verfügbaren Arbeitsbereich.

Für die gemeinsame Startgröße von „Über“ und die Startgröße jedes Optionsfensters sind `Width` und `Height` am jeweiligen Wurzelelement `Window` maßgeblich. [Über](src/FileScope.UI/Dialogs/AboutDialog.xaml) · [Optionen in FileScope](src/FileScope.App/OptionsWindow.xaml) · [Optionen in DuplicateFinder](src/DuplicateFinder.App/OptionsWindow.xaml)

#### Theme-Umschaltung

`IThemeService` und `AppTheme` liegen getrennt von der WPF-Implementierung. Dadurch können die Präsentationstests `OptionsViewModel` mit einem kontrollierten Testdienst ausführen, ohne WPF einzubinden. `ThemeService` ersetzt auf dem UI-Dispatcher ausschließlich die eigene Palette und aktualisiert zugleich `Application.ThemeMode`; die übrigen Ressourcen bleiben erhalten. Auch beim ersten Einsatz ohne Palette werden beide Teile synchronisiert. Ein erneuter Aufruf mit demselben bereits initialisierten Design erzeugt keine neuen Ressourcen.

Die beiden XAML-Paletten stellen dieselben Ressourcenschlüssel bereit. `DynamicResource` aktualisiert bestehende Text- und Badge-Farben beim Austausch. Beim Öffnen merkt sich `OptionsViewModel` die Auswahl. Der Dialog wendet das gewählte Design sofort an. Scheitert das Speichern, bleibt der Dialog mit der Vorschau und einem Fehlerhinweis geöffnet. Man kann **Speichern** erneut versuchen oder **Abbrechen** wählen.

### Sprachressourcen

Gemeinsame Beschriftungen wie **Speichern**, **Abbrechen** und die Designauswahl stehen in `src/FileScope.UI/Resources`. Die Texte für das jeweilige Produkt liegen in `src/FileScope.App/Resources` und `src/DuplicateFinder.App/Resources`. So kann beispielsweise der gemeinsame Über-Dialog für jede App eine eigene Funktionsbeschreibung anzeigen.

| Datei | Sprache |
| --- | --- |
| `Strings.resx` | Englisch, Fallback |
| `Strings.de.resx` | Deutsch |
| `Strings.zh-Hans.resx` | Vereinfachtes Chinesisch |

`LocExtension` bindet XAML-Texte an den `LocalizationService`. Status- und Fehlercodes bleiben in der Kernbibliothek sprachneutral. Vorhandene Zeilen und Filterauswahlen werden beim Umschalten aktualisiert. Technische Ausnahmebeschreibungen von Betriebssystem/.NET und originale Zertifikatsfelder bleiben unverändert. Der Start verwendet die Windows-UI-Sprache, sofern unterstützt, sonst Englisch.

### Native Windows-API-Anbindung (P/Invoke)

Die Windows-Anbindung besteht aus C#-Deklarationen und Aufrufen nativer Systemfunktionen über P/Invoke. Die verschachtelten `Native`-Klassen bündeln die Importdeklarationen und Speicherlayouts; die Inspector-Klassen übersetzen deren Ergebnisse in die Core-Modelle. Die untersuchten EXE-/DLL-Dateien werden dabei als Daten gelesen. Geladen werden die benötigten Windows-Systembibliotheken aus `System32`.

| Aufgabe | Windows-API / Systembibliothek | Zuständige Klasse |
| --- | --- | --- |
| Eingebettete Signaturen prüfen | `WinVerifyTrust` in `wintrust.dll` | `WindowsAuthenticodeInspector` |
| Katalogzuordnungen finden und prüfen | `CryptCATOpen`, `CryptCATEnumerateMember`, `CryptCATAdminCalcHashFromFileHandle2`, `CryptCATAdminEnumCatalogFromHash` und `WinVerifyTrust` in `wintrust.dll` | `WindowsCatalogIndex`, `WindowsAuthenticodeInspector.VerifyMember` |
| Unterzeichner, Zertifikate und Zeitstempelattribute aus dem Prüfzustand lesen | `WTHelperProvDataFromStateData`, `WTHelperGetProvSignerFromChain`, `WTHelperGetProvCertFromChain` in `wintrust.dll` | `WindowsAuthenticodeInspector` |
| Nativen Dateizeiger bei Versions- und Katalogprüfungen sichern und zurücksetzen | `SetFilePointerEx` in `kernel32.dll` | `WindowsFilePointer` |
| App auswählen, Eigenschaften anzeigen und Datei im Explorer markieren | `SHOpenWithDialog`, `SHObjectProperties`, `SHParseDisplayName`, `SHOpenFolderAndSelectItems` in `shell32.dll`; `CoInitializeEx` / `CoUninitialize` in `ole32.dll` | `FileShellService` in [AppServices/Shell](src/AppServices/Shell) für beide Apps |

#### Besitz und Lebensdauer nativer Ressourcen

| Ressource | Besitz und Freigabe |
| --- | --- |
| `WINTRUST_FILE_INFO`, dessen UTF-16-Pfad und `WINTRUST_SIGNATURE_SETTINGS` | `WindowsAuthenticodeInspector` reserviert die Eingabeblöcke. Im `finally` räumt `DestroyStructure` den marshalierten Pfad auf; `FreeHGlobal` gibt die selbst reservierten Blöcke frei. |
| WinTrust-Prüfzustand und daraus geliehene Zeiger | Windows besitzt die Unterzeichner- und Zertifikatsstrukturen. Nach jeder Signatur schließt `WTD_STATEACTION_CLOSE` den Prüfzustand, auch nach einer fehlgeschlagenen Prüfung. Bis dahin werden benötigte Werte in verwaltete Strings, Bytearrays und Modelle kopiert. |
| Shell-Elementliste (PIDL) für den Explorer-Aufruf | `SHParseDisplayName` liefert den Speicher. `FileShellService` gibt ihn im `finally` mit `Marshal.FreeCoTaskMem` frei und gleicht erfolgreiche COM-Initialisierung auf demselben Thread mit `CoUninitialize` aus. |

`WINTRUST_FILE_INFO` enthält einen rohen Handle-Wert. `GC.KeepAlive(stream)` hält deshalb den verwalteten Besitzer bis nach dem nativen Aufruf und dem Aufräumen erreichbar; gegen ein ausdrückliches, gleichzeitiges `Dispose` durch einen anderen Aufrufer schützt dies nicht. Die Lebensdauer des WinTrust-Prüfzustands und die des Datei-Handles sind getrennt. Siehe [WINTRUST_DATA: Prüfzustand schließen](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data) und [GetFileVersionInfoByHandle: Pufferfreigabe](https://learn.microsoft.com/en-us/windows/win32/menurc/getfileversioninfobyhandle).

#### Datenlayout, Rückgabewerte und Abbruch

Die Interop-Strukturen verwenden `LayoutKind.Sequential` und die native Standardausrichtung. `DWORD` und Windows-`BOOL` bleiben 32 Bit breit, Handles und Zeiger folgen der Prozessarchitektur. `FILETIME` wird durch zwei `DWORD`-Felder abgebildet, damit seine Ausrichtung erhalten bleibt. Die Strukturgrößen und wichtige Feldabstände werden in `FileScope.Core.Tests` kontrolliert. Vor dem Kopieren von Versionsstrings werden Zeiger und Längen gegen den zurückgegebenen Puffer geprüft; bei `VerQueryValueW` zählen Stringlängen UTF-16-Zeichen, die Länge der Übersetzungstabelle dagegen Bytes. Siehe [VerQueryValueW](https://learn.microsoft.com/en-us/windows/win32/api/winver/nf-winver-verqueryvaluew).

`WinVerifyTrust` liefert seinen Prüfstatus unmittelbar als `LONG`; ausschließlich `0` bedeutet Erfolg. Der Code verwendet dafür weder `GetLastError` noch einen allgemeinen HRESULT-Erfolgstest. Bei der Versionsabfrage und den Dateizeigerfunktionen gilt dagegen der BOOL-/LastError-Vertrag: Ein Fehlercode wird direkt nach dem fehlgeschlagenen Aufruf gesichert. Erwartete Fehler optionaler Metadaten werden als Diagnose zurückgegeben, während bereits berechnete Hashes erhalten bleiben. Siehe [WinVerifyTrust: Rückgabewert](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/nf-wintrust-winverifytrust).

Native Prüfaufrufe laufen synchron. Abbruchwünsche werden an den vorgesehenen Grenzen vor bzw. nach diesen Aufrufen ausgewertet; ein laufender Windows-Aufruf wird nicht gewaltsam unterbrochen. Die Freigabe eigener Speicherblöcke, das Schließen des Prüfzustands und die Wiederherstellung der Position nach Versionsabfragen liegen deshalb in `finally`-Blöcken.

#### Signaturmetadaten und Online-Sperrprüfung

`WINTRUST_SIGNATURE_SETTINGS` wählt die eingebetteten Signaturen einzeln aus. Die erste Prüfung ermittelt zusätzlich die Anzahl weiterer Signaturen; jede Prüfung erhält einen eigenen WinTrust-Zustand. Das Auslesen eines Zertifikats hebt einen negativen Prüfstatus nicht auf. `AuthenticodeTimestampReader` verarbeitet ausschließlich kopierte ASN.1-Metadaten; die Vertrauensentscheidung stammt weiterhin aus der Windows-Prüfung.

Die Sperrprüfung bleibt in beiden Modi aktiv. Für `OfflineCache` setzt der Inspector zusätzlich `WTD_CACHE_ONLY_URL_RETRIEVAL` (`0x1000`). Im Online-Modus entfällt dieses Flag: Windows darf Netzwerkzugriffe ausführen und weiterhin gültige Cache-Daten verwenden. Die gesetzten Provider-Flags prüfen die Zertifikatskette ohne Stammzertifikat und schließen MD2-/MD4-Signaturen aus. Siehe [WINTRUST_DATA: Provider-Flags](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data).

#### Dateikontextmenü und Explorer

Nur der ausdrückliche Befehl **Öffnen** übergibt den vollständigen Dateipfad mit `UseShellExecute = true` an die Windows-Standardaktion. **Öffnen mit…** ruft die [Windows-App-Auswahl](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shopenwithdialog) auf. Beide Befehle prüfen vorab im Hintergrund, ob die Datei existiert. Das Kopieren von Pfaden benötigt keinen Dateizugriff.

Die Dateieigenschaften werden mit `SHObjectProperties` (`SHOP_FILEPATH`) auf dem WPF-Thread und mit dem Hauptfenster als Besitzer geöffnet. Die Pfadauflösung für den Explorer läuft dagegen zusammen mit der Auswahl auf einem COM-initialisierten Hintergrundthread. Bei `SHOpenFolderAndSelectItems` bedeutet `cidl = 0`, dass die PIDL die auszuwählende Datei bezeichnet; Windows öffnet deren übergeordneten Ordner. Damit entfällt das Zusammensetzen einer Explorer-Befehlszeile. Die Importe verwenden `LibraryImport`, UTF-16-Pfade und `System32`-Suchpfade; `IntPtr` bleibt für x64 und ARM64 passend. Siehe [SHObjectProperties](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shobjectproperties), [SHParseDisplayName](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shparsedisplayname) und [SHOpenFolderAndSelectItems](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shopenfolderandselectitems).

Die einzelnen Aufrufe haben folgende Verträge:

| Aufruf | Verwendung in beiden Anwendungen | Rückgabe und Lebensdauer |
| --- | --- | --- |
| `SHOpenWithDialog` | Das Hauptfenster besitzt den Dialog. `OPENASINFO` enthält den UTF-16-Pfad, eine leere Klassenangabe und `OAIF_EXEC`. | Der Pfad bleibt während des Aufrufs fixiert. Abbrechen löst keine Fehlermeldung aus. |
| `SHObjectProperties` | Geliehener Fenster-Handle, `SHOP_FILEPATH = 0x2`, vollständiger Dateipfad und `null` für die Standard-Eigenschaftsseite. | Windows-`BOOL` mit 32 Bit: ungleich null bedeutet, dass der Eigenschaften-Befehl erfolgreich aufgerufen wurde. Der Fenster-Handle bleibt Eigentum von WPF. |
| `SHParseDisplayName` | Löst den Pfad in eine absolute Shell-Elementliste (PIDL) auf. Bindungskontext und Attributmaske sind null bzw. `0`; es werden keine Attribute abgefragt. | `HRESULT`; bei Erfolg erhält der Aufrufer den PIDL-Speicher und muss ihn freigeben. |
| `SHOpenFolderAndSelectItems` | Erhält die Datei-PIDL, `cidl = 0`, kein Array von Unterelementen und Flags `0` für die normale Auswahl. | `HRESULT`; die PIDL wird nur ausgeliehen und bleibt bis zum Ende des Aufrufs gültig. |
| `CoInitializeEx` | Initialisiert COM auf dem ausführenden Hintergrundthread mit `COINIT_MULTITHREADED = 0` (MTA); der reservierte Parameter ist null. | `S_OK = 0` und `S_FALSE = 1` gelten als Erfolg. Auch `S_FALSE` muss durch einen eigenen `CoUninitialize`-Aufruf ausgeglichen werden. |
| `CoUninitialize` | Gleicht die erfolgreiche Initialisierung im `finally` auf demselben Thread aus. | Kein Rückgabewert; wird auch nach fehlgeschlagener Pfadauflösung oder Auswahl ausgeführt, jedoch nicht nach fehlgeschlagener Initialisierung. |
| `Marshal.FreeCoTaskMem` | Verwalteter Aufruf der COM-Speicherfreigabe für die PIDL im `finally`, vor `CoUninitialize`. | Gibt den COM-Speicher frei; `IntPtr.Zero` ist zulässig. Dies schließt weder eine Datei noch das Explorer-Fenster. |

Der gesamte Explorer-Auftrag läuft in einem synchronen `Task.Run`-Delegaten ohne `await` im Inneren. Damit bleiben COM-Initialisierung, Pfadauflösung, Auswahl und Freigabe auf demselben Thread. Der Dienst behandelt jedes negative `HRESULT` als Fehlschlag und gibt `false` zurück. Dies gilt hier auch für `RPC_E_CHANGED_MODE`, weil dieser Auftrag einen erfolgreich initialisierten MTA-Kontext voraussetzt. Nach gescheiterter Initialisierung wird kein `CoUninitialize` aufgerufen. Die Shell-Importe verwenden keinen `GetLastError`-Vertrag. Siehe [CoInitializeEx](https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-coinitializeex) und [CoUninitialize](https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-couninitialize).

Die PIDL enthält die Shell-Identität des Elements und ist kein geöffneter Datei-Handle. Ihr Speicher stammt aus dem COM-Task-Allocator; deshalb wird er mit `Marshal.FreeCoTaskMem` freigegeben. Der gemeinsame Analyse-Handle wird für diese Benutzeraktionen nicht übernommen. Die Shell darf zusätzliche Dateizugriffe durchführen. Ein erfolgreicher Dienstaufruf bestätigt das native Ergebnis; FileScope überwacht anschließend nicht, ob oder wie lange die Auswahl im Explorer sichtbar bleibt. Siehe [PIDL-Speicherfreigabe](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-ilfree#remarks) und [Marshal.FreeCoTaskMem](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.marshal.freecotaskmem).

## Entwicklung und Tests

Beide Anwendungen verwenden Microsoft-Analyzer und MSTest. Führe die folgenden Befehle im Stammverzeichnis des Repositorys aus.

### Aus dem Quelltext bauen

Installiere unter Windows genau die in [`global.json`](global.json) angegebene Version des **.NET SDK**. Durch `rollForward: disable` kann eine neuere Version das festgelegte SDK nicht ersetzen. Andere SDKs können parallel installiert bleiben. Die erste Paketwiederherstellung kann eine Internetverbindung erfordern.

Klone das Repository oder entpacke das Quelltext-ZIP. Im Stammverzeichnis kannst du die Projektmappe bauen und eine der beiden Anwendungen starten.

```powershell
dotnet build FileScope.sln -c Release
```

| Anwendung | Mit der .NET-CLI starten | Mit PowerShell bauen und starten |
| --- | --- | --- |
| FileScope | `dotnet run --project src/FileScope.App -c Release` | `.\Build.ps1 -Application FileScope -Run` |
| DuplicateFinder | `dotnet run --project src/DuplicateFinder.App -c Release` | `.\Build.ps1 -Application DuplicateFinder -Run` |

Für Windows auf ARM64 ergänzt du den PowerShell-Befehl um `-Runtime win-arm64`. Ohne `-Application` baut `Build.ps1` die Projektmappe und verwendet für `-Run` und `-Publish` standardmäßig FileScope.

**Visual Studio.** Installiere den Workload **.NET-Desktopentwicklung**, öffne `FileScope.sln`, wähle `FileScope.App` oder `DuplicateFinder.App` als Startprojekt und drücke **F5**.

**Visual Studio Code.** Öffne `FileScope.code-workspace`. **Strg+Umschalt+B** startet den standardmäßigen Release-Build. Starte die Programmdatei aus dem im Terminal angezeigten Ausgabeordner.

### VS-Code-Workspace-Tasks

In `FileScope.code-workspace` unter **Terminal → Task ausführen** nach `Solution:`, `FileScope:` oder `DuplicateFinder:` suchen. **Strg+Umschalt+B** baut die gesamte Solution. Alle Aufgaben verwenden `-Restore` und zeigen den Aufruf von `dotnet restore` als eigenen Schritt. Der Standard-Testtask **Solution: Verify** (`.\Verify.ps1 -Restore`) prüft beide Anwendungen. **FileScope: Verify** und **DuplicateFinder: Verify** prüfen die gewählte App samt ihren Abhängigkeiten.

| Task hinter dem App-Namen | `FileScope:` | `DuplicateFinder:` |
| --- | --- | --- |
| `Build (Release)` | `.\Build.ps1 -Restore` | `.\Build.ps1 -Restore -Application DuplicateFinder` |
| `Run (win-x64)` | — | `.\Build.ps1 -Restore -Application DuplicateFinder -Run -Runtime win-x64` |
| `Verify` | `.\Verify.ps1 -Restore -Application FileScope` | `.\Verify.ps1 -Restore -Application DuplicateFinder` |
| `Verify (win-x64)` | `.\Verify.ps1 -Restore -Application FileScope -Runtime win-x64` | `.\Verify.ps1 -Restore -Application DuplicateFinder -Runtime win-x64` |
| `Publish (win-x64)` | `.\Build.ps1 -Restore -Publish -Runtime win-x64` | `.\Build.ps1 -Restore -Application DuplicateFinder -Publish -Runtime win-x64` |
| `Publish self-contained (win-x64)` | `.\Build.ps1 -Restore -Publish -Runtime win-x64 -SelfContained` | `.\Build.ps1 -Restore -Application DuplicateFinder -Publish -Runtime win-x64 -SelfContained` |

Jede Aufgabe mit `win-x64` im Namen gibt es auch für `win-arm64`. Die Tasks starten Windows PowerShell im Repository. Für den Aufruf im Terminal eignet sich auch PowerShell 7. Das SDK aus `global.json` muss über `dotnet` erreichbar sein. Mit `-NoColor` oder `NO_COLOR` lassen sich die Skriptfarben abschalten.

### GitHub-CI

Der Workflow **CI** prüft Pushes und Pull Requests für `dev`, `main` und `master`.
Er kann außerdem unter **Actions → CI → Run workflow** manuell gestartet werden.
`Verify.ps1` läuft auf Windows x64 und Windows ARM64, jeweils einschließlich der
nativen Prüfungen und WPF-Tests. Das SDK stammt aus `global.json`.

Die CI baut jedes der acht Release-ZIPs zweimal in verschiedenen Arbeitsverzeichnissen. Sie vergleicht die veröffentlichten Dateien und die ZIPs per SHA-256 und prüft, ob die hochgeladenen Bytes übereinstimmen. Unter **Artifacts** liegen sieben Tage lang die ZIPs und je Architektur ein eigener Prüfbericht `FileScope-reproducibility-<Runtime>`.

Bei Pull Requests enden die ZIP-Namen auf `-PR<Nummer>-<Merge-Commit>-<Versuch>.zip`. Die Prüfberichte verwenden die ursprünglichen Paketnamen. Bei Pushes und Pull Requests testet die CI DuplicateFinder auch in Debug. Für die Debug-Pakete mit enthaltener Runtime unter **CI → Run workflow** die Option `debug_package` wählen.

### Einen Build reproduzieren

Der Vergleich baut beide Anwendungen mit und ohne Runtime aus dem eingecheckten Stand `HEAD`. Dafür ist die vollständige Git-Historie mit Versions-Tags nötig. Beim Nachbau müssen Commit, SDK, Abhängigkeiten und Diagnoseeinstellung mit dem ursprünglichen Build übereinstimmen. Für eine CI-Vorabversion oder einen Release-Kandidaten vorab `$env:FileScopeCrashDiagnostics = 'true'` setzen. Stabile Releases verwenden den Standardwert `false`. Die geprüften ZIPs und Prüfsummen liegen unter `artifacts/packages/`.

```powershell
.\scripts\Test-ReproducibleBuild.ps1 -Runtime win-x64
.\scripts\Test-ReproducibleBuild.ps1 -Runtime win-arm64
```

Für ein einzelnes Release-ZIP genügt in den folgenden Beispielen `-Package` statt `-Publish`. [Build- und Release-Anleitung](docs/BUILD-RELEASE.md#release-pakete-reproduzieren)

### Windows-Ausgabe mit und ohne Runtime

Mit `-Application` wählst du die Anwendung aus. Für beide gelten dieselben Optionen für Laufzeitumgebung und Pakettyp.

```powershell
.\Build.ps1 -Application FileScope -Publish -Runtime win-x64
.\Build.ps1 -Application DuplicateFinder -Publish -Runtime win-x64
.\Build.ps1 -Application FileScope -Publish -Runtime win-arm64 -SelfContained
.\Build.ps1 -Application DuplicateFinder -Publish -Runtime win-arm64 -SelfContained
```

Beide Apps veröffentlichen nach `artifacts/publish/<Produkt>/<Runtime>/`. Ohne `-Application` entsteht zum Beispiel `artifacts/publish/FileScope/win-x64/`, mit `-Application DuplicateFinder` entsprechend `artifacts/publish/DuplicateFinder/win-x64/`. Mit `-SelfContained` heißt der letzte Ordner etwa `win-x64_self-contained`. Vor jedem Publish wird ausschließlich dieser Ausgabeordner geleert. Den **gesamten** Ordner weitergeben, einschließlich `de` und `zh-Hans`; diese enthalten die Sprachressourcen. Ohne `-SelfContained` wird explizit framework-dependent veröffentlicht: Auf dem Zielrechner muss die passende **.NET 10 Desktop Runtime** installiert sein. Mit `-SelfContained` ist sie enthalten. Beide Varianten werden nicht getrimmt.

Für self-contained setzt das Skript `TargetLatestRuntimePatch=true`: Gebündelt wird der vom festgelegten SDK bekannte Runtime-Patchstand. Das ist keine Suche nach einer beliebigen neuesten Online-Version. Ein SDK-Update wird bewusst in `global.json` vorgenommen und anschließend geprüft. Die Build-Dokumentation erläutert SDK und Runtime, die [tagbasierten Releases](docs/BUILD-RELEASE.md#tagbasierte-releases) und das geplante WiX-Setup.

`Build.ps1 -Publish -Runtime win-arm64` kann auch auf Windows x64 bauen. Zum **Ausführen** wird dagegen ein passendes Windows-System benötigt. `-Run` startet nach einem Publish die erzeugte `FileScope.App.exe` bzw. `DuplicateFinder.App.exe`. Beim normalen Build startet es die gewählte Anwendung aus ihrem Build-Ordner. Beim Lösungsbuild übersetzt das Skript `-Runtime` ausschließlich in die passende `Platform`; `dotnet build FileScope.sln` erhält keinen RID. Die Plattform trennt die normalen Ausgabeordner, zum Beispiel `src/FileScope.App/bin/Arm64/Release/net10.0-windows`. `-Run` verwendet dieselbe Plattform ohne RID und findet dadurch genau diesen Build. Erst die gezielten Projektaufrufe für Publish und architekturspezifische Tests erhalten `--runtime`. Ohne `-Runtime` verwendet Verify beim Lösungsbuild `Any CPU`.

**Plattformunterstützung**: Windows x64 und Windows ARM64. Die ARM64-Version wurde unter Windows 11 in Parallels Desktop erfolgreich getestet. Weitere Zielarchitekturen können über den Runtime-Parameter gewählt werden.

### Überprüfung

```powershell
.\Verify.ps1
.\Verify.ps1 -Runtime win-x64
.\Verify.ps1 -Runtime win-arm64
```

Standardmäßig baut `Verify.ps1` die gesamte Projektmappe und startet unter Windows alle sechs MSTest-Projekte. Mit `-Application FileScope` laufen die FileScope-Core-Tests, die zugehörigen Präsentationstests und die FileScope-UI-Tests. Mit `-Application DuplicateFinder` laufen beide Core-Testsuiten, die gemeinsamen und DuplicateFinder-spezifischen Präsentationstests sowie die DuplicateFinder-UI-Tests. Die Architekturtests und die gemeinsamen PowerShell-Prüfungen gehören zu jedem Lauf. ARM64-Tests benötigen Windows ARM64. TRX-Berichte stehen unter `artifacts/test-results/<Lauf-ID>` und in der CI auch bei fehlgeschlagenen Tests als Artefakte bereit.

In **Visual Studio** lassen sich dieselben C#-Tests im **Test-Explorer** einzeln
ausführen und debuggen. Auf Windows können alle C#-Tests auch direkt gestartet
werden:

```powershell
dotnet test --solution FileScope.sln -c Release
```

**MSTest** passt durch die Integration in Visual Studio und Konsole, eingebaute
STA-Unterstützung unter Windows und die gebündelte Werkzeugkonfiguration über
`MSTest.Sdk` zu diesem Projekt. Die
[Begründung und Aufgaben des eigenen WPF-Testhosts](docs/BUILD-RELEASE.md#mstest-in-visual-studio-und-konsole)
sind in der weiterführenden Dokumentation erläutert.

Die UI-Prüfungen laden echtes WPF-XAML und arbeiten mit den tatsächlichen
ViewModels, Bindungen und einem STA-Dispatcher. Injizierte Testdienste liefern
kontrollierte Analyseergebnisse und Dialogantworten. So werden unter anderem
Abbruch, Sprach- und Designwechsel, Kontextmenüs, Optionsdialog und
Spaltendarstellung geprüft. Jeder Test kann unabhängig ausgewählt werden;
verbliebene Fenster werden auch nach einem Fehler geschlossen.

Zusätzlich prüfen statische MSTest-Tests Übersetzungsschlüssel und Platzhalter,
Theme-Ressourcen, Spaltenzuordnung und Startbild, ohne ein WPF-Fenster zu öffnen.
Sie laufen mit den Präsentationstests; Python wird dafür nicht mehr benötigt.
Die [Aufteilung zwischen Build, Konsistenz- und Verhaltenstests](docs/BUILD-RELEASE.md#build-konsistenz-und-verhalten)
beschreibt die Zuständigkeiten der einzelnen Prüfungen.

Seit der MSTest-Umstellung zählen die C#-Gruppen **Testfälle einschließlich
Datenzeilen**. Ein Testfall kann mehrere Prüfbedingungen enthalten. Die früheren
Assertion-Zahlen sind deshalb nicht direkt mit diesen Zahlen vergleichbar.
Die sechs MSTest-Projekte haben folgende direkte Projektverweise.

| Testprojekt | Direkte Verweise | Testfälle |
| --- | --- | ---: |
| `FileScope.Architecture.Tests` | `FileScope.Analyzers` | 58 |
| `FileScope.Core.Tests` | `FileScope.Core` | 70 |
| `FileScope.Presentation.Tests` | `FileScope.Core`, `FileScope.Presentation` | 68 |
| `FileScope.Ui.Tests` | `FileScope.App`, `ExplorerSelectionHost` | 88 |
| `DuplicateFinder.Tests` | `DuplicateFinder.Core`, `FileScope.Presentation` | 138 |
| `DuplicateFinder.Ui.Tests` | `DuplicateFinder.App` | 150 |

Die vier Core-Tests unterbrechen einzelne Dateitransfers. Die [WPF-Prozesstests](tests/FileScope.Ui.Tests/JobProcess.cs) starten zusätzlich jede App in einem eigenen Testprozess mit isolierten Dateien, Einstellungen und Journalen. Der Elternprozess wartet auf ein Signal und beendet dann seinen Kindprozess. Er prüft Dateien und Journal, legt am frei gewordenen Pfad eine neue Datei an und startet die App zweimal neu. Ein zurückgestellter Bericht muss erneut erscheinen. Beim Quittieren muss der andere Auftrag erhalten bleiben. In beiden Fällen darf sich kein Transfer wiederholen. Der Abbruch eines reinen Lesevorgangs darf keinen Bericht erzeugen.

[`ExplorerSelectionHost`](tests/ExplorerSelectionHost) nimmt die Explorer-Auswahl in einem eigenen Prozess entgegen. Die CI baut [`CrashProbe`](tests/CrashProbe) separat, um die Absturzbehandlung der veröffentlichten Anwendungen zu prüfen.

Die Handbücher für [FileScope](docs/FILESCOPE.de.md#testabdeckung) und [DuplicateFinder](docs/DUPLICATEFINDER.de.md#testabdeckung) beschreiben die Testfälle der einzelnen Projekte.

**PowerShell-Skripte.** Die Prüfungen decken VS-Code-Aufgaben, App-Auswahl, getrennte Publish-Ordner, Release-Pakete, Fehlerabbruch, Farben, Pfade und gemeinsame Testeinstellungen ab.

Die Suite umfasst **572 C#-Testfälle**. Drei zusätzliche Fälle für Speicherfehler beim Schreiben von Minidumps erhöhen die Zahl in Diagnose-Builds auf **575**. Bei beiden Apps prüfen Tests auch eine nachträglich geänderte Auswahlliste und einen tatsächlich ausgeführten Dateitransfer, dessen Bestätigung ausbleibt. Ausführungsergebnisse und plattformabhängige Fälle stehen im [Prüfstand](VALIDATION.md).

Die Zahlen werden bei Änderungen mitgeführt. Details zu Plattformen, optionalen
Beispieldateien und der Einrichtung stehen in
[`docs/BUILD-RELEASE.md`](docs/BUILD-RELEASE.md#mstest-in-visual-studio-und-konsole),
der genaue Ausführungsstand in [`VALIDATION.md`](VALIDATION.md).
`tests/ScriptChecks.ps1` lässt sich weiterhin separat ohne SDK starten.

**Optional:** Die folgenden Tests verwenden zusätzliche eigene Beispieldateien.
Dieselben Dateien lassen sich auch für den Visual-Studio-Test-Explorer und
`dotnet test` hinterlegen. Die Zuordnung der Parameter und die Einrichtung
beschreibt [Optionale Beispieldateien und gemeinsame Einstellungen](docs/BUILD-RELEASE.md#optionale-beispieldateien-und-gemeinsame-einstellungen).
Ohne diese Angaben werden die beiden Tests ausdrücklich übersprungen;
[die Bedeutung der Testmeldungen](docs/BUILD-RELEASE.md#übersprungene-tests-und-visual-studio-meldungen)
ist dort ebenfalls erklärt.

#### Signatur

Eine bekannte Datei mit eingebetteter Authenticode-Signatur angeben:

```powershell
.\Verify.ps1 -SignedFile 'C:\Pfad\zur\signierten-datei.exe'
```

Der optionale Test liest diese Datei und prüft, dass Unterzeichnerdaten sowie der native Prüfrückgabecode ermittelt werden. Er verändert und startet sie nicht. Vertrauenswürdigkeit wird nicht pauschal angenommen, weil sie vom Rechner, den Stammzertifikaten und Sperrinformationen abhängt.

Der entsprechende Parameter in der `.runsettings`-Datei heißt ebenfalls `SignedFile`.

#### Version

`Verify.ps1` vergleicht unter Windows die neue Abfrage mit `FileVersionInfo`, einschließlich Sprache, PE-/NE-Ressourcen und fehlenden Versionsdaten. Die Prüfungen verwenden absichtlich einen nicht existierenden Dateinamen, um einen unbemerkten Rückgriff auf diesen Pfad auszuschließen, und kontrollieren beide Dateipositionen sowie den nächsten Lesezugriff. Eigene Dateien können zusätzlich angegeben werden:

```powershell
.\Verify.ps1 -VersionFile "D:\Testdateien\VBRUN300.DLL", "D:\Testdateien\DMSGEW.EXE"
```

Der Skriptparameter `-VersionFile` entspricht `VersionFiles` in der
`.runsettings`-Datei; dort werden die Pfade als JSON-Array hinterlegt.

Der tatsächliche Ausführungsstand der mitgelieferten Version steht in [`VALIDATION.md`](VALIDATION.md).

### Code-Stil

Die `.editorconfig` ist nach Themen und Regel-IDs geordnet; jede Einstellung trägt einen kurzen Kommentar. [Einstellungen und Erklärungen nebeneinander](docs/EDITORCONFIG.md). Die engeren Testausnahmen stehen in `tests/.editorconfig`.

## Diagnose

### Wenn eine App unerwartet beendet wird

Reguläre CI-Builds (auch in der Konfiguration `Release`) und Vorabversionen wie `v1.2.3-rc.1` schreiben bei einer unbehandelten Ausnahme einen Textbericht und einen Windows-Minidump. FileScope verwendet `%LOCALAPPDATA%\FileScope\CrashReports`, DuplicateFinder `%LOCALAPPDATA%\DuplicateFinder\CrashReports`. Bei einem Speicherfehler versucht die App denselben Unterordner unter `%TEMP%`. Passt der Textbericht noch an den ersten Ort, der Dump aber nur an den zweiten, nennt der Dialog beide Pfade. Die Dateien bleiben lokal und können Dateipfade enthalten.

**Den ersten Dump lesen**

1. Öffne im Fehlerdialog den Textbericht. Unter der App-Version und der Windows-Thread-ID stehen die Ausnahme, ihre inneren Ausnahmen und der .NET-Aufrufstapel. Oft zeigt bereits der erste Eintrag aus FileScope oder DuplicateFinder, welche Funktion beteiligt war.
2. Öffne die im Dialog genannte `.dmp` in WinDbg mit **Strg+D**. Kopiere aus dem Textbericht den Befehl hinter `WinDbg:` in das Befehlsfenster. Er zeigt den nativen Aufrufstapel genau des gemeldeten Threads. Mit `~` kannst du dir auch die anderen Threads anzeigen lassen.
3. Vergleiche beide Ansichten. Der Dump hält den Prozess während der Fehlerbehandlung fest. Der Thread kann dort bereits auf den Dump-Schreiber warten. Der .NET-Aufrufstapel im Textbericht beschreibt, wo die Ausnahme ausgelöst wurde. Für die spätere Auswertung lohnt es sich, beide Dateien und das verwendete CI-Paket zusammen aufzubewahren.

[WinDbg-Dokumentation zu Dump-Dateien](https://learn.microsoft.com/windows-hardware/drivers/debugger/opening-a-crash-dump-file-using-windbg) · [Thread-IDs](https://learn.microsoft.com/windows-hardware/drivers/debuggercmds/thread-syntax) · [Aufrufstapel](https://learn.microsoft.com/windows-hardware/drivers/debuggercmds/k--kb--kc--kd--kp--kp--kv--display-stack-backtrace-)

Bei endgültigen Releases wie `v1.2.3` und standardmäßig bei lokalen Builds erscheint nur die Fehlermeldung. Bei der Untersuchung lesen beide Apps die Dateien. Zum Zeitpunkt eines Absturzes können bereits bestätigte Verschiebe- oder Papierkorbaktionen teilweise ausgeführt und ungespeicherte Ergebnisse verloren sein.

### Wenn das Fenster nicht mehr reagiert

Vor dem Beenden im **Task-Manager → Details** mit der rechten Maustaste auf den betroffenen Prozess klicken (`FileScope.App.exe` oder `DuplicateFinder.App.exe`) und **Abbilddatei erstellen** wählen. Der Task-Manager zeigt den Speicherort an. Das Abbild hält die Aufrufstapel der Threads zum Zeitpunkt des Hängers fest. Es kann auch die untersuchten Dateipfade enthalten und sollte privat bleiben. [Microsoft Learn](https://learn.microsoft.com/windows-hardware/drivers/debugger/task-manager-live-dump#create-a-memory-dump-for-a-user-mode-process)

## Technische Referenzen

- [.NET-Supportübersicht](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
- [WPF in .NET 10](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net100)
- [Fluent-Theme und ThemeMode](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net90)
- [Mehrere Signaturen: WINTRUST_SIGNATURE_SETTINGS](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_signature_settings)
- [Authenticode-Zeitstempel](https://learn.microsoft.com/en-us/windows/win32/seccrypto/time-stamping-authenticode-signatures)
- [WinVerifyTrust](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/nf-wintrust-winverifytrust)
- [WINTRUST_DATA und Offline-Flags](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data)
- [WINTRUST_FILE_INFO und Dateihandle](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_file_info)
- [VS-Code-Workspace-Tasks](https://code.visualstudio.com/docs/editing/workspaces/multi-root-workspaces)
