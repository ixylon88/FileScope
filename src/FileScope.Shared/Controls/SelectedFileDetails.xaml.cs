using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using FileScope.Contracts;
using FileScope.Shared.Localization;

namespace FileScope.Shared.Controls;

/// <summary>Displays the path and selectable detail text supplied by the host's current selection.</summary>
public partial class SelectedFileDetails : UserControl
{
    private ZoneReadStatus _originStatus;
    private string _fields = "";

    /// <summary>Reports the visible file, or null when the panel no longer needs its details.</summary>
    public event EventHandler<string?>? ExpandedFileChanged;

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
        DetailsExpander.Collapsed += (_, _) => ChangeFile(null);
        Loaded += (_, _) =>
        {
            LocalizationService.Instance.CultureChanged += CultureChanged;
            RefreshDetails();
        };
        Unloaded += (_, _) =>
        {
            LocalizationService.Instance.CultureChanged -= CultureChanged;
            ChangeFile(null);
        };
    }

    private void RefreshDetails()
    {
        var visible = IsLoaded && DetailsExpander.IsExpanded && !string.IsNullOrEmpty(FilePath)
            && !DesignerProperties.GetIsInDesignMode(this);
        ChangeFile(visible ? FilePath : null);
    }

    private void ChangeFile(string? path)
    {
        _originStatus = ZoneReadStatus.Missing;
        _fields = "";
        ShowDetails();
        ExpandedFileChanged?.Invoke(this, path);
    }

    public void ShowOrigin(ZoneIdentifierResult origin)
    {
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
