namespace WpfApp4.Emu.Devices.Nes;

/// <summary>Color Dreams (mapper 11), nesdev wiki "Color Dreams": one register with bus conflicts, PRG in bits 0-1, CHR in bits 4-7.</summary>
internal sealed class ColorDreamsMapper : BankedMapper
{
    internal ColorDreamsMapper(NesCartridge cartridge) : base(cartridge) => Sync();

    protected override void WriteRegister(ushort address, byte value)
    {
        R[0] = (byte)(value & Rom(address));
        Sync();
    }

    protected override void Sync()
    {
        SetPrg32(R[0] & 3);
        SetChr8(R[0] >> 4);
    }
}

/// <summary>
/// Mapper 34, nesdev wiki "INES Mapper 034": two unrelated boards. BNROM: a 32 KiB PRG register in $8000-$FFFF with bus conflicts.
/// NINA-001: registers on top of PRG-RAM at $7FFD (PRG), $7FFE and $7FFF (two 4 KiB CHR banks). NES 2.0 submapper 1 is NINA, 2 is
/// BNROM; without it more than 8 KiB of CHR-ROM means NINA.
/// </summary>
internal sealed class Mapper34 : BankedMapper
{
    private readonly bool _nina;

    internal Mapper34(NesCartridge cartridge) : base(cartridge)
    {
        _nina = cartridge.Submapper == 1 || (cartridge.Submapper != 2 && cartridge.ChrRom.Length > 8 * 1024);
        R[2] = 1;
        Sync();
    }

    public override void CpuWrite(ushort address, byte value)
    {
        if (_nina && address is >= 0x7FFD and <= 0x7FFF)
        {
            R[address - 0x7FFD] = (byte)(value & (address == 0x7FFD ? 1 : 0x0F));
            Sync();
        }

        base.CpuWrite(address, value);
    }

    protected override void WriteRegister(ushort address, byte value)
    {
        if (!_nina)
        {
            R[0] = (byte)(value & Rom(address));
            Sync();
        }
    }

    protected override void Sync()
    {
        SetPrg32(R[0]);
        if (_nina)
        {
            SetChr4(0, R[1]);
            SetChr4(1, R[2]);
        }
    }
}

/// <summary>
/// Action 53 (mapper 28), nesdev wiki "INES Mapper 028": $5000-$5FFF selects one of four registers (CHR, inner bank, mode, outer
/// bank), $8000-$FFFF writes it. Powers on with the last 32 KiB at $8000. 32 KiB CHR-RAM.
/// </summary>
internal sealed class Action53Mapper : BankedMapper
{
    // R0 register select, R1 CHR ($00), R2 inner ($01), R3 mode ($80), R4 outer ($81).
    internal Action53Mapper(NesCartridge cartridge) : base(cartridge, minChrRam: 32 * 1024)
    {
        R[4] = 0xFF;
        Sync();
    }

    protected override void WriteLow(ushort address, byte value)
    {
        if (address >= 0x5000)
        {
            R[0] = (byte)(value & 0x81);
        }
    }

    protected override void WriteRegister(ushort address, byte value)
    {
        int index = R[0] switch { 0x00 => 1, 0x01 => 2, 0x80 => 3, _ => 4 };
        R[index] = value;
        if (index < 3 && (R[3] & 2) == 0)
        {
            R[3] = (byte)((R[3] & ~1) | ((value >> 4) & 1));
        }

        Sync();
    }

    protected override void Sync()
    {
        SetPrg16(0, Bank(0));
        SetPrg16(1, Bank(1));
        SetChr8(R[1] & 3);
        Nametables.SetMirroring(SingleFirst(R[3]));
    }

    private int Bank(int a14)
    {
        int mask = (2 << ((R[3] >> 4) & 3)) - 1;
        int outer = R[4] << 1;
        return ((R[3] >> 2) & 3) switch
        {
            2 => a14 == 0 ? outer : (outer & ~mask) | (R[2] & mask),
            3 => a14 == 1 ? outer | 1 : (outer & ~mask) | (R[2] & mask),
            _ => (outer & ~mask) | (((R[2] << 1) | a14) & mask),
        };
    }
}
