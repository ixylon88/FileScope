using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargePriorityEditsRespectExplicitDescendantsAndPreviewOnlyTheLatestDraft(int fileCount) =>
        WithLargePriorityEditor(fileCount, (dialog, tree, strings) =>
        {
            var editor = dialog.Editor;
            var input = dialog.PriorityInput;
            var library = tree.Select("Library");
            var pinned = library.Children.Single(node => node.Name == "01");
            var original = editor.Draft;
            Assert.IsEmpty(input.Text);
            Assert.AreEqual(dialog.Before.Text, dialog.After.Text);
            Assert.Contains(strings.Format("Counts", 0, 0), dialog.Before.Text);

            // The pinned branch has the same number as the root, but owns that value.
            var inactive = editor.Inactive;
            tree.Measure("type-1", () => input.Text = "1");
            Assert.AreEqual(fileCount / 400, pinned.DuplicateCount);
            var candidates = fileCount / 4 - pinned.DuplicateCount;
            CheckLibrary(1, candidates);
            tree.Measure("type-10", () => input.Text = "10");
            Assert.IsTrue(library.IsExplicit);
            Assert.AreEqual(10, editor.Draft.Overrides[library.Path].Priority);
            CheckLibrary(10, 0);

            var valid = editor.Draft;
            input.Text = "2147483648";
            DrainLayout();
            Assert.IsFalse(editor.Valid);
            Assert.IsFalse(dialog.ApplyCommand.CanExecute(null));
            Assert.IsFalse(dialog.ExportCommand.CanExecute(null));
            Assert.IsFalse(dialog.DuplicatesOnly.IsEnabled);
            Assert.AreSame(valid, editor.Draft);
            tree.Measure("inherit", () => dialog.InheritCommand.Execute(null));
            Assert.IsEmpty(input.Text);
            Assert.IsTrue(editor.Valid && dialog.DuplicatesOnly.IsEnabled);
            Assert.IsFalse(library.IsExplicit);
            Assert.AreEqual(tree.Root.Source, library.Source);
            Assert.HasCount(original.Overrides.Count, editor.Draft.Overrides);
            CheckLibrary(10, 0);

            var one = tree.Select("One");
            tree.Measure("one-folder", () => input.Text = "1");
            Assert.AreEqual(1, one.Source.Priority);
            Assert.Contains(strings.Format("Counts", 1, 1), dialog.After.Text);
            var skipped = new List<Lazy<FolderPriorities>>();
            tree.Measure("rapid-edit", () =>
            {
                input.Text = "10";
                skipped.Add(editor.Snapshot);
                input.Text = "11";
                skipped.Add(editor.Snapshot);
                input.Text = "10";
            });
            Assert.HasCount(2, skipped);
            Assert.IsTrue(skipped.All(snapshot => !snapshot.IsValueCreated));
            Assert.AreSame(inactive, editor.Inactive);
            Assert.AreEqual(10, editor.Draft.Overrides[one.Path].Priority);
            Assert.AreEqual(dialog.Before.Text, dialog.After.Text);
            Assert.IsFalse(original.Overrides.ContainsKey(one.Path));

            // A worker holding an old snapshot cannot prevent a new edit. The
            // last snapshot remains independent even after the input changes.
            var dispatcher = dialog.Dispatcher;
            using var gate = new JobGate();
            var paused = new Lazy<FolderPriorities>(() =>
            {
                if (!dispatcher.CheckAccess()) gate.Hold();
                return skipped[1].Value;
            });
            var estimate = dialog.EstimateAsync(paused, CancellationToken.None);
            try
            {
                WpfTestHost.PumpUntil(() => gate.Entered || estimate.IsCompleted);
                Assert.IsTrue(gate.Entered);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsFalse(estimate.IsCompleted);
                    input.Text = "12";
                    Assert.AreEqual(12, one.Source.Priority);
                    Assert.IsFalse(dialog.ApplyCommand.CanExecute(null));
                });
            }
            finally
            {
                gate.Release();
                WpfTestHost.PumpUntil(() => estimate.IsCompleted, timeoutSeconds: 60);
            }
            Assert.Contains(strings.Format("Counts", 1, 1), estimate.GetAwaiter().GetResult());
            Assert.AreEqual(11, skipped[1].Value.Overrides[one.Path].Priority);
            Assert.IsFalse(skipped[0].IsValueCreated);
            Assert.AreEqual(12, one.Source.Priority);

            // Close with another estimate pending. No draft may escape the dialog.
            input.Text = "4";
            Assert.IsFalse(dialog.ApplyCommand.CanExecute(null));

            void CheckLibrary(int priority, int count)
            {
                Assert.AreEqual(priority, library.Source.Priority);
                Assert.IsTrue(pinned.IsExplicit);
                Assert.AreEqual(original.Overrides[pinned.Path], pinned.Source);
                Assert.IsTrue(tree.Nodes.All(node => node.Parent == null ||
                    node.Source == editor.Draft.Overrides.GetValueOrDefault(node.Path, node.Parent.Source)));
                Assert.Contains(strings.Format("Counts", count, count), dialog.After.Text);
                Assert.AreEqual(@"E:\Offline", editor.Inactive.Single());
            }
        });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargePriorityTreeFilterPreservesHiddenOverridesAndDropsHiddenSelection(int fileCount) =>
        WithLargePriorityEditor(fileCount, (dialog, tree, _) =>
        {
            var editor = dialog.Editor;
            var peer = new CheckBoxAutomationPeer(dialog.DuplicatesOnly);
            var toggle = (IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!;
            var library = tree.Root.Children.Single(node => node.Name == "Library");
            var roots = editor.Roots;
            var matching = tree.Nodes.Select(node => node.Children).ToArray();
            var changed = tree.Nodes.Count(node => node.Branches.Any(child => child.DuplicateCount == 0));
            Assert.AreEqual(fileCount / 4 + 102, changed);
            library.IsExpanded = true;
            DrainLayout();
            CheckView(true);
            tree.Measure("all-folders", toggle.Toggle, expectedChildren: changed);
            CheckView(false);

            var singles = tree.Select("Archive");
            dialog.PriorityInput.Text = "7";
            WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null), timeoutSeconds: 60);
            var draft = editor.Draft;
            var preview = dialog.After.Text;
            tree.Measure("duplicates-only", toggle.Toggle, expectedChildren: changed);
            CheckView(true);
            Assert.AreNotSame(singles, editor.Selected);
            Assert.IsFalse(editor.CanEdit);
            Assert.IsFalse(dialog.PriorityInput.IsEnabled);
            Assert.AreEqual(7, draft.Overrides[singles.Path].Priority);
            Assert.AreEqual(7, singles.Branches[0].Branches[0].Source.Priority);

            tree.Measure("show-again", toggle.Toggle, expectedChildren: changed);
            CheckView(false);
            Assert.AreSame(singles, tree.Select("Archive"));
            Assert.AreEqual("7", dialog.PriorityInput.Text);
            Assert.AreSame(draft, editor.Draft);
            Assert.AreEqual(preview, dialog.After.Text);
            Assert.AreEqual(@"E:\Offline", editor.Inactive.Single());

            // Reverse the filter at input priority while the first pass still has
            // pending notifications. Even a late container must see the new mode.
            var before = tree.ChildChanges;
            var reverse = dialog.Dispatcher.InvokeAsync(() =>
            {
                var sent = tree.ChildChanges - before;
                Assert.IsTrue(sent > 0 && sent < changed);
                Assert.IsTrue(editor.DuplicatesOnly);
                Assert.IsEmpty(library.Children[^1].Children[^1].Children);
                editor.Selected = singles;
                Assert.IsNull(editor.Selected);
                toggle.Toggle();
                return sent;
            }, DispatcherPriority.Input);
            toggle.Toggle();
            DrainLayout();
            Assert.IsTrue(reverse.Task.IsCompleted);
            Assert.AreEqual(before + reverse.Task.GetAwaiter().GetResult() + changed, tree.ChildChanges);
            CheckView(false);
            Assert.AreSame(draft, editor.Draft);

            before = tree.ChildChanges;
            var close = dialog.Dispatcher.InvokeAsync(() =>
            {
                dialog.CloseCommand.Execute(null);
                return tree.ChildChanges;
            }, DispatcherPriority.Input);
            toggle.Toggle();
            DrainLayout();
            Assert.IsTrue(close.Task.IsCompletedSuccessfully);
            Assert.IsTrue(close.Result > before && close.Result < before + changed);
            Assert.AreEqual(close.Result, tree.ChildChanges);
            Assert.IsFalse(dialog.IsVisible);

            void CheckView(bool duplicatesOnly)
            {
                Assert.AreEqual(duplicatesOnly, editor.DuplicatesOnly);
                Assert.AreSame(roots, editor.Roots);
                if (duplicatesOnly) Assert.IsTrue(tree.Nodes.Select(node => node.Children).SequenceEqual(matching));
                Assert.AreEqual<bool?>(duplicatesOnly, dialog.DuplicatesOnly.IsChecked);
                Assert.IsTrue(library.IsExpanded);
                Assert.AreEqual(fileCount / 2, tree.Root.DuplicateCount);
                Assert.IsTrue(tree.Nodes.All(node => node.Children.SequenceEqual(
                    node.Branches.Where(child => !duplicatesOnly || child.DuplicateCount > 0))));
            }
        });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargePriorityProfileKeepsOfflinePathsAndSkipsSupersededSnapshots(int fileCount) =>
        WithLargePriorityEditor(fileCount, (dialog, tree, strings) =>
        {
            var editor = dialog.Editor;
            var one = tree.Select("One");
            var load = Task.Run(() => editor.PrepareProfile(Enumerable.Range(0, fileCount)
                .Select(i => new SearchRoot($@"E:\Offline\{i:D6}", i))));
            WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
            editor.Load(load.GetAwaiter().GetResult());
            DrainLayout();
            var inactive = editor.Inactive;
            Assert.HasCount(fileCount, inactive);
            Assert.AreEqual(@"E:\Offline\000000", inactive[0]);

            var clock = new Stopwatch();
            var input = dialog.Dispatcher.InvokeAsync(() => (clock.Elapsed, Ready: dialog.ApplyCommand.CanExecute(null)),
                DispatcherPriority.Input);
            clock.Start();
            dialog.PriorityInput.Text = "12";
            var skipped = editor.Snapshot;
            dialog.PriorityInput.Text = "1";
            var returned = clock.Elapsed;
            Assert.IsFalse(editor.Snapshot.IsValueCreated);
            WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null), timeoutSeconds: 60);
            clock.Stop();
            Assert.IsTrue(input.Task.IsCompletedSuccessfully);
            Assert.IsFalse(input.Result.Ready);
            Assert.IsFalse(skipped.IsValueCreated);
            Assert.IsTrue(editor.Snapshot.IsValueCreated);
            Assert.AreSame(inactive, editor.Inactive);
            Assert.HasCount(fileCount + 1, editor.Draft.Overrides);
            Assert.AreEqual(1, editor.Draft.Overrides[one.Path].Priority);
            Assert.AreEqual(fileCount - 1, editor.Draft.Overrides[inactive[^1]].Priority);
            Assert.Contains(strings.Format("Counts", 1, 1), dialog.After.Text);
            Console.WriteLine($"DF priority profile {fileCount} files, {inactive.Count} offline paths, " +
                $"two edits returned {returned.TotalMilliseconds:F1} ms, first input {input.Result.Elapsed.TotalMilliseconds:F1} ms, " +
                $"ready {clock.Elapsed.TotalMilliseconds:F1} ms.");
        });

    [TestMethod]
    public Task FolderFilterReusesRootViewsAndLeavesUnchangedChildrenAlone() =>
        WpfTestHost.RunWithBindingChecksAsync((_, _) =>
        {
            var photos = new SearchRoot(@"D:\Photos", 10);
            var archive = new SearchRoot(@"E:\Archive", 5);
            var model = new ResultsViewModel();
            model.Replace([Photo(photos, @"A\one"), Photo(photos, @"B\two"), Photo(archive, "single", 0)]);
            var editor = PrepareEditor(model);
            var dialog = new FolderPriorityWindow(model, editor, CleanupRule.AllStreams, Store.FolderProfiles,
                FolderProfile.Empty, null, new FileShellService());
            dialog.Show();
            WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null));
            var matches = editor.Roots;
            var root = matches.Single();
            var children = root.Children;
            var events = 0;
            root.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(FolderNode.Children)) events++;
            };

            editor.DuplicatesOnly = false;
            DrainLayout();
            var all = editor.Roots;
            Assert.HasCount(2, dialog.Folders.Items);
            Assert.AreSame(root, all[0]);
            Assert.AreEqual(archive.Path, all[1].Path);
            Assert.AreSame(children, root.Children);
            editor.DuplicatesOnly = true;
            DrainLayout();
            Assert.AreSame(matches, editor.Roots);
            Assert.AreSame(root, dialog.Folders.Items.Cast<FolderNode>().Single());
            editor.DuplicatesOnly = false;
            DrainLayout();
            Assert.AreSame(all, editor.Roots);
            Assert.AreEqual(0, events);
        });

    private Task WithLargePriorityEditor(int fileCount, Action<FolderPriorityWindow, PriorityTreeProbe, LocalizationService> inspect) =>
        WpfTestHost.RunWithBindingChecksAsync((_, strings) =>
        {
            var root = new SearchRoot(@"D:\Photos", 10);
            var priorities = new FolderPriorities([new(@"D:\Photos\Library\01", 10), new(@"E:\Offline", 11)]);
            var files = new FoundFile[fileCount];
            // Each pair has a single file below its Library folder and another in
            // an entirely unmatched branch. One copy has a folder of its own.
            for (var group = 1; group <= fileCount / 4; group++)
            {
                var i = (group - 1) * 4;
                var branch = $@"{group % 100:D2}\{group:D6}";
                files[i] = Photo(root, $@"Library\{branch}\image.jpg", group);
                files[i + 1] = Photo(root, group == 1 ? @"One\image.jpg" : $@"Copies\{branch}\image.jpg", group);
                files[i + 2] = Photo(root, $@"Library\{branch}\Other\single.jpg", 0);
                files[i + 3] = Photo(root, $@"Archive\{branch}\single.jpg", 0);
            }

            var model = new ResultsViewModel();
            var load = model.ReplaceAsync(files, CancellationToken.None, priorities);
            WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
            load.GetAwaiter().GetResult();
            model.Rows[1].Marked = true;
            var dialog = new FolderPriorityWindow(model, PrepareEditor(model), CleanupRule.AllStreams, Store.FolderProfiles,
                FolderProfile.Empty, null, new FileShellService());
            dialog.Show();
            WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null), timeoutSeconds: 60);
            dialog.Remember.IsChecked = true;
            inspect(dialog, new PriorityTreeProbe(dialog, fileCount), strings);
            if (dialog.IsVisible) dialog.CloseCommand.Execute(null);
            DrainLayout();
            Assert.IsFalse(dialog.IsVisible);
            Assert.IsNull(dialog.Prepared);
            Assert.IsFalse(Store.FolderProfiles.ReadAutomatic().Remember);
            Assert.AreSame(priorities, model.Priorities);
            Assert.IsTrue(model.Rows[1].Marked);
            Assert.AreEqual(1, model.MarkedCount);
        });

    private sealed class PriorityTreeProbe
    {
        private readonly FolderPriorityWindow _dialog;
        private readonly int _fileCount;
        private int _sources;
        internal int ChildChanges { get; private set; }

        internal FolderNode Root { get; }
        internal List<FolderNode> Nodes { get; }

        internal PriorityTreeProbe(FolderPriorityWindow dialog, int fileCount)
        {
            _dialog = dialog;
            _fileCount = fileCount;
            Root = dialog.Editor.Roots.Single();
            var nodes = new List<FolderNode> { Root };
            PropertyChangedEventHandler observe = (_, args) =>
            {
                if (args.PropertyName == nameof(FolderNode.Source)) _sources++;
                if (args.PropertyName == nameof(FolderNode.Children)) ChildChanges++;
            };
            for (var i = 0; i < nodes.Count; i++)
            {
                nodes.AddRange(nodes[i].Branches);
                nodes[i].PropertyChanged += observe;
            }
            // Three sets of 100 numbered folders, three branches and the root sit above the per-file folders.
            Assert.HasCount(fileCount + 304, nodes);
            Nodes = nodes;
        }

        internal FolderNode Select(string name)
        {
            var parent = Assert.IsInstanceOfType<TreeViewItem>(_dialog.Folders.ItemContainerGenerator.ContainerFromItem(Root));
            var folder = Root.Children.Single(node => node.Name == name);
            var item = Assert.IsInstanceOfType<TreeViewItem>(parent.ItemContainerGenerator.ContainerFromItem(folder));
            item.IsSelected = true;
            DrainLayout();
            Assert.AreSame(folder, _dialog.Editor.Selected);
            Assert.IsTrue(_dialog.PriorityInput.IsEnabled);
            return folder;
        }

        internal void Measure(string operation, Action change, int expectedChildren = 0)
        {
            // Keep the delayed cleanup estimate separate from the cost of updating the tree.
            _sources = ChildChanges = 0;
            var clock = new Stopwatch();
            var input = _dialog.Dispatcher.InvokeAsync(() => (clock.Elapsed, Changes: _sources + ChildChanges,
                Ready: _dialog.ApplyCommand.CanExecute(null)), DispatcherPriority.Input);
            clock.Start();
            change();
            var returned = clock.Elapsed;
            if (expectedChildren == 0) Assert.IsFalse(_dialog.Editor.Snapshot.IsValueCreated);
            DrainLayout();
            var idle = clock.Elapsed;
            Assert.IsTrue(input.Task.IsCompletedSuccessfully);
            WpfTestHost.PumpUntil(() => _dialog.ApplyCommand.CanExecute(null), timeoutSeconds: 60);
            clock.Stop();
            Assert.AreEqual(expectedChildren, ChildChanges);
            if (expectedChildren > 0)
            {
                Assert.AreEqual(0, _sources);
                Assert.IsTrue(input.Result.Changes > 0 && input.Result.Changes < expectedChildren,
                    "Input must run between tree notification batches.");
            }
            else
            {
                Assert.IsFalse(input.Result.Ready, "The dispatcher must accept input before the new estimate is ready.");
                Assert.IsTrue(_dialog.Editor.Snapshot.IsValueCreated);
                var edits = operation == "rapid-edit" ? 3 : 1;
                Assert.AreEqual(edits, _sources, "Only the edited row of this collapsed branch needs a notification.");
            }
            Console.WriteLine($"DF priority editor {_fileCount} files, {Nodes.Count} folders, {operation}, " +
                $"return {returned.TotalMilliseconds:F1} ms, first input {input.Result.Elapsed.TotalMilliseconds:F1} ms " +
                $"after {input.Result.Changes} changes, idle {idle.TotalMilliseconds:F1} ms, " +
                $"ready {clock.Elapsed.TotalMilliseconds:F1} ms, sources {_sources}, children {ChildChanges}.");
        }
    }
}
