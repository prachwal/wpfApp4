namespace WpfApp4.Services;

public interface ICommandRegistry
{
    IReadOnlyList<CommandPaletteItem> Commands { get; }

    void Register(CommandPaletteItem item);

    bool Unregister(string id);

    Task<bool> TryExecuteAsync(string id);

    IReadOnlyList<CommandPaletteItem> Search(string? query);
}
