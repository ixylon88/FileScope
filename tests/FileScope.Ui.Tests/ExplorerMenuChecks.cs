using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FileScope.Ui.Tests;

internal static class ExplorerMenuChecks
{
    internal static async Task EnableCaseSensitivityAsync(DirectoryInfo root)
    {
        using var fsutil = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "fsutil.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "file", "setCaseSensitiveInfo", root.FullName, "enable" }
        })!;
        await fsutil.WaitForExitAsync();
        if (fsutil.ExitCode != 0) Assert.Inconclusive("This volume or account cannot enable per-directory case sensitivity.");
    }

    internal static void Check(string app, Func<ExplorerMenuRegistration, Window> open)
    {
        var id = Guid.NewGuid();
        var classes = $@"Software\FileScope.MenuTests.{id:N}";
        var executable = Environment.ProcessPath!;
        var registration = new ExplorerMenuRegistration(app, id, executable, classes);
        var verbPath = $@"{classes}\AllFilesystemObjects\shell\{app}.Inspect";
        var serverPath = $@"{classes}\CLSID\{id:B}";
        try
        {
            using var unrelated = Registry.CurrentUser.CreateSubKey(classes + @"\AllFilesystemObjects\shell\OtherApp");
            unrelated.SetValue("MUIVerb", "Other item");
            Edit((toggle, footer) =>
            {
                Assert.AreEqual(false, toggle.IsChecked);
                toggle.IsChecked = true;
                Assert.IsFalse(registration.Enabled, "Preview must not register a shell verb.");
                footer.Cancel.Command.Execute(null);
            });
            Assert.IsFalse(registration.Enabled);
            Edit((toggle, footer) => { toggle.IsChecked = true; footer.SaveAndWait(); });

            using (var verb = Registry.CurrentUser.OpenSubKey(verbPath))
            using (var target = Registry.CurrentUser.OpenSubKey(verbPath + @"\DropTarget"))
            using (var server = Registry.CurrentUser.OpenSubKey(serverPath + @"\LocalServer32"))
            {
                Assert.AreEqual(LocalizationService.Instance["ExplorerVerb"], verb?.GetValue("MUIVerb"));
                Assert.AreEqual("Player", verb?.GetValue("MultiSelectModel"));
                Assert.AreEqual(id.ToString("B"), target?.GetValue("Clsid"));
                Assert.AreEqual($"\"{executable}\" {ExplorerSelection.Argument}", server?.GetValue(""));
                Assert.AreEqual(executable, server?.GetValue("ServerExecutable"));
            }
            Assert.IsFalse(registration.Commit(false, "", () => false));
            Assert.IsTrue(registration.Enabled, "A failed settings save restores the previous shell command.");
            Edit((toggle, footer) =>
            {
                Assert.AreEqual(true, toggle.IsChecked);
                toggle.IsChecked = false;
                footer.Cancel.Command.Execute(null);
            });
            Assert.IsTrue(registration.Enabled);
            Edit((toggle, footer) => { toggle.IsChecked = false; footer.SaveAndWait(); });
            Assert.IsFalse(registration.Enabled);
            Edit((toggle, footer) => { toggle.IsChecked = true; footer.SaveAndWait(); });
            Edit((_, footer) => footer.RequestReset(confirm: true));
            using var removedVerb = Registry.CurrentUser.OpenSubKey(verbPath);
            using var removedServer = Registry.CurrentUser.OpenSubKey(serverPath);
            Assert.IsNull(removedVerb);
            Assert.IsNull(removedServer);
            Assert.AreEqual("Other item", unrelated.GetValue("MUIVerb"));

            var oldPath = Path.GetTempFileName();
            try
            {
                var old = new ExplorerMenuRegistration(app, id, oldPath, classes);
                Assert.IsTrue(old.Commit(true, "Earlier copy", () => true));
                Edit((toggle, footer) =>
                {
                    Assert.AreEqual(true, toggle.IsChecked);
                    Assert.AreEqual(oldPath, PathDisplay(toggle).Text);
                    footer.SaveAndWait();
                });
                Edit((toggle, footer) =>
                {
                    Assert.AreEqual(oldPath, PathDisplay(toggle).Text);
                    ChooseCurrent(toggle);
                    Assert.AreEqual(executable, PathDisplay(toggle).Text);
                    footer.Cancel.Command.Execute(null);
                });
                Assert.IsFalse(registration.Commit(true, "New copy", () => false));
                Assert.AreEqual(oldPath, registration.Inspect().Path);
                File.Delete(oldPath);
                Edit((toggle, footer) =>
                {
                    Assert.IsNull(toggle.IsChecked, "A missing executable cannot be shown as active.");
                    Assert.AreEqual(oldPath, PathDisplay(toggle).Text);
                    ChooseCurrent(toggle);
                    footer.SaveAndWait();
                });
                using var repaired = Registry.CurrentUser.OpenSubKey(serverPath + @"\LocalServer32");
                Assert.AreEqual(executable, repaired!.GetValue("ServerExecutable"));
                Assert.AreEqual($"\"{executable}\" {ExplorerSelection.Argument}", repaired.GetValue(""));
            }
            finally { File.Delete(oldPath); }

            using (var incomplete = Registry.CurrentUser.OpenSubKey(verbPath, writable: true))
                incomplete!.DeleteSubKeyTree("DropTarget");
            Assert.IsNull(registration.Inspect().Enabled);
            Assert.IsFalse(registration.Commit(true, "Repair", () => false));
            using var missingTarget = Registry.CurrentUser.OpenSubKey(verbPath + @"\DropTarget");
            Assert.IsNull(missingTarget, "A failed repair must preserve an incomplete registration.");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(classes, throwOnMissingSubKey: false); }

        static ApplicationSettingsPanel Panel(CheckBox toggle) =>
            (ApplicationSettingsPanel)((TabItem)Window.GetWindow(toggle)!.FindName("SettingsTab")).Content;
        static TextBox PathDisplay(CheckBox toggle) => (TextBox)Panel(toggle).FindName("RegisteredPath");
        static void ChooseCurrent(CheckBox toggle)
        {
            var button = (Button)Panel(toggle).FindName("UseThisCopy");
            Assert.IsTrue(button.IsVisible);
            button.Command.Execute(null);
        }

        void Edit(Action<CheckBox, OptionsFooterChecks> action)
        {
            var dialog = open(registration);
            var inspect = dialog.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    var tab = (TabItem)dialog.FindName("SettingsTab");
                    tab.IsSelected = true;
                    dialog.UpdateLayout();
                    var options = (ApplicationSettingsPanel)tab.Content;
                    var toggle = (CheckBox)options.FindName("EnableEntry");
                    WpfTestHost.PumpUntil(() => toggle.IsEnabled);
                    Assert.IsTrue(toggle.IsVisible);
                    Assert.AreEqual(LocalizationService.Instance["ExplorerVerb"], toggle.Content);
                    action(toggle, new OptionsFooterChecks(dialog));
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            try { dialog.ShowDialog(); }
            finally { inspect.Abort(); }
            inspect.Task.GetAwaiter().GetResult();
        }
    }
}
