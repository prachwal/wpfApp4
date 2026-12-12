using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace WpfApp4.Services;

public sealed partial class CommandRegistry : ICommandRegistry
{
    private readonly ILogger<CommandRegistry> _logger;
    private readonly List<CommandPaletteItem> _commands = [];

    [ActivatorUtilitiesConstructor]
    public CommandRegistry(ILogger<CommandRegistry> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public CommandRegistry()
        : this(NullLogger<CommandRegistry>.Instance)
    {
    }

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

        LogCommandRegistered(_logger, item.Id);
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

    public async Task<bool> TryExecuteAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        CommandPaletteItem? item = _commands.FirstOrDefault(
            candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));

        if (item is null || (item.CanExecute is not null && !item.CanExecute()))
        {
            LogCommandSkipped(_logger, id);
            return false;
        }

        await item.Execute().ConfigureAwait(false);
        LogCommandExecuted(_logger, id);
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

    [LoggerMessage(Level = LogLevel.Debug, Message = "Registered command '{CommandId}'.")]
    private static partial void LogCommandRegistered(ILogger logger, string commandId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Executed command '{CommandId}'.")]
    private static partial void LogCommandExecuted(ILogger logger, string commandId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped command '{CommandId}' (not found or disabled).")]
    private static partial void LogCommandSkipped(ILogger logger, string commandId);
}
