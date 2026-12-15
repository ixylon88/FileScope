using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using FileScope.UI.Infrastructure;

namespace FileScope.UI.Controls;

// Only this view adapter knows DataGridColumn. Options store stable IDs, never controls.
public static class ColumnLayoutBehavior
{
    public static readonly DependencyProperty IdProperty = DependencyProperty.RegisterAttached(
        "Id", typeof(string), typeof(ColumnLayoutBehavior), new PropertyMetadata(""));
    public static string GetId(DependencyObject target) => (string)target.GetValue(IdProperty);
    public static void SetId(DependencyObject target, string value) => target.SetValue(IdProperty, value);

    public static readonly DependencyProperty OptionsProperty = DependencyProperty.RegisterAttached(
        "Options", typeof(IColumnLayout), typeof(ColumnLayoutBehavior), new PropertyMetadata(null, OnOptionsChanged));
    public static IColumnLayout? GetOptions(DependencyObject target) => (IColumnLayout?)target.GetValue(OptionsProperty);
    public static void SetOptions(DependencyObject target, IColumnLayout? value) => target.SetValue(OptionsProperty, value);

    // The app controls availability (for example, whether a hash is enabled).
    // The checkbox is an independent preference and survives changes in availability.
    public static readonly DependencyProperty IsAvailableProperty = DependencyProperty.RegisterAttached(
        "IsAvailable", typeof(bool), typeof(ColumnLayoutBehavior), new PropertyMetadata(true, OnVisibilityChanged));
    public static bool GetIsAvailable(DependencyObject target) => (bool)target.GetValue(IsAvailableProperty);
    public static void SetIsAvailable(DependencyObject target, bool value) => target.SetValue(IsAvailableProperty, value);

    private static readonly DependencyProperty IsShownProperty = DependencyProperty.RegisterAttached(
        "IsShown", typeof(bool), typeof(ColumnLayoutBehavior), new PropertyMetadata(true, OnVisibilityChanged));

    private static void OnVisibilityChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not DataGridColumn column) return;
        column.Visibility = GetIsAvailable(column) && (bool)column.GetValue(IsShownProperty)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private static readonly DependencyProperty ControllerProperty = DependencyProperty.RegisterAttached(
        "Controller", typeof(Controller), typeof(ColumnLayoutBehavior));
    private static void OnOptionsChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not DataGrid grid) return;
        (grid.GetValue(ControllerProperty) as Controller)?.Dispose();
#pragma warning disable CA2000 // Dispose objects before losing scope: we dispose on new assignments (line above)
        grid.SetValue(ControllerProperty, args.NewValue is IColumnLayout options ? new Controller(grid, options) : null);
#pragma warning restore CA2000 // Dispose objects before losing scope
    }

    public static Action CaptureWidths(DataGrid grid)
    {
        var widths = grid.Columns.Select(column => (Column: column, Width: column.Width)).ToArray();
        return () =>
        {
            // A language or hash-format rollback can queue one final fit for the next layout pass.
            (grid.GetValue(ControllerProperty) as Controller)?.CancelFit();
            foreach (var (column, width) in widths) column.Width = width;
        };
    }

    private sealed class Controller : IDisposable
    {
        private readonly DataGrid _grid;
        private readonly IColumnLayout _options;
        private bool _connected, _applying;
        private DispatcherOperation? _pendingFit;

        public Controller(DataGrid grid, IColumnLayout options)
        {
            _grid = grid;
            _options = options;
            grid.Loaded += OnLoaded;
            grid.Unloaded += OnUnloaded;
            Connect();
        }
        private void OnLoaded(object sender, RoutedEventArgs args) => Connect();
        private void OnUnloaded(object sender, RoutedEventArgs args) => Disconnect();
        private void Connect()
        {
            if (!_connected)
            {
                _connected = true;
                _options.ColumnOrderChanged += OnOrderChanged;
                _options.FitRequested += OnFitRequested;
                _options.PropertyChanged += OnOptionChanged;
                _grid.ColumnReordered += OnColumnReordered;
            }
            ApplyOrder(bindVisibility: true);
            ApplyPathWidth();
        }
        private void Disconnect()
        {
            _connected = false;
            _options.ColumnOrderChanged -= OnOrderChanged;
            _options.FitRequested -= OnFitRequested;
            _options.PropertyChanged -= OnOptionChanged;
            _grid.ColumnReordered -= OnColumnReordered;
            CancelFit();
        }
        public void CancelFit()
        {
            _pendingFit?.Abort();
            _pendingFit = null;
        }
        private void OnOptionChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(IColumnLayout.PathAutoWidth)) ApplyPathWidth();
        }
        private void ApplyPathWidth()
        {
            var column = _grid.Columns.FirstOrDefault(column => GetId(column) == "Path");
            if (column is not null) PathColumnWidth.Apply(column, _options.PathAutoWidth);
        }
        private void OnOrderChanged(object? sender, EventArgs args) => ApplyOrder();
        private void ApplyOrder(bool bindVisibility = false)
        {
            if (_applying || _grid.Columns.Count == 0) return;

            // XAML may set FrozenColumnCount before adding any columns. WPF then
            // coerces it to zero and delays updating it until the first measure.
            // Refresh it before saving/restoring, or we permanently overwrite the
            // requested count with that temporary zero during initial ordering.
            _grid.CoerceValue(DataGrid.FrozenColumnCountProperty);
            var frozen = _grid.FrozenColumnCount;

            _applying = true;
            try
            {
                // Allow any column to cross the frozen boundary in the options dialog.
                _grid.FrozenColumnCount = 0;
                var columns = _grid.Columns.Where(column => GetId(column).Length != 0).ToDictionary(GetId);
                var index = 0;
                foreach (var choice in _options.Columns)
                {
                    if (!columns.TryGetValue(choice.Id, out var column)) continue;
                    column.DisplayIndex = index++;
                    if (bindVisibility)
                    {
                        BindingOperations.SetBinding(column, IsShownProperty, new Binding(nameof(ColumnChoice.IsShown))
                        {
                            Source = choice,
                            Mode = BindingMode.OneWay
                        });
                    }
                }
            }
            finally { _grid.FrozenColumnCount = frozen; _applying = false; }
        }
        private void OnColumnReordered(object? sender, DataGridColumnEventArgs args)
        {
            if (_applying) return;
            _applying = true;
            try { _options.SetColumnOrder(_grid.Columns.OrderBy(column => column.DisplayIndex).Select(GetId)); }
            finally { _applying = false; }
        }
        private void OnFitRequested(object? sender, EventArgs args)
        {
            if (!_connected || _pendingFit?.Status == DispatcherOperationStatus.Pending) return;
            // Wait for translated/formatted cell bindings before measuring them.
            _pendingFit = _grid.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                _pendingFit = null;
                if (!_connected) return;
                foreach (var column in _grid.Columns)
                {
                    if (GetId(column) == "Path" && !_options.PathAutoWidth) continue;
                    column.Width = DataGridLength.SizeToHeader;
                    column.Width = DataGridLength.Auto;
                }
                _grid.InvalidateMeasure();
            }));
        }
        public void Dispose()
        {
            Disconnect();
            foreach (var column in _grid.Columns) BindingOperations.ClearBinding(column, IsShownProperty);
            _grid.Loaded -= OnLoaded;
            _grid.Unloaded -= OnUnloaded;
        }
    }
}
