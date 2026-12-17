using System.Numerics;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaCustomSnapshot(ushort Dmacon, ushort Intena, ushort Intreq, ushort Adkcon, AmigaCopperSnapshot? Copper = null, ushort Mouse = 0, ushort PotGo = 0, AmigaBlitterSnapshot? Blitter = null, AmigaFloppySnapshot? Floppy = null, AmigaPaulaSnapshot? Paula = null, AmigaPaulaSerialSnapshot? PaulaSerial = null, bool JoystickPort1Active = false, ushort JoystickPort1 = 0, ushort JoystickPort2 = 0, int CurrentLineFreeBlitterSlots = AmigaCopper.LineClocks, int BlitterSlotRemainder = 0, long PendingCpuStallCycles = 0);

/// <summary>Partial OCS custom register block: interrupt/DMA control, Copper, Denise and DMA slot arbitration.</summary>
public sealed class AmigaCustomChips(AmigaDenise denise)
{
    public const int DmaSlotsPerLine = AmigaCopper.LineClocks;
    public const int CpuFreeDmaThreshold = DmaSlotsPerLine / 2;
    public const ushort DmaconOffset = 0x096;
    public const ushort IntenaOffset = 0x09A;
    public const ushort IntreqOffset = 0x09C;
    public const ushort AdkconOffset = 0x09E;
    private ushort _dmacon, _intena, _intreq, _adkcon;
    private byte _mouseX, _mouseY;
    private bool _joystickPort1Active;
    private ushort _joystickPort1, _joystickPort2;
    private ushort _potgo; // output enable and data bits of the four pot pins
    private int _currentLineFreeBlitterSlots = DmaSlotsPerLine;
    private int _blitterSlotRemainder;
    private long _lineBlitterCyclesConsumed;
    private long _pendingCpuStallCycles;
    public AmigaDenise Denise { get; } = denise ?? throw new ArgumentNullException(nameof(denise));
    public AmigaCopper Copper { get; } = new();
    public AmigaBlitter Blitter { get; } = new();
    public AmigaFloppy Floppy { get; } = new();
    public AmigaPaulaAudio Paula { get; } = new();
    public AmigaPaulaSerial PaulaSerial { get; } = new();
    public int InterruptLevel { get; private set; }
    public ushort Dmacon => _dmacon;
    public ushort Adkcon => _adkcon;
    public ushort Intena => _intena;
    public ushort Intreq => _intreq;
    public int LastLineBitplaneDmaSlots { get; private set; }
    public int LastLineSpriteDmaSlots { get; private set; }
    public int LastLineBlitterDmaSlots { get; private set; }
    public int LastLineDmaSlots { get; private set; }
    public int CurrentLineFreeBlitterSlots => _currentLineFreeBlitterSlots;
    public long FrameDmaSlots { get; private set; }
    public long LastFrameDmaSlots { get; private set; }
    public long FrameCpuStallCycles { get; private set; }
    public long LastFrameCpuStallCycles { get; private set; }
    public long PendingCpuStallCycles => _pendingCpuStallCycles;
    /// <summary>The beam for VPOSR and VHPOSR; null (no clock) reads as the top left corner.</summary>
    internal AmigaMachineClock? Beam { get; set; }
    /// <summary>Port 1 pin 9, read through POTGOR.</summary>
    public bool RightMouseButton { get; set; }
    /// <summary>The quadrature counters of the port 1 mouse; software takes the difference between two reads.</summary>
    public void MoveMouse(int deltaX, int deltaY) { _mouseX = unchecked((byte)(_mouseX + deltaX)); _mouseY = unchecked((byte)(_mouseY + deltaY)); }
    // OCS JOYxDAT decode: right=bit 1, left=bit 9, down=bit 0 XOR bit 1, up=bit 8 XOR bit 9 (Amiga Hardware Reference Manual, JOY0DAT/JOY1DAT).
    public void SetJoystickDirections(int port, bool up, bool down, bool left, bool right)
    {
        ushort data = (ushort)((right ? 0x0002 : 0) | (down ^ right ? 0x0001 : 0)
            | (left ? 0x0200 : 0) | (up ^ left ? 0x0100 : 0));
        if (port == 1) { _joystickPort1 = data; _joystickPort1Active = up || down || left || right; }
        else if (port == 2) _joystickPort2 = data;
        else throw new ArgumentOutOfRangeException(nameof(port));
    }

    public ushort ReadRegister(ushort offset) => offset switch
    {
        0x002 => (ushort)(_dmacon | (Blitter.Busy ? 0x4000 : 0) | (Blitter.Zero ? 0x2000 : 0)), // DMACONR: BBUSY, BZERO
        0x004 => (ushort)(((Beam?.Line ?? 0) >> 8) | ((Beam?.LongFrame ?? true) ? 0x8000 : 0)), // VPOSR: LOF, V8; PAL OCS Agnus id 0
        0x006 => (ushort)(((Beam?.Line ?? 0) << 8) | ((Beam?.LineCycleRemainder ?? 0) >> 1)), // VHPOSR: V7-V0, colour clock
        0x00A => _joystickPort1Active ? _joystickPort1 : (ushort)((_mouseY << 8) | _mouseX), // JOY0DAT
        0x00C => _joystickPort2,                                       // JOY1DAT
        0x016 => (ushort)((_potgo & 0xAA00) | (RightMouseButton ? 0x5100 : 0x5500)), // POTGOR: pins pulled up, low byte zero
        0x018 => PaulaSerial.ReadDataRegister(), // SERDATR
        0x01A => Floppy.ReadByteRegister(_dmacon), // DSKBYTR
        0x01C => _intena,
        0x01E => _intreq,
        0x010 => _adkcon,
        0x00E => Denise.ReadClxdat(),                                   // CLXDAT: collisions, cleared on read
        _ => 0xFFFF
    };
    public void WriteRegister(ushort offset, ushort value)
    {
        switch (offset)
        {
            case DmaconOffset: _dmacon = SetClear(_dmacon, (ushort)(value & ~0x6000)); Blitter.DmaChanged(_dmacon); Paula.SetControl(_dmacon, _adkcon); break; // BBUSY and BZERO are read only
            case IntenaOffset: _intena = SetClear(_intena, value); UpdateInterrupt(); break;
            case IntreqOffset: _intreq = SetClear(_intreq, value); if ((_intreq & 0x0800) == 0) PaulaSerial.AcknowledgeReceive(); UpdateInterrupt(); break;
            case AdkconOffset: _adkcon = SetClear(_adkcon, value); Paula.SetControl(_dmacon, _adkcon); PaulaSerial.SetBreakEnabled((_adkcon & 0x0800) != 0); break;
            case 0x034: _potgo = value; break; // POTGO
            case 0x030: PaulaSerial.WriteData(value); break; // SERDAT
            case 0x032: PaulaSerial.WritePeriod(value); break; // SERPER
            default:
                if (!Copper.WriteRegister(offset, value) && !Blitter.WriteRegister(offset, value, _dmacon) && !Floppy.WriteRegister(offset, value)) { Paula.WriteRegister(offset, value); Denise.WriteRegister(offset, value); }
                break;
        }
    }
    public void SetInterruptSource(int bit, bool active)
    {
        ushort mask = (ushort)(1 << bit);
        _intreq = active ? (ushort)(_intreq | mask) : (ushort)(_intreq & ~mask);
        UpdateInterrupt();
    }

    internal long ScaleBlitterCycles(long cycles)
    {
        if (cycles <= 0) return 0;
        if (_currentLineFreeBlitterSlots >= DmaSlotsPerLine)
        {
            _lineBlitterCyclesConsumed += cycles;
            return cycles;
        }
        if (_currentLineFreeBlitterSlots <= 0) return 0;
        long scaled = cycles * _currentLineFreeBlitterSlots + _blitterSlotRemainder;
        long effective = scaled / DmaSlotsPerLine;
        _blitterSlotRemainder = (int)(scaled % DmaSlotsPerLine);
        _lineBlitterCyclesConsumed += effective;
        return effective;
    }

    internal void AccountScanlineDma(int bitplaneSlots, int spriteSlots, int copperSlots, bool endOfFrame)
    {
        int audioSlots = (_dmacon & 0x0200) != 0 ? BitOperations.PopCount((uint)(_dmacon & 0x000F)) : 0;
        int diskSlots = (_dmacon & 0x0210) == 0x0210 && Floppy.DmaActive ? 3 : 0;
        int nonBlitter = Math.Min(DmaSlotsPerLine, bitplaneSlots + spriteSlots + copperSlots + audioSlots + diskSlots);
        int freeForBlitter = Math.Max(0, DmaSlotsPerLine - nonBlitter);
        int blitterSlots = Blitter.Busy || _lineBlitterCyclesConsumed > 0
            ? Math.Min(freeForBlitter, (int)((_lineBlitterCyclesConsumed + 1) / 2))
            : 0;
        _lineBlitterCyclesConsumed = 0;
        int totalSlots = Math.Min(DmaSlotsPerLine, nonBlitter + blitterSlots);
        int cpuContendingSlots = (_dmacon & 0x0400) != 0 ? totalSlots : nonBlitter;
        int cpuStallSlots = Math.Clamp(cpuContendingSlots - CpuFreeDmaThreshold, 0, CpuFreeDmaThreshold);
        int cpuStallCycles = cpuStallSlots * 2;
        _pendingCpuStallCycles += cpuStallCycles;
        FrameCpuStallCycles += cpuStallCycles;
        LastLineBitplaneDmaSlots = bitplaneSlots;
        LastLineSpriteDmaSlots = spriteSlots;
        LastLineBlitterDmaSlots = blitterSlots;
        LastLineDmaSlots = totalSlots;
        FrameDmaSlots += totalSlots;
        _currentLineFreeBlitterSlots = freeForBlitter;
        if (endOfFrame)
        {
            LastFrameDmaSlots = FrameDmaSlots;
            FrameDmaSlots = 0;
            LastFrameCpuStallCycles = FrameCpuStallCycles;
            FrameCpuStallCycles = 0;
        }
    }

    internal long TakeCpuStallCycles()
    {
        long stalls = _pendingCpuStallCycles;
        _pendingCpuStallCycles = 0;
        return stalls;
    }

    public AmigaCustomSnapshot Capture() => new(_dmacon, _intena, _intreq, _adkcon, Copper.Capture(), (ushort)((_mouseY << 8) | _mouseX), _potgo, Blitter.Capture(), Floppy.Capture(), Paula.Capture(), PaulaSerial.Capture(), _joystickPort1Active, _joystickPort1, _joystickPort2, _currentLineFreeBlitterSlots, _blitterSlotRemainder, _pendingCpuStallCycles);
    public void Restore(AmigaCustomSnapshot s) { _dmacon=s.Dmacon; _intena=s.Intena; _intreq=s.Intreq; _adkcon=s.Adkcon; _mouseX=(byte)s.Mouse; _mouseY=(byte)(s.Mouse >> 8); _potgo=s.PotGo; _joystickPort1Active=s.JoystickPort1Active; _joystickPort1=s.JoystickPort1; _joystickPort2=s.JoystickPort2; _currentLineFreeBlitterSlots=Math.Clamp(s.CurrentLineFreeBlitterSlots, 0, DmaSlotsPerLine); _blitterSlotRemainder=Math.Clamp(s.BlitterSlotRemainder, 0, DmaSlotsPerLine - 1); _pendingCpuStallCycles=s.PendingCpuStallCycles; _lineBlitterCyclesConsumed=0; if (s.Copper is null) Copper.Reset(); else Copper.Restore(s.Copper); if (s.Blitter is null) Blitter.Reset(); else Blitter.Restore(s.Blitter); if (s.Floppy is null) Floppy.Reset(); else Floppy.Restore(s.Floppy); if (s.Paula is null) Paula.Reset(); else Paula.Restore(s.Paula); if (s.PaulaSerial is null) PaulaSerial.Reset(); else PaulaSerial.Restore(s.PaulaSerial); Paula.SetControl(_dmacon, _adkcon); PaulaSerial.SetBreakEnabled((_adkcon & 0x0800) != 0); UpdateInterrupt(); }
    public void Reset() { _dmacon=_intena=_intreq=_adkcon=0; InterruptLevel=0; _mouseX=_mouseY=0; _potgo=0; RightMouseButton=false; _currentLineFreeBlitterSlots=DmaSlotsPerLine; _blitterSlotRemainder=0; _lineBlitterCyclesConsumed=0; _pendingCpuStallCycles=0; LastLineBitplaneDmaSlots=0; LastLineSpriteDmaSlots=0; LastLineBlitterDmaSlots=0; LastLineDmaSlots=0; FrameDmaSlots=0; LastFrameDmaSlots=0; FrameCpuStallCycles=0; LastFrameCpuStallCycles=0; Copper.Reset(); Blitter.Reset(); Floppy.Reset(); Paula.Reset(); PaulaSerial.Reset(); }
    private static ushort SetClear(ushort current, ushort value) => (value & 0x8000) != 0
        ? (ushort)(current | (value & 0x7FFF)) : (ushort)(current & ~(value & 0x7FFF));
    private void UpdateInterrupt()
    {
        InterruptLevel = 0;
        if ((_intena & 0x4000) == 0) return;
        ushort active = (ushort)(_intena & _intreq & 0x3FFF);
        if ((active & 0x2000) != 0) InterruptLevel = 6; // EXTER
        else if ((active & 0x1800) != 0) InterruptLevel = 5; // RBF / DSKSYN
        else if ((active & 0x0780) != 0) InterruptLevel = 4; // AUD0-AUD3
        else if ((active & 0x0070) != 0) InterruptLevel = 3; // COPER / VERTB / BLIT
        else if ((active & 0x0008) != 0) InterruptLevel = 2; // PORTS
        else if ((active & 0x0007) != 0) InterruptLevel = 1;
    }
}
