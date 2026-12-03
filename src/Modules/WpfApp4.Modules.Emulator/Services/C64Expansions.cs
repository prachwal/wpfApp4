using WpfApp4.Services;

namespace WpfApp4.Modules.Emulator.Services;

/// <summary>
/// The C64's removable devices as expansion definitions (see docs/emulation/declarative-extensions-design.md).
/// Sources: the Commodore 1700/1764/1750 REU manuals (128, 256 and 512 KB); a second SID is decoded at $D420, $D500 or
/// $DE00 (the addresses the SID board decodes); the Commodore 1351
/// mouse is a paddle pair on control port 1, read through the SID POT registers $D419/$D41A.
/// </summary>
internal static class C64Expansions
{
    public static readonly IReadOnlyList<ExpansionDefinition<C64EmulatorSession>> All =
    [
        SecondSid("sid2-d420", 0xD420, "Emulator_Sid2_D420"),
        SecondSid("sid2-d500", 0xD500, "Emulator_Sid2_D500"),
        SecondSid("sid2-de00", 0xDE00, "Emulator_Sid2_DE00"),
        Reu(128, "REU 1700 (128 KB)"),
        Reu(256, "REU 1764 (256 KB)"),
        Reu(512, "REU 1750 (512 KB)"),
        new(new ExpansionInfo("c64", "mouse-1351", "Commodore 1351 mouse", ExpansionBus.JoystickPort, ExpansionScope.Copy,
                McpNote: "control port 1, no reset, excludes the light pen; drive it with set_mouse"),
            s => s.MouseAttached,
            (s, attached) => s.SetMouseAttached(attached),
            s => s.LightPenAttached ? "Emulator_ControlPortBusy" : null),
        new(new ExpansionInfo("c64", "light-pen", "Light pen", ExpansionBus.JoystickPort, ExpansionScope.Copy,
                McpNote: "control port 1, no reset, excludes the mouse; drive it with set_light_pen"),
            s => s.LightPenAttached,
            (s, attached) => s.SetLightPenAttached(attached),
            s => s.MouseAttached ? "Emulator_ControlPortBusy" : null),
    ];

    /// <summary>One address at a time: attaching one moves the SID; detaching an address that is not fitted changes nothing.</summary>
    private static ExpansionDefinition<C64EmulatorSession> SecondSid(string id, ushort address, string nameKey) => new(
        new ExpansionInfo("c64", id, $"Second SID at ${address:X4}", ExpansionBus.Internal, ExpansionScope.Copy, ResetsMachine: true, NameKey: nameKey,
            McpNote: $"a second SID at ${address:X4}, moves it; rebuilds the machine"),
        s => s.SecondSidAddress == address,
        (s, attached) => attached ? s.SetSecondSid(address) : s.SecondSidAddress != address || s.SetSecondSid(null));

    /// <summary>One size at a time; the REU needs the expansion port, which a SwiftLink, RR-Net or game cartridge uses too.</summary>
    private static ExpansionDefinition<C64EmulatorSession> Reu(int sizeKb, string name) => new(
        new ExpansionInfo("c64", $"reu-{sizeKb}", name, ExpansionBus.Memory, ExpansionScope.Copy, ResetsMachine: true,
            McpNote: "REU, rebuilds the machine; refused with a SwiftLink, RR-Net or game cartridge"),
        s => s.ReuSizeKb == sizeKb,
        (s, attached) => attached ? s.SetReu(sizeKb) : s.ReuSizeKb != sizeKb || s.SetReu(null),
        s => s.ExpansionPortFree ? null : "Emulator_ExpansionPortBusy");
}
