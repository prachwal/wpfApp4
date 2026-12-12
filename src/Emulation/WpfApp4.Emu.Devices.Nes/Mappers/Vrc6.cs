namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// VRC6 (mappers 24 and 26, which swaps A0 and A1), nesdev wiki "VRC6" and "VRC6 audio": 16 KiB and 8 KiB PRG banks, CHR modes and
/// CHR-ROM nametables chosen by $B003, the VRC IRQ, two pulse channels and a sawtooth.
/// </summary>
internal sealed class Vrc6Mapper : VrcMapper
{
    // R0 PRG 16K, R1 PRG 8K, R2 $B003, R3-R10 CHR, R11-R13 pulse 1, R14-R16 pulse 2, R17-R19 saw, R20 $9003.
    // W5-W7 channel timers, W8-W9 pulse duty steps, W10 saw step, W11 saw accumulator.
    private readonly bool _swapLines;
    private readonly int[] _tables = new int[4]; // CHR 1 KiB bank or CIRAM page of each nametable
    private bool _romTables;

    internal Vrc6Mapper(NesCartridge cartridge) : base(cartridge)
    {
        _swapLines = cartridge.Mapper == 26;
        W[8] = 15;
        W[9] = 15;
        Sync();
    }

    protected override void WriteRegister(ushort address, byte value)
    {
        int register = address & 3;
        if (_swapLines)
        {
            register = ((register & 1) << 1) | (register >> 1);
        }

        switch (address & 0xF000)
        {
            case 0x8000:
                R[0] = (byte)(value & 0x0F);
                break;
            case 0x9000:
                R[register < 3 ? 11 + register : 20] = value;
                return;
            case 0xA000:
                if (register < 3)
                {
                    R[14 + register] = value;
                }

                return;
            case 0xB000:
                if (register < 3)
                {
                    R[17 + register] = value;
                    return;
                }

                R[2] = value;
                break;
            case 0xC000:
                R[1] = (byte)(value & 0x1F);
                break;
            case 0xD000:
                R[3 + register] = value;
                break;
            case 0xE000:
                R[7 + register] = value;
                break;
            default:
                if (register == 0)
                {
                    IrqLatch(value);
                }
                else if (register == 1)
                {
                    IrqControl(value);
                }
                else if (register == 2)
                {
                    IrqAcknowledge();
                }

                return;
        }

        Sync();
    }

    protected override void Sync()
    {
        SetPrg16(0, R[0]);
        SetPrg8(2, R[1]);
        SetPrg8(3, -1);

        // Mode 0: eight 1 KiB banks. Mode 1: four 2 KiB. Modes 2 and 3: four 1 KiB, then two 2 KiB.
        int mode = R[2] & 3;
        for (int i = 0; i < 4; i++)
        {
            if (mode == 1)
            {
                SetPair(i, R[3 + i]);
            }
            else
            {
                SetChr1(i, R[3 + i]);
                if (mode == 0)
                {
                    SetChr1(4 + i, R[7 + i]);
                }
            }
        }

        if (mode >= 2)
        {
            SetPair(2, R[7]);
            SetPair(3, R[8]);
        }

        RamEnabled = (R[2] & 0x80) != 0;
        _romTables = (R[2] & 0x10) != 0;
        SetTables(R[2]);
    }

    // A 2 KiB register: with $B003 bit 5 PPU A10 replaces the low bank bit, without it both halves show the same 1 KiB.
    private void SetPair(int slot, int bank)
    {
        bool a10 = (R[2] & 0x20) != 0;
        SetChr1(slot * 2, a10 ? bank & ~1 : bank);
        SetChr1((slot * 2) + 1, a10 ? bank | 1 : bank);
    }

    private void SetTables(int control)
    {
        int r4 = R[7];
        int r5 = R[8];
        int r6 = R[9];
        int r7 = R[10];
        switch (control & 0x2F)
        {
            case 0x20 or 0x27:
                Tables(r6 & 0xFE, r6 | 1, r7 & 0xFE, r7 | 1, 0b1010);
                break;
            case 0x23 or 0x24:
                Tables(r6 & 0xFE, r7 & 0xFE, r6 | 1, r7 | 1, 0b1100);
                break;
            case 0x28 or 0x2F:
                Tables(r6 & 0xFE, r6 & 0xFE, r7 & 0xFE, r7 & 0xFE, 0b0000);
                break;
            case 0x2B or 0x2C:
                Tables(r6 | 1, r7 | 1, r6 | 1, r7 | 1, 0b1111);
                break;
            default:
                switch (control & 7)
                {
                    case 0 or 6 or 7:
                        Tables(r6, r6, r7, r7, Pages(r6, r6, r7, r7));
                        break;
                    case 1 or 5:
                        Tables(r4, r5, r6, r7, Pages(r4, r5, r6, r7));
                        break;
                    default:
                        Tables(r6, r7, r6, r7, Pages(r6, r7, r6, r7));
                        break;
                }

                break;
        }
    }

    private static int Pages(int a, int b, int c, int d) => (a & 1) | ((b & 1) << 1) | ((c & 1) << 2) | ((d & 1) << 3);

    // The CHR-ROM banks of the four tables, and which nametable RAM page each uses when the tables come from RAM.
    private void Tables(int rom0, int rom1, int rom2, int rom3, int ramPages)
    {
        _tables[0] = _romTables ? rom0 : ramPages & 1;
        _tables[1] = _romTables ? rom1 : (ramPages >> 1) & 1;
        _tables[2] = _romTables ? rom2 : (ramPages >> 2) & 1;
        _tables[3] = _romTables ? rom3 : (ramPages >> 3) & 1;
    }

    public override byte PpuRead(ushort address)
    {
        if (address < 0x2000)
        {
            return ReadPattern(address);
        }

        int table = _tables[(address >> 10) & 3];
        return _romTables ? Chr[((table * 0x400) % Chr.Length) | (address & 0x3FF)] : Nametables.ReadPage(table, address);
    }

    public override void PpuWrite(ushort address, byte value)
    {
        if (address < 0x2000)
        {
            base.PpuWrite(address, value);
        }
        else if (!_romTables)
        {
            Nametables.WritePage(_tables[(address >> 10) & 3], address, value);
        }
    }

    public override void CpuClock()
    {
        base.CpuClock();
        if ((R[20] & 1) != 0)
        {
            return; // halted
        }

        int shift = (R[20] & 4) != 0 ? 8 : (R[20] & 2) != 0 ? 4 : 0;
        ClockPulse(0, shift);
        ClockPulse(1, shift);

        if ((R[19] & 0x80) == 0)
        {
            W[10] = 0;
            W[11] = 0;
        }
        else if (W[7] == 0)
        {
            W[7] = (R[18] | ((R[19] & 0x0F) << 8)) >> shift;
            if (++W[10] == 14)
            {
                W[10] = 0;
                W[11] = 0;
            }
            else if ((W[10] & 1) == 0)
            {
                W[11] = (W[11] + (R[17] & 0x3F)) & 0xFF;
            }
        }
        else
        {
            W[7]--;
        }
    }

    private void ClockPulse(int channel, int shift)
    {
        int regs = 11 + (channel * 3);
        if ((R[regs + 2] & 0x80) == 0)
        {
            W[8 + channel] = 15;
        }
        else if (W[5 + channel] == 0)
        {
            W[5 + channel] = (R[regs + 1] | ((R[regs + 2] & 0x0F) << 8)) >> shift;
            W[8 + channel] = (W[8 + channel] - 1) & 15;
        }
        else
        {
            W[5 + channel]--;
        }
    }

    // ponytail: linear mix, one level per DAC step matched to an APU pulse step; a measured mix would need hardware levels.
    public override float ExpansionAudio() => (PulseLevel(0) + PulseLevel(1) + (W[11] >> 3)) * 0.0075f;

    private int PulseLevel(int channel)
    {
        int regs = 11 + (channel * 3);
        int control = R[regs];
        bool high = (R[regs + 2] & 0x80) != 0 && ((control & 0x80) != 0 || W[8 + channel] <= ((control >> 4) & 7));
        return high ? control & 0x0F : 0;
    }
}
