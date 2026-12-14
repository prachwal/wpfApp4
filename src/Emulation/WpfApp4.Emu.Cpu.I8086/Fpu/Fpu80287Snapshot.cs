namespace WpfApp4.Emu.Cpu.I8086.Fpu;

/// <summary>Stan 80287: rdzeń 8087 oraz format środowiska wybrany przez FSETPM.</summary>
public sealed record Fpu80287Snapshot(Fpu8087Snapshot Core, bool ProtectedEnvironment);
