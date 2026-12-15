namespace WpfApp4.Emu.Devices.Pc;

/// <summary>Stan myszy absolutnej wraz z zatrzaśniętym odczytem i oczekującym IRQ.</summary>
public sealed record VirtualAbsoluteMouseState(int Version, ushort X, ushort Y, ushort LatchedX, ushort LatchedY,
    byte Buttons, byte LatchedButtons, bool Enabled, bool Dirty, bool PendingIrq, bool HasPendingHostState);
