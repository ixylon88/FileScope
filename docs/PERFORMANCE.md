# Performance with large lists

[FileScope & DuplicateFinder](../README.md) · [Deutsch](LEISTUNG.md)

Removing 100,000 search folders in DuplicateFinder dropped from **17 min 2 s to 54 ms** on x64 and from **19 min 25 s to 80 ms** on ARM64. One click used to trigger 100,000 grid changes. It now triggers one. The command edits the list in Options and leaves the folders on disk alone.

## Before and after

All tables use **milliseconds** from Windows Release tests. Each comparison uses the same WPF command, synthetic input and timing boundaries on each architecture. Each speedup factor is the earlier time divided by the later time. These are individual runs on hosted machines. Disk access, hashing and scanner throughput are outside the comparison.

The tables preserve the measurements alongside the original run IDs and PR commits. Runs `52234467493` and `52251268076` were cancelled after both Windows jobs had uploaded their test reports.

| Operation | Entries | x64 before | x64 after | Factor | ARM64 before | ARM64 after | Factor |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| FS · Append files | 10,000 | 2,396 | 565 | 4.2× | 2,292 | 599 | 3.8× |
| FS · Append files | 100,000 | 15,645 | 1,170 | 13.4× | 17,118 | 1,053 | 16.3× |
| DF · Add folders | 10,000 | 796 | 29 | 27.4× | 831 | 32 | 26.0× |
| DF · Add folders | 100,000 | 60,979 | 34 | 1,794× | 55,172 | 35 | 1,576× |
| DF · Remove folders | 10,000 | 8,321 | 64 | 130× | 9,425 | 15 | 628× |
| DF · Remove folders | 100,000 | 1,022,205 | 54 | 18,930× | 1,164,807 | 80 | 14,560× |

- **FileScope (FS)** · [Appending files](../tests/FileScope.Ui.Tests/LargeSessionTests.cs) runs from passing file paths to Browse through in-memory analysis, including input checks and a pause at 50% progress. At 100,000 files, the last of eight grid updates arrived after 519 ms on x64 and 489 ms on ARM64. Analysis finished later. [#118](https://github.com/ixylon88/FileScope/pull/118) → [#119](https://github.com/ixylon88/FileScope/pull/119)
- **DuplicateFinder (DF)** · [Adding folders](../tests/DuplicateFinder.Ui.Tests/LargeIntakeTests.cs) starts with one edited row. A worker checks exact paths and prepares the new rows in order. The grid updates once. The count refers to distinct search folders. One folder containing 100,000 files is a different workload. [#120](https://github.com/ixylon88/FileScope/pull/120) → [#121](https://github.com/ixylon88/FileScope/pull/121)
- **DF** · [Removing folders](../tests/DuplicateFinder.Ui.Tests/SearchFolderRemovalTests.cs) starts after Select All. Selecting 100,000 rows took 71 ms on x64 and 90 ms on ARM64 in the later run. A full selection needs no filtering. For a large partial selection, a worker keeps the unselected row objects in storage order, preserving edited priorities. For up to eight removals from a sorted list, individual changes avoid sorting the remaining rows again. [#122](https://github.com/ixylon88/FileScope/pull/122) → [#123](https://github.com/ixylon88/FileScope/pull/123)

Both folder timers include WPF layout and exclude the native picker and saving. The test host checks for completion on a 10 ms timer. The x64 readings of 64 ms for 10,000 folders and 54 ms for 100,000 folders are too close to conclude that larger lists are faster.

## When can the window process input?

The tests queue a callback at WPF input priority just before invoking the command. These delays cover 100,000 search folders.

| DF command | x64 before | x64 after | ARM64 before | ARM64 after |
| --- | ---: | ---: | ---: | ---: |
| Add | 60,975.0 | 1.8 | 55,168.2 | 1.6 |
| Remove | 1,022,197.8 | 0.9 | 1,164,797.4 | 0.8 |

Previously the callback saw the finished grid. It now sees the original list, with one row before Add and 100,000 before Remove. Closing the dialog at this point discards the pending change. The callback measures when WPF first handles queued input. It cannot establish the longest pause later in the operation.

## DF · Removing files from the results grid

The [WPF tests](../tests/DuplicateFinder.Ui.Tests/LargeRemovalTests.cs) use synthetic pairs of originals and copies. The session timer starts after row selection, when the removal command runs. The Recycle Bin timer starts when the simulated transfer results arrive. Both timers include WPF layout and exclude file transfers. The arrows compare individual observations from [#125](https://github.com/ixylon88/FileScope/pull/125) → [#126](https://github.com/ixylon88/FileScope/pull/126).

| Operation | Files | Selected or returned | Grid changes | x64 (ms) | Factor | ARM64 (ms) | Factor |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Remove from session | 10,000 | 10,000 | 10,000 → 1 | 179 → 62 | 2.9× | 241 → 131 | 1.8× |
| Remove from session | 10,000 | 5,000 | 5,000 → 1 | 78 → 38 | 2.1× | 74 → 68 | 1.1× |
| Remove from session | 100,000 | 100,000 | 100,000 → 1 | 2,096 → 359 | 5.8× | 2,752 → 413 | 6.7× |
| Remove from session | 100,000 | 50,000 | 50,000 → 1 | 1,091 → 496 | 2.2× | 1,256 → 304 | 4.1× |
| Apply Recycle Bin results | 10,000 | 10,000 | 9,998 → 1 | 383 → 30 | 12.8× | 353 → 38 | 9.3× |
| Apply Recycle Bin results | 10,000 | 5,000 | 15,000 → 1 | 287 → 56 | 5.1× | 341 → 40 | 8.5× |
| Apply Recycle Bin results | 100,000 | 100,000 | 99,998 → 1 | 15,817 → 237 | 66.7× | 15,889 → 52 | 306× |
| Apply Recycle Bin results | 100,000 | 50,000 | 150,000 → 1 | 13,959 → 134 | 104× | 14,195 → 175 | 81.1× |

In the filtered session test, only copies are visible and selected. In the Recycle Bin test with one result per pair, moving the copy leaves the original as a single. Previously the grid removed the copy, removed the original from its group and inserted it again as a single. With one result per file, two rows remain visible because one transfer was refused and another was unconfirmed.

For more than 64 selected rows or transfer results, DF prepares groups, sorting and filtering on a worker and updates the grid once. Smaller operations update the affected rows in place.

When removing all 100,000 files, the first input callback ran earlier on x64 (2,095.9 → 5.8 ms) and ARM64 (2,743.2 → 5.0 ms). It saw the full original grid. Selecting all rows separately took 12,097 ms on x64 and 12,514 ms on ARM64 in the later run. The next section measures this delay from [issue #124](https://github.com/ixylon88/FileScope/issues/124).

The times vary with the runner. The same application code took 44 ms to apply 100,000 results in an earlier x64 run ([#126 · `25f3130`](https://github.com/ixylon88/FileScope/pull/126/commits/25f3130742cf9c7a1f5ba7213c58a566510d4edb), 52234467493). Both runs produced exactly one grid change.

Windows Release runs · [#125 · `2e01660`](https://github.com/ixylon88/FileScope/pull/125/commits/2e016606737f4e45df983d341d6422189b11abd3) (52190326608) → [#126 · `c20f1b8`](https://github.com/ixylon88/FileScope/pull/126/commits/c20f1b8435bcd1e98f7ded3551fbac0d1b49dbeb) (52237625326)

## DF · Selecting rows and expanding groups

The [WPF test](../tests/DuplicateFinder.Ui.Tests/LargeGroupExpansionTests.cs) uses duplicate pairs and two single files. The group commands start in the middle of the list with every row selected and exactly three files checked. Timing starts after scrolling and selection and runs through WPF application idle. The last three rows measure selection separately using the DataGrid API. [#128](https://github.com/ixylon88/FileScope/pull/128) → [#129](https://github.com/ixylon88/FileScope/pull/129)

| Operation | Files | x64 (ms) | Factor | ARM64 (ms) | Factor |
| --- | ---: | ---: | ---: | ---: | ---: |
| Expand all | 10,000 | 914.3 → 31.1 | 29.4× | 886.2 → 37.6 | 23.6× |
| Collapse all | 10,000 | 337.8 → 6.8 | 49.7× | 324.1 → 17.4 | 18.6× |
| Expand all | 100,000 | 99,877.5 → 249.0 | 401.1× | 103,440.3 → 240.3 | 430.5× |
| Collapse all | 100,000 | 37,552.6 → 61.7 | 608.6× | 38,407.4 → 57.2 | 671.5× |
| Select all, collapsed | 100,000 | 13,196.7 → 229.4 | 57.5× | 13,222.2 → 229.1 | 57.7× |
| Select all, expanded | 100,000 | 12,834.6 → 199.0 | 64.5× | 13,030.3 → 211.2 | 61.7× |
| Add a row from the last pair | 100,000 | 12,558.9 → 31.9 | 393.7× | 13,069.5 → 33.7 | 387.8× |

With 100,000 rows selected, the first input callback during expansion arrived earlier on x64 (87,425.0 → 220.8 ms) and ARM64 (90,465.4 → 214.0 ms). The command itself returned in about 2 ms even before the change.

To locate a selected row, WPF adds up the sizes of preceding groups. Layout repeats this work even for rows outside the viewport. For 100,000 files in this test, DF organizes the 50,000 headers into 98 blocks of up to 512 consecutive group numbers. The blocks add no labels or controls to the display. The displayed order and arrow-key navigation stay the same.

Windows Release runs · [#128 · `d029d5f`](https://github.com/ixylon88/FileScope/pull/128/commits/d029d5f60c8bac4666bb5e5c94eddd9fa2b9ae66) (52251268076) → [#129 · `fd6dc6d`](https://github.com/ixylon88/FileScope/pull/129/commits/fd6dc6dcd06c20173b891b484bba31a8324f1cf5) (52261615120)

## DF · Selecting multiple rows with the keyboard and mouse

The [WPF test](../tests/DuplicateFinder.Ui.Tests/LargeSelectionTests.cs) measures each action through dispatcher idle. Files come in pairs. The copies-only filter shows one file per pair. Ctrl+A starts on a group header with no selection when collapsed and in a cell with two rows selected when expanded. Scrolling finishes before the Ctrl-click measurement starts. All three check marks survive each change of selection.

| Operation | 10,000 x64 | 10,000 ARM64 | 100,000 x64 | 100,000 ARM64 |
| --- | ---: | ---: | ---: | ---: |
| Ctrl+A, collapsed | 16.4 | 25.8 | 270.2 | 249.4 |
| Ctrl+A, expanded | 22.4 | 33.6 | 208.6 | 228.0 |
| Ctrl+A, copies only, collapsed | 10.3 | 9.6 | 91.1 | 121.1 |
| Ctrl+A, copies only, expanded | 13.2 | 16.4 | 101.6 | 127.2 |
| Ctrl-click the next row | 17.6 | 5.2 | 17.8 | 3.7 |
| Ctrl-click the last row after scrolling | 40.3 | 4.0 | 29.6 | 3.7 |
| Add 80 rows individually via the API | 166.9 | 168.7 | 2,432.2 | 2,678.6 |
| Reset filters after individual additions | 18.9 | 22.3 | 92.2 | 95.3 |
| Filter to the same 80 copies | 12.7 | 54.2 | 24.1 | 22.2 |
| Select all 80 in the filtered view | 1.1 | 1.7 | 1.1 | 1.0 |
| Reset filters after Select All | 47.3 | 24.5 | 100.6 | 91.7 |

For Ctrl+A with 100,000 files and collapsed groups, WPF handled the next queued input after 269.7 ms on x64 and 248.9 ms on ARM64. Selection was already complete. During each filter change, input ran before the grid reset.

The last five rows cover two ways to select the same 80 copies at the end of the list. The test first calls `SelectedItems.Add` 80 times in a row with the groups collapsed. Only the test uses this loop. In the second case the diagnostics filter narrows the view to the 80 copies and a single Select All selects them. Both filter resets preserve exactly those 80 rows.

Windows Release run · [#137 · `6ad019e`](https://github.com/ixylon88/FileScope/pull/137/commits/6ad019e07772dd3debdf64b8906d5c1dee1e4dd7) (52339460678)

## DF · Switching result filters

The [WPF test](../tests/DuplicateFinder.Ui.Tests/LargeResultFilterTests.cs) changes the controls in the order shown. The 100,000 files comprise 49,999 pairs and two singles. Three files are checked and a different row is selected. [#130](https://github.com/ixylon88/FileScope/pull/130) → [#131](https://github.com/ixylon88/FileScope/pull/131)

Both timers start at the control change. **First input** measures when WPF handles a queued input callback. **Idle** also includes building the grid, layout and the test host polling for completion. Values show before → after in milliseconds.

| Change | First input x64 | First input ARM64 | Idle x64 | Idle ARM64 |
| --- | ---: | ---: | ---: | ---: |
| Marked groups | 14.1 → 2.1 | 9.2 → 1.9 | 14.7 → 23.0 | 9.5 → 25.8 |
| Duplicates | 107.8 → 1.2 | 120.9 → 2.0 | 112.4 → 127.7 | 126.5 → 110.3 |
| Online signature | 109.1 → 1.4 | 151.0 → 1.7 | 116.3 → 111.8 | 153.5 → 94.0 |
| Whole groups | 120.5 → 1.5 | 235.7 → 1.5 | 127.8 → 148.0 | 238.7 → 130.8 |
| Matches only | 71.2 → 1.2 | 48.8 → 1.5 | 78.1 → 180.9 | 51.5 → 105.0 |
| Folder search | 1.3 → 1.3 | 0.9 → 1.8 | 360.7 → 355.1 | 283.2 → 410.8 |
| Whole groups with text | 1.3 → 1.1 | 0.6 → 1.4 | 435.5 → 168.2 | 295.2 → 184.7 |
| Reset filters | 132.5 → 2.2 | 63.7 → 2.3 | 140.2 → 142.9 | 66.9 → 116.5 |

At 100,000 files, WPF handled input **1.5 ms** after the switch to whole groups with an online signature filter on each architecture. Time to idle varied by operation. Switching back to matches only took longer on both runners, while switching to whole groups with a folder query finished sooner.

Above 2,048 rows the dispatcher captures live state in batches of at most 2,048 rows. A worker prepares matches, groups, hints and the visible mark count. The previous table stays visible until one reset publishes the new view. DF then notifies WPF of changed hints in batches. Only typing waits 200 ms for further edits. Switching to whole groups starts immediately even with text present.

At 10,000 and 100,000 files, WPF processed input before the reset in all eight transitions. The test also checks that WPF handles input between batches of comparison hint notifications. Separate tests pause preparation to edit a check mark, change or reset the filter, or close the window.

Windows Release runs · [#130 · `495f07f`](https://github.com/ixylon88/FileScope/pull/130/commits/495f07f6d0579f656b5abd8b04e9caad30485a6b) (52268320722) → [#131 · `eefd7e1`](https://github.com/ixylon88/FileScope/pull/131/commits/eefd7e1a4c807bc8db7bfefc888553cd1f315a0f) (52288399935)

## DF · Confirming a manual Recycle Bin operation

The [WPF test](../tests/DuplicateFinder.Ui.Tests/LargeManualRecycleTests.cs) invokes “Move to Recycle Bin…” with files already checked. Both timers start at invocation. **First input** measures when WPF handles a queued input callback. **Modal entry** marks the beginning of the modal dialog. The first render event follows later. Values show before → after in milliseconds. [#132](https://github.com/ixylon88/FileScope/pull/132) → [#133](https://github.com/ixylon88/FileScope/pull/133)

| Files | Selection | First input x64 | First input ARM64 | Modal entry x64 | Modal entry ARM64 |
| ---: | --- | ---: | ---: | ---: | ---: |
| 10,000 | All checked | 47.9 → 2.0 | 43.7 → 4.4 | 23.1 → 23.6 | 40.0 → 53.9 |
| 10,000 | All marks hidden | 59.2 → 1.8 | 38.1 → 3.1 | 42.6 → 22.3 | 37.7 → 34.8 |
| 10,000 | Mixed evidence | 30.6 → 2.5 | 37.9 → 3.1 | 16.0 → 25.5 | 37.6 → 39.9 |
| 100,000 | All checked | 92.6 → 2.0 | 86.5 → 3.4 | 78.8 → 22.4 | 82.8 → 60.9 |
| 100,000 | All marks hidden | 116.1 → 2.3 | 59.2 → 3.1 | 94.7 → 36.5 | 55.6 → 56.7 |
| 100,000 | Mixed evidence | 81.1 → 1.6 | 84.2 → 3.1 | 59.8 → 42.7 | 64.2 → 61.2 |

In all 24 openings across Release and Debug, WPF handled input **before** modal entry. Previously it handled input **after** modal entry in every case. Opening the dialog itself took longer in some cases, including all 10,000 files checked on ARM64. In a separate check with all 100,000 files marked, counting the last copies took 3.3 ms on x64 and 4.1 ms on ARM64, down from 53.2 and 36.9 ms. This separate check runs after cancellation and is outside the command timer.

Only the second folder is visible. With all 100,000 files checked, DF warns about losing every copy in 49,999 pairs and both single files. When only the 49,999 hidden originals are checked, a confirmed copy protects each one. The mixed case counts seven risks. Four peers are missing, changed or unconfirmed. The remaining three are a distinct stream variant, one fully checked pair and one single file.

The dispatcher captures file state and marks in batches of at most 2,048 rows and rechecks the list length after each yield. A worker builds the path list and counts at-risk variants in one pass. DF checks the session revision before opening the dialog and after confirmation. [Swapping one checked file for another](../tests/DuplicateFinder.Ui.Tests/ManualRecyclePreparationTests.cs) invalidates approval even if the count stays the same. Changing only the filter preserves the marks. DF validates each file again immediately before transfer.

Windows Release runs · [#132 · `5b25c76`](https://github.com/ixylon88/FileScope/pull/132/commits/5b25c7600b9ee988653fda62d462dece3f0784f0) (52294330064) → [#133 · `a3bc27b`](https://github.com/ixylon88/FileScope/pull/133/commits/a3bc27b6f678999037c5c33d2d726619c5a68ef3) (52300258480)

## FS · Changing the language and hash format

The [WPF test](../tests/FileScope.Ui.Tests/LargeAppearanceTests.cs) switches from English to German or from hexadecimal to Base64url in an open Options dialog. The unsorted grid shows completed files. **First input** measures the time from changing the selector until WPF runs a queued input callback. **Through idle** includes any search and the subsequent dispatcher idle callback. The window can handle input during that interval. Values show before → after in milliseconds. [#134](https://github.com/ixylon88/FileScope/pull/134) → [#135](https://github.com/ixylon88/FileScope/pull/135)

| Files | Change | Text search | First input x64 | First input ARM64 | Through idle x64 | Through idle ARM64 |
| ---: | --- | --- | ---: | ---: | ---: | ---: |
| 10,000 | Language | No | 51.5 → 25.1 | 72.6 → 53.9 | 54.1 → 26.2 | 74.5 → 54.8 |
| 10,000 | Language | Yes | 47.6 → 32.5 | 68.1 → 45.6 | 149.9 → 84.8 | 236.7 → 200.5 |
| 10,000 | Hash format | No | 41.3 → 8.0 | 81.3 → 12.1 | 43.0 → 9.7 | 82.5 → 13.9 |
| 10,000 | Hash format | Yes | 14.0 → 9.3 | 13.1 → 35.6 | 47.2 → 27.8 | 47.5 → 74.3 |
| 100,000 | Language | No | 118.9 → 60.9 | 159.8 → 87.4 | 121.3 → 62.0 | 161.3 → 88.1 |
| 100,000 | Language | Yes | 106.4 → 19.8 | 110.8 → 33.7 | 876.9 → 511.0 | 924.4 → 829.9 |
| 100,000 | Hash format | No | 121.9 → 6.6 | 130.2 → 75.3 | 123.8 → 7.5 | 131.2 → 76.2 |
| 100,000 | Hash format | Yes | 224.2 → 30.3 | 110.6 → 11.1 | 548.4 → 263.0 | 431.4 → 389.4 |

FileScope notifies only rows with live cells and the file shown in the separate details panel. Other rows pick up the format on their next read. An unsorted view without text search needs no reset. For 100,000 files, row notifications before input fell from 100,000 to one. The number of rows WPF realizes depends on the available space. The test also checks live cells while scrolling with the menu collapsed.

WPF handled input sooner in all eight cases with 100,000 files. At 10,000 files the hash format change with text search took longer on ARM64 in this run. The tests check event order and results. The timings are for comparison only.

With text search, half the file names match initially. The preview also matches the other half through German signature text or a Base64url checksum. The dispatcher captures rows in batches of up to 1,024. A worker searches the snapshot. FileScope publishes the matches and their hints together, then refreshes the view once after input. A late result from an earlier search cannot replace the new view.

A separate test filters the grid to two files whose checksum order reverses with the format. WPF still sorts on the dispatcher after yielding to input. The table does not measure a full sort.

Windows Release runs · [#134 · `1a4f0bc`](https://github.com/ixylon88/FileScope/pull/134/commits/1a4f0bc2a0a86d3b9194c663a3dd54353a1d56a6) (52313955436) → [#135 · `0541392`](https://github.com/ixylon88/FileScope/pull/135/commits/05413922bcb948ce7346996b15298cce1eeb6ecc) (52322553740)

## DF · Changing the language and hash format

The [WPF test](../tests/DuplicateFinder.Ui.Tests/LargeAppearanceTests.cs) switches from English to German or from hexadecimal to Base64url in an open Options dialog. DF shows duplicates only and limits text searches to matching rows. One group is expanded, one file is selected and three files are checked. **First input** measures the time from changing the selector until WPF runs a queued input callback. **Through idle** includes the search, view update and subsequent notifications. Values show before → after in milliseconds. [#134](https://github.com/ixylon88/FileScope/pull/134) → [#136](https://github.com/ixylon88/FileScope/pull/136)

| Files | Change | Text search | First input x64 | First input ARM64 | Through idle x64 | Through idle ARM64 |
| ---: | --- | --- | ---: | ---: | ---: | ---: |
| 10,000 | Language | No | 43.4 → 19.9 | 21.9 → 30.4 | 98.2 → 20.9 | 74.8 → 31.1 |
| 10,000 | Language | Yes | 15.3 → 24.3 | 26.3 → 26.3 | 106.2 → 135.0 | 147.4 → 136.8 |
| 10,000 | Hash format | No | 3.8 → 2.4 | 3.5 → 2.6 | 4.2 → 3.0 | 3.8 → 2.9 |
| 10,000 | Hash format | Yes | 4.2 → 2.5 | 38.8 → 2.8 | 110.7 → 63.0 | 118.0 → 73.3 |
| 100,000 | Language | No | 59.2 → 17.1 | 44.8 → 40.2 | 230.7 → 17.9 | 181.9 → 40.8 |
| 100,000 | Language | Yes | 18.0 → 15.4 | 41.0 → 21.5 | 534.9 → 367.4 | 563.3 → 569.2 |
| 100,000 | Hash format | No | 44.0 → 2.2 | 80.2 → 2.7 | 44.5 → 2.6 | 80.6 → 2.9 |
| 100,000 | Hash format | Yes | 78.3 → 2.6 | 90.9 → 2.9 | 500.2 → 478.8 | 414.6 → 335.1 |

At 100,000 files, changing the hash format used to raise 200,000 row notifications before input, one for the checksum and one for the details of each file. In the measured layout this fell to four without text search and two with it. Language changes went from 100,000 to two and one respectively. The counts depend on the viewport. DF refreshes realized rows and group headers plus the file in the details panel. Other rows pick up the format on their next read.

Without text search, the view stays intact. With text search, 49,999 of the 100,000 files match initially by name. The preview adds 49,999 matches through the German signature description or the Base64url checksum. DF resets the view once after input, then notifies the changed search hints in batches of up to 2,048 rows. The window can handle input between batches. Cancelling restores the original subset with the same selection and two of the three checked files hidden again.

Some language changes took longer. For 100,000 files with text search on ARM64, WPF handled input sooner but reached idle after 569.2 ms compared with 563.3 ms. The tests check event order and final state. The timings are for comparison only.

Windows Release runs · [#134 · `1a4f0bc`](https://github.com/ixylon88/FileScope/pull/134/commits/1a4f0bc2a0a86d3b9194c663a3dd54353a1d56a6) (52313955436) → [#136 · `3c30686`](https://github.com/ixylon88/FileScope/pull/136/commits/3c30686d95294ac7dc65029bb8c526ac23c1c429) (52331617020)

## DF · Filtering folders in the priority editor

With 100,000 files, notifications about changed child lists fell from **100,304 to 25,102** per switch. At 10,000 files the count fell from 10,304 to 2,602. Across all 24 measurements on x64 and ARM64 in Release and Debug, WPF handled the first queued input after 2,048 notifications. Previously it waited for the entire set. The [WPF test](../tests/DuplicateFinder.Ui.Tests/LargePriorityEditorTests.cs) counts notifications even on collapsed branches. These events do not count screen redraws. [#139](https://github.com/ixylon88/FileScope/pull/139) → [#140](https://github.com/ixylon88/FileScope/pull/140)

The editor prepares both views on a worker when building the tree. Folders with identical children in both modes share one list. A switch makes the new view available immediately. WPF receives changes in batches of up to 2,048 folders. Another switch or closing the window stops pending batches. When the selected folder disappears from view, its priority survives.

Timing starts in the open editor. **Input** measures the first queued input callback. **Idle** includes the remaining notifications and layout. Times show before → after in milliseconds.

| Folder filter | Files | Input x64 | Input ARM64 | Idle x64 | Idle ARM64 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Show all folders | 10,000 | 118.7 → 21.4 | 33.0 → 50.9 | 135.2 → 24.9 | 48.7 → 51.8 |
| Folders with duplicates only | 10,000 | 28.3 → 22.6 | 26.1 → 37.6 | 48.7 → 24.1 | 60.8 → 38.5 |
| Show all again | 10,000 | 22.2 → 26.4 | 28.7 → 45.3 | 46.2 → 28.6 | 40.7 → 46.1 |
| Show all folders | 100,000 | 31.6 → 24.9 | 50.3 → 36.0 | 43.9 → 29.4 | 65.7 → 37.9 |
| Folders with duplicates only | 100,000 | 37.3 → 23.5 | 34.4 → 31.4 | 58.6 → 26.8 | 62.6 → 33.5 |
| Show all again | 100,000 | 24.5 → 23.8 | 24.0 → 39.7 | 40.3 → 27.9 | 35.2 → 41.7 |

With 100,000 files, WPF reached idle sooner in five of the six comparisons. Showing all folders again on ARM64 took longer. [Opening the editor](../tests/DuplicateFinder.Ui.Tests/FolderTreePreparationTests.cs) with a different tree was also slower in this run. At 100,000 files, the time from the command to modal entry went from 356.0 to 583.0 ms on x64 and from 273.6 to 405.5 ms on ARM64. [#140](https://github.com/ixylon88/FileScope/pull/140) records the repeat measurements.

Windows Release runs · [#139 · `93d2f4f`](https://github.com/ixylon88/FileScope/pull/139/commits/93d2f4fadd595e9fc5bb7ac8373e46f51f0e20af) (52347461612) → [#140 · `2503423`](https://github.com/ixylon88/FileScope/pull/140/commits/250342306cea1b47f6bdc316bc7534105b08c308) (52352775606)

## DF · Editing folder priorities

With 100,000 files, notifications about the source of a priority fell from **49,600 to one** for the collapsed test branch. With 10,000 files the count fell from 5,050 to one. This held for entering `1`, completing `10` and restoring inheritance. The [WPF test](../tests/DuplicateFinder.Ui.Tests/LargePriorityEditorTests.cs) counts these notifications across the entire tree. [#140](https://github.com/ixylon88/FileScope/pull/140) → [#141](https://github.com/ixylon88/FileScope/pull/141)

Each edit changes one entry in the draft. The editor updates the selection and displayed folders whose priority source changes. As a branch expands, each new row reads its current value by following its parent chain. An explicit value stops inheritance even when it equals the parent’s value.

Timing starts in the open editor. **Return** measures synchronous processing of the change. **Input** measures the time from the same start until WPF handles the first queued input callback. Times show before → after in milliseconds.

| Edit | Files | Return x64 | Return ARM64 | Input x64 | Input ARM64 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Enter 1 | 10,000 | 0.8 → 0.5 | 1.2 → 0.6 | 2.3 → 3.5 | 4.3 → 3.4 |
| Complete 10 | 10,000 | 0.8 → 0.8 | 0.8 → 0.6 | 2.2 → 2.8 | 3.2 → 3.4 |
| Restore inheritance | 10,000 | 1.2 → 0.9 | 1.1 → 0.7 | 2.7 → 2.9 | 3.5 → 3.1 |
| Change one folder | 10,000 | 0.7 → 0.7 | 0.7 → 0.5 | 2.4 → 2.4 | 3.2 → 2.9 |
| Three rapid edits | 10,000 | 1.1 → 0.9 | 2.1 → 0.9 | 2.7 → 2.8 | 5.9 → 3.6 |
| Enter 1 | 100,000 | 4.3 → 0.4 | 4.5 → 0.4 | 5.7 → 2.3 | 8.5 → 2.9 |
| Complete 10 | 100,000 | 16.6 → 0.5 | 3.6 → 0.4 | 18.6 → 2.8 | 6.1 → 3.2 |
| Restore inheritance | 100,000 | 6.4 → 0.6 | 2.9 → 0.5 | 8.3 → 2.9 | 5.3 → 3.0 |
| Change one folder | 100,000 | 2.8 → 0.5 | 3.1 → 0.4 | 4.5 → 2.5 | 5.7 → 3.0 |
| Three rapid edits | 100,000 | 5.6 → 0.6 | 8.7 → 0.7 | 7.6 → 2.9 | 11.4 → 3.4 |

At 100,000 files, WPF handled input sooner in all ten comparisons. Results were mixed at 10,000 files. The preview still waits 150 ms for further edits before a worker builds the full priority lookup and cleanup plan. With 100,000 files, Apply became available after 178.7 to 224.6 ms in nine cases. The first digit on ARM64 took 582.7 ms to reach Apply, with input handled after 2.9 ms.

A separate test with 100,000 files loads a profile with 100,000 inactive paths before timing starts. After two rapid edits, WPF handled the next input after 2.2 ms on x64 and 2.1 ms on ARM64. Both edits reused the list of inactive paths. This test has no earlier baseline.

Windows Release runs · [#140 · `c65d85d`](https://github.com/ixylon88/FileScope/pull/140/commits/c65d85dbf479748f3375537a5786a565b7abccf5) (52355365686) → [#141 · `9708e41`](https://github.com/ixylon88/FileScope/pull/141/commits/9708e4134ceaa9b198c1668788a5e33d87ceaa89) (52375072255)

## Other large sessions

These observations use synthetic files. The priority tree interval ends when the dialog opens. Applying priorities and changing marks include the final notifications. In FileScope, cancelling halfway through a 100,000-file reanalysis retained exactly 50,000 completed results and their byte total.

| Operation | 10,000 x64 | 10,000 ARM64 | 100,000 x64 | 100,000 ARM64 | Source |
| --- | ---: | ---: | ---: | ---: | ---: |
| DF · Open priority tree | 105.6 | 98.2 | 390.7 | 288.7 | [#115](https://github.com/ixylon88/FileScope/pull/115) |
| DF · Apply priorities | 143 | 155 | 425 | 318 | [#116](https://github.com/ixylon88/FileScope/pull/116) |
| DF · Mark all in review | 250 | 279 | 711 | 705 | [#117](https://github.com/ixylon88/FileScope/pull/117) |
| DF · Clear marks | 70 | 38 | 97 | 160 | [#117](https://github.com/ixylon88/FileScope/pull/117) |
| FS · Replace list and analyze | 71 | 143 | 479 | 652 | [#118](https://github.com/ixylon88/FileScope/pull/118) |
| FS · Reanalyze and cancel at 50% | 185 | 184 | 283 | 273 | [#118](https://github.com/ixylon88/FileScope/pull/118) |
| FS · Clear list | 21 | 15 | 15 | 32 | [#118](https://github.com/ixylon88/FileScope/pull/118) |
| DF · Prepare candidate overview | 71 | 64 | 203 | 159 | [#120](https://github.com/ixylon88/FileScope/pull/120) |
| DF · Result to last pair confirmation | 14 | 11 | 30 | 28 | [#120](https://github.com/ixylon88/FileScope/pull/120) |
| DF · First input after receiving Explorer paths | 3.1 | 6.0 | 7.4 | 5.4 | [#120](https://github.com/ixylon88/FileScope/pull/120) |

### Opening the cleanup preview three times

[#114](https://github.com/ixylon88/FileScope/pull/114) measured three consecutive openings in the same window. Each column gives attempts 1 / 2 / 3. Preparation and dialog setup occur before modal entry. WPF reports the first render separately.

| Windows, 100,000 files | Command to dialog | Dialog to `ContentRendered` | Render event to input |
| --- | ---: | ---: | ---: |
| x64 | 138.7 / 159.3 / 110.3 | 7.7 / 18.1 / 8.1 | 0.0 / 0.0 / 0.0 |
| ARM64 | 118.0 / 141.6 / 123.9 | 21.5 / 20.4 / 20.7 | 0.1 / 0.3 / 0.0 |

All 24 openings across both sizes, architectures and build configurations reached the render event and subsequent input. A value of 0.0 is rounded to a tenth of a millisecond. These events cannot confirm which pixels appeared on the original Windows 11 ARM64 desktop. The intermittent blank dialog in [issue #111](https://github.com/ixylon88/FileScope/issues/111) remains unexplained.

## Repeat the checks

On Windows with the [pinned SDK](../global.json), run the matching command from the repository root in PowerShell.

```powershell
.\Verify.ps1 -Runtime win-x64 -Restore
.\Verify.ps1 -Runtime win-arm64 -Restore
```

The UI test output is in the TRX reports under `artifacts/test-results`. The [test host](../tests/FileScope.Ui.Tests/WpfTestHost.cs) processes real dispatcher work. [Regression checks](../AGENTS.md) assert input ordering, bounded notifications, cancellation and final results independently of runner speed.

The comparison runs are [#118 · `53e2694`](https://github.com/ixylon88/FileScope/pull/118/commits/53e2694ac86ea9c3dd9e4b6727cad764e8af8631) (52142678271) → [#119 · `972c0ad`](https://github.com/ixylon88/FileScope/pull/119/commits/972c0ad2a8585f504938947cab1b06380d849670) (52145842094) for FileScope, [#120 · `d26bdb7`](https://github.com/ixylon88/FileScope/pull/120/commits/d26bdb79d2a9ab011fccdcdd0fc2e2e0ec300bea) (52153701866) → [#121 · `c87bd26`](https://github.com/ixylon88/FileScope/pull/121/commits/c87bd2643f27a3adff80950ede99d0aa0c35f495) (52157788493) for adding folders and [#122 · `11ada5a`](https://github.com/ixylon88/FileScope/pull/122/commits/11ada5ae61abc4438c954404acfd69dccdd64865) (52175859092) → [#123 · `dbd2ad1`](https://github.com/ixylon88/FileScope/pull/123/commits/dbd2ad15c92d647160af9f2a444c665530e60dc8) (52186442627) for removing folders. The linked pull requests retain the measurements after the CI artifacts expire.
