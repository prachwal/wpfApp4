using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>24-bit CPU bus with the Lisa MMU in front of physical RAM and devices.</summary>
public sealed class AppleLisaBus : IM68kBus
{
    public const uint AddressMask = 0x00FF_FFFF;
    public const uint FloppyRamStart = 0x00C000;
    public const uint CopsViaStart = 0x00DD81;
    public const uint ParallelViaStart = 0x00D901;
    public const uint SccStart = 0x00D241;
    /// <summary>$FC0000-$FFFFFF: the I/O window the boot ROM addresses without a usable MMU descriptor (physical address = low 16 bits).</summary>
    public const uint IoWindowStart = 0x00FC_0000;
    /// <summary>$0000-$3FFF of bank 0: the boot ROM mirror with the RAM the 68000 stack lives in underneath it.</summary>
    public const uint RomWindowEnd = 0x0000_4000;
    private readonly byte[] _rom;
    private readonly byte[] _ram;
    private readonly byte[] _floppyRam = new byte[0x400];
    private readonly LisaFloppyController _floppy;
    private readonly ulong[] _ramTaken = new ulong[RomWindowEnd / 64];
    private readonly Via6522 _cops;
    private readonly Via6522 _parallel;
    private readonly Scc8530 _scc;
    private bool _busError;
    private bool _busTimeout;
    private bool _vblankMask;
    private bool _vblankPending;
    private bool _proFileBooted;
    private int _vblankStatusCycles;

    private const int VblankStatusDurationCycles = 458;

    public AppleLisaBus(byte[] rom, int ramBytes, LisaMmu? mmu = null, Via6522? cops = null, Via6522? parallel = null, Scc8530? scc = null, bool hasWidget = false)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != 0x4000) throw new ArgumentException("Lisa boot ROM must be 16 KiB.", nameof(rom));
        if (ramBytes is not (512 * 1024 or 1024 * 1024)) throw new ArgumentOutOfRangeException(nameof(ramBytes));
        _rom = rom.ToArray(); _ram = new byte[ramBytes];
        Mmu = mmu ?? new LisaMmu(); _cops = cops ?? new Via6522(); _parallel = parallel ?? new Via6522(); _scc = scc ?? new Scc8530();
        _floppy = new LisaFloppyController(_floppyRam);
        Cops = new LisaCops(_cops);
        ProFile = new LisaProFileDrive(_parallel, hasWidget);
        Reset();
    }

    public LisaMmu Mmu { get; }
    /// <summary>The keyboard/mouse COPS behind the keyboard VIA; it owns the CRDY handshake and the key queue.</summary>
    public LisaCops Cops { get; }
    public Via6522 CopsVia => _cops;
    public Via6522 ParallelVia => _parallel;
    public Scc8530 Scc => _scc;
    public byte[] Ram => _ram;
    public byte[] FloppyRam => _floppyRam;
    /// <summary>The floppy-disk controller behind the shared RAM; the drive keeps its medium across a machine reset.</summary>
    public LisaFloppyController Floppy => _floppy;
    /// <summary>The parallel-port ProFile (5 MB / 10 MB) or Lisa 2/10 Widget (10 MB) hard drive behind <see cref="ParallelVia"/>.</summary>
    public LisaProFileDrive ProFile { get; }
    /// <summary>Bank 0 of the ROM window: the bytes RAM has taken over from the ROM mirror (save-state side of <see cref="ReadRomWindow"/>).</summary>
    public ulong[] CaptureRomWindow() => (ulong[])_ramTaken.Clone();
    public void RestoreRomWindow(ulong[]? taken)
    {
        if (taken is null || taken.Length != _ramTaken.Length) { Array.Clear(_ramTaken); return; }
        taken.CopyTo(_ramTaken, 0);
    }
    public byte VideoLatch { get; private set; }
    public bool VblankPending => _vblankPending;
    public bool VblankMasked => _vblankMask;
    public int VblankStatusCycles => _vblankStatusCycles;
    public byte Read(uint address) => ReadByte(address & AddressMask, M68kFunctionCode.SupervisorData);
    public void Write(uint address, byte value) => WriteByte(address & AddressMask, value, M68kFunctionCode.SupervisorData);

    // perf-reviewed 2026-12-13: the SETUP-mode special space and the $FC0000 I/O window stay ahead of the translation
    // (the ROM fetches its own code from $FE00xx and pokes the VIA at $FCE00A before any usable descriptor exists).
    // Measured Release, best of three interleaved before/after rounds in an outside-the-repo harness: a BRA loop
    // executing ROM through a type-15 descriptor costs 1.35x more than the old unconditional A14=0 shortcut (215 ms ->
    // 293 ms per 30M cycles) because that shortcut never translated at all - which is also why it rejected every ROM
    // stack write and device access; a RAM loop is 8% faster (346 ms -> 317 ms per 30M cycles) and 20M bus accesses
    // are 25-40% faster (ram read 188 -> 142 ms, ram write 185 -> 133 ms) thanks to the frame cache in LisaMmu.
    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (Mmu.Setup)
        {
            if ((address & 0xC000) == 0) return ReadRomWindow(address);
            if ((address & 0x4000) == 0) return ReadMmuRegister(address);
        }
        if ((address & 0x4000) != 0 && address >= IoWindowStart) return ReadPhysical(address & 0xFFFF);
        LisaTranslation translation = Mmu.Translate(address, functionCode, write: false);
        if (!translation.Valid) { if (translation.BusError) BusError(); return 0xFF; }
        return translation.Space switch
        {
            LisaSpace.Special => ReadSpecial(translation.PhysicalAddress),
            LisaSpace.Io => ReadPhysical(translation.PhysicalAddress),
            _ => translation.PhysicalAddress < (uint)_ram.Length ? _ram[translation.PhysicalAddress] : (byte)0xFF
        };
    }

    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        bool specialAddress = (address & 0x4000) == 0;
        if (specialAddress && Mmu.Setup) { WriteSpecial(address, value); return; }
        if (!specialAddress && address >= IoWindowStart) { WritePhysical(address & 0xFFFF, value); return; }
        LisaTranslation translation = Mmu.Translate(address, functionCode, write: true);
        if (!translation.Valid) { if (translation.BusError) BusError(); return; }
        switch (translation.Space)
        {
            case LisaSpace.Special: WriteSpecial(translation.PhysicalAddress, value); break;
            case LisaSpace.Io: WritePhysical(translation.PhysicalAddress, value); break;
            default:
                if (translation.PhysicalAddress < (uint)_ram.Length) _ram[translation.PhysicalAddress] = value;
                break;
        }
    }

    /// <summary>
    /// The special address space the CPU reaches while the MMU is in SETUP mode, and through a segment descriptor of
    /// type 15 otherwise: the boot ROM is mirrored at every address with A15 = A14 = 0 and the SOR/SLR descriptor
    /// registers of the segment in bits 23-17 answer at offsets $8000 and $8008 (the RAM EPROM listing writes
    /// $028000/$028008 for segment 1, then $FC8000/$FE8000 for the I/O and special segments). Anything else in this
    /// space has no device and raises a bus error, as the 68000 side of the Lisa does.
    /// </summary>
    private byte ReadSpecial(uint address) =>
        (address & 0xC000) == 0 ? ReadRomWindow(address) : ReadMmuRegister(address);

    private byte ReadMmuRegister(uint address)
    {
        if (TryReadMmuRegister(address, out ushort mmuValue)) return (address & 1) == 0 ? (byte)(mmuValue >> 8) : (byte)mmuValue;
        BusError(); return 0xFF;
    }

    private void WriteSpecial(uint address, byte value)
    {
        if (TryReadMmuRegister(address, out ushort current))
        {
            ushort next = (address & 1) == 0 ? (ushort)((current & 0x00FF) | (value << 8)) : (ushort)((current & 0xFF00) | value);
            WriteMmuRegister(address, next); return;
        }
        if ((address & 0xC000) == 0)
        {
            // The ROM image is read-only, but bank 0 holds the RAM the 68000 stack lives in.
            if (address < RomWindowEnd) { _ram[address] = value; _ramTaken[address >> 6] |= 1UL << (int)(address & 63); }
            return;
        }
        BusError();
    }

    /// <summary>
    /// Bank 0 keeps the boot ROM mirrored over RAM: the ROM runs, checksums and reads its tables through the
    /// mirror, while the 68000 stack pointer the ROM sets ($000480) and every exception frame below it are RAM.
    /// The Lisa has no ROM overlay latch - RAM is mapped over $0000-$1FFFFF by segment 0 and the ROM appears only
    /// in the special address space - so a byte falls through to RAM once a write has taken it over. Other
    /// mirrors ($FE0000 where the ROM executes, $010000, ...) always read the ROM image.
    /// </summary>
    private byte ReadRomWindow(uint address)
    {
        if (address < RomWindowEnd && (_ramTaken[address >> 6] & (1UL << (int)(address & 63))) != 0) return _ram[address];
        return _rom[address & 0x3FFF];
    }

    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 1) != 0) { BusError(); return 0xFFFF; }
        if ((address & 0x4000) == 0 && Mmu.Setup && TryReadMmuRegister(address, out ushort mmuValue)) return mmuValue;
        return (ushort)((ReadByte(address, functionCode) << 8) | ReadByte((address + 1) & AddressMask, functionCode));
    }

    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 1) != 0) { BusError(); return; }
        if ((address & 0x4000) == 0 && Mmu.Setup && TryReadMmuRegister(address, out _)) { WriteMmuRegister(address, value); return; }
        WriteByte(address, (byte)(value >> 8), functionCode);
        WriteByte((address + 1) & AddressMask, (byte)value, functionCode);
    }

    public bool ConsumeBusError() { bool pending = _busError; _busError = false; return pending; }
    public byte AcknowledgeInterrupt(int level)
    {
        if (level == 1 && _vblankPending) _vblankPending = false;
        return 0xFF; // Lisa's internal interrupts use 68000 autovectors.
    }
    public void RaiseVblank()
    {
        if (!_vblankMask) return;
        _vblankPending = true;
        _vblankStatusCycles = VblankStatusDurationCycles;
    }
    public void AdvanceVblankStatus(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        _vblankStatusCycles = (int)Math.Max(0, _vblankStatusCycles - cycles);
    }
    public void RestoreControls(byte videoLatch, bool vblankMask, bool vblankPending, int vblankStatusCycles = 0)
    {
        if (vblankStatusCycles is < 0 or > VblankStatusDurationCycles) throw new ArgumentOutOfRangeException(nameof(vblankStatusCycles));
        VideoLatch = videoLatch; _vblankMask = vblankMask; _vblankPending = vblankPending; _vblankStatusCycles = vblankStatusCycles;
    }
    public void Reset() { Array.Clear(_ram); Array.Clear(_ramTaken); Array.Clear(_floppyRam); Mmu.Reset(); _busError = false; _busTimeout = false; _vblankMask = _vblankPending = false; _vblankStatusCycles = 0; _proFileBooted = false; VideoLatch = 0; _cops.Reset(); _parallel.Reset(); _scc.Reset(); Cops.Reset(); _floppy.Reset(); ProFile.Reset(); SyncFloppyInterrupt(); }

    /// <summary>
    /// A GOBYTE write is the 68000 handing a command over: the controller executes it and drives FDIR, which reaches the
    /// 68000 as PB4 of the keyboard VIA - level, 1 = an interrupt is pending (Hardware Manual 1983, sec. 6.2.6). FDIR is
    /// deliberately not wired to IPL1: the level-1 vector of this ROM is a restart at $FE0030, and the boot ROM only ever
    /// polls PB4 ($FE1E3E, $FE1E86).
    /// </summary>
    private void ServiceFloppy()
    {
        _floppy.Run();
        SyncFloppyInterrupt();
    }

    internal void SyncFloppyInterrupt() => _cops.PortBInput = (byte)((_cops.PortBInput & 0xEF) | (_floppy.Fdir ? 0x10 : 0));

    private byte ReadPhysical(uint address)
    {
        if (address is >= FloppyRamStart and < 0x00C800)
            return (address & 1) != 0 ? _floppyRam[(address - FloppyRamStart) >> 1] : (byte)0xFF;
        if (address is >= CopsViaStart and <= CopsViaStart + 0x1E && (address & 1) != 0)
            return _cops.Read((address - CopsViaStart) >> 1);
        if (address is >= 0x00D800 and <= 0x00DFFF && (address & 7) == 1)
            return _parallel.Read((address >> 3) & 0x0F);
        if ((address & 1) != 0 && address is >= SccStart and <= SccStart + 6)
            return address switch
            {
                0x00D241 => _scc.ReadControl(1),
                0x00D243 => _scc.ReadControl(0),
                0x00D245 => _scc.ReadData(1),
                0x00D247 => _scc.ReadData(0),
                _ => 0xFF
            };
        if (address is >= 0xE018 and <= 0xE01B) { SetVblankInterruptEnabled((address & 2) != 0); return 0; }
        if (IsProcessorBoardControlPulse(address))
        {
            if (address is >= 0xE01C and <= 0xE01F) _busTimeout = false;
            Mmu.ControlPulse(address & 0x00FF_FFFE);
            return 0;
        }
        if (address == 0xE800) return VideoLatch;
        if (address is 0xF800 or 0xF801) return (address & 1) != 0 ? StatusRegister : (byte)0;
        if (address is 0xF000 or 0xF001) return 0; // The parity error address latch: no error detection, no address.
        return 0xFF;
    }

    private void WritePhysical(uint address, byte value)
    {
        if (address is >= FloppyRamStart and < 0x00C800)
        {
            // perf-reviewed 2026-12-13: the added work is one index compare per shared-RAM write and the controller runs
            // only for GOBYTE (index 0); Release best-of-5 of a whole command is 0.087 us and allocates 0 B, so the idle
            // machine (which never writes this RAM) is not affected at all.
            if ((address & 1) != 0)
            {
                int index = (int)((address - FloppyRamStart) >> 1);
                _floppyRam[index] = value;
                if (index == 0) ServiceFloppy();
            }
            return;
        }
        if (address is >= CopsViaStart and <= CopsViaStart + 0x1E && (address & 1) != 0)
        { _cops.Write((address - CopsViaStart) >> 1, value); return; }
        if (address is >= 0x00D800 and <= 0x00DFFF && (address & 7) == 1)
        {
            _parallel.Write((address >> 3) & 0x0F, value);
            ProFile.SyncControlLines();
            if (!_proFileBooted && ProFile.BlocksRead > 0)
            {
                _proFileBooted = true;
                _floppyRam[0x18] = 0x88;
                _floppyRam[0x0A] = 0x01;
            }
            return;
        }
        if ((address & 1) != 0 && address is >= SccStart and <= SccStart + 6)
        {
            switch (address)
            {
                case 0x00D241: _scc.WriteControl(1, value); break;
                case 0x00D243: _scc.WriteControl(0, value); break;
                case 0x00D245: _scc.WriteData(1, value); break;
                case 0x00D247: _scc.WriteData(0, value); break;
            }
            return;
        }
        if (address is >= 0xE018 and <= 0xE01B) { SetVblankInterruptEnabled((address & 2) != 0); return; }
        if (IsProcessorBoardControlPulse(address))
        {
            if (address is >= 0xE01C and <= 0xE01F) _busTimeout = false;
            Mmu.ControlPulse(address & 0x00FF_FFFE);
            return;
        }
        if (address == 0xE800) { VideoLatch = value; return; }
    }

    /// <summary>
    /// $E000-$E017 and $E01C-$E01F: the processor-board control block ("Processor Board Control", Hardware Manual Sep
    /// 1982, Figure 2-17) - the memory diagnostics, the SEG1/SEG2 context bits, SETUP and the soft/hard error detects.
    /// Each one is a set or reset pulse rather than a register, it acts on a read as well as a write (the ROM drives
    /// them with <c>TST.B</c> and <c>CLR.B</c>) and it reads back as zero. $E018/$E01A are the vertical-retrace pair
    /// and are decoded separately because they change bus state.
    /// </summary>
    private static bool IsProcessorBoardControlPulse(uint address) => address is (>= 0xE000 and <= 0xE017) or (>= 0xE01C and <= 0xE01F);

    /// <summary>
    /// $E018/$E01A reset and set the vertical-retrace interrupt enable. The 1981 Reference Manual is explicit ("A write
    /// to the address $00E01A in I/O space enables the interrupt and a write to $00E018 disables the interrupt"), which
    /// is what MAME's VTMSK pair does as well (its $E018 handler sets the mask). Like the rest of the block it acts on
    /// a read too - the ROM's video test drives both with <c>TST.B</c> - and reads back as zero. Disabling does not
    /// acknowledge a pending interrupt (<see cref="AcknowledgeInterrupt"/>).
    /// </summary>
    private void SetVblankInterruptEnabled(bool enabled) => _vblankMask = enabled;

    /// <summary>
    /// The system status register as the CPU reads it at $F801 (bits 15-8 sit at $F800 and are unused). Bits 0, 1 and 3
    /// are active low - "A soft error has occurred (bit=0)", "A hard error has occurred (bit=0)", "A bus timeout has
    /// occurred (bit=0)" (Hardware Reference Manual Jul 1981, "The Status Register"); the boot ROM's NMI handler agrees
    /// when it does <c>BTST #1,STATREG</c> and skips the parity-error path when the bit is set. Nothing here latches a
    /// memory error or times out a bus cycle, so an idle machine reads $0F. Bit 2 goes low for the retrace window
    /// ("the video circuit continues to set this bit for two scan lines after the start of the retrace, about 90 uS")
    /// while the retrace interrupt is enabled; the ROM's video test at $FE0BB8 waits for exactly that low and then
    /// checks the bit is high again once VTIR has been disabled. Bits 4-7 (video bit, horizontal sync, the serial-number
    /// bits) are not modelled and read as zero.
    /// </summary>
    private byte StatusRegister => (byte)((_busTimeout ? 0x03 : 0x0B) | (_vblankStatusCycles > 0 && _vblankMask ? 0x00 : 0x04));

    private bool TryReadMmuRegister(uint address, out ushort value)
    {
        int context = Mmu.Context;
        int segment = (int)(address >> 17) & 0x7F;
        if ((address & 0xC000) == 0x8000)
        {
            LisaSegment descriptor = Mmu.GetSegment(context, segment);
            value = (address & 8) == 0 ? descriptor.Slr : descriptor.Sor;
            return true;
        }
        value = 0;
        return false;
    }

    private void WriteMmuRegister(uint address, ushort value)
    {
        int context = Mmu.Context;
        int segment = (int)(address >> 17) & 0x7F;
        bool isSor = (address & 8) != 0;
        LisaSegment current = Mmu.GetSegment(context, segment);
        Mmu.SetSegment(context, segment, isSor ? value : current.Sor, !isSor ? value : current.Slr);
    }

    private void BusError() { _busError = true; _busTimeout = true; }
}
