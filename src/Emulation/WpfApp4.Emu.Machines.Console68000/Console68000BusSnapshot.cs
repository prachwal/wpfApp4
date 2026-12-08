namespace WpfApp4.Emu.Machines.Console68000;

public sealed record Console68000BusSnapshot(byte[] PendingInput, byte Control);
