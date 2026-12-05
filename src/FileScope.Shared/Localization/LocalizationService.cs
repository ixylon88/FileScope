using System.Globalization;
using System.Reflection;
using System.Resources;
using FileScope.Shared.Infrastructure;

namespace FileScope.Shared.Localization;

public sealed record LanguageOption(string CultureName, string NativeName);

public sealed class LocalizationService : ObservableObject
{
    private static readonly ResourceManager Shared = new("FileScope.Shared.Resources.Strings", typeof(LocalizationService).Assembly);
    private ResourceManager? _application;
    private static readonly Lazy<LocalizationService> Current = new(() => new LocalizationService());
    public static LocalizationService Instance => Current.Value;
    public event EventHandler? CultureChanged;
    public IReadOnlyList<LanguageOption> Languages { get; } = Array.AsReadOnly(
    [
        new LanguageOption("en", "English"), new LanguageOption("de", "Deutsch"),
        new LanguageOption("zh-Hans", "简体中文")
    ]);
    public CultureInfo Culture { get; private set; }
    public string DefaultLanguage { get; }
    public string this[string key] => GetString(key, Culture);
    public string GetString(string key, CultureInfo culture) => _application?.GetString(key, culture) ?? SharedText(key, culture) ?? $"[{key}]";

    internal static string? SharedText(string key, CultureInfo culture) => Shared.GetString(key, culture);

    private LocalizationService()
    {
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        DefaultLanguage = language == "de" ? "de" : language == "zh" ? "zh-Hans" : "en";
        Culture = CultureInfo.GetCultureInfo(DefaultLanguage);
        ApplyCulture();
    }

    private LocalizationService(LocalizationService source)
    {
        DefaultLanguage = source.DefaultLanguage;
        Culture = source.Culture;
        _application = source._application;
    }

    public LocalizationService Snapshot() => new(this);

    // The composition root selects its own texts; tests can supply their fixture assembly.
    public void UseApplicationResources(Assembly assembly, string? baseName = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        _application = new ResourceManager(baseName ?? assembly.GetName().Name + ".Resources.Strings", assembly);
        OnPropertyChanged("Item[]");
    }

    public void SetCulture(string name)
    {
        if (Culture.Name == name) return;
        if (!Languages.Any(l => l.CultureName == name)) throw new ArgumentException("Unsupported UI language.", nameof(name));
        Culture = CultureInfo.GetCultureInfo(name);
        ApplyCulture();
        OnPropertyChanged(nameof(Culture));
        OnPropertyChanged("Item[]");
        CultureChanged?.Invoke(this, EventArgs.Empty);
    }

    public string Format(string key, params object?[] arguments) => string.Format(Culture, this[key], arguments);

    public string FormatModificationTime(DateTimeOffset? timestamp) =>
        timestamp is { } value ? $"{value.UtcDateTime.ToString("G", Culture)} UTC" : "";

    private void ApplyCulture()
    {
        CultureInfo.CurrentCulture = Culture;
        CultureInfo.CurrentUICulture = Culture;
        CultureInfo.DefaultThreadCurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
    }
}
