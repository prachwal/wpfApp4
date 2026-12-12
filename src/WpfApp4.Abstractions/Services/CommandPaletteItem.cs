namespace WpfApp4.Services;

public sealed record CommandPaletteItem(
    string Id,
    string Title,
    string Category,
    string ShortcutGesture,
    Func<Task> Execute,
    Func<bool>? CanExecute = null);
