namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// MMC2 (mapper 9) and MMC4 (mapper 10), nesdev wiki "MMC2" and "MMC4": each 4 KiB CHR half has two banks, chosen by a latch that
/// flips after the PPU fetches tile $FD or $FE of that half. MMC2 switches one 8 KiB PRG bank, MMC4 a 16 KiB one.
/// </summary>
internal sealed class Mmc2Mapper : BankedMapper
{
    // R0 PRG, R1/R2 CHR $0000 for latch FD/FE, R3/R4 CHR $1000 for FD/FE, R5 mirroring. W1, W2 latches: 0 = FD, 1 = FE.
    private readonly bool _mmc4;

    internal Mmc2Mapper(NesCartridge cartridge) : base(cartridge)
    {
        _mmc4 = cartridge.Mapper == 10;
        W[1] = 1;
        W[2] = 1;
        Sync();
    }

    protected override void WriteRegister(ushort address, byte value)
    {
        switch (address >> 12)
        {
            case 0xA:
                R[0] = (byte)(value & 0x0F);
                break;
            case 0xB:
            case 0xC:
            case 0xD:
            case 0xE:
                R[(address >> 12) - 0xA] = (byte)(value & 0x1F);
                break;
            case 0xF:
                R[5] = (byte)(value & 1);
                break;
            default:
                return;
        }

        Sync();
    }

    public override byte PpuRead(ushort address)
    {
        byte value = base.PpuRead(address);
        if (address < 0x2000 && (address & 0x0FC0) == 0x0FC0)
        {
            Latch(address); // the bank changes after the byte that triggers it was read
        }

        return value;
    }

    public override byte PpuPeek(ushort address) => base.PpuRead(address);

    private void Latch(ushort address)
    {
        int half = address >> 12;
        // MMC2 decodes only $0FD8 and $0FE8 in the left half; the other three latches respond to the whole 8-byte row.
        int row = half == 0 && !_mmc4 ? address & 0x0FFF : address & 0x0FF8;
        int state = row == 0x0FD8 ? 0 : row == 0x0FE8 ? 1 : -1;
        if (state >= 0 && W[1 + half] != state)
        {
            W[1 + half] = state;
            Sync();
        }
    }

    protected override void Sync()
    {
        if (_mmc4)
        {
            SetPrg16(0, R[0]);
            SetPrg16(1, -1);
        }
        else
        {
            SetPrg8(0, R[0]);
            SetPrg8(1, -3);
            SetPrg8(2, -2);
            SetPrg8(3, -1);
        }

        SetChr4(0, W[1] == 0 ? R[1] : R[2]);
        SetChr4(1, W[2] == 0 ? R[3] : R[4]);
        Nametables.SetMirroring(R[5] == 0 ? NesMirroring.Vertical : NesMirroring.Horizontal);
    }
}
