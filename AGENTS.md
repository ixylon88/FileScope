# FileScope and DuplicateFinder

## Keep the WPF dispatcher responsive

For changes to either app or shared UI, trace the command from invocation to the last
bound update. What work grows with the number of files, groups or folders? Check code
before the first `await`, dispatcher continuations, `CanExecute`, bindings and view
refreshes. An `async` method can still block input.

- Use asynchronous services for slow I/O. Run expensive computation on a worker over a
  consistent snapshot. Account for the cost of copying the inputs. Keep WPF controls,
  live collection views and changes to bound state on the dispatcher.
- Publish prepared data in a bounded update or in batches that yield to input. Coalesce
  progress notifications while retaining every completed result. Avoid a dispatcher
  call or a full refresh per row.
- Never synchronously wait for a worker on the dispatcher. Preserve cancellation and
  window close behavior. Before publishing results or opening a dialog, check that the
  session and request are still current.
- Respect the [architecture boundaries](README.md#architecture-checks). Leave scanners,
  hashing and duplicate detection unchanged when improving UI responsiveness.

In FileScope, check row resets and result publication. In DuplicateFinder, check cleanup
planning and sorting, priority tree construction, applying priorities and bulk marking.
Preserve filtered and full cleanup scopes, protected copies, explicit confirmation and
the checks immediately before moving files.

## Regression tests for large operations

For new or changed UI operations that scale with session size, exercise the affected
command with **10,000 and 100,000 synthetic files**. Reuse the
[FileScope](tests/FileScope.Ui.Tests/LargeSessionTests.cs) and
[DuplicateFinder](tests/DuplicateFinder.Ui.Tests/LargeSessionTests.cs) test patterns.

- Prove that input runs **during the operation**. Pause a worker at a known checkpoint,
  use [WpfTestHost.CheckAtInputPriority](tests/FileScope.Ui.Tests/WpfTestHost.cs) and
  release the worker in `finally`. For UI batches, queue input at `DispatcherPriority.Input`
  and verify it runs before the last batch completes.
- Check final results and relevant cancellation or supersession paths. Use test doubles
  for file transfers. Record timings for diagnosis. Avoid sleeps and machine-specific
  timing assertions.
- For dialog delays, distinguish preparation, first render and subsequent input.
  Dispatcher idle alone cannot establish what appeared on screen.

In the PR, explain what remains on the dispatcher and how it was verified. Check the
Windows x64 and ARM64 [Verify.ps1](Verify.ps1) runs in CI and report any gaps.
[Issue #111](https://github.com/ixylon88/FileScope/issues/111) tracks follow-up work.
[PR #112](https://github.com/ixylon88/FileScope/pull/112) records the baseline.
