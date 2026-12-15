namespace WpfApp4.Emu.Cpu.Cdp1802.Handlers;

/// <summary>Shared register-byte helpers for GLO/GHI/PLO/PHI handlers.</summary>
internal static class RegisterAccessHandlers
{
    public static byte Low(ushort value) => (byte)(value & 0x00FF);

    public static byte High(ushort value) => (byte)(value >> 8);

    public static void ValidateRegister(byte register)
    {
        if (register > 0x0F)
        {
            throw new ArgumentOutOfRangeException(nameof(register), "Register number must be between 0 and 15.");
        }
    }
}
