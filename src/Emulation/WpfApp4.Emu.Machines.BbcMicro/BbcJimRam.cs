namespace WpfApp4.Emu.Machines.BbcMicro;

public sealed record BbcJimRamState(byte[] Ram, uint Page);

// b-em mem.c: JIM data at FD00–FDFF, page address bytes at FCFF–FCFD.
public sealed class BbcJimRam
{
    public const int Size = 16 * 1024 * 1024;
    private readonly byte[] _ram = new byte[Size];
    private uint _page;

    public byte Read(ushort address)
    {
        if (address == 0xfccb) return 1;
        if (address < 0xfd00) return 0xff;
        uint index = _page | (uint)(address & 0xff);
        return index < Size ? _ram[index] : (byte)0xfd;
    }

    public void Write(ushort address, byte value)
    {
        if (address >= 0xfd00)
        {
            uint index = _page | (uint)(address & 0xff);
            if (index < Size) _ram[index] = value;
        }
        else if (address == 0xfcff) _page = (_page & 0xffff0000) | ((uint)value << 8);
        else if (address == 0xfcfe) _page = (_page & 0xff00ff00) | ((uint)value << 16);
        else if (address == 0xfcfd) _page = (_page & 0x00ffff00) | ((uint)value << 24);
    }

    public BbcJimRamState Capture() => new((byte[])_ram.Clone(), _page);

    public void Restore(BbcJimRamState state)
    {
        if (state.Ram.Length != Size || (state.Page & 0xff) != 0)
            throw new InvalidDataException("Invalid JIM RAM state.");
        state.Ram.CopyTo(_ram, 0);
        _page = state.Page;
    }
}
