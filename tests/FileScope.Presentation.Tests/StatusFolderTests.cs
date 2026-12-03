using FileScope.App.Presentation;
using FileScope.Core.Files;
using FileScope.Core.Models;

namespace FileScope.Presentation.Tests;

public sealed partial class PresentationTests
{
    [TestMethod]
    public void SortedFileIsRecognizedInEveryAppLanguage()
    {
        var strings = LocalizationService.Instance;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var mover = new FileMoveService();
            var listed = new HashSet<string>();
            var versions = new Dictionary<string, WindowsFileInformation?>();
            foreach (var status in Enum.GetValues<SignatureStatus>().Where(s => s != SignatureStatus.NotChecked))
            {
                var names = SignatureMoveSelection.FolderNames(status, strings);
                foreach (var existing in names)
                {
                    var parent = Directory.CreateDirectory(Path.Combine(root.FullName, existing));
                    var path = Path.Combine(parent.FullName, "file.bin");
                    File.WriteAllText(path, "sample");
                    foreach (var language in strings.Languages)
                    {
                        strings.SetCulture(language.CultureName);
                        var destination = SignatureMoveSelection.FolderName(status, strings);
                        Assert.Contains(destination, names);
                        var result = mover.MoveToSubfolder([path], destination, listed, new(versions, names), null).Single();
                        Assert.AreEqual(FileMoveOutcome.AlreadyInFolder, result.Outcome);
                        Assert.AreEqual(path, result.DestinationPath);
                        Assert.IsFalse(Directory.Exists(Path.Combine(parent.FullName, destination)));
                        Assert.AreEqual(language.CultureName, strings.Culture.Name);
                    }
                }
            }
        }
        finally { root.Delete(recursive: true); }
    }
}
