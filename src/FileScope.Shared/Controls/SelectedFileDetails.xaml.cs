using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using FileScope.Core.Metadata;
using FileScope.Shared.Localization;

namespace FileScope.Shared.Controls;

/// <summary>Optional metadata supplied by the selected row while its details are expanded.</summary>
public interface IDeferredFileDetails
{
    Task LoadDetailsAsync(CancellationToken token);
}

/// <summary>Displays the path and selectable detail text supplied by the host's current selection.</summary>
public partial class SelectedFileDetails : UserControl
{
    private CancellationTokenSource? _read;
    private ZoneReadStatus _originStatus;
    private string _fields = "";

    public static readonly DependencyProperty FilePathProperty = DependencyProperty.Register(
        nameof(FilePath), typeof(string), typeof(SelectedFileDetails),
        new PropertyMetadata("", (element, _) => ((SelectedFileDetails)element).RefreshDetails()));

    public static readonly DependencyProperty DetailsTextProperty = DependencyProperty.Register(
        nameof(DetailsText), typeof(string), typeof(SelectedFileDetails),
        new PropertyMetadata("", (element, _) => ((SelectedFileDetails)element).ShowDetails()));

    public string FilePath { get => (string)GetValue(FilePathProperty); set => SetValue(FilePathProperty, value); }
    public string DetailsText { get => (string)GetValue(DetailsTextProperty); set => SetValue(DetailsTextProperty, value); }

    public SelectedFileDetails()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => RefreshDetails();
        DetailsExpander.Expanded += (_, _) => RefreshDetails();
        DetailsExpander.Collapsed += (_, _) => ClearDetails();
        Loaded += (_, _) =>
        {
            LocalizationService.Instance.CultureChanged += CultureChanged;
            RefreshDetails();
        };
        Unloaded += (_, _) =>
        {
            LocalizationService.Instance.CultureChanged -= CultureChanged;
            ClearDetails();
        };
    }

    private void ClearDetails()
    {
        _read?.Cancel();
        _read = null;
        _originStatus = ZoneReadStatus.Missing;
        _fields = "";
        ShowDetails();
    }

    private void RefreshDetails()
    {
        ClearDetails();
        if (!IsLoaded || !DetailsExpander.IsExpanded || string.IsNullOrEmpty(FilePath) || DesignerProperties.GetIsInDesignMode(this)) return;

        _ = ReadDetailsAsync(FilePath, DataContext as IDeferredFileDetails);
    }

    private async Task ReadDetailsAsync(string path, IDeferredFileDetails? row)
    {
        using var request = new CancellationTokenSource();
        _read = request;
        try
        {
            // Holding an arrow key should not open a stream for every row the selection passes.
            await Task.Delay(120, request.Token).ConfigureAwait(true);
            await Task.WhenAll(ReadOriginAsync(path, request.Token),
                row?.LoadDetailsAsync(request.Token) ?? Task.CompletedTask).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally { if (ReferenceEquals(_read, request)) _read = null; }
    }

    private async Task ReadOriginAsync(string path, CancellationToken token)
    {
#pragma warning disable FSARCH001 // #85 – Move the deferred origin read to the application.
        var origin = await Task.Run(() => ZoneIdentifier.Read(path, token), token).ConfigureAwait(true);
#pragma warning restore FSARCH001
        if (token.IsCancellationRequested) return;

        _originStatus = origin.Status;
        _fields = string.Join(Environment.NewLine, origin.Fields.Select(field => field.Section == "ZoneTransfer"
            ? $"{field.Key}={field.Value}" : $"[{field.Section}] {field.Key}={field.Value}"));
        ShowDetails();
    }

    private void CultureChanged(object? sender, EventArgs e) => ShowDetails();

    private void ShowDetails()
    {
        if (DetailsBox is null) return;
        var strings = LocalizationService.Instance;
        var body = _originStatus switch
        {
            ZoneReadStatus.Read => _fields,
            ZoneReadStatus.Missing => "",
            ZoneReadStatus.Unreadable => strings["OriginUnreadable"],
            ZoneReadStatus.TooLarge => strings["OriginTooLarge"],
            _ => ""
        };
        var details = DetailsText ?? "";
        if (body.Length == 0)
        {
            DetailsBox.Text = details;
            return;
        }

        var separator = details.Length == 0 ? "" : Environment.NewLine + Environment.NewLine;
        var suffix = $"{separator}{strings["OriginTitle"]}{Environment.NewLine}{body}";
        if (DetailsBox.Text == details) DetailsBox.AppendText(suffix);
        else DetailsBox.Text = details + suffix;
    }
}
