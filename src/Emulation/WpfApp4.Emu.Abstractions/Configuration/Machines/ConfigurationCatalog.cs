namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>Everything the validator, MCP, UI and persistence know about one machine family. One DI singleton per module.</summary>
public sealed record ConfigurationCatalog(string MachineId, IReadOnlyList<BoardSpec> Boards,
    IReadOnlyList<ComponentDescriptor> Components, IReadOnlyList<AttachmentDescriptor> Attachments,
    IReadOnlyList<MachineConfiguration> Presets) : IBoardCatalog, IComponentCatalog, IAttachmentCatalog
{
    public BoardSpec? Board(string key) => Boards.FirstOrDefault(b => Same(b.Key, key));

    public ComponentDescriptor? Component(string id) => Components.FirstOrDefault(c => Same(c.Id, id));

    public AttachmentDescriptor? Attachment(string id) => Attachments.FirstOrDefault(a => Same(a.Id, id));

    public IReadOnlyList<ComponentDescriptor> CompatibleWith(string boardKey) =>
        [.. Components.Where(c => c.Boards.Contains(boardKey, StringComparer.OrdinalIgnoreCase))];

    public IReadOnlyList<AttachmentDescriptor> CompatibleWith(string cardId, string pointId) =>
        Component(cardId)?.Points.FirstOrDefault(p => p.Id == pointId) is not { } point ? [] :
        [.. Attachments.Where(a => a.Kind == point.Kind
            && (point.Devices is null || point.Devices.Contains(a.Id, StringComparer.OrdinalIgnoreCase))
            && (a.Cards.Count == 0 || a.Cards.Contains(cardId, StringComparer.OrdinalIgnoreCase)))];

    IReadOnlyList<BoardSpec> IBoardCatalog.All => Boards;

    BoardSpec? IBoardCatalog.Find(string key) => Board(key);

    IReadOnlyList<ComponentDescriptor> IComponentCatalog.All => Components;

    ComponentDescriptor? IComponentCatalog.Find(string id) => Component(id);

    IReadOnlyList<AttachmentDescriptor> IAttachmentCatalog.All => Attachments;

    AttachmentDescriptor? IAttachmentCatalog.Find(string id) => Attachment(id);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
