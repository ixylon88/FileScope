using FileScope.Core.Files;

namespace FileScope.Core.Export;

internal static class ExportSourceGuard
{
    internal static void Check(string destination, string[] sources, bool replacing, CancellationToken token)
    {
        if (sources.Length == 0) return;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var targetId = replacing && OperatingSystem.IsWindows() ? WindowsFileIdentity.TryReadPath(destination) : null;
        string? resolvedTarget = null;

        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();
            string path;
            try { path = Path.GetFullPath(source); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            { continue; } // An invalid input can still be present as a diagnostic row.

            if (path.Equals(destination, comparison)) throw new ExportSourceConflictException(destination);
            if (!replacing) continue;

            if (targetId.HasValue && WindowsFileIdentity.TryReadPath(path) is { } sourceId)
            {
                if (sourceId == targetId.Value) throw new ExportSourceConflictException(destination);
                continue;
            }

            // Providers without file IDs can still expose the targets of file and directory links.
            if (!File.Exists(path)) continue;
            resolvedTarget ??= ResolveLinks(destination);
            if (ResolveLinks(path).Equals(resolvedTarget, comparison)) throw new ExportSourceConflictException(destination);
        }
    }

    private static string ResolveLinks(string path)
    {
        var resolved = Path.GetPathRoot(path)!;
        var parts = path[resolved.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            resolved = Path.Combine(resolved, parts[i]);
            var link = i == parts.Length - 1 ? File.ResolveLinkTarget(resolved, returnFinalTarget: true)
                : Directory.ResolveLinkTarget(resolved, returnFinalTarget: true);
            if (link != null) resolved = link.FullName;
        }
        return resolved;
    }
}
