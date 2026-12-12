namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// The IRQ counter shared by VRC4, VRC6 and VRC7 (nesdev wiki "VRC IRQ"): an 8-bit up counter clocked every CPU cycle, or once
/// per 341/3 cycles in scanline mode. Uses W1 latch, W2 counter, W3 prescaler, W4 control.
/// </summary>
internal abstract class VrcMapper : BankedMapper
{
    protected VrcMapper(NesCartridge cartridge) : base(cartridge)
    {
    }

    public override bool NeedsCpuClock => true;

    public override void CpuClock()
    {
        if ((W[4] & 2) == 0)
        {
            return;
        }

        if ((W[4] & 4) == 0)
        {
            W[3] -= 3;
            if (W[3] > 0)
            {
                return;
            }

            W[3] += 341;
        }

        if (W[2] == 0xFF)
        {
            W[2] = W[1];
            W[0] = 1;
        }
        else
        {
            W[2]++;
        }
    }

    protected void IrqLatch(int value) => W[1] = value & 0xFF;

    protected int Latch => W[1];

    protected void IrqControl(byte value)
    {
        W[4] = value & 7;
        W[0] = 0;
        if ((value & 2) != 0)
        {
            W[2] = W[1];
            W[3] = 341;
        }
    }

    protected void IrqAcknowledge()
    {
        W[0] = 0;
        W[4] = (W[4] & ~2) | ((W[4] & 1) << 1);
    }
}

/// <summary>
/// VRC2 and VRC4 (mappers 21, 22, 23, 25), nesdev wiki "VRC2 and VRC4". The boards differ in which CPU address lines reach the
/// two register-select pins of the chip; NES 2.0 submappers say which, submapper 0 accepts both wirings of the mapper. Mapper 22
/// (VRC2a) drops the lowest CHR bank bit. VRC2 has no IRQ and, without PRG-RAM, a one-bit latch at $6000-$6FFF.
/// </summary>
internal sealed class Vrc4Mapper : VrcMapper
{
    // R0 PRG 0, R1 PRG 1, R2 mirroring, R3 swap and WRAM enable, R4-R11 CHR low nibbles, R12-R19 CHR high bits, R20 VRC2 latch.
    private readonly int _line0;
    private readonly int _line1;
    private readonly bool _vrc2;
    private readonly int _chrShift;

    internal Vrc4Mapper(NesCartridge cartridge) : base(cartridge)
    {
        (_line0, _line1) = (cartridge.Mapper, cartridge.Submapper) switch
        {
            (21, 1) => (0x02, 0x04),
            (21, 2) => (0x40, 0x80),
            (21, _) => (0x42, 0x84),
            (22, _) => (0x02, 0x01),
            (23, 1 or 3) => (0x01, 0x02),
            (23, 2) => (0x04, 0x08),
            (23, _) => (0x05, 0x0A),
            (25, 1 or 3) => (0x02, 0x01),
            (25, 2) => (0x08, 0x04),
            _ => (0x0A, 0x05),
        };
        _vrc2 = cartridge.Mapper == 22 || cartridge.Submapper == 3;
        _chrShift = cartridge.Mapper == 22 ? 1 : 0;
        R[1] = 1;
        Sync();
    }

    public override bool NeedsCpuClock => !_vrc2;

    public override bool CpuRead(ushort address, out byte value)
    {
        if (HasLatch(address))
        {
            value = (byte)(((address >> 8) & 0xFE) | R[20]);
            return true;
        }

        return base.CpuRead(address, out value);
    }

    public override void CpuWrite(ushort address, byte value)
    {
        if (HasLatch(address))
        {
            R[20] = (byte)(value & 1);
            return;
        }

        base.CpuWrite(address, value);
    }

    private bool HasLatch(ushort address) => _vrc2 && RamLength == 0 && (address & 0xF000) == 0x6000;

    protected override void WriteRegister(ushort address, byte value)
    {
        int register = ((address & _line0) != 0 ? 1 : 0) | ((address & _line1) != 0 ? 2 : 0);
        switch (address & 0xF000)
        {
            case 0x8000:
                R[0] = (byte)(value & 0x1F);
                break;
            case 0x9000:
                if (_vrc2)
                {
                    R[2] = (byte)(value & 1);
                }
                else
                {
                    R[register < 2 ? 2 : 3] = value;
                }

                break;
            case 0xA000:
                R[1] = (byte)(value & 0x1F);
                break;
            case 0xF000:
                if (!_vrc2)
                {
                    WriteIrq(register, value);
                }

                return;
            default:
                int chr = (((address >> 12) - 0xB) * 2) + (register >> 1);
                if ((register & 1) == 0)
                {
                    R[4 + chr] = (byte)(value & 0x0F);
                }
                else
                {
                    R[12 + chr] = (byte)(value & 0x1F);
                }

                break;
        }

        Sync();
    }

    private void WriteIrq(int register, byte value)
    {
        switch (register)
        {
            case 0:
                IrqLatch((Latch & 0xF0) | (value & 0x0F));
                break;
            case 1:
                IrqLatch((Latch & 0x0F) | (value << 4));
                break;
            case 2:
                IrqControl(value);
                break;
            default:
                IrqAcknowledge();
                break;
        }
    }

    protected override void Sync()
    {
        bool swap = !_vrc2 && (R[3] & 2) != 0;
        SetPrg8(swap ? 2 : 0, R[0]);
        SetPrg8(1, R[1]);
        SetPrg8(swap ? 0 : 2, -2);
        SetPrg8(3, -1);
        for (int i = 0; i < 8; i++)
        {
            SetChr1(i, (R[4 + i] | (R[12 + i] << 4)) >> _chrShift);
        }

        Nametables.SetMirroring(VerticalFirst(R[2]));
        RamEnabled = _vrc2 || (R[3] & 1) != 0;
    }
}

/// <summary>
/// VRC7 (mapper 85), nesdev wiki "VRC7": three 8 KiB PRG and eight 1 KiB CHR banks. The second register of each pair is on A3
/// (NES 2.0 submapper 1) or A4 (submapper 2); submapper 0 accepts both. The FM sound ($9010/$9030) is not emulated.
/// </summary>
internal sealed class Vrc7Mapper : VrcMapper
{
    // R0-R2 PRG, R3-R10 CHR, R11 control ($E000).
    private readonly int _second;

    internal Vrc7Mapper(NesCartridge cartridge) : base(cartridge)
    {
        _second = cartridge.Submapper switch { 1 => 0x08, 2 => 0x10, _ => 0x18 };
        Sync();
    }

    protected override void WriteRegister(ushort address, byte value)
    {
        bool second = (address & _second) != 0;
        switch (address & 0xF000)
        {
            case 0x8000:
                R[second ? 1 : 0] = (byte)(value & 0x3F);
                break;
            case 0x9000:
                if (second || (address & 0x10) != 0)
                {
                    return; // FM register select and data ($9010, $9030)
                }

                R[2] = (byte)(value & 0x3F);
                break;
            case 0xE000:
                if (second)
                {
                    IrqLatch(value);
                    return;
                }

                R[11] = value;
                break;
            case 0xF000:
                if (second)
                {
                    IrqAcknowledge();
                }
                else
                {
                    IrqControl(value);
                }

                return;
            default:
                R[3 + (((address >> 12) - 0xA) * 2) + (second ? 1 : 0)] = value;
                break;
        }

        Sync();
    }

    protected override void Sync()
    {
        SetPrg8(0, R[0]);
        SetPrg8(1, R[1]);
        SetPrg8(2, R[2]);
        SetPrg8(3, -1);
        for (int i = 0; i < 8; i++)
        {
            SetChr1(i, R[3 + i]);
        }

        Nametables.SetMirroring(VerticalFirst(R[11]));
        RamEnabled = (R[11] & 0x80) != 0;
    }
}
