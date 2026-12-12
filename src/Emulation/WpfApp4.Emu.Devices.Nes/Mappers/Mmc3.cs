namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// MMC3 (mapper 4), nesdev wiki "MMC3": two switchable 8 KiB PRG banks, 2 KiB and 1 KiB CHR banks, and a scanline counter clocked
/// by rises of PPU A12 after at least three CPU cycles low. Default is the revision B counter (IRQ whenever the counter is zero after
/// a clock); NES 2.0 submapper 4 is revision A. MMC6 is not emulated.
/// </summary>
internal sealed class Mmc3Mapper : BankedMapper
{
    // R0-R7 banks, R8 bank select, R9 mirroring, R10 RAM control, R11 IRQ latch.
    // W1 counter, W2 reload request, W3 IRQ enabled, W4 cycles A12 has been low (-1 = high, saturates at 3).
    private readonly bool _revisionA;
    private readonly bool _fourScreen;

    internal Mmc3Mapper(NesCartridge cartridge) : base(cartridge)
    {
        _revisionA = cartridge.Submapper == 4;
        _fourScreen = cartridge.Mirroring == NesMirroring.FourScreen;
        R[10] = 0x80;
        R[7] = 1;
        W[4] = 3;
        Sync();
    }

    public override bool NeedsPpuAddress => true;

    public override bool NeedsCpuClock => true;

    public override void CpuClock()
    {
        if (W[4] is >= 0 and < 3)
        {
            W[4]++;
        }
    }

    public override void PpuAddressChanged(ushort address)
    {
        if ((address & 0x1000) == 0)
        {
            if (W[4] < 0)
            {
                W[4] = 0;
            }

            return;
        }

        if (W[4] >= 3)
        {
            ClockCounter();
        }

        W[4] = -1;
    }

    private void ClockCounter()
    {
        int before = W[1];
        bool forced = W[2] != 0;
        W[1] = before == 0 || forced ? R[11] : before - 1;
        W[2] = 0;
        if (W[1] == 0 && W[3] != 0 && (!_revisionA || before != 0 || forced))
        {
            W[0] = 1;
        }
    }

    protected override void WriteRegister(ushort address, byte value)
    {
        switch (address & 0xE001)
        {
            case 0x8000:
                R[8] = value;
                break;
            case 0x8001:
                R[R[8] & 7] = value;
                break;
            case 0xA000:
                R[9] = (byte)(value & 1);
                break;
            case 0xA001:
                R[10] = value;
                break;
            case 0xC000:
                R[11] = value;
                return;
            case 0xC001:
                W[1] = 0;
                W[2] = 1;
                return;
            case 0xE000:
                W[3] = 0;
                W[0] = 0;
                return;
            default:
                W[3] = 1;
                return;
        }

        Sync();
    }

    protected override void Sync()
    {
        bool swap = (R[8] & 0x40) != 0;
        SetPrg8(swap ? 2 : 0, R[6] & 0x3F);
        SetPrg8(1, R[7] & 0x3F);
        SetPrg8(swap ? 0 : 2, -2);
        SetPrg8(3, -1);

        int invert = (R[8] & 0x80) != 0 ? 4 : 0;
        SetChr1(invert ^ 0, R[0] & ~1);
        SetChr1(invert ^ 1, R[0] | 1);
        SetChr1(invert ^ 2, R[1] & ~1);
        SetChr1(invert ^ 3, R[1] | 1);
        for (int i = 0; i < 4; i++)
        {
            SetChr1(invert ^ (4 + i), R[2 + i]);
        }

        if (!_fourScreen)
        {
            Nametables.SetMirroring(R[9] == 0 ? NesMirroring.Vertical : NesMirroring.Horizontal);
        }

        RamEnabled = (R[10] & 0x80) != 0;
        RamWritable = (R[10] & 0x40) == 0;
    }
}
