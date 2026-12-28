using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task VerticalArrowsVisitHeadersAndOnlyTheRowsOfExpandedFilteredGroups() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        string[] names = ["show-a", "hidden", "show-b"];
        model.Replace(Enumerable.Range(1, 3).SelectMany(group => names
            .Select(name => new FoundFile($@"C:\{group}\{name}", new("root", 1)) { Group = group, Variant = group })));
        model.SearchText = "show";
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        var window = ShowResults(model, new ThemeService(app));
        var grid = (DataGrid)window.FindName("Files");
        window.UpdateLayout();
        var groups = grid.Items.Groups.Cast<CollectionViewGroup>().ToArray();
        var headers = groups.Select(group =>
        {
            var expander = VisualChildren<Expander>(grid).Single(e => e.DataContext == group);
            expander.IsExpanded = group != groups[1];
            return (ToggleButton)expander.Template.FindName("HeaderSite", expander);
        }).ToArray();
        window.UpdateLayout();

        Assert.IsTrue(headers[0].Focus());
        Row(Key.Down, groups[0].Items[0]);
        Row(Key.Down, groups[0].Items[1]);
        Header(Key.Down, 1);
        Header(Key.Down, 2);
        Row(Key.Down, groups[2].Items[0]);
        Header(Key.Up, 2);
        Header(Key.Up, 1);
        Row(Key.Up, groups[0].Items[1]);
        Row(Key.Up, groups[0].Items[0]);
        Header(Key.Up, 0);
        Assert.AreEqual(0, model.MarkedCount);
        Assert.IsFalse(((Expander)headers[1].TemplatedParent).IsExpanded);

        void Header(Key key, int index)
        {
            PressKey(key);
            Assert.AreSame(headers[index], Keyboard.FocusedElement);
        }

        void Row(Key key, object file)
        {
            PressKey(key);
            var cell = Assert.IsInstanceOfType<DataGridCell>(Keyboard.FocusedElement);
            Assert.AreSame(file, cell.DataContext);
            Assert.AreSame(file, grid.SelectedItem);
        }
    });

    [TestMethod]
    public Task ArrowsReachVirtualizedGroupHeadersWithoutExpandingThem() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace(Enumerable.Range(1, 100).SelectMany(group => Enumerable.Range(1, 2)
            .Select(file => new FoundFile($@"C:\{group}\{file}", new("root", 1)) { Group = group, Variant = group })));
        var window = ShowResults(model, new ThemeService(app));
        window.Height = 530;
        window.UpdateLayout();
        var grid = (DataGrid)window.FindName("Files");
        var groups = grid.Items.Groups;
        var top = VisualChildren<Expander>(grid).Single(expander => expander.DataContext == groups[0]);
        Assert.IsTrue(((ToggleButton)top.Template.FindName("HeaderSite", top)).Focus());

        for (var step = 1; step <= 45; step++)
        {
            PressKey(Key.Down);
            DrainLayout();
            Assert.AreSame(groups[step], Assert.IsInstanceOfType<ToggleButton>(Keyboard.FocusedElement).DataContext);
        }

        PressKey(Key.Up);
        Assert.AreSame(groups[44], Assert.IsInstanceOfType<ToggleButton>(Keyboard.FocusedElement).DataContext);
        Assert.IsFalse(VisualChildren<Expander>(grid).Any(group => group.IsExpanded));
        Assert.IsLessThan(groups.Count, VisualChildren<GroupItem>(grid).Count());
        Assert.AreEqual(0, model.MarkedCount);
    });

    [TestMethod]
    public Task SpaceTogglesOnlyTheFocusedGroupOrFile() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt(@"C:\archive\setup.exe", 3), FileAt(@"C:\backup\setup.exe", 1)]);
        var window = ShowResults(model, new ThemeService(app));
        var grid = (DataGrid)window.FindName("Files");
        window.UpdateLayout();
        var group = VisualChildren<Expander>(grid).Single();
        var header = (ToggleButton)group.Template.FindName("HeaderSite", group);
        var changes = 0;
        group.Expanded += (_, _) => changes++;
        group.Collapsed += (_, _) => changes++;

        Assert.IsTrue(header.Focus());
        PressKey(Key.Space);
        DrainLayout();
        CheckGroupState(group, expanded: true);
        Assert.AreEqual(1, changes);
        Assert.AreEqual(0, model.MarkedCount);

        var file = model.Rows[1];
        var cell = VisualChildren<DataGridCell>(grid).Single(c => c.Column == grid.Columns[1] && c.DataContext == file);
        var box = VisualChildren<CheckBox>(grid).Single(c => c.DataContext == file);
        var markChanges = 0;
        file.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(ResultRow.Marked)) markChanges++; };
        Assert.IsTrue(cell.Focus());
        PressKey(Key.Space);
        Assert.IsTrue(box.IsChecked);
        Assert.IsTrue(file.Marked);
        Assert.AreEqual(1, markChanges);
        Assert.AreEqual(1, model.MarkedCount);

        PressKey(Key.Space);
        Assert.IsFalse(box.IsChecked);
        Assert.AreEqual(2, markChanges);
        Assert.AreEqual(0, model.MarkedCount);
        Assert.AreEqual(1, changes);

        Assert.IsTrue(header.Focus());
        PressKey(Key.Space);
        CheckGroupState(group, expanded: false);
        Assert.AreEqual(2, changes);
        Assert.AreEqual(0, model.MarkedCount);
    });

    [TestMethod]
    public Task TableShortcutsSelectAndCopyFilteredRowsIndependentlyOfRecycleMarks() => WpfTestHost.RunAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        var single = new FoundFile(@"C:\single\match-single.bin", new("search", 0));
        model.Replace([FileAt(@"C:\archive\match-a.bin", 3), FileAt(@"C:\backup\match-b.bin", 2),
            FileAt(@"C:\download\match-c.bin", 1), single, FileAt(@"C:\other.bin", 0)]);
        var window = ShowResults(model, new ThemeService(app));
        window.FilterField.Editor.Text = "match";
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        var grid = ExpandResults(window);
        var files = model.View.Cast<ResultRow>().ToArray();
        Assert.HasCount(4, files);

        var first = VisualChildren<DataGridCell>(grid).Single(cell => cell.Column == grid.Columns[1] && cell.DataContext == files[0]);
        Assert.IsTrue(first.Focus());
        PressKey(Key.Down);
        Assert.AreSame(files[1], grid.SelectedItem);
        PressKey(Key.Up, ModifierKeys.Shift);
        CollectionAssert.AreEquivalent(files[..2], grid.SelectedItems.Cast<ResultRow>().ToArray());
        PressKey(Key.Down, ModifierKeys.Shift);
        Assert.HasCount(1, grid.SelectedItems);

        var panel = new SelectedFileDetailsChecks(window);
        var details = panel.Editor;
        panel.Expander.IsExpanded = true;
        window.UpdateLayout();
        Assert.IsTrue(details.Focus());
        PressKey(Key.A, ModifierKeys.Control);
        Assert.AreEqual(files[1].Details, details.SelectedText);
        Assert.IsTrue(ApplicationCommands.Copy.CanExecute(null, details));
        Assert.HasCount(1, grid.SelectedItems);

        var singlesGroup = VisualChildren<Expander>(grid).Single(group => AutomationProperties.GetName(group) == strings["Singles"]);
        singlesGroup.IsExpanded = false;
        window.UpdateLayout();
        Assert.IsTrue(first.Focus());
        PressKey(Key.A, ModifierKeys.Control);
        CollectionAssert.AreEquivalent(files, grid.SelectedItems.Cast<ResultRow>().ToArray());
        Assert.IsFalse(singlesGroup.IsExpanded);
        Assert.AreEqual("", details.Text);
        Assert.AreEqual(0, model.MarkedCount);
        Assert.IsFalse(window.RecycleCommand.CanExecute(null));

        // Capture the actual clipboard rows. Stop before WPF replaces the user's system clipboard.
        var names = new List<object?>();
        var paths = new List<object?>();
        var captured = new OperationCanceledException("Clipboard rows captured.");
        grid.CopyingRowClipboardContent += (_, row) =>
        {
            names.Add(row.ClipboardRowContent[0].Content);
            paths.Add(row.ClipboardRowContent[^1].Content);
            if (names.Count == files.Length + 1) throw captured;
        };

        Assert.AreSame(captured, Assert.ThrowsExactly<OperationCanceledException>(() => PressKey(Key.C, ModifierKeys.Control)));
        CollectionAssert.AreEqual(new[] { strings["Column_Name"] }.Concat(files.Select(row => row.File.Name)).ToArray(), names.ToArray());
        CollectionAssert.AreEqual(new[] { strings["Path"] }.Concat(files.Select(row => row.File.Path)).ToArray(), paths.ToArray());
    });

    private static void WithKeyboardState(ModifierKeys modifier, Action<byte[]> send)
    {
        var original = new byte[256];
        Assert.AreNotEqual(0, GetKeyboardState(original));

        // Both mouse and keyboard gestures read modifiers from this STA thread's input queue.
        var state = new byte[256];
        if (modifier == ModifierKeys.Shift) state[0x10] = state[KeyInterop.VirtualKeyFromKey(Key.LeftShift)] = 0x80;
        if (modifier == ModifierKeys.Control) state[0x11] = state[KeyInterop.VirtualKeyFromKey(Key.LeftCtrl)] = 0x80;

        try
        {
            Assert.AreNotEqual(0, SetKeyboardState(state));
            send(state);
        }
        finally
        {
            Assert.AreNotEqual(0, SetKeyboardState(original));
        }
    }

    private static void PressKey(Key key, ModifierKeys modifier = ModifierKeys.None)
    {
        WithKeyboardState(modifier, state =>
        {
            var virtualKey = KeyInterop.VirtualKeyFromKey(key);
            state[virtualKey] = 0x80;
            Assert.AreNotEqual(0, SetKeyboardState(state));
            Route(Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent);

            // A native ToggleButton clicks when Space is released. Focus can change on key-down.
            state[virtualKey] = 0;
            Assert.AreNotEqual(0, SetKeyboardState(state));
            Route(Keyboard.PreviewKeyUpEvent, Keyboard.KeyUpEvent);
        });

        void Route(RoutedEvent preview, RoutedEvent bubble)
        {
            var target = Assert.IsInstanceOfType<UIElement>(Keyboard.FocusedElement);
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, Environment.TickCount, key)
            { RoutedEvent = preview };
            target.RaiseEvent(args);
            if (args.Handled) return;
            args.RoutedEvent = bubble;
            target.RaiseEvent(args);
        }
    }

#pragma warning disable SYSLIB1054 // Keep the test project free of unsafe code.
    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetKeyboardState([Out] byte[] state);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SetKeyboardState([In] byte[] state);
#pragma warning restore SYSLIB1054
}
