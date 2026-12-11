namespace WpfApp4.Emu.Cpu.Framework;

/// <summary>Stały kształt procesora: nazwa (używana w migawkach) i liczba opkodów w tabeli głównej (do 256).</summary>
public abstract record CpuConfig(string Name, int OpcodeCount);
