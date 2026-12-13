namespace DuplicateFinder.App.ViewModels;

/// <summary>Presentation state shared by the rows of one group for the lifetime of a scan.</summary>
public sealed class ResultGroup(int number, long? sizeInBytes = null) : FileGroupHeader(sizeInBytes)
{
    public int Number { get; } = number;
    internal bool HasMixedPriorities { get; set; }
    internal int MarkedCount { get; set; }
    public override string Title => Number == 0
        ? LocalizationService.Instance["Singles"]
        : LocalizationService.Instance.Format("GroupNumber", Number);

    public override string SizeDetail => Number == 0 ? "" : FormatSize();
}
