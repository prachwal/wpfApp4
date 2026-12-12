namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// MMC1 (mapper 1), nesdev wiki "MMC1": five serial writes to $8000-$FFFF load one of four registers chosen by the address of the
/// fifth; a write on the cycle after another write is ignored; bit 7 resets the shift register. CHR register bit 4 is PRG A18 on
/// 512 KiB boards (SUROM), bits 2-3 select the PRG-RAM bank on SOROM/SXROM.
/// </summary>
internal sealed class Mmc1Mapper : BankedMapper
{
    // R0 shift value, R1 control, R2 CHR 0, R3 CHR 1, R4 PRG. W1 shift count, W2 cycles since the last write (saturates at 2).
    internal Mmc1Mapper(NesCartridge cartridge) : base(cartridge)
    {
        R[1] = 0x0C;
        W[2] = 2;
        Sync();
    }

    public override bool NeedsCpuClock => true;

    public override void CpuClock()
    {
        if (W[2] < 2)
        {
            W[2]++;
        }
    }

    protected override void WriteRegister(ushort address, byte value)
    {
        bool consecutive = W[2] < 2;
        W[2] = 0;
        if (consecutive)
        {
            return;
        }

        if ((value & 0x80) != 0)
        {
            R[0] = 0;
            W[1] = 0;
            R[1] |= 0x0C;
            Sync();
            return;
        }

        R[0] |= (byte)((value & 1) << W[1]);
        if (++W[1] == 5)
        {
            R[1 + ((address >> 13) & 3)] = R[0];
            R[0] = 0;
            W[1] = 0;
            Sync();
        }
    }

    protected override void Sync()
    {
        Nametables.SetMirroring(SingleFirst(R[1]));
        if ((R[1] & 0x10) != 0)
        {
            SetChr4(0, R[2]);
            SetChr4(1, R[3]);
        }
        else
        {
            SetChr8(R[2] >> 1);
        }

        int outer = Prg.Length > 256 * 1024 ? R[2] & 0x10 : 0;
        int bank = R[4] & 0x0F;
        switch ((R[1] >> 2) & 3)
        {
            case 2:
                SetPrg16(0, outer);
                SetPrg16(1, outer | bank);
                break;
            case 3:
                SetPrg16(0, outer | bank);
                SetPrg16(1, outer | 0x0F);
                break;
            default:
                SetPrg16(0, outer | (bank & ~1));
                SetPrg16(1, outer | bank | 1);
                break;
        }

        RamEnabled = (R[4] & 0x10) == 0;
        RamBase = RamLength switch
        {
            >= 32 * 1024 => ((R[2] >> 2) & 3) * 0x2000,
            16 * 1024 => ((R[2] >> 3) & 1) * 0x2000,
            _ => 0,
        };
    }
}
