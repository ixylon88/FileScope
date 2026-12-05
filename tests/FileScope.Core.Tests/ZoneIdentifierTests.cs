using System.Text;
using FileScope.Core.Metadata;
using FileScope.TestSupport;

namespace FileScope.Core.Tests;

[TestClass]
public sealed class ZoneIdentifierTests
{
    [TestMethod]
    public void OriginKeepsAllFieldsAndPrefersReferrerThenHost()
    {
        const string text = """
            [zonetransfer]
            ; Saved by a browser
            Extra=one
            AppDefinedZoneId=0
            hostURL=https://download.example/file?id=3
            HostIpAddress=192.0.2.1
            ZoneId=3
            LastWriterPackageFamilyName=writer
            ReferrerUrl = C:\Archiv\Updates.zip
            Extra=two
            Empty=
            [Other]
            HostUrl=another writer's field
            """;
        var result = ZoneIdentifier.Parse(Encoding.UTF8.GetBytes(text));
        Assert.AreEqual(ZoneReadStatus.Read, result.Status);

        ZoneField[] expected =
        [
            new("ZoneTransfer", "ReferrerUrl", @"C:\Archiv\Updates.zip"),
            new("ZoneTransfer", "HostUrl", "https://download.example/file?id=3"),
            new("ZoneTransfer", "ZoneId", "3"),
            new("ZoneTransfer", "HostIpAddress", "192.0.2.1"),
            new("ZoneTransfer", "LastWriterPackageFamilyName", "writer"),
            new("ZoneTransfer", "AppDefinedZoneId", "0"),
            new("ZoneTransfer", "Extra", "one"),
            new("ZoneTransfer", "Extra", "two"),
            new("ZoneTransfer", "Empty", ""),
            new("Other", "HostUrl", "another writer's field")
        ];
        CollectionAssert.AreEqual(expected, result.Fields.ToArray());
    }

    [TestMethod]
    public void OriginReadsUnicodeArchivePathsWithAndWithoutByteOrderMarks()
    {
        const string value = @"D:\Prüfung\中文.zip";
        var text = "[ZoneTransfer]\r\nReferrerUrl=" + value;
        foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            var data = encoding.GetBytes(text);
            Assert.AreEqual(value, ZoneIdentifier.Parse(data).Fields.Single().Value);
            Assert.AreEqual(value, ZoneIdentifier.Parse([.. encoding.GetPreamble(), .. data]).Fields.Single().Value);
        }

        Assert.AreEqual(ZoneReadStatus.Unreadable, ZoneIdentifier.Parse([0, 1, 0, 2]).Status);
    }

    [TestMethod, OSCondition(OperatingSystems.Windows)]
    public async Task OriginReadsOnlyTheExistingNamedStreamAndDistinguishesLockedOrOversizedData()
    {
        var folder = Directory.CreateTempSubdirectory("FileScope-origin-");
        try
        {
            var path = Path.Combine(folder.FullName, "sample.bin");
            File.WriteAllText(path, "main bytes");
            Assert.AreEqual(ZoneReadStatus.Missing, ZoneIdentifier.Read(path).Status);
            var ads = path + ":Zone.Identifier";
            File.WriteAllText(ads, "[ZoneTransfer]\r\nZoneId=3");

            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.AreEqual("3", ZoneIdentifier.Read(path).Fields.Single().Value);
            }
            using (var held = File.Open(ads, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.AreEqual(ZoneReadStatus.Unreadable, ZoneIdentifier.Read(path).Status);
                held.SetLength(ZoneIdentifier.MaximumBytes + 1L);
            }

            Assert.AreEqual(ZoneReadStatus.TooLarge, ZoneIdentifier.Read(path).Status);
            Assert.AreEqual("main bytes", File.ReadAllText(path));
            Assert.ThrowsExactly<OperationCanceledException>(() => ZoneIdentifier.Read(path, new CancellationToken(true)));
        }
        finally { await TestDirectory.DeleteAsync(folder.FullName).ConfigureAwait(false); }
    }
}
