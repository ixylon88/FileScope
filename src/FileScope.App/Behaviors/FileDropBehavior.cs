using System.Windows;
using System.Windows.Input;

namespace FileScope.App.Behaviors;

public static class FileDropBehavior
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(FileDropBehavior), new PropertyMetadata(null, OnCommandChanged));
    public static void SetCommand(DependencyObject target, ICommand? value) => target.SetValue(CommandProperty, value);
    public static ICommand? GetCommand(DependencyObject target) => (ICommand?)target.GetValue(CommandProperty);

    public static readonly DependencyProperty CanAcceptFilesProperty = DependencyProperty.RegisterAttached(
        "CanAcceptFiles", typeof(bool), typeof(FileDropBehavior), new PropertyMetadata(true));
    public static void SetCanAcceptFiles(DependencyObject target, bool value) => target.SetValue(CanAcceptFilesProperty, value);
    public static bool GetCanAcceptFiles(DependencyObject target) => (bool)target.GetValue(CanAcceptFilesProperty);

    private static void OnCommandChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not UIElement element) return;
        if (args.OldValue is not null)
        {
            element.RemoveHandler(UIElement.PreviewDragOverEvent, new DragEventHandler(OnDragOver));
            element.RemoveHandler(UIElement.PreviewDropEvent, new DragEventHandler(OnDrop));
        }
        if (args.NewValue is not null)
        {
            element.AllowDrop = true;
            // Preview + handledEventsToo also works above TextBoxes and the DataGrid.
            element.AddHandler(UIElement.PreviewDragOverEvent, new DragEventHandler(OnDragOver), true);
            element.AddHandler(UIElement.PreviewDropEvent, new DragEventHandler(OnDrop), true);
        }
    }

    private static bool CanAccept(DependencyObject target, DragEventArgs args) =>
        GetCanAcceptFiles(target) && (args.AllowedEffects & DragDropEffects.Copy) != 0 && args.Data.GetDataPresent(DataFormats.FileDrop);

    private static void OnDragOver(object sender, DragEventArgs args)
    {
        // DragOver repeats while the pointer moves. Ask the shell for the paths only on Drop.
        args.Effects = CanAccept((DependencyObject)sender, args) ? DragDropEffects.Copy : DragDropEffects.None;
        args.Handled = true;
    }

    private static void OnDrop(object sender, DragEventArgs args)
    {
        var target = (DependencyObject)sender;
        args.Handled = true;
        args.Effects = DragDropEffects.None;
        if (!CanAccept(target, args) || GetCommand(target) is not { } command) return;
        if (args.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files || !command.CanExecute(files)) return;
        args.Effects = DragDropEffects.Copy;
        command.Execute(files);
    }
}
