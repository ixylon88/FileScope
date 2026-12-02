using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace DuplicateFinder.App.Services;

internal static class FileScopeExecutable
{
    private const string FileName = "FileScope.App.exe";

    public static string? Resolve(string? configured)
    {
        if (IsExecutable(configured)) return configured;
        var sibling = Path.Combine(AppContext.BaseDirectory, FileName);
        return File.Exists(sibling) ? sibling : null;
    }

    public static string? Choose(Window owner, string? current)
    {
        var title = LocalizationService.Instance["ChooseFileScope"];
        var picker = new OpenFileDialog { Title = title, Filter = $"{FileName}|{FileName}", FileName = FileName };
        if (Resolve(current) is { } existing) picker.InitialDirectory = Path.GetDirectoryName(existing);
        if (picker.ShowDialog(owner) != true) return null;
        if (!IsExecutable(picker.FileName)) throw new InvalidDataException(title);
        return picker.FileName;
    }

    private static bool IsExecutable(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
        && string.Equals(Path.GetFileName(path), FileName, StringComparison.OrdinalIgnoreCase) && File.Exists(path);
}
