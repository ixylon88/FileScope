namespace DuplicateFinder.App.ViewModels;

/// <summary>Presentation state shared by the rows of one group for the lifetime of a scan.</summary>
public sealed class ResultGroup(int number) : ObservableObject
{
    public int Number { get; } = number;
    public string Title => Number == 0
        ? LocalizationService.Instance["Singles"]
        : LocalizationService.Instance.Format("GroupNumber", Number);

    public bool IsExpanded { get; set => SetProperty(ref field, value); }

    internal void Relocalize() => OnPropertyChanged(nameof(Title));
}
