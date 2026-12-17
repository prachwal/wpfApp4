namespace WpfApp4.Emu.Machines.C128;

public sealed record C128Roms(byte[] Basic, byte[] System, byte[] Character, byte[] C64Basic, byte[] C64Kernal,
    byte[]? InternalFunction = null, byte[]? ExternalFunction = null)
{
    public void Validate()
    {
        if (Basic.Length != 0x8000 || System.Length != 0x4000 || Character.Length != 0x2000
            || C64Basic.Length != 0x2000 || C64Kernal.Length != 0x2000
            || InternalFunction is { Length: not 0x8000 } || ExternalFunction is { Length: not 0x8000 })
            throw new ArgumentException("Invalid C128 ROM size.");
    }
}
