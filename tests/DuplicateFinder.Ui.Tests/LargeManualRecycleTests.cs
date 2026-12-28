using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Models;
using FileScope.Core.Files;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(10_000, "all")]
    [DataRow(100_000, "all")]
    [DataRow(10_000, "hidden")]
    [DataRow(100_000, "hidden")]
    [DataRow(10_000, "evidence")]
    [DataRow(100_000, "evidence")]
    public Task LargeManualConfirmationListsCheckedPathsAndWarnsBeforeCancellation(int fileCount, string scenario) =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var files = ExpansionFiles(fileCount);
            var pairs = fileCount / 2 - 1;
            var evidence = scenario == "evidence";
            if (evidence)
            {
                // A matching main stream alone cannot protect a different stream variant.
                files[8].Streams = files[9].Streams = StreamComparison.Different;
                files[9].Variant = fileCount;
            }

            // Only D:\Copies is visible. The originals come first in scan order within each pair.
            var model = RemovalTable(files, copiesOnly: true);
            if (scenario == "all") SetMarks(model, true);
            else
            {
                for (var i = 0; i < fileCount - 2; i += 2) model.Rows[i].Marked = true;
            }
            if (evidence)
            {
                model.RemoveMoved([
                    new(files[1], false, "Missing") { MissingCopies = [files[1].Path] },
                    new(files[3], false, "Changed") { ChangedCopies = [files[3].Path] },
                    new(files[5], false, "No confirmation", Unconfirmed: true),
                    new(files[7], false, "Not found") { NotFound = new(files[7].Path, false) }
                ]);
                model.RemoveMoved([new(files[5], false, "Access denied on retry")]);
                model.Rows[^3].Marked = model.Rows[^2].Marked = true;
            }

            // One warning per fully checked variant, plus one per checked single.
            // Evidence leaves four originals without a reliable peer. Add the
            // split variant, the fully marked final pair and the visible single.
            var warnings = scenario switch { "all" => pairs + 2, "hidden" => 0, _ => 4 + 1 + 1 + 1 };
            var hidden = scenario == "all" ? pairs + 1 : pairs;
            var expected = scenario == "all" ? files : files.Where((_, i) =>
                (i % 2 == 0 && i < fileCount - 2) || (evidence && (i == fileCount - 3 || i == fileCount - 2))).ToArray();
            var paths = expected.Select(file => file.Path).ToArray();
            var prompt = strings.Format("ManualPrompt", paths.Length);
            if (warnings > 0) prompt += Environment.NewLine + strings.Format("LastCopy", warnings);

            var scanner = new FinishingScanner();
            var bin = new RecordingRecycleBin();
            var window = ShowResults(model, new ThemeService(app),
                new Preferences { Roots = [files[0].Root, files[1].Root], ShowWholeGroups = false },
                recycleBin: bin, scanner: scanner);
            var selected = model.Rows[11];
            window.Files.SelectedItem = selected;
            DrainLayout();
            Assert.AreEqual(fileCount / 2, model.VisibleCount);
            Assert.AreEqual(paths.Length, model.MarkedCount);
            Assert.AreEqual(hidden, model.HiddenMarks);
            Assert.Contains(strings.Format("HiddenMarks", hidden), window.Status.Text);
            var changes = 0;
            ((INotifyCollectionChanged)model.View).CollectionChanged += (_, _) => changes++;

            MeasureManualConfirmation(window, $"{fileCount} files, {scenario}", dialog =>
            {
                var confirm = (Button)dialog.FindName("ConfirmButton");
                var cancel = (Button)dialog.FindName("CloseButton");
                Assert.AreSame(dialog.ConfirmCommand, confirm.Command);
                Assert.IsTrue(confirm.IsVisible && confirm.IsEnabled && !confirm.IsDefault);
                Assert.IsTrue(cancel.IsCancel && cancel.IsEnabled);
                Assert.AreEqual(strings["Cancel"], cancel.Content);
                Assert.AreEqual(prompt, ((TextBlock)dialog.FindName("SummaryText")).Text);
                var list = (ListBox)dialog.FindName("Lines");
                Assert.IsTrue(list.Items.Cast<string>().SequenceEqual(paths));
                Assert.IsNotNull(list.ItemContainerGenerator.ContainerFromIndex(0));
                Assert.IsNull(list.ItemContainerGenerator.ContainerFromIndex(paths.Length - 1));
                Assert.IsFalse(window.RecycleCommand.CanExecute(null));
                Assert.IsEmpty(bin.Paths);
                Assert.IsEmpty(FileOperationJournal.PendingFiles(_settingsFolder));
                if (scenario == "hidden") dialog.Close();
                else cancel.Command.Execute(null);
            });

            Assert.AreEqual(0, changes);
            Assert.AreSame(selected, window.Files.SelectedItem);
            Assert.AreEqual(hidden, model.HiddenMarks);
            Assert.AreEqual(paths.Length, model.MarkedCount);
            Assert.IsTrue(model.Rows.Select(row => row.File).SequenceEqual(files));
            Assert.IsEmpty(bin.Paths);
            Assert.IsEmpty(FileOperationJournal.PendingFiles(_settingsFolder));
            Assert.IsFalse(scanner.Started.Task.IsCompleted);

            // Keep the isolated checks from the baseline. The live command now
            // prepares all three results together on a worker.
            var clock = Stopwatch.StartNew();
            var items = model.Manual();
            var selection = clock.Elapsed;
            var last = model.LastCopiesSelected();
            var checkedCopies = clock.Elapsed;
            var collected = items.Select(item => item.File.Path).ToArray();
            clock.Stop();
            Assert.AreEqual(warnings, last);
            Assert.IsTrue(items.All(item => item.Keeper == null));
            CollectionAssert.AreEqual(paths, collected);
            Console.WriteLine($"DF manual steps {fileCount} files, {scenario}, marked {items.Count}, hidden {hidden}, warnings {last}, " +
                $"selection {selection.TotalMilliseconds:F1} ms, last copies {(checkedCopies - selection).TotalMilliseconds:F1} ms, " +
                $"paths {(clock.Elapsed - checkedCopies).TotalMilliseconds:F1} ms.");
        });

    private static void MeasureManualConfirmation(MainWindow window, string label, Action<ReportDialog> inspect)
    {
        var button = (Button)window.FindName("RecycleButton");
        Assert.AreSame(window.RecycleCommand, button.Command);
        Assert.IsTrue(button.IsEnabled);
        var clock = new Stopwatch();
        TimeSpan? opened = null, rendered = null, nextInput = null;
        var dialogs = 0;
        void ObserveOpening(object? sender, EventArgs args)
        {
            var dialog = window.OwnedWindows.OfType<ReportDialog>().SingleOrDefault();
            if (dialog == null) return;
            opened = clock.Elapsed;
            dialog.ContentRendered += (_, _) =>
            {
                rendered ??= clock.Elapsed;
                dialog.Dispatcher.InvokeAsync(() => { nextInput ??= clock.Elapsed; }, DispatcherPriority.Input);
            };
        }

        ComponentDispatcher.EnterThreadModal += ObserveOpening;
        try
        {
            var model = (ResultsViewModel)window.DataContext;
            var input = window.Dispatcher.InvokeAsync(() =>
                (clock.Elapsed, opened.HasValue, model.IsBusy, window.CancelCommand.CanExecute(null)), DispatcherPriority.Input);
            WpfTestHost.InspectOwnedDialogs(window, child =>
            {
                dialogs++;
                inspect(Assert.IsInstanceOfType<ReportDialog>(child));
            }, () =>
            {
                clock.Start();
                button.Command.Execute(null);
                WpfTestHost.PumpUntil(() => window.RecycleCommand.CanExecute(null), timeoutSeconds: 60);
            });
            Assert.AreEqual(1, dialogs);
            Assert.IsNotNull(opened);
            Assert.IsNotNull(rendered);
            Assert.IsNotNull(nextInput);
            Assert.IsTrue(input.Task.IsCompletedSuccessfully);
            var (elapsed, modal, busy, cancellable) = input.Result;
            Assert.IsFalse(modal, "Input must run before the confirmation opens.");
            Assert.IsTrue(busy && cancellable);
            Console.WriteLine($"DF manual dialog {label}, first input {elapsed.TotalMilliseconds:F1} ms, modal at input {modal}, " +
                $"command to modal {opened.Value.TotalMilliseconds:F1} ms, render {(rendered.Value - opened.Value).TotalMilliseconds:F1} ms, " +
                $"next input {(nextInput.Value - rendered.Value).TotalMilliseconds:F1} ms.");
        }
        finally { ComponentDispatcher.EnterThreadModal -= ObserveOpening; }
    }

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task ManualConfirmationRechecksAReplacementAndTransfersOnlyTheUnchangedHiddenFile(int fileCount) =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            // Only two checked paths exist, both private fixtures. The recording
            // bin invokes the real validation callback and never moves a file.
            Directory.CreateDirectory(_settingsFolder);
            var files = ExpansionFiles(fileCount);
            var changed = files[0] = Copy(Path.Combine(_settingsFolder, "visible.bin"), 1, 10);
            var hidden = files[^1] = Copy(Path.Combine(_settingsFolder, "hidden.bin"), 0, 10);
            var facts = new WindowsFileFacts();
            foreach (var file in new[] { changed, hidden })
            {
                File.WriteAllText(file.Path, "same");
                file.Stamp = facts.ReadMetadata(file.Path);
            }

            var model = LoadFilterTable(files);
            model.SelectedKind = ResultKind.Duplicates;
            WaitForFilter(model);
            model.Rows[0].Marked = model.Rows[^1].Marked = true;
            using var gate = new JobGate();
            var bin = new RecordingRecycleBin { AfterRecycle = gate.Hold };
            var window = ShowResults(model, new ThemeService(app), recycleBin: bin);
            var selected = model.Rows[1];
            window.Files.SelectedItem = selected;
            DrainLayout();
            Assert.AreEqual(1, model.HiddenMarks);
            var busy = new List<bool>();
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ResultsViewModel.IsBusy)) busy.Add(model.IsBusy);
            };
            var dialogs = 0;
            WpfTestHost.InspectOwnedDialogs(window, child =>
            {
                var dialog = Assert.IsInstanceOfType<ReportDialog>(child);
                var summary = ((TextBlock)dialog.FindName("SummaryText")).Text;
                var lines = ((ListBox)dialog.FindName("Lines")).Items.Cast<string>().ToArray();
                if (++dialogs == 1)
                {
                    Assert.IsTrue(model.IsBusy && !model.CanMark);
                    Assert.AreEqual(strings.Format("ManualPrompt", 2) + Environment.NewLine + strings.Format("LastCopy", 1), summary);
                    CollectionAssert.AreEqual(new[] { changed.Path, hidden.Path }, lines);
                    Assert.IsEmpty(bin.Paths);
                    Assert.IsEmpty(FileOperationJournal.PendingFiles(_settingsFolder));
                    var replacement = changed.Path + ".new";
                    File.WriteAllText(replacement, "edit");
                    File.Move(replacement, changed.Path, overwrite: true);
                    dialog.ConfirmCommand.Execute(null);
                    return;
                }

                Assert.AreEqual(strings.Format("RecycledCount", 1, 2), summary);
                Assert.HasCount(2, lines);
                Assert.StartsWith($"{strings["Skipped"]} · {changed.Path}", lines[0]);
                Assert.StartsWith($"{strings["Moved"]} · {hidden.Path}", lines[1]);
            }, () =>
            {
                window.RecycleCommand.Execute(null);
                try
                {
                    WpfTestHost.PumpUntil(() => gate.Entered || window.RecycleCommand.CanExecute(null),
                        drainLayout: false, timeoutSeconds: 60);
                    Assert.IsTrue(gate.Entered);
                    WpfTestHost.CheckAtInputPriority(() =>
                    {
                        Assert.AreEqual(1, dialogs);
                        Assert.IsTrue(model.IsBusy && window.CancelCommand.CanExecute(null));
                        Assert.IsFalse(window.RecycleCommand.CanExecute(null));
                        Assert.AreEqual(fileCount, model.Rows.Count);
                        Assert.AreEqual(2, model.MarkedCount);
                        Assert.AreEqual(hidden.Path, bin.Paths.Single());
                    });
                }
                finally { gate.Release(); }
                WpfTestHost.PumpUntil(() => window.RecycleCommand.CanExecute(null), timeoutSeconds: 60);
            });

            Assert.AreEqual(2, dialogs);
            CollectionAssert.AreEqual(new[] { true, false }, busy, "Keep one reservation from preparation through transfer.");
            Assert.IsTrue(gate.Returned);
            Assert.AreEqual(hidden.Path, bin.Paths.Single());
            Assert.AreEqual(fileCount - 1, model.Rows.Count);
            Assert.AreSame(selected, window.Files.SelectedItem);
            Assert.AreSame(changed, model.Manual().Single().File);
            Assert.AreEqual(0, model.HiddenMarks);
            Assert.AreEqual(changed.Path, model.Rows[0].RecycleFailure!.ChangedCopies.Single());
            Assert.IsEmpty(FileOperationJournal.PendingFiles(_settingsFolder));
            Assert.AreEqual("edit", File.ReadAllText(changed.Path));
            Assert.AreEqual("same", File.ReadAllText(hidden.Path));
        });
}
