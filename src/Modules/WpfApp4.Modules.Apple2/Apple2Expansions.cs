using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Apple2;

internal static class Apple2Expansions
{
    public const string LanguageCardId = "language-card";
    public const string PrinterId = "printer-fx80";
    public const string SuperSerialId = "super-serial";
    public const string SilentypeId = "silentype";
    public const string MemoryExpansionId = "memory-slinky";
    public const string ClockId = "thunderclock";
    public const string EightyColumnId = "eighty-column";
    public const string Z80Id = "z80-softcard";
    public const string ProDosHddId = "prodos-hdd";
    public const string Saturn128kId = "saturn-128k";
    public const string GrapplerPlusId = "grappler-plus";
    public const string MouseId = "mouse";
    public const string Uthernet2Id = "uthernet2";
    public const string MockingboardId = "mockingboard";
    public const string JoyportId = "joyport";
    public const string MachineId = "apple2";

    public static readonly IReadOnlyList<ExpansionDefinition<Apple2ViewModel>> All =
    [
        new(new ExpansionInfo(MachineId, LanguageCardId, "16 KiB Language Card (RAM)", ExpansionBus.ExpansionPort,
                ExpansionScope.Copy, ResetsMachine: true, NameKey: "Apple2_LanguageCard", McpNote: "16 KiB RAM card in Apple II slot 0; no Autostart ROM"),
            vm => vm.Session.HasLanguageCard,
            (vm, attached) => vm.Session.SetLanguageCard(attached)),
        new(new ExpansionInfo(MachineId, PrinterId, "Epson FX-80", ExpansionBus.Centronics,
                ExpansionScope.Copy, McpNote: "Apple II Parallel Printer card in slot 1; direct byte output works, PR#1 firmware requires local 256 B PROM."),
            vm => vm.Session.PrinterStatus?.ProfileId == "fx80",
            (vm, attached) => ((IPrinterExpansionHost)vm).SetPrinter("fx80", attached)),
        new(new ExpansionInfo(MachineId, SuperSerialId, "Apple Super Serial Card (slot 2)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "6551 serial card in slot 2; 341-0065 ROM is optional and user-supplied."),
            vm => vm.Session.HasSuperSerialCard,
            (vm, attached) => vm.Session.SetSuperSerialCard(attached)),
        new(new ExpansionInfo(MachineId, SilentypeId, "Apple Silentype (slot 1)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "Separate Silentype interface card in slot 1; requires local 2 KiB 341-0039 ROM. The printer mechanism and byte output are not emulated."),
            vm => vm.Session.HasSilentypeCard,
            (vm, attached) => vm.Session.SetSilentypeCard(attached),
            vm => vm.Session.SilentypeUnavailableReasonKey),
        new(new ExpansionInfo(MachineId, EightyColumnId, "Videx 80-Column Card (slot 3)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "80x24 text card in slot 3; 2 KiB ROM is optional."),
            vm => vm.Session.HasEightyColumnCard,
            (vm, attached) => vm.Session.SetEightyColumnCard(attached)),
        new(new ExpansionInfo(MachineId, MemoryExpansionId, "Apple II Memory Expansion 1 MiB (slot 4)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "1 MiB Slinky RAM card in slot 4; 341-0344A ROM is optional."),
            vm => vm.Session.HasMemoryExpansionCard,
            (vm, attached) => vm.Session.SetMemoryExpansionCard(attached)),
        new(new ExpansionInfo(MachineId, ClockId, "Thunderclock Plus / TimeMaster RTC (slot 5)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "ProDOS-compatible real-time clock card in slot 5."),
            vm => vm.Session.HasClockCard,
            (vm, attached) => vm.Session.SetClockCard(attached),
            vm => vm.Session.ClockUnavailableReasonKey),
        new(new ExpansionInfo(MachineId, Z80Id, "Microsoft Z-80 SoftCard (slot 5)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "Z80 coprocessor card in slot 5 for CP/M."),
            vm => vm.Session.HasZ80Card,
            (vm, attached) => vm.Session.SetZ80Card(attached),
            vm => vm.Session.Z80UnavailableReasonKey),
        new(new ExpansionInfo(MachineId, ProDosHddId, "ProDOS Hard Disk (slot 7)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "ProDOS block device hard disk controller in slot 7 (.hdv/.po)."),
            vm => vm.Session.HasProDosHardDiskCard,
            (vm, attached) => vm.Session.SetProDosHardDiskCard(attached)),
        new(new ExpansionInfo(MachineId, Saturn128kId, "Saturn 128K RAM Card (slot 0)", ExpansionBus.ExpansionPort,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "128 KiB banked RAM card (8x 16 KiB) in slot 0."),
            vm => vm.Session.HasSaturn128kCard,
            (vm, attached) => vm.Session.SetSaturn128kCard(attached),
            vm => vm.Session.Saturn128kUnavailableReasonKey),
        new(new ExpansionInfo(MachineId, GrapplerPlusId, "Orange Micro Grappler+ (slot 1)", ExpansionBus.Centronics,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "Parallel printer interface with graphics dump firmware in slot 1; 2 KiB or 4 KiB ROM is optional."),
            vm => vm.Session.HasGrapplerPlusCard,
            (vm, attached) => vm.Session.SetGrapplerPlusCard(attached),
            vm => vm.Session.GrapplerPlusUnavailableReasonKey),
        new(new ExpansionInfo(MachineId, MouseId, "AppleMouse II (slot 2)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "AppleMouse II pointing device interface in slot 2; 2 KiB ROM is optional."),
            vm => vm.Session.HasMouseCard,
            (vm, attached) => vm.Session.SetMouseCard(attached),
            vm => vm.Session.MouseUnavailableReasonKey),
        new(new ExpansionInfo(MachineId, Uthernet2Id, "Uthernet II W5100 Ethernet (slot 3)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "WIZnet W5100 Ethernet card in slot 3, gated by user network consent."),
            vm => vm.Session.HasUthernet2Card,
            (vm, attached) => vm.Session.SetUthernet2Card(attached),
            vm => vm.Session.Uthernet2UnavailableReasonKey),
        new(new ExpansionInfo(MachineId, MockingboardId, "Mockingboard C Sound Card (slot 4)", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "Stereo sound card (2x 6522 VIA + 2x AY-3-8910 PSG) in slot 4."),
            vm => vm.Session.HasMockingboardCard,
            (vm, attached) => vm.Session.SetMockingboardCard(attached),
            vm => vm.Session.MockingboardUnavailableReasonKey),
        new(new ExpansionInfo(MachineId, JoyportId, "Sirius Joyport Dual Joystick", ExpansionBus.Internal,
                ExpansionScope.Copy, ResetsMachine: true, McpNote: "Dual Atari/Apple joystick interface card (ports 1 and 2)."),
            vm => vm.Session.HasJoyportCard,
            (vm, attached) => vm.Session.SetJoyportCard(attached)),
    ];
}
