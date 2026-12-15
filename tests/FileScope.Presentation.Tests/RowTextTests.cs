using System.Collections;
using FileScope.App.ViewModels;
using FileScope.Core.Models;

namespace FileScope.Presentation.Tests;

public sealed partial class PresentationTests
{
    [TestMethod, TestCategory("Shared")]
    public void FileNameWinsOverItsParentAndPathMatchesKeepTheirOriginalRange()
    {
        const string path = @"E:\Downloads\test2\asdf.txt";
        foreach (var comparison in new[] { StringComparison.OrdinalIgnoreCase, StringComparison.CurrentCultureIgnoreCase })
        {
            Assert.AreSame(SearchHit.Direct, SearchHit.InPath(path, "", comparison));
            Assert.AreSame(SearchHit.Direct, SearchHit.InPath(@"E:\test2\test.txt", "TEST", comparison));
            Assert.AreSame(SearchHit.Direct, SearchHit.InPath(path, ".TXT", comparison));
            Assert.IsNull(SearchHit.InPath(path, "test.txt", comparison));
            var folder = SearchHit.InPath(path, "TEST", comparison)!;
            Assert.AreEqual(SearchSource.Path, folder.Source);
            Assert.AreEqual("test", folder.Value.Substring(folder.Start, folder.Length));
            var across = SearchHit.InPath(path, @"2\AS", comparison)!;
            Assert.AreEqual(@"2\as", across.Value.Substring(across.Start, across.Length));
        }
    }

    [TestMethod, TestCategory("Shared")]
    public void TheSamePathHitCanBeDisplayedWithLiveAndCapturedLanguages()
    {
        var strings = LocalizationService.Instance;
        ILocalizedStrings english = strings.Snapshot();
        var hit = Assert.IsInstanceOfType<ISearchHit>(
            SearchHit.InPath(@"E:\Downloads\test2\asdf.txt", "TEST", StringComparison.OrdinalIgnoreCase));
        var title = hit.Title(english);

        strings.SetCulture("de");
        Assert.AreEqual(strings.Format("SearchMatchIn", strings["SearchFilePath"]), hit.Title(strings));
        Assert.AreNotEqual(title, hit.Title(strings));
        Assert.AreEqual(title, hit.Title(english));
        Assert.AreEqual("test", hit.Value.Substring(hit.Start, hit.Length));
    }

    [TestMethod]
    public void SearchHintsIdentifyHiddenFieldsAndTheActualHashEncoding()
    {
        var strings = LocalizationService.Instance;
        var row = new FileRowViewModel(@"C:\folder\sample.bin", strings, HashFormat.Base64);
        var result = new FileAnalysisResult(row.FullPath, 414, null,
            new Dictionary<ChecksumAlgorithm, string> { [ChecksumAlgorithm.SHA384] = DigestSearchChecks.Hex },
            new SignatureResult(SignatureStatus.Valid, RevocationMode.Online,
                new CertificateInfo("Publisher", "Subject", "Issuer", "730042", "00FACE", "DEADBEFF",
                    DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddYears(1), "RSA"), 0))
        {
            Properties = new(new FilePropertiesInfo { OriginalFilename = "previous.bin", CompanyName = "Unique company" }),
            Catalogs = new([], ["catalog-only message"], true),
            Diagnostic = "intake warning"
        };
        row.Complete(result);
        Check("8f01cfea", SearchSource.Checksum, "SHA-384");
        Check("+pBQUDe", SearchSource.Checksum, "SHA-384");
        Assert.IsNull(row.FindMatch("+pbqude"));
        Check("00face", SearchSource.Signature, "Column_CertSha1");
        Check("publisher", SearchSource.Signature, "Column_Publisher");
        Check("previous", SearchSource.Property, "Column_OriginalFilename");
        Check("company", SearchSource.Property, "Column_CompanyName");
        Check("intake warning", SearchSource.Diagnostic, "Column_Diagnostic");
        Check("catalog-only", SearchSource.Signature, "Column_Catalog");
        Assert.AreSame(SearchHit.Direct, row.FindMatch("sample"));

        void Check(string query, SearchSource source, string field)
        {
            var hit = row.FindMatch(query)!;
            Assert.AreEqual(source, hit.Source);
            Assert.AreEqual(field, hit.Field);
            Assert.AreEqual(query, hit.Value.Substring(hit.Start, hit.Length), ignoreCase: true);
            Assert.AreEqual(hit, row.CaptureDisplayState().FindMatch(query, strings));
            Assert.DoesNotContain("[", hit.Title(strings));
        }
    }

    [TestMethod]
    public void FileHashesAreFormattedOnDemandAndFollowReplacementResults()
    {
        var source = new DigestSearchChecks.CountingChecksums();
        var row = new FileRowViewModel("file.bin", LocalizationService.Instance, HashFormat.Base64);
        var result = new FileAnalysisResult(row.FullPath, 32, null, source, SignatureResult.NotChecked);
        row.Complete(result);

        DigestSearchChecks.CheckDeferredFormatting(source, row.SetHashFormat, row.Matches, () => row.SHA256, () => row.Details);

        var replacement = new DigestSearchChecks.CountingChecksums("FBFF");
        row.Complete(result with { Checksums = replacement });
        Assert.AreEqual(0, replacement.Enumerations);
        Assert.AreEqual("-_8", row.SHA256);
        Assert.Contains("-_8", row.Details);
        Assert.AreEqual(1, replacement.Enumerations);

        row.Reset();
        Assert.AreEqual("", row.SHA256);
        Assert.IsFalse(row.Matches("-_8"));
    }

    [TestMethod]
    public void SearchFormatsCatalogDetailsOnlyWhenOtherFieldsMiss()
    {
        var strings = LocalizationService.Instance;
        var issues = new CountingIssues("catalog-only message");
        var row = new FileRowViewModel("member.bin", strings);
        var result = new FileAnalysisResult(row.FullPath, 2, null,
            new Dictionary<ChecksumAlgorithm, string> { [ChecksumAlgorithm.SHA256] = "00FF" }, SignatureResult.NotChecked)
        {
            Properties = new(new FilePropertiesInfo { FileDescription = "metadata-only match" }),
            Catalogs = new([], issues, true)
        };
        row.Complete(result);

        Assert.IsTrue(row.Matches("MEMBER.BIN"));
        Assert.IsTrue(row.Matches("00ff"));
        Assert.IsTrue(row.Matches("metadata-only"));
        Assert.AreEqual(0, issues.Enumerations);

        Assert.IsTrue(row.Matches("catalog-only"));
        var first = row.CatalogDetails;
        Assert.IsFalse(row.Matches("no such value"));
        Assert.Contains(first, row.Details);
        row.SetHashFormat(HashFormat.Base64);
        Assert.AreSame(first, row.CatalogDetails);
        Assert.AreEqual(1, issues.Enumerations);

        strings.SetCulture("de");
        Assert.Contains(strings["Incomplete"], row.CatalogDetails);
        Assert.AreEqual(2, issues.Enumerations);

        row.Complete(result with { Catalogs = new([], ["replacement catalog"], true) });
        Assert.IsTrue(row.Matches("replacement catalog"));
        Assert.IsFalse(row.Matches("catalog-only"));
        row.Reset();
        Assert.IsFalse(row.Matches("replacement catalog"));
    }

    [TestMethod]
    public void SelectedDetailsChangeOncePerStageAndSurvivePercentageUpdates()
    {
        var strings = LocalizationService.Instance;
        var row = new FileRowViewModel("sample.bin", strings);
        Assert.Contains(strings["Row_Queued"], row.Details);
        row.Start(RevocationMode.Online);
        Assert.Contains(strings["OpeningFile"], row.Details);

        var updates = new List<string>();
        row.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(row.Details)) updates.Add(row.Details);
        };
        row.SetProgress(new(AnalysisStage.Reading, 1, 10), 10);
        Assert.HasCount(1, updates);
        Assert.Contains(strings["Reading"], updates[0]);
        row.SetProgress(new(AnalysisStage.Reading, 2, 10), 20);
        Assert.HasCount(1, updates);
        Assert.AreSame(updates[0], row.Details);

        row.SetProgress(new(AnalysisStage.CheckingSignature, 2, 10), 20);
        Assert.HasCount(2, updates);
        Assert.Contains(strings["CheckingSignatureOnline"], updates[1]);
        row.Cancel();
        Assert.Contains(strings["Row_Cancelled"], row.Details);
        row.Reset();
        Assert.Contains(strings["Row_Queued"], row.Details);
    }

    private sealed class CountingIssues(params string[] issues) : IReadOnlyList<string>
    {
        public int Enumerations { get; private set; }
        public int Count => issues.Length;
        public string this[int index] => issues[index];

        public IEnumerator<string> GetEnumerator()
        {
            Enumerations++;
            return ((IEnumerable<string>)issues).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
