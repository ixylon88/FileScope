# FileScope

**English** · [Deutsch](FILESCOPE.de.md) · [Project overview](../README.md) · [DuplicateFinder](DUPLICATEFINDER.md)

FileScope brings checksums, digital signatures and technical file properties together in one Windows app.

## At a glance

- **Analyze files or folders.** Drop them onto the window or select them in a dialog. FileScope includes subfolders. An optional regular expression limits the analysis to matching filenames or extensions.
- **Calculate checksums.** Select any combination of MD5, SHA-1, SHA-256, SHA-384 and SHA-512 and calculate them in one pass.
- **Verify digital signatures.** Check embedded Authenticode signatures, including multiple signatures per file, and optionally check catalog signatures. Enable <u>online certificate revocation checks</u> if needed. Inspect signers, certificates and timestamps.
- **Identify executables.** Read version and vendor information, processor architecture and .NET platform. FileScope also recognizes legacy NE/Win16 EXE and DLL files.
- **Review results.** Search across fields, filter by analysis and signature status, sort rows and copy details.
- **Export results.** Choose the fields for a CSV or JSON export. FileScope uses existing results without analyzing the files again.
- **Customize the view.** Configure columns and the hash format. Choose English, German or Simplified Chinese.
- **Run on Windows x64 or Windows on ARM64.** The latter has been tested in Parallels.

Analysis opens source files for reading only and never runs the programs it examines. Only an explicit move from the context menu changes a file's path.

## Getting started

Set `FileScope.App` as the startup project in Visual Studio. Alternatively, run these commands from the repository root to launch FileScope and run its tests.

```powershell
.\Build.ps1 -Application FileScope -Run -Runtime win-x64
.\Verify.ps1 -Application FileScope
```

For ARM64, start the app with `-Runtime win-arm64`. Without `-Runtime`, Verify uses the SDK host architecture. [Build, test and publish tasks](../README.md#vs-code-workspace-tasks)

Drop a file onto the window to start. To compare results across several folders, leave **Clear & open** unchecked and choose **Add folder...** for each folder. To start a new list with the next folder, check **Clear & open** before choosing it.

## One read pass for all checksums

**FileScope minimizes full reads of each file.** It makes **one complete pass** to calculate the selected checksums, regardless of the number of algorithms. On Windows, the sharing mode prevents concurrent writes and deletion during analysis.

- **One shared pass.** MD5, SHA-1, SHA-256, SHA-384 and SHA-512 all use the same blocks of data. Even with all five enabled, hashing requires only one full read.
- **One file handle.** FileScope opens each file once for analysis. It keeps the stream open for hashing, PE/NE header parsing, Windows version queries and Windows signature verification. Version queries fall back to a path only when the handle-based API is unavailable.
- **Block processing.** All hash algorithms share a 128 KiB buffer, keeping memory usage largely independent of file size.
- **Targeted extra reads.** Optional PE/NE analysis rereads the required header regions. `GetFileVersionInfoByHandle` receives the same open handle. Windows may read additional resources and MUI language files, even when it reuses the handle.
- **Native signature verification.** For Authenticode, `WinVerifyTrust` receives the open file handle. Windows may perform additional reads for cryptographic verification, potentially reading the entire file.

**The single-pass guarantee applies to FileScope's checksum calculation.** Optional metadata and signature checks can cause additional reads. Windows may read a file more than once internally. FileScope can also read the same content multiple times if you add several hard links to it.

Sharing the read pass is particularly useful when hashing large files or large collections.

## Using FileScope

| Feature | How it works |
| --- | --- |
| Collapse or expand the menu | Click the Menu header to hide the command bar and give the results more space. Options remains available at the top right. Drag and drop and window shortcuts still work. Your analysis choices and intake filter stay in place. |
| Drop files or folders | Drag any number of files and folders onto any part of the window. One prompt covers all folders and their subfolders. Choosing No discards the entire drop. You can also use Add files (Ctrl+O) or Add folder. |
| Add folder... | Next to Add files at the top left. Select a folder to analyze matching files in it and all its subfolders. By default, FileScope skips paths already in the list. |
| Clear & open | The checkbox to the right of **Add folder...** starts unchecked. FileScope remembers your choice across restarts. Checking it restores the folder button's original behavior. After a successful scan, FileScope replaces the list and checks previously loaded paths again. An empty folder produces an empty list. Canceling or losing access to the chosen folder preserves the previous results. The intake filter and analysis options stay in place. The setting applies only to Add folder. Add files and drag and drop still append files. |
| File intake (Regex) | Filter by filename, including the extension, before adding files. This applies to the file picker, folders and drag and drop. Excluded files stay out of the results and analysis. Leave the field blank to accept all files. See the examples below. |
| Export | Choose **Export…** to the right of **Reanalyse all**. Use Save As to export all loaded files to CSV or JSON, including rows hidden by filters. FileScope exports existing results without running another analysis. |
| Export fields | Click the gear and select the fields under Options → Export. FileScope saves your selection independently of the visible columns. |
| CSV delimiter | Choose a semicolon or a comma on the same tab. The default is a semicolon. FileScope saves this choice across language changes. |
| Analysis options | Select MD5, SHA-1, SHA-256, SHA-384 and SHA-512 individually. The first run enables SHA-256 and embedded signature verification. Subsequent runs restore all saved analysis checkboxes. |
| Visible columns | Hash columns follow their checkboxes immediately. Signature and certificate columns follow the signature checkbox together. File properties and PE columns follow their respective checkboxes. Hiding a column preserves its results. Use Reanalyse all to calculate newly selected values. |
| Modified date | The table, file details and exports show the last modification time in UTC to the nearest second, such as `17:42:00 UTC`. |
| Processing | FileScope processes files sequentially in the background, using one stream per file and one shared read pass for all selected hashes. |
| Certificates | FileScope verifies the primary and additional embedded Authenticode signatures reported by Windows. It shows the signer, subject, issuer, serial number, validity dates and thumbprints for the selected signature. |
| Signature selection | When any loaded file has multiple signatures, a column with a selector for each row appears. Entries show the signature number, signer and file signature hash algorithm. The same certificate can appear more than once. Status, certificate information, date, details, search and sorting follow the selection without another analysis. For a single signature the selector is disabled. |
| Signature timestamp | Shows the Authenticode countersignature or RFC 3161 timestamp in UTC. Missing, unreadable and unconfirmed timestamps have distinct labels. |
| File metadata | Two independently saved checkboxes start off. File properties reads version fields and the Windows file type. EXE header / platform reads the PE machine type, PE format and .NET platform. |
| Check catalog signatures | Includes registered Windows catalogs and supplied <code>.cat</code> files. A separate column shows verification status. The details identify the catalog path, member and publisher. Off by default. |
| Online revocation check | Optional. With the box cleared, verification uses only local or cached chain and revocation information. |
| Reanalyse all | Process every loaded file again with the current options, including files hidden by filters. This replaces their previous results. |
| Search | Search paths, sizes, dates, hashes, statuses, certificate data, file properties, PE fields and diagnostics. Text matching is case-insensitive, with the Base64 exceptions described below. |
| Filters | A row must match the search text, analysis status and signature status together. A funnel and a colored outline indicate an active text search in the results. The file intake regex works independently. |
| File Explorer | Under **Options → Settings → File Explorer context menu**, each app can register its own command for the current Windows account. The tab shows the registered executable path and flags missing or incomplete registrations. Choose **Use this copy for Explorer** to select the running copy and **Save** to apply it. A dedicated STA thread handles the Explorer selection. **Check in FileScope** opens it in a new window. In the background, FileScope identifies folders among the startup items and asks before scanning recursively. Names differing only in case follow the setting of their respective directories. Restoring factory defaults removes the command. On Windows 11, find it under **Show more options** in the classic context menu. |
| File context menu | Right-click a result or use the Menu key or Shift+F10. Open, Open with…, Properties and Show in Explorer require a single row. Copy file and folder paths for one or more rows. Commands are disabled during a job. |
| Move files | Select rows with the same completed signature result and choose **Move selected files to…** from the context menu. Each file moves to a short, localized subfolder under its own parent directory. FileScope skips existing destinations and reports the outcome for every file. |
| All except valid signatures | Excludes only valid signatures. Includes unsigned and unchecked files, unsupported cases and failed checks. For multiple signatures, the current choice in each row applies. Needs attention is narrower and excludes unsigned and unchecked files. |
| Sorting | Click a column header. Hold Shift to add more sort columns. Sizes and dates sort by their underlying values. |
| Status badges | Processing and signature status use the same rounded `StatusBadge`. Green means complete or valid, blue means in progress, yellow indicates cancellation or a warning, red indicates an error or invalid result, and gray means pending, unchecked or no embedded signature. Use the localized label and full tooltip for the exact meaning. |
| Results table | Read-only and horizontally scrollable. Rows use native WPF templates with a uniform background. The first two columns in your chosen order stay fixed on the left. |
| Scrollbars | Both directions use double-width thumbs and mouse targets. Native Fluent templates scale only across the direction of travel to 24 device-independent pixels, twice the original 12. Lists, details and the command bar use the same sizing. |
| Column order | Use **Options → Column order** to arrange all 40 columns, including hidden ones. The file name stays visible. Uncheck any other column to hide it. Dragging a header updates the list. |
| Column widths | Automatic sizing considers the header and visible content, with limits for ordinary columns. Path comes last by default and can grow to its full content width. Turn off automatic sizing under Options → Column order to start with a limited width and adjust it manually. |
| Hash display | In Options, choose uppercase hex, lowercase hex, colon-separated hex, Base64 or unpadded Base64url. File hashes and certificate thumbprints update immediately, including in details and copied output. Search accepts unseparated hex in every format and substrings of the displayed value. Base64 and Base64url are case-sensitive. Changing formats requires no new analysis. |
| Copy | Select rows and press Ctrl+C. With exactly one file selected, the details header shows the full path after the Copy label, separated by a gap. You can select the details text. With no selection or multiple files selected, the path and details stay blank. |
| Keyboard navigation | With focus in the results, **Ctrl+Home / Ctrl+End** jump to the first or last cell. **Page Up / Page Down** move one visible page. Home / End alone jump to the first or last column in the current row. |
| Cancel | Press Esc or choose Cancel. Completed results stay available. Remaining rows are marked as canceled. |
| Clear | Press Ctrl+L or choose Clear to remove all rows and view filters while idle. The intake filter stays in place. During processing, cancel first and wait for the job to finish. |
| Options dialog | Changes preview immediately. **Save** applies them. Both apps write settings, checkbox states and window sizes in the background. The main window waits for pending writes before closing. **Cancel**, **Esc** and the window close button restore the original settings, including manual column widths. |
| Languages | Choose English, German or Simplified Chinese in Options. The language changes without restarting, even with existing results or a job in progress. |
| Window | Closing saves normal width, height and maximized state. Closing while minimized retains the last normal or maximized state. On restart, the window is centered on the primary monitor and limited to its work area. |
| Theme | Switch between Light and Dark under **Options → Theme**. FileScope saves your choice. The native Fluent controls use the standard row and cell templates. |
| About FileScope | The info button in the expandable menu shows the program version, features, shared read pass, repository and MIT license. |
| Keyboard shortcuts | Use the keyboard icon below About or press **F1** for a compact guide to actions, navigation, selection and copying. Press **Esc** or **Enter**, or choose Close. |

The **Add folder** button appends files by default in preparation for a planned **Add** command in File Explorer. The Explorer command is not yet available. The existing **Check in FileScope** command opens a new window. **Clear & open** has no effect on it. Adding a folder to a running DuplicateFinder comparison is tracked separately in [#65](https://github.com/ixylon88/FileScope/issues/65).

[Shared table shortcuts](../README.md#keyboard-shortcuts) · [Signature filters and status codes](../README.md#filter-by-signature-status) · [File origin](../README.md#file-origin-from-zoneidentifier) · [Diagnostics](../README.md#diagnostics)

### Filter incoming files with a regular expression

The **File intake (Regex)** field in the Files group controls which new files enter FileScope. It matches the **filename including its extension**, ignoring case and excluding the directory path. It applies to **Add files**, **Add folder** and **drag and drop**, including files in subfolders. Folder names are never filtered. Excluded files are never opened for file analysis and appear in neither the list nor the export.

**Leave the field blank** to accept all files. The intake filter lasts for the current session and survives clearing the list and resetting view filters. Delete the pattern to disable it. Changes affect future additions only. Existing rows stay in place, and Reanalyse all still processes every loaded file. The field is locked during a job.

**Search** above the table uses plain text and includes folder names. Searching for `test` finds `test2\asdf.txt` and shows a folder icon in the accent color next to the file name. An intake rule that excludes names containing `test` still accepts this file because the rule checks only `asdf.txt`.

Hover over the colored icon to see the field and the underlined match in a tooltip. **F1 → Quick guide** explains the icons in FileScope. [Table of search fields and icons](../README.md#what-does-the-text-filter-search)

Open **F1 → Quick guide → File intake (Regex)** to copy five examples with **Ctrl+C**. Paste one pattern into **File intake (Regex)** before adding files.

| Files to include | Regular expression to paste |
| --- | --- |
| EXE files only | `\.exe$` |
| EXE or DLL files | `\.(exe\|dll)$` |
| Names containing “setup” | `setup` |
| Names starting with “setup” or “install” | `^(setup\|install)` |
| All names except those containing “setup” | `^(?!.*setup).*$` |
| All names except those containing “test” | `^(?!.*test).*$` |
| All files except TMP and BAK files | `^(?!.*\.(tmp\|bak)$).*$` |
| DLL files whose names contain neither “debug” nor “test” | `^(?!.*(debug\|test)).*\.dll$` |

The expression `\.` matches a literal dot. The anchors `$` and `^` mark the end and beginning of the filename. Use `.*` for any number of characters and `|` to separate alternatives. A negative lookahead `(?!...)` excludes the enclosed pattern. For example, `\.exe$` matches `SETUP.EXE` and rejects `setup.exe.bak`. The field uses .NET regular expressions. Enter `\.exe$` for the Explorer wildcard `*.exe`. Spaces in the pattern count.

An invalid expression shows an error next to the field and blocks intake until corrected. A match timeout cancels the entire addition before any matches are added. Previous results remain available. After successful intake, the status bar shows how many candidates the filter excluded.

## Features in detail

### Startup

The orange FS icon appears as a small splash screen at startup. Once the main window is ready, WPF fades the image out automatically over about 300 ms. There is no forced minimum display time or separate splash window to initialize. The built-in WPF splash screen does not support a fade-in animation.

Loading the runtime and assemblies and compiling code just in time (JIT) can slow the first start. Compare several cold and warm starts before drawing conclusions about an ARM64 virtual machine. The splash screen makes startup visible without shortening it. `ReadyToRun` can reduce JIT work at startup at the cost of larger binaries. Publish settings remain unchanged. See [WPF splash screen](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/app-development/how-to-add-a-splash-screen-to-a-wpf-application) and [ReadyToRun](https://learn.microsoft.com/en-us/dotnet/core/deploying/ready-to-run).

### Inspect files in File Explorer

The result row context menu uses native Fluent menus and follows the selected theme and language. In both apps the accent color highlights the item under the pointer or keyboard focus. When available, Move appears first, above a separator. Properties and Show in Explorer require exactly one selected file. They display its Windows properties or open the correct directory with the file selected. Neither runs the file. Column headers and empty table areas have no file menu.

**Open** uses the default Windows action for the selected file. This can start a program if the file is executable. **Open with…** displays the Windows application chooser. Both require exactly one selected row.

**Copy file path** puts one full path per line on the clipboard. **Copy folder path** lists each distinct folder path once. Both work even if a drive is disconnected.

Under **Options → Settings → FileScope context menu → Row spacing**, choose **Standard**, **Large** or **Extra large**. The added height is clickable and the font size stays the same. Each app saves its own choice.

If a file has moved, been deleted or Windows refuses the action, a separate message below the analysis status includes its path. Results and run statistics remain intact. A successful retry or Clear removes the message. The Explorer request runs in the background and cannot be started twice while pending. Windows may make additional file accesses for these explicit shell actions.

### Move files by signature result

Select one or more result rows and open the context menu. The first item and its separator appear only when every selected row has completed analysis and has **the same embedded signature code from `1` through `B`**. For multiple signatures, the current selection in each row counts. Valid online and valid offline results form separate groups. Mixed results, unchecked signatures and pending, canceled or failed analyses do not offer this action. Right-clicking an unselected row selects only that row. Right-clicking within an existing selection preserves it.

Each file moves to a subfolder of **its own immediate parent directory**. For example, in German, `C:\Pruefung\Unterordner\datei.exe` becomes `C:\Pruefung\Unterordner\widerruf\datei.exe`. Files with identical names in different directories stay separate. The application language at the start of the operation determines the folder name. The eight-character limit on each name does not guarantee DOS 8.3 compatibility.

| Embedded | Signature status | German folder | English | 简体中文 |
| --- | --- | --- | --- | --- |
| `0` | Not checked | — | — | — |
| `1` | Valid · online revocation | `gueltig` | `valid` | `有效` |
| `2` | Valid · cached revocation | `gueltig` | `valid` | `有效` |
| `3` | No embedded signature | `ohnesig` | `unsigned` | `未签名` |
| `4` | Invalid signature / digest | `unguelt` | `invalid` | `无效` |
| `5` | Not trusted | `unvertr` | `untrust` | `不受信任` |
| `6` | Certificate time invalid | `abgelauf` | `expired` | `已过期` |
| `7` | Certificate revoked | `widerruf` | `revoked` | `已吊销` |
| `8` | Revocation status unknown | `unklar` | `unknown` | `吊销未知` |
| `9` | Signature format unsupported | `format` | `format` | `不支持格式` |
| `A` | Requires Windows | `system` | `platform` | `不支持平台` |
| `B` | Signature check failed | `fehler` | `failed` | `检查失败` |

**Existing destinations are never overwritten.** A destination already loaded as another result row also stays reserved. FileScope recognizes status directories in every supported language. After switching from English to German, for example, an unsigned file in `unsigned` stays there and a repeat move reports that it is already filed. FileScope skips symbolic file links, other file reparse points and linked destination folders with a message. Moving a regular hard link moves that path only. Its other names remain intact.

Before moving a file, FileScope compares its ID and change metadata with the values recorded during signature verification. It renames the verified file through the same Windows handle. If the file changed or was replaced, the row discards the old analysis values and prompts you to analyze it again. FileScope skips files without reliable identity data.

The operation runs in the background and can be canceled between files. Completed moves remain in effect without automatic rollback. Once the operation finishes, successful rows show their new paths and retain their analysis values and selected signatures. Explorer, details, search and CSV/JSON exports then use those paths. Access errors affect only the file concerned. A resizable report lists totals, successful moves, skipped or canceled entries and errors, including source and destination paths. Its text is selectable and copyable. Generating the report requires no new analysis.

#### File locks and volume boundaries

A virus scanner or editor may allow reads while blocking renames. When Windows reports a sharing conflict, FileScope records the path and continues with the next file without adding a delay or retrying automatically. The Windows call itself can take varying amounts of time. Denied read access appears as an analysis error. If a move attempt lacks confirmation, the report shows **Outcome unclear**. Check both directories before retrying. [Windows sharing rules](https://learn.microsoft.com/windows/win32/api/fileapi/nf-fileapi-createfilew)

Moving a file into a status subfolder gives the same file a new path on the same **volume**. This rename normally copies no file data. Across volumes, even between partitions on one disk, Windows typically copies the file and then deletes the source. If deletion fails, two complete copies may remain. FileScope keeps its status folders on the source volume. [Renaming within a volume](https://learn.microsoft.com/windows-hardware/drivers/ddi/ntifs/ns-ntifs-_file_rename_information) · [Cross-volume moves with File.Move](https://learn.microsoft.com/dotnet/api/system.io.file.move#remarks)

**Atomicity** means a single change is indivisible. **Durability** describes whether it survives a power failure. **A transaction covering the entire batch** would commit every file together or roll back all changes. FileScope records and confirms each file separately. A normal rename gives no blanket guarantee across NTFS, ReFS and exFAT that exactly one of the two paths will exist after power loss. NTFS journals metadata changes. Standard exFAT has no equivalent journal. [Transaction properties](https://learn.microsoft.com/windows/win32/cossdk/acid-properties) · [File system comparison](https://learn.microsoft.com/windows/win32/fileio/filesystem-functionality-comparison#journaling-and-change-log)

### After an interrupted move

If several jobs are still open, FileScope shows an inbox at the next start with each job's start time, file count and first source path. A single report opens directly. Each report lists original paths, intended destinations and the last confirmed state. **Outcome unclear** means the app recorded its intent but could not save confirmation. Check both directories before moving again. A different file may now occupy the original path. **Show again next time** keeps the report. **Dismiss report** removes only that report. A new job requires a new selection.

### About FileScope

The **About** button with the info icon opens a dialog over the main window. It shows the running version, including any suffixes, a feature summary and an explanation of shared access. FileScope opens each file once per analysis. All selected hashes share a complete read pass. Header, version and signature checks may perform additional reads, and Windows may read other resources.

The repository and online license open in your default browser only when you click their links. Expand the complete English MIT license and copyright to read and copy it offline. The app embeds the repository's `LICENSE` file and also copies it to the build or publish directory. The dialog displays a message if the browser cannot open. It follows the application language and theme, and its content scrolls even in a small window. Choose **Close** or press Escape to dismiss it.

### FileScope shortcuts

**Ctrl+O** opens files and **Ctrl+L** clears the results. Use **Shift+F10** or the **Menu key** to open the context menu. While a job is running, Clear is disabled and **Esc** cancels the job.

Use **Alt+F4** or **×** once to cancel the job and close FileScope. If a file is already being moved, FileScope waits for that call to finish. The pending report opens at the next launch.

### Folder scans and export

FileScope includes hidden files. It skips directory links (junctions and symbolic links) inside the selected folder to prevent loops. It reports unreadable subfolders and continues scanning readable siblings. When adding files, FileScope skips paths already loaded. With **Clear & open**, it scans the selected folder afresh and keeps the previous list until discovery and intake succeed. Canceling discovery adds no rows. When appending files or analyzing them, cancellation preserves rows already added. Use **Reanalyse all** to process them again. **Clear** removes all rows once the job has finished or cancellation has completed.

When you drop folders, a prompt shows their count and up to five paths before scanning starts. Yes confirms recursive analysis of all the folders. No discards the entire drop, including any individual files. Dropping files alone needs no confirmation. For overlapping folders, FileScope enumerates each fully read subtree once. A file also selected individually counts only once toward the filename filter.

#### Symbolic links, junctions and hard links

| Link type | What happens during a folder scan |
| --- | --- |
| Directory symlink, junction or other directory reparse point inside a starting folder | Counted and skipped. Links to ancestor directories cannot cause recursive traversal. |
| A starting folder explicitly selected or dropped is itself a directory link | The scan starts at the target and still skips directory links inside that tree. |
| Symbolic link to a file | Keeps its own path. Analysis opens the target. An unreachable target or link cycle produces the usual diagnostic in the row. |
| Hard link to a file | Each distinct path gets its own row and analysis. FileScope does not combine paths by physical file ID. |

Windows hard links cannot reference directories, so they cannot introduce recursive directory loops. The Windows component store `WinSxS` makes extensive use of hard links. FileScope may read the same data more than once through different hard-link paths. Adding those row sizes does not tell you how much additional space they occupy. See [Microsoft's guide to hard links and junctions](https://learn.microsoft.com/en-us/windows/win32/fileio/hard-links-and-junctions) and [the Windows component store](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/manage-the-component-store).

#### Diagnostic details

By default, **Diagnostic details** follows **Analysis**. With its checkbox enabled, the column appears with the first diagnostic and stays hidden while no loaded row has one. Hiding it leaves the count in the status bar. All loaded rows count, including hidden ones, and the selected signature in each row applies. The status bar adds the number of affected rows and wraps long messages to keep the notice visible. A new analysis without diagnostics or **Clear** removes both the column and the notice. Saved positions stay intact. To adopt the new default position, choose **Options → Column order → Reset column order**. Automatic visibility is independent of diagnostic values and CSV/JSON field selection.

#### Run statistics

The running status updates at most once every 100 ms and identifies the current file and analysis step. During embedded and catalog signature checks, a small indeterminate bar immediately after the status text indicates that the app is waiting for Windows. It appears for cached and online revocation checks. The main progress bar and taskbar icon continue to show calculated progress for the entire batch. Very short steps can fall between updates.

If you select the file being analyzed, its expanded details also show the current step. The small activity indicator appears during folder discovery, file list preparation, export and moves. For those operations the taskbar indicator is also indeterminate. The indicators disappear on completion or cancellation.

Filtering and sorting pause during a job. The existing choices are retained and reapplied at the end. Completion and cancellation immediately publish all finished results without waiting for another display update. All selected hashes use one read pass. Each block goes to the algorithms in sequence, so the display combines them into one phase.

After analysis, the status bar shows **files processed**, **elapsed time** and the **sum of known file sizes in bytes**. Elapsed time includes signature verification and its wait times. Folder discovery, file intake and later exports are excluded. The diagnostic notice stays at the end. A middle dot ` · ` separates the run values and the optional diagnostic notice from the preceding text.

When you add more files, only the new run counts. **Reanalyse all** recalculates statistics across all loaded rows regardless of table filters. On cancellation, the summary includes completed results, including errors, and excludes unfinished files. If sizes are missing, the status bar also shows how many files lack a size. **Clear** removes the statistics.

The sizes come from existing results without reopening files. The sum counts each analyzed path, including the full size for each separate hard-link path. It measures neither allocated storage nor total I/O bytes read.

#### Investigate slow files in the debugger

The “Calculating checksums” phase covers reading and all selected hash algorithms. Its label cannot distinguish their individual timings. The display interval does not delay the worker. Measure execution time separately.

| Breakpoint | What to investigate |
| --- | --- |
| `FileAnalysisService.AnalyzeAsync` at `new FileStream(...)` | Opening the file. Length and modification time are queried next. |
| `StreamChecksumService.ComputeAsync` at `await stream.ReadAsync(...)` | Waiting for the next block of data. |
| Immediately afterward at `strategy.Append(...)` | Computing the selected checksums for that block. |
| `FileAnalysisService.AnalyzeAsync` at `properties.Inspect(...)`, `peHeaders.Inspect(...)`, `signatures.Inspect(...)` | Version data and file properties, executable headers or native signature verification, including online revocation checks if enabled. |

For files between 200 and 300 KiB, set a conditional breakpoint on the `ReadAsync` line with `bytesRead == 0 && stream.Length >= 200 * 1024 && stream.Length <= 300 * 1024`. For a specific file, use a condition such as `fullPath == @"C:\Pfad\datei.exe"` in the analysis service. Step over each statement with F10 to identify the call that waits. Repeat timing comparisons with the same analysis options and without pausing in the debugger. If other programs also read those files slowly, investigate shared file access outside FileScope as well. That observation alone cannot establish a cause.

Microsoft documents [default keyboard and mouse behavior in the WPF DataGrid](https://learn.microsoft.com/de-de/dotnet/desktop/wpf/controls/default-keyboard-and-mouse-behavior-in-the-datagrid-control). FileScope retains the built-in Ctrl+Home and Ctrl+End shortcuts.

#### Export formats

The suggested filename contains the UTC time when the Save dialog opened, for example `FileScope_2026-11-08T16-25-13Z.csv` or the same name ending in `.json`. The `Z` indicates UTC. Hyphens replace colons in the time because Windows forbids colons in filenames. The format is independent of the app language. You can edit the suggestion in the dialog.

The dialog offers CSV (`*.csv`, default) and JSON (`*.json`). If you omit the extension, it adds one for the chosen file type. An explicit `.csv` or `.json` extension determines the format regardless of case. Other extensions produce a message and prevent export. The overwrite prompt applies to the final path returned by the dialog, with no subsequent renaming. FileScope protects loaded sources even if the destination refers to one through a directory link or NTFS hard link. It writes a temporary file in the destination directory and commits the report only after a successful write. Export stops with a message if another process creates the new destination or edits the approved report during export. Cancellation and write errors also preserve the existing report.

You can select all **40 fields** in the column catalog, including PE machine type, PE format and .NET platform. The first run selects every field. FileScope stores stable column IDs in `ExportColumns` in the existing `settings.json`. An empty selection stays empty and disables the Export button. Field order, language and hash display follow the current options. Each file contributes its selected signature. All loaded rows are exported in the order they were added, independently of table filters and sorting. Missing measurements stay blank. Status and diagnostic details are retained.

CSV uses **UTF-8 with a BOM**, a **semicolon** by default and CRLF line endings. You can choose a comma under Options → Export. FileScope stores `CsvDelimiter` in `settings.json`. Older settings without this field default to a semicolon. The delimiter and data are captured together before export, so later settings changes cannot affect a running export. Every field is enclosed in double quotes. Embedded double quotes are doubled. Line breaks, umlauts, Chinese characters and hashes are preserved.

Excel uses regional settings when opening a CSV directly. If the columns do not split correctly, choose **Data → From Text/CSV** and set the delimiter used for the export. Choose Text for hashes, serial numbers and version fields to preserve leading zeros and version formatting. See [Microsoft's guide to importing text and CSV files](https://support.microsoft.com/en-us/excel/get-started/import-or-export-text-txt-or-csv-files).

JSON uses an indented array of objects in **UTF-8 without a BOM**, one per loaded file. Property names are stable column IDs such as `Name`, `SHA256` and `PeMachine`, independent of language. Field selection and order match CSV. Every value is a string with the same display text as in CSV. Missing values appear as `""`. This preserves leading zeros, version numbers and the chosen hash format. The CSV delimiter has no effect on JSON.

```json
[
  { "Name": "Beispiel.exe", "SHA256": "0000ABCDEF", "PeMachine": "AMD64 (x64) (0x8664)" }
]
```

### File properties and executable headers

**File properties** reads the available `VERSIONINFO` fields, including file description, language, file and product versions, product name, company, original filename, internal name, copyright, trademarks and comments. The file type comes from the Windows extension association and can differ from the actual content. Outside Windows, the extension is shown. Version fields, file language and the Windows type description keep their original or system language. Column headings follow the app language. This analysis excludes general Office and PDF document properties and image EXIF metadata.

**EXE header / platform** checks the DOS, PE and NE identifiers and reads the COFF machine type, for example `i386 (0x014C)`, `AMD64 (x64)`, `ARM`, `ARM64` or `Alpha`. Unknown values remain visible in hexadecimal. Detection uses file contents regardless of a `.exe` or `.dll` extension. Files without a supported PE or NE header leave these fields blank. A recognized but damaged header produces a diagnostic.

Additional columns show `PE32` or `PE32+` and, where CLR headers are present, the .NET platform. An IL-only i386 PE can be `AnyCPU`, `AnyCPU (32-bit preferred)` or explicitly `i386`. Native files have no .NET platform. Machine type and CLR flags describe the headers without guaranteeing execution on a particular Windows system. The reader never loads or runs an assembly.

**16-bit Windows files** use NE (New Executable). There is no “PE16” classification. EXE and DLL files are identified as `NE (Win16)` with `x86 (16-bit)`. NE has no COFF machine type, so no PE hexadecimal code is assigned. OS/2, DOS 4.x and Windows/386 targets stay distinct. For Windows/386 and unknown targets the reader assumes no 16-bit code width. The `MZ` prefix alone is insufficient to identify Win16 because PE, LE and LX files also have a DOS stub. Plain DOS MZ, LE and LX files still have no PE/NE metadata. Their checksums are independent of this classification.

These values also appear in details, copied output and text searches. Newly enabled checks apply to the next run. Choose **Reanalyse all** for existing rows. An expected read error during an optional metadata check adds a diagnostic while retaining calculated hashes and other checks. The processing status can therefore show Completed while an optional check has a diagnostic.

### Embedded signatures and catalogs

[How Windows verifies certificates](../README.md#what-certificate-verification-means) · [Status codes and colors](../README.md#filter-by-signature-status)

The check covers **the primary and all additional embedded Authenticode signatures that Windows reports through `WINTRUST_SIGNATURE_SETTINGS`**. Each is verified independently, even if the primary one fails. The status text and color refer only to the selected signature. Chain certificates and timestamp signers are excluded from the list of file signatures. This check does not examine signatures inside archives, PDF or Office signatures, or standalone CER/PFX imports. Hashing is available for any readable file. A file with “No embedded signature” may still be signed by other means.

**Catalog signatures.** Enable Check catalog signatures to search registered Windows catalogs and `.cat` files supplied directly or through folders. Even when the filename filter admits only DLLs, supplied catalogs can still describe them. If you add a catalog later, choose Reanalyse all to include it for files already loaded. Clear discards the supplied catalog paths.

The **Catalog signature** column shows the membership check result. File details and the optional export field list the source, catalog path, member ID and available signer and trust information. A catalog can contain a matching entry and itself be unsigned. An incomplete lookup has a separate indicator, even alongside a match. A DLL can therefore show both `3 | No embedded signature` and a valid catalog signature. Filters can use either or both sources. The move group follows the embedded signature. [Microsoft Learn on catalog verification](https://learn.microsoft.com/en-us/windows/win32/seccrypto/using-signtool-to-verify-a-file-signature)

**Interpreting dates.** Valid from marks the beginning of the certificate's validity period. An X.509 certificate has no general separate field for the date the certificate itself was signed. The file signature timestamp column reads older PKCS#9 countersignatures or RFC 3161 tokens. A verified timestamp confirms that the signature existed by that time. The original signing may have happened earlier. FileScope never substitutes the file signer's self-reported `signingTime` attribute, the current time or the start of certificate validity.

The “verified” label requires successful Windows verification, an error-free countersigner check and a readable timestamp matching the verification time used by Windows. Otherwise, a readable date remains “not confirmed”. That label alone says nothing about whether the timestamp is invalid. Missing trust or revocation data offline can prevent confirmation.

Certificate thumbprints describe the certificate. Hash columns describe the file. The certificate signature algorithm may differ from the file signature algorithm. MD5 and SHA-1 are available for comparison with existing or legacy checksums. SHA-256 is the default.

Analysis uses read-only access. The same handle stays open throughout analysis and passes to the native verifier. On Windows the sharing mode prevents concurrent writing and deletion. FileScope never runs the programs it examines, extracts archives or installs certificates. With online revocation checking enabled, Windows may contact certificate authorities.

## Architecture

[Shared libraries and project references](../README.md#architecture)

### FileScope components

| Project or component | Responsibility |
| --- | --- |
| `MainViewModel` | Coordinates user actions, status and the filtered results view. Delegates hash computation. |
| `FileAnalysisService` | Coordinates file access, checksums, optional metadata inspectors and the signature strategy. Returns typed results without UI text. |
| `IFilePropertiesInspector` / `IPeHeaderInspector` | Separate injected strategies for VERSIONINFO and file type, and for PE/CLR headers. Results are UI-independent Core models. |
| `FileDropBehavior` | Converts drag-and-drop events into a view model command, including over text fields and the table. |
| `OptionsViewModel` / `OptionsWindow` | Localized settings, full column order and command-based reordering. |
| `IFileMoveService` / `FileMoveService` | Moves files without overwriting and returns a language-neutral result for each file. No WPF dependency. |
| `SignatureMoveSelection` / `FileMoveReport` | Check the signature group and format destination names and the report in the selected language. |
| `ColumnLayoutBehavior` | Maps stable column IDs to `DisplayIndex` values, synchronizes manual moves back to the list and coordinates automatic width limits. |
| `DigestFormatter` | Formats existing digest bytes. `FileRowViewModel` caches displayed values while Core results stay unchanged. |
| `IPreferencesStore` / `PreferencesStore` | Saves small user settings to a temporary file and then replaces the destination file. |
| `BindingProxy` | Supplies the window's data context to DataGrid columns that cannot inherit one, keeping visibility bound to the analysis options. |
| `CellBoundTemplateColumn` | Explicitly binds the content of the three template columns to each cell's `DataContext`. This avoids an ancestor lookup and follows the row when WPF recycles the cell. Native templates, sorting and clipboard bindings stay intact. |

### File intake and processing

In Core, `FileNameFilter` checks filenames without reading file content. The main view model uses the same intake path for the file picker, folder scans and drag and drop. It creates the active expression once per intake, using case-insensitive, culture-invariant matching with a 100 ms timeout per match. Negative lookaheads support exclusions. Filtering runs in the background before creating rows. Cancellation or a regex timeout at this stage produces no partial selection. Path normalization, deduplication and analysis follow as separate steps. With no pattern, intake continues in batches as usual.

One background task processes the entire analysis run. Under a short lock, `AnalysisProgressBuffer` holds all unpublished results and just the latest progress for the current file. Calling `Report` queues no dispatcher work. A background-priority `DispatcherTimer` drains the buffer at `MainViewModel.StatusUpdateInterval` (100 ms). All row, binding and status updates stay on the WPF thread. The interval is a minimum gap, with no real-time guarantee. Completion and cancellation drain the buffer immediately. Once closed, it ignores late messages. The filtered and sorted view refreshes once at the end, avoiding a full list search after each file.

During processing, file intake, analysis options and Clear are disabled. An active native Windows signature call must return before cancellation can complete. Clear then becomes available again. The window remains responsive.

FileScope deduplicates repeated **normalized paths**. On Windows, names that differ only in case follow each parent directory's case rules. Distinct paths with identical content keep separate rows. Add folder and confirmed folder drops use the same recursive `IFolderScanner` strategy. The composition root injects `IConfirmationService` to keep the message box outside the view model. For a mixed drop, file intake starts after discovery completes. Canceling discovery also discards individually dropped files. An inaccessible starting folder is reported and the other roots are still scanned. With all analysis checkboxes cleared, FileScope collects only path, size and modification time.

The `MainViewModel` times each analysis run with `Stopwatch` and stores the final values in an immutable `AnalysisRunSummary`. This UI-independent presentation class totals existing results, distinguishes unknown sizes from empty files and formats the summary in the selected language. Using `decimal` preserves exact integer byte totals even above the `Int64` limit. A language change reformats the same snapshot without measuring time or sizes again.

### Analysis options and settings

**Settings.** `UserPreferences`, `AnalysisPreferences` and `WindowPreferences` serve as the data models. `PreferencesStore` implements `IPreferencesStore` to load and save JSON using `System.Text.Json`. `OptionsViewModel` coordinates the UI and persistence. This is sufficient for the local settings file. An additional `Microsoft.Extensions.Configuration` layer or more intermediaries in the composition root would add little value for the current feature set.

Analysis uses an immutable snapshot of the selected options for each run. Later language or hash format changes leave analysis values intact. Changes to **Clear & open**, the five hash checkboxes, embedded signatures, catalog checks, online revocation, file properties and PE headers are saved immediately. In Options, only **Save** writes the selected language, theme, hash format, path width setting, column order, visibility and export options to `%LOCALAPPDATA%\FileScope\settings.json`. Results and manually adjusted widths last for the current session. An unreadable value falls back to its own default, including individual checkboxes under `Analysis`. The next save preserves other values, additional JSON fields and independent changes from other windows. The Options window reports write errors.

The app also saves a selection with every check disabled. You can select online revocation checking when embedded or catalog verification is enabled. If both are disabled, the setting stays saved. Clear leaves analysis checkboxes unchanged.

The relevant bindings in `MainViewModel` are `ClearBeforeOpeningFolder`, `ChecksumOptions[*].IsSelected`, `InspectCertificates`, `InspectCatalogs`, `OnlineRevocation`, `InspectFileProperties` and `InspectPeHeader`. The `AnalysisPreferences` model in `Services/PreferencesStore.cs` defines the defaults centrally. Older settings without an `Analysis` section retain the previous defaults. If the folder or metadata options are missing, those checkboxes start unchecked. Restoring factory defaults also clears **Clear & open**. The `OptionsViewModel` saves all sections together to prevent a checkbox change from overwriting unrelated preferences.

Under **Options → Settings → Factory defaults**, choose **Restore factory defaults…** and confirm to restore FileScope's first-run settings. This includes analysis options, column and export selections and all saved window sizes. The Options window closes after a successful reset.

#### Options window size

Even on cancellation, the Options window saves its normal width, height and maximized state separately under `OptionsWindow` in `settings.json`. These values are restored on reopening, including after an application restart. Closing while minimized preserves the last normal or maximized state. Older settings use the default size. As with the main window, the size is limited to the primary work area. The dialog stays centered on its owner.

### Table presentation

The checkboxes under **Options → Column order** control which columns FileScope may display. A column also needs its analysis option or the relevant results. For example, uncheck **SHA-256** here to keep calculating and exporting the hash without displaying it. Checking the column again leaves the analysis setting unchanged. The filter still searches available values. The **Export** tab determines which fields go into CSV and JSON files.

**Reset column order** preserves the checkboxes. **Cancel** restores the order, visibility and widths from when you opened the dialog. Factory reset restores the default layout and analysis options.

The `MainViewModel` keeps a separate set of rows with diagnostic details. Changes to analysis results and signature selection update the set without searching the entire table each time. The `ShowDiagnosticColumn` property supplies availability through `BindingProxy`. The shared `ColumnLayoutBehavior` combines availability with the saved checkbox. The `DiagnosticRowCount` property supplies the count for the localized status. Filtering leaves this set unchanged.

With an existing saved order, new columns are appended and can be repositioned in Options. With signature checking and the selector column enabled, the selector stays visible as long as any loaded file has multiple signatures, even if filtered out. It disappears after clearing the list or after a new analysis finds no multiple signatures.

Automatic sizing measures visible content and grows each column up to its limit. The Path column has a separate setting. By default `PathAutoWidth` lets it use its full content width. When disabled, Path starts at 320 device-independent pixels, has a maximum of 600 and can be resized with the mouse. The `ColumnLayoutBehavior` responds immediately to the checkbox without resetting other widths. The app saves this choice. Older settings without this field enable automatic sizing.

Changing the language or format, clearing the list or choosing Fit column widths restarts measurement and allows columns to shrink. A manually sized Path column retains its width. Filtering alone preserves manual widths. Path comes last in XAML and in the default column catalog. Existing orders stay intact. Reset column order restores the default position while preserving the choice to disable automatic path sizing.

The `DataGridRow` style supplies the file context menu using native WPF templates. The existing `BindingProxy` binds the popup's data context directly to the main view model. Commands read the selection synchronized by the DataGrid and take no row container parameter. When a language change triggers `RowsView.Refresh()`, a recycled `PlacementTarget.DataContext` cannot bind an open menu item to the wrong or a disconnected row. Move and Copy use the selected rows. The `SingleSelectedRow` property enables the four shell actions and the details panel only for exactly one file. Right-clicking an unselected row selects it alone. Within an existing selection the group stays intact. Shell errors are separate from analysis status. Late Explorer responses are discarded after row removal or window closure.

Horizontal scrolling can make WPF compute a slightly negative `CellsPanelHorizontalOffset`. The Fluent template binds that number directly to the width of its internal Select All button, even with row headers hidden. When the table loads, `DataGridScrollFix` adds a lower bound of zero to this binding alone. Positive widths, the native template, frozen columns, virtualization and automatic sizing remain intact. Binding error reporting stays enabled.

### Folder scanning and export strategies

Export uses the **Strategy** pattern. The `ResultExporter` implements `IResultExporter`, selects a registered `IResultExportStrategy` by format and handles the temporary file, atomic replacement, cancellation and cleanup. Both `CsvExportStrategy` and `JsonExportStrategy` write only to the stream provided. The application assembles these strategies in `App.OnStartup`. The `ResultExportTable` holds stable IDs, translated headers and values without a WPF dependency. The `ResultExportProjection` captures row state, columns and language at the start. Formatting and writing run in the background. Add export fields in the central `ColumnOption.CreateDefaults` catalog. Folder scanning is separate in `IFolderScanner` / `FolderScanner`.

### Moving files and reporting results

The `MainViewModel` receives the selection from table events and checks it with the WPF-independent `SignatureMoveSelection` class. It captures the selection, destination folder and loaded paths at the start. The `IFileMoveService` runs in the background. For verified moves on Windows, `FileMoveService` calls `WindowsFileRename.Move` on the verified handle. The path-based operation uses `File.Move(..., overwrite: false)`. Both the preliminary check and the move itself prohibit overwriting. The service handles expected file system errors per file. On cancellation, it returns completed and pending entries together.

The `SignatureGroup.From` method maps the displayed signature status and check mode to a common group. Both `FileRowViewModel.SignatureText` and `SignatureMoveSelection` use this mapping. Only valid signatures distinguish online and cached modes for grouping. Other results group independently of mode. Codes are explicitly assigned and independent of Core enum order and native error codes. Unknown values have no group and cannot be moved.

On return, `FileRowViewModel.Relocate` updates the path in the row and its analysis result. It preserves hashes and signature selection and keeps the path set for duplicate detection in sync. The `IFileMoveReportService` opens the report on the UI thread after the job ends. This small information view needs no dedicated view model. The `FileMoveReport` formats immutable results, and you can still switch language and Fluent theme while the dialog is open. As with the other dependencies, `App.OnStartup` assembles the concrete services.

[How both apps record moves](../README.md#operation-journal)

### Executable headers

NE support reads the fixed header and checks the bounds of the segment and entry tables. It skips payloads and resources, reuses the current stream and restores its position. The `NeHeaderReader` isolates the NE layout from the PE/CLR parser. Internal names `InspectPeHeader`, `PeMachine` and `PeFormat` remain stable for settings and exports. The UI labels are “EXE header / platform”, “Architecture” and “Executable format”. CSV and JSON include recognized NE values automatically. The Windows API reads VERSIONINFO separately, so no dedicated Win16 version resource parser is needed.

### Native Windows APIs (P/Invoke)

[Shared Windows APIs](../README.md#native-windows-apis-pinvoke)

| Task | Windows API and system library | Responsible class |
| --- | --- | --- |
| Read version resources from the open handle and query fields | `GetFileVersionInfoByHandle`, `VerQueryValueW` in `version.dll` | `WindowsFileVersionReader` |
| Query the language name and free the version buffer | `VerLanguageNameW`, `LocalFree` in `kernel32.dll` | `WindowsFileVersionReader` |
| Save and restore the native file pointer during version and catalog checks | `SetFilePointerEx` in `kernel32.dll` | `WindowsFilePointer` |
| Look up the registered description for an extension | `SHGetFileInfoW` in `shell32.dll` and `CoInitializeEx` / `CoUninitialize` in `ole32.dll` | `FilePropertiesInspector` |

Most imports use `LibraryImport` with compile-time generated marshaling code. The `SHGetFileInfoW` declaration deliberately uses `DllImport` because `SHFILEINFOW` embeds two character arrays directly in the structure and the source generator does not support the required `ByValTStr` marshaling here. The app resolves `GetFileVersionInfoByHandle` once with `NativeLibrary.TryLoad` / `TryGetExport` and caches it as a delegate, allowing a missing export to be handled as a compatibility case.

#### Ownership and lifetime of native resources

| Resource | Ownership and cleanup |
| --- | --- |
| `FileStream` and its file handle | The `FileAnalysisService` opens and closes the stream. Strategies borrow it and run sequentially. The caller must keep it open and avoid concurrent use during a check. |
| Version buffer and pointers from `VerQueryValueW` | After copying the data, `LocalFree` releases the Windows buffer, including any memory returned on failure. Field pointers belong to the buffer and require no individual cleanup. |
| Loaded `version.dll` for the cached delegate | One library reference lives for the lifetime of the process. A missing export or failure to set up the delegate releases that reference. |

#### Version resources

The `IFilePropertiesInspector` receives the same `FileStream` used for checksums and signatures. The `WindowsFileVersionReader` encapsulates `GetFileVersionInfoByHandle`, parsing the returned buffer and freeing it. Language and code page selection and the MUI flags follow the earlier .NET query. An ordinary file without version resources produces no metadata error. Native read errors produce a diagnostic without a second path-based query. For other operating systems or a missing Windows export, `FileVersionInfo.GetVersionInfo(path)` remains available as a compatibility fallback.

With NE files, Windows can move the native file pointer while `FileStream.Position` remains unchanged. When lending the handle via `SafeFileHandle`, .NET first synchronizes the native pointer with the managed position. The inspector saves this synchronized state and restores both positions after the version query, even after cancellation or a read error. The borrowed stream stays open.

#### File type and COM initialization

To query the type description, `ReadWindowsType` combines `SHGFI_TYPENAME` with `SHGFI_USEFILEATTRIBUTES` and passes only the extension and `FILE_ATTRIBUTE_NORMAL`. Looking up the registered association requires neither the source file nor an icon. COM initialization applies to the calling thread. Both `S_OK` and `S_FALSE` are balanced with `CoUninitialize`. For `RPC_E_CHANGED_MODE`, the code uses the existing COM context without claiming ownership or shutting it down. See [SHGetFileInfoW](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shgetfileinfow) and [CoInitializeEx](https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-coinitializeex).

### Splash screen and image resources

The file `Resources/FileScopeSplash.png` is the unchanged 256-pixel PNG variant from the app icon, based on `docs/Oranges FS-App-Symbol.png`. The `SplashScreen` build action embeds the image. WPF generates an early `Show(true)` call before `App.InitializeComponent()`. No separate PNG beside the executable or dedicated startup thread is needed. WPF handles the automatic fade-out. The splash cannot cover delays before managed execution begins.

Use the same source image to regenerate the icon and splash screen.

```powershell
.\docs\build-icon.ps1 -InputPng '.\docs\Oranges FS-App-Symbol.png' -OutputIco '.\src\FileScope.App\Resources\FileScope.ico' -OutputSplash '.\src\FileScope.App\Resources\FileScopeSplash.png'
```

### Design patterns in use

| Design pattern | Implementation in FileScope | Purpose |
| --- | --- | --- |
| **Strategy** | `IChecksumStrategy`, `ISignatureInspector`, `IFilePropertiesInspector`, `IPeHeaderInspector` and `IResultExportStrategy` with `CsvExportStrategy` and `JsonExportStrategy` | Analysis and export methods can be exchanged behind common contracts. The orchestration code stays independent of their details. |
| **Factory (simple factory)** | `IChecksumStrategyFactory` / `ChecksumStrategyFactory.Create` | Creates a fresh, configured strategy for the selected algorithm. Each file has its own hash state. |
| **Command** | `RelayCommand` and `AsyncRelayCommand` implement `ICommand` | Buttons, shortcuts and drag and drop trigger view model actions. The command determines availability and guards against concurrent starts. |
| **Observer** | `INotifyPropertyChanged`, `ObservableCollection` and events such as `CultureChanged`, `ColumnOrderChanged` and `SignatureSelectionChanged` | The UI and dependent components respond to state changes. Row events also update diagnostics. |
| **Adapter** | `WindowsAuthenticodeInspector`, `FilePropertiesInspector`, `FilePickerService` and `ConfirmationService` | Translate Windows and WPF calls and results into application interfaces and models. |
| **Facade** | `IFileAnalysisService` / `FileAnalysisService.AnalyzeAsync` | Provides one entry point for file access, hashing, metadata and signature verification and combines the results. |

The application also uses **MVVM** for its architecture and **constructor injection** for dependencies. The **composition root** at `App.OnStartup` assembles the concrete components. Tests can replace those services with test implementations.

## Extending FileScope

### Code

**Add a hash algorithm.** Extend `ChecksumAlgorithm`, add the corresponding `IChecksumStrategy` to the factory and add an option and column to the app project. The existing `StreamChecksumService` works unchanged.

**Change signature verification.** Implement `ISignatureInspector` and replace it at the composition root or introduce a composite strategy. Add any permanent result fields to the Core models.

**Add a language.** Supply matching keys in `Strings.<culture>.resx`, register the language in `LocalizationService.Languages` and extend startup language selection if necessary.

[Language resources](../README.md#language-resources) · [Verification](../README.md#verification) · [Code style](../README.md#code-style)

## Test coverage

[Run the tests](../README.md#verification)

The [window tests](../tests/FileScope.Ui.Tests/JobCloseTests.cs) cover single and repeated close requests during recursive discovery, name intake, hashing, signature checks and a move to a status folder. A controlled response simulates a delayed online check. The window closes once the job has stopped and settings have been saved. Separate tests check that **Esc** keeps the window open and shows the move report immediately. The process tests interrupt a real handle-based rename immediately before or after the second transfer.

| Test project | What the tests cover |
| --- | --- |
| `FileScope.Core.Tests` | Changes to an approved export destination, moving verified file versions, distinguishing directories that differ only in case, protecting loaded sources and destinations claimed during export, the operation journal, checksums, file discovery, exports, PE/NE, metadata and signatures. Move tests terminate the process immediately before or after a move. Other cases cover conflicting journal entries, a newly occupied destination and preservation of NTFS alternate streams when retrying a previously locked file. Tests also verify hash algorithm mapping for signatures and catalogs, catalog lookup, file pointer restoration, preservation of checksums after catalog errors and cleanup under temporary and persistent Windows file locks. |
| `FileScope.Presentation.Tests` | Status folders after language changes, deferred export formatting after a language change, restart with an invalid setting, edits from two windows, large file selections transferred between apps, on-demand display and search of checksums and certificate thumbprints, settings preview, rollback and write failures. They also check filters for both signature sources and their hexadecimal codes in three languages, catalog details in search and export, and details during phase changes. The 15 consistency checks include XAML text keys and button commands in both apps. |
| `FileScope.Ui.Tests` | Folder changes with and without clearing, saving and restoring the folder checkbox, menu layout in all three languages, opening a directory tree with delayed access and real SHA-256 results in the grid, scrolling with a signature hint open, text entry during a search across 50,000 rows, reopening a move report, reanalyzing a replaced file, closing with pending writes, two simultaneous Explorer invocations with a window open, cancellation during slow folder detection, Explorer multi-selection, context menu settings, exporting with hidden source rows and linked directories, and recovery reports across multiple instances. UI scenarios include catalog badges, an independently loadable Options footer, cancellation with manual column widths, catalog selection with an active intake filter, spaces in the table filter, details during analysis, signature changes in filtered rows and large multi-file moves. A 1,500-row test exercises the mouse wheel and scrollbars while expanding and collapsing the menu and file details. |

## Technical references

- [FileVersionInfo](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.fileversioninfo?view=net-10.0)
- [GetFileVersionInfoByHandle](https://learn.microsoft.com/en-us/windows/win32/menurc/getfileversioninfobyhandle)
- [VerQueryValueW](https://learn.microsoft.com/en-us/windows/win32/api/winver/nf-winver-verqueryvaluew)
- [PE and COFF format](https://learn.microsoft.com/en-us/windows/win32/debug/pe-format)
- [Windows file types with SHGetFileInfoW](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shgetfileinfow)

For the NE layout, see [Open Watcom exeos2.h](https://github.com/open-watcom/open-watcom-v2/blob/master/bld/watcom/h/exeos2.h) and [Wine IMAGE_OS2_HEADER](https://github.com/wine-mirror/wine/blob/master/include/winnt.h).
