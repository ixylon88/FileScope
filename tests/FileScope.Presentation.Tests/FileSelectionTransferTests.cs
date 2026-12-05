namespace FileScope.Presentation.Tests;

[TestClass]
public sealed class FileSelectionTransferTests
{
    [TestMethod, TestCategory("Shared")]
    public async Task ConcurrentTransfersKeepTheirFullSelectionsAsync()
    {
        var paths = Enumerable.Range(0, 2000).Select(index => $@"C:\Archiv & Büro\中文\Kopie #{index}.dat").ToArray();
        await Task.WhenAll(CheckAsync(paths), CheckAsync([@"\\server\share\zweite Auswahl #1.exe"]));

        static async Task CheckAsync(string[] selection)
        {
            Task<string[]>? receiver = null;
            await FileSelectionTransfer.SendAsync(selection, id => receiver = FileSelectionTransfer.ReceiveAsync(id));
            Assert.IsNotNull(receiver);
            CollectionAssert.AreEqual(selection, await receiver);
        }
    }
}
