# FileScope & DuplicateFinder

**English** · [Deutsch](LIESMICH.md)

FileScope and DuplicateFinder run on Windows x64 and ARM64. Both apps are available in English, German and Simplified Chinese.

| Application guide | What you can do |
| --- | --- |
| **[FileScope](docs/FILESCOPE.md)** | Calculate checksums, verify signatures, inspect executable headers and export results to CSV or JSON. |
| **[DuplicateFinder](docs/DUPLICATEFINDER.md)** | Find identical files across folders, compare copies and use folder priorities to decide which ones to keep. |

**Use them together.** In DuplicateFinder, select the rows you want to inspect, right-click and choose **Analyze in FileScope**. A new FileScope window opens with the selected files. The checkboxes for cleanup have no effect on this selection.

[Getting started](#getting-started) · [Shared features](#shared-features) · [Performance](docs/PERFORMANCE.md) · [Architecture](#architecture) · [Build and tests](#development-and-testing) · [Diagnostics](#diagnostics)

## Getting started

**Run a packaged app.** Open a successful [CI run](https://github.com/ixylon88/FileScope/actions/workflows/ci.yml) and choose the [package](#github-ci) for your app and Windows architecture under **Artifacts**. Extract the entire ZIP and start `FileScope.App.exe` or `DuplicateFinder.App.exe`. A self-contained package includes the runtime. The smaller framework-dependent package requires the matching **.NET 10 Desktop Runtime**.

Run both apps with standard user privileges. Windows can block drag and drop from File Explorer into an elevated application.

## Shared features

Both apps read files for analysis without running them. You can filter, sort and copy results before deciding whether to move any files. Each app saves its own settings, including language, theme and window size.

Use **Options → Column order** to show, hide or move columns. The file name stays visible and can move like any other column. You can move hidden columns too. **Fit column widths** measures the headers and visible content again. If you turned off automatic path sizing, the path keeps its manual width. **Cancel** restores the previous layout. Each app remembers its own settings. Dragging a header directly in the table saves its new position immediately.

A colored outline and a funnel beside the search label indicate an active text filter, even after you return to the table. Clear the text to keep the other filters, or choose **Reset filters** to clear all three.

### What does the text filter search?

The filter above the results table searches available values, including those in hidden columns. The file name takes precedence. For example, `test` finds both `test.txt` and `test2\asdf.txt`. Only `asdf.txt` gets a colored folder icon because the match is in the folder name.

**Hover over the icon.** A tooltip names the field and underlines the match in a short excerpt. If several fields match, you see the first matching field. You can also find the legend under **F1 → Quick guide**.

| Icon | Search field | FileScope | DuplicateFinder |
| --- | --- | :---: | :---: |
| No icon | File name including the extension | ✓ | ✓ |
| Folder | Full path including folder names | ✓ | ✓ |
| Hash `#` | Available file checksums (MD5, SHA-1, SHA-256, SHA-384, SHA-512) | ✓ | ✓ |
| Shield | Embedded signature status, code and publisher | Selected signature | Primary signature |
| Shield | Signature selection label, digest algorithm and timestamp | ✓ | |
| Shield | Certificate subject, issuer, serial number, validity dates, signature algorithm, SHA-1 and SHA-256 thumbprints, Windows trust code | ✓ | |
| Shield | Catalog path and catalog publisher | ✓ | ✓ |
| Shield | Catalog status and codes, registration, member ID, trust code and catalog diagnostics | ✓ | |
| Info ⓘ | Displayed file size, modification date and analysis status | ✓ | |
| Info ⓘ | File description, language, type and version, product name and version, company, original file name, internal name, copyright, trademarks and comments | ✓ | |
| Info ⓘ | Architecture, PE format and .NET platform | ✓ | |
| Triangle | File diagnostics and the incomplete catalog lookup notice | ✓ | ✓ |
| Triangle | Analysis errors and diagnostics for signatures, file properties and PE headers | ✓ | |
| Triangle | Errors moving files to the Recycle Bin | | ✓ |

You can search checksums and thumbprints in hexadecimal or in the selected display format. Base64 and Base64url are case-sensitive.

The **gray arrow ↳** in DuplicateFinder marks a copy shown for comparison. In **Whole groups**, another copy in the group satisfies all active filters. [Example for both views](docs/DUPLICATEFINDER.md#results-and-controls)

### File Explorer integration

Under **Options → Settings → File Explorer context menu**, register either or both apps for your Windows account. If you move an app, choose **Use this copy for Explorer** in the new location and click **Save**. On Windows 11, look under **Show more options**. Each command opens the selected files and folders in a new window.

### Keyboard shortcuts

The **Keyboard shortcuts** button and **F1** open the same overview in FileScope and DuplicateFinder. F1 also works with the menu collapsed. Both apps group commands by actions, table navigation and selection/copying. On the **Quick guide** tab, **Text search, folder paths and symbols** lists the fields each app searches and explains how to see what matched. **Moving files** covers each app's destination, file locks and volume boundaries. In FileScope, **File intake (Regex)** provides five patterns you can copy to include or exclude files by name. In DuplicateFinder, **Cleanup** illustrates both comparison rules with an example. In a small window the list scrolls while the **Esc** and **Enter** hint stays visible beside **Close**. The open dialog follows language and theme changes.

In either main window, **Esc** or **Cancel** stops the job and keeps the window open. **Alt+F4** or the **×** button requests cancellation and closes the window automatically. One request is enough. A Windows call already in progress can finish, but no further transfer starts. Both apps wait for the job and pending settings writes before closing. If a transfer report is still pending, it appears at the next launch.

These shortcuts work in both apps when the results table has keyboard focus.

| Shortcut | Action |
| --- | --- |
| **Ctrl+Home / Ctrl+End** | Jump to the first or last cell in the table. |
| **Page Up / Page Down** | Scroll up or down one page of results. |
| **Home / End** | Jump to the first or last cell in the current row. |
| **Up / Down** | Move to the previous or next row. |
| **Shift+Up / Shift+Down** | Extend or shrink the row selection. |
| **Ctrl+A** | Select all rows in the current filtered view. |
| **Ctrl+C** | Copy selected rows with column headers. |

In text fields, standard editing shortcuts apply. For example, **Ctrl+C** copies selected text in file details.

### Light and dark themes

Switch between Light and Dark under **Options → Theme** during a session. Open windows, notification colors and status badges update immediately. After you choose **Save**, the app starts in the selected theme. Previewing a theme preserves results, filters and column order. If older settings lack a valid theme, the current theme stays in place. A normal startup defaults to Light.

### File origin from Zone.Identifier

When you select exactly one file and expand its details, FileScope and DuplicateFinder read the named stream `Zone.Identifier` in the background without reopening the main stream. You can copy the information from the details. Expanding the panel again reads the latest values.

The display starts with `ReferrerUrl` and `HostUrl`, followed by any available `ZoneId`, `HostIpAddress`, `LastWriterPackageFamilyName` and `AppDefinedZoneId` values. Additional fields and repeated entries remain visible. `ReferrerUrl` can also refer to a local source archive. The program that wrote the stream supplies the information. [Microsoft on download sources](https://techcommunity.microsoft.com/blog/microsoftthreatprotectionblog/hunting-tip-of-the-month-browser-downloads/220454) · [Microsoft on the format](https://learn.microsoft.com/en-us/previous-versions/windows/internet-explorer/ie-developer/platform-apis/mt243886(v=vs.85))

If the stream is absent, the origin section is omitted. A read error or a stream larger than 1 MiB produces a notice. This size limit applies to text display.

### Filter by signature status

The **Signature status** list in FileScope and DuplicateFinder offers ten combined filters. **All signature results** leaves the table unrestricted by signature status. Each of **Valid signatures**, **All except valid signatures** and **Needs attention** offers **Embedded**, **Catalog** and **Both sources**. FileScope uses the embedded signature selected in the row. DuplicateFinder uses the primary signature.

| Combined filter | When a file appears |
| --- | --- |
| Valid signatures | At least one result from the selected source is valid. With Both sources, a valid result from either one is enough. |
| All except valid signatures | There is no valid result from the selected source. This includes unchecked files. |
| Needs attention | At least one result from the selected source is yellow or red. An incomplete catalog lookup qualifies. |

The **26 individual codes** match the colored badges in the table. Each distinct catalog code appears once per file. A file can have both `11` (valid match) and `1D` (incomplete lookup). Either code finds it. Details still list every catalog path and member. All filters use existing analysis results.

The same hexadecimal codes apply in all three languages. They appear in copied data and in FileScope exports. The Windows trust code is a separate native return value. The [FileScope guide](docs/FILESCOPE.md#move-files-by-signature-result) maps embedded codes to destination folders.

| Embedded | Catalog | Color | Signature status |
| --- | --- | --- | --- |
| `0` | `10` | Gray | Not checked |
| `1` | `11` | Green | Valid · online revocation |
| `2` | `12` | Green | Valid · cached revocation |
| `3` | `13` | Gray | File or matching catalog has no signature of its own |
| `4` | `14` | Red | Invalid signature / digest |
| `5` | `15` | Yellow | Not trusted |
| `6` | `16` | Red | Certificate time invalid |
| `7` | `17` | Red | Certificate revoked |
| `8` | `18` | Yellow | Revocation status unknown |
| `9` | `19` | Yellow | Signature format unsupported |
| `A` | `1A` | Yellow | Requires Windows |
| `B` | `1B` | Red | Signature check failed |
| — | `1C` | Gray | Lookup complete, no matching catalog found |
| — | `1D` | Yellow | Catalog lookup incomplete |

### What certificate verification means

Windows uses `WinVerifyTrust` to verify the integrity of the signed content and the signer's trust chain under the Authenticode policy. A readable certificate alone cannot establish signature validity. Windows considers supported signature timestamps. A valid timestamp may allow a signature to remain valid even after the signing certificate has expired.

**Authenticode covers specific regions of PE files such as EXEs and DLLs.** Among other exclusions, the signature hash omits the PE checksum field and the certificate table. Two validly signed executables can therefore differ byte for byte, for example because their signature timestamps differ. In both apps, SHA-256 covers every byte of the main stream, including the embedded signature. [Microsoft Learn on PE signatures](https://learn.microsoft.com/en-us/windows/win32/secbp/understanding-pe-signatures)

- **Valid · cached revocation** means Windows successfully verified the signature using local trust policy and cached data. This gives no assurance of current online revocation information.
- **Valid · online revocation** permits network access. Windows may still use valid cached data without making a fresh network request.
- When Windows reports `TRUST_E_BAD_DIGEST` (`0x80096010`), the calculated hash differs from the signed value. Both apps display “Invalid signature / digest”.
- **Revocation status unknown** means the required revocation data is missing or unreachable. The app does not label this result valid.
- **No embedded signature** and **Signature format unsupported** are separate results.
- Faulty, untrusted, revoked and time-invalid certificates have distinct status values. The original Windows return code appears in hexadecimal.

### Moving files and reporting results

[FileScope](docs/FILESCOPE.md#move-files-by-signature-result) can move files to a status subfolder of their original directory. [DuplicateFinder](docs/DUPLICATEFINDER.md#cleanup) sends confirmed copies to the Windows Recycle Bin. Both report the outcome for each file. After an interruption, check the report before starting another job.

#### File locks and volume boundaries

An editor or virus scanner may allow reading but block a move. Both apps report the affected path and continue without an automatic retry. A rename on the same volume normally moves no file data. A move across volumes can require copying and then deleting the original. If the result is unclear, check the source and the intended destination.

## Architecture

At the center, `FileScope.Contracts` defines the shared data and interfaces. The middle ring separates file analysis (Core), result formatting (Presentation) and WPF controls (UI). The two applications in the outer ring bring these parts together.

<p align="center">
  <a href="docs/ArchitectureLayers.svg"><img src="docs/ArchitectureLayers.svg" width="600" alt="Contracts at the center, surrounded by UI, Presentation and both Core libraries. FileScope.App and DuplicateFinder.App form the outer ring." /></a>
</p>

The only reference within a ring runs from `DuplicateFinder.Core` to `FileScope.Core`. DuplicateFinder reuses FileScope’s checksum and signature services.

| Project or component | Responsibility |
| --- | --- |
| [`FileScope.App`](src/FileScope.App) | WPF windows, grouped command bar with native controls, DataGrid, view models, commands, localization, file picker and drag-and-drop behavior. |
| [`DuplicateFinder.App`](src/DuplicateFinder.App) | WPF windows for choosing search folders, reviewing candidates and duplicate groups, and confirming cleanup. |
| [`FileScope.Contracts`](src/FileScope.Contracts) | Records, enums and interfaces for analysis results, operation journals, appearance, search hits and translated text. No project dependencies. |
| [`FileScope.Presentation`](src/FileScope.Presentation) | Formats checksums, signature codes, catalog results and diagnostics. Evaluates table filters and identifies the field and range of a search hit. |
| [`FileScope.UI`](src/FileScope.UI) | WPF controls and dialogs, Fluent styles, themes, window placement and shutdown, shared translations and language changes. |
| [`FileScope.Core`](src/FileScope.Core) | Models, analysis contract, folder scanning, streaming checksums, strategy factory, file properties, PE headers and Windows signature verification. No WPF dependency. |
| [`DuplicateFinder.Core`](src/DuplicateFinder.Core) | Groups candidates by size, compares file contents and data streams, applies retention priorities and rechecks files before cleanup. |

### Project references

Each arrow points to a direct dependency. Both apps reference UI and Presentation. Each of these libraries references only Contracts.

[![Both apps reference their own Core, FileScope.UI and FileScope.Presentation. DuplicateFinder.Core references FileScope.Core. FileScope.Core, UI and Presentation depend only on FileScope.Contracts.](docs/ProjectDependencies.svg)](docs/ProjectDependencies.svg)

The compiler also sees indirect dependencies. For example, `DuplicateFinder.App` reaches `FileScope.Core` through `DuplicateFinder.Core`. The [test projects and build tools](#verification) are listed separately.

[`WindowPlacement`](src/FileScope.UI/Infrastructure/WindowPlacement.cs) and [`WindowJob`](src/FileScope.UI/Infrastructure/WindowJob.cs) coordinate cancellation and closing in both apps. The apps supply the active job and a callback for saving their settings. Each app handles its own file operations and reports.

**Application services.** Both apps compile the same [AppServices](src/AppServices) sources for file operations, settings, Explorer integration and crash handling. We maintain each workflow once. The code runs inside each app, so AppServices has no separate assembly or node in the diagram.

| Application code | Responsibility |
| --- | --- |
| `FileDetailsLoader` | Waits for the selection to settle before reading file origins. Cancels outdated requests when the selection changes or the panel closes. DuplicateFinder can check hard links at the same time. |
| `JournalRecovery` | Lists interrupted operations, holds a report open while the user reads it and acknowledges it only after confirmation. `FileScope.UI` builds the dialogs from summaries and receipts. |
| `ExplorerMenuSettings` | Compares the registered executable with the current copy using the file system's case rules. Saves Explorer changes together with the app settings. |

For example, a search for `test` in `test2\asdf.txt` matches the folder. Presentation supplies an `ISearchHit` with the path and matching range. UI highlights the range and supplies `ILocalizedStrings` for the tooltip. A language change updates the title without repeating the search.

If you use the libraries directly, replace your `FileScope.Shared` reference with the projects you use, import `FileScope.Contracts` for the shared types and rebuild. `MissingPath.From` is a static extension in `FileScope.Core.Files`. `ZoneIdentifier.Read` now returns a `ZoneIdentifierResult`. Existing settings and operation journals keep their formats.

Hashing also works outside Windows. The native Authenticode inspector then reports `UnsupportedPlatform`.

### Architecture checks

A violation of any of the five rules from [#85](https://github.com/ixylon88/FileScope/issues/85) fails the build. [FileScope.Analyzers](build/FileScope.Analyzers) runs at compile time for all production projects. CI checks that the packages contain neither the analyzer nor Roslyn DLLs.

| Rule | Severity | What Roslyn reports |
| --- | --- | --- |
| `FSARCH001` | **Error** | Code in `FileScope.UI` or `FileScope.Presentation` calls Core methods or passes them as delegates, for example to `Task.Run`. |
| `FSARCH002` | **Error** | A project references a forbidden layer. The check includes indirect references passed to the compiler for the current target. |
| `FSARCH003` | **Error** | A method, constructor or property accessor in `FileScope.Contracts` has an explicit implementation. Optional parameter defaults are allowed. |
| `FSARCH004` | **Error** | Code anywhere in UI or Presentation uses the checked `System.IO` APIs to access files or directories. |
| `FSARCH005` | **Error** | A portable layer references `PresentationCore`, `PresentationFramework` or `System.Xaml`. |

[FileScope.Architecture.Tests](tests/FileScope.Architecture.Tests) checks the rules and their severity. The tests also compare both diagrams with the project files. They check the layers and references within each ring in [ArchitectureLayers.svg](docs/ArchitectureLayers.svg). In [ProjectDependencies.svg](docs/ProjectDependencies.svg) they check project names, target frameworks and direct references. Both guides use the same diagrams.

A full rebuild runs the compiler checks on every production project.

```powershell
dotnet build FileScope.sln -c Release --no-incremental
```

Run `./Verify.ps1` on Windows to include the tests. They also check the compiled library references and which services each app contains.

### Shared services

**Checksums.** `StreamChecksumService` reads blocks of up to 128 KiB and feeds each block to all selected algorithms. FileScope calculates the requested checksums in one pass. DuplicateFinder hashes size candidates and compares contents byte by byte to confirm a match.

**Passing selected files between apps.** DuplicateFinder starts FileScope with a transfer ID. `FileSelectionTransfer` sends the selected paths as JSON over a named pipe restricted to the current Windows user. The paths stay off the command line.

### Operation journal

Both apps use a common operation journal from `FileScope.Core`. Before the first move, each service copies the selection into a private list, writes its source paths to the journal and processes them in the same order. For automatic cleanup, DuplicateFinder also captures the reference copies in that list. The service records the current entry immediately before calling the file system or Recycle Bin and records the result on return. Each write flushes the file buffer. A write error stops the batch before the next file. FileScope also saves the outcome code and the destination reported by the move service for each processed file. Reopening a report displays the reason in the current language. Older skipped entries show the saved source path. An incomplete final line leaves earlier entries valid.

Each job has a separate file under `%LOCALAPPDATA%\FileScope\Operations` or `%LOCALAPPDATA%\DuplicateFinder\Operations`. Exclusive read or write access protects active jobs and open reports from other instances. Searching, hashing and comparing need no journal.

### Keeping the infrastructure simple

Both apps follow the KISS principle. Interfaces separate WPF from domain logic, make analysis methods interchangeable and let tests supply their own services. The source tree contains the full implementation. Neither app requires additional library packages at runtime.

- **Dependencies.** Constructor injection and explicit wiring in `App.OnStartup` make dependencies visible without a DI container or Generic Host.
- **Diagnostics.** Neither app uses a logging framework. Result rows and diagnostic details show analysis errors and optional metadata issues. The Options window reports settings errors. Each problem appears close to the action that caused it.

Automated tests cover known cases and guard against regressions. Runtime logs can help investigate timing problems or machine-specific issues that cannot be reproduced in a test environment. Even extensive testing cannot provide that visibility. Targeted logging can be added when there is a specific diagnostic need.

MVVM separates the view, view model and domain models. Code-behind handles presentation tasks such as the window lifecycle and size restoration, opening Options and About, displaying fixed program information and keeping the selected row visible. About needs no separate view model. Browser calls go through `IExternalLinkService`. The UI uses `INotifyPropertyChanged` and `ICollectionView` for updates and filtering.

Action buttons in both apps bind to `ICommand`. The command's `CanExecute` also controls its keyboard shortcuts. Both apps use the shared `RelayCommand` and `AsyncRelayCommand` classes and built-in WPF commands such as `ApplicationCommands.Help`. Commands that open or close dialogs can live in the window. Selection changes and window events stay with the relevant WPF controls.

The command bar groups native WPF controls styled with Fluent, **without a third-party ribbon control**. The WPF table is `DataGrid`. The `DataGridView` control belongs to Windows Forms.

### Common components

| Project or component | Responsibility |
| --- | --- |
| `IChecksumStrategy` / Factory | Strategy and Factory for incremental hashing. Each file gets fresh strategy instances that are disposed of afterward. |
| `ISignatureInspector` | Replaceable signature verification interface implemented by `WindowsAuthenticodeInspector`. |
| `App.xaml.cs` | Composition root. Constructor injection supplies dependencies without a service locator or DI container. |
| `RelayCommand` / `AsyncRelayCommand` | Command pattern with error handling and protection against concurrent starts during asynchronous execution. |
| `AboutWindow` / `IExternalLinkService` | Program information, version from the app assembly and embedded license. A small replaceable service opens HTTPS project links. UI tests substitute it to avoid launching a browser. |
| `ShortcutsDialog` | Shared localized overview and `ApplicationCommands.Help` binding for the button and F1. Each app contributes its own actions. Both results tables use the same WPF style for row selection and copying with headers. |
| `ColumnOrderEditor` / `ColumnLayoutBehavior` | Both apps use the same column editor in `FileScope.UI` for visibility, order and width controls. Each app supplies its column IDs and availability rules. |
| `IThemeService` / `ThemeService` | WPF-independent theme contract. The implementation coordinates the color palette with the native Fluent `ThemeMode`. |
| `SignatureGroup` | Shared, WPF-independent mapping for stable status codes, localized display and move groups. Distinguishes valid online and cached results. |
| `IFileMoveReportService` / `ReportDialog` | The replaceable service opens the shared report dialog from `FileScope.UI`. FileScope displays selectable report text. DuplicateFinder shows a virtualized list of affected paths. Manual recycling requires explicit confirmation in this dialog. |
| `IFileShellService` / `FileShellService` | Opens files, the application chooser or properties, selects files in Explorer and copies paths. UI tests substitute the service. |
| `StatusBadge` / `StatusToneConverter` | Reusable UI element with text and a color role. A central mapping assigns roles to processing and signature states. The shared control defines corner rounding, spacing and palette. |

Calls such as `AboutWindow.Create(width: 800, height: 640)` and `ShortcutsWindow.Create(height: 600)` can set the initial size in WPF units. Without a saved size, each dimension uses its argument or the XAML default if omitted. Once the user resizes or maximizes a dialog, the saved setting takes precedence the next time. Both apps store About and Keyboard shortcuts separately. The windows respect minimum sizes and the available work area.

The `Width` and `Height` of the root `Window` define the shared initial size for About and each Options window's starting size. [About](src/FileScope.UI/Dialogs/AboutDialog.xaml) · [FileScope options](src/FileScope.App/OptionsWindow.xaml) · [DuplicateFinder options](src/DuplicateFinder.App/OptionsWindow.xaml)

#### Theme switching

The `IThemeService` interface and `AppTheme` are independent of the WPF implementation. This lets presentation tests exercise `OptionsViewModel` with a controlled test service without bringing in WPF. On the UI dispatcher, `ThemeService` replaces only its own palette and updates `Application.ThemeMode` at the same time. Other resources remain in place. Both parts synchronize even on first use without an existing palette. Reapplying an initialized theme creates no new resources.

Both XAML palettes provide the same resource keys. When the palette changes, `DynamicResource` updates existing text and badge colors. The `OptionsViewModel` records the selection when the dialog opens and previews the chosen theme immediately. If saving fails, the dialog stays open with the preview and an error message. You can retry **Save** or choose **Cancel**.

### Language resources

Shared labels such as **Save**, **Cancel** and theme selection live in `src/FileScope.UI/Resources`. Product-specific text lives in `src/FileScope.App/Resources` and `src/DuplicateFinder.App/Resources`. This lets the shared About dialog display a different feature description for each app.

| File | Language |
| --- | --- |
| `Strings.resx` | English, fallback |
| `Strings.de.resx` | German |
| `Strings.zh-Hans.resx` | Simplified Chinese |

The `LocExtension` binds XAML text to `LocalizationService`. Core status and error codes are language-neutral. Existing rows and filter selections update when the language changes. Technical exception messages from the operating system or .NET and original certificate fields stay unchanged. The app starts in the Windows UI language when supported, otherwise in English.

### Native Windows APIs (P/Invoke)

The Windows integration uses C# declarations and P/Invoke calls to native system functions. Nested `Native` classes group imports and memory layouts. Inspector classes convert results into Core models. EXEs and DLLs under analysis are read as data. The required Windows libraries load from `System32`.

| Task | Windows API and system library | Responsible class |
| --- | --- | --- |
| Verify embedded signatures | `WinVerifyTrust` in `wintrust.dll` | `WindowsAuthenticodeInspector` |
| Locate and verify catalog membership | `CryptCATOpen`, `CryptCATEnumerateMember`, `CryptCATAdminCalcHashFromFileHandle2`, `CryptCATAdminEnumCatalogFromHash` and `WinVerifyTrust` in `wintrust.dll` | `WindowsCatalogIndex`, `WindowsAuthenticodeInspector.VerifyMember` |
| Read signers, certificates and timestamp attributes from verification state | `WTHelperProvDataFromStateData`, `WTHelperGetProvSignerFromChain`, `WTHelperGetProvCertFromChain` in `wintrust.dll` | `WindowsAuthenticodeInspector` |
| Save and restore the native file pointer during version and catalog checks | `SetFilePointerEx` in `kernel32.dll` | `WindowsFilePointer` |
| Choose an app, show properties and select a file in Explorer | `SHOpenWithDialog`, `SHObjectProperties`, `SHParseDisplayName`, `SHOpenFolderAndSelectItems` in `shell32.dll` and `CoInitializeEx` / `CoUninitialize` in `ole32.dll` | `FileShellService` in [AppServices/Shell](src/AppServices/Shell) for both apps |

#### Ownership and lifetime of native resources

| Resource | Ownership and cleanup |
| --- | --- |
| `WINTRUST_FILE_INFO`, its UTF-16 path and `WINTRUST_SIGNATURE_SETTINGS` | The `WindowsAuthenticodeInspector` allocates the input blocks. Inside `finally`, `DestroyStructure` cleans up the marshaled path and `FreeHGlobal` releases the allocated blocks. |
| WinTrust state and pointers borrowed from it | Windows owns the signer and certificate structures. After each signature, `WTD_STATEACTION_CLOSE` closes the state even if verification failed. Required values are copied into managed strings, byte arrays and models before closing. |
| Shell item ID list (PIDL) for Explorer | The `SHParseDisplayName` function supplies the memory. In `finally`, `FileShellService` releases it with `Marshal.FreeCoTaskMem` and balances successful COM initialization on the same thread with `CoUninitialize`. |

Since `WINTRUST_FILE_INFO` stores a raw handle value, `GC.KeepAlive(stream)` keeps the managed owner reachable until the native call and cleanup have finished. Another caller could still explicitly call `Dispose` concurrently. The WinTrust state and file handle have independent lifetimes. See [closing WINTRUST_DATA state](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data) and [freeing the GetFileVersionInfoByHandle buffer](https://learn.microsoft.com/en-us/windows/win32/menurc/getfileversioninfobyhandle).

#### Data layout, return values and cancellation

Interop structures use `LayoutKind.Sequential` and default native alignment. Both `DWORD` and Windows `BOOL` remain 32 bits wide. Handles and pointers match the process architecture. Two `DWORD` fields preserve the alignment of `FILETIME`. Tests in `FileScope.Core.Tests` check structure sizes and important field offsets. Before copying version strings, the reader checks pointers and lengths against the returned buffer. For `VerQueryValueW`, string lengths count UTF-16 characters and the translation table length counts bytes. See [VerQueryValueW](https://learn.microsoft.com/en-us/windows/win32/api/winver/nf-winver-verqueryvaluew).

The `WinVerifyTrust` function returns its status directly as a `LONG`. Only `0` indicates success. The code uses neither `GetLastError` nor a general HRESULT success test here. Version and file pointer queries use the BOOL/LastError contract, capturing an error code immediately after a failed call. Expected errors in optional metadata produce diagnostics while calculated hashes remain intact. See [WinVerifyTrust return values](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/nf-wintrust-winverifytrust).

Native verification calls run synchronously. Cancellation is checked at defined boundaries before or after these calls. Windows calls already in progress run to completion. The code uses `finally` blocks to free allocated memory, close verification state and restore the position after version queries.

#### Signature metadata and online revocation checks

The `WINTRUST_SIGNATURE_SETTINGS` structure selects each embedded signature individually. The first check also retrieves the number of additional signatures. Every check has its own WinTrust state. Reading a certificate cannot override a negative verification result. The `AuthenticodeTimestampReader` processes only copied ASN.1 metadata. Windows still makes the trust decision.

Revocation checking stays active in both modes. For `OfflineCache`, the inspector adds `WTD_CACHE_ONLY_URL_RETRIEVAL` (`0x1000`). Online mode omits this flag, allowing Windows to access the network and use still-valid cached data. The provider flags check the chain excluding its root and exclude MD2 and MD4 signatures. See [WINTRUST_DATA provider flags](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data).

#### File context menu and Explorer

Only an explicit **Open** request passes the full path to the default Windows action with `UseShellExecute = true`. **Open with…** invokes the [Windows application chooser](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shopenwithdialog). Both commands first check file availability in the background. Copying paths needs no file access.

Both apps open properties with `SHObjectProperties` (`SHOP_FILEPATH`) on the WPF thread, with the main window as owner. Explorer path resolution and selection run on a COM-initialized background thread. For `SHOpenFolderAndSelectItems`, `cidl = 0` makes the PIDL identify the file to select. Windows opens the parent folder. This avoids building an Explorer command line. Imports use `LibraryImport`, UTF-16 paths and `System32` search paths. The `IntPtr` type fits both x64 and ARM64. See [SHObjectProperties](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shobjectproperties), [SHParseDisplayName](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shparsedisplayname) and [SHOpenFolderAndSelectItems](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shopenfolderandselectitems).

The following table summarizes the contract of each call.

| Call | Use in both apps | Return value and lifetime |
| --- | --- | --- |
| `SHOpenWithDialog` | The main window owns the chooser. `OPENASINFO` holds the UTF-16 path, a null class and `OAIF_EXEC`. | The path stays pinned for the call. A cancelled request produces no error message. |
| `SHObjectProperties` | Borrowed window handle, `SHOP_FILEPATH = 0x2`, full file path and `null` for the default property page. | A nonzero 32-bit Windows `BOOL` means the properties command was invoked successfully. WPF retains ownership of the window handle. |
| `SHParseDisplayName` | Resolves a path to an absolute shell item ID list (PIDL). The binding context is null and the attribute mask is `0`. No attributes are requested. | Returns an `HRESULT`. On success the caller owns the PIDL memory and must release it. |
| `SHOpenFolderAndSelectItems` | Receives the file PIDL, `cidl = 0`, no child item array and flags `0` for normal selection. | Returns an `HRESULT`. The call borrows the PIDL, which must stay valid until it returns. |
| `CoInitializeEx` | Initializes COM on the worker thread with `COINIT_MULTITHREADED = 0` (MTA) and a null reserved parameter. | Both `S_OK = 0` and `S_FALSE = 1` indicate success. Even `S_FALSE` needs a matching `CoUninitialize` call. |
| `CoUninitialize` | Balances successful initialization in `finally` on the same thread. | Returns no value. Runs even if path resolution or selection failed, provided initialization succeeded. |
| `Marshal.FreeCoTaskMem` | Managed call to free COM memory for the PIDL in `finally` before `CoUninitialize`. | Releases the memory and accepts `IntPtr.Zero`. Neither the file nor the Explorer window is closed by this call. |

The entire Explorer request runs in a synchronous `Task.Run` delegate without an internal `await`. COM initialization, path resolution, selection and cleanup therefore stay on one thread. The service returns `false` for any negative `HRESULT`. This includes `RPC_E_CHANGED_MODE` because this request requires a successfully initialized MTA context. Failed initialization is never followed by `CoUninitialize`. The shell imports do not use the `GetLastError` contract. See [CoInitializeEx](https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-coinitializeex) and [CoUninitialize](https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-couninitialize).

A PIDL records the item's shell identity without opening a file handle. Its memory comes from the COM task allocator and is released with `Marshal.FreeCoTaskMem`. These explicit user actions do not reuse the shared analysis handle. The shell may perform additional file accesses. A successful service call confirms the native result. FileScope does not monitor whether the selection stays visible in Explorer or for how long. See [releasing PIDL memory](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-ilfree#remarks) and [Marshal.FreeCoTaskMem](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.marshal.freecotaskmem).

## Development and testing

Both apps use Microsoft analyzers and MSTest. Run the commands below from the repository root.

### Build from source

On Windows, install the exact **.NET SDK** version specified in [`global.json`](global.json). With `rollForward: disable`, a newer version cannot replace the pinned SDK. Other SDKs can stay installed. The first restore may require an internet connection.

Clone the repository or extract the source ZIP. From its root, build the solution and run either application.

```powershell
dotnet build FileScope.sln -c Release
```

| Application | Run with the .NET CLI | Build and run with PowerShell |
| --- | --- | --- |
| FileScope | `dotnet run --project src/FileScope.App -c Release` | `.\Build.ps1 -Application FileScope -Run` |
| DuplicateFinder | `dotnet run --project src/DuplicateFinder.App -c Release` | `.\Build.ps1 -Application DuplicateFinder -Run` |

For Windows on ARM64, append `-Runtime win-arm64` to the PowerShell command. Without `-Application`, `Build.ps1` builds the solution and defaults to FileScope for `-Run` and `-Publish`.

**Visual Studio.** Install the **.NET desktop development** workload, open `FileScope.sln`, select `FileScope.App` or `DuplicateFinder.App` as the startup project and press **F5**.

**Visual Studio Code.** Open `FileScope.code-workspace`. Press **Ctrl+Shift+B** for the default Release build and run the executable from the output directory shown in the terminal.

### VS Code workspace tasks

In `FileScope.code-workspace`, choose **Terminal → Run Task** and search for `Solution:`, `FileScope:` or `DuplicateFinder:`. **Ctrl+Shift+B** builds the entire solution. Each task uses `-Restore` and shows `dotnet restore` as a separate step. The default test task **Solution: Verify** (`.\Verify.ps1 -Restore`) checks both applications. **FileScope: Verify** and **DuplicateFinder: Verify** check the selected app and its dependencies.

| Task after the app name | `FileScope:` | `DuplicateFinder:` |
| --- | --- | --- |
| `Build (Release)` | `.\Build.ps1 -Restore` | `.\Build.ps1 -Restore -Application DuplicateFinder` |
| `Run (win-x64)` | — | `.\Build.ps1 -Restore -Application DuplicateFinder -Run -Runtime win-x64` |
| `Verify` | `.\Verify.ps1 -Restore -Application FileScope` | `.\Verify.ps1 -Restore -Application DuplicateFinder` |
| `Verify (win-x64)` | `.\Verify.ps1 -Restore -Application FileScope -Runtime win-x64` | `.\Verify.ps1 -Restore -Application DuplicateFinder -Runtime win-x64` |
| `Publish (win-x64)` | `.\Build.ps1 -Restore -Publish -Runtime win-x64` | `.\Build.ps1 -Restore -Application DuplicateFinder -Publish -Runtime win-x64` |
| `Publish self-contained (win-x64)` | `.\Build.ps1 -Restore -Publish -Runtime win-x64 -SelfContained` | `.\Build.ps1 -Restore -Application DuplicateFinder -Publish -Runtime win-x64 -SelfContained` |

Each task with `win-x64` in its name also has a `win-arm64` variant. Tasks launch Windows PowerShell in the repository. You can also run the scripts from a PowerShell 7 terminal. The `dotnet` command must be able to find the SDK pinned in `global.json`. Use `-NoColor` or `NO_COLOR` to disable script colors.

### GitHub CI

The **CI** workflow checks pushes and pull requests targeting `dev`, `main` and `master`.
You can also start it manually under **Actions → CI → Run workflow**.
Both Windows x64 and Windows ARM64 run `Verify.ps1`, including native checks and WPF tests.
The workflow uses the SDK specified in `global.json`.

CI builds each of the eight Release ZIPs twice in different checkout directories. It compares the published files and ZIPs by SHA-256 and checks that the uploaded bytes match. The ZIPs and a separate `FileScope-reproducibility-<runtime>` report for each architecture are available under **Artifacts** for seven days.

Pull request ZIP names end in `-PR<number>-<merge commit>-<attempt>.zip`. The comparison reports use the original package names. CI always tests DuplicateFinder in Debug on pushes and pull requests. To download its self-contained Debug packages, start **CI** manually and select `debug_package`.

### Reproducing a build

Use a full Git checkout with the same commit, version tags, SDK, dependencies and diagnostic setting. The comparison builds both applications with and without the runtime from the committed `HEAD`. It writes verified ZIPs and checksums to `artifacts/packages/`. To match a CI preview or release candidate, set `$env:FileScopeCrashDiagnostics = 'true'` first. Stable releases use the default setting of `false`.

```powershell
.\scripts\Test-ReproducibleBuild.ps1 -Runtime win-x64
.\scripts\Test-ReproducibleBuild.ps1 -Runtime win-arm64
```

For a single Release ZIP, use `-Package` in place of `-Publish` in the examples below. [Build and release guide (German)](docs/BUILD-RELEASE.md#release-pakete-reproduzieren)

### Windows packages with and without the runtime

Choose an application with `-Application`. The same runtime and packaging options apply to both.

```powershell
.\Build.ps1 -Application FileScope -Publish -Runtime win-x64
.\Build.ps1 -Application DuplicateFinder -Publish -Runtime win-x64
.\Build.ps1 -Application FileScope -Publish -Runtime win-arm64 -SelfContained
.\Build.ps1 -Application DuplicateFinder -Publish -Runtime win-arm64 -SelfContained
```

Both apps publish to `artifacts/publish/<Product>/<Runtime>/`. Without `-Application`, an example path is `artifacts/publish/FileScope/win-x64/`. With `-Application DuplicateFinder`, it is `artifacts/publish/DuplicateFinder/win-x64/`. With `-SelfContained`, the last directory is named something like `win-x64_self-contained`. Each publish clears only its own output directory. Distribute the **entire** directory, including the `de` and `zh-Hans` language resources. Without `-SelfContained`, the script explicitly publishes a framework-dependent build. The target computer needs the matching **.NET 10 Desktop Runtime**. Use `-SelfContained` to bundle the runtime. Both variants disable trimming.

For self-contained builds, the script sets `TargetLatestRuntimePatch=true` to bundle the runtime patch version known to the pinned SDK. It does not search online for a newer version. Update the SDK deliberately in `global.json` and verify the change. The build guide covers the SDK and runtime, [tag-based releases](docs/BUILD-RELEASE.md#tagbasierte-releases) and the planned WiX installer.

You can run `Build.ps1 -Publish -Runtime win-arm64` on Windows x64. **Running** the result requires a compatible Windows system. After publishing, `-Run` starts the generated `FileScope.App.exe` or `DuplicateFinder.App.exe`. After a regular build, it launches the selected application from its build directory. For solution builds, the script maps `-Runtime` to the matching `Platform` and passes no runtime identifier (RID) to `dotnet build FileScope.sln`. The platform keeps output directories separate, for example `src/FileScope.App/bin/Arm64/Release/net10.0-windows`. Using the same platform without a RID lets `-Run` locate that build. Only project-level publish and architecture-specific test commands receive `--runtime`. Without `-Runtime`, Verify uses `Any CPU` for the solution build.

**Supported platforms** include Windows x64 and Windows ARM64. The ARM64 version has been tested successfully on Windows 11 in Parallels Desktop. The runtime parameter can also select other target architectures.

### Verification

```powershell
.\Verify.ps1
.\Verify.ps1 -Runtime win-x64
.\Verify.ps1 -Runtime win-arm64
```

By default, `Verify.ps1` builds the whole solution and runs all six MSTest projects on Windows. The `-Application FileScope` option runs the FileScope core, relevant presentation and FileScope UI tests. The `-Application DuplicateFinder` option runs both core suites, the shared and DuplicateFinder presentation tests and the DuplicateFinder UI tests. Every run includes the architecture tests and the shared PowerShell checks. ARM64 tests require Windows on ARM64. TRX reports are available under `artifacts/test-results/<Run-ID>` and as CI artifacts even when tests fail.

In **Visual Studio**, you can run and debug individual C# tests
in **Test Explorer**. On Windows, you can also run the entire C# suite
directly from the command line.

```powershell
dotnet test --solution FileScope.sln -c Release
```

**MSTest** integrates with Visual Studio and the command line, offers native
STA support on Windows and centralizes tool configuration through
`MSTest.Sdk`. The build guide explains
[why the project uses its own WPF test host](docs/BUILD-RELEASE.md#mstest-in-visual-studio-und-konsole)
and what the host does.

UI tests load real WPF XAML and use the actual view models, bindings
and an STA dispatcher. Injected test services supply controlled analysis
results and dialog responses. These tests cover cancellation, language
and theme changes, context menus, the Options dialog and column display.
Each test can run independently. The host closes any remaining windows
even after a failure.

Static MSTest checks also verify translation keys and placeholders,
theme resources, column mappings and the splash image without opening
a WPF window. They run with the presentation tests and no longer require Python.
The guide to [build, consistency and behavior tests](docs/BUILD-RELEASE.md#build-konsistenz-und-verhalten)
explains the responsibilities of each check.

Since the move to MSTest, the C# totals count **test cases including
data rows**. One case may contain several assertions, so the previous
assertion counts are not directly comparable.
The six MSTest projects have the following direct project references.

| Test project | Direct references | Test cases |
| --- | --- | ---: |
| `FileScope.Architecture.Tests` | `FileScope.Analyzers` | 58 |
| `FileScope.Core.Tests` | `FileScope.Core` | 70 |
| `FileScope.Presentation.Tests` | `FileScope.Core`, `FileScope.Presentation` | 68 |
| `FileScope.Ui.Tests` | `FileScope.App`, `ExplorerSelectionHost` | 88 |
| `DuplicateFinder.Tests` | `DuplicateFinder.Core`, `FileScope.Presentation` | 138 |
| `DuplicateFinder.Ui.Tests` | `DuplicateFinder.App` | 150 |

The four Core tests interrupt individual transfers. The [WPF process tests](tests/FileScope.Ui.Tests/JobProcess.cs) also start each application in a separate test host with isolated files, settings and journals. The parent waits for a signal before terminating its child. It checks the files and journal, puts a new file at a vacated path and restarts the app twice. Deferring the report must preserve it. Acknowledging it must leave the other job intact. Neither action may repeat a transfer. Interrupting a read-only job must produce no report.

[`ExplorerSelectionHost`](tests/ExplorerSelectionHost) receives Explorer selections in a separate process. CI builds [`CrashProbe`](tests/CrashProbe) separately to test crash handling in the published applications.

For the cases covered by each project, see the [FileScope](docs/FILESCOPE.md#test-coverage) and [DuplicateFinder](docs/DUPLICATEFINDER.md#test-coverage) guides.

**PowerShell scripts.** The checks cover VS Code tasks, application selection, separate publish directories, Release packaging, stopping on errors, colors, paths and shared test settings.

The suite contains **572 C# test cases**. Three additional tests for write failures while saving minidumps bring diagnostic builds to **575**. Tests for both apps also cover changes to a selection after submission and moves that take place without a confirmation from the file system. See the [validation log](VALIDATION.md) for execution results and platform-specific cases.

The counts are updated when tests change. For platforms, optional sample
files and setup, see
[`docs/BUILD-RELEASE.md`](docs/BUILD-RELEASE.md#mstest-in-visual-studio-und-konsole).
The detailed execution record is in [`VALIDATION.md`](VALIDATION.md).
You can still run `tests/ScriptChecks.ps1` separately without an SDK.

**Optional sample files.** The following tests use files you supply.
You can configure the same files for Visual Studio Test Explorer and
`dotnet test`. The guide covers the parameter mapping and setup under
[optional files and shared settings](docs/BUILD-RELEASE.md#optionale-beispieldateien-und-gemeinsame-einstellungen).
Without these parameters, both tests are explicitly skipped.
The guide also explains [test output and skip messages](docs/BUILD-RELEASE.md#übersprungene-tests-und-visual-studio-meldungen)
in Visual Studio.

#### Signature

Supply a known file with an embedded Authenticode signature.

```powershell
.\Verify.ps1 -SignedFile 'C:\Pfad\zur\signierten-datei.exe'
```

The optional test reads this file to check that signer metadata and the native return code are available. It never changes or runs the file. The test makes no blanket trust assumption because trust depends on the machine, root certificates and revocation data.

The matching parameter in the `.runsettings` file is also called `SignedFile`.

#### Version

On Windows, `Verify.ps1` compares the handle-based query with `FileVersionInfo`, covering language, PE/NE resources and missing version data. Tests deliberately use a nonexistent filename to detect silent path fallback. They verify both file positions and the next read. You can also supply your own files.

```powershell
.\Verify.ps1 -VersionFile "D:\Testdateien\VBRUN300.DLL", "D:\Testdateien\DMSGEW.EXE"
```

The `-VersionFile` script parameter corresponds to `VersionFiles` in the
`.runsettings` file, where paths are stored as a JSON array.

For the actual results for the supplied version, see [`VALIDATION.md`](VALIDATION.md).

### Code style

The `.editorconfig` file groups settings by topic and rule ID, with a short comment for each setting. See [settings and explanations side by side](docs/EDITORCONFIG.md). Narrower test exceptions are in `tests/.editorconfig`.

## Diagnostics

### If an app closes unexpectedly

Regular CI builds, including the `Release` configuration, and prereleases such as `v1.2.3-rc.1` write a text report and a Windows minidump on an unhandled exception. FileScope uses `%LOCALAPPDATA%\FileScope\CrashReports` and DuplicateFinder uses `%LOCALAPPDATA%\DuplicateFinder\CrashReports`. If a write fails, the app tries the same subdirectory under `%TEMP%`. If the report fits in the first location and the dump only in the second, the dialog shows both paths. These files stay local and may contain file paths.

**Reading your first dump**

1. Open the text report from the error dialog. Below the app version and Windows thread ID, look for the exception, inner exceptions and .NET call stack. The first FileScope or DuplicateFinder entry often identifies the function involved.
2. In WinDbg, press **Ctrl+D** to open the `.dmp` named in the dialog. Copy the command following `WinDbg:` in the text report into the command window. It shows the native call stack for the reported thread. Use `~` to list the other threads.
3. Compare the two views. The dump captures the process during error handling. The thread may already be waiting for the dump writer. The .NET stack in the report shows where the exception originated. Keep both files and the corresponding CI package together for later analysis.

[Opening dumps in WinDbg](https://learn.microsoft.com/windows-hardware/drivers/debugger/opening-a-crash-dump-file-using-windbg) · [Thread IDs](https://learn.microsoft.com/windows-hardware/drivers/debuggercmds/thread-syntax) · [Call stacks](https://learn.microsoft.com/windows-hardware/drivers/debuggercmds/k--kb--kc--kd--kp--kp--kv--display-stack-backtrace-)

Final releases such as `v1.2.3` and local builds with default settings display only the error message. Both apps use read access during analysis. At the time of a crash, previously confirmed moves or Recycle Bin operations may be partially complete, and unsaved results may be lost.

### If the window stops responding

Before ending the process, open **Task Manager → Details**, right-click `FileScope.App.exe` or `DuplicateFinder.App.exe` and choose **Create memory dump file**. Task Manager displays the location. The dump captures thread stacks at the time of the hang and may include paths to the files being analyzed. Keep it private. [Microsoft Learn](https://learn.microsoft.com/windows-hardware/drivers/debugger/task-manager-live-dump#create-a-memory-dump-for-a-user-mode-process)

## Technical references

- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
- [WPF in .NET 10](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net100)
- [Fluent theme and ThemeMode](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net90)
- [Multiple signatures with WINTRUST_SIGNATURE_SETTINGS](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_signature_settings)
- [Authenticode timestamps](https://learn.microsoft.com/en-us/windows/win32/seccrypto/time-stamping-authenticode-signatures)
- [WinVerifyTrust](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/nf-wintrust-winverifytrust)
- [WINTRUST_DATA and offline flags](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data)
- [WINTRUST_FILE_INFO and the file handle](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_file_info)
- [VS Code workspace tasks](https://code.visualstudio.com/docs/editing/workspaces/multi-root-workspaces)
