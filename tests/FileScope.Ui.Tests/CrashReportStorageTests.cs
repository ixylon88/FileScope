#if CI_CRASH_DIAGNOSTICS
using System.ComponentModel;
using System.IO;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    [DataRow(false, false, DisplayName = "Report names the dump on the alternate volume")]
    [DataRow(true, false, DisplayName = "A full report volume can no longer append the dump location")]
    [DataRow(false, true, DisplayName = "Both dump destinations fail and the exception text survives")]
    public void DumpRetriesAStorageFailureOnce(bool preventAppend, bool blockAlternate)
    {
        Assert.IsTrue(CiCrashReport.IsDestinationFailure(new Win32Exception(unchecked((int)0x80070070)))); // ERROR_DISK_FULL
        Assert.IsFalse(CiCrashReport.IsDestinationFailure(new Win32Exception(unchecked((int)0x80070057)))); // E_INVALIDARG
        var root = Directory.CreateTempSubdirectory("FileScope-dump-test-");
        try
        {
            var primary = root.CreateSubdirectory("primary");
            var alternate = root.CreateSubdirectory("CrashReports");
            var report = Path.Combine(primary.FullName, "test.txt");
            const string details = "Controlled exception and original stack.";
            File.WriteAllText(report, details);
            var occupied = Path.ChangeExtension(report, ".dmp.partial");
            File.WriteAllText(occupied, "existing file");
            var expectedDump = Path.Combine(alternate.FullName, "test.dmp");
            if (blockAlternate) File.WriteAllText(expectedDump + ".partial", "existing alternate file");

            using var reader = preventAppend ? File.OpenRead(report) : null;
            var saved = CiCrashReport.SaveDumpForReport(report, details, root.Name, 0, 0);
            Assert.AreEqual("existing file", File.ReadAllText(occupied));
            Assert.Contains(details, File.ReadAllText(saved.Report));
            if (blockAlternate)
            {
                Assert.AreEqual(report, saved.Report);
                Assert.IsFalse(File.Exists(expectedDump));
                Assert.Contains(saved.DumpStatus, File.ReadAllText(report));
                Assert.AreEqual("existing alternate file", File.ReadAllText(expectedDump + ".partial"));
            }
            else
            {
                Assert.AreEqual(expectedDump, saved.DumpStatus);
                Assert.AreEqual(preventAppend ? Path.ChangeExtension(expectedDump, ".txt") : report, saved.Report);
                Assert.Contains(expectedDump, File.ReadAllText(saved.Report));
                using var binary = new BinaryReader(File.OpenRead(expectedDump));
                Assert.AreEqual(0x504D444Du, binary.ReadUInt32());
                Assert.IsFalse(File.Exists(expectedDump + ".partial"));
            }
        }
        finally { root.Delete(recursive: true); }
    }
}
#endif
