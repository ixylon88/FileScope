using DuplicateFinder.App.Services;

namespace DuplicateFinder.App.ViewModels;

internal sealed class ResultColumn(string id, string label, LocalizationService strings, bool localize = true)
    : ColumnChoice(id, label, strings, localize)
{
    // The name cell also owns the mark checkbox and the search indicator.
    public bool CanHide => Id != "Name";
    public bool IsShownIn(string[]? hidden) => !CanHide || hidden?.Contains(Id) != true;
    public bool IsShown { get; set => SetProperty(ref field, !CanHide || value); } = true;
}

internal sealed class ResultColumns : ColumnLayout<ResultColumn>
{
    private bool _pathAutoWidth;

    public ResultColumns(Preferences preferences, LocalizationService strings) : base(
    [
        new("Name", "Name", strings),
        new("Priority", "Priority", strings),
        new("Variant", "Variant", strings),
        new("Size", "Bytes", strings),
        new("Modified", "Modified", strings),
        new("Streams", "Streams", strings),
        new("Signature", "SignatureFilterLabel", strings),
        new("Catalog", "Column_Catalog", strings),
        new("Publisher", "Publisher", strings),
        new("SHA256", "SHA-256", strings, false),
        new("Diagnostic", "Diagnostics", strings),
        new("Path", "Path", strings)
    ], preferences.ColumnOrder)
    {
        _pathAutoWidth = preferences.PathAutoWidth;
        SetHiddenColumns(preferences.HiddenColumns);
    }

    public override bool PathAutoWidth
    {
        get => _pathAutoWidth;
        set => SetProperty(ref _pathAutoWidth, value);
    }

    public void Restore(Preferences preferences)
    {
        SetColumnOrder(preferences.ColumnOrder);
        SetHiddenColumns(preferences.HiddenColumns);
        PathAutoWidth = preferences.PathAutoWidth;
    }

    private void SetHiddenColumns(string[]? hidden)
    {
        foreach (var column in Columns) column.IsShown = column.IsShownIn(hidden);
    }

    public Preferences Capture(Preferences original)
    {
        // Opening an unrelated option must not overwrite a concurrent layout edit.
        var order = ColumnOrder.ToArray();
        var hidden = Columns.Where(column => !column.IsShown).Select(column => column.Id).ToArray();
        var visibilityChanged = Columns.Any(column => column.IsShown != column.IsShownIn(original.HiddenColumns));
        return original with
        {
            ColumnOrder = NormalizeOrder(original.ColumnOrder).Select(column => column.Id).SequenceEqual(order)
                ? original.ColumnOrder : order,
            HiddenColumns = visibilityChanged ? hidden : original.HiddenColumns
        };
    }
}
