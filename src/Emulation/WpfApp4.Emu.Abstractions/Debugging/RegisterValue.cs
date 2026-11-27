namespace WpfApp4.Emu.Abstractions.Debugging;

public readonly record struct RegisterValue(string Name, long Value, int Bits);
