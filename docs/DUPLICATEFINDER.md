# DuplicateFinder

**English** · [Deutsch](DUPLICATEFINDER.de.md) · [Project overview](../README.md) · [FileScope](FILESCOPE.md)

DuplicateFinder finds byte-for-byte copies across search folders you choose. Assign each folder a **retention priority**. Higher values favor keeping its files. If a file belongs to several configured folders, the deepest matching folder sets its priority regardless of list order.

For example, if `Archiv` has priority 10 and `Archiv\Fotos` has priority 3, files under `Archiv\Fotos\2025` also get 3. If one of those files matches a file directly in `Archiv`, automatic cleanup keeps the archive copy. Reversing the priorities protects the copy in `Fotos`. DuplicateFinder scans the shared subtree once. If a subfolder was temporarily unreadable, the second search root can retry it while skipping fully scanned neighboring directories.

## Getting started

In Visual Studio, set `DuplicateFinder.App` as the startup project. In VS Code, open `FileScope.code-workspace` and choose **Terminal → Run Task**. Select **DuplicateFinder: Run (win-x64)** or **DuplicateFinder: Run (win-arm64)** to match Windows. You can also run the scripts directly from the repository root.

```powershell
.\Build.ps1 -Application DuplicateFinder -Run -Runtime win-x64
.\Verify.ps1 -Application DuplicateFinder
```

For ARM64, start the app with `-Runtime win-arm64`. Without `-Runtime`, Verify uses the SDK host architecture. [Build, test and publish tasks](../README.md#vs-code-workspace-tasks)

Choose **Options → Search folders → Add folders…**. New folders start with equal priority at 0. Double-click a priority to edit it. For example, assign 10 to the archive and 1 to Downloads. Choose **Save**, then **Scan folders** or press **F5** to start. **Ctrl+F** focuses the table filter. It searches paths, checksums and publishers, among other fields.

DuplicateFinder stores folders and priorities in `%LOCALAPPDATA%\DuplicateFinder\search-roots.json`. On upgrade, it migrates the existing list from `settings.json`. Invalid entries are skipped individually. Disconnected network drives and external storage stay in the list.

If the general settings file contains an unreadable value, DuplicateFinder uses the default for that setting. Other options and separately stored search folders remain intact. Saving a window size later also preserves independent changes made in other windows.

After an interrupted save involving both files, DuplicateFinder restores the previous settings and folders from `settings.json.undo`. If the recovery file is damaged, the app loads the readable settings and folders, preserves the damaged file as `settings.json.undo.damaged-….bak` and shows its path in the main window.

Under **Options → Settings → File Explorer context menu**, enable or disable **Check in DuplicateFinder** for the current Windows account. The tab displays the path used by Explorer. After moving the app or switching between copies, choose **Use this copy for Explorer** and **Save** to register the running copy. The command opens all selected files and folders together in a new window. DuplicateFinder scans selected folders recursively. For individually selected files it includes only those files. Selecting a folder and one of its files counts the file once and uses its directory entry's file ID if available. For individual files, DuplicateFinder reads their common parent directory up to the last requested name. Only selected files enter analysis. A single file without a directory-provided ID remains visible, and manual recycling still requires confirmed identity. All startup items have the same priority. On Windows 11, the command is under **Show more options**.

Choose **Scan startup items** or press **F5** to repeat the Explorer selection. **Options → Startup items** shows the supplied paths in a read-only table. **Use saved search folders** opens the saved folder list and its priorities for editing. **Save** switches to those folders and clears the previous results. **Cancel** keeps the startup items and their results. After switching, choose **Scan folders** or press **F5** to begin the next scan.

## Results and controls

Under **Options → Search folders → File size when scanning**, set a minimum or maximum size for the main data stream. Both fields start empty, accepting all sizes. Each bound is optional and inclusive. **From 200 kB to 1.5 MB** includes 200,000 through 1,500,000 bytes. **To 0 B** finds only empty main streams. Each field accepts B, kB, MB and GB (1 kB = 1,000 bytes).

During **Finding files**, the status bar shows the current path and counts file entries seen across all search folders. The progress bar is indeterminate. Once directory enumeration finishes, DuplicateFinder checks files of equal size. If every size is unique, the scan ends here.

The **Candidate overview** opens automatically when the size check finds at least two candidates with exactly the same byte count. Each expandable header gives the common size, for example **22.12 MB (22,123,455 bytes)**. Rows show full paths. DuplicateFinder sorts size groups and prepares rows in the background. Opening the overview during preparation displays a waiting message until the list is complete. After the scan, confirmed matches show the number of their duplicate group in the main window. One size group can contain multiple duplicate groups or none at all. Main window group headers also show the common size.

The report window closes at the end of the scan by default. The **Close this window when the scan finishes** checkbox saves your preference. The overview has its own taskbar entry with the DuplicateFinder icon. **Candidate overview** beside the group actions brings the existing window forward and restores its previous size if minimized. After closing the report, use the same button to reopen it. Canceling a scan leaves the last completed scan's results and report available.

The left side of the status bar shows progress for the current step. For example, **Checksums (853 files)** covers all 853 files with a same-size counterpart. Progress includes completed files and the fraction of the current file already read. Signature and catalog membership checks count files in byte-confirmed groups. Catalog indexing counts catalog files to process. The number in parentheses stays fixed during each step.

During **Grouping checksums**, the bar shows the fraction of entries already assigned. During **Comparing bytes**, the first file in each equal-hash group serves as the reference. The bar advances as blocks of each additional file are compared and spans all hash groups. After inspecting confirmed matches, **Comparing named streams** tracks named NTFS streams. Both comparisons use bytes already being read. The tooltip shows the current path, and the taskbar mirrors the bar. After completion or cancellation, the status text returns to the left edge.

In Debug builds, each message begins with a language-independent code. Search the source for `ScanStage.Hash` to find checksum calculation, `ScanStage.Search` for directory enumeration, `ScanStage.OpenHashCandidate` for checks on open and `ScanStage.Compare` for byte comparison. Run locally with `.\Build.ps1 -Application DuplicateFinder -Configuration Debug -Run`. Windows verification runs for development branches and pull requests include the `DuplicateFinder-win-x64-debug` and `DuplicateFinder-win-arm64-debug` packages.

The size range applies before hashing, signature verification and binary comparison. Even **All scanned files** during cleanup includes only files in that range. After changing the limits, press **F5** to rescan. You can change the table filter at any time afterward. With catalog lookup enabled, DuplicateFinder remembers paths to `.cat` files outside the size range. It opens them only when the first duplicate group is confirmed byte for byte. This lets a small catalog supply signature information for a large file.

The collapsible menu groups commands under **Scan and cleanup**, **Results table** and **Options and help**. Both apps share light and dark themes, a filterable table, a details panel and a status bar.

Press **F1** or choose **Keyboard shortcuts** to open the shared overview. **Esc** or **Enter** closes it. It also lists DuplicateFinder's **F5** scan command and **Ctrl+F** filter shortcut. [Shared table shortcuts](../README.md#keyboard-shortcuts)

In the main window, **Esc** or **Cancel** stops the job and lets you continue working. **Alt+F4** or **×** cancels the job and closes DuplicateFinder automatically. One request is enough. During cleanup, an active transfer may finish. Remaining items stay in place and the pending report appears at the next launch.

Under **Options → Settings → Factory defaults**, choose **Restore factory defaults…** and confirm to reset all saved DuplicateFinder settings. These include search folders and priorities, analysis options, the FileScope path and window sizes. The Options window closes after a successful reset.

Theme selection is at the top right of Options, with **Hash display** below on the left and **Language** on the right. All three preview changes immediately. The hash format applies to existing and future checksums and certificate thumbprints. Choose uppercase hex, lowercase hex, colon-separated hex, Base64 or Base64url. The table and copyable details use the selected format. **Save** applies the preview. **Cancel** and the window close button restore the previous display.

**Options → Column order** lists all twelve result columns. Use the checkboxes to choose which ones to show. **File name** stays visible because it contains the file checkboxes. You can move it like any other column. Select a column label and use the move buttons to position it, even while it is hidden. Show it again to see it at that position. You can also drag a header in the table. DuplicateFinder saves header moves immediately.

The table previews changes while you edit. **Save** keeps the layout. **Cancel** restores the previous order, visibility and widths. **Reset column order** leaves the visibility choices intact. Restoring factory settings shows all columns in their original order. The **Path** column fits the full path by default. Turn off automatic path sizing to keep a manual path width when you choose **Fit column widths**. The other columns adjust to their headers and visible contents.

Changing the layout preserves selected rows, file checkboxes and duplicate groups. Hidden values remain available for analysis and filtering. For example, typing a folder name still finds files in that folder when **Path** is hidden.

For invalid input, the footer explains the problem and focus moves to the affected field. If writing the settings fails, the dialog stays open with all entries intact. Retry **Save** or choose **Cancel** to undo the preview.

The main window, Options, About and Keyboard shortcuts remember their normal size and maximized state independently. About and Keyboard shortcuts use their initial size until first resized or maximized. A window closed while minimized reopens in its last visible state. **Options** is disabled during scans and Recycle Bin operations.

After a 200 ms pause in typing, DuplicateFinder filters results in the background. Further input cancels the active search. **Clean up** becomes available again once the latest results appear. Search finds checksums in unseparated hex and in the selected display format. Partial values work. Base64 and Base64url matches are case-sensitive.

A funnel and an accent outline remain visible while a text filter is active. Choose which rows to show next to **Filter**. In a narrow window, open the arrow next to **Matches** or **Groups** for the same choices.

- **Matches only** shows files that meet all active filters at once. This is the default on first use.
- **Whole groups** also shows the other copies in a confirmed duplicate group when one file matches. A small arrow before the file name identifies these comparison copies. The same file must match the query, signature status and result type. Single files are always evaluated individually.

The choice also applies to **All files** and **Diagnostics**. It survives changes to the result type, filter resets and restarts. No new scan is needed.

For example, suppose `Gruppe.txt` exists in Archiv, Backup and Downloads. Only the Downloads copy is checked. In the view for groups with checked files, searching for `Archiv\Gruppe.txt` with **Matches only** shows the Archiv copy and reports one check outside the view. **Whole groups** shows all three copies with the original check in Downloads.

**Why can `test` find `asdf.txt`?** DuplicateFinder searches the full path, including folder names. Suppose two copies named `test.txt` have priority 1 and a third copy, `test2\asdf.txt`, has priority 0. All three files match `test` directly. The third has a folder icon in the accent color because its folder name matches. The arrow marks only copies added for comparison.

Hover over the colored icon to see the field and the underlined match in a tooltip. **F1 → Quick guide** explains the icons in DuplicateFinder. [Table of search fields and icons](../README.md#what-does-the-text-filter-search)

In this example, 3 of 12 files belong to the group. No files are checked in the different-priorities view. In the checked-files view, only `asdf.txt` is checked.

| Duplicate groups | Search | Matches only | Whole groups |
| --- | --- | --- | --- |
| Different priorities | `test` | All three | All three, no arrows |
| Different priorities | `asdf` | Only `asdf.txt` | All three, arrows on both `test.txt` copies |
| With checked files | `test` | All three | All three, no arrows |
| With checked files | `asdf` | Only `asdf.txt` | All three, arrows on both `test.txt` copies |

Try `test.txt` to match just the two file names in this example. In **Matches only**, the check on `asdf.txt` stays active outside the view. In **Whole groups**, `asdf.txt` appears with an arrow and its check intact.

The **Diagnostics** filter includes files with catalog status `1D` (incomplete lookup). A completed lookup without a match (`1C`) is a regular result. If Windows or .NET reports a missing file or path, DuplicateFinder displays the reason in the application language. Other technical messages may use the provider's language.

**Reset filters** clears the search and resets the result and signature filters to All. Checked files and scan size limits stay unchanged. **Signature status** can cover the primary embedded signature, catalog matches or both. The catalog column shows a colored badge for each distinct code. If a file has `12` and `17`, either code finds it. [Combined filters, hexadecimal codes and colors](../README.md#filter-by-signature-status)

**About DuplicateFinder** shows the DF icon, running version, an explanation of duplicate detection and the full MIT license. The repository link opens the joint project. [Source PNG for the DF icon](DuplicateFinder.png)

Click a group header to expand or collapse it. The arrow points down when collapsed and up when expanded. It stays centered in the visible table area as you scroll horizontally.

In the middle of the menu, **Expand all** and **Collapse all** affect every duplicate group matching the current filter, including off-screen groups. Use its header to toggle **Files without a confirmed duplicate** separately. Expanding and collapsing preserves all checks. Choose **Results → Duplicate groups** to hide single files. A new scan starts with collapsed groups.

Two more views use the last scan directly. Switching views preserves checkboxes and expansion states.

- **Duplicate groups with different priorities** shows groups containing at least two priorities. With 10, 10 and 1, all three copies appear initially. Moving the copy with priority 1 hides this group from the view. Both copies with priority 10 remain under **Duplicate groups**.
- **Duplicate groups with checked files** includes any group with at least one check, even when the checked copy itself does not match the search. Clearing the final check hides the group. The status bar counts checks outside this view. **Move to Recycle Bin** still includes every checked file, including single files and hidden results.

Copies within a group appear in descending priority order. The table and details show **Date modified** in UTC to the second, such as `17:42:00 UTC`. With exactly one row selected, the **Selected file · full details / copy** header shows its full path. Only when you expand the details does DuplicateFinder check in the background for additional hard links to a single file with a known ID. A successful check lasts for the current scan. After a temporary read error, expanding again retries the check. You can select text such as a checksum or catalog path and copy it with **Ctrl+C**.

Use **↑** and **↓** to move through group headers and the file rows of expanded groups. From the first row, **↑** goes to its own header. From the last row, **↓** goes to the next group header. **Space** expands or collapses the focused group.

In the table, **Shift+Up/Down** extends the selection. **Ctrl+A** selects all files in the filtered view, including collapsed groups. **Ctrl+C** copies selected rows with column headers. These shortcuts and row selection with **Ctrl+click** or **Shift+click** leave recycling checkboxes unchanged.

Click a file row or its checkbox to toggle the check for recycling. Press **Space** in the current row to do the same. If the group disappears from **Duplicate groups with checked files**, focus moves to the next group header. At the end of the list it moves to the previous header. If the view is empty, it returns to **Results**.

**Check all files** and **Uncheck all files** under **Results table** apply to every file in the current session, including filtered-out files and files in collapsed groups. **Check all files** also checks single files and every copy with the highest priority. Moving checked files requires a separate **Move to Recycle Bin…** command and confirmation.

If the selected row stays visible, its details stay open. During scans and recycling, existing results remain available for viewing, scrolling and copying. The checkboxes become editable again when the job finishes.

**Right-click**, **Shift+F10** or the **Menu key** opens a file row's context menu. With exactly one selected row, **Properties** opens the Windows properties dialog and **Show in Explorer** selects the file in its parent folder. Right-clicking within a multi-selection keeps that selection. Right-clicking another file selects it alone.

**Open** uses the default Windows action for the selected file. This can start a program if the file is executable. **Open with…** displays the Windows application chooser. Both require exactly one selected row.

**Copy file path** puts one full path per line on the clipboard. **Copy folder path** lists each distinct folder path once. Both work even if a drive is disconnected. Opening and copying use the selected rows and leave the recycling check marks unchanged.

Under **Options → Settings → DuplicateFinder context menu → Row spacing**, choose **Standard**, **Large** or **Extra large**. The added height is clickable and the font size stays the same. Each app saves its own choice.

**Analyze in FileScope** opens a new FileScope window and analyzes the files from the selected rows using FileScope's saved analysis options. Use **Ctrl+click** to pass individual rows from several groups together. If `FileScope.App.exe` is in another directory, DuplicateFinder asks for the executable on first use and remembers its path. You can change it under **Options → Analysis → Open FileScope from the context menu → Set FileScope path…**. The full path appears below the button. Choose **Save** to apply it. Both programs must support the transfer. [FileScope analysis options](FILESCOPE.md#using-filescope)

**Remove from this session** removes the selected rows from the current comparison. To select files from different groups, use **Ctrl+click**. Right-click one of the selected rows or press **Shift+F10**, choose the command and press **Enter**. A checked file outside the selection stays in the comparison. The files on disk stay where they are.

DuplicateFinder updates the filters, counts and cleanup suggestions. An excluded file can no longer serve as a copy to keep. If a group has one file left, it appears under **Files without a confirmed duplicate**. The status bar shows how many paths you removed. Resetting the filters keeps these exclusions. The candidate overview still describes the original scan.

The exclusions apply only to this comparison. Complete another scan with **F5** to include these paths again. Cancelling that scan keeps your previous results and exclusions.

**Move to Recycle Bin**, like the button of the same name, shows all checked files for confirmation, even if a filter hides some. The menu commands are disabled during scanning or recycling.

### If the window stops responding

The shared guide explains how to capture DuplicateFinder's state before ending the process. [Create a memory dump in Task Manager](../README.md#if-the-window-stops-responding)

## How duplicate detection works

1. **Collect files.** DuplicateFinder enumerates search folders in priority order. Directory entries provide size and modification time. If the file system supplies file IDs, the app can combine multiple hard links during enumeration. The scan never opens ordinary files individually if their size is unique or outside the selected range.
2. **Group by size.** For repeated sizes, DuplicateFinder rechecks each candidate's size, file ID and link count. Files with unique sizes retain blank checksum fields. During each checksum calculation, a second, independently verified file of exactly the same byte count stays open. With several candidates, the next file takes over this role in turn. If only one candidate remains before the first read, content checking is skipped. SHA-256 and any additional selected checksums share a single read pass.
3. **Confirm identical content.** Different SHA-256 values rule out a duplicate. A file can therefore have a hash without a confirmed match. For equal sizes and SHA-256 values, DuplicateFinder compares the main streams byte for byte. Only identical contents form a duplicate group. If a comparison file fails, its row gets a diagnostic and the remaining readable files are still compared.
4. **Inspect duplicates.** For each confirmed group, the app checks NTFS alternate data streams and, if enabled, embedded signatures and catalog membership. It builds the loose catalog index only at the first group. A `.cat` file with a unique size can still provide catalog information for other files. Single files show “0 | Not checked” for signature status.

## Adjust subfolder priorities after a scan

After scanning the folders from **Options**, open **Priorities…** above **Clean up…**. The expandable tree uses the paths still in this comparison, including rows hidden by filters. It never enumerates the disk again. Each search folder starts its own branch. The count beside a folder includes all files in duplicate groups in its subtree. Clear **Only folders with duplicates** to include branches with single files. Empty folders and files excluded from this session are absent. A comparison started from Explorer keeps its original equal priorities.

Select a subfolder or double-click its priority. Enter a whole number to set an explicit value, shown in bold in the accent color. **Restore inheritance** or an empty field restores the nearest ancestor's priority. Zero is an explicit value. If only a search folder's priority changes in Options, the current comparison updates in place.

| Folder under Pictures | Source | Before | After changing Pictures to 8 |
| --- | --- | ---: | ---: |
| Pictures | Options | 5 | 8 |
| Family | Inherited from Pictures | 5 | 8 |
| Family\Trip | Explicit | 10 | 10 |
| Family\Trip\Italy | Inherited from Trip | 10 | 10 |
| Imports | Explicit, even though it initially matched Pictures | 5 | 5 |

The preview uses the current cleanup rule across **all** remaining results. It compares proposed file and group counts and the total size of the proposed files. Moving files to the Recycle Bin does not immediately free this space. **Apply** updates the table, priority filter and cleanup plan. Files and check marks stay untouched. **Cancel** discards the draft.

- **Save as…** writes a separate JSON profile immediately. **Load…** replaces the draft. The last file path appears beside the profile controls. **Show in Explorer** selects that file.
- **Remember priorities for future scans** saves the explicit values on Apply in `%LOCALAPPDATA%\DuplicateFinder\folder-priorities.json`. With this option off, edits apply until the next successful scan. Disabling reuse leaves the previous automatic profile available for manual loading.
- Profiles contain exact subfolder paths and priorities. Search folders and inherited values stay separate. Unmatched entries remain inactive until the path reappears. Check the preview when reusing drive letters for different disks.

## Cleanup

In **Scan and cleanup**, the rounded **Match for cleanup** group contains the two comparison rules, **Priorities…** and **Clean up…**. **Move to Recycle Bin…** sits to the right of the group and uses the checked files, regardless of the rule.

You can change the rule even after a scan. DuplicateFinder remembers your choice. Group numbers, variants and verification results in the table stay unchanged.

| Rule | Which copies qualify as matches for cleanup? |
| --- | --- |
| **All streams** (default) | Main contents must match, and all named streams must match in both name and complete contents. Files with incomplete checks are skipped. |
| **Main stream only** | A byte-for-byte match of the main stream is sufficient. **The entire file moves to the Recycle Bin**, even if alternate streams are missing, different or unreadable. |

**F1 → Quick guide → Cleanup** illustrates the difference with a PDF containing origin information. Choose **Clean up** to see the selected rule and the numbers of proposed files and affected groups for each scope.

| Dialog choice | Which files are considered? |
| --- | --- |
| **Only displayed files** | All rows in the filtered view, including additional comparison copies, rows off screen and rows in collapsed groups. The dialog shows the number of comparison copies. |
| **All scanned files** | All files in this scan, including rows hidden by the table filter. |

Both scopes use the same retention policy. DuplicateFinder finds the highest priority among all copies that match under the selected rule. Every copy with that priority stays in place, even when several tie or a filter hides them. Cleanup starts at the lowest priority and requires no checked rows.

For example, a group has four identical files. Two are in Archive (priority 30), one in Backup (20) and one in Downloads (10). With a path filter for Downloads, **Only displayed files** includes the one copy in Downloads. **All scanned files** includes the copies in Downloads and Backup. Both archive copies remain in either case.

**Move to Recycle Bin** becomes available when at least one file is checked. The confirmation dialog lists every checked path. You can manually remove single files and files with the highest priority. For a single file, DuplicateFinder compares the file ID, size and change data from its directory entry with the current file. A listed single file stays in place if the provider supplied no directory file ID. If the selection covers every known copy of a stream variant, the dialog warns you. Until the next scan, missing or demonstrably replaced files and files sent to the Recycle Bin without confirmation do not count as surviving copies for this warning. This includes hidden rows and missing reference copies.

Both actions use only the Windows Recycle Bin. The report explains failed prechecks. If Windows does not confirm a handoff, the file shows **Outcome unclear**. After a move, DuplicateFinder updates the affected rows and groups. A group reduced to one file moves to the single files section. Other groups keep their expansion state and selection. File details also show the reason for any failure. If the intended reference copy can no longer be opened with its verified ID and change data during cleanup, DuplicateFinder tries another matching copy with the same high priority under the same rule. Before moving a file it checks both identities and compares the main contents again byte for byte. **All streams** also checks the list and contents of all named streams. If comparison fails or no protected copy is available, the candidate stays in place. Hard links to the same file count once and are excluded from automatic cleanup. Scanning skips directory links.

When Windows reports a lock, DuplicateFinder adds no delay and does not automatically retry the Recycle Bin handoff. It reports the path of a locked or unverifiable file and can continue with the rest of the batch. Each confirmation covers one file and requires Windows to return its Recycle Bin item. If the location has no Recycle Bin, the app never requests permanent deletion. **F1 → Quick guide → Moving files** explains this behavior in the app. [Windows Recycle Bin operation](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-itransfersource-recycleitem) · [File locks and volume boundaries](../README.md#file-locks-and-volume-boundaries)

## NTFS alternate data streams and Authenticode

With online revocation enabled, the status bar adds **including online revocation check** during embedded signature and catalog verification. File count and progress stay visible. Windows can also use cached data. DuplicateFinder shows its regular indexing status while building the local catalog index.

With exactly one file selected and its details expanded, the panel also shows stored origin information, including for single files. This read takes place only on selection and is independent of the byte comparison. [Order and meaning of origin fields](../README.md#file-origin-from-zoneidentifier)

A named NTFS stream can hold metadata such as the origin zone (`Zone.Identifier`) or its own data. Within each group with identical main streams, DuplicateFinder therefore compares the names and complete contents of alternate streams. A stream present on only one side counts as a difference. [Microsoft Learn on NTFS streams](https://learn.microsoft.com/en-us/windows/win32/fileio/file-streams)

A group number confirms a byte-for-byte match of main streams. The **Variant** column numbers distinct stream variants consecutively from 1 across the entire scan. Names of files, extensions and folder priorities do not affect comparison. A 0 means no variant was assigned, for example for single files or incomplete checks. Two zeros do not establish a match. Different alternate stream names or lengths establish distinct variants immediately. If names and lengths match, DuplicateFinder compares their contents byte for byte as well.

After an interrupted Recycle Bin operation, the next startup shows confirmed moves, unclear outcomes and skipped or unprocessed files. For **Outcome unclear**, check both the original folder and the Windows Recycle Bin. An inbox lists multiple open jobs by start time, file count and first source path. A single report opens directly. You can defer or dismiss each report separately. Further moves require a new job. [Shared operation journal](../README.md#operation-journal)

The table distinguishes “All data streams identical”, “Main stream identical · named streams differ” and “Main stream identical · named streams incompletely checked”. These labels always describe what the scan found.

A, B and C have priorities 10, 5 and 1 and identical main contents. A and B also have identical alternate streams. C has a different alternate stream. **All streams** proposes only B. **Main stream only** proposes B and C.

Signature verification uses FileScope's embedded signatures, status codes and revocation modes. Optional catalog lookup includes loose `.cat` files in search folders and queries registered Windows catalogs by member hash. It uses SHA-1 and SHA-256 contexts for registered catalogs. Loose catalogs also support SHA-384 and SHA-512. The app verifies catalogs directly without installing them. [Microsoft Learn on automatic and explicit catalog verification](https://learn.microsoft.com/en-us/windows/win32/seccrypto/using-signtool-to-verify-a-file-signature)

A catalog match is trusted when the file's member hash matches the signed entry and Windows successfully verifies the catalog's trust. Results show the source (embedded or catalog) and, for a catalog match, the catalog path. A completed lookup without a match shows “No matching catalog found”. Binary comparison determines duplicate status. [How Windows verifies certificates](../README.md#what-certificate-verification-means)

## Architecture

[Shared libraries and project references](../README.md#architecture)

The `FileScope.Core` library supplies checksum strategies, folder scanning and Windows signature verification. The `DuplicateFinder.Core` library creates duplicate groups, applies retention priorities under the selected rule and rechecks files before moves. The WPF views live in `DuplicateFinder.App`. General settings are stored alongside the folder list in `%LOCALAPPDATA%\DuplicateFinder\settings.json`. Both apps use `FileScope.Presentation` for signature filters, codes, catalog text and hash formatting. `FileScope.UI` supplies Fluent styles, palettes, badges, the file context menu, About and keyboard shortcut dialogs. Both apps compile the same Windows Shell service for file properties and Explorer selection. [Native file context menu methods](../README.md#file-context-menu-and-explorer)

| Native interface | Role |
| --- | --- |
| `CreateFileW` | Opens directories for listing and files for attribute checks when sizes match. For two directory paths differing only in case, DuplicateFinder checks the directory ID. It can skip the second visit only when volume and directory IDs match. |
| `GetFileInformationByHandleEx` | Supplies file ID, volume, link count, change information and the list of named streams. For older providers, the file index from `GetFileInformationByHandle` is a fallback. Missing reliable identity information produces a diagnostic. |
| `CryptCATEnumerateMember` and `CryptCATAdminCalcHashFromFileHandle2` | Read member entries in loose catalogs and calculate the member hash for the file format. Windows may read additional file data to do so. |
| `CryptCATAdminEnumCatalogFromHash` and `WinVerifyTrust` | Find registered catalogs and verify the specific member entry and catalog signature. Details distinguish embedded signatures, registered and loose catalogs and incomplete lookups. |
| `ITransferSource.RecycleItem` | Hands the verified file to the Windows shell's known Recycle Bin folder. Only a returned Recycle Bin item confirms the move. The report gives the reason for any failure. |

Microsoft also describes the reference returned for the moved file by the native Recycle Bin function. [Microsoft Learn on RecycleItem](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-itransfersource-recycleitem)

## Test coverage

[Run the tests](../README.md#verification)

The [folder priority tests](../tests/DuplicateFinder.Tests/FolderPriorityTests.cs) check tied keepers across stream variants, a changed keeper at the final handoff and protection of application settings during profile export. The [assistant tests](../tests/DuplicateFinder.Ui.Tests/FolderPriorityTests.cs) check the actual folder glyphs in both themes, preview updates, cancelled scans, Explorer selections, reconnecting a drive and a 128-level tree. The two large comparisons cover 5,000 pairs and a single group with 4,096 eligible copies, two protected copies and one hard link.

The [window tests](../tests/DuplicateFinder.Ui.Tests/JobCloseTests.cs) cover single and repeated close requests during discovery, candidate list construction, hashing, byte comparison, a delayed signature check, automatic cleanup and manual recycling. The window closes automatically after cancellation. Separate tests check that **Esc** keeps the window open, shows any cleanup report and allows a new scan. The process tests interrupt each cleanup path immediately before or after the second transfer. Both copies tied for highest priority must survive. The tests move real files into a temporary directory that stands in for the Windows Recycle Bin. They do not exercise Windows shell recycling.

| Test project | What the tests cover |
| --- | --- |
| `DuplicateFinder.Tests` | Compatibility with older column settings and concurrent layout edits, both cleanup rules, replaced reference copies, mixed Explorer selections in both orders, file identification before manual recycling, settings after restart, empty NTFS files with different origin data, nested folder priorities, damaged or locked recovery files, targeted Explorer scans, online revocation, byte comparison progress, cancellation in main and alternate streams, candidate counts across file sizes, hashing only exact size matches, changes before reading, directory enumeration without opening individual files, locked size candidates, safe manual selection of single files, corrupted hash selections, search folder migration and persistence, retention of priority copies after abrupt termination, mandatory journaling before recycling, unconfirmed handoffs, size filtering during enumeration, overlapping search folders, scans with only unique sizes, discovery progress, hash preselection, failed comparison files, cleanup of confirmed copies when NTFS alternate streams cannot be read, catalog membership, file locks and cancellation at the final check before recycling. Windows tests replace a file at the selected path and check that the higher-priority copy remains protected during a concurrent attempt to move it. |
| `DuplicateFinder.Ui.Tests` | Session removal with mouse and keyboard, overlapping paths, cleanup after removing a keeper, column preview, width fitting, cancellation, saving, restart, header moves, factory reset and marking files after reordering, menu headings and cleanup controls in all three languages, both group filters, keyboard navigation when clearing the last check, cleanup rules and previews, the F1 quick guide, debouncing and canceling active table filters, the last-known-copy warning, targeted table updates after recycling, preparing the candidate overview in the background, cancellation during preparation, closing with a locked settings file, checking hard links when expanding details and retrying after read failure, damaged recovery file notices, Explorer settings and repeating a selection. Tests cover restoring the minimized candidate overview on repeated clicks, closure and scan completion, its contents during and after scans, saved closing behavior, Debug status codes in three languages, checksum, signature and catalog progress, cancellation between scan completion and table refresh, editing search folders in multiple windows, switching from Explorer startup items to saved folders during concurrent changes and read failures, and opening and dismissing recovery reports across instances. Table scenarios include scrolling through partly expanded groups, chevron direction when expanding upward, chevron position with wide columns, row alignment after recycling and rescanning with an active duplicate filter, the collapsible menu layout, expanding and collapsing filtered groups off screen, Space on headers and cells, paths in recycled rows, partial cleanup reports, checking and unchecking all files with active filters, marking and manually selecting single files, filtered cleanup plans, preserving the view on cancellation and recycling errors, on-demand hash display, details after format and language changes, catalog badges, diagnostic filters, commands, display options, retry or cancel after a write failure, window state, designer text, shared dialogs, keyboard selection and copying, context menu recycling confirmation and long path lists in reports. |
