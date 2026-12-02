namespace WpfApp4.Services;

public enum ExpansionScope { Copy, MachineType }

public enum ExpansionBus { ExpansionPort, Centronics, Iec, Ieee488, Sio, UserPort, JoystickPort, Memory, Disk, Network, Internal }

/// <summary>What the host may know about a device without a running machine: MCP descriptions, docs, tests.</summary>
public sealed record ExpansionInfo(
    string MachineId,        // IEmulatorRuntimeController.MachineId
    string Id,               // persisted in settings.json and used as MCP expansionId; never rename
    string Name,             // proper product name, shown when NameKey is null
    ExpansionBus Bus,
    ExpansionScope Scope = ExpansionScope.Copy,
    bool ResetsMachine = false,
    string? NameKey = null,  // resx key when the name needs translating
    string? McpNote = null); // one English clause for the set_expansion description
