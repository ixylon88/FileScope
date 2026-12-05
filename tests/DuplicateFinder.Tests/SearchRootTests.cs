using DuplicateFinder.Core.Models;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    [DataRow(10, 3, true)]
    [DataRow(10, 3, false)]
    [DataRow(3, 10, true)]
    [DataRow(3, 10, false)]
    [DataRow(5, 5, true)]
    [DataRow(5, 5, false)]
    public async Task DeepestSelectedFolderOwnsItsFilesInEitherOrder(int parentPriority, int nestedPriority, bool parentFirst)
    {
        var parentCopy = Put("archive", "original", "same");
        var photo = Put("archive/photos/2025", "photo", "same");
        var sibling = Put("archive/photos-old", "older", "other");
        var parent = new SearchRoot(Path.GetDirectoryName(parentCopy)!, parentPriority);
        var nested = new SearchRoot(Path.Combine(parent.Path, "photos") + Path.DirectorySeparatorChar, nestedPriority);
        var checksums = new CountingChecksums();
        var progress = new Stages();
        var scan = await ScanAsync(checksums, progress: progress, roots: parentFirst ? [parent, nested] : [nested, parent]);

        Assert.IsEmpty(scan.Issues);
        CollectionAssert.AreEquivalent(new[] { parentCopy, photo, sibling }, scan.Files.Select(file => file.Path).ToArray());
        CollectionAssert.AreEquivalent(new[] { parent.Path, Path.TrimEndingDirectorySeparator(nested.Path),
            Path.GetDirectoryName(photo)!, Path.GetDirectoryName(sibling)! }, _facts.ListedDirectories);
        CollectionAssert.AreEquivalent(new[] { parentCopy, photo }, checksums.Bytes.Keys.ToArray());
        Assert.AreEqual(3, progress.Updates.Last(update => update.Stage == "Search").Completed);
        Assert.AreEqual(nested with { Path = Path.TrimEndingDirectorySeparator(nested.Path) }, scan.Files.Single(f => f.Path == photo).Root);
        Assert.AreEqual(parent, scan.Files.Single(f => f.Path == sibling).Root);

        var plan = CleanupPlan.Create(scan.Files);
        if (parentPriority == nestedPriority) Assert.IsEmpty(plan.Items);
        else
        {
            var item = plan.Items.Single();
            Assert.AreEqual(parentPriority > nestedPriority ? parentCopy : photo, item.Keeper!.Path);
            Assert.AreEqual(parentPriority > nestedPriority ? photo : parentCopy, item.File.Path);
        }
    }

    [TestMethod]
    public async Task ExplicitGrandchildOverridesBothAncestorsAndHardLinksKeepTheirHighestWeightedPath()
    {
        var parentCopy = Put("archive", "original", "same");
        var lowAlias = Put("archive/nested", "link", "alias");
        var highAlias = Put("other", "link", "alias");
        var deepCopy = Put("archive/nested/leaf/year", "copy", "same");
        _facts.Keys[lowAlias] = _facts.Keys[highAlias] = new(1, Guid.NewGuid());
        _facts.Links[lowAlias] = _facts.Links[highAlias] = 2;
        var scan = await ScanAsync(roots: [new(Path.GetDirectoryName(parentCopy)!, 10),
            new(Path.GetDirectoryName(lowAlias)!, 3), new(Path.GetDirectoryName(highAlias)!, 6),
            new(Path.GetDirectoryName(Path.GetDirectoryName(deepCopy)!)!, 5)]);

        CollectionAssert.AreEquivalent(new[] { parentCopy, highAlias, deepCopy }, scan.Files.Select(f => f.Path).ToArray());
        Assert.AreEqual(5, scan.Files.Single(f => f.Path == deepCopy).Root.Priority);
        Assert.AreEqual(deepCopy, CleanupPlan.Create(scan.Files).Items.Single().File.Path);
        CollectionAssert.AllItemsAreUnique(_facts.ListedDirectories);
    }

    [TestMethod]
    public async Task DirectoryCasingPreservesDistinctFoldersAndCoalescesAliases()
    {
        Put("archive/Photos/leaf", "first", "one");
        var archive = Path.Combine(_dir, "archive");
        var lowerCase = Path.Combine(archive, "photos");
        var sameDirectory = Directory.Exists(lowerCase);
        if (!sameDirectory) Put("archive/photos/leaf", "second", "longer");

        var progress = new Stages();
        var scan = await ScanAsync(progress: progress, roots: [new(lowerCase, 9), new(archive, 1)]);

        Assert.IsEmpty(scan.Issues);
        var expectedDirectories = sameDirectory ? 1 : 2;
        Assert.AreEqual(expectedDirectories, progress.Paths("Search").Count(path => Path.GetFileName(path) == "leaf"));
        Assert.HasCount(expectedDirectories, scan.Files);
        Assert.AreEqual(sameDirectory ? 9 : 1, scan.Files.Single(file => file.Name == "first").Root.Priority);
        if (!sameDirectory) Assert.AreEqual(9, scan.Files.Single(file => file.Name == "second").Root.Priority);
    }

    [TestMethod]
    public async Task OverlappingRootsRetryAnIncompleteSubtreeAndSkipItsCompletedSibling()
    {
        var ready = Put("archive/photos/ready", "ready.bin", "one");
        var delayed = Put("archive/photos/pending", "pending.bin", "later");
        var parent = Path.Combine(_dir, "archive");
        var nested = Path.Combine(parent, "photos");
        var pending = Path.GetDirectoryName(delayed)!;
        var aside = Path.Combine(_dir, "temporarily-unavailable");
        var interrupted = false;

        var progress = new Stages(update =>
        {
            if (!interrupted && update.Stage == "Search" && update.Path == pending)
            {
                Directory.Move(pending, aside);
                interrupted = true;
            }
            else if (update.Stage == "Search" && update.Path == parent && Directory.Exists(aside))
            {
                Directory.Move(aside, pending);
            }
        });

        var scan = await ScanAsync(progress: progress, roots: [new(nested, 9), new(parent, 1)]);

        Assert.IsTrue(scan.Files.All(file => file.Root == new SearchRoot(nested, 9)), "A retry retains the nested root.");
        Assert.AreEqual(pending, scan.Issues.Single().Path);
        Assert.AreEqual(2, progress.Paths("Search").Count(path => path == pending));
        Assert.AreEqual(1, progress.Paths("Search").Count(path => path == Path.GetDirectoryName(ready)));
        CollectionAssert.AreEquivalent(new[] { ready, delayed }, scan.Files.Select(file => file.Path).ToArray());
    }
}
