namespace FileScope.Presentation;

public static class FileDiagnosticText
{
    public static string? Format(MissingPath? missing, string? original, ILocalizedStrings strings, string? displayedPath = null)
    {
        if (missing == null) return original;

        var reason = strings[missing.IsDirectory ? "Error_PathNotFound" : "Error_NotFound"];
        return string.IsNullOrEmpty(missing.Path) || missing.Path == displayedPath ? reason : $"{reason} · {missing.Path}";
    }
}
