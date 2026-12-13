namespace DuplicateFinder.App;

public static class ShortcutsWindow
{
    public static ShortcutsDialog Create(double? width = null, double? height = null)
    {
        var dialog = new ShortcutsDialog(["Scan", "Filter"], ["Mark", "ContextMenu"], width, height);
        dialog.AddGuideTopic("CleanupHelp", "HelpAllStreams", "HelpMainStreamOnly", "CleanupExample");
        return dialog;
    }
}
