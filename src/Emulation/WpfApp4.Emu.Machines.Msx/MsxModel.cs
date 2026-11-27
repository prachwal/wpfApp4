namespace WpfApp4.Emu.Machines.Msx;

/// <summary>Stałe maszyny MSX1 (NTSC): zegar Z80 i takt ramki VDP.</summary>
public static class MsxModel
{
    public const string Key = "msx1";
    public const string DisplayName = "MSX1";
    public const long ClockHz = 3_579_545;
    public const int CyclesPerLine = 228, LinesPerFrame = 262, CyclesPerFrame = CyclesPerLine * LinesPerFrame; // 59 736 T
}
