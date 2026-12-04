using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Mapping;

/// <summary>
/// Board switch summary derived from a configuration. XT: SW1 from the same <see cref="PcSwitches.Sw1"/> the machine uses.
/// AT: the settings BIOS would find in CMOS. PS/2 and 386 boards return an empty list until T15/T16 (MCGA, planar, 80386).
/// Labels are Polish literals as in the source; moving them to resx is part of stage D (designer).
/// </summary>
public sealed class BoardSwitches(IBoardCatalog boards) : IBoardSwitches
{
    private static readonly string[] SupportedBoards = [PcBoards.Ibm5150Key, PcBoards.Ibm5160Key, PcBoards.Ibm5170Key];

    public IReadOnlyList<SwitchSummaryItem> Describe(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var board = boards.Find(configuration.BoardKey);
        if (board is null || !SupportedBoards.Contains(board.Key, StringComparer.OrdinalIgnoreCase)) return [];
        var cpu = PcHardwareMapper.Processor(configuration, board);
        var coprocessor = new SwitchSummaryItem($"Koprocesor {CoprocessorNaming.For(cpu)}", configuration.Has(PcTileIds.Coprocessor) ? "tak" : "nie");

        if (cpu == "80286")
        {
            var hardware = PcHardwareMapper.ToAt(configuration, board, hardDiskImage: PcHardwareMapper.HardDiskImage(configuration) is not null);
            return
            [
                new("Stacja A:", configuration.Has(CardIds.FdcAt) || configuration.Has(CardIds.FdcHdcAt) ? "wg karty" : "brak"),
                new("Stacja B:", hardware.DriveB ? "wg karty" : "brak"),
                new("Dysk C:", hardware.HardDiskInstalled ? "podpięty" : "brak"),
                new("Wideo", hardware.VgaAdapter ? "VGA (karta)" : hardware.EgaAdapter ? "EGA (karta)" : "wbudowane"),
                coprocessor,
                new("Pamięć RAM", PcMemoryLayout.Label(hardware.RamBytes / 1024)),
            ];
        }

        var xt = PcHardwareMapper.ToXt(configuration, board);
        var sw1 = PcSwitches.Sw1(xt, xt.EgaAdapter);
        return
        [
            new("Stacje dyskietek", (sw1 & 0x40) != 0 ? "2 (A:, B:)" : "1 (A:)"),
            new("Typ monitora", Monitor(sw1)),
            coprocessor,
            new("Pamięć RAM", $"{xt.RamKb} KB"),
            new("SW1", $"0x{sw1:X2}"),
        ];
    }

    /// <summary>SW1 bits 4-5: 00 = EGA/VGA (own ROM), 01 = CGA 40x25, 10 = CGA 80x25, 11 = MDA/Hercules.</summary>
    private static string Monitor(byte sw1) => ((sw1 >> 4) & 3) switch
    {
        0 => "EGA / VGA (karta EGA)",
        1 => "CGA 40x25",
        2 => "CGA 80x25",
        _ => "MDA / Hercules",
    };
}
