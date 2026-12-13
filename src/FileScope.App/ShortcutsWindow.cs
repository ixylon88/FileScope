namespace FileScope.App;

public static class ShortcutsWindow
{
    public static ShortcutsDialog Create(double? width = null, double? height = null)
    {
        var dialog = new ShortcutsDialog(["Open", "Clear"], ["ContextMenu"], width, height);
        dialog.AddSearchGuide(
            (SearchSource.Path, "SearchPathHelp"),
            (SearchSource.Checksum, "SearchHashHelp"),
            (SearchSource.Signature, "SearchSignatureHelp"),
            (SearchSource.Signature, "SearchCatalogHelp"),
            (SearchSource.Property, "SearchPropertyHelp"),
            (SearchSource.Diagnostic, "SearchDiagnosticHelp"));
        dialog.AddGuideTopic("IntakeFilterLabel", new IntakeFilterExamples());
        return dialog;
    }
}
