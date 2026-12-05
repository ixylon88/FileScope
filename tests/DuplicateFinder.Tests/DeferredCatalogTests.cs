namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [DataRow(null, DisplayName = "One admitted file leaves the loose catalog closed")]
    [DataRow("diff", DisplayName = "A hash collision without equal bytes leaves the loose catalog closed")]
    [DataRow("same", DisplayName = "The first byte-confirmed group opens the catalog once")]
    public async Task OutOfRangeCatalogsOpenOnlyForAConfirmedGroup(string? secondContents)
    {
        Put("9", "first", "same");
        if (secondContents != null) Put("5", "second", secondContents);
        var catalog = Path.Combine(_dir, "outside.CaT");
        WindowsTests.WriteLooseCatalog(catalog);

        var progress = new Stages(update =>
        {
            if (update.Stage == "Hash")
                Assert.AreEqual(0, _facts.ReadCount(catalog), "Discovery must not open an out-of-range catalog.");
        });

        var options = Options with { Catalogs = true, SizeRange = new(4, 4) };
        var scan = await ScanAsync(new Collision(), options, progress, roots: [new(_dir, 1)]);

        var needsCatalog = secondContents == "same";
        Assert.AreEqual(needsCatalog ? 1 : 0, _facts.ReadCount(catalog));
        var index = progress.Updates.Where(update => update.Stage == "CatalogIndex").ToArray();
        int[] expected = needsCatalog ? [0, 1] : [];
        CollectionAssert.AreEqual(expected, index.Select(update => update.Completed).ToArray());
        Assert.IsTrue(index.All(update => update.Path == catalog && update.Total == 1));
        Assert.IsFalse(progress.Paths("Metadata").Contains(catalog));
        Assert.IsFalse(scan.Files.Any(file => file.Path == catalog));
        Assert.IsEmpty(scan.Issues);
        Assert.IsTrue(scan.Files.All(file => (file.Catalogs != null) == needsCatalog));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task AnUnreadableDeferredCatalogMarksTheIndexIncompleteForEveryMember()
    {
        Put("9", "first", "same");
        Put("1", "second", "same");
        var catalog = Put("5", "unreadable.cat", "outside the intake range");
        _facts.UnreadableSize.Add(catalog);

        Put("5", "third", "other");
        Put("1", "fourth", "other");
        var valid = Path.Combine(_dir, "1", "readable.cat");
        WindowsTests.WriteLooseCatalog(valid);
        var progress = new Stages();
        var scan = await ScanAsync(options: Options with { Catalogs = true, SizeRange = new(4, 5) }, progress: progress);
        var index = progress.Updates.Where(update => update.Stage == "CatalogIndex").ToArray();
        Assert.IsTrue(index.All(update => update.Total == 2));
        int[] positions = [0, 1, 1, 2];
        CollectionAssert.AreEqual(positions, index.Select(update => update.Completed).ToArray());
        var membership = progress.Updates.Where(update => update.Stage == "Catalog").ToArray();
        Assert.IsTrue(membership.All(update => update.Total == 4));
        CollectionAssert.AreEqual(Enumerable.Range(0, 5).ToArray(), membership.Select(update => update.Completed).Distinct().ToArray());
        Assert.AreEqual(4, membership[^1].Completed);

        Assert.AreEqual(catalog, scan.Issues.Single().Path);
        Assert.AreEqual(1, _facts.ReadCount(catalog));
        Assert.HasCount(4, scan.Files);
        Assert.IsTrue(scan.Files.All(file => file.Group > 0 && file.Catalogs is { IndexComplete: false }));
    }
}
