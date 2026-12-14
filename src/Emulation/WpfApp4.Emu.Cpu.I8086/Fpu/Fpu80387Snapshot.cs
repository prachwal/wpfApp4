namespace WpfApp4.Emu.Cpu.I8086.Fpu;

/// <summary>Stan 80387 obejmujący rdzeń i czas wykonania instrukcji 387.</summary>
public sealed record Fpu80387Snapshot(Fpu8087Snapshot Core, int BusyCycles, bool SkipNextElapse);
