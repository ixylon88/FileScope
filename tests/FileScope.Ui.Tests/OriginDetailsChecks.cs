using System.IO;
using System.Windows;
using System.Windows.Controls;
using FileScope.TestSupport;

namespace FileScope.Ui.Tests;

internal static class OriginDetailsChecks
{
    internal static async Task WithFilesAsync(Func<string, string, Task> scenario)
    {
        var folder = Directory.CreateTempSubdirectory("FileScope-origin-ui-");
        try
        {
            var first = Path.Combine(folder.FullName, "first.bin");
            var second = Path.Combine(folder.FullName, "second.bin");
            File.WriteAllText(first, "one");
            File.WriteAllText(second, "two");
            File.WriteAllText(first + ":Zone.Identifier", "[ZoneTransfer]\nExtra=first\nHostUrl=mirror\nReferrerUrl=archive.zip");
            File.WriteAllText(second + ":Zone.Identifier", "[ZoneTransfer]\nHostUrl=second-mirror");
            await scenario(first, second).ConfigureAwait(false);
        }
        finally { await TestDirectory.DeleteAsync(folder.FullName).ConfigureAwait(false); }
    }

    internal static void Check(Window window, DataGrid grid, object first, object second)
    {
        var details = new SelectedFileDetailsChecks(window);
        var strings = LocalizationService.Instance;
        grid.SelectedItem = first;
        Assert.IsFalse(details.Expander.IsExpanded);
        Assert.DoesNotContain("ReferrerUrl=", details.Editor.Text);

        details.Expander.IsExpanded = true;
        WpfTestHost.PumpUntil(() => details.Editor.Text.Contains("Extra=first", StringComparison.Ordinal));
        var ordered = string.Join(Environment.NewLine, "ReferrerUrl=archive.zip", "HostUrl=mirror", "Extra=first");
        Assert.Contains(ordered, details.Editor.Text);
        details.Editor.SelectAll();
        Assert.Contains(ordered, details.Editor.SelectedText);

        // A language change only relabels the existing data. Reopening the panel reads the current stream.
        File.WriteAllText(details.Path.Text + ":Zone.Identifier", "[ZoneTransfer]\nHostUrl=new-mirror");
        strings.SetCulture("de");
        Assert.Contains(strings["OriginTitle"], details.Editor.Text);
        Assert.Contains(ordered, details.Editor.Text);
        details.Expander.IsExpanded = false;
        Assert.DoesNotContain("Extra=first", details.Editor.Text);
        details.Expander.IsExpanded = true;
        WpfTestHost.PumpUntil(() => details.Editor.Text.Contains("HostUrl=new-mirror", StringComparison.Ordinal));

        grid.SelectedItems.Add(second);
        Assert.AreEqual("", details.Editor.Text);
        grid.UnselectAll();
        grid.SelectedItem = first;
        grid.SelectedItem = second;
        WpfTestHost.PumpUntil(() => details.Editor.Text.Contains("HostUrl=second-mirror", StringComparison.Ordinal));
        Assert.DoesNotContain("HostUrl=new-mirror", details.Editor.Text);
    }
}
