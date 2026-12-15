using System.ComponentModel;

namespace FileScope.Presentation;

public sealed class FilterOption<T>(T value, Func<string> label) : INotifyPropertyChanged
{
    public FilterOption(T value, string resourceKey, ILocalizedStrings strings)
        : this(value, () => strings[resourceKey]) { }

    public T Value { get; } = value;
    public string Label => label();
    public event PropertyChangedEventHandler? PropertyChanged;
    public void RefreshLanguage() => PropertyChanged?.Invoke(this, new(nameof(Label)));
}
