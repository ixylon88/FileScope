# FileScope

[English](FILESCOPE.md) · **Deutsch** · [Projektübersicht](../LIESMICH.md) · [DuplicateFinder](DUPLICATEFINDER.de.md)

FileScope ist eine Windows-App, die Prüfsummen, digitale Signaturen und technische Dateieigenschaften in einer gemeinsamen Übersicht zusammenführt.

## Auf einen Blick

- **Einzelne Dateien oder ganze Ordner analysieren:** Dateien und Ordner per Drag-and-drop hinzufügen oder auswählen; Ordner werden einschließlich Unterordnern eingelesen. Ein optionaler Regex-Aufnahmefilter begrenzt die Analyse auf passende Dateinamen oder Endungen.
- **Prüfsummen berechnen:** MD5, SHA-1, SHA-256, SHA-384 und SHA-512 frei auswählen und gemeinsam berechnen.
- **Digitale Signaturen prüfen:** Eingebettete Authenticode-Signaturen einschließlich Mehrfachsignaturen und auf Wunsch Katalogsignaturen prüfen, optional mit <u>Online-Sperrprüfung</u> der Zertifikate; Unterzeichner, Zertifikatsdaten und Zeitstempel anzeigen.
- **Programmdateien einordnen:** Versions- und Herstellerangaben, Architektur und .NET-Plattform auslesen; auch ältere NE-/Win16-EXE und -DLL erkennen.
- **Ergebnisse gezielt auswerten:** Über alle Angaben suchen, nach Analyse- und Signaturstatus filtern, sortieren und Details kopieren.
- **Ergebnisse weiterverwenden:** Vorhandene Analysewerte mit frei wählbaren Feldern als CSV oder JSON exportieren, ohne die Quelldateien erneut zu analysieren.
- **Ansicht anpassen:** Spalten und Hashdarstellung konfigurieren; Deutsch, Englisch oder vereinfachtes Chinesisch wählen.
- **Windows x64** und **Windows on ARM64** werden unterstützt. Letzteres wurde unter Parallels getestet.

Die Quelldateien werden zur Analyse ausschließlich gelesen; untersuchte Programme werden dabei nicht ausgeführt. Nur die ausdrücklich gewählte Kontextmenü-Aktion zum Verschieben ändert Dateipfade.

## Starten

Wähle in Visual Studio `FileScope.App` als Startprojekt. Mit den folgenden Befehlen kannst du im Stammverzeichnis des Repositorys FileScope starten und die zugehörigen Tests ausführen.

```powershell
.\Build.ps1 -Application FileScope -Run -Runtime win-x64
.\Verify.ps1 -Application FileScope
```

Für ARM64 beim Start `-Runtime win-arm64` angeben. Verify verwendet ohne `-Runtime` die Architektur des SDK-Hosts. [Build-, Test- und Publish-Tasks](../LIESMICH.md#vs-code-workspace-tasks)

Ziehe zum Einstieg eine Datei ins Fenster. Um Ergebnisse aus mehreren Ordnern zu vergleichen, lasse **leeren & öffnen** ausgeschaltet und wähle für jeden Ordner **Ordner öffnen...**. Soll der nächste Ordner eine neue Liste beginnen, setze das Häkchen vor der Ordnerauswahl.

## Effiziente Dateianalyse – ein Lesedurchlauf für alle Prüfsummen

**FileScope ist darauf ausgelegt, vollständige Lesedurchläufe durch Dateien auf ein Minimum zu reduzieren.** Unabhängig davon, wie viele Prüfsummenalgorithmen aktiviert sind, liest FileScope den Dateiinhalt für die Analyse nur **ein einziges Mal vollständig**. Auf Windows verhindert die gewählte Freigabeart paralleles Schreiben/Löschen während der Analyse.

- **Ein gemeinsamer Lesedurchlauf:** MD5, SHA-1, SHA-256, SHA-384 und SHA-512 werden gleichzeitig aus denselben eingelesenen Datenblöcken berechnet. Auch bei fünf aktivierten Algorithmen ist nur ein vollständiger Lesedurchlauf erforderlich.
- **Ein zentral verwalteter Datei-Handle:** Jede Datei wird für die Analyse einmal durch FileScope geöffnet. Der Stream bleibt während der Analyse geöffnet und wird für die Prüfsummenberechnung, die PE-/NE-Header-Analyse, die Windows-Versionsabfrage und die Windows-Signaturprüfung wiederverwendet. Für Versionsinformationen greift nur bei fehlender Handle-API die bisherige Pfad-Abfrage als Kompatibilitätslösung.
- **Streaming statt vollständigem Laden:** Die Hashberechnung verarbeitet die Datei blockweise mit einem gemeinsamen 128-KiB-Puffer. Dadurch bleibt der Speicherbedarf weitgehend unabhängig von der Dateigröße.
- **Gezielte zusätzliche Lesezugriffe:** Die optionale PE-/NE-Header-Analyse liest benötigte Headerbereiche erneut. `GetFileVersionInfoByHandle` erhält für Versionsinformationen denselben offenen Handle. Windows kann dabei zusätzliche Ressourcen und gegebenenfalls MUI-Sprachdateien lesen; Handle-Wiederverwendung bedeutet keine Garantie für nur einen Lesezugriff.
- **Native Signaturprüfung:** Für Authenticode erhält `WinVerifyTrust` den bereits geöffneten Datei-Handle. Windows kann für die kryptografische Prüfung zusätzliche Leseoperationen ausführen, gegebenenfalls auch über den gesamten Dateiinhalt.

**Wichtig:** Die Aussage über den einmaligen vollständigen Lesedurchlauf bezieht sich auf die von FileScope selbst implementierte Prüfsummenberechnung. Optionale Metadaten- und Signaturprüfungen können weitere Lesezugriffe verursachen. Insbesondere lässt sich nicht garantieren, dass Windows intern jede Datei nur einmal liest. Weiterhin kann FileScope beim Einlesen verschiedener Hardlink-Pfade denselben Dateiinhalt mehrfach lesen.

Durch die gemeinsame Verarbeitung eignet sich FileScope besonders für die Prüfsummenberechnung großer Dateien und umfangreicher Dateisammlungen.

## Bedienung

| Funktion | Verhalten |
| --- | --- |
| Menü ein-/ausklappen | Die Kopfzeile „Menü“ klappt die Befehlsleiste ein oder aus und schafft mehr Platz für die Ergebnistabelle. „Optionen“ bleibt oben rechts erreichbar. Drag-and-drop und die Fenster-Tastenkürzel funktionieren auch bei eingeklapptem Menü; Analyseauswahl und Aufnahmefilter bleiben erhalten. |
| Dateien oder Ordner ablegen | Eine oder mehrere Dateien und/oder Ordner auf einen beliebigen Bereich des Fensters ziehen. Für Ordner bestätigt eine gemeinsame Rückfrage die Auswertung einschließlich Unterordnern; „Nein“ verwirft den gesamten Drop. Alternativ „Dateien öffnen“ / Strg+O oder „Ordner öffnen...“. |
| Ordner öffnen... | Links oben neben „Dateien öffnen“. Einen Ordner auswählen und darin enthaltene Dateien einschließlich Unterordner analysieren, sofern sie zum Aufnahmefilter passen. Standardmäßig werden bereits geladene Pfade übersprungen. |
| leeren & öffnen | Das Kästchen rechts neben **Ordner öffnen...** ist beim ersten Start ausgeschaltet. FileScope merkt sich die Auswahl über Neustarts hinweg. Mit dem Häkchen erhält die Schaltfläche ihr ursprüngliches Verhalten zurück. Nach erfolgreicher Ordnersuche ersetzt FileScope die Liste und prüft auch bereits geladene Pfade erneut. Ein leerer Ordner ergibt eine leere Liste. Bei Abbruch oder wenn der gewählte Ordner nicht mehr erreichbar ist, bleiben die bisherigen Ergebnisse erhalten. Aufnahmefilter und Analyseoptionen bleiben erhalten. Das Häkchen gilt nur für „Ordner öffnen...“. „Dateien öffnen“ und Drag-and-drop fügen weiterhin Dateien hinzu. |
| Dateiaufnahme (Regex) | Vor dem Hinzufügen nach Dateinamen einschließlich Endung auswählen. Gilt für Dateiauswahl, Ordner und Drag-and-drop; ausgeschlossene Dateien erscheinen nicht in der Tabelle und werden nicht analysiert. Leer bedeutet alle Dateien. Beispiele stehen unterhalb dieser Tabelle. |
| Exportieren | Wähle **Exportieren…** rechts neben **Alle erneut prüfen**. Über „Speichern unter“ exportierst du alle geladenen Dateien als CSV oder JSON, einschließlich ausgeblendeter Zeilen. FileScope verwendet die vorhandenen Ergebnisse ohne erneute Analyse. |
| Exportfelder | Unter Zahnrad → Optionen → Export die gewünschten Felder anhaken. Die Auswahl wird gespeichert und ist unabhängig von der Sichtbarkeit der Tabellenspalten. |
| CSV-Trennzeichen | Im selben Reiter Semikolon oder Komma wählen. Standard ist Semikolon; die Auswahl wird gespeichert und bleibt beim Sprachwechsel erhalten. |
| Prüfoptionen | MD5, SHA-1, SHA-256, SHA-384 und SHA-512 separat auswählen. Beim ersten Start: SHA-256 und Signaturprüfung. Danach wird die gespeicherte Auswahl aller Prüf-Häkchen wiederhergestellt. |
| Sichtbare Spalten | Hashspalten folgen sofort ihren Häkchen. Die Signatur- und Zertifikatsspalten folgen gemeinsam der Signaturprüfung. Dateieigenschaften und PE-Spalten folgen ihren jeweiligen Häkchen. Ausblenden behält bestehende Ergebnisse; neu gewählte Werte lassen sich mit „Alle neu prüfen“ berechnen. |
| Änderungsdatum | Tabelle, Dateidetails und Export zeigen die letzte Änderung in UTC bis auf die Sekunde, etwa `17:42:00 UTC`. |
| Verarbeitung | Ein Dateistream, ein gemeinsamer Lesedurchlauf für alle gewählten Hashes; Dateien werden nacheinander im Hintergrund bearbeitet. |
| Zertifikate | Von Windows gemeldete primäre und zusätzliche eingebettete Authenticode-Signaturen jeweils prüfen; Unterzeichner, Inhaber, Aussteller, Seriennummer, Gültigkeitsdaten und Fingerabdrücke der gewählten Signatur anzeigen. |
| Signaturauswahl | Sobald mindestens eine geladene Datei mehrere Signaturen hat, erscheint eine Auswahlspalte pro Zeile. Die Einträge nennen Signaturnummer, Unterzeichner und Dateisignatur-Hashalgorithmus. Auch dasselbe Zertifikat kann mehrfach vorkommen. Status, Zertifikatsdaten, Datum, Details, Suche und Sortierung folgen der Auswahl; keine erneute Analyse. Bei einzelnen Signaturen ist die Auswahl deaktiviert. |
| Signaturzeitstempel | Authenticode-Gegensignatur oder RFC-3161-Zeitstempel in UTC. Fehlende, nicht auslesbare und nicht bestätigte Zeitstempel sind ausdrücklich beschriftet. |
| Dateimetadaten | Zwei unabhängig gespeicherte Häkchen: „Dateieigenschaften“ und „EXE-Header / Plattform“. Anfangs beide aus. Versionsfelder und Windows-Dateityp beziehungsweise PE-Maschinentyp, PE-Format und .NET-Plattform ermitteln. |
| Katalogsignaturen prüfen | Bezieht registrierte Windows-Kataloge und mitgegebene <code>.cat</code>-Dateien ein. Die eigene Spalte zeigt den Prüfstatus, die Dateidetails nennen Katalogpfad, Mitglied und Herausgeber. Anfangs ausgeschaltet. |
| Online-Sperrprüfung | Optional. Ohne Häkchen werden ausschließlich lokale/zwischengespeicherte Ketten- und Sperrinformationen verwendet. |
| Alle neu prüfen | Alle geladenen Dateien mit der aktuellen Auswahl erneut verarbeiten, einschließlich ausgefilterter Dateien. Vorherige Ergebnisse dieser Dateien werden dabei ersetzt. |
| Suche | Textsuche über Pfad, Größe, Datum, Hashwerte, Status, Zertifikatsangaben, Dateieigenschaften, PE-Angaben und Diagnose. Die Suche ignoriert Groß- und Kleinschreibung mit den unten beschriebenen Ausnahmen für Base64-Formate. |
| Filter | Textsuche, Analysestatus und Signaturstatus werden mit UND verknüpft. Ein Trichter und ein farbiger Rahmen kennzeichnen eine aktive Textsuche in den Ergebnissen. Der Regex-Filter für die Dateiaufnahme ist davon unabhängig. |
| Windows-Explorer | Unter **Optionen → Einstellungen → Kontextmenü des Windows-Explorers** aktiviert jede App ihren eigenen Befehl für das aktuelle Windows-Konto. Der Reiter zeigt den registrierten Programmpfad und kennzeichnet fehlende oder unvollständige Zuordnungen. **Diese Programmkopie für den Explorer verwenden** wählt die gerade laufende Kopie. **Speichern** übernimmt die Zuordnung. Ein eigener STA-Thread übernimmt die Explorer-Auswahl. **In FileScope prüfen** öffnet sie in einem neuen Fenster. FileScope ermittelt im Hintergrund, welche Startobjekte Ordner sind, und fragt vor der rekursiven Analyse nach. Namen, die sich nur in der Großschreibung unterscheiden, folgen der Einstellung ihres jeweiligen Verzeichnisses. Auch das Zurücksetzen auf Werkseinstellungen entfernt ihn. Unter Windows 11 steht er im klassischen Menü unter **Weitere Optionen anzeigen**. |
| Dateikontextmenü | Rechtsklick, Menütaste oder Umschalt+F10 auf einer Ergebniszeile. Öffnen, Öffnen mit…, Eigenschaften und Im Explorer anzeigen benötigen eine einzelne Zeile. Datei- und Ordnerpfade lassen sich auch für mehrere Zeilen kopieren. Während eines Auftrags sind die Befehle gesperrt. |
| Dateien verschieben | Markierte Zeilen mit demselben abgeschlossenen Signatur-Prüfergebnis: Kontextmenü → „Markierte Dateien nach … verschieben“. Jede Datei wird in einen kurzen, lokalisierten Unterordner ihres eigenen übergeordneten Ordners verschoben. Vorhandene Ziele werden übersprungen. Ein Abschlussbericht nennt jedes Ergebnis. |
| Alles außer gültigen Signaturen | Blendet ausschließlich den Status „gültig“ aus. Enthält auch unsignierte, ungeprüfte, nicht unterstützte und fehlgeschlagene Prüfungen. Bei mehreren Signaturen gilt die aktuelle Auswahl in der Zeile. „Prüfbedarf“ behält seine bisherige engere Bedeutung ohne unsignierte/ungeprüfte Dateien. |
| Sortierung | Spaltenüberschrift anklicken; bei Bedarf mit Shift weitere Sortierspalten hinzufügen. Größen und Datumsfelder werden nach ihren Werten sortiert. |
| Statusfelder | Verarbeitungs- und Signaturstatus verwenden dieselbe abgerundete `StatusBadge`-Komponente. Grün: fertig/gültig; Blau: Verarbeitung läuft; Gelb: abgebrochen oder Warnfall; Rot: Fehler/ungültige Prüfung; Grau: wartend, nicht geprüft oder keine eingebettete Signatur. Die übersetzte Beschriftung und der vollständige Tooltip bleiben maßgeblich. |
| Tabelle | Schreibgeschützt und horizontal scrollbar. Zeilen ohne wechselnde Hintergrundfarben mit den nativen WPF-Tabellenvorlagen. Die ersten zwei Spalten der gewählten Reihenfolge bleiben links stehen. |
| Scrollbalken | Beide Richtungen sind doppelt so dick, einschließlich Schieber und Maus-Trefffläche. Die nativen Fluent-Vorlagen werden nur quer zur Scrollrichtung skaliert: 24 statt 12 geräteunabhängige Pixel. Gilt auch für Listen, Detailfeld und Menüband. |
| Spaltenreihenfolge | Unter **Optionen → Spaltenreihenfolge** lassen sich alle 40 Spalten anordnen, auch ausgeblendete. Der Dateiname bleibt sichtbar. Entferne das Häkchen einer anderen Spalte, um sie auszublenden. Beim Verschieben einer Überschrift aktualisiert sich die Liste. |
| Spaltenbreiten | Automatisch nach Überschrift und sichtbarem Inhalt, mit Begrenzungen für die normalen Spalten. Der Pfad steht standardmäßig zuletzt und darf automatisch seine volle Inhaltsbreite nutzen. Unter Optionen → Spaltenreihenfolge lässt sich seine Automatik abschalten: dann startet er begrenzt breit und lässt sich manuell anpassen. |
| Hashdarstellung | Unter Optionen: Hex groß, Hex klein, Hex mit Doppelpunkten, Base64 oder Base64url ohne Padding. Datei-Hashes und Zertifikatsfingerabdrücke wechseln sofort, auch in Details und Kopierausgabe. Die Suche findet Hex-Werte ohne Trennzeichen in jeder Darstellung sowie Ausschnitte des angezeigten Werts. Bei Base64 und Base64url zählt die Groß- und Kleinschreibung. Der Wechsel erfordert keine erneute Dateianalyse. |
| Kopieren | Zeilen auswählen und Ctrl+C verwenden. Bei genau einer markierten Datei zeigt der Detailkopf nach „Kopieren:“ mit Abstand den vollständigen Pfad; der Detailtext ist markierbar. Bei keiner oder mehreren markierten Dateien bleiben Pfad und Detailtext leer. |
| Tastaturnavigation in der Tabelle | **Strg+Pos1 / Strg+Ende** springen zur ersten bzw. letzten Tabellenzelle. **BildAuf / BildAb** bewegen sich um eine sichtbare Tabellenseite nach oben bzw. unten. Pos1 / Ende allein wechseln innerhalb der aktuellen Zeile zur ersten bzw. letzten Spalte. Die Ergebnisliste muss den Tastaturfokus haben. |
| Abbrechen | Esc oder „Abbrechen“. Fertige Ergebnisse bleiben erhalten, noch offene Zeilen werden als abgebrochen markiert. |
| Leeren / Clear | Ctrl+L oder „Leeren“. Entfernt alle Zeilen und Ansichtsfilter, sobald kein Vorgang mehr läuft. Der Aufnahmefilter bleibt erhalten. Während der Verarbeitung deaktiviert; bei Bedarf zuerst abbrechen und das Ende abwarten. |
| Optionsdialog | Änderungen erscheinen sofort in der Vorschau. **Speichern** übernimmt die Auswahl. Beide Apps schreiben Optionen, Häkchen und Fenstergrößen im Hintergrund. Das Hauptfenster wartet beim Schließen auf ausstehende Schreibvorgänge. **Abbrechen**, **Esc** und das Fensterkreuz stellen den Stand beim Öffnen wieder her, einschließlich zuvor von Hand eingestellter Spaltenbreiten. |
| Sprachen | Im Optionsfenster: Englisch, Deutsch, vereinfachtes Chinesisch. Umschalten ohne Neustart, auch bei bestehenden Ergebnissen und laufender Verarbeitung. |
| Fenster | Normale Breite/Höhe und Maximierungszustand werden beim Schließen gespeichert. Ein minimiert geschlossenes Fenster merkt sich den letzten normalen/maximierten Zustand. Neustart zentriert auf dem Primärmonitor; zu große Maße werden auf dessen Arbeitsfläche begrenzt. |
| Design | Hell/Dunkel unter **Optionen → Design** umschalten; die Auswahl wird gespeichert. Native Fluent-Controls ohne eigene Vorlagen für Zeilen/Zellen. |
| Über FileScope | Info-Knopf im aufklappbaren Menü: Programmversion, Funktionsübersicht, Erklärung des gemeinsamen Lesedurchlaufs sowie Repository und MIT-Lizenz. |
| Tastenkürzel | Tastatursymbol unter „Über“ oder **F1**: kompakte Übersicht für Aktionen, Navigation, Auswahl und Kopieren. Mit **Esc**, **Enter** oder „Schließen“ schließen. |

„Ordner öffnen...“ ergänzt die Liste standardmäßig. Diese Änderung bereitet den geplanten Befehl **Hinzufügen** im Windows-Explorer vor. Der Explorer-Befehl ist noch nicht verfügbar. Der vorhandene Befehl **In FileScope prüfen** öffnet ein neues Fenster. **leeren & öffnen** hat darauf keinen Einfluss. Für das Hinzufügen eines Ordners zu einem laufenden DuplicateFinder-Vergleich gibt es ein eigenes [Issue #65](https://github.com/ixylon88/FileScope/issues/65).

[Gemeinsame Tastenkürzel für die Tabelle](../LIESMICH.md#tastenkürzel) · [Signaturfilter und Statuscodes](../LIESMICH.md#signaturstatus-filtern) · [Dateiherkunft](../LIESMICH.md#dateiherkunft-aus-zoneidentifier) · [Diagnose](../LIESMICH.md#diagnose)

### Dateien beim Hinzufügen filtern (Regex)

Das Feld **„Dateiaufnahme (Regex)“** in der Dateigruppe entscheidet, welche neuen Dateien in FileScope aufgenommen werden. Geprüft wird nur der **Dateiname einschließlich Endung**, ohne Ordnerpfad; Groß- und Kleinschreibung werden ignoriert. Das gilt für **„Dateien öffnen“**, **„Ordner öffnen...“** und **Drag-and-drop**, einschließlich Dateien in Unterordnern. Ordnernamen selbst werden nicht gefiltert. Ausgeschlossene Dateien werden nicht zur Analyse geöffnet und erscheinen weder in der Liste noch im Export.

Ein **leeres Feld** nimmt alle Dateien auf. Der Aufnahmefilter gilt für die aktuelle Sitzung und bleibt beim Leeren der Liste sowie beim Zurücksetzen der Ansichtsfilter erhalten. Zum Abschalten den Inhalt dieses Feldes löschen. Eine Änderung betrifft nur künftige Aufnahmen; vorhandene Zeilen bleiben erhalten, und „Alle neu prüfen“ verarbeitet weiterhin alle geladenen Dateien. Während eines Vorgangs ist das Feld gesperrt.

Die **Suche** über der Tabelle verwendet einfachen Text und berücksichtigt auch Ordnernamen. Die Suche nach `test` findet `test2\asdf.txt` und zeigt das Ordnersymbol in Akzentfarbe vor dem Dateinamen. Ein Aufnahmefilter, der Namen mit `test` ausschließt, lässt diese Datei durch, weil er nur `asdf.txt` prüft.

Halte den Mauszeiger über das farbige Symbol. Im Tooltip siehst du das Feld und die unterstrichene Fundstelle. **F1 → Schnellübersicht** erklärt die Symbole für FileScope. [Tabelle der Suchfelder und Symbole](../LIESMICH.md#was-durchsucht-der-textfilter)

Unter **F1 → Schnellübersicht → Dateiaufnahme (Regex)** kannst du fünf Beispiele mit **Strg+C** kopieren. Füge vor dem Hinzufügen der Dateien jeweils ein Muster in das Feld **Dateiaufnahme (Regex)** ein.

| Gewünschte Aufnahme | Regex zum Einfügen |
| --- | --- |
| Nur EXE-Dateien | `\.exe$` |
| EXE- oder DLL-Dateien | `\.(exe\|dll)$` |
| Dateiname enthält „setup“ | `setup` |
| Dateiname beginnt mit „setup“ oder „install“ | `^(setup\|install)` |
| Alle außer Dateinamen mit „setup“ | `^(?!.*setup).*$` |
| Alle außer Dateinamen mit „test“ | `^(?!.*test).*$` |
| Alle außer TMP- und BAK-Dateien | `^(?!.*\.(tmp\|bak)$).*$` |
| Nur DLL-Dateien, deren Name weder „debug“ noch „test“ enthält | `^(?!.*(debug\|test)).*\.dll$` |

Kurz erklärt: `\.` steht für einen echten Punkt, `$` für das Ende und `^` für den Anfang des Dateinamens. `.*` bedeutet beliebig viele Zeichen, `|` trennt Alternativen. Der negative Ausblick `(?!...)` schließt das darin beschriebene Muster aus. `\.exe$` passt deshalb auf `SETUP.EXE`, aber nicht auf `setup.exe.bak`. Das Feld verwendet .NET-Regulärausdrücke, keine Explorer-Platzhalter: statt `*.exe` wird `\.exe$` eingegeben. Auch Leerzeichen im Muster sind wirksam.

Ein ungültiges Muster wird direkt am Feld gemeldet; die Dateiaufnahme bleibt bis zur Korrektur gesperrt. Dauert eine Prüfung zu lange, wird die neue Aufnahme abgebrochen, ohne einen Teil ihrer Treffer hinzuzufügen. Bereits vorhandene Ergebnisse bleiben erhalten. Nach einer erfolgreichen Aufnahme nennt die Statusleiste auch die Zahl der durch den Filter ausgeschlossenen Kandidaten.

## Funktionen im Detail

### Startanzeige

Beim Start erscheint das orange FS-Symbol als kleiner Splashscreen. Sobald das Hauptfenster bereitsteht, blendet WPF ihn automatisch in etwa 300 ms aus. Es gibt keine künstliche Mindestanzeigedauer und keine zusätzliche Initialisierung für ein eigenes Splash-Fenster. Ein animiertes Einblenden ist beim eingebauten WPF-Splash nicht vorgesehen.

Ein langsamer erster Start kann unter anderem vom Laden der Runtime und der Assemblies sowie von JIT-Kompilierung abhängen; daraus allein lässt sich die Ursache in einer ARM64-VM nicht ableiten. Erst mehrere Kalt- und Warmstarts vergleichen. Der Splash macht den Start sichtbar, verkürzt ihn aber nicht. `ReadyToRun` kann JIT-Arbeit beim Start reduzieren, vergrößert dafür die Programmdateien; die Publish-Einstellungen bleiben unverändert. Siehe [WPF-Splashscreen](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/app-development/how-to-add-a-splash-screen-to-a-wpf-application) und [ReadyToRun](https://learn.microsoft.com/en-us/dotnet/core/deploying/ready-to-run).

### Dateien im Explorer untersuchen

Das Kontextmenü einer Ergebniszeile verwendet die nativen Fluent-Menüs und folgt dem gewählten Design und der Sprache. In beiden Apps hebt die Akzentfarbe den Menüeintrag unter dem Mauszeiger oder Tastaturfokus hervor. „Verschieben“ steht, sofern verfügbar, als erster Eintrag über einer Trennlinie. „Eigenschaften“ und „Im Explorer anzeigen“ sind nur bei genau einer markierten Datei aktiviert: Sie zeigen deren Windows-Eigenschaften bzw. springen direkt zum richtigen Ordner und markieren die Datei. Die Aktion startet die untersuchte Datei nicht. Freie Tabellenflächen und Spaltenüberschriften haben kein Dateimenü.

**Öffnen** verwendet die Windows-Standardaktion für die ausgewählte Datei. Bei einer ausführbaren Datei kann das Programm starten. **Öffnen mit…** zeigt die App-Auswahl von Windows. Beide Befehle erfordern genau eine ausgewählte Zeile.

**Dateipfad kopieren** schreibt jeden vollständigen Pfad in eine eigene Zeile der Zwischenablage. **Ordnerpfad kopieren** listet jeden identischen Ordnerpfad einmal auf. Das funktioniert auch bei getrennten Laufwerken.

Unter **Optionen → Einstellungen → Kontextmenü von FileScope → Zeilenabstand** stehen **Standard**, **Groß** und **Sehr groß** zur Wahl. Die zusätzliche Höhe gehört zur anklickbaren Fläche. Die Schriftgröße bleibt gleich. Jede App speichert die Einstellung separat.

Wurde eine Datei inzwischen verschoben oder gelöscht oder verweigert Windows die Aktion, erscheint ein eigener Hinweis mit dem Pfad unter dem Analysestatus. Analyseergebnisse und Durchlaufstatistik bleiben erhalten. Ein erfolgreicher erneuter Aufruf oder „Leeren“ entfernt diesen Hinweis. Die Explorer-Anfrage läuft im Hintergrund; eine noch laufende Anfrage kann nicht doppelt gestartet werden. Windows darf für diese ausdrücklich angeforderten Shell-Aktionen eigene zusätzliche Dateizugriffe durchführen.

### Dateien nach Signaturergebnis verschieben

Eine oder mehrere Ergebniszeilen markieren und das Kontextmenü öffnen. Der erste Menüeintrag und seine Trennlinie sind nur vorhanden, wenn alle markierten Zeilen eine abgeschlossene Analyse und **denselben eingebetteten Signaturcode von `1` bis `B`** besitzen. Bei mehreren Signaturen zählt die aktuelle Signaturauswahl jeder Zeile. „Gültig (online)“ und „Gültig (offline)“ bilden getrennte Gruppen. Gemischte, ungeprüfte, wartende, abgebrochene oder insgesamt fehlgeschlagene Analysen bieten die Aktion nicht an. Ein Rechtsklick auf eine noch nicht markierte Zeile wählt diese allein aus; innerhalb einer bestehenden Mehrfachauswahl bleibt die Auswahl erhalten.

Jede Datei kommt in einen Unterordner **ihres bisherigen direkten Elternordners**, etwa `C:\Pruefung\Unterordner\datei.exe` → `C:\Pruefung\Unterordner\widerruf\datei.exe`. Gleichnamige Dateien aus verschiedenen Ordnern bleiben damit getrennt. Die App-Sprache beim Start der Aktion bestimmt den Namen; jeder Name umfasst höchstens acht Zeichen. Das ist eine Begrenzung der Ordnernamen, keine Zusage zum DOS-8.3-Format.

| Eingebettet | Signaturstatus | Zielordner Deutsch | Englisch | 简体中文 |
| --- | --- | --- | --- | --- |
| `0` | Nicht geprüft | — | — | — |
| `1` | Gültig · Online-Sperrprüfung | `gueltig` | `valid` | `有效` |
| `2` | Gültig · Sperrprüfung aus Cache | `gueltig` | `valid` | `有效` |
| `3` | Keine eingebettete Signatur | `ohnesig` | `unsigned` | `未签名` |
| `4` | Ungültige Signatur / Prüfsumme | `unguelt` | `invalid` | `无效` |
| `5` | Nicht vertrauenswürdig | `unvertr` | `untrust` | `不受信任` |
| `6` | Zertifikatszeitraum ungültig | `abgelauf` | `expired` | `已过期` |
| `7` | Zertifikat gesperrt | `widerruf` | `revoked` | `已吊销` |
| `8` | Sperrstatus unbekannt | `unklar` | `unknown` | `吊销未知` |
| `9` | Signaturformat nicht unterstützt | `format` | `format` | `不支持格式` |
| `A` | Windows erforderlich | `system` | `platform` | `不支持平台` |
| `B` | Signaturprüfung fehlgeschlagen | `fehler` | `failed` | `检查失败` |

**Vorhandene Ziele werden niemals überschrieben.** Auch ein Zielpfad, der bereits als andere Ergebniszeile geladen ist, bleibt reserviert. FileScope erkennt den Statusordner in jeder unterstützten App-Sprache. Nach einem Wechsel von Englisch auf Deutsch bleibt etwa eine unsignierte Datei in `unsigned` und wird beim erneuten Verschieben als bereits einsortiert gemeldet. Symbolische Dateilinks und andere Datei-Reparse-Points werden mit Hinweis übersprungen, ebenso verlinkte Zielordner. Ein gewöhnlicher Hardlink wird als einzelner Pfad verschoben; seine anderen Namen bleiben erhalten.

Vor dem Verschieben vergleicht FileScope die Dateikennung und die Änderungsdaten mit der Signaturprüfung. Über denselben Windows-Handle benennt es die bestätigte Datei um. Bei einer ersetzten oder geänderten Datei verwirft die Ergebniszeile die bisherigen Analysewerte und zeigt einen Hinweis zur erneuten Analyse. Fehlen verlässliche Identitätsdaten, überspringt FileScope die Datei.

Die Aktion läuft im Hintergrund und lässt sich zwischen Dateien abbrechen. Bereits ausgeführte Verschiebungen bleiben bestehen; es gibt kein automatisches Zurückverschieben. Erfolgreiche Zeilen erhalten sofort nach Abschluss des Vorgangs den neuen Pfad, behalten aber Analysewerte und ausgewählte Signatur. Explorer, Details, Suche und CSV/JSON-Export verwenden anschließend diesen Pfad. Zugriffsfehler betreffen nur die jeweilige Datei. Der skalierbare Abschlussdialog enthält Anzahl, Erfolge, übersprungene bzw. abgebrochene Einträge und Fehler mit Quell-/Zielpfaden; sein Text lässt sich markieren und kopieren. Dafür werden die Quelldateien nicht neu analysiert.

#### Dateisperren und Volumegrenzen

Ein Virenscanner oder Editor kann das Lesen einer Datei erlauben und zugleich das Umbenennen sperren. Meldet Windows einen Zugriffskonflikt, vermerkt FileScope den betroffenen Pfad und fährt ohne eigene Wartefrist oder automatische Wiederholung mit der nächsten Datei fort. Die Dauer des Windows-Aufrufs selbst kann variieren. Ein verweigerter Lesezugriff erscheint als Analysefehler. Fehlt die Bestätigung nach einem Verschiebeversuch, steht im Bericht **Ausgang unklar**. Vor einem neuen Versuch Quell- und Zielordner prüfen. [Windows-Freigaberegeln](https://learn.microsoft.com/windows/win32/api/fileapi/nf-fileapi-createfilew)

Beim Verschieben in den Status-Unterordner erhält dieselbe Datei auf demselben **Volume** einen neuen Pfad. Im normalen Betrieb wird für diesen Namenswechsel kein Dateiinhalt kopiert. Bei einem Wechsel auf ein anderes Volume, etwa zwischen zwei Partitionen derselben Festplatte, kopiert Windows im Regelfall die Datei und löscht anschließend die Quelle. Scheitert dieser zweite Schritt, können zwei vollständige Kopien bestehen bleiben. FileScope bietet für seine Statusordner kein Ziel auf einem anderen Volume an. [Umbenennen innerhalb eines Volumes](https://learn.microsoft.com/windows-hardware/drivers/ddi/ntifs/ns-ntifs-_file_rename_information) · [Volumewechsel mit File.Move](https://learn.microsoft.com/dotnet/api/system.io.file.move#remarks)

**Atomar** beschreibt eine einzelne, unteilbare Änderung. **Dauerhaft** beschreibt, ob das Ergebnis nach einem Stromausfall erhalten bleibt. **Eine Transaktion über den ganzen Stapel** würde alle Dateien gemeinsam übernehmen oder alle Änderungen zurücknehmen. FileScope protokolliert und bestätigt jede Datei einzeln. Der normale Namenswechsel liefert keine pauschale Zusage „nach Stromausfall immer genau A oder B“ für NTFS, ReFS und exFAT. NTFS protokolliert Änderungen an Metadaten, übliches exFAT führt kein solches Journal. [Transaktionseigenschaften](https://learn.microsoft.com/windows/win32/cossdk/acid-properties) · [Dateisystemvergleich](https://learn.microsoft.com/windows/win32/fileio/filesystem-functionality-comparison#journaling-and-change-log)

### Nach einem unterbrochenen Verschiebevorgang

Liegen mehrere offene Aufträge vor, zeigt FileScope beim nächsten Start eine gemeinsame Ablage mit Startzeit, Dateianzahl und erstem Quellpfad. Ein einzelner Bericht öffnet sich direkt. Jeder Bericht zeigt die ursprünglichen Pfade, die vorgesehenen Ziele und den letzten bestätigten Stand. **Ausgang unklar** bedeutet, dass die App den Vorgang angekündigt hat, aber keine Bestätigung speichern konnte. Vor einer neuen Verschiebung bitte Quell- und Zielordner prüfen. Auch am ursprünglichen Pfad kann inzwischen eine andere Datei liegen. **Beim nächsten Start wieder anzeigen** hebt den Bericht auf. **Bericht quittieren** entfernt nur diesen Bericht. Ein neuer Auftrag erfordert eine neue Auswahl.

### Über FileScope

Der **Über**-Knopf mit Info-Symbol öffnet einen Dialog über dem Hauptfenster. Er zeigt die Version des laufenden Programms einschließlich vorhandener Versionszusätze, eine kurze Funktionsliste und die genaue Bedeutung des gemeinsamen Dateizugriffs: FileScope öffnet jede Datei pro Analyse einmal; alle ausgewählten Hashes teilen sich einen vollständigen Lesedurchlauf. Header-, Versions- und Signaturprüfungen können zusätzlich lesen, Windows gegebenenfalls auch ergänzende Ressourcen.

Repository und Online-Lizenz werden erst beim Anklicken im Standardbrowser geöffnet. Der vollständige englische MIT-Lizenztext einschließlich Copyright ist außerdem aufklappbar und offline les- und kopierbar. Er stammt direkt aus der `LICENSE` im Repository, wird in die Anwendung eingebettet und zusätzlich in den Build-/Publish-Ordner kopiert. Kann der Browser nicht geöffnet werden, erscheint ein Hinweis im Dialog. Sprache und Design folgen der Anwendung; der Inhalt bleibt auch bei kleiner Fenstergröße scrollbar. **Schließen** oder Escape schließen den Dialog.

### Tastenkürzel in FileScope

**Strg+O** öffnet Dateien und **Strg+L** leert die Ergebnisliste. **Umschalt+F10** oder die **Menütaste** öffnet das Kontextmenü. Während eines Auftrags ist „Leeren“ gesperrt und **Esc** bricht den Auftrag ab.

Mit **Alt+F4** oder **×** brichst du den Auftrag ab und schließt FileScope. Einmal drücken genügt. Läuft bereits eine Verschiebung, wartet FileScope auf das Ende dieses Aufrufs. Der ausstehende Bericht erscheint beim nächsten Start.

### Ordnersuche und Export

Die Ordnersuche berücksichtigt auch versteckte Dateien. Verzeichnisverknüpfungen (Junctions und symbolische Links) innerhalb des ausgewählten Ordners werden übersprungen, damit keine Schleifen entstehen. FileScope meldet nicht lesbare Unterordner und durchsucht lesbare Geschwisterordner weiter. Beim Hinzufügen überspringt es bereits geladene Pfade. Mit **leeren & öffnen** liest FileScope den gewählten Ordner neu ein und behält die alte Liste, bis Ordnersuche und Dateiaufnahme erfolgreich abgeschlossen sind. Ein Abbruch der Suche fügt keine Zeilen hinzu. Beim Anhängen von Dateien oder während der Analyse bleiben bereits hinzugefügte Zeilen nach einem Abbruch erhalten. **Alle neu prüfen** verarbeitet sie erneut. **Leeren** entfernt alle Zeilen, sobald der Vorgang abgeschlossen oder der Abbruch beendet ist.

Beim Ablegen von Ordnern zeigt eine MessageBox vor Beginn der Suche deren Anzahl und bis zu fünf Pfade an. „Ja“ bestätigt die rekursive Auswertung aller abgelegten Ordner, „Nein“ verwirft den gesamten Drop einschließlich direkt mit abgelegter Dateien. Reine Datei-Drops benötigen keine Rückfrage. Bei überlappenden Suchordnern listet FileScope jeden vollständig gelesenen Teilbaum einmal auf. Eine Datei, die auch einzeln ausgewählt wurde, zählt beim Namensfilter nur einmal.

#### Symbolische Links, Junctions und Hardlinks

| Linkart | Verhalten bei der Ordnersuche |
| --- | --- |
| Verzeichnis-Symlink, Junction oder anderer Verzeichnis-Reparse-Point innerhalb eines Startordners | Wird gezählt und übersprungen. Damit werden auch Links zurück auf übergeordnete Ordner nicht rekursiv verfolgt. |
| Ein ausdrücklich ausgewählter oder abgelegter Startordner ist selbst ein Verzeichnislink | Sein Ziel wird als Startordner durchsucht; Verzeichnislinks innerhalb dieses Baums werden weiterhin übersprungen. |
| Symbolischer Link auf eine Datei | Bleibt ein eigener Dateipfad. Beim Analysieren wird sein Ziel geöffnet; ein nicht erreichbares oder zyklisch verlinktes Ziel erhält die übliche Fehlerdiagnose in seiner Zeile. |
| Hardlink auf eine Datei | Jeder unterschiedliche Pfad bleibt eine eigene Zeile und wird separat analysiert. Eine Zusammenfassung anhand der physischen Datei-ID findet nicht statt. |

Unter Windows können Hardlinks keine Verzeichnisse referenzieren und daher keine rekursiven Verzeichnisschleifen erzeugen. Der Windows-Komponentenspeicher `WinSxS` verwendet viele solcher Dateiverknüpfungen. Beim Einlesen verschiedener Hardlink-Pfade kann FileScope denselben Dateiinhalt mehrfach lesen; die Größen dieser Zeilen dürfen deshalb nicht als tatsächlich zusätzlich belegter Speicherplatz interpretiert werden. Siehe [Microsoft: Hardlinks und Junctions](https://learn.microsoft.com/en-us/windows/win32/fileio/hard-links-and-junctions) und [Windows-Komponentenspeicher](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/manage-the-component-store).

#### Diagnosedetails

Die Spalte **Diagnosedetails** steht standardmäßig direkt hinter **Analyse**. Bei gesetztem Häkchen erscheint sie mit der ersten Diagnose und bleibt ausgeblendet, solange keine geladene Zeile Diagnosedetails enthält. Auch bei ausgeblendeter Spalte steht die Anzahl in der Statusleiste. Maßgeblich sind die Diagnosen aller geladenen Zeilen, einschließlich ausgefilterter Zeilen und der jeweils ausgewählten Signatur. Die Statusleiste ergänzt die Anzahl betroffener Zeilen und bricht längere Meldungen um, damit der Hinweis sichtbar bleibt. Eine erneute Prüfung ohne Diagnosen oder „Leeren“ entfernt Spalte und Hinweis wieder. Gespeicherte Spaltenpositionen bleiben erhalten; **Optionen → Spaltenreihenfolge → Reihenfolge zurücksetzen** übernimmt die neue Standardposition. CSV-/JSON-Exportauswahl und Diagnosewerte bleiben von der automatischen Sichtbarkeit unabhängig.

#### Durchlaufstatistik

Die laufende Statusanzeige wird höchstens alle 100 ms aktualisiert. Sie nennt die aktuelle Datei und den Prüfschritt. Bei der eingebetteten Signatur und der Katalogsignatur zeigt ein kleiner, durchlaufender Balken direkt hinter dem Statustext die Wartezeit auf die Windows-Prüfung an. Das gilt für die Cacheprüfung und für die Online-Sperrprüfung. Der große Balken und das Taskleistensymbol zeigen währenddessen weiter den berechneten Gesamtfortschritt des Analysestapels. Sehr kurze Schritte können zwischen zwei Anzeigezeitpunkten liegen.

Ist die gerade geprüfte Datei ausgewählt, zeigt ihr aufgeklappter Detailbereich ebenfalls den aktuellen Prüfschritt. Auch bei der Ordnersuche, beim Vorbereiten der Dateiliste, beim Export und beim Verschieben ist die kleine Warteanzeige sichtbar. Bei diesen Vorgängen läuft die Anzeige im Taskleistensymbol ebenfalls durch. Nach Abschluss oder Abbruch verschwinden die Anzeigen.

Filter und Sortierung pausieren während eines Jobs; die bestehende Auswahl bleibt erhalten und wird am Ende erneut angewendet. Abschluss und Abbruch übernehmen alle bis dahin fertigen Ergebnisse sofort, ohne auf den nächsten Anzeigetakt zu warten. Alle gewählten Hashes bleiben Teil desselben Lesedurchlaufs; pro Datenblock werden sie nacheinander berechnet, weshalb die Anzeige sie als eine Phase zusammenfasst.

Nach einer Analyse zeigt die Statusleiste die **verarbeiteten Dateien**, die **Dauer** und die **Summe der bekannten Dateigrößen in Bytes** an. Die Dauer umfasst den Analysedurchlauf einschließlich der Signaturprüfung und ihrer Wartezeiten; die vorgelagerte Ordnersuche, Dateiaufnahme und ein späterer Export gehören nicht dazu. Der vorhandene Hinweis auf Diagnosedetails bleibt am Ende der Meldung stehen. Der Mittelpunkt ` · ` trennt sowohl die Durchlaufwerte als auch den optionalen Diagnosehinweis vom vorherigen Meldungsteil.

Beim Hinzufügen weiterer Dateien zählt nur der neue Durchlauf; „Alle neu prüfen“ bildet die Statistik für sämtliche geladenen Zeilen neu, unabhängig von Tabellenfiltern. Ein Abbruch zeigt die bis dahin abgeschlossenen Dateiergebnisse einschließlich Fehlerergebnissen an. Noch nicht abgeschlossene Dateien gehen nicht in die Summe ein. Fehlt eine Dateigröße, nennt die Statusleiste zusätzlich die Anzahl dieser Dateien. „Leeren“ entfernt die Statistik.

Die Größen stammen aus den bereits ermittelten Ergebnissen; die Dateien werden dafür nicht erneut geöffnet. Die Summe zählt pro analysiertem Pfad und beschreibt weder den tatsächlich belegten Speicherplatz noch die insgesamt gelesenen I/O-Bytes. Unterschiedliche Hardlink-Pfade zählen daher jeweils mit ihrer Dateigröße.

#### Langsame Dateien im Debugger eingrenzen

Die Phase „Prüfsummen werden berechnet“ umfasst sowohl das Lesen als auch alle ausgewählten Hashalgorithmen. Der Text allein unterscheidet diese Zeiten nicht. Der Anzeigetakt verzögert den Worker nicht; er ersetzt keine Laufzeitmessung.

| Haltepunkt | Was sich damit eingrenzen lässt |
| --- | --- |
| `FileAnalysisService.AnalyzeAsync`: `new FileStream(...)` | Öffnen der Datei; danach werden Länge und Änderungszeit abgefragt. |
| `StreamChecksumService.ComputeAsync`: `await stream.ReadAsync(...)` | Warten auf den nächsten gelesenen Block. |
| Direkt danach: `strategy.Append(...)` | Berechnen der ausgewählten Prüfsummen für diesen Block. |
| `FileAnalysisService.AnalyzeAsync`: `properties.Inspect(...)`, `peHeaders.Inspect(...)`, `signatures.Inspect(...)` | Versions-/Dateieigenschaften, Programmheader oder native Signaturprüfung einschließlich gegebenenfalls Online-Sperrprüfung. |

Für Dateien von 200–300 KiB lässt sich der Haltepunkt auf der `ReadAsync`-Zeile bedingen mit `bytesRead == 0 && stream.Length >= 200 * 1024 && stream.Length <= 300 * 1024`. Für eine bestimmte Datei ist ein bedingter Haltepunkt im Analysedienst auf `fullPath == @"C:\Pfad\datei.exe"` eindeutiger. Mit F10 über die jeweilige Anweisung gehen, um den wartenden Aufruf zu identifizieren. Vergleichsmessungen anschließend ohne angehaltenen Debugger und mit denselben Prüfoptionen durchführen. Wenn weitere Programme dieselben Dateien langsam lesen, ist das ein Hinweis, auch den gemeinsamen Dateizugriff außerhalb FileScopes zu untersuchen; daraus allein folgt noch keine Ursache.

Die native Tabellen-Navigation ist unter [Microsoft: Tastatur- und Mausverhalten des WPF-DataGrid](https://learn.microsoft.com/de-de/dotnet/desktop/wpf/controls/default-keyboard-and-mouse-behavior-in-the-datagrid-control) beschrieben. FileScope behält die eingebauten Strg+Pos1-/Strg+Ende-Kombinationen bei.

#### Exportformate

Der vorgeschlagene Dateiname enthält die UTC-Zeit beim Öffnen des Speichern-Dialogs, beispielsweise `FileScope_2026-11-08T16-25-13Z.csv` beziehungsweise `.json`. `Z` kennzeichnet UTC; die Uhrzeit verwendet Bindestriche, weil Doppelpunkte in Windows-Dateinamen nicht zulässig sind. Das Format bleibt bei jedem Sprachwechsel gleich. Der Vorschlag kann im Dialog geändert werden.

Der Exportdialog bietet CSV (`*.csv`, Standard) und JSON (`*.json`) als Dateitypen an. Ohne eingegebene Endung ergänzt der Dialog die Endung des gewählten Dateityps. Eine explizite Endung `.csv` oder `.json` bestimmt das Format, unabhängig von Groß-/Kleinschreibung. Andere Endungen werden mit einem Hinweis abgewiesen. Die Überschreibabfrage gilt für den tatsächlich zurückgegebenen Dateinamen; danach wird nichts umbenannt. FileScope schützt geladene Quelldateien auch dann, wenn der Zielpfad über eine Verzeichnisverknüpfung oder einen NTFS-Hardlink auf sie verweist. Erst nach erfolgreichem Schreiben übernimmt FileScope den fertigen Bericht aus der temporären Datei im Zielordner. Legt ein anderer Prozess die neu gewählte Zieldatei an oder bearbeitet er den zum Überschreiben freigegebenen Bericht während des Exports, bricht FileScope den Export mit einem Hinweis ab. Auch bei Abbruch oder Schreibfehlern bleibt ein vorhandener Bericht erhalten.

Alle **40 Felder** des Spaltenkatalogs sind auswählbar, auch PE-Maschinentyp, PE-Format und .NET-Plattform. Beim ersten Start sind alle Exportfelder gewählt. Die Auswahl wird als `ExportColumns` mit stabilen Spalten-IDs in der vorhandenen `settings.json` gespeichert; eine vollständig leere Auswahl bleibt leer und deaktiviert den Exportknopf. Reihenfolge, Sprache und Hashformat folgen den aktuellen Optionen. Pro Datei werden die Daten der jeweils ausgewählten Signatur exportiert. Es werden alle geladenen Zeilen in der Reihenfolge des Hinzufügens ausgegeben; Tabellenfilter und die Sortierung der Ansicht ändern diese Auswahl nicht. Fehlende Messergebnisse bleiben leer, Status und Diagnose bleiben erhalten.

Das CSV-Format verwendet **UTF-8 mit BOM**, standardmäßig **Semikolon** als Trennzeichen und CRLF als Zeilenenden. Unter Optionen → Exportieren lässt sich auch Komma wählen. `CsvDelimiter` wird in `settings.json` gespeichert; ältere Einstellungen ohne dieses Feld verwenden Semikolon. Die Wahl wird vor dem Export zusammen mit den Daten festgehalten, sodass ein späterer Optionswechsel eine laufende Ausgabe nicht verändert. Alle Felder stehen in doppelten Anführungszeichen; enthaltene Anführungszeichen werden verdoppelt. Zeilenumbrüche, Umlaute, chinesische Zeichen und Hashwerte bleiben erhalten.

Excel berücksichtigt beim direkten Öffnen einer CSV regionale Einstellungen. Wenn die Spalten nicht richtig getrennt werden, über **Daten → Aus Text/CSV** importieren und das beim Export gewählte Trennzeichen einstellen. Für Hashes, Seriennummern sowie Versionsfelder den Datentyp Text wählen, damit Excel führende Nullen oder Versionsnummern nicht automatisch umformatiert. Siehe [Microsoft: Text- und CSV-Dateien importieren](https://support.microsoft.com/en-us/excel/get-started/import-or-export-text-txt-or-csv-files).

JSON wird als eingerücktes Array von Objekten in **UTF-8 ohne BOM** geschrieben, ein Objekt pro geladener Datei. Die Eigenschaftsnamen sind stabile Spalten-IDs (z. B. `Name`, `SHA256`, `PeMachine`), unabhängig von der gewählten Sprache. Auswahl und Reihenfolge der Felder entsprechen CSV. Alle Werte sind Zeichenketten mit denselben Anzeigewerten wie im CSV-Export; fehlende Werte sind `""`. Damit bleiben führende Nullen, Versionsnummern und das gewählte Hashformat erhalten. Der CSV-Trennzeichenwähler beeinflusst JSON nicht.

```json
[
  { "Name": "Beispiel.exe", "SHA256": "0000ABCDEF", "PeMachine": "AMD64 (x64) (0x8664)" }
]
```

### Dateieigenschaften und Programm-Header

**Dateieigenschaften** liest die vorhandenen `VERSIONINFO`-Felder: Dateibeschreibung, Sprache, Datei- und Produktversion, Produktname, Hersteller, Originaldateiname, interner Name, Copyright, Marken und Kommentare. Fehlende Felder bleiben leer. „Dateityp“ kommt aus der Windows-Zuordnung der Dateiendung; es ist keine Inhaltsprüfung und kann von der tatsächlichen Datei abweichen. Ohne Windows wird die Endung angezeigt. Versionsfelder, Dateisprache und Windows-Typbezeichnung bleiben in ihrer Original-/Systemsprache; die Spaltenüberschriften wechseln mit der App-Sprache. Allgemeine Office-/PDF-Dokumenteigenschaften oder Bild-EXIF sind nicht Teil dieser Auswertung.

**EXE-Header / Plattform** prüft DOS-/PE-/NE-Kennung und liest den COFF-Maschinentyp, beispielsweise `i386 (0x014C)`, `AMD64 (x64)`, `ARM`, `ARM64` oder `Alpha`. Unbekannte Werte bleiben als Hexcode sichtbar. Die Erkennung richtet sich nach dem Dateiinhalt, nicht nach `.exe` oder `.dll`. Dateien ohne unterstützten PE- oder NE-Header liefern leere Header-Felder; beschädigte erkannte Header erhalten eine Diagnose.

Die zusätzlichen Spalten zeigen `PE32`/`PE32+` und bei vorhandenen CLR-Headern die .NET-Plattform. Ein IL-only-i386-PE kann `AnyCPU`, `AnyCPU (32 Bit bevorzugt)` oder explizit `i386` sein. Native Dateien haben keine .NET-Plattform. Maschinentyp und CLR-Flags beschreiben die Header und sind keine Garantie für Lauffähigkeit auf einem bestimmten Windows-System. Es wird ausschließlich gelesen; keine Assembly wird geladen oder ausgeführt.

**Windows-16-Bit-Dateien** verwenden NE (New Executable), nicht „PE16“. EXE und DLL werden als `NE (Win16)` mit `x86 (16-bit)` erkannt. NE enthält keinen COFF-Maschinentyp; deshalb wird kein PE-Hexcode erfunden. OS/2-, DOS-4.x- und Windows/386-Ziele bleiben unterscheidbar; bei Windows/386 und unbekannten Zielwerten wird keine 16-Bit-Codebreite unterstellt. Ein bloßes `MZ` am Dateianfang reicht nicht zur Win16-Erkennung, da auch PE, LE und LX einen DOS-Stub besitzen. Reine DOS-MZ-, LE- und LX-Dateien liefern weiterhin keine PE-/NE-Metadaten; ihre Prüfsummen sind davon unabhängig.

Die Werte erscheinen auch in Details, Kopierausgabe und Textsuche. Neu aktivierte Prüfungen gelten für den nächsten Durchlauf; für vorhandene Zeilen „Alle neu prüfen“ verwenden. Ein erwarteter Lesefehler einer optionalen Metadatenprüfung wird in der Diagnosespalte ergänzt; bereits berechnete Hashes und die übrigen Prüfungen bleiben erhalten. Die Verarbeitungsanzeige kann deshalb „Fertig“ zeigen, während eine optionale Auswertung eine Diagnose enthält.

### Eingebettete Signaturen und Kataloge

[So prüft Windows Zertifikate](../LIESMICH.md#was-die-zertifikatsprüfung-aussagt) · [Statuscodes und Farben](../LIESMICH.md#signaturstatus-filtern)

Der Umfang sind **die primäre und alle zusätzlichen eingebetteten Authenticode-Signaturen, die Windows über `WINTRUST_SIGNATURE_SETTINGS` meldet**. Jede wird separat geprüft, auch wenn die primäre Prüfung fehlschlägt. Text und Farbe des Signaturstatus folgen der ausgewählten Signatur. Die Tabelle zeigt deren Prüfstatus, kein pauschales „alle Signaturen gültig“. Zertifikate aus der Vertrauenskette und Zeitstempel-Unterzeichner werden nicht als zusätzliche Dateisignaturen angeboten. Signaturen innerhalb von Archiven, PDF-/Office-Signaturen sowie der Import eigenständiger CER/PFX-Zertifikate liegen außerhalb dieser Prüfung. Hashwerte können unabhängig davon für beliebige lesbare Dateien berechnet werden. „Keine eingebettete Signatur“ bedeutet deshalb nicht, dass eine Datei niemals anderweitig signiert ist.

**Katalogsignaturen.** Das Häkchen „Katalogsignaturen prüfen“ durchsucht die registrierten Windows-Kataloge und die `.cat`-Dateien, die du direkt oder über einen Ordner hinzugefügt hast. Der Dateinamenfilter darf beispielsweise nur DLLs aufnehmen. Mitgegebene Kataloge können diese DLLs trotzdem beschreiben. Kommt ein Katalog später hinzu, berücksichtigt „Alle neu prüfen“ ihn auch für bereits geladene Dateien. „Leeren“ verwirft die mitgegebenen Katalogpfade.

Die Spalte **Katalogsignatur** zeigt das Ergebnis der Mitgliedsprüfung. In den Dateidetails und im auswählbaren Exportfeld stehen Quelle, Katalogpfad, Mitgliedskennung sowie verfügbare Unterzeichner- und Vertrauensangaben. Ein Katalog kann einen Mitgliedseintrag enthalten und selbst unsigniert sein. Eine unvollständige Suche ist eigens gekennzeichnet, auch neben einem Treffer. Für eine DLL können daher nebeneinander `3 | Keine eingebettete Signatur` und eine gültige Katalogsignatur stehen. Die Filter können eine oder beide Quellen berücksichtigen. Die Verschiebegruppe richtet sich nach der eingebetteten Signatur. [Microsoft Learn zur Katalogprüfung](https://learn.microsoft.com/en-us/windows/win32/seccrypto/using-signtool-to-verify-a-file-signature)

**Zum Datum:** „Gültig ab“ ist der Gültigkeitsbeginn des Zertifikats. Ein X.509-Zertifikat enthält kein allgemeines separates Feld für das Datum seiner eigenen Unterzeichnung. Die Spalte zeigt stattdessen die Zeit aus dem Zeitstempel der Dateisignatur: ältere PKCS#9-Gegensignaturen oder RFC-3161-Token. Ein Zeitstempel bestätigt bei erfolgreicher Prüfung, dass die Signatur zu dieser Zeit bereits vorlag; er ist nicht zwingend der exakte Moment der ursprünglichen Unterzeichnung. Selbst angegebene `signingTime`-Attribute des Dateisignierers, die aktuelle Uhrzeit und der Gültigkeitsbeginn werden nicht als Ersatz verwendet.

Die Beschriftung „bestätigt“ verlangt einen erfolgreichen Windows-Prüfstatus, einen fehlerfrei geprüften Gegensignierer und einen ausgelesenen Zeitstempel, der zur von Windows verwendeten Prüfzeit passt. Andernfalls bleibt ein lesbares Datum „nicht bestätigt“; das ist keine Behauptung, dass der Zeitstempel ungültig sei. Offline fehlende Vertrauens-/Sperrinformationen können eine Bestätigung verhindern.

Die angezeigten Zertifikatsfingerabdrücke beziehen sich auf das Zertifikat; die Hashspalten beziehen sich auf die Datei. Der Zertifikatssignaturalgorithmus ist ebenfalls der Algorithmus des Zertifikats und nicht automatisch der Dateisignatur. MD5/SHA-1 sind für den Vergleich vorhandener/älterer Prüfsummen enthalten; SHA-256 ist voreingestellt.

Dateien werden nur gelesen. Während der Analyse bleibt derselbe Lesehandle offen; auf Windows verhindert die Freigabeart paralleles Schreiben/Löschen. Der native Prüfer erhält denselben Handle. Die untersuchten Programme werden nicht gestartet, Archive nicht entpackt und Zertifikate nicht installiert. Bei eingeschalteter Online-Sperrprüfung kann Windows Zertifizierungsstellen kontaktieren.

## Architektur

[Gemeinsame Bibliotheken und Projektverweise](../LIESMICH.md#architektur)

### FileScope-Komponenten

| Projekt / Komponente | Aufgabe |
| --- | --- |
| `MainViewModel` | Koordiniert Benutzeraktionen, Status und gefilterte Ergebnisansicht. Berechnet selbst keine Hashwerte. |
| `FileAnalysisService` | Orchestriert Dateizugriff, Prüfsummen, optionale Metadatenprüfer und Signaturstrategie. Liefert typisierte Resultate ohne UI-Texte zurück. |
| `IFilePropertiesInspector` / `IPeHeaderInspector` | Getrennte, injizierte Strategien für VERSIONINFO/Dateityp und PE-/CLR-Header. Ergebnisse sind UI-unabhängige Core-Modelle. |
| `FileDropBehavior` | Übersetzt Drag-and-drop-Ereignisse in ein ViewModel-Command. Auch über Textfeldern und Tabelle wirksam. |
| `OptionsViewModel` / `OptionsWindow` | Lokalisierte Optionen, vollständige Spaltenreihenfolge und Command-basierte Verschiebung. |
| `IFileMoveService` / `FileMoveService` | Verschiebt Dateien ohne Überschreiben und liefert pro Datei ein sprachneutrales Ergebnis; keine WPF-Abhängigkeit. |
| `SignatureMoveSelection` / `FileMoveReport` | Prüfen die Signaturgruppe und formatieren Zielnamen sowie Bericht in der gewählten Sprache. |
| `ColumnLayoutBehavior` | Überträgt stabile Spalten-IDs auf die `DisplayIndex`-Werte und synchronisiert manuelles Verschieben zurück; koordiniert die begrenzte automatische Breitenmessung. |
| `DigestFormatter` | Formatiert die vorhandenen Digest-Bytes; `FileRowViewModel` hält die dargestellten Werte im Cache. Die Core-Ergebnisse bleiben unverändert. |
| `IPreferencesStore` / `PreferencesStore` | Speichert kleine Benutzereinstellungen über eine temporäre Datei mit anschließendem Ersetzen der Zieldatei. |
| `BindingProxy` | Liefert den Fenster-DataContext an DataGrid-Spalten, die selbst keinen DataContext erben. Damit bleibt die Sichtbarkeit per Binding an die Prüfoptionen gekoppelt. |
| `CellBoundTemplateColumn` | Bindet den Inhalt der drei Vorlagenspalten ausdrücklich an den `DataContext` der jeweiligen Zelle. Die Bindung benötigt dadurch keine Suche nach einem übergeordneten Element und folgt dem Zeilenwechsel beim Recycling. Native Templates, Sortierung und Kopierbindungen bleiben erhalten. |

### Dateiaufnahme und Verarbeitung

`FileNameFilter` prüft Dateinamen im Core ohne Inhaltszugriff. Das Haupt-ViewModel verwendet für Dateiauswahl, Ordnersuche und Drag-and-drop denselben Aufnahmeweg. Ein aktives Muster wird einmal erstellt und für die ganze Aufnahme unverändert verwendet: ohne Groß-/Kleinschreibung, kulturunabhängig und mit 100 ms Zeitlimit pro Abgleich. Negative Ausblicke ermöglichen Ausschlüsse. Die Prüfung läuft im Hintergrund vor dem Anlegen neuer Zeilen; ein Abbruch oder Regex-Timeout während dieser Prüfung liefert keine Teilauswahl. Die anschließende Pfadnormalisierung, Deduplizierung und Analyse bleiben getrennte Arbeitsschritte. Ohne Muster bleibt die bestehende, portionsweise Dateiaufnahme erhalten.

Ein Hintergrund-Task verarbeitet den gesamten Analysedurchlauf. `AnalysisProgressBuffer` hält unter einer kurzen Sperre alle noch nicht übernommenen Resultate und nur den letzten Fortschrittsstand der aktuellen Datei. `Report` stellt keine Dispatcher-Aufträge ein. Ein `DispatcherTimer` mit Hintergrundpriorität leert den Puffer in `MainViewModel.StatusUpdateInterval` (100 ms); alle Änderungen an Zeilen, Bindungen und Status bleiben auf dem WPF-Thread. Die Taktzeit ist ein Mindestabstand, keine Echtzeitgarantie. Bei Abschluss oder Abbruch wird der Puffer unmittelbar übernommen; ein geschlossener Puffer verwirft verspätete Meldungen. Die gefilterte/sortierte Ansicht wird am Ende einmal erneuert, statt nach jeder Datei die gesamte Liste zu durchsuchen.

Während der Verarbeitung sind neue Dateiaufnahmen, Prüfoptionen und „Leeren“ gesperrt. Eine aktive native Windows-Signaturprüfung ist nicht mitten im Aufruf abbrechbar; „Abbrechen“ wartet auf deren Rückkehr. Danach ist „Leeren“ wieder verfügbar. Das Fenster bleibt bedienbar.

FileScope entfernt doppelte **normalisierte Pfade**. Unter Windows gilt für die Groß- und Kleinschreibung die Einstellung des jeweiligen übergeordneten Verzeichnisses. Unterschiedliche Pfade mit demselben Dateiinhalt bleiben separate Zeilen. Ordner werden über „Ordner öffnen...“ oder nach Bestätigung per Drag-and-drop mit derselben `IFolderScanner`-Strategie rekursiv eingelesen. `IConfirmationService` kapselt die MessageBox außerhalb des ViewModels und wird im Composition Root injiziert. Bei einem gemischten Drop werden erst nach abgeschlossener Suche Dateien hinzugefügt; ein Suchabbruch verwirft auch die direkt mit abgelegten Dateien. Ein nicht mehr zugänglicher Startordner wird gemeldet, während die übrigen Startordner weiter durchsucht werden. Sind sämtliche Prüf-Häkchen abgewählt, werden nur Pfad, Dateigröße und Änderungsdatum ermittelt.

`MainViewModel` misst jeden Analysedurchlauf mit `Stopwatch` und hält dessen Abschlusswerte als unveränderliche `AnalysisRunSummary` fest. Die UI-unabhängige Präsentationsklasse summiert vorhandene Ergebnisse, unterscheidet unbekannte Größen von leeren Dateien und formatiert den Abschluss in der gewählten Sprache. `decimal` erhält ganzzahlige Bytesummen auch oberhalb der `Int64`-Grenze exakt. Ein Sprachwechsel formatiert denselben Schnappschuss neu, ohne Zeit oder Größen erneut zu ermitteln.

### Prüfoptionen und Einstellungen

**Einstellungen.** `UserPreferences`, `AnalysisPreferences` und `WindowPreferences` sind bereits die Datenmodelle. `PreferencesStore` übernimmt über `IPreferencesStore` das Laden und Speichern dieser Daten als JSON mit `System.Text.Json`. `OptionsViewModel` koordiniert die Bedienung und Speicherung. Für die lokale Einstellungsdatei genügt diese Aufteilung. Eine zusätzliche Konfigurationsschicht mit `Microsoft.Extensions.Configuration` oder weitere Vermittler im Composition Root bringen für den aktuellen Funktionsumfang keinen erkennbaren Nutzen.

Die gewählten Prüfoptionen gelten als unveränderlicher Schnappschuss für einen Durchlauf. Ein späterer Sprach- oder Hashformatwechsel verändert keine Analysewerte. Die Auswahl im Hauptfenster (**leeren & öffnen**, fünf Hash-Häkchen, eingebettete Signaturprüfung, Katalogprüfung, Online-Sperrprüfung, Dateieigenschaften und PE-Header) wird bei jeder Änderung gespeichert. Im Optionsdialog schreibt erst **Speichern** die dort gewählten Werte für Sprache, Design, Hashformat, Pfadbreite, Spaltenreihenfolge, Sichtbarkeit und Export in `%LOCALAPPDATA%\FileScope\settings.json`. Ergebnisse und manuell veränderte Breiten gelten nur für die laufende Sitzung. Bei einem unlesbaren Einzelwert gilt der Standardwert für diese Einstellung. Das gilt auch für jedes Häkchen unter `Analysis`. Beim nächsten Speichern bleiben die übrigen Werte, zusätzliche JSON-Felder und unabhängige Änderungen aus anderen Fenstern erhalten. Schreibfehler werden im Optionsfenster angezeigt.

Auch eine vollständig abgewählte Prüfauswahl wird gespeichert. Die Online-Sperrprüfung lässt sich wählen, sobald die eingebettete Signaturprüfung oder die Katalogprüfung aktiv ist. Sind beide abgeschaltet, bleibt die Einstellung gespeichert. „Leeren“ setzt die Prüf-Häkchen nicht zurück.

Die Bindungen in `MainViewModel` verwenden `ClearBeforeOpeningFolder`, `ChecksumOptions[*].IsSelected`, `InspectCertificates`, `InspectCatalogs`, `OnlineRevocation`, `InspectFileProperties` und `InspectPeHeader`. Die Startwerte sind zentral in `AnalysisPreferences` in `Services/PreferencesStore.cs` definiert. Ältere Einstellungen ohne den Abschnitt `Analysis` verwenden die bisherigen Standards. Fehlen die Einstellungen für den Ordnerwechsel oder die Metadaten, sind diese Kästchen zunächst ausgeschaltet. Auch das Zurücksetzen auf Werkseinstellungen entfernt das Häkchen bei **leeren & öffnen**. `OptionsViewModel` speichert alle Bereiche gemeinsam, damit eine Änderung der Prüf-Häkchen keine anderen Einstellungen überschreibt.

Unter **Optionen → Einstellungen → Werkseinstellungen** setzt **Werkseinstellungen wiederherstellen…** nach einer Rückfrage die Einstellungen von FileScope auf die Werte des ersten Starts zurück. Das umfasst auch die Prüfoptionen, die Spalten- und Exportauswahl und alle gespeicherten Fenstergrößen. Nach erfolgreichem Zurücksetzen schließt sich das Optionsfenster.

#### Fenstergröße der Optionen

Das Optionsfenster speichert seine normale Breite/Höhe und den Maximierungszustand auch beim Abbrechen separat unter `OptionsWindow` in `settings.json`. Beim erneuten Öffnen (auch nach einem Programmneustart) werden diese Werte wiederhergestellt. Minimiertes Schließen erhält die letzte normale bzw. maximierte Ansicht. Ältere Einstellungen verwenden weiterhin die Standardgröße; die Größe wird wie beim Hauptfenster auf die verfügbare primäre Arbeitsfläche begrenzt. Die Position bleibt auf das Besitzerfenster zentriert.

### Tabellendarstellung

Die Häkchen unter **Optionen → Spaltenreihenfolge** legen fest, welche Spalten FileScope anzeigen darf. Für manche Spalten muss zusätzlich die jeweilige Prüfung aktiv sein oder ein passendes Ergebnis vorliegen. Entferne zum Beispiel hier das Häkchen bei **SHA-256**, um den Hash weiter zu berechnen und zu exportieren, ohne ihn in der Tabelle anzuzeigen. Auch das erneute Anhaken lässt die Prüfoption unverändert. Der Filter durchsucht weiterhin die verfügbaren Werte. Welche Felder in CSV und JSON gelangen, legst du im Reiter **Export** fest.

**Reihenfolge zurücksetzen** behält die Häkchen bei. **Abbrechen** stellt Reihenfolge, Sichtbarkeit und Breiten vom Öffnen des Dialogs wieder her. Die Werkseinstellungen setzen die Ansicht und die Prüfoptionen zurück.

`MainViewModel` hält die Zeilen mit Diagnosedetails in einer eigenen Menge. Änderungen am Analyseergebnis und an der Signaturauswahl aktualisieren diese Menge, ohne für jede Änderung die ganze Tabelle zu durchsuchen. `ShowDiagnosticColumn` meldet die Verfügbarkeit über den `BindingProxy`. Das gemeinsame `ColumnLayoutBehavior` berücksichtigt zusätzlich das gespeicherte Häkchen. `DiagnosticRowCount` liefert die Anzahl für den lokalisierten Statustext. Die Filteransicht verändert diese Menge nicht.

Neue Spalten werden bei einer bereits gespeicherten Reihenfolge hinten ergänzt und lassen sich unter Optionen einsortieren. Bei aktiver Signaturprüfung und gesetztem Häkchen für die Signaturauswahl bleibt diese Spalte sichtbar, solange irgendeine geladene Datei mehrere Signaturen hat, auch wenn diese gerade ausgefiltert ist. Nach Leeren oder einer erneuten Analyse ohne Mehrfachsignaturen verschwindet sie.

Die Breitenautomatik misst den sichtbaren Inhalt und wächst bei Bedarf bis zur jeweiligen Obergrenze. Die Pfadspalte bildet eine ausdrücklich einstellbare Ausnahme: `PathAutoWidth` ist standardmäßig aktiv und erlaubt ihre volle Inhaltsbreite. Ausgeschaltet startet die Spalte bei 320 geräteunabhängigen Pixeln, bleibt auf 600 begrenzt und ist mit der Maus anpassbar. `ColumnLayoutBehavior` reagiert unmittelbar auf das Häkchen, ohne die Breiten anderer Spalten zurückzusetzen. Die Wahl wird gespeichert; ältere Einstellungen ohne dieses Feld aktivieren die Automatik.

Ein Sprach-/Formatwechsel, „Leeren“ oder „Breiten neu anpassen“ startet die automatische Messung neu und erlaubt auch schmalere Spalten. Eine Pfadspalte mit ausgeschalteter Automatik behält dabei ihre manuelle Breite. Das Filtern allein setzt manuell gewählte Breiten nicht zurück. Der Pfad steht sowohl im XAML als auch im Standard-Spaltenkatalog zuletzt. Bereits gespeicherte Reihenfolgen bleiben erhalten; „Reihenfolge zurücksetzen“ stellt die Standardposition wieder her. Auch die ausgeschaltete Breitenautomatik bleibt beim Zurücksetzen der Reihenfolge erhalten.

Das Dateikontextmenü liegt im `DataGridRow`-Stil und verwendet die nativen WPF-Vorlagen. Der vorhandene `BindingProxy` bindet den Popup-DataContext direkt an das Haupt-ViewModel. Die Commands lesen die vom DataGrid synchronisierte Auswahl; sie erhalten keinen Zeilencontainer als Parameter. So kann ein Sprachwechsel mit `RowsView.Refresh()` einen offenen Menüeintrag nicht durch einen wiederverwendeten `PlacementTarget.DataContext` an eine falsche oder getrennte Zeile binden. Verschieben und Kopieren verwenden die ausgewählten Zeilen. `SingleSelectedRow` erlaubt die vier Shell-Aktionen und den Detailbereich nur für genau eine Datei. Rechtsklick auf eine bisher nicht markierte Zeile wählt diese allein, innerhalb einer vorhandenen Mehrfachauswahl bleibt die Gruppe erhalten. Shell-Fehler werden getrennt vom Analysestatus gehalten. Eine verspätete Explorer-Antwort wird nach Entfernen der Zeile oder Schließen des Fensters verworfen.

Beim horizontalen Scrollen kann WPF für `CellsPanelHorizontalOffset` einen geringfügig negativen Wert berechnen. Die Fluent-Vorlage bindet diesen Wert direkt an die Breite ihres internen „Alles auswählen“-Knopfs, auch bei ausgeblendeten Zeilenüberschriften. `DataGridScrollFix` ergänzt beim Laden der Tabelle ausschließlich für diese Bindung eine Begrenzung auf null. Positive Breiten bleiben erhalten; die native Vorlage, fixierte Spalten, Virtualisierung und automatische Spaltenbreiten bleiben bestehen. Die Binding-Fehlerausgabe wird nicht abgeschaltet.

### Ordnersuche und Exportstrategien

Die Exportarchitektur verwendet **Strategy**: `ResultExporter` implementiert `IResultExporter`, wählt die registrierte `IResultExportStrategy` anhand des Formats und übernimmt temporäre Datei, atomaren Austausch, Abbruch und Aufräumen. `CsvExportStrategy` und `JsonExportStrategy` schreiben nur in den bereitgestellten Stream. Die Strategien werden in `App.OnStartup` zusammengestellt. `ResultExportTable` enthält stabile IDs, übersetzte Überschriften und Werte, ohne WPF-Abhängigkeit. `ResultExportProjection` erfasst Zeilenzustand, Spalten und Sprache beim Start. Formatierung und Schreiben laufen im Hintergrund. Neue Exportfelder werden im zentralen Katalog `ColumnOption.CreateDefaults` ergänzt. Die Ordnersuche liegt getrennt in `IFolderScanner` / `FolderScanner`.

### Verschieben und Abschlussbericht

`MainViewModel` erhält die Mehrfachauswahl aus den Ereignissen der Tabelle und prüft sie mit der WPF-unabhängigen Klasse `SignatureMoveSelection`. Beim Start hält es Auswahl, Zielordner und bereits geladene Pfade als Momentaufnahme fest. `IFileMoveService` verarbeitet diese Daten im Hintergrund. Für geprüfte Verschiebungen unter Windows ruft `FileMoveService` die Methode `WindowsFileRename.Move` mit dem verifizierten Handle auf. Der pfadbasierte Aufruf verwendet `File.Move(..., overwrite: false)`. Sowohl die Vorprüfung als auch der Verschiebeaufruf verhindern ein Überschreiben. Der Dienst behandelt erwartete Dateisystemfehler pro Datei und liefert bei Abbruch bereits ausgeführte sowie noch nicht ausgeführte Einträge gemeinsam zurück.

`SignatureGroup.From` bildet den angezeigten Signaturstatus und den Prüfmodus auf eine gemeinsame Gruppe ab. Sowohl `FileRowViewModel.SignatureText` als auch `SignatureMoveSelection` verwenden diese Zuordnung. Nur bei gültigen Signaturen gehört der Online-/Cache-Modus zur Gruppengleichheit; andere Ergebnisse werden unabhängig vom Modus gruppiert. Die Codes sind ausdrücklich zugewiesen und hängen weder von der Reihenfolge des Core-Enums noch von einem nativen Fehlercode ab. Unbekannte Werte erhalten keine Gruppe und bieten kein Verschieben an.

Nach der Rückkehr aktualisiert `FileRowViewModel.Relocate` ausschließlich den Pfad der Zeile und ihres Analyseergebnisses. Hashes und Signaturauswahl bleiben erhalten; die Pfadmenge zur Duplikaterkennung wird mitgeführt. `IFileMoveReportService` öffnet den Bericht erst nach Ende des Jobs auf dem UI-Thread. Die kleine Informationsansicht braucht kein eigenes ViewModel: `FileMoveReport` formatiert ihre unveränderlichen Ergebnisse, während Sprache und Fluent-Design auch im geöffneten Dialog umschaltbar bleiben. Die konkreten Dienste werden wie die bestehenden Abhängigkeiten in `App.OnStartup` zusammengestellt.

[Wie beide Anwendungen Verschiebevorgänge protokollieren](../LIESMICH.md#vorgangsjournal)

### Programmheader

Die NE-Erweiterung liest den festen Header und prüft die Grenzen von Segment- und Einsprungtabellen. Sie durchsucht weder Nutzdaten noch Ressourcen und übernimmt den vorhandenen Stream samt Positionswiederherstellung. `NeHeaderReader` kapselt das NE-Layout getrennt vom vorhandenen PE-/CLR-Parser. Die internen Namen `InspectPeHeader`, `PeMachine` und `PeFormat` bleiben für gespeicherte Einstellungen und Exporte bestehen. Die sichtbaren Bezeichnungen sind nun „EXE-Header / Plattform“, „Architektur“ und „Programmformat“. CSV und JSON enthalten die erkannten NE-Werte automatisch. VERSIONINFO wird getrennt durch die Windows-API ausgewertet; ein eigener Parser für Win16-Versionsressourcen ist nicht erforderlich.

### Native Windows-API-Anbindung (P/Invoke)

[Gemeinsame Windows-APIs](../LIESMICH.md#native-windows-api-anbindung-pinvoke)

| Aufgabe | Windows-API / Systembibliothek | Zuständige Klasse |
| --- | --- | --- |
| Versionsressourcen vom offenen Handle lesen und Felder abfragen | `GetFileVersionInfoByHandle`, `VerQueryValueW` in `version.dll` | `WindowsFileVersionReader` |
| Sprachname abfragen und Versionspuffer freigeben | `VerLanguageNameW`, `LocalFree` in `kernel32.dll` | `WindowsFileVersionReader` |
| Nativen Dateizeiger bei Versions- und Katalogprüfungen sichern und zurücksetzen | `SetFilePointerEx` in `kernel32.dll` | `WindowsFilePointer` |
| Registrierte Bezeichnung einer Dateiendung abfragen | `SHGetFileInfoW` in `shell32.dll`; `CoInitializeEx` / `CoUninitialize` in `ole32.dll` | `FilePropertiesInspector` |

Die meisten Importe verwenden `LibraryImport` mit zur Übersetzungszeit erzeugtem Marshalling-Code. `SHGetFileInfoW` verwendet bewusst `DllImport`, weil `SHFILEINFOW` die beiden Zeichenfelder direkt in der Struktur enthält und deren `ByValTStr`-Marshalling hier nicht vom Quellcodegenerator unterstützt wird. `GetFileVersionInfoByHandle` wird einmalig mit `NativeLibrary.TryLoad` / `TryGetExport` aufgelöst und als Delegate zwischengespeichert; so bleibt ein fehlender Export als Kompatibilitätsfall behandelbar.

#### Besitz und Lebensdauer nativer Ressourcen

| Ressource | Besitz und Freigabe |
| --- | --- |
| `FileStream` und sein Datei-Handle | `FileAnalysisService` öffnet und schließt den Stream. Die Strategien leihen ihn nur aus und laufen nacheinander. Der Aufrufer darf ihn während einer Prüfung weder schließen noch gleichzeitig anderweitig verwenden. |
| Versionspuffer und Zeiger aus `VerQueryValueW` | Der von Windows gelieferte Puffer wird nach dem Kopieren mit `LocalFree` freigegeben, auch wenn ein fehlgeschlagener Aufruf Speicher geliefert hat. Zeiger auf einzelne Felder gehören zum Gesamtpuffer und werden nicht einzeln freigegeben. |
| Geladene `version.dll` für den zwischengespeicherten Delegate | Eine Bibliotheksreferenz bleibt für die Prozesslebensdauer erhalten. Fehlt der Export oder scheitert die Einrichtung des Delegates, wird diese Referenz wieder freigegeben. |

#### Versionsressourcen

`IFilePropertiesInspector` erhält denselben `FileStream` wie die Prüfsummen- und Signaturprüfung. `WindowsFileVersionReader` kapselt `GetFileVersionInfoByHandle`, die Auswertung des zurückgegebenen Puffers und dessen Freigabe. Die Auswahl der Sprach-/Codepage-Tabelle und die MUI-Flags folgen der bisherigen .NET-Abfrage. Normale Dateien ohne Versionsressourcen bleiben ohne Metadatenfehler. Native Lesefehler erhalten eine Diagnose; sie lösen keine zweite Pfad-Abfrage aus. Auf anderen Betriebssystemen oder bei fehlendem Windows-Export bleibt `FileVersionInfo.GetVersionInfo(path)` als Kompatibilitätslösung erhalten.

Bei NE-Dateien kann Windows den nativen Dateizeiger verschieben, obwohl `FileStream.Position` unverändert bleibt. Beim Ausleihen über `SafeFileHandle` synchronisiert .NET zunächst den nativen Dateizeiger mit der verwalteten Position. Der Inspector sichert diesen synchronisierten Zustand und stellt beide Positionen nach der Versionsabfrage wieder her, auch beim Abbruch oder einem Lesefehler. Der geliehene Stream bleibt geöffnet.

#### Dateityp und COM-Initialisierung

Für die Dateitypbezeichnung kombiniert `ReadWindowsType` `SHGFI_TYPENAME` mit `SHGFI_USEFILEATTRIBUTES` und übergibt nur die Endung sowie `FILE_ATTRIBUTE_NORMAL`. Damit wird die registrierte Zuordnung abgefragt; der Aufruf benötigt weder die Quelldatei noch ein Dateisymbol. Die COM-Initialisierung gilt für den aufrufenden Thread. Sowohl `S_OK` als auch `S_FALSE` werden durch `CoUninitialize` ausgeglichen. Bei `RPC_E_CHANGED_MODE` nutzt der Code den vorhandenen COM-Kontext, ohne eine eigene erfolgreiche Initialisierung zu behaupten oder diesen fremden Kontext herunterzufahren. Siehe [SHGetFileInfoW](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shgetfileinfow) und [CoInitializeEx](https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-coinitializeex).

### Splashscreen und Bildressourcen

`Resources/FileScopeSplash.png` ist die unveränderte 256-Pixel-PNG-Variante aus dem vorhandenen App-Icon; dessen Vorlage ist `docs/Oranges FS-App-Symbol.png`. Die Build-Aktion `SplashScreen` bettet das Bild ein und lässt WPF den frühen Aufruf `Show(true)` vor `App.InitializeComponent()` erzeugen. Es braucht weder eine lose PNG-Datei neben der EXE noch einen eigenen Startup-Thread. Die automatische Ausblendung übernimmt WPF; Verzögerungen vor dem verwalteten Programmeinstieg kann dieser Splash noch nicht überbrücken.

Icon und Splash lassen sich aus derselben Vorlage erneuern:

```powershell
.\docs\build-icon.ps1 -InputPng '.\docs\Oranges FS-App-Symbol.png' -OutputIco '.\src\FileScope.App\Resources\FileScope.ico' -OutputSplash '.\src\FileScope.App\Resources\FileScopeSplash.png'
```

### Verwendete Entwurfsmuster

| Entwurfsmuster | Umsetzung in FileScope | Zweck |
| --- | --- | --- |
| **Strategy** | `IChecksumStrategy`, `ISignatureInspector`, `IFilePropertiesInspector`, `IPeHeaderInspector` sowie `IResultExportStrategy` mit `CsvExportStrategy` und `JsonExportStrategy` | Analyse- und Exportverfahren lassen sich hinter gemeinsamen Verträgen austauschen. Die Orchestrierung muss ihre Einzelheiten nicht kennen. |
| **Factory (einfache Fabrik)** | `IChecksumStrategyFactory` / `ChecksumStrategyFactory.Create` | Erzeugt für den gewählten Hashalgorithmus eine neue, passend konfigurierte Strategie. Der zustandsbehaftete Hash wird nicht zwischen Dateien geteilt. |
| **Command** | `RelayCommand` und `AsyncRelayCommand` implementieren `ICommand` | Buttons, Tastenkürzel und Drag-and-drop lösen ViewModel-Aktionen aus. Ausführbarkeit und Schutz vor parallelem Mehrfachstart liegen im Command. |
| **Observer** | `INotifyPropertyChanged`, `ObservableCollection` und Ereignisse wie `CultureChanged`, `ColumnOrderChanged` und `SignatureSelectionChanged` | Oberfläche und abhängige Komponenten reagieren auf Zustandsänderungen. Auch die Diagnoseanzeige wird aus den Zeilenereignissen aktualisiert. |
| **Adapter** | `WindowsAuthenticodeInspector`, `FilePropertiesInspector`, `FilePickerService` und `ConfirmationService` | Übersetzen Windows-/WPF-Aufrufe und deren Ergebnisse in die von der Anwendung verwendeten Schnittstellen und Modelle. |
| **Fassade** | `IFileAnalysisService` / `FileAnalysisService.AnalyzeAsync` | Bietet einen gemeinsamen Einstieg für Dateizugriff, Hashberechnung, Metadaten und Signaturprüfung und führt deren Ergebnisse zusammen. |

Ergänzend strukturieren **MVVM** als Architekturmuster und **Dependency Injection über Konstruktoren** die Anwendung. `App.OnStartup` bildet den **Composition Root**, an dem die konkreten Komponenten zusammengestellt werden; die Tests können dort eingesetzte Dienste durch Testimplementierungen ersetzen.

## Erweitern

### Code

**Weiterer Hash:** `ChecksumAlgorithm` erweitern, die Factory um eine passende `IChecksumStrategy` ergänzen und eine Option/Spalte im App-Projekt hinzufügen. `StreamChecksumService` muss dabei nicht geändert werden.

**Andere Signaturprüfung:** `ISignatureInspector` implementieren und im Composition Root austauschen oder eine zusammengesetzte Strategie einfügen. Neue, dauerhaft benötigte Resultatfelder gehören in die Core-Modelle.

**Weitere Sprache:** Gleichnamige Schlüssel in `Strings.<culture>.resx` ergänzen, die Sprache in `LocalizationService.Languages` aufnehmen und gegebenenfalls die Startsprachauswahl erweitern.

[Sprachressourcen](../LIESMICH.md#sprachressourcen) · [Überprüfung](../LIESMICH.md#überprüfung) · [Code-Stil](../LIESMICH.md#code-stil)

## Testabdeckung

[Tests ausführen](../LIESMICH.md#überprüfung)

Die [Fenstertests](../tests/FileScope.Ui.Tests/JobCloseTests.cs) prüfen einzelne und wiederholte Schließwünsche während der rekursiven Suche, der Übernahme von Dateinamen, der Hashberechnung, der Signaturprüfung und beim Verschieben in einen Statusordner. Eine kontrolliert verzögerte Antwort simuliert die Online-Prüfung. Das Fenster schließt sich, sobald der Auftrag beendet ist und die Einstellungen gespeichert sind. Eigene Tests prüfen, dass **Esc** das Fenster offen lässt und der Verschiebebericht sofort erscheint. Die Prozesstests beenden die App unmittelbar vor oder nach der zweiten Umbenennung über ein Dateihandle.

| Testprojekt | Was die Tests prüfen |
| --- | --- |
| `FileScope.Core.Tests` | Änderungen am freigegebenen Exportziel, das Verschieben geprüfter Dateiversionen, die Unterscheidung von Verzeichnissen mit abweichender Groß- und Kleinschreibung, den Schutz geladener Quellen und zwischenzeitlich belegter Exportziele, das Vorgangsjournal, Prüfsummen, Dateisuche, Exporte, PE/NE, Metadaten und Signaturen. Die Verschiebetests beenden den Prozess unmittelbar vor oder nach dem Verschieben einer Datei. Weitere Fälle prüfen widersprüchliche Journaleinträge, eine inzwischen belegte Zieldatei und den Erhalt von NTFS-Zusatzdatenströmen beim erneuten Verschieben einer zuvor gesperrten Datei. Geprüft werden auch die Zuordnung der Hashalgorithmen bei Signaturen und Katalogen, die Katalogsuche, das Wiederherstellen des Dateizeigers, der Erhalt der Prüfsummen bei Katalogfehlern und das Aufräumen bei vorübergehenden und anhaltenden Windows-Dateisperren. |
| `FileScope.Presentation.Tests` | Die Statusordner und den verzögert formatierten Export nach einem Sprachwechsel, den Neustart nach einem ungültigen Einzelwert und Änderungen aus zwei Fenstern, die Übergabe großer Dateiauswahlen zwischen beiden Apps, die bedarfsgerechte Darstellung und Suche von Prüfsummen und Zertifikatsfingerabdrücken, Optionsvorschau, Rücknahme und Schreibfehler sowie die Filter für beide Signaturquellen und ihre Hexcodes in drei Sprachen, Katalogdetails in Suche und Export, Detailtexte beim Phasenwechsel und 15 Konsistenzprüfungen einschließlich der XAML-Textschlüssel und Button-Commands beider Anwendungen. |
| `FileScope.Ui.Tests` | Den Ordnerwechsel mit und ohne Leeren, das Speichern und Wiederherstellen des Häkchens, die Menüanordnung in allen drei Sprachen, das Öffnen eines Ordnerbaums mit verzögertem Verzeichniszugriff und echten SHA-256-Ergebnissen in der Tabelle, das Scrollen mit offenem Signaturhinweis, die Texteingabe während einer Suche über 50.000 Zeilen, den wieder geöffneten Verschiebebericht, die erneute Analyse einer ersetzten Datei, das Schließen bei ausstehenden Speichervorgängen, zwei gleichzeitige Explorer-Aufrufe bei offenem Fenster, den Abbruch bei langsamer Ordnererkennung, die Explorer-Mehrfachauswahl, die Kontextmenü-Einstellungen, den Export bei ausgeblendeten Quellzeilen und verknüpften Ordnern, Wiederanlaufberichte bei mehreren gleichzeitig geöffneten Instanzen, Oberfläche und Bedienabläufe, einschließlich Katalog-Badges, eigenständig ladbarer Optionsfußzeile, Abbrechen mit manuellen Spaltenbreiten, Katalogauswahl mit aktivem Einlesefilter, Leerzeichen im Tabellenfilter, der Detailanzeige während einer laufenden Analyse, des Signaturwechsels in einer gefilterten Tabellenzeile und großer Mehrfachauswahlen beim Verschieben. Ein Test mit 1.500 Dateizeilen prüft Mausrad und Scrollbalken beim Auf- und Zuklappen von Menü und Dateidetails. |

## Technische Referenzen

- [FileVersionInfo](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.fileversioninfo?view=net-10.0)
- [GetFileVersionInfoByHandle](https://learn.microsoft.com/en-us/windows/win32/menurc/getfileversioninfobyhandle)
- [VerQueryValueW](https://learn.microsoft.com/en-us/windows/win32/api/winver/nf-winver-verqueryvaluew)
- [PE- und COFF-Format](https://learn.microsoft.com/en-us/windows/win32/debug/pe-format)
- [Windows-Dateityp: SHGetFileInfoW](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shgetfileinfow)

NE-Layoutreferenzen: [Open Watcom: exeos2.h](https://github.com/open-watcom/open-watcom-v2/blob/master/bld/watcom/h/exeos2.h), [Wine: IMAGE_OS2_HEADER](https://github.com/wine-mirror/wine/blob/master/include/winnt.h).
