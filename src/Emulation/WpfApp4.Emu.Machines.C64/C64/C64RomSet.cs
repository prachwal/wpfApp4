namespace WpfApp4.Emu.Machines.C64;

public sealed record C64RomSet(byte[] Basic, byte[] Kernal, byte[] Chargen)
{
    public const int BasicSize = 0x2000;
    public const int KernalSize = 0x2000;
    public const int ChargenSize = 0x1000;

    public void Validate()
    {
        if (Basic.Length != BasicSize) throw new ArgumentException("C64 BASIC ROM musi mieć 8 KiB.", nameof(Basic));
        if (Kernal.Length != KernalSize) throw new ArgumentException("C64 KERNAL ROM musi mieć 8 KiB.", nameof(Kernal));
        if (Chargen.Length != ChargenSize) throw new ArgumentException("C64 character ROM musi mieć 4 KiB.", nameof(Chargen));
    }
}
