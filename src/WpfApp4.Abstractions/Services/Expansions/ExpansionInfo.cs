namespace WpfApp4.Services;

/// <summary><see cref="Configuration"/>: the device is a card of a machine configuration (see machine_configure), not a separate switch saved with the copy.</summary>
public enum ExpansionScope { Copy, MachineType, Configuration }

/// <summary><see cref="Isa"/> and <see cref="Mca"/>: cards of the PC bus slots.</summary>
public enum ExpansionBus { ExpansionPort, Centronics, Iec, Ieee488, Sio, UserPort, JoystickPort, Memory, Disk, Network, Internal, Isa, Mca }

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
