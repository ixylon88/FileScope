# Performance with large lists

[FileScope & DuplicateFinder](../README.md) · [Deutsch](LEISTUNG.md)

Removing 100,000 search folders in DuplicateFinder dropped from **17 min 2 s to 54 ms** on x64 and from **19 min 25 s to 80 ms** on ARM64. One click used to trigger 100,000 grid changes. It now triggers one. The command edits the list in Options and leaves the folders on disk alone.

## Before and after

All tables use **milliseconds** from Windows Release tests. Each comparison uses the same WPF command, synthetic input and timing boundaries on each architecture. Each speedup factor is the earlier time divided by the later time. These are individual runs on hosted machines. Disk access, hashing and scanner throughput are outside the comparison.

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

When removing all 100,000 files, the first input callback ran earlier on x64 (2,095.9 → 5.8 ms) and ARM64 (2,743.2 → 5.0 ms). It saw the full original grid. Selecting all rows separately took 12,097 ms on x64 and 12,514 ms on ARM64 in the later run. [Issue #124](https://github.com/ixylon88/FileScope/issues/124) tracks that delay.

The times vary with the runner. The same application code took 44 ms to apply 100,000 results in an [earlier x64 run](https://github.com/ixylon88/FileScope/actions/runs/52234467493). Both runs produced exactly one grid change.

Windows Release runs · [52190326608](https://github.com/ixylon88/FileScope/actions/runs/52190326608) → [52237625326](https://github.com/ixylon88/FileScope/actions/runs/52237625326)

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

The comparison runs are [52142678271](https://github.com/ixylon88/FileScope/actions/runs/52142678271) → [52145842094](https://github.com/ixylon88/FileScope/actions/runs/52145842094) for FileScope, [52153701866](https://github.com/ixylon88/FileScope/actions/runs/52153701866) → [52157788493](https://github.com/ixylon88/FileScope/actions/runs/52157788493) for adding folders and [52175859092](https://github.com/ixylon88/FileScope/actions/runs/52175859092) → [52186442627](https://github.com/ixylon88/FileScope/actions/runs/52186442627) for removing folders. The linked pull requests retain the measurements after the CI artifacts expire.
