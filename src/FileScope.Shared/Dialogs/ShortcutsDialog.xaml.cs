using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FileScope.Shared.Infrastructure;
using FileScope.Shared.Localization;
using FileScope.Shared.Presentation;

namespace FileScope.Shared.Dialogs;

/// <summary>Shows the common table shortcuts together with the commands available in the host application.</summary>
public partial class ShortcutsDialog : Window
{
    public RelayCommand CloseCommand => field ??= new(Close);

    public ShortcutsDialog(IReadOnlyList<string> actions, IReadOnlyList<string> selection,
        double? width = null, double? height = null)
    {
        InitializeComponent();
        InputBindings.Add(new KeyBinding(CloseCommand, Key.Escape, ModifierKeys.None));

        InsertShortcuts(ActionsList, 0, actions);
        InsertShortcuts(SelectionList, SelectionList.Children.Count, selection);
        AddGuideTopic("ResultSearchHeading", "ResultSearchHelp");
        WindowPlacement.FitToWorkArea(this, width, height);
    }

    public void AddGuideTopic(string heading, params string[] paragraphs)
    {
        var content = new StackPanel();
        foreach (var key in paragraphs)
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 0) };
            text.SetBinding(TextBlock.TextProperty, LocExtension.CreateBinding(key));
            content.Children.Add(text);
        }
        AddGuideTopic(heading, content);
    }

    public void AddGuideTopic(string heading, UIElement content)
    {
        var topic = new Expander { Content = content, Margin = new(0, 14, 0, 0) };
        topic.SetBinding(Expander.HeaderProperty, LocExtension.CreateBinding(heading));
        GuideTopics.Children.Add(topic);
    }

    public static void BindHelp(Window owner, Func<ShortcutsDialog> createDialog)
    {
        owner.InputBindings.Add(new KeyBinding(ApplicationCommands.Help, Key.F1, ModifierKeys.None));
        owner.CommandBindings.Add(new CommandBinding(ApplicationCommands.Help, (_, args) =>
        {
            args.Handled = true;
            var dialog = createDialog();
            dialog.Owner = owner;
            dialog.ShowDialog();
        }));
    }

    private static void InsertShortcuts(Panel group, int index, IReadOnlyList<string> shortcuts)
    {
        foreach (var shortcut in shortcuts)
        {
            var row = new HeaderedContentControl();
            row.SetBinding(HeaderedContentControl.HeaderProperty, LocExtension.CreateBinding($"Shortcut{shortcut}Keys"));
            row.SetBinding(ContentControl.ContentProperty, LocExtension.CreateBinding($"Shortcut{shortcut}Action"));
            group.Children.Insert(index++, row);
        }
    }
}
