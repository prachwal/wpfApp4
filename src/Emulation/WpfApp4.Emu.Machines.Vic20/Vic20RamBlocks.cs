namespace WpfApp4.Emu.Machines.Vic20;

[Flags]
public enum Vic20RamBlocks
{
    None = 0,
    At0400 = 1,
    At2000 = 2,
    At4000 = 4,
    AtA000 = 8
}
