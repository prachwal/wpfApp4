namespace WpfApp4.Services;

/// <summary>Reusable implementation families for grouping hardware port panels and adapters across machines.</summary>
public enum MachinePortGroup
{
    CommodoreBus,
    SerialParallel,
    ExpansionStorage,
    GameControllers,
    TerminalAscii,
    CoreAv
}

/// <summary>Physical connector or bus protocol kind exposed in a machine RearPanel or ExpansionSlots view.</summary>
public enum MachinePortKind
{
    Serial,
    Parallel,
    Joystick,
    Mouse,
    Gamepad,
    Keypad,
    Keyboard,
    Iec,
    Ieee488,
    Sio,
    Floppy,
    HardDisk,
    Tape,
    Cartridge,
    ExpansionSlot,
    Midi,
    Video,
    Audio,
    Network,
    UserPort,
    LinkCable
}

/// <summary>UI- and MCP-ready descriptor for one physical port or expansion slot on a machine.</summary>
public sealed record MachinePortDescriptor(
    string Id,
    string Label,
    MachinePortKind Kind,
    MachinePortGroup Group,
    string Detail = "",
    bool IsAvailable = true,
    bool IsHotPlugSupported = false);

/// <summary>Optional contract implemented by machine ViewModels exposing rear-panel ports and expansion slots.</summary>
public interface IEmulatorPortsController
{
    IReadOnlyList<MachinePortDescriptor> RearPanelPorts { get; }
    IReadOnlyList<MachinePortDescriptor> ExpansionSlots { get; }
}

/// <summary>Single source of truth grouping all 45 emulated machines into reusable port implementation families.</summary>
public static class MachinePortGroupCatalog
{
    private static readonly Dictionary<string, IReadOnlyList<MachinePortGroup>> GroupsByMachine =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Commodore IEC / IEEE-488 / UserPort
            ["c64"] = [MachinePortGroup.CommodoreBus, MachinePortGroup.SerialParallel, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["c128"] = [MachinePortGroup.CommodoreBus, MachinePortGroup.SerialParallel, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["vic20"] = [MachinePortGroup.CommodoreBus, MachinePortGroup.SerialParallel, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["plus4"] = [MachinePortGroup.CommodoreBus, MachinePortGroup.SerialParallel, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["pet"] = [MachinePortGroup.CommodoreBus, MachinePortGroup.CoreAv],

            // Expansion / disk / workstation computers
            ["pc"] = [MachinePortGroup.ExpansionStorage, MachinePortGroup.SerialParallel, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["amiga"] = [MachinePortGroup.ExpansionStorage, MachinePortGroup.SerialParallel, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["atarist"] = [MachinePortGroup.ExpansionStorage, MachinePortGroup.SerialParallel, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["macintosh"] = [MachinePortGroup.ExpansionStorage, MachinePortGroup.SerialParallel, MachinePortGroup.CoreAv],
            ["applelisa"] = [MachinePortGroup.ExpansionStorage, MachinePortGroup.SerialParallel, MachinePortGroup.CoreAv],
            ["x68000"] = [MachinePortGroup.ExpansionStorage, MachinePortGroup.SerialParallel, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["apple2"] = [MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["apple2e"] = [MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],

            // 8-bit home computers (Serial/Parallel/Expansion/Joysticks)
            ["amstrad"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["msx"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["msx2"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["zxspectrum"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["zx80"] = [MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["zx81"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["sinclairql"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["atari800"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["bbcmicro"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["atom"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["oric"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["coco"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["einstein"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["sordm5"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["mtx"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["svi"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.GameControllers, MachinePortGroup.CoreAv],
            ["kaypro"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["trs80"] = [MachinePortGroup.SerialParallel, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],

            // Serial / ASCII terminals
            ["cpm"] = [MachinePortGroup.TerminalAscii, MachinePortGroup.ExpansionStorage],
            ["apple1"] = [MachinePortGroup.TerminalAscii, MachinePortGroup.CoreAv],
            ["console6502"] = [MachinePortGroup.TerminalAscii],
            ["console68000"] = [MachinePortGroup.TerminalAscii],
            ["console1802"] = [MachinePortGroup.TerminalAscii],

            // Consoles & handhelds
            ["nes"] = [MachinePortGroup.GameControllers, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["gameboy"] = [MachinePortGroup.GameControllers, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["megadrive"] = [MachinePortGroup.GameControllers, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["mastersystem"] = [MachinePortGroup.GameControllers, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["sg1000"] = [MachinePortGroup.GameControllers, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["colecovision"] = [MachinePortGroup.GameControllers, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["atari5200"] = [MachinePortGroup.GameControllers, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["cosmacvip"] = [MachinePortGroup.GameControllers, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
            ["creativision"] = [MachinePortGroup.GameControllers, MachinePortGroup.ExpansionStorage, MachinePortGroup.CoreAv],
        };

    public static IReadOnlyDictionary<string, IReadOnlyList<MachinePortGroup>> All => GroupsByMachine;

    public static IReadOnlyList<MachinePortGroup> GetGroups(string machineId) =>
        GroupsByMachine.TryGetValue(machineId, out var groups) ? groups : [];
}
