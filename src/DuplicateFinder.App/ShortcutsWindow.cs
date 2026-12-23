namespace DuplicateFinder.App;

public static class ShortcutsWindow
{
    public static ShortcutsDialog Create(double? width = null, double? height = null)
    {
        var dialog = new ShortcutsDialog(["Scan", "Filter"], ["Mark", "ContextMenu"], width, height);
        dialog.AddSearchGuide(
            (SearchSource.Path, "SearchPathHelp"),
            (SearchSource.Checksum, "SearchHashHelp"),
            (SearchSource.Signature, "SearchSignatureHelp"),
            (SearchSource.Diagnostic, "SearchDiagnosticHelp"),
            (SearchSource.Comparison, "SearchComparisonHelp"));
        dialog.AddGuideTopic("CleanupHelp", "HelpAllStreams", "HelpMainStreamOnly", "CleanupExample");
        dialog.AddGuideTopic("PriorityTitle", "PriorityGuide", "PriorityHelp", "PrioritySafe");
        dialog.AddGuideTopic("RemoveFromSession", "RemoveFromSessionHint", "RemoveFromSessionHelp");
        return dialog;
    }
}
