# Build, Verifikation und Releases

## Gemeinsame Skripte für lokale Entwicklung und CI

`Build.ps1` und `Verify.ps1` sind die gemeinsamen Einstiegspunkte. Die CI
ruft diese Skripte mit denselben Parametern wie die lokale Entwicklung
auf. Es gibt keinen Schalter, der auf dem Build-Server andere App-Eigenschaften
aktiviert. `build/ScriptSupport.ps1` bündelt Phasenfarben, SDK-Ausgabe,
Exitcode-Prüfung und den Build. Ein normaler Aufruf von `Build.ps1` baut die ganze Solution seriell (`-m:1`). Mit `-Application FileScope` oder `-Application DuplicateFinder` baut das Skript das gewählte WPF-Projekt samt Referenzen. Die Darstellung orientiert sich an den
TinyCamServer-Skripten; Visual-Studio-Pfade, COM-Registrierung und deren
projektspezifische Schritte werden nicht übernommen.

Die ANSI-Sequenzen stehen in `build/colored_console.ps1`. Jede farbige Zeile
endet mit einem Reset (`ESC[0m`), bevor `Write-Host` den Zeilenumbruch ausgibt.
Auch mehrzeilige Meldungen werden zeilenweise eingefärbt und zurückgesetzt,
damit Hintergrundfarben nicht in die nächste Zeile weiterlaufen.

```powershell
# Auf Windows x64
.\Verify.ps1 -Runtime win-x64
.\Build.ps1 -Publish -Runtime win-x64
.\Build.ps1 -Publish -Runtime win-x64 -SelfContained

# Publish auch auf Windows x64 möglich; Verify benötigt Windows ARM64.
.\Verify.ps1 -Runtime win-arm64
.\Build.ps1 -Publish -Runtime win-arm64
.\Build.ps1 -Publish -Runtime win-arm64 -SelfContained
```

Für DuplicateFinder erhalten Build, Start, Verify und Publish denselben Schalter. Die Pakete liegen je nach gewählter App unter `artifacts/publish/FileScope/` oder `artifacts/publish/DuplicateFinder/`. Darunter erhält jede Kombination aus Architektur und Bereitstellungsart ihren eigenen Ordner.

```powershell
.\Build.ps1 -Application DuplicateFinder -Run -Runtime win-x64
.\Verify.ps1 -Application DuplicateFinder -Runtime win-x64
.\Build.ps1 -Application DuplicateFinder -Publish -Runtime win-arm64 -SelfContained
```

`-NoColor` bzw. die Umgebungsvariable `NO_COLOR` deaktiviert die Farben der
Skriptmeldungen. Externe Programme steuern ihre eigene Ausgabe. `-Verbosity`
regelt die .NET-Ausführlichkeit. Alle Meldungen behalten lesbare Phasennamen;
Fehler werden nicht in Erfolgsmeldungen umgewandelt. Die Skripte wechseln für
SDK-Auswahl und Build ins Repository und stellen das vorherige Arbeitsverzeichnis
auch nach einem Fehler wieder her. Externe Beispieldateien für Verify werden
vorher relativ zum aufrufenden Verzeichnis aufgelöst.

### Expliziter Restore

Alle VS-Code-Aufgaben übergeben `-Restore`. Im Terminal ist der Schalter optional.
Ohne ihn übernehmen die .NET-Befehle den Restore selbst. Für `-Package` führt
das Skript immer einen expliziten Restore aus.

```powershell
.\Build.ps1 -Restore -Publish -Runtime win-x64
.\Build.ps1 -Restore -Application DuplicateFinder -Publish -Runtime win-arm64 -SelfContained
.\Verify.ps1 -Restore -Runtime win-x64
```

Mit `-Restore` erzeugt `dotnet restore --force` die Paketinformationen neu.
Danach verwenden Build, Publish und Tests `--no-restore`. Bei einem normalen
Build erhält die Solution oder das ausgewählte Projekt nur die Plattform.
Verify kann den Restore der ganzen Solution für Tests ohne RID wiederverwenden.
Andernfalls stellt es die ausgewählten Testprojekte mit den jeweiligen
Laufzeitangaben wieder her, auch bei `-SkipBuild`.

Für Publish bekommt der Restore das App-Projekt, die Konfiguration, die Plattform,
den RID und die Einstellungen für die Runtime. Beide Schritte verwenden
`artifacts/restore/<Produkt>/<Variante>/` für ihre Zwischendateien. So bleibt
etwa der Eintrag für `net10.0-windows/win-x64` in `project.assets.json`
erhalten, auch wenn die IDE im Projektordner einen Restore ohne RID ausführt.
Das ist hilfreich bei `NETSDK1047`. Ein fehlgeschlagener expliziter Restore
lässt das bisherige Paket unter `artifacts/publish/` unangetastet.

## MSTest in Visual Studio und Konsole

Die Solution enthält `FileScope.Architecture.Tests`, `FileScope.Core.Tests`, `FileScope.Presentation.Tests`,
`FileScope.Ui.Tests`, `DuplicateFinder.Tests` und `DuplicateFinder.Ui.Tests`. Alle verwenden `MSTest.Sdk`; dessen Version und der
Test-Runner `Microsoft.Testing.Platform` sind in `global.json` festgelegt.
Das SDK liefert Framework, Adapter und Runner. Das Erweiterungsprofil bleibt
bei `None`; nur die Ausgabe von TRX-Berichten wird zusätzlich aktiviert.
Eine separate Paketversionsliste für die einzelnen MSTest-Bausteine entfällt.

**Warum MSTest?** Die Integration in Visual Studio, `dotnet test` und CI sowie
die gemeinsame SDK-Konfiguration halten die Testinfrastruktur überschaubar.
Unter Windows bietet das Framework außerdem eingebaute STA-Unterstützung über
`STATestMethod` und `STATestClass`, ohne zusätzliches STA-Testpaket
([Microsoft-Dokumentation](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-writing-tests-controlling-execution#threading-attributes)).
Die vorhandenen UI-Tests verwenden diese Attribute allerdings nicht:
`WpfTestHost` stellt den STA-Thread selbst bereit, um eine gemeinsame
WPF-`Application` samt Dispatcher, Ressourcen und Aufräumen zu verwalten.

Die Projekte erscheinen nach Restore/Build im **Test-Explorer** von Visual
Studio mit .NET-10-Unterstützung. Dort lassen sich Szenarien einzeln ausführen
und debuggen. Release-Testprojekte behalten dafür portable Debugsymbole.
Dieselben Testmethoden laufen auf Windows auch direkt in der Konsole:

```powershell
# Alle C#-Tests, ohne RID an der Solution.
dotnet test --solution FileScope.sln -c Release

# Ein Szenario, beispielsweise bei der Fehlersuche.
dotnet test --project tests/FileScope.Ui.Tests/FileScope.Ui.Tests.csproj --filter "FullyQualifiedName~HorizontalScrolling"

# Ein Testprojekt mit festgelegter Architektur, auf einem passenden Windows-Host.
dotnet test --project tests/FileScope.Core.Tests/FileScope.Core.Tests.csproj -c Release --runtime win-arm64 -p:Platform=Arm64
```

`Verify.ps1` führt zuerst die gemeinsamen Skriptprüfungen aus. Standardmäßig baut es die Solution und startet die sechs Testprojekte mit `dotnet test`. Bei Auswahl einer App baut es deren Projekt samt Referenzen und führt in beiden Fällen die Architekturtests, die Tests von FileScope.Core und die gemeinsamen Präsentationstests aus. Dazu kommen die Präsentations- und WPF-Tests der gewählten App sowie für DuplicateFinder dessen eigene Core-Tests. `-SkipBuild` überspringt den vorangestellten Build. Die Testaufrufe bauen weiterhin ihre Projekte und Referenzen. `-SkipUi` überspringt die jeweils ausgewählten WPF-Tests. Ohne expliziten
Windows-RID laufen unter Linux die Core- und Präsentationstests; ein vollständiger
Solution-Testlauf einschließlich WPF benötigt Windows.

Innerhalb eines Testprojekts laufen die Szenarien seriell. Die WPF-Gruppe nutzt
eine gemeinsame `Application` mit einem eigenen STA-Thread und Dispatcher.
Vor jedem Szenario werden Ressourcen und Sprache initialisiert; danach werden
auch bei Fehlern die verbliebenen Fenster geschlossen und der Ausgangszustand
wiederhergestellt. Kein Szenario setzt voraus, dass ein anderes zuerst lief.
Der Host startet seine Nachrichtenschleife mit `Application.Run()`, damit
`Application.Shutdown()` sie beim Assembly-Cleanup auch beendet. Das Warten
auf den Shutdown-Aufruf und anschließend auf das Threadende ist jeweils auf
zehn Sekunden begrenzt; ein Fehler hält dadurch nicht den letzten Test endlos offen.
Die Präsentationstests binden weiterhin nur die UI-unabhängigen Quelldateien
ein; dafür wird kein WPF-Fenster benötigt.

### Build, Konsistenz und Verhalten

Die Prüfungen ergänzen sich und laufen lokal sowie in der CI über `Verify.ps1`:

| Prüfung | Aufgabe |
| --- | --- |
| .NET-Build | C# und XAML kompilieren, Projektverweise und Ressourcen verarbeiten. |
| [Architekturprüfungen](../LIESMICH.md#architekturprüfungen) | Der Compiler prüft jedes Produktionsprojekt mit Roslyn. Die portablen Architekturtests prüfen die Regeln und ihre Schweregrade an C#-Beispielen sowie die Projektverweise auf fehlende Ziele und Zyklen. |
| Statische MSTest-Prüfungen | Übersetzungsschlüssel und Formatplatzhalter, XAML-Ressourcenverweise, Theme-Paletten, Spaltenkatalog, Darstellungsgrundregeln und das eingebettete Startbild auf Konsistenz prüfen. |
| MSTest-Verhaltenstests | Den C#-Code ausführen und Ergebnisse prüfen, einschließlich echter WPF-Fenster, Bindungen, Benutzeraktionen und nativer Windows-Aufrufe. |
| PowerShell-Skripttests | VS-Code-Aufgaben und die Build-/Test-/Publish-Aufrufe einschließlich Fehlerbehandlung prüfen. |

Der Roslyn-Analyzer meldet die fünf [Architekturregeln](../LIESMICH.md#architekturprüfungen) als Warnungen. Die Einstellung `TreatWarningsAsErrors` in [Directory.Build.props](../Directory.Build.props) macht sie in allen Produktionsprojekten zu Fehlern. Bereits `dotnet build FileScope.sln -c Release --no-incremental` bricht bei einem Verstoß ab. WPF erzeugt beim Kompilieren ein temporäres Hilfsprojekt. [src/Directory.Build.props](../src/Directory.Build.props) vermeidet doppelte Meldungen aus diesem Hilfsprojekt. Der Analyzer prüft weiterhin das eigentliche Zielprojekt.

[ProjectBoundaryTests](../tests/FileScope.Architecture.Tests/ProjectBoundaryTests.cs) vergleicht beide Architekturgrafiken mit den Produktionsprojekten unter `src`. Die deutsche und die englische Übersicht binden dieselben SVG-Dateien ein.

- In [ArchitectureLayers.svg](ArchitectureLayers.svg) steht jeder Projektname in der SVG-Gruppe seines Rings. Die Gruppen heißen `contracts`, `libraries` und `apps`. Nur Verweise innerhalb eines Rings erhalten hier einen Pfeil.
- In [ProjectDependencies.svg](ProjectDependencies.svg) stehen Projektname und Zielframework in derselben SVG-Gruppe. Jeder direkte Projektverweis erhält einen Pfeil.

Halte bei einer Änderung den Verlauf des Pfeils und seine Attribute `data-from` und `data-to` in der jeweiligen Grafik aktuell. Die Tests lesen die Attribute. Die Roslyn-Regel `FSARCH002` prüft zusätzlich die indirekten Referenzen, die der Compiler erhält.

Die Ressourcenprüfungen liegen als `ResourceConsistencyTests` im bestehenden
Präsentations-Testprojekt und erscheinen damit auch im Visual-Studio-Test-Explorer
und in den TRX-Berichten. Sie prüfen die kompilierten Sprachressourcen ohne
Rückgriff auf die Ausgangssprache. XAML, App-Projektdatei und Startbild werden
als Prüfmaterial in die Testassembly eingebettet; ein bestimmtes Arbeitsverzeichnis
oder ein danebenliegender Checkout ist zur Testausführung nicht erforderlich.
Die App erhält dadurch keine zusätzlichen Ressourcen oder Abhängigkeiten.

Das bisherige `tools/check_structure.py` und der separate Python-Schritt in der
Pipeline entfallen. C#-Klammerprüfungen und einfache Suchen nach Bindungsnamen
werden durch Compiler und WPF-Verhaltenstests abgedeckt; die bekannten Hashwerte
prüfen bereits die Core-Tests. Starre Vorgaben zur Projektanzahl und eine
pauschale Textsuche nach `TODO` werden nicht übernommen. Python wird weder für
die App noch für Build und Tests benötigt. Die früheren Zahlen im Prüfverlauf
beziehen sich weiterhin auf den damaligen Python-Check.

### Optionale Beispieldateien und gemeinsame Einstellungen

Die zusätzlichen Dateien sind dieselben wie bei den optionalen
`Verify.ps1`-Aufrufen in der README. Die Beschreibung der jeweiligen Prüfung
bleibt dort; die Übergabe an Visual Studio und `dotnet test` erfolgt über
`TestRunParameters` in einer `.runsettings`-Datei:

| Prüfung und Beispiel in der README | Parameter von `Verify.ps1` | Name unter `TestRunParameters` |
| --- | --- | --- |
| [Signatur und Unterzeichnerdaten](../LIESMICH.md#signatur) | `-SignedFile` | `SignedFile`: ein Dateipfad |
| [Versionsinformationen und Dateipositionen](../LIESMICH.md#version) | `-VersionFile` | `VersionFiles`: ein JSON-Array von Dateipfaden |

`tests/FileScope.runsettings` enthält leere Vorgaben für zusätzliche
Signatur- und Versionsdateien. Ohne Beispieldatei meldet MSTest den betreffenden
optionalen Test als übersprungen. Betriebssystemspezifische Tests werden auf
anderen Betriebssystemen ebenfalls ausdrücklich übersprungen.
Ohne ausgewählte `.runsettings`-Datei fehlen diese Parameter im `TestContext`;
das wird genauso wie eine leere Vorgabe behandelt. Zum normalen Ausführen im
Test-Explorer muss daher keine Einstellungsdatei ausgewählt werden.

Für eigene Dateien eine lokale Kopie `tests/FileScope.local.runsettings`
anlegen; `*.local.runsettings` ist von Git ausgeschlossen. Die Parameter
verwenden **absolute Pfade**, damit Arbeitsverzeichnisse von Visual Studio,
Konsole und CI keinen Unterschied machen. `VersionFiles` enthält ein JSON-Array;
im XML werden dessen Anführungszeichen maskiert:

```xml
<RunSettings>
  <TestRunParameters>
    <Parameter name="SignedFile" value="D:/Fixtures/signed.exe" />
    <Parameter name="VersionFiles" value="[&quot;D:/Fixtures/VBRUN300.DLL&quot;,&quot;D:/Fixtures/DMSGEW.EXE&quot;]" />
  </TestRunParameters>
</RunSettings>
```

In Visual Studio diese Datei unter **Test → Configure Run Settings → Select
Solution Wide runsettings File** auswählen. Es gibt bewusst keine feste
`RunSettingsFilePath`-Projektvorgabe, die diese Auswahl überschreiben würde.
In der Konsole dieselbe Datei angeben:

```powershell
.\Verify.ps1 -Settings .\tests\FileScope.local.runsettings
dotnet test --solution FileScope.sln --settings tests/FileScope.local.runsettings

# Die bisherigen Kurzformen bleiben erhalten; sie dürfen auch relative Pfade verwenden.
.\Verify.ps1 -SignedFile 'D:\Fixtures\signed.exe'
.\Verify.ps1 -VersionFile 'D:\Fixtures\VBRUN300.DLL', 'D:\Fixtures\DMSGEW.EXE'
```

`-SignedFile` und `-VersionFile` überschreiben nur den jeweiligen Parameter in
einer temporären Kopie der gewählten Einstellungen. Die Quelldatei bleibt
unverändert; die Kopie wird auch nach Fehlern entfernt. Ohne `-Settings` verwendet
Verify die gemeinsame Datei im Repository.

### Testergebnisse

Verify schreibt je Testprojekt einen TRX-Bericht nach
`artifacts/test-results/<Lauf-ID>/`. Diese Berichte bleiben auch nach einem
Fehlschlag erhalten. Die CI lädt vorhandene Berichte für jede Architektur als
eigenes Artefakt hoch. Scheitert bereits Restore oder Build, kann für das
betreffende Projekt noch kein Testbericht vorliegen.

MSTest zählt **Testfälle**, nicht einzelne Assertions innerhalb eines Szenarios.
Datenzeilen zählen als eigene Fälle. Die früheren Assertion-Zahlen bleiben im
Prüfverlauf in `VALIDATION.md` erhalten und sind nicht direkt vergleichbar.

### Übersprungene Tests und Visual-Studio-Meldungen

Im Windows-Lauf ohne zusätzliche Beispieldateien haben die drei übersprungenen
Tests folgende Bedeutung:

| Test | Grund für `skipped` / `Assert.Inconclusive` |
| --- | --- |
| `OptionalSignedFileExposesSignerMetadata` | `SignedFile` fehlt oder ist leer; keine eigene signierte Beispieldatei angegeben. |
| `OptionalVersionFilesPreservePositions` | `VersionFiles` fehlt oder enthält keine Dateipfade; keine eigenen Versionsdateien angegeben. |
| `NonWindowsSignatureInspectionIsExplicit` | Prüft das Verhalten außerhalb von Windows und wird deshalb auf Windows übersprungen. |

Für die ersten beiden Tests lassen sich die Dateien wie unter
[Optionale Beispieldateien und gemeinsame Einstellungen](#optionale-beispieldateien-und-gemeinsame-einstellungen)
angeben. Der dritte Skip ist auf Windows weiterhin beabsichtigt. Auf anderen
Betriebssystemen werden stattdessen Tests übersprungen, die native Windows-APIs
benötigen. Übersprungen bedeutet, dass ein Test nicht ausgeführt wurde; es ist
weder ein bestandener noch ein fehlgeschlagener Test.

Visual Studio kann außerdem Warnungen zu nicht unterstützten Abschnitten in
den Runsettings wie `BoostTestInternalSettings`, `Python` und
`GoogleTestAdapterSettings` ausgeben. Die mitgelieferte
[`FileScope.runsettings`](../tests/FileScope.runsettings) enthält diese
Abschnitte nicht. Sie betreffen andere Testadapter; MSTest auf
Microsoft.Testing.Platform ignoriert sie ausdrücklich. Tauchen sie trotz
unveränderter Projektdateien auf, liegt die Herkunft vermutlich in der lokalen
Visual-Studio-Testumgebung oder einer zusätzlich ausgewählten Runsettings-Datei.
Aus der Warnung allein lässt sich die verursachende Erweiterung nicht bestimmen.
Für die FileScope-Tests ist wegen dieser Meldungen keine Codeänderung nötig.
Ein pauschales Unterdrücken aller Warnungen würde auch relevante Hinweise
verbergen.

Das Visual-Studio-Ausgabefenster sammelt mehrere Läufe. Für einen vollständigen
neuen Lauf ist dessen abschließendes `Test run finished` mit der erwarteten
Testanzahl maßgeblich; ältere Fehler und Abbrüche können darüber stehen bleiben.
`Aborting test discovery because a test run was requested` bedeutet, dass die
Testsuche zugunsten eines angeforderten Testlaufs beendet wurde. Ein
`Test run aborted` bezeichnet dagegen einen unvollständigen Testlauf und ist
kein Erfolgsnachweis. Die aktuelle Anzahl und die bestätigten Ergebnisse stehen
in [LIESMICH → Überprüfung](../LIESMICH.md#überprüfung) und
[`VALIDATION.md`](../VALIDATION.md).

Microsoft-Referenzen:
[MSTest-SDK](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-sdk),
[MTP ausführen und debuggen](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-run-and-debug),
[Runsettings in Visual Studio](https://learn.microsoft.com/en-us/visualstudio/test/configure-unit-tests-by-using-a-dot-runsettings-file),
[MSTest: Warnungen zu nicht unterstützten Runsettings-Abschnitten](https://github.com/microsoft/testfx/blob/v4.5.3/src/Adapter/MSTest.TestAdapter/TestingPlatformAdapter/MSTestRunSettings.cs).

## SDK, Runtime und Reproduzierbarkeit

`Build.ps1` und `Verify.ps1` zeigen zuerst die geforderte SDK-Version, den Pfad
zu `dotnet` und die Ausgabe von `dotnet --list-sdks`. Erst danach prüft
`dotnet --version` die SDK-Auswahl für das Repository. Fehlt ein erwartetes SDK,
zeigt `where.exe dotnet` unter Windows die Suchreihenfolge. Ein x86-Host
listet beispielsweise nur x86-SDKs auf, auch bei `-Runtime win-x64`.

- `global.json` legt die vollständige **SDK-Version** mit `rollForward: disable`
  fest. Maßgeblich ist die dort eingetragene Version; ein fehlendes SDK wird
  gemeldet und nicht automatisch durch eine andere Version ersetzt. Weitere SDKs
  können parallel installiert sein. Eine Pipeline muss diese Datei auch bei der
  SDK-Installation auswerten.
- Für self-contained wird `TargetLatestRuntimePatch=true` verwendet. Das SDK
  bestimmt den ihm bekannten Runtime-Patch; es wird kein beliebiger neuer Patch
  zur Laufzeit des Skripts gesucht. Die Runtime wird mit der App ausgeliefert.
  Ein anderer installierter Runtime-Patch auf dem Zielrechner ersetzt sie nicht.
- Framework-dependent verlangt eine passende installierte .NET 10 Desktop
  Runtime derselben Architektur. Die Runtime-Auswahl beim Start kann auf einen
  neueren installierten Patch weiterrollen. Ein identisches App-Paket garantiert
  daher nicht auf allen Rechnern einen identischen WPF-Runtime-Stand.
- Jede Anwendung erhält eigene Ausgabeordner für ihre vier Publish-Varianten. Vor einem Publish
  wird nur dessen eigener Ordner geleert; übrige Varianten bleiben erhalten.
- Beim Lösungsbuild wählt der Skriptparameter `-Runtime` ausschließlich die
  passende `Platform` (x64, Arm64 oder x86). Ein `--runtime` am Lösungsbuild
  ist nicht zulässig (NETSDK1134). Normale Build-Ausgaben sind bereits durch die
  Plattform getrennt, etwa `bin/Arm64/Release/net10.0-windows`. `Build.ps1 -Run`
  verwendet dieselbe Plattform ohne RID und startet diesen vorhandenen Build.
  Publish und die einzelnen Verify-Testprojekte erhalten dagegen einen RID;
  ihre Build-Ausgaben enthalten zusätzlich das RID-Unterverzeichnis. Ohne
  `-Runtime` baut Verify die Solution mit `Any CPU`. Gleichzeitige Builds im
  selben Checkout werden nicht unterstützt: NuGet-Zwischendateien in `obj`
  werden weiterhin gemeinsam verwendet. CI-Matrixjobs benötigen eigene Checkouts.

SDK-Patches werden bewusst aktualisiert und verifiziert. Eine feste Version
bedeutet keine dauerhafte Sperre gegen Updates. `latestPatch` wäre eine mögliche
Lockerung für lokale Entwicklung, würde aber wieder unterschiedliche installierte
SDK-Patchstände zulassen.

Microsoft-Referenzen:
[global.json](https://learn.microsoft.com/en-us/dotnet/core/tools/global-json),
[Runtime-Patchauswahl](https://learn.microsoft.com/en-us/dotnet/core/deploying/runtime-patch-selection),
[Bereitstellungsvarianten](https://learn.microsoft.com/en-us/dotnet/core/deploying/),
[SDK-Fehler einschließlich NETSDK1134](https://learn.microsoft.com/en-us/dotnet/core/tools/sdk-errors/).

### Release-Pakete reproduzieren

Ein einzelnes ZIP entsteht mit `-Package`. Das schließt Restore und Publish ein.
Für den Vergleich beider Anwendungen mit und ohne Runtime genügt je Architektur
ein Aufruf des Prüfskripts aus einem vollständigen Git-Checkout.

```powershell
.\Build.ps1 -Application DuplicateFinder -Runtime win-x64 -SelfContained -Package
.\scripts\Test-ReproducibleBuild.ps1 -Runtime win-x64
.\scripts\Test-ReproducibleBuild.ps1 -Runtime win-arm64
```

Der Vergleich baut den Commit `HEAD` zweimal in neuen Git-Arbeitsverzeichnissen
mit unterschiedlichen Pfaden und `core.autocrlf`-Einstellungen. Lokale Änderungen
bleiben außen vor. Nach Erfolg liegen die vier geprüften ZIPs je Architektur
unter `artifacts/packages/`. Bei einem Fehler bleiben die Arbeitsverzeichnisse
erhalten. `git worktree list` zeigt die Pfade an. Das Skript gibt je Verzeichnis
den passenden Befehl für `git worktree remove` aus.

Für den Nachbau eines früheren Pakets sind folgende Angaben wichtig.

- Den tatsächlich gebauten Commit und alle für MinVer erreichbaren Versions-Tags
  verwenden. Bei einem Pull Request kann das der von GitHub erzeugte Merge-Commit
  sein. Der Prüfbericht `<Runtime>-comparison.txt` nennt den Commit und die
  eingebetteten Produktversionen.
- Normale CI-Läufe und Vorabversionen verwenden eingebettete Diagnosesymbole.
  Dafür in PowerShell vor dem Build `$env:FileScopeCrashDiagnostics = 'true'`
  setzen. Stabile Releases verwenden `'false'`, den lokalen Standard.
- Windows- und SDK-Architektur, SDK aus `global.json`, .NET-Laufzeit des
  Packwerkzeugs, Zielarchitektur und Bereitstellungsart müssen zusammenpassen.
  Die Prüfung vergleicht die aufgelösten NuGet-Pakete samt SHA-512 und die
  generierten WPF-Ressourcen sowie die Version und Prüfsummen der
  ZIP-Bibliothek in `*.zip.inputs.txt`. Ein späterer Restore
  benötigt dieselben Abhängigkeiten. Der Bericht enthält keine Paketkopien.

Der Compiler normalisiert Quellpfade mit `ContinuousIntegrationBuild`.
`.gitattributes` legt die Zeilenenden für Quelltexte, Ressourcen und Lizenz fest.
Das Copyright stammt aus dem Repository. `build/Package.cs` prüft Pflichtdateien,
schreibt die Einträge in fester Reihenfolge mit einheitlichen Attributen und
dem ZIP-Datum 01.01.1980 und liest sie zur Kontrolle wieder ein.
`*.zip.files.sha256` führt alle Pfade mit ihren Prüfsummen auf.
`*.zip.sha256` enthält den Hash des fertigen ZIPs. Für einen späteren Vergleich
mit einem Release ist der entsprechende Eintrag in `SHA256SUMS` maßgeblich.
Die beiden Testberichte enthalten laufabhängige Daten. Sie und das zusätzliche
Debug-Paket liegen außerhalb des Bytevergleichs.

## GitHub-CI

`.github/workflows/ci.yml` läuft bei Pushes und Pull Requests für `dev`, `main`
und `master` sowie über `workflow_dispatch`. Ein Linux-Job prüft die
Release-Vorbereitung und die Bereinigung ohne Netzwerkzugriff der Tests. Lokal genügt dafür
`python3 -m unittest discover -s .github/scripts -v` mit Python ab 3.11.
Zwei Windows-Jobs prüfen die unterstützten Architekturen.

| Runtime | GitHub-Runner | SDK-Architektur |
| --- | --- | --- |
| `win-x64` | `windows-2025` | `x64` |
| `win-arm64` | `windows-11-arm` | `arm64` |

Jeder Job installiert das SDK aus `global.json` und führt
`Verify.ps1 -Runtime <Runtime> -NoColor` einschließlich der Ressourcenprüfungen
aus. Es wird kein `-SkipUi`
gesetzt: Core, Präsentation, Skripte und WPF laufen auf der jeweiligen nativen
Windows-Architektur. Ein fehlgeschlagener Job bricht den anderen nicht ab;
dadurch bleiben beide Ergebnisse verfügbar. Ein neuer Lauf desselben Branches
oder Pull Requests ersetzt dagegen einen noch laufenden älteren Lauf.

Bei Pushes, Pull Requests und manuellen CI-Läufen prüft `Verify.ps1`
DuplicateFinder zusätzlich in Debug mit `-Restore`. Nur wenn beim manuellen
Start unter **Actions → CI → Run workflow** die Option `debug_package` aktiv
ist, baut die CI auch die beiden Debug-Pakete mit Runtime, prüft ihre
Versionen und lädt sie als Artefakte hoch. Die Release-Schritte verwenden `-Package` mit eigenen
Zwischendateien für jede Variante.

Auch normale CI-Läufe laden die vollständige Git-Historie mit Tags. Wie MinVer
daraus die Versionen beider Programme ableitet, zeigt der Abschnitt
[Künftiger Release-Ablauf](#künftiger-release-ablauf).
Die CI weist flache Checkouts und die MinVer-Ersatzversion ohne Versions-Tag zurück.
Vor dem Upload prüft die CI in jeder Paketvariante die Produkt- und Dateiversion
der App-EXE, der App-DLL und von `FileScope.Contracts.dll`. Der Über-Dialog
zeigt die vollständige Produktversion.

Die CI verwendet die vier Pakete des ersten Checkouts je Architektur als
Vergleichsbasis (`-ComparePublished`). Ein weiterer Checkout baut alle vier
erneut. Bei abweichenden Eingaben, Dateilisten, Dateiinhalten oder ZIP-Hashes
bricht der Job vor dem Paket-Upload ab. Die CI lädt jedes geprüfte ZIP direkt
hoch und vergleicht den gemeldeten SHA-256 mit dem lokalen Wert.
`FileScope-reproducibility-<Runtime>` enthält den Prüfbericht und alle
Prüfsummen separat. Der [Release-Workflow](#tagbasierte-releases) prüft
die Downloads erneut und ergänzt die Version im Dateinamen.

Bei Pull Requests erhalten die acht Programm-ZIPs nach dem Vergleich einen
Zusatz, etwa `-PR123-1a2b3c4d-1.zip`. Er enthält die PR-Nummer, die ersten
acht Zeichen des geprüften Merge-Commits und die Nummer des Versuchs.
Für den Abgleich mit den Prüfsummendateien den Zusatz entfernen.
Der Inhalt der ZIPs bleibt identisch.

Der Workflow benötigt nur `contents: read`, keine zusätzlichen Secrets und
keine Schreibrechte auf Branches oder Releases. Die verwendeten GitHub-Actions
sind auf vollständige Commit-SHAs festgelegt; der jeweilige Versionsname steht
daneben im Kommentar. Workflow-Anpassungen ändern keine lokalen Buildparameter.

Der erste Lauf startet nach dem Push der Workflowdatei auf einen der genannten
Branches. Sobald sie auf dem Standardbranch liegt, steht auch der manuelle
Start unter **Actions → CI → Run workflow** zur Verfügung. Bei Fehlern zeigt
der Schritt **Build and verify, including WPF** die genaue fehlgeschlagene
Prüfbedingung. Die Scroll-Prüfung meldet Vorlage, fixierte Spalten, Virtualisierung
und Breiten getrennt; abweichende Breiten enthalten Spalten-ID und Breitenmodus.

GitHub-Referenzen:
[Runner-Auswahl](https://docs.github.com/en/actions/how-tos/write-workflows/choose-where-workflows-run/choose-the-runner-for-a-job),
[SDK aus global.json](https://github.com/actions/setup-dotnet#using-the-global-json-file-input).

### Alte CI-Läufe bereinigen

Unter **Actions → Clean up CI runs → Run workflow** auf dem Standardbranch
(`dev`) zeigt die [Bereinigung](../.github/workflows/cleanup.yml) zunächst
nur die infrage kommenden Lauf-IDs in der Zusammenfassung. Für eine einmalige
Löschung beim Start `apply` wählen. Dadurch gehen auch die Logs dieser Läufe
verloren. Die Auswahl wird bei jedem Start neu ermittelt.

Berücksichtigt werden ausschließlich abgeschlossene Push- und PR-Läufe von
`ci.yml`, deren letzte Aktualisierung mehr als sieben Tage zurückliegt und
deren Artefakte abgelaufen oder bereits entfernt sind. Vor jeder Löschung
werden diese Bedingungen erneut geprüft. Manuelle Läufe und der gesamte
Release-Workflow bleiben erhalten.

Für die wöchentliche Löschung montags um 04:17 UTC unter **Settings → Secrets
and variables → Actions → Variables** die Repository-Variable
`CLEANUP_OLD_CI_RUNS` auf `true` setzen. Ohne diese Freigabe überspringt
der Zeitplan beide Jobs. Nur der Löschjob erhält `actions: write`.

### Absturzdiagnose für CI und Vorabversionen

Der reguläre CI-Lauf aktiviert die MSBuild-Eigenschaft `FileScopeCrashDiagnostics` für Debug und Release. Beim wiederverwendeten Release-Workflow entscheidet der geprüfte Tag. Ein Vorab-Tag wie `v1.2.3-rc.1` aktiviert die Diagnose, ein endgültiger Tag wie `v1.2.3` schaltet sie aus. Ohne die Eigenschaft verwendet der Compiler ebenfalls die einfache Fehlermeldung. In den Diagnose-Builds sind die Debugsymbole eingebettet.

Der Windows-Prüflauf löst über einen ausschließlich im Test geladenen .NET-Start-Hook echte unbehandelte Ausnahmen auf dem UI-Thread und einem Hintergrundthread beider Anwendungen aus. Er prüft den Dialog, den Fehler-Exitcode und bei aktiver Diagnose die Zuordnung zwischen Textbericht und Minidump. Dazu sucht er die gemeldete Windows-Thread-ID in der Threadliste des Dumps und liest die gespeicherten Stackdaten und den Registerkontext vollständig. Ein vorhandener Ausnahme-Datenstrom muss denselben Thread nennen. Der reguläre CI-Lauf baut zusätzlich beide Apps mit deaktivierter Diagnose in ein separates Verzeichnis und prüft, dass der Dump-Schreiber im ausgelieferten Programmcode fehlt.

## Tagbasierte Releases

[Release](../.github/workflows/release.yml) startet ausschließlich manuell
über **Actions → Release → Run workflow**. Das Anlegen eines Tags allein
startet keinen Release-Lauf. Beide Vorgänge verwenden die Windows-Jobs aus
[CI](../.github/workflows/ci.yml) und `Verify.ps1`.

| Vorgang | Workflow-Branch | Tag | Ergebnis |
| --- | --- | --- | --- |
| `recheck` (Voreinstellung) | Standardbranch (`dev`) | Bereits veröffentlicht | Neue Testberichte im Actions-Lauf |
| `draft` | `master` | Vorhandener Tag am aktuellen Stand von `master` | Unveröffentlichter Entwurf zur manuellen Freigabe |

### Unveränderliche Veröffentlichungen

Vor dem ersten neuen Release einschließlich eines RCs unter **Settings →
General → Releases** die Option **Enable release immutability** aktivieren.
Die [GitHub-Einstellung](https://docs.github.com/en/code-security/how-tos/secure-your-supply-chain/establish-provenance-and-integrity/prevent-release-changes)
gilt für künftige Veröffentlichungen. Der Workflow braucht keine Adminrechte und
kann den Schalter weder prüfen noch setzen. Vor der Freigabe die Einstellung
und alle Anhänge kontrollieren. Nach der Veröffentlichung sind der Tag und die
Dateien gesperrt. Korrekturen an den Paketen erfordern eine neue Version.
Titel und Release Notes bleiben bearbeitbar.

### Künftiger Release-Ablauf

**Die gemeinsame Versionsnummer von FileScope und DuplicateFinder steht nur im Git-Tag.**
In [Directory.Build.props](../Directory.Build.props) muss dafür keine
Versionsnummer nachgeführt werden. MinVer übernimmt die Version aus dem Tag
ohne das Präfix `v` und erhöht nach einem stabilen Release automatisch die
Minor-Version für die weitere Entwicklung.

```xml
<MinVerTagPrefix>v</MinVerTagPrefix>
<MinVerAutoIncrement>minor</MinVerAutoIncrement>
```

| Schritt | Produktversion beider Programme |
| --- | --- |
| Den geprüften Merge-Commit auf `master` mit `v1.1.0` taggen | `1.1.0` |
| `master` direkt nach `dev` zurückmergen | `1.2.0-alpha.0.1` |
| Auf `dev` weiterentwickeln | `1.2.0-alpha.0.2`, `1.2.0-alpha.0.3`, … |
| Den nächsten stabilen Merge-Commit auf `master` mit `v1.2.0` taggen | `1.2.0` |
| `master` wieder direkt nach `dev` zurückmergen | `1.3.0-alpha.0.1` |

Die letzte Zahl der Vorschau hängt vom Commit-Abstand zum Tag ab. Bei
[PR #74](https://github.com/ixylon88/FileScope/pull/74) ergab der Rückmerge
auf dem PR-Branch `1.2.0-alpha.0.1`. Der zusätzliche Merge-Commit beim
Übernehmen des PRs ergab auf `dev` bereits `1.2.0-alpha.0.2`.

#### Checkliste für die Freigabe

1. **Release vorbereiten.** Vor dem Taggen die freigegebene `LICENSE` im
   Quellstand prüfen. Beide Programme liefern diese Datei in ihren ZIPs mit.
   Vom getesteten Stand auf `dev` einen Release-Branch anlegen, etwa
   `release/v1.2.0`. Den Pull Request nach `master` öffnen und
   die erfolgreichen CI-Läufe für Windows x64 und ARM64 prüfen.
2. **Erst mergen, dann taggen.** Den PR mit **Create a merge commit** übernehmen.
   Auf GitHub am neuen Commit auf `master` die Kennzeichnung **Verified** prüfen.
   Genau diesen Commit mit `v1.2.0` taggen und den Tag pushen. Ein vorab auf
   `dev` gesetzter Tag würde beim Merge auf seinem ursprünglichen Commit bleiben.
   Der getaggte Stand muss den [Release-Workflow](../.github/workflows/release.yml)
   bereits enthalten.
3. **Entwurf anfordern.** Unter **Actions → Release → Run workflow** den Branch
   `master`, den Vorgang `draft` und den soeben gesetzten Tag wählen. Der Workflow
   testet auf x64 und ARM64. Er vergleicht die eingebetteten Versionen beider
   Programme mit dem eingegebenen Tag und prüft den unabhängigen zweiten Build.
4. **Entwurf prüfen und veröffentlichen.** Der Entwurf enthält 13 Dateien.
   Die acht Programmpakete, zwei MSTest-Archive und zwei Archive mit
   Reproduzierbarkeitsberichten sind in `SHA256SUMS` verzeichnet. Alle Dateien in
   ein gemeinsames Verzeichnis laden und dort mit `sha256sum -c SHA256SUMS`
   kontrollieren. Die Pakete auf der passenden Architektur starten, die
   enthaltene Lizenz, Symbol, Splash und beide Designs prüfen und die Release
   Notes ergänzen. Erst nach erfolgreichem Workflow und manueller Abnahme
   **Publish release** wählen.
5. **Nach dem stabilen Release zurückmergen.** Einen PR von `master` nach `dev`
   öffnen und **Create a merge commit** wählen. So bleibt der getaggte Commit
   von `dev` aus erreichbar und MinVer beginnt die nächste Minor-Version.
   Bei einem Squash ginge diese Verbindung verloren.

Für einen optionalen **Release-Kandidaten** gelten die Schritte 1 bis 4 mit
einem eigenen Branch und Tag, etwa `release/v1.2.0-rc.1` und `v1.2.0-rc.1`.
Die Produktversion lautet dann `1.2.0-rc.1`. Der Workflow kennzeichnet den
Entwurf als Vorabversion. Der Rückmerge folgt erst nach dem stabilen Release.

Nach dem Rückmerge `dev` mit den Tags abrufen. Der zweite Befehl listet alle
Versions-Tags auf, die vom gerade abgerufenen Stand (`FETCH_HEAD`) erreichbar
sind. Der neue stabile Tag muss dabei sein. Bei einem Remote namens `GitHub`
im ersten Befehl `origin` durch `GitHub` ersetzen.

```powershell
git fetch --tags origin dev
git tag --merged FETCH_HEAD --list 'v*'
```

#### Tag-Signaturen und Nachprüfung

Ein einfacher Tag wie `v1.1.0-rc` verweist direkt auf den Commit. Ein annotierter
Tag wie `v1.1.0` hat ein eigenes Git-Objekt. Der Workflow löst deshalb vor dem
Build und vor dem Hochladen jeweils den vollständigen Namen `refs/tags/<Tag>`
über die GitHub-API auf. Für einen neuen Entwurf muss GitHub die Signatur des
Ziel-Commits bestätigen. Eine eigene Signatur des Tag-Objekts ist optional.

Die [Release-Vorbereitung](../.github/scripts/release.py) prüft vor dem
Windows-Build und vor dem Schreiben des Entwurfs, dass Tag, gestarteter
Commit und `master` übereinstimmen. Sie prüft die SHA-256-Werte der
heruntergeladenen Actions-Artefakte und ordnet die Vergleichsberichte über
Commit, Architektur, Diagnosemodus, Version und Pakethashes zu. Nach dem
Upload müssen Dateiname, Status, Größe und SHA-256 für alle 13 Anhänge
stimmen. Die Release Notes verlinken direkt auf den Commit und die Archive.

Bei einem abgebrochenen Upload nur den fehlgeschlagenen Job desselben Laufs
erneut starten. Dabei bleiben identische Anhänge erhalten. Ein fremder
Entwurf, zusätzliche Dateien oder abweichende Bytes stoppen den Vorgang.
Bei einem Fehler bleibt der Entwurf unveröffentlicht. Der Workflow überschreibt
oder entfernt keine Release-Anhänge.

Erst nach erfolgreicher Prüfung aller 13 Anhänge entfernt ein eigener Job
die zwölf temporären Actions-Artefakte aus diesem Lauf. Dafür gleicht er
Namen und IDs mit den geprüften Downloads ab. Der Job hat Schreibzugriff
nur auf Actions. Bei einem Fehler in diesem Schritt nur den Bereinigungsjob
erneut starten. Bereits entfernte Artefakte werden übersprungen.

Für eine **Nachprüfung** den Standardbranch, `recheck` und den veröffentlichten
Tag wählen. Bei unveränderlichen Releases prüft `gh release verify` zusätzlich
den von GitHub ausgestellten Nachweis. Die Windows-Jobs testen den Commit des
Tags auch bei älteren Releases. Neue TRX-Berichte stehen sieben Tage als
Actions-Artefakte zur Verfügung. Die Nachprüfung hat ausschließlich Lesezugriff
auf Releases. Auch ältere Veröffentlichungen erhalten keine nachträglichen
Anhänge. Die beim Release archivierten Prüfberichte bleiben unabhängig vom
Actions-Lauf verfügbar.

Beim [FileScope-Release 1.0.0](https://github.com/ixylon88/FileScope/releases/tag/v1.0.0)
verweist der ursprüngliche Tag auf den damals veröffentlichten Commit. Die
Release Notes verlinken zusätzlich einen von GitHub signierten Commit mit
demselben Git-Quellbaum.

## Später: WiX 7 mit Burn-Setup

Als weiterer Auslieferungsweg ist ein **Burn-Bundle** vorgesehen. Das Setup prüft
die passende **.NET 10 Desktop Runtime** für x64 bzw. ARM64 und installiert sie
bei Bedarf vor dem FileScope-MSI. Der SDK-Installer ist dafür nicht erforderlich.
Die Versionsprüfung muss zur benötigten Runtime und deren Roll-forward-Regeln
passen; ein bloßer Test auf irgendeine .NET-Installation genügt nicht.

Zwei Bundle-Varianten sind möglich:

| Variante | Runtime-Bereitstellung |
| --- | --- |
| Web-Setup | Bei fehlender passender Runtime den festgelegten Microsoft-Installer herunterladen und ausführen. |
| Offline-Setup | Denselben Runtime-Installer als Payload mitliefern; kein Download für diese Voraussetzung erforderlich. |

Bereits geeignete Runtime-Installationen werden verwendet. Beide Varianten sollen
dieselbe geprüfte Runtime-Version, Architektur und Integritätsprüfung verwenden.
Die vier ZIP-Varianten bleiben unabhängig davon verfügbar. Das vorhandene
TinyCamServer-Setup kann später als Ausgangspunkt dienen; FileScope benötigt keine
COM-Registrierung. Umsetzung und Bundle-Konfiguration folgen separat.

WiX-Referenzen:
[Burn-Bundles](https://docs.firegiant.com/wix/tools/burn/),
[.NET erkennen und installieren](https://docs.firegiant.com/wix/tools/wixext/dotnet/).
