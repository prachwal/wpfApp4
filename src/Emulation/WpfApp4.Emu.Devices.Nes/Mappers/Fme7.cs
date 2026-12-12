namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// Sunsoft FME-7 / 5A / 5B (mapper 69), nesdev wiki "Sunsoft FME-7" and "Sunsoft 5B audio": a command register at $8000 and a
/// parameter at $A000, ROM or RAM at $6000, a 16-bit CPU-cycle down counter, and the 5B's AY-3-8910 style sound at $C000/$E000.
/// </summary>
internal sealed class Fme7Mapper : BankedMapper
{
    // R0 command, R1-R8 CHR, R9 $6000 bank, R10-R12 PRG, R13 mirroring, R14 IRQ control, R16 audio address, R17-R30 audio.
    // W1 counter, W2-W4 tone timers, W5-W7 tone outputs, W8 noise timer, W9 noise register, W10 envelope timer,
    // W11 envelope step, W12 envelope flags (1 = holding, 2 = ramp flipped).
    private static readonly float[] Levels = CreateLevels();
    private int _romAt6000; // PRG offset, or -1 when $6000 is RAM

    internal Fme7Mapper(NesCartridge cartridge) : base(cartridge)
    {
        W[9] = 1;
        Sync();
    }

    public override bool NeedsCpuClock => true;

    public override bool CpuRead(ushort address, out byte value)
    {
        if (_romAt6000 >= 0 && address is >= 0x6000 and < 0x8000)
        {
            value = Prg[_romAt6000 | (address & 0x1FFF)];
            return true;
        }

        return base.CpuRead(address, out value);
    }

    protected override void WriteRegister(ushort address, byte value)
    {
        switch (address & 0xE000)
        {
            case 0x8000:
                R[0] = (byte)(value & 0x0F);
                break;
            case 0xA000:
                WriteParameter(value);
                break;
            case 0xC000:
                R[16] = value;
                break;
            default:
                if (R[16] < 14)
                {
                    R[17 + R[16]] = value;
                    if (R[16] == 13)
                    {
                        W[10] = 0;
                        W[11] = 0;
                        W[12] = 0;
                    }
                }

                break;
        }
    }

    private void WriteParameter(byte value)
    {
        int command = R[0];
        switch (command)
        {
            case < 8:
                R[1 + command] = value;
                break;
            case 8:
                R[9] = value;
                break;
            case < 12:
                R[command + 1] = (byte)(value & 0x3F);
                break;
            case 12:
                R[13] = (byte)(value & 3);
                break;
            case 13:
                R[14] = value;
                W[0] = 0;
                return;
            case 14:
                W[1] = (W[1] & 0xFF00) | value;
                return;
            default:
                W[1] = (W[1] & 0x00FF) | (value << 8);
                return;
        }

        Sync();
    }

    protected override void Sync()
    {
        for (int i = 0; i < 8; i++)
        {
            SetChr1(i, R[1 + i]);
        }

        SetPrg8(0, R[10]);
        SetPrg8(1, R[11]);
        SetPrg8(2, R[12]);
        SetPrg8(3, -1);
        Nametables.SetMirroring(VerticalFirst(R[13]));

        bool ram = (R[9] & 0x40) != 0;
        RamEnabled = ram && (R[9] & 0x80) != 0;
        RamBase = (R[9] & 0x3F) * 0x2000;
        _romAt6000 = ram ? -1 : (R[9] & 0x3F) % (Prg.Length / 0x2000) * 0x2000;
    }

    public override void CpuClock()
    {
        if ((R[14] & 0x80) != 0)
        {
            W[1] = (W[1] - 1) & 0xFFFF;
            if (W[1] == 0xFFFF && (R[14] & 1) != 0)
            {
                W[0] = 1;
            }
        }

        for (int tone = 0; tone < 3; tone++)
        {
            int period = R[17 + (tone * 2)] | ((R[18 + (tone * 2)] & 0x0F) << 8);
            if (++W[2 + tone] >= 16 * Math.Max(period, 1))
            {
                W[2 + tone] = 0;
                W[5 + tone] ^= 1;
            }
        }

        if (++W[8] >= 32 * Math.Max(R[23] & 0x1F, 1))
        {
            W[8] = 0;
            W[9] = (W[9] >> 1) | (((W[9] ^ (W[9] >> 3)) & 1) << 16);
        }

        int envelope = R[28] | (R[29] << 8);
        if (++W[10] >= 16 * Math.Max(envelope, 1))
        {
            W[10] = 0;
            StepEnvelope();
        }
    }

    // Shape bits: 8 continue, 4 attack, 2 alternate, 1 hold.
    private void StepEnvelope()
    {
        if ((W[12] & 1) != 0 || ++W[11] < 32)
        {
            return;
        }

        int shape = R[30];
        if ((shape & 8) == 0 || (shape & 1) != 0)
        {
            W[12] |= 1;
            W[11] = 31;
        }
        else
        {
            W[11] = 0;
            if ((shape & 2) != 0)
            {
                W[12] ^= 2;
            }
        }
    }

    private int EnvelopeLevel()
    {
        int shape = R[30];
        bool attack = (shape & 4) != 0;
        if ((W[12] & 1) != 0)
        {
            return (shape & 8) != 0 && attack != ((shape & 2) != 0) ? 31 : 0;
        }

        return attack != ((W[12] & 2) != 0) ? W[11] : 31 - W[11];
    }

    // ponytail: the three channels are summed linearly with a fixed gain against the APU; the 5B's output compresses when loud.
    public override float ExpansionAudio()
    {
        float sum = 0;
        int mixer = R[24];
        for (int channel = 0; channel < 3; channel++)
        {
            bool on = (W[5 + channel] != 0 || (mixer & (1 << channel)) != 0) && ((W[9] & 1) != 0 || (mixer & (8 << channel)) != 0);
            if (on)
            {
                int volume = R[25 + channel];
                int level = (volume & 0x10) != 0 ? EnvelopeLevel() : (volume & 0x0F) == 0 ? 0 : ((volume & 0x0F) * 2) + 1;
                sum += Levels[level];
            }
        }

        return sum * 0.12f;
    }

    private static float[] CreateLevels()
    {
        var levels = new float[32];
        for (int i = 1; i < levels.Length; i++)
        {
            levels[i] = MathF.Pow(10f, (i - 31) * 1.5f / 20f); // 1.5 dB per envelope step
        }

        return levels;
    }
}
