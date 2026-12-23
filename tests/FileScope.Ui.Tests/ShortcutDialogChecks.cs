using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using FileScope.Core.Files;

namespace FileScope.Ui.Tests;

internal static class ShortcutDialogChecks
{
    public static void CheckF1(Window owner)
    {
        var binding = owner.InputBindings.OfType<KeyBinding>().Single(key => key.Key == Key.F1);
        var opened = false;
        WpfTestHost.InspectOwnedDialogs(owner, window =>
        {
            var dialog = Assert.IsInstanceOfType<ShortcutsDialog>(window);
            opened = true;
            var tabs = (TabControl)dialog.FindName("HelpTabs");
            Assert.AreEqual(0, tabs.SelectedIndex);
            tabs.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(tabs)!, Environment.TickCount, Key.End)
                { RoutedEvent = Keyboard.KeyDownEvent });
            Assert.AreEqual(1, tabs.SelectedIndex);
            Assert.IsFalse(((Expander)dialog.FindName("FileMoveHelp")).IsExpanded);
            tabs.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(tabs)!, Environment.TickCount, Key.Escape)
                { RoutedEvent = Keyboard.KeyDownEvent });
            Assert.IsFalse(dialog.IsVisible);
        }, () => ((RoutedCommand)binding.Command).Execute(null, owner));
        Assert.IsTrue(opened);
    }

    public static void Check(ShortcutsDialog dialog, LocalizationService strings, string[] actions, params string[] extraSelection)
    {
        CheckText("HelpTitle", dialog.Title);
        var tabs = (TabControl)dialog.FindName("HelpTabs");
        Assert.AreEqual(0, tabs.SelectedIndex);
        CheckText("ShortcutsTitle", ((TabItem)tabs.Items[0]).Header);
        CheckText("QuickGuide", ((TabItem)tabs.Items[1]).Header);
        CheckText("ShortcutsHint", ((TextBlock)dialog.FindName("ShortcutsHintText")).Text);
        CheckText("ShortcutsCloseHint", ((TextBlock)dialog.FindName("ShortcutsCloseHintText")).Text);
        var close = (Button)dialog.FindName("CloseShortcutsButton");
        CheckText("Close", close.Content);
        Assert.IsTrue(close.IsCancel && close.IsDefault);
        Assert.AreEqual(strings.Culture.IetfLanguageTag, dialog.Language.IetfLanguageTag, ignoreCase: true);

        CheckGroup("Actions", [.. actions, "Cancel", "Exit", "Help"]);
        Assert.AreEqual("Esc", strings["ShortcutCancelKeys"]);
        Assert.AreEqual("Alt+F4", strings["ShortcutExitKeys"]);
        Assert.AreNotEqual(strings["ShortcutCancelAction"], strings["ShortcutExitAction"]);
        CheckGroup("Navigation", ["TableEnds", "Page", "RowEnds", "Rows"]);
        CheckGroup("Selection", ["SelectAll", "Extend", "Copy", .. extraSelection]);

        var shortcutsInset = CheckTabInset();
        tabs.SelectedIndex = 1;
        dialog.UpdateLayout();
        Assert.AreEqual(shortcutsInset, CheckTabInset(), 1d, "Both help pages must start at the same horizontal position.");
        var topics = ((Panel)dialog.FindName("GuideTopics")).Children.Cast<Expander>().ToArray();
        var duplicateFinder = actions.Contains("Scan");
        Assert.HasCount(duplicateFinder ? 5 : 3, topics);
        var moveHelp = (Expander)dialog.FindName("FileMoveHelp");
        Assert.AreSame(moveHelp, topics[0]);
        Assert.IsFalse(moveHelp.IsExpanded);
        CheckText("FileMoveHelpHeading", moveHelp.Header);
        moveHelp.IsExpanded = true;
        CheckText("FileMoveDestinationHelp", ((TextBlock)dialog.FindName("MoveDestination")).Text);
        CheckText("FileMoveLockHelp", ((TextBlock)dialog.FindName("MoveLocks")).Text);
        CheckText("FileMoveVolumeHelp", ((TextBlock)dialog.FindName("MoveVolumes")).Text);
        moveHelp.IsExpanded = false;

        var search = topics[1];
        Assert.IsFalse(search.IsExpanded);
        CheckText("ResultSearchHeading", search.Header);
        search.IsExpanded = true;
        var searchContent = ((Panel)search.Content).Children;
        var example = (TextBlock)searchContent[0];
        CheckText("ResultSearchHelp", example.Text);
        Assert.Contains("test.txt", example.Text);
        Assert.Contains(@"test2\asdf.txt", example.Text);
        Assert.AreEqual(TextWrapping.Wrap, example.TextWrapping);
        CheckText("SearchTooltipHelp", ((TextBlock)searchContent[1]).Text);
        string[] fields = duplicateFinder
            ? ["SearchPathHelp", "SearchHashHelp", "SearchSignatureHelp", "SearchDiagnosticHelp", "SearchComparisonHelp"]
            : ["SearchPathHelp", "SearchHashHelp", "SearchSignatureHelp", "SearchCatalogHelp", "SearchPropertyHelp", "SearchDiagnosticHelp"];
        var entries = searchContent.OfType<DockPanel>().ToArray();
        Assert.HasCount(fields.Length, entries);
        for (var i = 0; i < entries.Length; i++)
        {
            CheckText(fields[i], ((TextBlock)entries[i].Children[1]).Text);
            var glyph = (System.Windows.Shapes.Path)entries[i].Children[0];
            Assert.IsNotNull(glyph.Data);
            Assert.IsNotNull(glyph.Stroke);
        }
        search.IsExpanded = false;

        if (duplicateFinder)
        {
            var cleanup = topics[2];
            Assert.IsFalse(cleanup.IsExpanded);
            CheckText("CleanupHelp", cleanup.Header);
            cleanup.IsExpanded = true;
            var help = ((Panel)cleanup.Content).Children.Cast<TextBlock>().Select(block => block.Text).ToArray();
            CheckText("HelpAllStreams", help[0]);
            CheckText("HelpMainStreamOnly", help[1]);
            CheckText("CleanupExample", help[2]);
            Assert.Contains(strings["AllStreams"], help[2]);
            Assert.Contains(strings["MainStreamOnly"], help[2]);
            cleanup.IsExpanded = false;

            var priorities = topics[3];
            CheckText("PriorityTitle", priorities.Header);
            var guide = ((Panel)priorities.Content).Children.Cast<TextBlock>().ToArray();
            CheckText("PriorityGuide", guide[0].Text);
            CheckText("PriorityHelp", guide[1].Text);
            CheckText("PrioritySafe", guide[2].Text);

            var remove = topics[4];
            CheckText("RemoveFromSession", remove.Header);
            var paragraphs = ((Panel)remove.Content).Children.Cast<TextBlock>().ToArray();
            CheckText("RemoveFromSessionHint", paragraphs[0].Text);
            CheckText("RemoveFromSessionHelp", paragraphs[1].Text);
        }
        else
        {
            var intake = topics[2];
            Assert.IsFalse(intake.IsExpanded);
            CheckText("IntakeFilterLabel", intake.Header);
            intake.IsExpanded = true;
            dialog.UpdateLayout();
            var examples = (Grid)intake.Content;
            var paragraphs = examples.Children.OfType<TextBlock>().Where(text => Grid.GetColumnSpan(text) == 2).ToArray();
            CheckText("IntakeExamplesIntro", paragraphs[0].Text);
            CheckText("IntakeExamplesFolderHint", paragraphs[1].Text);
            var patterns = examples.Children.OfType<TextBox>().ToArray();
            Assert.HasCount(5, patterns);

            const string inTestFolder = @"C:\test2\asdf.txt";
            string[] paths = ["Setup.EXE", "install.msi", "app.dll", "unitTEST.dll", "debug.dll", "copy.TMP", "app.exe.bak", inTestFolder];
            CheckPattern(0, "IntakeExampleExtensions", "Setup.EXE", "app.dll", "unitTEST.dll", "debug.dll");
            CheckPattern(1, "IntakeExamplePrefixes", "Setup.EXE", "install.msi");
            CheckPattern(2, "IntakeExampleExcludeTest", "Setup.EXE", "install.msi", "app.dll", "debug.dll", "copy.TMP", "app.exe.bak", inTestFolder);
            CheckPattern(3, "IntakeExampleExcludeExtensions", "Setup.EXE", "install.msi", "app.dll", "unitTEST.dll", "debug.dll", inTestFolder);
            CheckPattern(4, "IntakeExampleDlls", "app.dll");
            intake.IsExpanded = false;

            void CheckPattern(int index, string label, params string[] expected)
            {
                var box = patterns[index];
                Assert.IsTrue(box.IsReadOnly && box.Focusable);
                CheckText(label, ((TextBlock)AutomationProperties.GetLabeledBy(box)).Text);
                var (files, excluded) = new FileNameFilter(box.Text).Apply(paths);
                CollectionAssert.AreEqual(expected, files.ToArray(), box.Text);
                Assert.AreEqual(paths.Length - expected.Length, excluded, box.Text);
            }
        }
        tabs.SelectedIndex = 0;
        dialog.UpdateLayout();

        double CheckTabInset()
        {
            var viewer = (ScrollViewer)tabs.SelectedContent;
            var content = (FrameworkElement)viewer.Content;
            Assert.IsTrue(viewer.Padding.Left > 0);
            Assert.AreEqual(viewer.Padding.Left, viewer.Padding.Right);
            var left = content.TranslatePoint(new Point(), tabs).X;
            Assert.IsTrue(left >= viewer.Padding.Left - 1, "Help text must be inset from the tab border.");
            return left;
        }

        void CheckGroup(string group, string[] shortcuts)
        {
            var heading = (TextBlock)dialog.FindName("ShortcutsGroup" + group);
            CheckText("ShortcutsGroup" + group, heading.Text);

            var rows = ((StackPanel)dialog.FindName(group + "List")).Children.Cast<HeaderedContentControl>().ToArray();
            Assert.HasCount(shortcuts.Length, rows, group);
            for (int i = 0; i < shortcuts.Length; i++)
            {
                CheckText($"Shortcut{shortcuts[i]}Keys", rows[i].Header);
                CheckText($"Shortcut{shortcuts[i]}Action", rows[i].Content);
            }
        }

        void CheckText(string key, object? actual)
        {
            var translation = strings[key];
            Assert.AreNotEqual($"[{key}]", translation, $"Missing shortcut text for {key}.");
            Assert.AreEqual(translation, actual, $"{strings.Culture.Name}/{key}");
        }
    }
}
