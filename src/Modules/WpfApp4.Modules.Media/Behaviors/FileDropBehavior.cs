using System.Windows;
using System.Windows.Input;

namespace WpfApp4.Modules.Media.Behaviors;

/// <summary>
/// Attached behavior: files dropped on the element are passed to <c>DropCommand</c> as <c>string[]</c>. Keeps the view
/// free of code-behind.
/// </summary>
public static class FileDropBehavior
{
    public static readonly DependencyProperty DropCommandProperty = DependencyProperty.RegisterAttached(
        "DropCommand",
        typeof(ICommand),
        typeof(FileDropBehavior),
        new PropertyMetadata(null, OnDropCommandChanged));

    public static ICommand? GetDropCommand(DependencyObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return (ICommand?)obj.GetValue(DropCommandProperty);
    }

    public static void SetDropCommand(DependencyObject obj, ICommand? value)
    {
        ArgumentNullException.ThrowIfNull(obj);
        obj.SetValue(DropCommandProperty, value);
    }

    private static void OnDropCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        element.AllowDrop = e.NewValue is not null;
        element.PreviewDragOver -= OnDragOver;
        element.Drop -= OnDrop;
        if (e.NewValue is not null)
        {
            element.PreviewDragOver += OnDragOver;
            element.Drop += OnDrop;
        }
    }

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private static void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (sender is DependencyObject target
            && GetDropCommand(target) is { } command
            && e.Data.GetData(DataFormats.FileDrop) is string[] files
            && command.CanExecute(files))
        {
            command.Execute(files);
        }
    }
}
