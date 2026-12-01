namespace WpfApp4.Emu.Abstractions;

/// <summary>One page of a printout as the emulated printer drew it: an 8-bit palette PNG and its size in pixels at <see cref="Dpi"/>.</summary>
public sealed record PrintoutPage(int Width, int Height, int Dpi, byte[] Png);
