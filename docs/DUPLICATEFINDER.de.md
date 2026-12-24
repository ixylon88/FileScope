# DuplicateFinder

[English](DUPLICATEFINDER.md) · **Deutsch** · [Projektübersicht](../LIESMICH.md) · [FileScope](FILESCOPE.de.md)

DuplicateFinder findet binär identische Dateien in mehreren frei wählbaren Suchordnern. Jeder Suchordner erhält eine **Aufbewahrungspriorität**. Eine höhere Zahl bedeutet, dass seine Dateien bevorzugt erhalten bleiben. Liegt eine Datei unter mehreren eingetragenen Suchordnern, gilt die Priorität des tiefsten eingetragenen Ordners. Die Reihenfolge in der Liste spielt dabei keine Rolle.

Hat `Archiv` die Priorität 10 und `Archiv\Fotos` die Priorität 3, erhalten auch die Dateien in `Archiv\Fotos\2025` die 3. Ist dort eine Kopie mit einer Datei direkt in `Archiv` identisch, schützt die automatische Bereinigung die Archivkopie. Bei vertauschten Prioritäten schützt sie die Kopie in `Fotos`. DuplicateFinder durchsucht den gemeinsamen Teilbaum einmal. War ein Unterordner vorübergehend unlesbar, kann der zweite Suchordner ihn erneut erfassen. Bereits vollständig durchsuchte Nachbarordner werden dabei übersprungen.

## Starten

In Visual Studio `DuplicateFinder.App` als Startprojekt wählen. In VS Code den Workspace `FileScope.code-workspace` öffnen und unter **Terminal → Task ausführen** den zur Windows-Architektur passenden Task **DuplicateFinder: Run (win-x64)** oder **DuplicateFinder: Run (win-arm64)** wählen. Dieselben Skripte lassen sich im Repository direkt aufrufen.

```powershell
.\Build.ps1 -Application DuplicateFinder -Run -Runtime win-x64
.\Verify.ps1 -Application DuplicateFinder
```

Für ARM64 beim Start `-Runtime win-arm64` angeben. Verify verwendet ohne `-Runtime` die Architektur des SDK-Hosts. [Build-, Test- und Publish-Tasks](../LIESMICH.md#vs-code-workspace-tasks)

Unter **Optionen → Suchordner → Ordner hinzufügen** die Suchordner wählen. Neue Suchordner beginnen gleichrangig bei 0. Ein Doppelklick auf eine Priorität macht sie editierbar. Beispielsweise kann das Archiv die Priorität 10 und der Downloadordner die Priorität 1 erhalten. **Speichern** übernimmt die Einstellungen. **Ordner durchsuchen** oder **F5** startet den Suchlauf. **Strg+F** fokussiert den Tabellenfilter. Die Filterung erfasst unter anderem Pfade, Prüfsummen und Herausgeber.

DuplicateFinder speichert die Ordner mit ihren Prioritäten in `%LOCALAPPDATA%\DuplicateFinder\search-roots.json`. Beim Update übernimmt die App die vorhandene Liste aus `settings.json`. Ungültige Einträge werden einzeln übersprungen. Getrennte Netzlaufwerke und externe Datenträger bleiben eingetragen.

Enthält die allgemeine Einstellungsdatei einen unlesbaren Einzelwert, verwendet DuplicateFinder dafür den Standardwert. Die übrigen Optionen und die separat gespeicherten Suchordner bleiben erhalten. Auch ein späteres Speichern der Fenstergröße übernimmt unabhängige Änderungen anderer Fenster.

Nach einem unterbrochenen gemeinsamen Speichervorgang stellt DuplicateFinder die vorherigen Einstellungen und Suchordner aus `settings.json.undo` wieder her. Ist die Wiederherstellungsdatei selbst beschädigt, lädt die App die lesbaren Einstellungen und Suchordner. Sie bewahrt die beschädigte Datei als `settings.json.undo.damaged-….bak` auf und zeigt den Pfad im Hauptfenster an.

Unter **Optionen → Einstellungen → Kontextmenü des Windows-Explorers** lässt sich **In DuplicateFinder prüfen** für das aktuelle Windows-Konto ein- und ausschalten. Der Reiter zeigt den vom Explorer verwendeten Programmpfad. Nach einem Umzug oder beim Wechsel zwischen zwei Kopien wählt **Diese Programmkopie für den Explorer verwenden** die laufende Kopie. **Speichern** übernimmt diese Auswahl. Der Explorer-Befehl öffnet die ausgewählten Dateien und Ordner gemeinsam in einem neuen Fenster. DuplicateFinder durchsucht ausgewählte Ordner rekursiv. Bei einzeln gewählten Dateien berücksichtigt es genau diese Dateien. Sind ein Ordner und eine seiner Dateien gemeinsam ausgewählt, zählt der Suchlauf die Datei einmal und übernimmt die Datei-ID aus dem Ordner, sofern das Dateisystem sie liefert. Bei einzeln gewählten Dateien liest DuplicateFinder die Einträge ihres gemeinsamen Elternordners bis zum letzten gesuchten Namen. Nur ausgewählte Dateien gehen in die Analyse ein. Fehlt bei einer Einzeldatei die Datei-ID, bleibt sie sichtbar und die manuelle Papierkorbaktion erfordert weiterhin eine bestätigte Identität. Alle Startobjekte haben dieselbe Priorität. Unter Windows 11 steht der Befehl unter **Weitere Optionen anzeigen**.

**Startobjekte prüfen** oder **F5** wiederholt die Explorer-Auswahl. **Optionen → Startobjekte** zeigt die übergebenen Pfade in einer schreibgeschützten Tabelle. Mit **Gespeicherte Suchordner verwenden** öffnet sich die gespeicherte Ordnerliste mit ihren Prioritäten zur Bearbeitung. **Speichern** übernimmt den Wechsel und räumt die bisherigen Ergebnisse aus dem Fenster. **Abbrechen** behält die Startobjekte und ihre Ergebnisse bei. Der nächste Suchlauf startet mit **Ordner durchsuchen** oder **F5**.

## Ergebnisse und Bedienung

Unter **Optionen → Suchordner → Dateigröße beim Einlesen** lassen sich eine Mindest- und eine Höchstgröße für den Hauptdatenstrom setzen. Anfangs sind beide Felder leer und alle Größen zugelassen. Jede Grenze lässt sich einzeln setzen und zählt mit. **Von 200 kB bis 1,5 MB** erfasst beispielsweise 200.000 bis 1.500.000 Byte. **Bis 0 B** findet ausschließlich leere Hauptdatenströme. Pro Feld stehen B, kB, MB und GB zur Wahl (1 kB = 1.000 Byte).

Bei **Dateien suchen** zeigt die Statusleiste den aktuellen Pfad und zählt die gesichteten Dateieinträge über alle Suchordner hinweg. Während dieser Suche läuft der Balken durch. Sobald die Ordner aufgelistet sind, prüft DuplicateFinder Dateien mit gleicher Größe. Bei ausschließlich einmaligen Größen endet die Suche an dieser Stelle.

Die **Prüfkandidaten-Übersicht** öffnet sich automatisch, sobald die Größenprüfung mindestens zwei Kandidaten mit exakt gleicher Bytezahl ergibt. Jeder aufklappbare Gruppenkopf enthält die gemeinsame Dateigröße, etwa **22,12 MB (22.123.455 Byte)**. Die Zeilen zeigen die vollständigen Pfade. DuplicateFinder sortiert die Größengruppen und bereitet die Zeilen im Hintergrund vor. Wer die Übersicht währenddessen öffnet, sieht bis zur vollständigen Liste den Wartehinweis. Nach Abschluss steht bei bestätigten Treffern die Nummer ihrer Duplikatgruppe im Hauptfenster. Eine Größengruppe kann mehrere Duplikatgruppen enthalten oder ganz ohne Treffer bleiben. Auch die Duplikatgruppen im Hauptfenster zeigen die gemeinsame Größe.

Das Berichtsfenster schließt sich standardmäßig am Ende des Suchlaufs. Das Häkchen **Fenster nach Abschluss der Untersuchung schließen** speichert die gewünschte Einstellung. Die Übersicht hat einen eigenen Taskleisteneintrag mit dem DuplicateFinder-Symbol. Der Knopf **Prüfkandidaten-Übersicht** neben den Gruppenaktionen holt das vorhandene Fenster nach vorn und stellt es nach dem Minimieren in der vorherigen Größe wieder her. Nach dem Schließen öffnet der Knopf den Bericht erneut. Bei einem Abbruch bleiben die Ergebnisse und der Bericht des letzten abgeschlossenen Suchlaufs verfügbar.

Links in der Statusleiste steht der Fortschritt des aktuellen Schritts. **Prüfsummen (853 Dateien)** bezeichnet beispielsweise alle 853 Dateien mit einem gleich großen Gegenstück. Der Balken zählt die bearbeiteten Dateien und berücksichtigt beim Lesen den Anteil der gerade geöffneten Datei. Bei Signaturen und Katalogzuordnungen zählt die Anzeige die Dateien der byteweise bestätigten Gruppen, beim Aufbau des Katalogindexes die zu verarbeitenden Katalogdateien. Die Zahl in Klammern bleibt während des Schritts gleich.

Beim **Gruppieren der Prüfsummen** zeigt der Balken den Anteil der bereits zugeordneten Dateieinträge. Beim **Bytevergleich** dient die erste Datei jeder Gruppe mit identischem Hash als Referenz. Für jede weitere Datei wächst der Balken bereits beim Vergleichen der Datenblöcke. Er läuft über alle Hashgruppen hinweg. Nach der Untersuchung der bestätigten Treffer zeigt **Zusatzdatenströme vergleichen** den Fortschritt für die benannten NTFS-Datenströme. Beide Schritte verwenden die ohnehin gelesenen Bytes. Der Tooltip zeigt den aktuellen Pfad. Das Taskleistensymbol folgt demselben Balken. Nach Abschluss oder Abbruch steht die Statuszeile wieder am linken Rand.

Im Debug-Build beginnt jede Meldung mit einem sprachunabhängigen Code. Eine Quelltextsuche nach `ScanStage.Hash` führt zur Prüfsummenberechnung, `ScanStage.Search` zum Auflisten der Ordner, `ScanStage.OpenHashCandidate` zur Prüfung beim Öffnen und `ScanStage.Compare` zum Bytevergleich. Der lokale Start erfolgt mit `.\Build.ps1 -Application DuplicateFinder -Configuration Debug -Run`. Die Windows-Prüfläufe für Entwicklungsbranches und Pull Requests enthalten die Pakete `DuplicateFinder-win-x64-debug` und `DuplicateFinder-win-arm64-debug`.

Der Bereich gilt vor Prüfsummen, Signaturprüfung und Binärvergleich. Auch **Alle gescannten Dateien** beim Bereinigen umfasst nur Dateien aus diesem Bereich. Nach einer Änderung der Grenzen startet **F5** einen neuen Suchlauf. Der Tabellenfilter lässt sich anschließend jederzeit ändern. Bei aktiver Katalogsuche merkt sich DuplicateFinder die Pfade von `.cat`-Dateien außerhalb des Größenbereichs. Er öffnet sie erst für die erste byteweise bestätigte Duplikatgruppe. So kann auch ein kleiner Katalog die Signaturinformationen zu einer großen Datei liefern.

Das einklappbare Menü gliedert sich in **Suche und Bereinigung**, **Ergebnistabelle** und **Optionen und Hilfe**. Beide Anwendungen bieten ein helles und ein dunkles Design, eine filterbare Tabelle, eine Detailansicht und eine Statusleiste.

**F1** oder der Knopf **Tastenkürzel** öffnet die gemeinsame Übersicht. **Esc** oder **Enter** schließt sie. Darin stehen auch die DuplicateFinder-Befehle **F5** für die Suche und **Strg+F** für den Filter. [Gemeinsame Tabellenkürzel](../LIESMICH.md#tastenkürzel)

Im Hauptfenster brichst du mit **Esc** oder **Abbrechen** den Auftrag ab und kannst weiterarbeiten. Mit **Alt+F4** oder **×** brichst du den Auftrag ab und schließt DuplicateFinder. Einmal drücken genügt. Bei der Bereinigung kann ein laufender Transfer noch zu Ende gehen. Die übrigen Dateien bleiben an ihrem Platz. Der ausstehende Bericht erscheint beim nächsten Start.

Unter **Optionen → Einstellungen → Werkseinstellungen** setzt **Werkseinstellungen wiederherstellen…** nach einer Rückfrage alle gespeicherten DuplicateFinder-Optionen zurück. Dazu gehören die Suchordner mit ihren Prioritäten, die Analyseoptionen, der FileScope-Pfad und die Fenstergrößen. Nach erfolgreichem Zurücksetzen schließt sich das Optionsfenster.

Im Optionsfenster steht **Design** oben rechts. Darunter stehen **Hashdarstellung** links und **Sprache** rechts. Alle drei Einstellungen wirken sofort als Vorschau. Die Hashdarstellung gilt für vorhandene und künftige Prüfsummen und Zertifikatsfingerabdrücke. Zur Auswahl stehen Hex mit Groß- oder Kleinbuchstaben, Hex mit Doppelpunkten, Base64 und Base64url. Tabelle und kopierbare Details verwenden das gewählte Format. **Speichern** übernimmt die Vorschau, **Abbrechen** und das Schließen über das Fensterkreuz stellen die vorherige Darstellung wieder her.

Unter **Optionen → Spaltenreihenfolge** findest du alle zwölf Ergebnisspalten. Mit den Häkchen legst du fest, welche davon sichtbar sind. **Dateiname** bleibt sichtbar, weil du dort Dateien markierst. Du kannst die Spalte wie jede andere verschieben. Wähle eine Spaltenbezeichnung und nutze die Schaltflächen zum Verschieben. Das geht auch bei ausgeblendeten Spalten. Beim Einblenden erscheint die Spalte an der gewählten Stelle. Ziehst du eine Überschrift direkt in der Tabelle an eine andere Stelle, speichert DuplicateFinder die Änderung sofort.

Die Tabelle zeigt deine Änderungen als Vorschau. **Speichern** übernimmt sie. **Abbrechen** stellt die vorherige Reihenfolge, Sichtbarkeit und Breite wieder her. **Reihenfolge zurücksetzen** behält die gewählte Sichtbarkeit bei. Die Werkseinstellungen blenden alle Spalten in der ursprünglichen Reihenfolge ein. Die Spalte **Pfad** passt sich standardmäßig dem vollständigen Pfad an. Schalte die automatische Pfadbreite aus, wenn du die manuelle Breite bei **Breiten neu anpassen** behalten möchtest. Die übrigen Spalten passen sich ihren Überschriften und sichtbaren Inhalten an.

Beim Ändern der Spalten bleiben Zeilenauswahl, Datei-Häkchen und Duplikatgruppen erhalten. Ausgeblendete Werte stehen für Analyse und Filter weiter zur Verfügung. So findest du über einen Ordnernamen auch dann Dateien in diesem Ordner, wenn **Pfad** ausgeblendet ist.

Bei einer ungültigen Eingabe zeigt die Fußzeile den Grund und der Fokus springt zum betroffenen Feld. Scheitert das Schreiben der Einstellungen, bleibt der Dialog mit allen Eingaben offen. Du kannst **Speichern** erneut versuchen oder mit **Abbrechen** die Vorschau zurücknehmen.

Hauptfenster, Optionen, Über und Tastenkürzel merken sich ihre normale Größe und ihren Maximierungszustand getrennt. Bei Über und Tastenkürzeln gilt die vorgegebene Startgröße bis zur ersten Größenänderung oder Maximierung. Ein minimiertes Fenster öffnet sich wieder im letzten sichtbaren Zustand. Während der Suche und während eines Papierkorbvorgangs ist **Optionen** ausgegraut.

Nach 200 ms Eingabepause filtert DuplicateFinder die Ergebnisliste im Hintergrund. Eine weitere Eingabe verwirft die laufende Suche. Sobald die aktuellen Treffer sichtbar sind, steht **Bereinigen** wieder zur Verfügung. Das Suchfeld findet Datei-Prüfsummen sowohl als Hex-Wert ohne Trennzeichen als auch in der gewählten Darstellung. Teilwerte genügen. Bei Base64 und Base64url zählt die Groß- und Kleinschreibung.

Ein Trichter und ein Rahmen in Akzentfarbe bleiben sichtbar, solange ein Textfilter aktiv ist. Rechts neben **Filter** legst du fest, welche Zeilen DuplicateFinder zeigt. Bei wenig Platz öffnet der Pfeil neben **Treffer** oder **Gruppen** dieselbe Auswahl.

- **Nur Treffer** zeigt nur Dateien, die alle aktiven Filter zugleich erfüllen. Das ist die Voreinstellung beim ersten Start.
- **Ganze Gruppen** zeigt bei einem Treffer auch die übrigen Kopien der bestätigten Duplikatgruppe. Ein kleiner Pfeil vor dem Dateinamen kennzeichnet diese Vergleichskopien. Dieselbe Datei muss zu Suchtext, Signaturstatus und Ergebnisart passen. Einzeldateien bleiben unabhängig voneinander.

Die Wahl gilt auch für **Alle Dateien** und **Diagnose**. Sie bleibt beim Wechsel der Ergebnisart, beim Zurücksetzen der Filter und nach einem Neustart erhalten. Ein neuer Suchlauf ist nicht nötig.

Beispiel mit drei Kopien von `Gruppe.txt` in Archiv, Backup und Downloads. Nur die Kopie in Downloads ist angekreuzt. In der Ansicht für Gruppen mit Häkchen zeigt die Suche nach `Archiv\Gruppe.txt` bei **Nur Treffer** die Archivkopie und meldet ein Häkchen außerhalb der Ansicht. **Ganze Gruppen** zeigt alle drei Kopien mit dem bisherigen Häkchen in Downloads.

**Warum findet `test` auch `asdf.txt`?** DuplicateFinder durchsucht den vollständigen Pfad einschließlich der Ordnernamen. Zwei Kopien namens `test.txt` haben im Beispiel Priorität 1, die dritte Kopie `test2\asdf.txt` hat Priorität 0. Alle drei Dateien sind direkte Treffer für `test`. Vor der dritten Kopie steht das Ordnersymbol in Akzentfarbe, weil der Ordnername passt. Der Pfeil kennzeichnet nur zusätzlich eingeblendete Vergleichskopien.

Halte den Mauszeiger über das farbige Symbol. Im Tooltip siehst du das Feld und die unterstrichene Fundstelle. **F1 → Schnellübersicht** erklärt die Symbole für DuplicateFinder. [Tabelle der Suchfelder und Symbole](../LIESMICH.md#was-durchsucht-der-textfilter)

Im Beispiel gehören 3 von 12 Dateien zu dieser Gruppe. In der Ansicht für unterschiedliche Prioritäten ist keine Datei angekreuzt. In der Ansicht für Gruppen mit Häkchen ist nur `asdf.txt` angekreuzt.

| Duplikatgruppen | Suche | Nur Treffer | Ganze Gruppen |
| --- | --- | --- | --- |
| Unterschiedliche Prioritäten | `test` | Alle drei | Alle drei, keine Pfeile |
| Unterschiedliche Prioritäten | `asdf` | Nur `asdf.txt` | Alle drei, Pfeile an beiden `test.txt` |
| Mit angekreuzten Dateien | `test` | Alle drei | Alle drei, keine Pfeile |
| Mit angekreuzten Dateien | `asdf` | Nur `asdf.txt` | Alle drei, Pfeile an beiden `test.txt` |

Mit `test.txt` findest du in diesem Beispiel gezielt die beiden gleichnamigen Dateien. Bei **Nur Treffer** bleibt das Häkchen an `asdf.txt` außerhalb der Ansicht erhalten. Bei **Ganze Gruppen** erscheint `asdf.txt` mit Pfeil und Häkchen.

Der Ergebnisfilter **Diagnose** erfasst auch Dateien mit dem Katalogstatus `1D` (Katalogsuche unvollständig). Eine abgeschlossene Suche ohne Treffer (`1C`) gilt als reguläres Ergebnis. Meldet Windows oder .NET eine fehlende Datei oder einen fehlenden Pfad, zeigt DuplicateFinder den Grund in der gewählten App-Sprache an. Andere technische Meldungen können in der Sprache des Anbieters erscheinen.

**Filter zurücksetzen** leert die Textsuche und setzt Ergebnisart und Signaturfilter auf „Alle“. Die Häkchen an Dateien und die Größenbegrenzung für den Suchlauf bleiben erhalten. Im Dropdown **Signaturstatus** lassen sich die primäre eingebettete Signatur, Katalogtreffer oder beide Quellen auswerten. Die Katalogspalte zeigt für jeden unterschiedlichen Code ein farbiges Badge. Stehen dort etwa `12` und `17`, finden beide Einzelcodes die Datei. [Sammelfilter, Hexcodes und Farben](../LIESMICH.md#signaturstatus-filtern)

**Über DuplicateFinder** zeigt das DF-Symbol, die laufende Version, den Ablauf der Duplikatsuche und den vollständigen MIT-Lizenztext. Der Repository-Link führt zum gemeinsamen Projekt. [PNG-Vorlage des DF-Symbols](DuplicateFinder.png)

Ein Klick auf einen Gruppenkopf klappt die Gruppe auf oder zu. Der Pfeil zeigt bei einer geschlossenen Gruppe nach unten und bei einer offenen nach oben. Beim seitlichen Scrollen bleibt er in der Mitte des sichtbaren Tabellenbereichs.

In der Mitte des Menüs öffnen oder schließen **Alle aufklappen** und **Alle zuklappen** die Duplikatgruppen im aktuellen Filter, auch außerhalb des sichtbaren Tabellenbereichs. Die Gruppe **Dateien ohne bestätigtes Duplikat** lässt sich einzeln über ihren Gruppenkopf öffnen und schließen. Beim Auf- und Zuklappen bleiben die Dateimarkierungen erhalten. Mit **Ergebnisse → Duplikatgruppen** lassen sich die Einzeldateien vollständig ausblenden. Eine neue Suche beginnt mit geschlossenen Gruppen.

Zwei weitere Ansichten arbeiten direkt auf dem letzten Suchergebnis. Beim Umschalten bleiben Häkchen und Aufklappzustände erhalten.

- **Duplikatgruppen mit unterschiedlichen Prioritäten** zeigt Gruppen mit mindestens zwei verschiedenen Prioritäten. Bei 10, 10, 1 erscheinen zunächst alle drei Kopien. Nach dem Verschieben der 1 verschwindet die Gruppe aus dieser Ansicht. Unter **Duplikatgruppen** sind beide 10er weiterhin verfügbar.
- **Duplikatgruppen mit angekreuzten Dateien** berücksichtigt jede Gruppe mit mindestens einem Häkchen, auch wenn die angekreuzte Kopie selbst nicht zur Suche passt. Mit dem letzten Häkchen verschwindet die Gruppe aus dieser Ansicht. Die Statuszeile nennt die Zahl der ausgeblendeten Häkchen. **In den Papierkorb** berücksichtigt weiterhin alle angekreuzten Dateien, auch Einzeldateien und Treffer außerhalb der Ansicht.

In der Gruppe stehen die Kopien nach absteigender Aufbewahrungspriorität. Tabelle und Dateidetails zeigen das **Änderungsdatum** in UTC bis auf die Sekunde, etwa `17:42:00 UTC`. Ist genau eine Zeile ausgewählt, zeigt **Ausgewählte Datei · vollständige Details / Kopieren** ihren vollständigen Pfad. Erst beim Aufklappen prüft DuplicateFinder im Hintergrund, ob eine einzeln gefundene Datei mit bekannter Datei-ID weitere Hardlinks hat. Eine erfolgreiche Prüfung gilt für den ganzen Suchlauf. Scheitert der Lesezugriff vorübergehend, versucht es DuplicateFinder beim nächsten Aufklappen erneut. Im aufgeklappten Textfeld lassen sich beispielsweise eine Prüfsumme oder ein Katalogpfad markieren und mit **Strg+C** kopieren.

Mit **↑** und **↓** bewegt sich der Fokus der Reihe nach durch die Gruppenköpfe und die Dateizeilen aufgeklappter Gruppen. **↑** führt von der ersten Zeile zum eigenen Gruppenkopf, **↓** von der letzten zum nächsten Gruppenkopf. Die **Leertaste** klappt die fokussierte Gruppe auf oder zu.

In der Tabelle erweitert **Umschalt+Pfeil auf/ab** die Zeilenauswahl. **Strg+A** wählt alle Dateien der gefilterten Ansicht aus, auch in zugeklappten Gruppen. **Strg+C** kopiert die ausgewählten Zeilen mit Spaltenüberschriften. Die Häkchen für den Papierkorb bleiben bei diesen Tastenkürzeln und bei der Zeilenauswahl per **Strg+Klick** oder **Umschalt+Klick** erhalten.

Ein einfacher Klick auf eine Dateizeile oder ihr Kästchen schaltet das Häkchen für den Papierkorb um. Mit der Tastatur geht das über die **Leertaste** in der aktuellen Zeile. Verschwindet dadurch die Gruppe aus der Ansicht **Duplikatgruppen mit angekreuzten Dateien**, springt der Fokus zum nächsten Gruppenkopf. Am Ende der Liste geht er zum vorherigen Gruppenkopf, bei leerer Ansicht zurück zu **Ergebnisse**.

**Alle Häkchen setzen** und **Alle Häkchen entfernen** unter **Ergebnistabelle** gelten für alle Dateien der aktuellen Sitzung. Dazu gehören auch ausgefilterte Dateien und Dateien in zugeklappten Gruppen. **Alle Häkchen setzen** markiert sogar Einzeldateien und alle Kopien mit höchster Priorität. Erst **In den Papierkorb…** und die anschließende Bestätigung verschieben die markierten Dateien.

Bleibt die ausgewählte Zeile im Filter sichtbar, bleiben ihre Dateidetails geöffnet. Während eines Such- oder Papierkorbvorgangs lassen sich vorhandene Ergebnisse weiterhin ansehen, scrollen und kopieren. Die Häkchen können erst nach Abschluss wieder geändert werden.

**Rechtsklick**, **Umschalt+F10** oder die **Menütaste** öffnet das Kontextmenü einer Dateizeile. Ist genau eine Zeile ausgewählt, öffnet **Eigenschaften** den Windows-Eigenschaftendialog. **Im Explorer anzeigen** öffnet den übergeordneten Ordner und markiert die Datei. Ein Rechtsklick innerhalb einer Mehrfachauswahl erhält diese Auswahl. Ein Rechtsklick auf eine andere Datei wählt sie allein aus. Die Häkchen für den Papierkorb bleiben dabei erhalten.

**Öffnen** verwendet die Windows-Standardaktion für die ausgewählte Datei. Bei einer ausführbaren Datei kann das Programm starten. **Öffnen mit…** zeigt die App-Auswahl von Windows. Beide Befehle erfordern genau eine ausgewählte Zeile.

**Dateipfad kopieren** schreibt jeden vollständigen Pfad in eine eigene Zeile der Zwischenablage. **Ordnerpfad kopieren** listet jeden identischen Ordnerpfad einmal auf. Das funktioniert auch bei getrennten Laufwerken. Öffnen und Kopieren beziehen sich auf die ausgewählten Zeilen. Die Häkchen für den Papierkorb bleiben unverändert.

Unter **Optionen → Einstellungen → Kontextmenü von DuplicateFinder → Zeilenabstand** stehen **Standard**, **Groß** und **Sehr groß** zur Wahl. Die zusätzliche Höhe gehört zur anklickbaren Fläche. Die Schriftgröße bleibt gleich. Jede App speichert die Einstellung separat.

**In FileScope analysieren** öffnet ein neues FileScope-Fenster und analysiert die Dateien der ausgewählten Tabellenzeilen mit den dort gespeicherten Analyseoptionen. Mit **Strg+Klick** lassen sich auch einzelne Zeilen aus verschiedenen Gruppen gemeinsam übergeben. Liegt `FileScope.App.exe` in einem anderen Ordner als DuplicateFinder, fragt DuplicateFinder beim ersten Aufruf nach der Programmdatei und merkt sich den Pfad. Unter **Optionen → Analyse → FileScope-Aufruf im Kontextmenü → FileScope-Pfad setzen…** lässt sich die Programmdatei jederzeit auswählen. Der vollständige Pfad steht unter dem Knopf. **Speichern** übernimmt die Auswahl. Beide Programme müssen die Übergabe unterstützen. [Analyseoptionen von FileScope](FILESCOPE.de.md#bedienung)

**Aus dieser Sitzung entfernen** nimmt die ausgewählten Zeilen aus dem aktuellen Vergleich. Mit **Strg+Klick** kannst du Dateien aus mehreren Gruppen auswählen. Öffne das Kontextmenü einer ausgewählten Zeile mit Rechtsklick oder **Umschalt+F10**, wähle den Befehl und drücke **Eingabe**. Eine nur angekreuzte Datei außerhalb der Auswahl bleibt im Vergleich. Die Dateien auf dem Datenträger bleiben unverändert.

DuplicateFinder aktualisiert Filter, Zähler und Bereinigungsvorschläge. Eine ausgeschlossene Datei zählt auch bei der Wahl der aufzubewahrenden Kopie nicht mehr mit. Bleibt in einer Gruppe nur eine Datei übrig, erscheint sie unter **Dateien ohne bestätigtes Duplikat**. Die Statusleiste zeigt die Zahl der entfernten Pfade. Beim Zurücksetzen der Filter bleiben die Ausschlüsse erhalten. Die Prüfkandidaten-Übersicht zeigt weiterhin den ursprünglichen Suchlauf.

Die Ausschlüsse gelten nur für diesen Vergleich. Starte mit **F5** einen neuen Suchlauf, um die Pfade wieder einzubeziehen. Brichst du ihn ab, bleiben die bisherigen Ergebnisse und Ausschlüsse erhalten.

**In den Papierkorb** zeigt wie der gleichnamige Knopf alle angekreuzten Dateien zur Bestätigung an, auch wenn ein Filter einige davon ausblendet. Während eines Such- oder Papierkorbvorgangs sind die Menübefehle gesperrt.

### Wenn das Fenster nicht mehr reagiert

Die Anleitung für beide Programme beschreibt, wie sich der Zustand von DuplicateFinder vor dem Beenden sichern lässt. [Speicherabbild im Task-Manager erstellen](../LIESMICH.md#wenn-das-fenster-nicht-mehr-reagiert)

## Wie die Duplikatsuche arbeitet

1. **Dateien erfassen.** DuplicateFinder listet die Suchordner in ihrer Prioritätsreihenfolge auf. Größe und Änderungszeit stammen aus dem Verzeichnis. Liefert das Dateisystem auch Datei-IDs, kann die App mehrere Hardlinks schon beim Auflisten zusammenfassen. Gewöhnliche Dateien mit einmaliger Größe oder außerhalb der gewählten Grenzen werden beim Suchlauf nicht einzeln geöffnet.
2. **Nach Größe vorsortieren.** Bei mehrfach vorkommender Größe prüft DuplicateFinder Größe, Datei-ID und Linkanzahl der Kandidaten erneut. Die Prüfsummenfelder einer Datei mit einmaliger Größe bleiben leer. Während jeder Prüfsummenberechnung bleibt eine zweite, separat bestätigte Datei mit exakt derselben Bytezahl geöffnet. Bei mehreren Kandidaten wechselt diese Rolle zur jeweils nächsten Datei. Ist vor dem ersten Lesen nur ein Kandidat übrig, entfällt die Inhaltsprüfung. SHA-256 und alle zusätzlich gewählten Prüfsummen entstehen in einem gemeinsamen Lesedurchlauf.
3. **Identität bestätigen.** Unterschiedliche SHA-256-Werte schließen ein Duplikat bereits aus. Deshalb kann auch eine Datei ohne bestätigtes Duplikat einen berechneten Hashwert haben. Bei gleicher Größe und gleichem SHA-256 vergleicht DuplicateFinder den Hauptdatenstrom Byte für Byte. Erst übereinstimmende Inhalte bilden eine Duplikatgruppe. Fällt eine Vergleichsdatei aus, erhält ihre Zeile eine Diagnose. Die übrigen lesbaren Dateien werden weiter miteinander verglichen.
4. **Duplikate untersuchen.** Innerhalb jeder bestätigten Gruppe prüft die App die NTFS-Zusatzdatenströme und je nach Auswahl eingebettete Signaturen und Katalogzuordnungen. Auch der Index loser Kataloge entsteht erst für die erste Gruppe. Eine einzeln vorkommende `.cat`-Datei kann dabei als Katalog für andere Dateien dienen. Bei Einzeldateien lautet der Signaturstatus „0 | Nicht geprüft“.

## Unterordner nach der Suche gewichten

Nach einer Suche mit den Ordnern aus den **Optionen** öffnet **Prioritäten…** über **Bereinigen…** den aufklappbaren Ordnerbaum. Er entsteht aus den Pfaden der aktuellen Sitzung und umfasst auch ausgefilterte Zeilen. Der Datenträger wird dafür nicht erneut durchsucht. Jeder Suchordner bildet einen eigenen Zweig. Die Anzahl neben einem Ordner zählt alle Dateien in Duplikatgruppen in seinem Teilbaum. Ohne das Häkchen **Nur Ordner mit Duplikaten anzeigen** erscheinen auch Zweige mit Einzeldateien. Leere Ordner und aus der Sitzung entfernte Dateien fehlen. Bei einem Start aus dem Explorer bleiben die Startobjekte gleichrangig.

Einen Unterordner auswählen oder auf seine Priorität doppelklicken. Eine ganze Zahl setzt einen eigenen Wert, der fett in der Akzentfarbe erscheint. **Vererbung wiederherstellen** oder ein leeres Feld übernimmt wieder den Wert des nächsten übergeordneten Ordners. Null zählt als eigener Wert. Ändert sich in den Optionen nur die Priorität eines Suchordners, bleibt der aktuelle Vergleich erhalten.

| Ordner unter Fotos | Herkunft | Bisher | Nach Änderung von Fotos auf 8 |
| --- | --- | ---: | ---: |
| Fotos | Optionen | 5 | 8 |
| Familie | Geerbt von Fotos | 5 | 8 |
| Familie\Urlaub | Eigener Wert | 10 | 10 |
| Familie\Urlaub\Italien | Geerbt von Urlaub | 10 | 10 |
| Importe | Eigener Wert, anfangs identisch mit Fotos | 5 | 5 |

Die Vorschau verwendet die gewählte Bereinigungsregel für **alle** verbleibenden Ergebnisse. Sie vergleicht die Zahl der vorgeschlagenen Dateien und Gruppen sowie die Summe der Dateigrößen. Beim Verschieben in den Papierkorb wird dieser Platz noch nicht frei. **Übernehmen** aktualisiert Tabelle, Prioritätsfilter und Bereinigungsplan. Dateien und Häkchen bleiben unverändert. **Abbrechen** verwirft den Entwurf.

- **Speichern unter…** schreibt sofort ein separates JSON-Profil. **Laden…** ersetzt den Entwurf. Der zuletzt verwendete Dateipfad steht bei den Profilknöpfen. **Speicherort öffnen** markiert die Datei im Explorer.
- **Ordnerprioritäten für zukünftige Suchläufe speichern** sichert beim Übernehmen die eigenen Werte in `%LOCALAPPDATA%\DuplicateFinder\folder-priorities.json`. Ohne Häkchen gelten Änderungen bis zur nächsten erfolgreichen Suche. Beim Abschalten bleibt das bisherige automatische Profil zum manuellen Laden erhalten.
- Profile enthalten genaue Unterordnerpfade und Prioritäten. Suchordner und geerbte Werte bleiben getrennt. Einträge ohne passenden Ordner bleiben inaktiv, bis der Pfad wieder vorkommt. Bei wechselnden Festplatten mit gleichen Laufwerksbuchstaben die Vorschau prüfen.

## Bereinigung

Unter **Suche und Bereinigung** fasst der abgerundete Rahmen **Gleichheit beim Bereinigen** die beiden Vergleichsregeln sowie **Prioritäten…** und **Bereinigen…** zusammen. **In den Papierkorb…** steht rechts daneben und übernimmt unabhängig von der Regel die angekreuzten Dateien.

Die Regel lässt sich auch nach der Suche wechseln. DuplicateFinder merkt sich die Auswahl. Die Gruppennummern, Varianten und Prüfergebnisse in der Tabelle bleiben unverändert.

| Regel | Welche Kopien vergleicht DuplicateFinder für den Vorschlag? |
| --- | --- |
| **Alle Datenströme** (Standard) | Hauptinhalt und alle benannten Zusatzdatenströme müssen in Namen und Inhalt vollständig übereinstimmen. Bei unvollständiger Prüfung wird die Datei übersprungen. |
| **Nur Hauptdatenstrom** | Es genügt die byteweise bestätigte Übereinstimmung des Hauptinhalts. **Die ganze Datei gelangt in den Papierkorb**, auch bei fehlenden, abweichenden oder unlesbaren Zusatzdatenströmen. |

**F1 → Schnellübersicht → Bereinigen** erklärt den Unterschied am Beispiel einer PDF-Datei mit Herkunftshinweis. Beim Klick auf **Bereinigen** zeigt der Dialog die gewählte Regel und für beide Bereiche die Zahl der vorgeschlagenen Dateien und betroffenen Gruppen.

| Wahl im Dialog | Welche Dateien kommen in Betracht? |
| --- | --- |
| **Nur angezeigte Dateien** | Alle Zeilen der gefilterten Ansicht, auch die zusätzlich eingeblendeten Vergleichskopien und Zeilen außerhalb des Bildschirms oder in zugeklappten Gruppen. Der Dialog nennt die Zahl der Vergleichskopien. |
| **Alle gescannten Dateien** | Alle Dateien dieses Suchlaufs, einschließlich der vom Tabellenfilter ausgeblendeten Zeilen. |

Für beide Optionen gelten dieselben Aufbewahrungsregeln. DuplicateFinder bestimmt die höchste Priorität jeweils unter allen Kopien, die nach der gewählten Regel gleich sind. Alle Kopien mit dieser Priorität bleiben erhalten, auch bei Gleichstand oder wenn der Filter sie ausblendet. Bereinigen beginnt bei der niedrigsten Priorität und erfordert keine angekreuzten Zeilen.

Beispielsweise enthält eine Gruppe vier identische Dateien. Zwei liegen im Archiv (Priorität 30), eine in „Backup“ (20) und eine in „Downloads“ (10). Bei einem Pfadfilter auf „Downloads“ umfasst **Nur angezeigte Dateien** die eine Download-Kopie. **Alle gescannten Dateien** umfasst die Kopien in „Downloads“ und „Backup“. Beide Archivkopien bleiben in beiden Fällen erhalten.

**In den Papierkorb** wird aktiv, sobald mindestens eine Datei angekreuzt ist. Der Bestätigungsdialog führt alle ausgewählten Pfade auf. Damit lassen sich auch Einzeldateien und Dateien höchster Priorität manuell entfernen. Bei einer Einzeldatei vergleicht DuplicateFinder die Datei-ID, Größe und Änderungsdaten aus dem Verzeichnis mit der aktuell ausgewählten Datei. Fehlt die Datei-ID im Verzeichnis eines Anbieters, bleibt eine nur aufgelistete Einzeldatei bei dieser Aktion erhalten. Umfasst die Auswahl sämtliche bekannten Kopien einer Datenstromvariante, weist der Dialog darauf hin. Bis zum nächsten Suchlauf zählen fehlende oder nachweislich ersetzte Dateien und unbestätigt in den Papierkorb verschobene Dateien bei dieser Warnung nicht als verbleibende Kopien. Das gilt auch für ausgeblendete Zeilen und fehlende Referenzkopien.

Beide Aktionen verschieben ausschließlich in den Windows-Papierkorb. Eine abgewiesene Vorprüfung erscheint mit dem Grund im Ergebnisbericht. Fehlt nach der Übergabe an Windows eine Bestätigung, erscheint die Datei mit **Ausgang unklar**. Nach einer Verschiebung aktualisiert DuplicateFinder die betroffenen Zeilen und Gruppen. Verbleibt in einer Duplikatgruppe eine einzelne Datei, erscheint sie bei den Einzeldateien. Die übrigen Gruppen behalten ihren Aufklappzustand und ihre Auswahl. Der Fehlergrund steht auch in den Dateidetails. Lässt sich die vorgesehene Referenz beim Bereinigen nicht mehr mit ihrer geprüften Datei-ID und ihren Änderungsdaten öffnen, versucht DuplicateFinder eine weitere nach derselben Regel gleichwertige Kopie mit gleich hoher Priorität. Vor dem Verschieben prüft er die Identität beider Dateien und vergleicht deren Hauptinhalt erneut Byte für Byte. Bei **Alle Datenströme** prüft er außerdem die Liste und die Inhalte aller benannten Datenströme. Scheitert der Vergleich oder ist keine geschützte Kopie erreichbar, bleibt der Kandidat am bisherigen Ort. Hardlinks auf dieselbe Datei zählen nur einmal und bleiben von der automatischen Bereinigung ausgenommen. Verzeichnisverknüpfungen werden bei der Suche übersprungen.

Bei einer von Windows gemeldeten Dateisperre gibt es keine eigene Wartefrist und keine automatische Wiederholung der Papierkorbübergabe. Eine für die Bereinigung gesperrte oder nicht mehr überprüfbare Datei wird mit ihrem Pfad gemeldet. Andere Dateien im Stapel können weiterverarbeitet werden. Jede bestätigte Verschiebung gilt für genau eine Datei. Windows muss dafür den zugehörigen Papierkorbeintrag zurückgeben. Kann der Speicherort keinen Papierkorb bereitstellen, fordert die App keine endgültige Löschung an. **F1 → Schnellübersicht → Dateien verschieben** erklärt das Verhalten auch direkt in der Anwendung. [Windows-Papierkorboperation](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-itransfersource-recycleitem) · [Dateisperren und Volumegrenzen](../LIESMICH.md#dateisperren-und-volumegrenzen)

## NTFS-Zusatzdatenströme und Authenticode

Bei aktivierter Online-Sperrprüfung ergänzt die Statusleiste während der eingebetteten Signaturprüfung und der Katalogprüfung den Hinweis **mit Online-Sperrprüfung**. Die Datei-Anzahl und der Fortschritt bleiben sichtbar. Windows kann die Anfrage auch aus dem Cache beantworten. Beim Aufbau des lokalen Katalogindexes zeigt DuplicateFinder den normalen Indizierungsstatus.

Im aufgeklappten Detailfeld zeigt eine einzelne ausgewählte Datei auch die gespeicherten Herkunftsangaben. Das funktioniert ebenso bei Einzeldateien. Dieser Lesezugriff erfolgt erst bei der Auswahl und ist unabhängig vom byteweisen Duplikatvergleich. [Reihenfolge und Bedeutung der Herkunftsfelder](../LIESMICH.md#dateiherkunft-aus-zoneidentifier)

Ein benannter NTFS-Datenstrom kann Metadaten wie die Herkunftszone (`Zone.Identifier`) oder eigene Nutzdaten enthalten. Innerhalb einer Gruppe mit identischem Hauptdatenstrom werden deshalb auch die Namen und die vollständigen Inhalte der Zusatzdatenströme verglichen. Ein nur einseitig vorhandener Strom zählt als Unterschied. [Microsoft Learn zu NTFS-Datenströmen](https://learn.microsoft.com/en-us/windows/win32/fileio/file-streams)

Die Gruppennummer bestätigt die byteweise Übereinstimmung der Hauptdatenströme. Die Spalte **Variante** nummeriert die unterscheidbaren Datenstromvarianten über den gesamten Suchlauf fortlaufend ab 1. Dateiname, Endung und Ordnerpriorität gehen in den Vergleich nicht ein. Die 0 bedeutet, dass der Datei keine Variante zugeordnet wurde, etwa bei Einzeldateien oder unvollständiger Prüfung. Zwei Nullen belegen daher keine Übereinstimmung. Unterscheiden sich Namen oder Längen der Zusatzdatenströme, stehen bereits verschiedene Varianten fest. Bei gleichen Namen und Längen vergleicht DuplicateFinder auch deren Inhalte Byte für Byte.

Nach einem unterbrochenen Papierkorbvorgang zeigt DuplicateFinder beim nächsten Start die bestätigten Verschiebungen, Dateien mit unklarem Ausgang sowie übersprungene und noch unbearbeitete Dateien an. Bei **Ausgang unklar** bitte den ursprünglichen Ordner und den Windows-Papierkorb prüfen. Mehrere offene Aufträge erscheinen gemeinsam in einer Ablage mit Startzeit, Dateianzahl und erstem Quellpfad. Ein einzelner Bericht öffnet sich direkt. Jeder Bericht lässt sich auf später verschieben oder einzeln quittieren. Weitere Verschiebungen erfordern einen neuen Auftrag. [Gemeinsames Vorgangsjournal](../LIESMICH.md#vorgangsjournal)

Die Tabelle unterscheidet „Alle Datenströme identisch“, „Hauptdatenstrom identisch · Zusatzdatenströme unterschiedlich“ und „Hauptdatenstrom identisch · Zusatzdatenströme unvollständig geprüft“. Diese Angaben beziehen sich immer auf den Suchlauf.

A, B und C haben die Prioritäten 10, 5 und 1 und denselben Hauptinhalt. A und B stimmen auch in allen Zusatzdaten überein. C hat einen abweichenden Zusatzstrom. **Alle Datenströme** schlägt nur B vor. **Nur Hauptdatenstrom** schlägt B und C vor.

Die Signaturprüfung übernimmt die eingebetteten Signaturen, Statuswerte und Sperrprüfungsmodi von FileScope. Die zusätzliche Katalogsuche erfasst lose `.cat`-Dateien in den Suchordnern und fragt die registrierten Windows-Kataloge über den Mitgliedshash ab. Für die registrierten Kataloge werden die SHA-1- und SHA-256-Kontexte verwendet. Bei losen Katalogen werden auch SHA-384 und SHA-512 berücksichtigt. Kataloge werden direkt geprüft. Eine Installation ist dafür überflüssig. [Microsoft Learn zur automatischen und expliziten Katalogprüfung](https://learn.microsoft.com/en-us/windows/win32/seccrypto/using-signtool-to-verify-a-file-signature)

Ein Katalogtreffer gilt als vertrauenswürdig, wenn der Mitgliedshash der Datei zum signierten Eintrag passt und Windows die Vertrauensprüfung des Katalogs erfolgreich abschließt. Die Ergebnisansicht zeigt die Quelle (eingebettet oder Katalog) und bei einem Katalogtreffer den Katalogpfad. Liefert eine abgeschlossene Suche keinen Treffer, erscheint „Kein passender Katalog gefunden“. Die Entscheidung über Duplikate beruht auf dem Binärvergleich. [So prüft Windows Zertifikate](../LIESMICH.md#was-die-zertifikatsprüfung-aussagt)

## Architektur

[Gemeinsame Bibliotheken und Projektverweise](../LIESMICH.md#architektur)

`FileScope.Core` liefert die Prüfsummenstrategien, den Ordnerscanner und die Windows-Signaturprüfung. `DuplicateFinder.Core` bildet die Duplikatgruppen, wendet die Aufbewahrungspriorität nach der gewählten Regel an und prüft die Dateien vor dem Verschieben erneut. `DuplicateFinder.App` enthält die WPF-Ansichten. Neben der Ordnerliste liegen die allgemeinen Einstellungen in `%LOCALAPPDATA%\DuplicateFinder\settings.json`. `FileScope.Presentation` stellt beiden Anwendungen Signaturfilter, Codes, Katalogtexte und die Hashformatierung bereit. `FileScope.UI` liefert Fluent-Stile, Farbpaletten, Statusfelder, das Dateikontextmenü und die Dialoge für Programminformationen und Tastenkürzel. Beide Apps kompilieren denselben Windows-Shell-Dienst für Dateieigenschaften und Explorer-Auswahl. [Native Methoden des Dateikontextmenüs](../LIESMICH.md#dateikontextmenü-und-explorer)

| Native Schnittstelle | Aufgabe |
| --- | --- |
| `CreateFileW` | Öffnet Verzeichnisse zum Auflisten sowie Dateien für die Attributabfrage bei übereinstimmender Größe. Bei zwei nur in der Groß- und Kleinschreibung unterschiedlichen Verzeichnispfaden prüft DuplicateFinder die Verzeichnis-ID. Nur bei übereinstimmender Volume- und Verzeichnis-ID kann DuplicateFinder den zweiten Besuch überspringen. |
| `GetFileInformationByHandleEx` | Liefert Datei-ID, Volume, Linkanzahl, Änderungskennung und die Liste benannter Datenströme. Bei älteren Providern dient der Dateiindex aus `GetFileInformationByHandle` als Alternative. Ohne verlässliche Identität erscheint eine Diagnose. |
| `CryptCATEnumerateMember` und `CryptCATAdminCalcHashFromFileHandle2` | Lesen Mitgliedseinträge loser Kataloge und berechnen den zum Dateiformat gehörenden Mitgliedshash. Windows kann dafür weitere Dateidaten lesen. |
| `CryptCATAdminEnumCatalogFromHash` und `WinVerifyTrust` | Finden registrierte Kataloge und prüfen den konkreten Mitgliedseintrag samt Katalogsignatur. Die Detailansicht unterscheidet eingebettete Signaturen, registrierte und lose Kataloge sowie eine unvollständige Suche. |
| `ITransferSource.RecycleItem` | Übergibt die geprüfte Datei an den bekannten Papierkorbordner der Windows-Shell. Erst ein zurückgeliefertes Papierkorbelement bestätigt das Verschieben. Schlägt der Vorgang fehl, erscheint der Grund im Bericht. |

Zur nativen Papierkorbfunktion beschreibt Microsoft auch den zurückgegebenen Verweis auf die verschobene Datei. [Microsoft Learn zu RecycleItem](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-itransfersource-recycleitem)

## Testabdeckung

[Tests ausführen](../LIESMICH.md#überprüfung)

Die [Tests der Ordnerprioritäten](../tests/DuplicateFinder.Tests/FolderPriorityTests.cs) prüfen Gleichstände bei unterschiedlichen Datenstromvarianten, eine im letzten Moment ausgetauschte Referenzkopie und den Schutz der Einstellungen beim Profilexport. Die [Tests des Assistenten](../tests/DuplicateFinder.Ui.Tests/FolderPriorityTests.cs) prüfen die angezeigten Ordnersymbole in beiden Designs, die Vorschau, Suchabbrüche, Explorer-Auswahlen, das erneute Anschließen eines Laufwerks und einen Baum mit 128 Ebenen. Die beiden großen Vergleiche umfassen 5.000 Paare sowie eine einzelne Gruppe mit 4.096 bereinigbaren Kopien, zwei geschützten Kopien und einem Hardlink.

Die [Fenstertests](../tests/DuplicateFinder.Ui.Tests/JobCloseTests.cs) prüfen einzelne und wiederholte Schließwünsche während der Suche, beim Aufbau der Prüfkandidaten-Übersicht, bei der Hashberechnung, beim Bytevergleich, während einer verzögerten Signaturprüfung sowie bei der automatischen Bereinigung und der manuellen Papierkorbaktion. Nach dem Abbruch schließt sich das Fenster automatisch. Eigene Tests prüfen, dass **Esc** das Fenster offen lässt, einen anstehenden Bereinigungsbericht anzeigt und einen weiteren Scan erlaubt. Die Prozesstests unterbrechen beide Bereinigungswege direkt vor oder nach dem zweiten Transfer. Beide Kopien mit derselben höchsten Priorität müssen erhalten bleiben. Die Tests verschieben echte Dateien in ein temporäres Verzeichnis, das den Windows-Papierkorb ersetzt. Die Papierkorbfunktion der Windows-Shell bleibt ungeprüft.

| Testprojekt | Was die Tests prüfen |
| --- | --- |
| `DuplicateFinder.Tests` | Ältere Spalteneinstellungen und gleichzeitige Änderungen aus mehreren Fenstern, beide Bereinigungsregeln, ausgetauschte Referenzkopien, gemischte Explorer-Auswahlen in beiden Reihenfolgen, die Dateierkennung vor einer manuellen Papierkorbaktion, Einstellungen nach einem Neustart, leere NTFS-Dateien mit unterschiedlichen Herkunftsdaten, verschachtelte Ordnerprioritäten, beschädigte und gesperrte Wiederherstellungsdateien, gezielte Explorer-Suchläufe, die Online-Sperrprüfung, den Fortschritt bei Bytevergleichen und Abbrüchen in Haupt- und Zusatzdatenströmen, die Kandidatenzahl über verschiedene Dateigrößen, Prüfsummenaufrufe bei bytegenau gleicher Größe, Änderungen vor dem Lesen, die Verzeichnisauflistung ohne Einzeldateizugriffe, gesperrte Größenkandidaten, die sichere manuelle Auswahl von Einzeldateien, beschädigte Hash-Auswahlen, Migration und Speicherung der Suchordner, den Erhalt der priorisierten Kopien bei hartem Prozessabbruch, die Journalpflicht vor dem Papierkorbaufruf, unbestätigte Übergaben, Größenvorauswahl beim Auflisten, überlappende Suchordner, Suchläufe mit ausschließlich einmaligen Dateigrößen, Fortschritt der Dateisuche, Hash-Vorauswahl, ausgefallene Vergleichsdateien, Bereinigung bestätigter Kopien bei unlesbaren NTFS-Zusatzdatenströmen, Katalogzuordnung, Dateisperren und Abbruch bei der letzten Prüfung vor der Übergabe an den Papierkorb. Die Windows-Tests tauschen eine Datei am ausgewählten Pfad aus und prüfen, dass die höher priorisierte Kopie auch dann geschützt bleibt, wenn ein zweiter Auftrag sie gleichzeitig verschieben will. |
| `DuplicateFinder.Ui.Tests` | Entfernen aus der Sitzung per Maus und Tastatur, überlappende Pfade, Bereinigung nach Ausschluss einer bevorzugten Kopie, Spaltenvorschau, Breitenanpassung, Abbrechen, Speichern, Neustart, Verschieben per Überschrift, Werkseinstellungen und Markieren nach dem Verschieben, die Menüüberschriften und Bedienelemente der Bereinigung in allen drei Sprachen, beide Gruppenfilter, die Tastaturnavigation beim Entfernen des letzten Häkchens, die Bereinigungsregel samt Vorschau, die F1-Schnellübersicht, das Entprellen und Abbrechen laufender Tabellenfilter, die Warnung vor der letzten bekannten Kopie, die gezielte Aktualisierung der Ergebnistabelle nach Papierkorbaktionen, den Hintergrundaufbau der Prüfkandidaten-Übersicht, den Abbruch während der Vorbereitung, das Schließen bei gesperrter Einstellungsdatei, die Hardlink-Prüfung beim Aufklappen der Dateidetails einschließlich des erneuten Versuchs nach einem Lesefehler, den Hinweis auf beschädigte Wiederherstellungsdateien, die Explorer-Optionen, das Wiederholen einer Auswahl, die Wiederherstellung der minimierten Prüfkandidaten-Übersicht bei mehrfachem Klicken, Schließen und Scanende, die Übersicht während und nach dem Scan, das gespeicherte Schließverhalten, die Statuscodes im Debug-Build in drei Sprachen, den Fortschritt der Prüfsummen-, Signatur- und Katalogphasen, einen Abbruch zwischen Scanende und Tabellenaktualisierung, das Bearbeiten der Suchordner aus mehreren Fenstern, den Wechsel von Explorer-Startobjekten zu gespeicherten Suchordnern bei gleichzeitigen Änderungen und Lesefehlern, das Öffnen und Quittieren von Wiederanlaufberichten bei mehreren Instanzen, das Scrollen durch teilweise aufgeklappte Gruppen, die gezeichnete Pfeilrichtung beim Aufklappen von unten nach oben, die Pfeilposition bei breiten Spalten, die Ausrichtung der Dateizeilen nach Papierkorbaktionen und erneutem Scan bei aktivem Duplikatfilter, die Anordnung der Aktionen im einklappbaren Menü, das Auf- und Zuklappen gefilterter Duplikatgruppen auch außerhalb des Bildschirms, die Leertaste in Gruppenkopf und Dateizelle, Dateipfade in wiederverwendeten Tabellenzeilen, den Bericht nach teilweise ausgeführter Bereinigung, das Setzen und Entfernen aller Häkchen bei aktiver Filterung, Markierungen und manuelle Auswahl von Einzeldateien, gefilterte Bereinigungspläne, Erhalt der Tabellenansicht bei Abbruch und Papierkorbfehlern, bedarfsgerechte Hashdarstellung, Dateidetails bei Format- und Sprachwechsel, Katalog-Badges und Diagnosefilter, Commands, Darstellungsoptionen, erneutes Speichern oder Abbrechen nach einem Schreibfehler, Fensterzustand, Designertexte, geteilte Dialoge, Tastaturauswahl und Kopieren sowie das Dateikontextmenü mit Papierkorbbestätigung und lange Pfadlisten im Berichtsdialog. |
