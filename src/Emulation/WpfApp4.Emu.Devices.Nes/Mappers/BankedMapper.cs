using System.Buffers.Binary;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// Common part of the banked boards: four 8 KiB PRG slots at $8000-$FFFF, eight 1 KiB CHR slots, PRG-RAM at $6000-$7FFF and the
/// nametable RAM. A board keeps everything it can change in <see cref="R"/> (registers), <see cref="W"/> (counters) and the RAM
/// arrays, and derives the slots from them in <see cref="Sync"/>, so save states need no per-board code.
/// </summary>
// perf-reviewed 2026-12-12: CpuRead/PpuRead are an array of slot offsets and one OR; no allocation and no lookup per access.
internal abstract class BankedMapper : INesMapper
{
    private const int RegisterCount = 64;
    private const int CounterCount = 40;
    private const int Prg8K = 0x2000;
    private const int Chr1K = 0x400;

    protected readonly byte[] Prg;
    protected readonly byte[] Chr;
    protected readonly bool ChrIsRam;
    protected readonly byte[] PrgRam;
    protected readonly int RamLength; // the part of PrgRam seen at $6000 (a board may keep chip RAM behind it)
    protected readonly NametableRam Nametables;
    protected readonly byte[] R = new byte[RegisterCount];
    protected readonly int[] W = new int[CounterCount]; // W[0] = IRQ line
    protected byte[] Extra = []; // board RAM that is neither PRG-RAM nor CHR-RAM (MMC5 ExRAM)
    protected int RamBase;
    protected bool RamEnabled = true;
    protected bool RamWritable = true;

    private readonly int[] _prgSlot = new int[4];
    private readonly int[] _chrSlot = new int[8];
    private readonly bool _battery;
    private bool _batteryDirty;

    protected BankedMapper(NesCartridge cartridge, int minChrRam = 8 * 1024, int chipRam = 0)
    {
        Prg = cartridge.PrgRom;
        ChrIsRam = cartridge.ChrRom.Length == 0;
        Chr = ChrIsRam ? new byte[Math.Max(cartridge.ChrRamSize + cartridge.ChrNvramSize, minChrRam)] : cartridge.ChrRom;
        RamLength = cartridge.MapperRamSize;
        PrgRam = new byte[RamLength + chipRam];
        _battery = cartridge.HasBatteryRam || (cartridge.HasBattery && chipRam > 0);
        Nametables = new NametableRam(cartridge.Mirroring);
        SetPrg16(0, 0);
        SetPrg16(1, -1);
        SetChr8(0);
    }

    public byte[]? BatteryRam => _battery && PrgRam.Length > 0 ? PrgRam : null;

    public bool BatteryDirty => _batteryDirty;

    public void ClearBatteryDirty() => _batteryDirty = false;

    protected void MarkBatteryDirty() => _batteryDirty |= _battery;

    public virtual bool IrqLine => W[0] != 0;

    public virtual bool NeedsPpuAddress => false;

    public virtual void PpuAddressChanged(ushort address)
    {
    }

    public virtual bool NeedsCpuClock => false;

    public virtual void CpuClock()
    {
    }

    public virtual bool NeedsPpuRegisters => false;

    public virtual void PpuRegisterWrite(int index, byte value)
    {
    }

    public virtual bool NeedsScanline => false;

    public virtual void PpuScanline(int line, bool rendering)
    {
    }

    public virtual float ExpansionAudio() => 0f;

    public virtual bool CpuRead(ushort address, out byte value)
    {
        if (address >= 0x8000)
        {
            value = Prg[_prgSlot[(address >> 13) & 3] | (address & 0x1FFF)];
            return true;
        }

        if (address >= 0x6000 && RamEnabled && RamLength > 0)
        {
            value = PrgRam[RamIndex(address)];
            return true;
        }

        value = 0;
        return false;
    }

    public virtual bool CpuPeek(ushort address, out byte value) => CpuRead(address, out value);

    public virtual void CpuWrite(ushort address, byte value)
    {
        if (address >= 0x8000)
        {
            WriteRegister(address, value);
        }
        else if (address >= 0x6000)
        {
            WriteRam(address, value);
        }
        else
        {
            WriteLow(address, value);
        }
    }

    public virtual byte PpuRead(ushort address) => address < 0x2000 ? ReadPattern(address) : Nametables.Read(address);

    public virtual byte PpuReadSprite(ushort address) => PpuRead(address);

    public virtual byte PpuPeek(ushort address) => PpuRead(address);

    public virtual void PpuWrite(ushort address, byte value)
    {
        if (address >= 0x2000)
        {
            Nametables.Write(address, value);
        }
        else if (ChrIsRam)
        {
            Chr[_chrSlot[address >> 10] | (address & 0x3FF)] = value;
        }
    }

    public byte[] CaptureState()
    {
        var state = new byte[StateLength];
        Span<byte> rest = state;
        R.CopyTo(rest);
        rest = rest[RegisterCount..];
        foreach (int counter in W)
        {
            BinaryPrimitives.WriteInt32LittleEndian(rest, counter);
            rest = rest[4..];
        }

        PrgRam.CopyTo(rest);
        rest = rest[PrgRam.Length..];
        if (ChrIsRam)
        {
            Chr.CopyTo(rest);
            rest = rest[Chr.Length..];
        }

        Extra.CopyTo(rest);
        Nametables.CopyTo(rest[Extra.Length..]);
        return state;
    }

    public void RestoreState(byte[] state)
    {
        if (state.Length != StateLength)
        {
            throw new ArgumentException($"{GetType().Name} state has the wrong size.", nameof(state));
        }

        ReadOnlySpan<byte> rest = state;
        rest[..RegisterCount].CopyTo(R);
        rest = rest[RegisterCount..];
        for (int i = 0; i < W.Length; i++)
        {
            W[i] = BinaryPrimitives.ReadInt32LittleEndian(rest);
            rest = rest[4..];
        }

        rest[..PrgRam.Length].CopyTo(PrgRam);
        rest = rest[PrgRam.Length..];
        if (ChrIsRam)
        {
            rest[..Chr.Length].CopyTo(Chr);
            rest = rest[Chr.Length..];
        }

        rest[..Extra.Length].CopyTo(Extra);
        Nametables.CopyFrom(rest[Extra.Length..]);
        Sync();
    }

    private int StateLength => RegisterCount + (4 * CounterCount) + PrgRam.Length + (ChrIsRam ? Chr.Length : 0) + Extra.Length + NametableRam.Size;

    /// <summary>A write to $8000-$FFFF.</summary>
    protected abstract void WriteRegister(ushort address, byte value);

    /// <summary>A write to $4020-$5FFF.</summary>
    protected virtual void WriteLow(ushort address, byte value)
    {
    }

    /// <summary>Recomputes the bank slots, mirroring and RAM protection from the registers.</summary>
    protected abstract void Sync();

    protected virtual bool CanWriteRam(ushort address) => RamWritable;

    protected void WriteRam(ushort address, byte value)
    {
        if (RamEnabled && RamLength > 0 && CanWriteRam(address))
        {
            PrgRam[RamIndex(address)] = value;
            _batteryDirty |= _battery;
        }
    }

    protected int RamIndex(ushort address) => (RamBase + (address - 0x6000)) % RamLength;

    protected byte ReadPattern(ushort address) => Chr[_chrSlot[address >> 10] | (address & 0x3FF)];

    /// <summary>The byte at a $8000-$FFFF address in the current mapping (bus conflicts).</summary>
    protected byte Rom(ushort address) => Prg[_prgSlot[(address >> 13) & 3] | (address & 0x1FFF)];

    // Bank numbers wrap modulo the bank count; negative numbers count from the end (-1 = last).
    private static int Wrap(int bank, int count)
    {
        bank %= count;
        return bank < 0 ? bank + count : bank;
    }

    protected void SetPrg8(int slot, int bank) => _prgSlot[slot] = Wrap(bank, Prg.Length / Prg8K) * Prg8K;

    protected void SetPrg16(int slot, int bank)
    {
        SetPrg8(slot * 2, bank * 2);
        SetPrg8((slot * 2) + 1, (bank * 2) + 1);
    }

    protected void SetPrg32(int bank)
    {
        SetPrg16(0, bank * 2);
        SetPrg16(1, (bank * 2) + 1);
    }

    protected void SetChr1(int slot, int bank) => _chrSlot[slot] = Wrap(bank, Chr.Length / Chr1K) * Chr1K;

    protected void SetChr4(int slot, int bank)
    {
        for (int i = 0; i < 4; i++)
        {
            SetChr1((slot * 4) + i, (bank * 4) + i);
        }
    }

    protected void SetChr8(int bank)
    {
        SetChr4(0, bank * 2);
        SetChr4(1, (bank * 2) + 1);
    }

    /// <summary>Two mirroring bits in the order one screen low, one screen high, vertical, horizontal (MMC1, Action 53).</summary>
    protected static NesMirroring SingleFirst(int bits) => (bits & 3) switch
    {
        0 => NesMirroring.SingleScreenLow,
        1 => NesMirroring.SingleScreenHigh,
        2 => NesMirroring.Vertical,
        _ => NesMirroring.Horizontal,
    };

    /// <summary>Two mirroring bits in the order vertical, horizontal, one screen low, one screen high (VRC, FME-7).</summary>
    protected static NesMirroring VerticalFirst(int bits) => (bits & 3) switch
    {
        0 => NesMirroring.Vertical,
        1 => NesMirroring.Horizontal,
        2 => NesMirroring.SingleScreenLow,
        _ => NesMirroring.SingleScreenHigh,
    };
}
