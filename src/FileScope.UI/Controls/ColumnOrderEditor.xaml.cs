using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FileScope.UI.Controls;

public partial class ColumnOrderEditor : Grid
{
    public ColumnOrderEditor()
    {
        InitializeComponent();
        ColumnList.SelectionChanged += (_, _) => RevealSelection();
        ((INotifyCollectionChanged)ColumnList.Items).CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Move) RevealSelection();
        };
    }

    public DataTemplate ColumnTemplate { get => ColumnList.ItemTemplate; set => ColumnList.ItemTemplate = value; }

    private void RevealSelection() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
    {
        if (IsVisible && ColumnList.SelectedItem is { } selected) ColumnList.ScrollIntoView(selected);
    }));
}
