using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FileScope.Ui.Tests;

internal static class ExplorerMenuChecks
{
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
            Edit((toggle, footer) => { toggle.IsChecked = true; footer.Save.Command.Execute(null); });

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
            Edit((toggle, footer) => { toggle.IsChecked = false; footer.Save.Command.Execute(null); });
            Assert.IsFalse(registration.Enabled);
            Edit((toggle, footer) => { toggle.IsChecked = true; footer.Save.Command.Execute(null); });
            Edit((_, footer) => footer.RequestReset(confirm: true));
            using var removedVerb = Registry.CurrentUser.OpenSubKey(verbPath);
            using var removedServer = Registry.CurrentUser.OpenSubKey(serverPath);
            Assert.IsNull(removedVerb);
            Assert.IsNull(removedServer);
            Assert.AreEqual("Other item", unrelated.GetValue("MUIVerb"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(classes, throwOnMissingSubKey: false); }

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
                    Assert.IsTrue(toggle.IsEnabled && toggle.IsVisible);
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
