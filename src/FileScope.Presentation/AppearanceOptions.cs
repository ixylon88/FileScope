namespace FileScope.Presentation;

public static class AppearanceOptions
{
    public static IReadOnlyList<FilterOption<AppTheme>> Themes(ILocalizedStrings strings) =>
        Enum.GetValues<AppTheme>()
            .Select(theme => new FilterOption<AppTheme>(theme, $"Theme_{theme}", strings))
            .ToList().AsReadOnly();

    public static IReadOnlyList<FilterOption<HashFormat>> HashFormats(ILocalizedStrings strings) =>
        Enum.GetValues<HashFormat>()
            .Select(format => new FilterOption<HashFormat>(format, $"HashFormat_{format}", strings))
            .ToList().AsReadOnly();
}
