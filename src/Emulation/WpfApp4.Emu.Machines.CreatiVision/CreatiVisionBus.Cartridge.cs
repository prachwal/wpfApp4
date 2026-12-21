namespace WpfApp4.Emu.Machines.CreatiVision;

public sealed partial class CreatiVisionBus
{
    private byte ReadCartridge(ushort address)
    {
        int size = _cartridge.Length;
        if (size == 0) return 0xff;
        int offset = address - 0x8000;
        if (address < 0x8000)
        {
            int mask = size switch { 0x2800 or 0x4800 => 0x7ff, 0x3000 => 0xfff, _ => -1 };
            if (mask >= 0) return _cartridge[(size == 0x4800 ? 0x4000 : 0x2000) + ((address - 0x4000) & mask)];
            if (size is 0x1000 or 0x1800 or 0x2000 or 0x4000) return 0xff;
        }
        else
        {
            if (size is 0x4000 or 0x4800) return _cartridge[offset ^ 0x2000];
            if (size is 0x2000 or 0x2800 or 0x3000) return _cartridge[offset & 0x1fff];
            if (size is 0x1000 or 0x1800)
            {
                offset &= 0x1fff;
                if (offset >= 0x1000) return _cartridge[offset & 0xfff];
                return size == 0x1800 ? _cartridge[0x1000 + (offset & 0x7ff)] : (byte)0xff;
            }
        }
        // Keep support for small diagnostic images and nonstandard linear cartridges.
        return _cartridge[(address - 0x4000) % size];
    }
}
