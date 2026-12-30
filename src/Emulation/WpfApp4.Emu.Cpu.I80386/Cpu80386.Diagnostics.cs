namespace WpfApp4.Emu.Cpu.I80386;

public sealed partial class Cpu80386
{
#if DEBUG
    internal readonly int[] DebugDecodeFallbacks = new int[256];
    internal int DebugIneligibleFallbacks { get; private set; }
#endif
}
