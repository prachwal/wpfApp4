using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pc.Configuration;

/// <summary>
/// Katalogi konfiguracji czterech rodzin PC (podział D4 w card-resource-layer-design.md). Każdy katalog ma cały katalog kart
/// (<see cref="PcCards.All"/>) i urządzeń, a płyty tylko swojej rodziny. Presety dochodzą w K3.
/// </summary>
public static class PcCatalogs
{
    public const string XtMachineId = "pcxt";
    public const string AtMachineId = "pcat";
    public const string Ps2MachineId = "pcps2";
    public const string Pc386MachineId = "pc386";

    /// <summary>IBM PC/XT 5150 i 5160.</summary>
    public static ConfigurationCatalog Xt { get; } = Family(XtMachineId, [PcBoards.Ibm5150, PcBoards.Ibm5160]);

    /// <summary>IBM PC/AT 5170.</summary>
    public static ConfigurationCatalog At { get; } = Family(AtMachineId, [PcBoards.Ibm5170]);

    /// <summary>IBM PS/2 modele 25, 30, 30 286, 50 i 60.</summary>
    public static ConfigurationCatalog Ps2 { get; } =
        Family(Ps2MachineId, [PcBoards.Ps2Model25, PcBoards.Ps2Model30, PcBoards.Ps2Model30286, PcBoards.Ps2Model50, PcBoards.Ps2Model60]);

    /// <summary>Generic PC 386.</summary>
    public static ConfigurationCatalog Pc386 { get; } = Family(Pc386MachineId, [PcBoards.Generic386, PcBoards.Generic486]);

    private static ConfigurationCatalog Family(string machineId, IReadOnlyList<BoardSpec> boards) =>
        new(machineId, boards, PcCards.All, PcAttachments.All, PcPresets.For(boards));

    public static IReadOnlyList<ConfigurationCatalog> All { get; } = [Xt, At, Ps2, Pc386];
}
