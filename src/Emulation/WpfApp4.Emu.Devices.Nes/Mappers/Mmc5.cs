namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// MMC5 (mapper 5), nesdev wiki "MMC5" and "MMC5 audio": four PRG modes with ROM or RAM in each window, four CHR modes with a
/// second bank set for the background when sprites are 8x16, ExRAM (nametable, extended attributes, plain RAM), fill-mode and split
/// screen, a scanline IRQ, a multiplier and two pulse channels plus raw PCM.
/// The chip watches the PPU bus to find scanlines; here the PPU reports each line, and the fetches of a line are counted.
/// </summary>
// perf-reviewed 2026-12-12: PpuRead is a few integer tests per fetch; only MMC5 cartridges pay for them.
internal sealed class Mmc5Mapper : BankedMapper
{
    // Registers.
    private const int PrgMode = 0, ChrMode = 1, Protect1 = 2, Protect2 = 3, ExMode = 4, TableMap = 5, FillTile = 6, FillColor = 7;
    private const int RamBank = 8, PrgBank = 9 /* 9-12 */, ChrHigh = 13, SplitMode = 14, SplitScroll = 15, SplitBank = 16;
    private const int IrqLineNumber = 17, IrqControl = 18, Factor1 = 19, Factor2 = 20, Control = 21, Mask = 22;
    private const int Pulse = 23 /* 23-30: two pulses of four registers */, PcmValue = 31, ChannelEnable = 32;

    // Counters (W[0] is the pending scanline IRQ).
    private const int InFrame = 1, Fetching = 2, Line = 3, Fetch = 4, ExByte = 5, SplitActive = 6, SplitY = 7, Column = 8, LastSet = 9;
    private const int ChrA = 10 /* 10-17 */, ChrB = 18 /* 18-21 */, Timer = 22 /* 22-23 */, Step = 24, Length = 26, Decay = 28;
    private const int Divider = 30, Start = 32, Frame = 34, HalfCycle = 35;

    private readonly byte[] _exRam = new byte[1024];
    private readonly int[] _ramWindow = [-1, -1, -1, -1]; // PRG-RAM offset of a $8000-$FFFF window, or -1 for ROM

    internal Mmc5Mapper(NesCartridge cartridge) : base(cartridge)
    {
        Extra = _exRam;
        R[PrgMode] = 3;
        R[PrgBank + 3] = 0xFF;
        R[Factor1] = 0xFF;
        R[Factor2] = 0xFF;
        Sync();
    }

    public override bool NeedsCpuClock => true;

    public override bool NeedsPpuRegisters => true;

    public override bool NeedsScanline => true;

    public override bool IrqLine => W[0] != 0 && (R[IrqControl] & 0x80) != 0;

    public override void PpuRegisterWrite(int index, byte value)
    {
        if (index == 0)
        {
            R[Control] = value;
        }
        else if (index == 1)
        {
            R[Mask] = value;
            if ((value & 0x18) == 0)
            {
                W[InFrame] = 0;
                W[Fetching] = 0;
            }
        }
    }

    public override void PpuScanline(int line, bool rendering)
    {
        bool inFrame = rendering && line < 240;
        if (inFrame)
        {
            if (line == 0 || W[InFrame] == 0)
            {
                W[0] = 0;
            }

            if (line == R[IrqLineNumber] && line != 0)
            {
                W[0] = 1;
            }
        }

        W[InFrame] = inFrame ? 1 : 0;
        W[Fetching] = rendering ? 1 : 0;
        W[Line] = line;
        W[Fetch] = 0;
        W[SplitActive] = 0;
    }

    // ---- CPU side ----

    public override bool CpuRead(ushort address, out byte value)
    {
        bool hit = CpuPeek(address, out value);
        if (address == 0x5204)
        {
            W[0] = 0;
        }

        return hit;
    }

    public override bool CpuPeek(ushort address, out byte value)
    {
        if (address >= 0x8000)
        {
            int offset = _ramWindow[(address >> 13) & 3];
            if (offset >= 0 && RamLength > 0)
            {
                value = PrgRam[(offset + (address & 0x1FFF)) % RamLength];
                return true;
            }

            return base.CpuRead(address, out value);
        }

        if (address >= 0x6000)
        {
            return base.CpuRead(address, out value);
        }

        if (address >= 0x5C00)
        {
            value = _exRam[address - 0x5C00];
            return R[ExMode] >= 2;
        }

        int product = R[Factor1] * R[Factor2];
        switch (address)
        {
            case 0x5015:
                value = (byte)((W[Length] > 0 ? 1 : 0) | (W[Length + 1] > 0 ? 2 : 0));
                return true;
            case 0x5204:
                value = (byte)((W[0] != 0 ? 0x80 : 0) | (W[InFrame] != 0 ? 0x40 : 0));
                return true;
            case 0x5205:
                value = (byte)product;
                return true;
            case 0x5206:
                value = (byte)(product >> 8);
                return true;
            default:
                value = 0;
                return false;
        }
    }

    public override void CpuWrite(ushort address, byte value)
    {
        if (address >= 0x8000)
        {
            int offset = _ramWindow[(address >> 13) & 3];
            if (offset >= 0 && RamLength > 0 && RamWritable)
            {
                PrgRam[(offset + (address & 0x1FFF)) % RamLength] = value;
                MarkBatteryDirty();
            }

            return;
        }

        base.CpuWrite(address, value);
    }

    protected override void WriteRegister(ushort address, byte value)
    {
    }

    protected override void WriteLow(ushort address, byte value)
    {
        if (address >= 0x5C00)
        {
            // Modes 0 and 1 take a write only while the PPU renders (otherwise 0); mode 3 is read-only.
            if (R[ExMode] != 3)
            {
                _exRam[address - 0x5C00] = R[ExMode] == 2 || W[InFrame] != 0 ? value : (byte)0;
            }

            return;
        }

        if (address is >= 0x5120 and <= 0x512B)
        {
            int index = address - 0x5120;
            W[index < 8 ? ChrA + index : ChrB + index - 8] = value | (R[ChrHigh] << 8);
            W[LastSet] = index < 8 ? 0 : 1;
            return;
        }

        int register = address switch
        {
            0x5000 => Pulse,
            0x5002 => Pulse + 2,
            0x5003 => Pulse + 3,
            0x5004 => Pulse + 4,
            0x5006 => Pulse + 6,
            0x5007 => Pulse + 7,
            0x5011 => PcmValue,
            0x5015 => ChannelEnable,
            0x5100 => PrgMode,
            0x5101 => ChrMode,
            0x5102 => Protect1,
            0x5103 => Protect2,
            0x5104 => ExMode,
            0x5105 => TableMap,
            0x5106 => FillTile,
            0x5107 => FillColor,
            >= 0x5113 and <= 0x5117 => RamBank + address - 0x5113,
            0x5130 => ChrHigh,
            0x5200 => SplitMode,
            0x5201 => SplitScroll,
            0x5202 => SplitBank,
            0x5203 => IrqLineNumber,
            0x5204 => IrqControl,
            0x5205 => Factor1,
            0x5206 => Factor2,
            _ => -1,
        };

        if (register < 0)
        {
            return;
        }

        R[register] = register is PrgMode or ChrMode or ExMode ? (byte)(value & 3) : value;
        if (address is 0x5003 or 0x5007)
        {
            int channel = (address - 0x5000) >> 2;
            if ((R[ChannelEnable] & (1 << channel)) != 0)
            {
                W[Length + channel] = ApuTables.LengthTable[value >> 3];
            }

            W[Step + channel] = 0;
            W[Start + channel] = 1;
        }
        else if (register == ChannelEnable)
        {
            for (int channel = 0; channel < 2; channel++)
            {
                if ((value & (1 << channel)) == 0)
                {
                    W[Length + channel] = 0;
                }
            }
        }

        Sync();
    }

    protected override void Sync()
    {
        RamWritable = (R[Protect1] & 3) == 2 && (R[Protect2] & 3) == 1;
        RamBase = (R[RamBank] & 0x0F) * 0x2000;
        switch (R[PrgMode])
        {
            case 0:
                Window(0, R[PrgBank + 3] | 0x80, 4);
                break;
            case 1:
                Window(0, R[PrgBank + 1], 2);
                Window(2, R[PrgBank + 3] | 0x80, 2);
                break;
            case 2:
                Window(0, R[PrgBank + 1], 2);
                Window(2, R[PrgBank + 2], 1);
                Window(3, R[PrgBank + 3] | 0x80, 1);
                break;
            default:
                Window(0, R[PrgBank], 1);
                Window(1, R[PrgBank + 1], 1);
                Window(2, R[PrgBank + 2], 1);
                Window(3, R[PrgBank + 3] | 0x80, 1);
                break;
        }
    }

    // A window of 'size' 8 KiB slots: bit 7 of the bank register selects ROM, otherwise PRG-RAM.
    private void Window(int slot, int bank, int size)
    {
        int first = (bank & 0x7F) & ~(size - 1);
        for (int i = 0; i < size; i++)
        {
            if ((bank & 0x80) != 0)
            {
                _ramWindow[slot + i] = -1;
                SetPrg8(slot + i, first + i);
            }
            else
            {
                _ramWindow[slot + i] = ((first + i) & 0x0F) * 0x2000;
            }
        }
    }

    // ---- PPU side ----

    public override byte PpuRead(ushort address)
    {
        if (address < 0x2000)
        {
            if (W[SplitActive] != 0)
            {
                return Chr[((R[SplitBank] * 0x1000) | (address & 0x0FF8) | (W[SplitY] & 7)) % Chr.Length];
            }

            if (R[ExMode] == 1 && W[Fetching] != 0)
            {
                int bank = (W[ExByte] & 0x3F) | ((R[ChrHigh] & 3) << 6);
                return Chr[((bank * 0x1000) | (address & 0x0FFF)) % Chr.Length];
            }

            return Chr[ChrOffset(BackgroundSet, address)];
        }

        if (W[Fetching] == 0)
        {
            return Table(address);
        }

        int offset = address & 0x3FF;
        return offset < 0x3C0 ? TileFetch(address, offset) : AttributeFetch(address);
    }

    private byte TileFetch(ushort address, int offset)
    {
        int fetch = W[Fetch]++;
        if (fetch >= 34)
        {
            return Table(address); // the two unused fetches at the end of the line
        }

        // Fetches 0-31 are columns 2-33 of this line, 32 and 33 are columns 0 and 1 of the next one.
        int column = (fetch < 32 ? fetch + 2 : fetch - 32) & 31;
        int threshold = R[SplitMode] & 0x1F;
        bool right = (R[SplitMode] & 0x40) != 0;
        bool split = (R[SplitMode] & 0x80) != 0 && R[ExMode] < 2 && (right ? column >= threshold : column < threshold);
        W[SplitActive] = split ? 1 : 0;
        W[Column] = column;
        W[ExByte] = _exRam[offset];
        if (!split)
        {
            return Table(address);
        }

        int line = fetch < 32 ? W[Line] : W[Line] >= 240 ? 0 : W[Line] + 1;
        W[SplitY] = (R[SplitScroll] + line) % 240;
        return _exRam[((W[SplitY] >> 3) * 32) + column];
    }

    private byte AttributeFetch(ushort address)
    {
        if (W[SplitActive] != 0)
        {
            int y = W[SplitY];
            int column = W[Column];
            byte attribute = _exRam[0x3C0 + ((y >> 5) * 8) + (column >> 2)];
            return (byte)(((attribute >> (((y >> 2) & 4) | (column & 2))) & 3) * 0x55);
        }

        return R[ExMode] == 1 ? (byte)((W[ExByte] >> 6) * 0x55) : Table(address);
    }

    public override byte PpuReadSprite(ushort address) => Chr[ChrOffset(false, address)];

    public override byte PpuPeek(ushort address) => address < 0x2000 ? Chr[ChrOffset(BackgroundSet, address)] : Table(address);

    public override void PpuWrite(ushort address, byte value)
    {
        if (address < 0x2000)
        {
            if (ChrIsRam)
            {
                Chr[ChrOffset(BackgroundSet, address)] = value;
            }

            return;
        }

        switch ((R[TableMap] >> (((address >> 10) & 3) * 2)) & 3)
        {
            case 0:
                Nametables.WritePage(0, address, value);
                break;
            case 1:
                Nametables.WritePage(1, address, value);
                break;
            case 2 when R[ExMode] < 2:
                _exRam[address & 0x3FF] = value;
                break;
        }
    }

    private byte Table(ushort address)
    {
        switch ((R[TableMap] >> (((address >> 10) & 3) * 2)) & 3)
        {
            case 0:
                return Nametables.ReadPage(0, address);
            case 1:
                return Nametables.ReadPage(1, address);
            case 2:
                return R[ExMode] < 2 ? _exRam[address & 0x3FF] : (byte)0;
            default:
                return (address & 0x3FF) < 0x3C0 ? R[FillTile] : (byte)((R[FillColor] & 3) * 0x55);
        }
    }

    // With 8x16 sprites the background uses set B while rendering, and whichever set was written last outside rendering.
    private bool BackgroundSet => (R[Control] & 0x20) != 0 && (W[Fetching] != 0 || W[LastSet] != 0);

    private int ChrOffset(bool setB, int address)
    {
        int mode = R[ChrMode];
        int size = 0x2000 >> mode;
        int bank;
        if (!setB)
        {
            bank = W[ChrA + (((address / size) + 1) * (8 >> mode)) - 1];
        }
        else if (mode == 0)
        {
            bank = W[ChrB + 3];
        }
        else
        {
            bank = W[ChrB + ((((address & 0x0FFF) / size) + 1) * (8 >> mode)) - 1];
        }

        return ((bank * size) + (address & (size - 1))) % Chr.Length;
    }

    // ---- sound ----

    public override void CpuClock()
    {
        W[HalfCycle] ^= 1;
        if (W[HalfCycle] == 0)
        {
            for (int channel = 0; channel < 2; channel++)
            {
                if (W[Timer + channel] == 0)
                {
                    W[Timer + channel] = R[Pulse + (channel * 4) + 2] | ((R[Pulse + (channel * 4) + 3] & 7) << 8);
                    W[Step + channel] = (W[Step + channel] - 1) & 7;
                }
                else
                {
                    W[Timer + channel]--;
                }
            }
        }

        // Envelope and length counter run at 240 Hz from the chip's own divider.
        if (++W[Frame] >= 7457)
        {
            W[Frame] = 0;
            for (int channel = 0; channel < 2; channel++)
            {
                ClockEnvelope(channel);
            }
        }
    }

    private void ClockEnvelope(int channel)
    {
        int control = R[Pulse + (channel * 4)];
        if (W[Start + channel] != 0)
        {
            W[Start + channel] = 0;
            W[Decay + channel] = 15;
            W[Divider + channel] = control & 0x0F;
        }
        else if (W[Divider + channel] > 0)
        {
            W[Divider + channel]--;
        }
        else
        {
            W[Divider + channel] = control & 0x0F;
            if (W[Decay + channel] > 0)
            {
                W[Decay + channel]--;
            }
            else if ((control & 0x20) != 0)
            {
                W[Decay + channel] = 15;
            }
        }

        if (W[Length + channel] > 0 && (control & 0x20) == 0)
        {
            W[Length + channel]--;
        }
    }

    // ponytail: linear mix at the level of the APU pulses; the PCM level is a guess, few titles use it.
    public override float ExpansionAudio() => ((PulseLevel(0) + PulseLevel(1)) * 0.0075f) + (R[PcmValue] * 0.001f);

    private int PulseLevel(int channel)
    {
        int control = R[Pulse + (channel * 4)];
        if (W[Length + channel] == 0 || ApuTables.DutySequences[((control >> 6) * 8) + W[Step + channel]] == 0)
        {
            return 0;
        }

        return (control & 0x10) != 0 ? control & 0x0F : W[Decay + channel];
    }
}
