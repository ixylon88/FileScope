using System.IO;
using System.Windows;
using System.Windows.Controls;
using FileScope.Core.Files;
using FileScope.TestSupport;

namespace FileScope.Ui.Tests;

[TestClass]
public sealed class JournalRecoveryUiTests
{
    [TestMethod]
    public async Task TwoInterruptedBatchesCanBeReadAndAcknowledgedIndependently()
    {
        var directory = Directory.CreateTempSubdirectory("FileScope-reports-").FullName;
        try
        {
            await WpfTestHost.RunAsync((_, strings) =>
            {
                using var live = new FileOperationJournal(directory);
                live.Prepare(["still working"]);
                using (var first = new FileOperationJournal(directory))
                using (var second = new FileOperationJournal(directory))
                {
                    first.Prepare(["first"]);
                    second.Prepare(["second", "third"]);
                    first.Starting(0);
                    first.Finish(0, true);
                    second.Starting(0);
                }

                var owner = new Window { ShowInTaskbar = false, ShowActivated = false };
                owner.Show();
                var reports = 0;
                ReadReports(dialog =>
                {
                    var lines = ((ListBox)dialog.FindName("Lines")).Items.Cast<string>().ToArray();
                    reports++;
                    Assert.IsFalse(lines.Any(line => line.Contains("still working", StringComparison.Ordinal)));
                    if (lines.Length == 1)
                    {
                        Assert.AreEqual($"{strings["JournalMoved"]} · first", lines[0]);
                        dialog.CloseCommand.Execute(null);
                    }
                    else
                    {
                        CollectionAssert.AreEqual(new[] { $"{strings["JournalUnconfirmed"]} · second", $"{strings["JournalPending"]} · third" }, lines);
                        dialog.ConfirmCommand.Execute(null);
                    }
                });

                Assert.AreEqual(2, reports);
                Assert.HasCount(2, FileOperationJournal.PendingFiles(directory)); // Deferred report and live writer.
                ReadReports(dialog =>
                {
                    reports++;
                    Assert.HasCount(1, ((ListBox)dialog.FindName("Lines")).Items);
                    var deferredPath = FileOperationJournal.PendingFiles(directory).Single(path => path != live.FileName);
                    Assert.IsNull(FileOperationJournal.OpenPending(deferredPath), "Another instance cannot claim a visible report.");
                    dialog.ConfirmCommand.Execute(null);
                });

                Assert.AreEqual(3, reports);
                Assert.AreEqual(live.FileName, FileOperationJournal.PendingFiles(directory).Single());
                owner.Close();

                void ReadReports(Action<ReportDialog> inspect) =>
                    WpfTestHost.InspectOwnedDialogs(owner, window => inspect(Assert.IsInstanceOfType<ReportDialog>(window)), () =>
                    {
                        var task = OperationJournalReports.ShowPendingAsync(owner, directory);
                        WpfTestHost.PumpUntil(() => task.IsCompleted);
                        task.GetAwaiter().GetResult();
                    });
            });
        }
        finally { await TestDirectory.DeleteAsync(directory); }
    }
}
