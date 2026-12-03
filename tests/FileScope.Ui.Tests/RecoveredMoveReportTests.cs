using System.IO;
using System.Windows.Controls;
using FileScope.Core.Files;
using FileScope.TestSupport;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public async Task ReopenedMoveReportShowsTheActualPathAndSkipReasonInTheCurrentLanguage()
    {
        var root = Directory.CreateTempSubdirectory("FileScope-positions-");
        try
        {
            var path = Path.Combine(root.CreateSubdirectory("unsigned").FullName, "sample.bin");
            File.WriteAllText(path, "same");
            var journals = Path.Combine(root.FullName, "reports");
            using (var journal = new FileOperationJournal(journals))
            {
                var verification = new FileMoveVerification(new Dictionary<string, WindowsFileInformation?>(),
                    new HashSet<string>(["unsigned", "ohnesig"], StringComparer.OrdinalIgnoreCase));
                var result = new FileMoveService().MoveToSubfolder([path], "ohnesig", new HashSet<string>(), verification, journal);
                Assert.AreEqual(FileMoveOutcome.AlreadyInFolder, result.Single().Outcome);
            }

            using var pending = FileOperationJournal.OpenPending(FileOperationJournal.PendingFiles(journals).Single());
            Assert.IsNotNull(pending);
            var report = pending.ReadReport();
            Assert.AreEqual(new JournalEntry(path, JournalState.Skipped, Outcome: FileMoveOutcome.AlreadyInFolder, DestinationPath: path),
                report.Entries.Single());
            await WpfTestHost.RunAsync((_, strings) =>
            {
                var dialog = OperationJournalReports.CreateDialog(report);
                dialog.Show();
                try
                {
                    var lines = (ListBox)dialog.FindName("Lines");
                    foreach (var language in strings.Languages)
                    {
                        strings.SetCulture(language.CultureName);
                        Assert.AreEqual($"{strings["MoveOutcome_AlreadyInFolder"]} · {path} → {path}", lines.Items[0]);
                    }
                }
                finally { dialog.Close(); }

                var legacy = OperationJournalReports.CreateDialog(new(report.StartedAt, "ohnesig", [new(path, JournalState.Skipped)]));
                legacy.Show();
                try { Assert.AreEqual($"{strings["JournalSkipped"]} · {path}", ((ListBox)legacy.FindName("Lines")).Items[0]); }
                finally { legacy.Close(); }
            });
        }
        finally { await TestDirectory.DeleteAsync(root.FullName); }
    }
}
