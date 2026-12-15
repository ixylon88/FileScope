using System.IO;
using System.Windows;
using System.Windows.Controls;
using FileScope.AppServices;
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
                var inboxVisits = 0;
                var reports = 0;
                ReadReports(owner, directory, dialog =>
                {
                    var list = (ListBox)dialog.FindName("Lines");
                    var lines = list.Items.Cast<string>().ToArray();
                    Assert.IsFalse(lines.Any(line => line.Contains("still working", StringComparison.Ordinal)));
                    if (dialog.Title == strings["JournalInbox"])
                    {
                        inboxVisits++;
                        if (inboxVisits == 3)
                        {
                            Assert.HasCount(1, lines);
                            Assert.EndsWith("second", lines[0]);
                            dialog.CloseCommand.Execute(null);
                            return;
                        }

                        // Open the second job first. Deferring it must leave both entries in the overview.
                        Assert.HasCount(2, lines);
                        var name = inboxVisits == 1 ? "second" : "first";
                        list.SelectedItem = lines.Single(line => line.EndsWith(name, StringComparison.Ordinal));
                        dialog.ConfirmCommand.Execute(null);
                        return;
                    }

                    reports++;
                    if (reports == 1)
                    {
                        CollectionAssert.AreEqual(new[] { $"{strings["JournalUnconfirmed"]} · second", $"{strings["JournalPending"]} · third" }, lines);
                        dialog.CloseCommand.Execute(null);
                    }
                    else
                    {
                        Assert.AreEqual($"{strings["JournalMoved"]} · first", lines.Single());
                        dialog.ConfirmCommand.Execute(null);
                    }
                });

                Assert.AreEqual(3, inboxVisits);
                Assert.AreEqual(2, reports);
                Assert.HasCount(2, FileOperationJournal.PendingFiles(directory)); // Deferred report and live writer.
                ReadReports(owner, directory, dialog =>
                {
                    reports++;
                    Assert.AreEqual(strings["JournalTitle"], dialog.Title, "a single pending report opens directly");
                    Assert.HasCount(2, ((ListBox)dialog.FindName("Lines")).Items);
                    var deferredPath = FileOperationJournal.PendingFiles(directory).Single(path => path != live.FileName);
                    Assert.IsNull(FileOperationJournal.OpenPending(deferredPath), "another instance cannot claim a visible report");
                    dialog.ConfirmCommand.Execute(null);
                });

                Assert.AreEqual(3, reports);
                Assert.AreEqual(live.FileName, FileOperationJournal.PendingFiles(directory).Single());
                owner.Close();
            });
        }
        finally { await TestDirectory.DeleteAsync(directory); }
    }

    [TestMethod]
    [DataRow(false, DisplayName = "Another instance opens the selected report")]
    [DataRow(true, DisplayName = "Another instance acknowledges the selected report")]
    public async Task AReportTakenWhileTheInboxIsOpenDoesNotBlockTheRemainingReport(bool acknowledgeElsewhere)
    {
        var directory = Directory.CreateTempSubdirectory("FileScope-reports-").FullName;
        try
        {
            var taken = WritePending("taken.bin");
            var available = WritePending("available.bin");

            await WpfTestHost.RunAsync((_, strings) =>
            {
                var owner = new Window { ShowInTaskbar = false, ShowActivated = false };
                owner.Show();
                FileOperationJournal? otherInstance = null;
                var dialogsOpened = 0;
                try
                {
                    ReadReports(owner, directory, dialog =>
                    {
                        var list = (ListBox)dialog.FindName("Lines");
                        var lines = list.Items.Cast<string>().ToArray();
                        switch (++dialogsOpened)
                        {
                            case 1:
                                Assert.AreEqual(strings["JournalInbox"], dialog.Title);
                                Assert.HasCount(2, lines);
                                list.SelectedItem = lines.Single(line => line.EndsWith("taken.bin", StringComparison.Ordinal));

                                otherInstance = FileOperationJournal.OpenPending(taken);
                                Assert.IsNotNull(otherInstance);
                                if (acknowledgeElsewhere)
                                {
                                    otherInstance.Acknowledge();
                                    otherInstance.Dispose();
                                    otherInstance = null;
                                }
                                break;

                            case 2:
                                Assert.AreEqual(strings["JournalInbox"], dialog.Title);
                                Assert.EndsWith("available.bin", lines.Single());
                                list.SelectedIndex = 0;
                                break;

                            case 3:
                                Assert.AreEqual(strings["JournalTitle"], dialog.Title);
                                Assert.AreEqual($"{strings["JournalPending"]} · available.bin", lines.Single());
                                break;

                            default:
                                Assert.Fail($"Unexpected dialog: {dialog.Title}");
                                break;
                        }

                        dialog.ConfirmCommand.Execute(null);
                    });
                }
                finally
                {
                    otherInstance?.Dispose();
                    owner.Close();
                }

                Assert.AreEqual(3, dialogsOpened);
            });

            Assert.IsFalse(File.Exists(available));
            if (acknowledgeElsewhere)
            {
                Assert.IsEmpty(FileOperationJournal.PendingFiles(directory));
            }
            else
            {
                using var remaining = FileOperationJournal.OpenPending(taken);
                Assert.IsNotNull(remaining);
                Assert.AreEqual(new JournalEntry("taken.bin", JournalState.Pending), remaining.ReadReport().Entries.Single());
            }
        }
        finally { await TestDirectory.DeleteAsync(directory); }

        string WritePending(string source)
        {
            using var journal = new FileOperationJournal(directory);
            journal.Prepare([source]);
            return journal.FileName;
        }
    }

    private static void ReadReports(Window owner, string directory, Action<ReportDialog> inspect) =>
        WpfTestHost.InspectOwnedDialogs(owner, window => inspect(Assert.IsInstanceOfType<ReportDialog>(window)), () =>
        {
            var task = JournalRecovery.ShowPendingAsync(owner, directory);
            WpfTestHost.PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        });
}
