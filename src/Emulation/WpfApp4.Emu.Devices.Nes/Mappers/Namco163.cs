namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// Namco 129/163 (mapper 19), nesdev wiki "INES Mapper 019" and "Namco 163 audio": 1 KiB CHR and nametable banks that can point at
/// CHR-ROM or the console's nametable RAM, a 15-bit CPU-cycle up counter, and 128 bytes of chip RAM holding up to eight wavetable
/// channels. The chip RAM is kept behind PRG-RAM, so a battery save covers both.
/// </summary>
internal sealed class Namco163Mapper : BankedMapper
{
    private const int ChipRam = 128;
    private const int Ciram = 1 << 30; // flag in _source: the value is a nametable RAM page, not a CHR offset

    // R0-R7 CHR, R8-R11 nametables, R12 $E000, R13 $E800, R14 $F000, R15 $F800.
    // W1 IRQ counter (bit 15 = enable), W2 chip RAM address, W3 audio channel, W4 audio cycle.
    private readonly int[] _source = new int[12];
    private readonly int[] _output = new int[8];

    internal Namco163Mapper(NesCartridge cartridge) : base(cartridge, chipRam: ChipRam)
    {
        Sync();
    }

    public override bool NeedsCpuClock => true;

    private int Chip => RamLength;

    public override bool CpuRead(ushort address, out byte value)
    {
        bool hit = CpuPeek(address, out value);
        if ((address & 0xF800) == 0x4800)
        {
            AdvanceChipAddress();
        }

        return hit;
    }

    public override bool CpuPeek(ushort address, out byte value)
    {
        switch (address & 0xF800)
        {
            case 0x4800:
                value = PrgRam[Chip + W[2]];
                return true;
            case 0x5000:
                value = (byte)W[1];
                return true;
            case 0x5800:
                value = (byte)(W[1] >> 8);
                return true;
            default:
                return base.CpuRead(address, out value);
        }
    }

    protected override void WriteLow(ushort address, byte value)
    {
        switch (address & 0xF800)
        {
            case 0x4800:
                PrgRam[Chip + W[2]] = value;
                MarkBatteryDirty();
                AdvanceChipAddress();
                break;
            case 0x5000:
                W[1] = (W[1] & 0xFF00) | value;
                W[0] = 0;
                break;
            case 0x5800:
                W[1] = (W[1] & 0x00FF) | (value << 8);
                W[0] = 0;
                break;
        }
    }

    private void AdvanceChipAddress()
    {
        if ((R[15] & 0x80) != 0)
        {
            W[2] = (W[2] + 1) & (ChipRam - 1);
        }
    }

    protected override void WriteRegister(ushort address, byte value)
    {
        int index = (address - 0x8000) >> 11; // one register per 2 KiB
        if (index == 15)
        {
            W[2] = value & (ChipRam - 1);
        }

        R[index] = value;
        Sync();
    }

    // Writable only with $4x in $F800, and then per 2 KiB quarter.
    protected override bool CanWriteRam(ushort address) =>
        (R[15] & 0xF0) == 0x40 && (R[15] & (1 << ((address - 0x6000) >> 11))) == 0;

    protected override void Sync()
    {
        SetPrg8(0, R[12] & 0x3F);
        SetPrg8(1, R[13] & 0x3F);
        SetPrg8(2, R[14] & 0x3F);
        SetPrg8(3, -1);
        for (int i = 0; i < 12; i++)
        {
            bool ciramAllowed = i >= 8 || (R[13] & (i < 4 ? 0x40 : 0x80)) == 0;
            _source[i] = R[i] >= 0xE0 && ciramAllowed ? Ciram | (R[i] & 1) : (R[i] * 0x400) % Chr.Length;
        }
    }

    // Pattern tables use sources 0-7, the nametables at $2000-$3EFF use 8-11.
    private int Source(ushort address) => _source[address < 0x2000 ? address >> 10 : 8 + ((address >> 10) & 3)];

    public override byte PpuRead(ushort address)
    {
        int source = Source(address);
        return (source & Ciram) != 0 ? Nametables.ReadPage(source & 1, address) : Chr[source | (address & 0x3FF)];
    }

    public override void PpuWrite(ushort address, byte value)
    {
        int source = Source(address);
        if ((source & Ciram) != 0)
        {
            Nametables.WritePage(source & 1, address, value);
        }
        else if (ChrIsRam)
        {
            Chr[source | (address & 0x3FF)] = value;
        }
    }

    public override void CpuClock()
    {
        if ((W[1] & 0x8000) != 0 && (W[1] & 0x7FFF) != 0x7FFF)
        {
            W[1]++;
            if ((W[1] & 0x7FFF) == 0x7FFF)
            {
                W[0] = 1;
            }
        }

        if (++W[4] == 15) // one channel is updated every 15 CPU cycles
        {
            W[4] = 0;
            UpdateChannel(W[3]);
            W[3] = W[3] + 1 >= Channels ? 0 : W[3] + 1;
        }
    }

    private int Channels => ((PrgRam[Chip + 0x7F] >> 4) & 7) + 1;

    private void UpdateChannel(int channel)
    {
        Span<byte> ram = PrgRam.AsSpan(Chip, ChipRam);
        Span<byte> regs = ram.Slice(0x78 - (channel * 8), 8);
        int frequency = regs[0] | (regs[2] << 8) | ((regs[4] & 3) << 16);
        int length = (256 - (regs[4] & 0xFC)) << 16;
        int phase = ((regs[1] | (regs[3] << 8) | (regs[5] << 16)) + frequency) % length;
        regs[1] = (byte)phase;
        regs[3] = (byte)(phase >> 8);
        regs[5] = (byte)(phase >> 16);
        int sample = (regs[6] + (phase >> 16)) & 0xFF;
        int nibble = (ram[sample >> 1] >> ((sample & 1) * 4)) & 0x0F;
        _output[channel] = (nibble - 8) * (regs[7] & 0x0F);
    }

    // ponytail: the chip switches between channels; the average of the active ones stands in for that, with a fixed gain.
    public override float ExpansionAudio()
    {
        if ((R[12] & 0x40) != 0)
        {
            return 0f;
        }

        int channels = Channels;
        int sum = 0;
        for (int i = 0; i < channels; i++)
        {
            sum += _output[i];
        }

        return sum * 0.002f / channels;
    }
}
