using DuplicateFinder.App.Presentation;

namespace DuplicateFinder.App.ViewModels;

/// <summary>A size-group header in the overview, also used by result groups in the main window.</summary>
public class FileGroupHeader(long? sizeInBytes) : ObservableObject
{
    public virtual string Title => FormatSize();
    public virtual string SizeDetail => "";
    public bool IsExpanded { get; set => SetProperty(ref field, value); }

    internal void Relocalize()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(SizeDetail));
    }

    protected string FormatSize() => FormatSize(sizeInBytes);

    internal static string FormatSize(long? length)
    {
        if (length is not long bytes) return "";
        var strings = LocalizationService.Instance;
        var unit = bytes switch
        {
            >= (long)FileSizeUnit.Gigabytes => FileSizeUnit.Gigabytes,
            >= (long)FileSizeUnit.Megabytes => FileSizeUnit.Megabytes,
            >= (long)FileSizeUnit.Kilobytes => FileSizeUnit.Kilobytes,
            _ => FileSizeUnit.Bytes
        };
        return unit == FileSizeUnit.Bytes ? strings.Format("GroupExactBytes", bytes)
            : strings.Format("GroupFileSize", bytes / (decimal)unit, FileSizeInput.Units[unit], bytes);
    }
}
