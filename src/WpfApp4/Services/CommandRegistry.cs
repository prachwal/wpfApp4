namespace WpfApp4.Services;

public sealed class CommandRegistry : ICommandRegistry
{
    private readonly List<CommandPaletteItem> _commands = [];

    public IReadOnlyList<CommandPaletteItem> Commands => _commands.AsReadOnly();

    public void Register(CommandPaletteItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(item.Id);

        int existingIndex = _commands.FindIndex(
            existing => string.Equals(existing.Id, item.Id, StringComparison.Ordinal));

        if (existingIndex >= 0)
        {
            _commands[existingIndex] = item;
        }
        else
        {
            _commands.Add(item);
        }
    }

    public bool Unregister(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        int index = _commands.FindIndex(item => string.Equals(item.Id, id, StringComparison.Ordinal));
        if (index < 0)
        {
            return false;
        }

        _commands.RemoveAt(index);
        return true;
    }

    public bool TryExecute(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        CommandPaletteItem? item = _commands.FirstOrDefault(
            candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));

        if (item is null || (item.CanExecute is not null && !item.CanExecute()))
        {
            return false;
        }

        item.Execute();
        return true;
    }

    public IReadOnlyList<CommandPaletteItem> Search(string? query)
    {
        IEnumerable<CommandPaletteItem> matches = _commands.Where(
            item => item.CanExecute is null || item.CanExecute());

        if (!string.IsNullOrWhiteSpace(query))
        {
            string trimmed = query.Trim();
            matches = matches.Where(item =>
                item.Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || item.Category.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || item.ShortcutGesture.Contains(trimmed, StringComparison.OrdinalIgnoreCase));
        }

        return matches.ToArray();
    }
}
