using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace DuplicateFinder.App.Services;

internal static class FileScopeExecutable
{
    private const string FileName = "FileScope.App.exe";

    internal sealed record MenuIcon(string Path, DateTime ModifiedUtc, long Length, BitmapSource? Source);

    public static string? Resolve(string? configured)
    {
        if (IsExecutable(configured)) return configured;
        var sibling = Path.Combine(AppContext.BaseDirectory, FileName);
        return File.Exists(sibling) ? sibling : null;
    }

    public static MenuIcon? ReadMenuIcon(string? configured, MenuIcon? cached)
    {
        if (Resolve(configured) is not { } path) return null;
        try
        {
            var file = new FileInfo(path);
            var modified = file.LastWriteTimeUtc;
            var length = file.Length;
            if (cached != null && string.Equals(cached.Path, path, StringComparison.OrdinalIgnoreCase)
                && cached.ModifiedUtc == modified && cached.Length == length)
            {
                return cached;
            }

            return new MenuIcon(path, modified, length, FileMenuIcons.ReadExecutableIcon(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static string? Choose(Window owner, string? current)
    {
        var title = LocalizationService.Instance["ChooseFileScope"];
        var picker = new OpenFileDialog { Title = title, Filter = $"{FileName}|{FileName}", FileName = FileName };
        if (IsExecutableName(current)) picker.InitialDirectory = Path.GetDirectoryName(current);
        if (picker.ShowDialog(owner) != true) return null;
        if (!IsExecutableName(picker.FileName)) throw new InvalidDataException(title);
        return picker.FileName;
    }

    private static bool IsExecutable(string? path) => IsExecutableName(path) && File.Exists(path);

    private static bool IsExecutableName(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
        && string.Equals(Path.GetFileName(path), FileName, StringComparison.OrdinalIgnoreCase);
}
