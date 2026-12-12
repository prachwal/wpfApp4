namespace WpfApp4.Emu.Devices.Nes;

public enum NesMirroring
{
    Horizontal,
    Vertical,
    FourScreen,
    SingleScreenLow,
    SingleScreenHigh
}

/// <summary>
/// Cartridge image parsed from an iNES 1.0 or NES 2.0 file.
/// Header layout: nesdev wiki "INES" and "NES 2.0".
/// </summary>
public sealed record NesCartridge(
    int Mapper,
    int Submapper,
    byte[] PrgRom,
    byte[] ChrRom,
    int PrgRamSize,
    int PrgNvramSize,
    int ChrRamSize,
    int ChrNvramSize,
    NesMirroring Mirroring,
    bool HasBattery,
    bool IsNes20,
    int ConsoleType,
    int TimingMode)
{
    /// <summary>
    /// Size of the array behind the $6000-$7FFF window: the NES 2.0 battery-backed NVRAM when the header has any, otherwise the
    /// volatile PRG-RAM. On these simple boards the NVRAM wins, so the volatile RAM is not reachable and is not allocated.
    /// </summary>
    public int MapperRamSize => PrgNvramSize > 0 ? PrgNvramSize : PrgRamSize;

    /// <summary>
    /// Battery-backed PRG-RAM (nesdev "INES", "NES 2.0"): iNES 1.0 has it when flags6 bit 1 is set (the whole PRG-RAM);
    /// NES 2.0 has it only when the NVRAM size is above zero, so a battery bit with no NVRAM gives none.
    /// </summary>
    public bool HasBatteryRam => IsNes20 ? PrgNvramSize > 0 : HasBattery;

    private const int HeaderSize = 16;
    private const int TrainerSize = 512;
    private const int PrgUnit = 16 * 1024;
    private const int ChrUnit = 8 * 1024;

    public static NesCartridge Parse(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderSize || !file[..4].SequenceEqual("NES\u001A"u8))
        {
            throw new InvalidDataException("Not an iNES file: bad header magic.");
        }

        byte flags6 = file[6];
        byte flags7 = file[7];
        // Bits 2-3 of byte 7 equal to 2 mark NES 2.0. Older dumps often carry junk in bytes 7-15,
        // so iNES 1.0 reads only bytes 4-9 (DiskDude).
        bool isNes20 = (flags7 & 0x0C) == 0x08;
        // iNES 1.0 with text or other junk in bytes 12-15 (DiskDude) has garbage in the high nibble of flags7: ignore it.
        bool junkTail = !isNes20 && (file[12] | file[13] | file[14] | file[15]) != 0;

        int mapper = (flags6 >> 4) | (junkTail ? 0 : flags7 & 0xF0);
        int submapper = 0;
        int prgSize, chrSize, prgRam, prgNvram = 0, chrRam, chrNvram = 0, consoleType = 0, timingMode = 0;

        if (isNes20)
        {
            mapper |= (file[8] & 0x0F) << 8;
            submapper = file[8] >> 4;
            prgSize = RomSize(file[4], file[9] & 0x0F, PrgUnit);
            chrSize = RomSize(file[5], file[9] >> 4, ChrUnit);
            prgRam = ShiftSize(file[10] & 0x0F);
            prgNvram = ShiftSize(file[10] >> 4);
            chrRam = ShiftSize(file[11] & 0x0F);
            chrNvram = ShiftSize(file[11] >> 4);
            timingMode = file[12] & 0x03;
            consoleType = file[13] & 0x0F;
        }
        else
        {
            prgSize = file[4] * PrgUnit;
            chrSize = file[5] * ChrUnit;
            // Byte 8 = 0 means 8 KiB of PRG-RAM for compatibility (nesdev "INES").
            prgRam = file[8] == 0 ? 8 * 1024 : file[8] * 8 * 1024;
            chrRam = chrSize == 0 ? 8 * 1024 : 0;
        }

        if (prgSize == 0)
        {
            throw new InvalidDataException("iNES file has no PRG-ROM.");
        }

        int trainerSize = (flags6 & 0x04) != 0 ? TrainerSize : 0;
        long prgOffset = HeaderSize + trainerSize;
        long chrOffset = prgOffset + prgSize;
        if (file.Length < chrOffset + chrSize)
        {
            throw new InvalidDataException("iNES file is truncated.");
        }

        var prg = file.Slice((int)prgOffset, prgSize).ToArray();
        var chr = file.Slice((int)chrOffset, chrSize).ToArray();

        var mirroring = (flags6 & 0x08) != 0 ? NesMirroring.FourScreen
            : (flags6 & 0x01) != 0 ? NesMirroring.Vertical
            : NesMirroring.Horizontal;

        return new NesCartridge(
            mapper,
            submapper,
            prg,
            chr,
            prgRam,
            prgNvram,
            chrRam,
            chrNvram,
            mirroring,
            (flags6 & 0x02) != 0,
            isNes20,
            consoleType,
            timingMode);
    }

    // NES 2.0 size: a 12-bit count of units, or exponent notation when the MSB nibble is 0xF.
    private static int RomSize(byte lsb, int msbNibble, int unit)
    {
        if (msbNibble != 0x0F)
        {
            return ((msbNibble << 8) | lsb) * unit;
        }

        int exponent = lsb >> 2;
        int multiplier = (lsb & 0x03) * 2 + 1;
        // Exponent 31 and up cannot fit an int size; checked before the shift.
        if (exponent > 30)
        {
            throw new InvalidDataException("NES 2.0 ROM size is too large.");
        }

        long size = (1L << exponent) * multiplier;
        if (size > int.MaxValue)
        {
            throw new InvalidDataException("NES 2.0 ROM size is too large.");
        }

        return (int)size;
    }

    // NES 2.0 RAM size: 0 = none, otherwise 64 << n bytes.
    private static int ShiftSize(int n) => n == 0 ? 0 : 64 << n;
}
