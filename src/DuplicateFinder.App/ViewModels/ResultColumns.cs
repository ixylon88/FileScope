using DuplicateFinder.App.Services;

namespace DuplicateFinder.App.ViewModels;

internal sealed class ResultColumns : ColumnLayout<ColumnChoice>
{
    private bool _pathAutoWidth;

    public ResultColumns(Preferences preferences, LocalizationService strings) : base(
    [
        new("Name", "Column_Name", strings, canHide: false),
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
    ], preferences.ColumnOrder, preferences.HiddenColumns)
    {
        _pathAutoWidth = preferences.PathAutoWidth;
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

    public Preferences Capture(Preferences original)
    {
        // Opening an unrelated option must not overwrite a concurrent layout edit.
        var order = ColumnOrder.ToArray();
        var visibilityChanged = Columns.Any(column => column.IsShown != column.IsShownIn(original.HiddenColumns));
        return original with
        {
            ColumnOrder = NormalizeOrder(original.ColumnOrder).Select(column => column.Id).SequenceEqual(order)
                ? original.ColumnOrder : order,
            HiddenColumns = visibilityChanged ? HiddenColumns : original.HiddenColumns,
            PathAutoWidth = PathAutoWidth
        };
    }
}
