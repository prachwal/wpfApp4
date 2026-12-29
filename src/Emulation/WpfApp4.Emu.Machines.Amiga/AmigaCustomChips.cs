using System.Numerics;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaCustomSnapshot(ushort Dmacon, ushort Intena, ushort Intreq, ushort Adkcon, AmigaCopperSnapshot? Copper = null, ushort Mouse = 0, ushort PotGo = 0, AmigaBlitterSnapshot? Blitter = null, AmigaFloppySnapshot? Floppy = null, AmigaPaulaSnapshot? Paula = null, AmigaPaulaSerialSnapshot? PaulaSerial = null, bool JoystickPort1Active = false, ushort JoystickPort1 = 0, ushort JoystickPort2 = 0, int CurrentLineFreeBlitterSlots = AmigaDmaScheduler.SlotsPerLine - AmigaDmaScheduler.RefreshSlotCount, int BlitterSlotRemainder = 0, long PendingCpuStallCycles = 0, ushort Pot0Dat = 0, ushort Pot1Dat = 0, int LastLineBitplaneDmaSlots = 0, int LastLineSpriteDmaSlots = 0, int LastLineCopperDmaSlots = 0, int LastLineDiskDmaSlots = 0, int LastLineAudioDmaSlots = 0, bool IsEcs = false, ushort Beamcon0 = 0, byte JoystickPort1Buttons = 0, byte JoystickPort2Buttons = 0, AmigaChipset? Chipset = null);

/// <summary>Partial OCS custom register block: interrupt/DMA control, Copper, Denise and DMA slot arbitration.</summary>
public sealed class AmigaCustomChips(AmigaDenise denise)
{
    public const int DmaSlotsPerLine = AmigaCopper.LineClocks;
    public const int CpuFreeDmaThreshold = DmaSlotsPerLine / 2;
    public const ushort DmaconOffset = 0x096;
    public const ushort IntenaOffset = 0x09A;
    public const ushort IntreqOffset = 0x09C;
    public const ushort AdkconOffset = 0x09E;
    private ushort _dmacon, _intena, _intreq, _adkcon, _externalIrqMask;
    private byte _mouseX, _mouseY;
    private bool _joystickPort1Active;
    private AmigaChipset _chipset;
    private ushort _joystickPort1, _joystickPort2, _beamcon0;
    private byte _joystickPort1Buttons, _joystickPort2Buttons; // bit 0 = fire2 (pin 9), bit 1 = fire3 (pin 5)
    private ushort _potgo, _pot0dat, _pot1dat; // output enable/data bits and pot counters
    private int _currentLineFreeBlitterSlots = DmaSlotsPerLine - AmigaDmaScheduler.RefreshSlotCount;
    private int _blitterSlotRemainder;
    private long _lineBlitterCyclesConsumed;
    private long _pendingCpuStallCycles;
    private int _lineCpuStallUsed;
    private bool _blitterStartedThisStep;
    private bool _cpuBusSeen;
    private bool _cpuRequestedChipBus;
    public AmigaDenise Denise { get; } = denise ?? throw new ArgumentNullException(nameof(denise));
    public AmigaCopper Copper { get; } = new();
    public AmigaBlitter Blitter { get; } = new();
    public AmigaFloppy Floppy { get; } = new();
    public AmigaPaulaAudio Paula { get; } = new();
    public AmigaPaulaSerial PaulaSerial { get; } = new();
    internal AmigaDmaScheduler DmaScheduler { get; } = new();
    public int InterruptLevel { get; private set; }
    public ushort Dmacon => _dmacon;
    public ushort Adkcon => _adkcon;
    public ushort Intena => _intena;
    public ushort Intreq => _intreq;
    public int LastLineRefreshDmaSlots { get; private set; }
    public int LastLineDiskDmaSlots { get; private set; }
    public int LastLineAudioDmaSlots { get; private set; }
    public int LastLineBitplaneDmaSlots { get; private set; }
    public int LastLineSpriteDmaSlots { get; private set; }
    public int LastLineCopperDmaSlots { get; private set; }
    public int LastLineBlitterDmaSlots { get; private set; }
    public int LastLineDmaSlots { get; private set; }
    public int CurrentLineFreeBlitterSlots => _currentLineFreeBlitterSlots;
    public long FrameDmaSlots { get; private set; }
    public long LastFrameDmaSlots { get; private set; }
    public long FrameCpuStallCycles { get; private set; }
    public long LastFrameCpuStallCycles { get; private set; }
    public long PendingCpuStallCycles => _pendingCpuStallCycles;
    public AmigaDmaSlotOwner GetDmaSlotOwner(int slot) => DmaScheduler.GetSlotOwner(slot);
    /// <summary>The beam for VPOSR and VHPOSR; null (no clock) reads as the top left corner.</summary>
    internal AmigaMachineClock? Beam { get; set; }
    public AmigaChipset Chipset
    {
        get => _chipset;
        internal set { _chipset = value; Blitter.IsEcs = value >= AmigaChipset.Ecs; Denise.IsEcs = value >= AmigaChipset.Ecs; Denise.IsAga = value == AmigaChipset.Aga; }
    }
    public bool IsEcs
    {
        get => _chipset >= AmigaChipset.Ecs;
        internal set => Chipset = value ? (_chipset == AmigaChipset.Aga ? AmigaChipset.Aga : AmigaChipset.Ecs) : AmigaChipset.Ocs;
    }
    public bool IsAga => _chipset == AmigaChipset.Aga;
    public ushort Beamcon0 => _beamcon0;
    /// <summary>Port 1 pin 9, read through POTGOR.</summary>
    public bool RightMouseButton { get; set; }
    /// <summary>The quadrature counters of the port 1 mouse; software takes the difference between two reads.</summary>
    public void MoveMouse(int deltaX, int deltaY) { _mouseX = unchecked((byte)(_mouseX + deltaX)); _mouseY = unchecked((byte)(_mouseY + deltaY)); }
    // OCS JOYxDAT decode: right=bit 1, left=bit 9, down=bit 0 XOR bit 1, up=bit 8 XOR bit 9 (Amiga Hardware Reference Manual, JOY0DAT/JOY1DAT).
    public void SetJoystickDirections(int port, bool up, bool down, bool left, bool right)
    {
        ushort data = (ushort)((right ? 0x0002 : 0) | (down ^ right ? 0x0001 : 0)
            | (left ? 0x0200 : 0) | (up ^ left ? 0x0100 : 0));
        if (port == 1) { _joystickPort1 = data; _joystickPort1Active = up || down || left || right || _joystickPort1Buttons != 0; }
        else if (port == 2) _joystickPort2 = data;
        else throw new ArgumentOutOfRangeException(nameof(port));
    }

    public void SetJoystickExtraButtons(int port, bool fire2, bool fire3)
    {
        byte mask = (byte)((fire2 ? 1 : 0) | (fire3 ? 2 : 0));
        if (port == 1) { _joystickPort1Buttons = mask; if (mask != 0) _joystickPort1Active = true; }
        else if (port == 2) _joystickPort2Buttons = mask;
        else throw new ArgumentOutOfRangeException(nameof(port));
    }

    public ushort ReadRegister(ushort offset) => offset switch
    {
        0x002 => (ushort)(_dmacon | (Blitter.Busy ? 0x4000 : 0) | (Blitter.Zero ? 0x2000 : 0)), // DMACONR: BBUSY, BZERO
        0x004 => (ushort)(((Beam?.Line ?? 0) >> 8) | ((Beam?.LongFrame ?? true) ? 0x8000 : 0) | (_chipset switch { AmigaChipset.Aga => 0x2300, AmigaChipset.Ecs => 0x2000, _ => 0 })), // VPOSR: LOF, Agnus/Alice ID (0x23 = Alice PAL, 0x20 = ECS PAL 8375), V8
        0x006 => (ushort)(((Beam?.Line ?? 0) << 8) | ((Beam?.LineCycleRemainder ?? 0) >> 1)), // VHPOSR: V7-V0, colour clock
        0x00A => _joystickPort1Active ? _joystickPort1 : (ushort)((_mouseY << 8) | _mouseX), // JOY0DAT
        0x00C => _joystickPort2,                                       // JOY1DAT
        0x012 => _pot0dat,                                              // POT0DAT
        0x014 => _pot1dat,                                              // POT1DAT
        0x016 => ReadPotGor(),                                          // POTGOR: pins pulled up unless pulled low by button/mouse/POTGO
        0x018 => PaulaSerial.ReadDataRegister(), // SERDATR
        0x01A => Floppy.ReadByteRegister(_dmacon), // DSKBYTR
        0x01C => _intena,
        0x01E => _intreq,
        0x010 => _adkcon,
        0x00E => Denise.ReadClxdat(),                                   // CLXDAT: collisions, cleared on read
        0x07C => _chipset switch { AmigaChipset.Aga => (ushort)0x00F8, AmigaChipset.Ecs => (ushort)0x00FC, _ => (ushort)0xFFFF }, // DENISEID: 0xF8 = Lisa AGA, 0xFC = Super Denise ECS 8373
        _ => 0xFFFF
    };
    public void WriteRegister(ushort offset, ushort value)
    {
        switch (offset)
        {
            case DmaconOffset: _dmacon = SetClear(_dmacon, (ushort)(value & ~0x6000)); Blitter.DmaChanged(_dmacon); Paula.SetControl(_dmacon, _adkcon); break; // BBUSY and BZERO are read only
            case IntenaOffset: _intena = SetClear(_intena, value); UpdateInterrupt(); break;
            case IntreqOffset:
                _intreq = (ushort)(SetClear(_intreq, value) | _externalIrqMask);
                if ((_intreq & 0x0800) == 0) PaulaSerial.AcknowledgeReceive();
                UpdateInterrupt();
                break;
            case AdkconOffset: _adkcon = SetClear(_adkcon, value); Paula.SetControl(_dmacon, _adkcon); PaulaSerial.SetBreakEnabled((_adkcon & 0x0800) != 0); break;
            case 0x02A: Beam?.SetLongFrame((value & 0x8000) != 0); break; // VPOSW: LOF
            case 0x034:
                _potgo = value;
                if ((value & 0x0001) != 0) { _pot0dat = 0; _pot1dat = 0; }
                break; // POTGO
            case 0x030: PaulaSerial.WriteData(value); break; // SERDAT
            case 0x032: PaulaSerial.WritePeriod(value); break; // SERPER
            case 0x1DC: if (IsEcs) _beamcon0 = value; break; // BEAMCON0 (ECS/AGA)
            default:
                if (!Copper.WriteRegister(offset, value) && !Blitter.WriteRegister(offset, value, _dmacon) && !Floppy.WriteRegister(offset, value)) { Paula.WriteRegister(offset, value); Denise.WriteRegister(offset, value); }
                else if (offset is 0x058 or 0x05E) _blitterStartedThisStep = true;
                break;
        }
    }
    public void SetInterruptSource(int bit, bool active)
    {
        ushort mask = (ushort)(1 << bit);
        if (bit is 3 or 13)
            _externalIrqMask = active ? (ushort)(_externalIrqMask | mask) : (ushort)(_externalIrqMask & ~mask);
        _intreq = active ? (ushort)(_intreq | mask) : (ushort)(_intreq & ~mask);
        UpdateInterrupt();
    }

    internal long ConsumeBlitterCycles(int lineStartTick, long cycles, long maxBlitterCycles)
    {
        if (cycles <= 0 || maxBlitterCycles <= 0) return 0;
        int endTick = (int)Math.Min(AmigaProfile.CpuCyclesPerLine, lineStartTick + cycles);
        // Under BLTPRI=0 Agnus only yields every 4th slot after 3 consecutive Blitter bus cycles
        // when the CPU is actually contending for the Chip bus; half-bandwidth blits also never hit 3 consecutive bus cycles.
        bool cpuContending = !_cpuBusSeen || _cpuRequestedChipBus;
        bool fullBlitterRate = (_dmacon & 0x0400) != 0 || Blitter.UsesHalfBusBandwidth || !cpuContending;
        long available = DmaScheduler.CountAvailableBlitterCycles(lineStartTick, endTick, fullBlitterRate);
        long consumed = Math.Min(available, maxBlitterCycles);
        _lineBlitterCyclesConsumed += consumed;
        return consumed;
    }

    internal long ScaleBlitterCycles(long cycles)
    {
        if (cycles <= 0) return 0;
        int allowedSlots = (_dmacon & 0x0400) != 0
            ? _currentLineFreeBlitterSlots
            : _currentLineFreeBlitterSlots - (_currentLineFreeBlitterSlots >> 2);
        if (allowedSlots <= 0) return 0;
        long scaled = cycles * allowedSlots + _blitterSlotRemainder;
        long effective = scaled / DmaSlotsPerLine;
        _blitterSlotRemainder = (int)(scaled % DmaSlotsPerLine);
        _lineBlitterCyclesConsumed += effective;
        return effective;
    }

    internal void AccountScanlineDma(int bitplaneSlots, int spriteSlots, int copperSlots, bool endOfFrame)
    {
        byte activeAudioMask = Paula.TryConsumeLineAudioDmaMask(out byte paulaMask) ? paulaMask : (byte)0x0F;
        DmaScheduler.UpdateSchedule(_dmacon, Floppy.DmaActive, spriteSlots, bitplaneSlots, copperSlots, Denise.FetchStartSlot, Denise.FetchWordsLores, activeAudioMask);
        bool cpuContending = !_cpuBusSeen || _cpuRequestedChipBus;
        bool fullBlitterRate = (_dmacon & 0x0400) != 0 || Blitter.UsesHalfBusBandwidth || !cpuContending;
        int freeForBlitter = DmaScheduler.FreeSlots;
        int maxBlitterSlots = fullBlitterRate ? freeForBlitter : DmaScheduler.MaxBlitterSlotsPriority0;
        int blitterSlots = _lineBlitterCyclesConsumed > 0
            ? Math.Min(maxBlitterSlots, (int)((_lineBlitterCyclesConsumed + 1) / 2))
            : 0;
        _lineBlitterCyclesConsumed = 0;
        int nonBlitter = DmaScheduler.NonBlitterDmaSlots;
        int totalSlots = Math.Min(DmaSlotsPerLine, nonBlitter + blitterSlots);
        int cpuStallSlots = Math.Clamp(totalSlots - CpuFreeDmaThreshold, 0, CpuFreeDmaThreshold);
        int cpuStallCycles = cpuStallSlots * 2;
        _pendingCpuStallCycles += cpuStallCycles;
        FrameCpuStallCycles += IsAga ? _lineCpuStallUsed : cpuStallCycles;
        LastLineRefreshDmaSlots = DmaScheduler.RefreshDmaSlots;
        LastLineDiskDmaSlots = DmaScheduler.DiskDmaSlots;
        LastLineAudioDmaSlots = DmaScheduler.AudioDmaSlots;
        LastLineBitplaneDmaSlots = DmaScheduler.BitplaneDmaSlots;
        LastLineSpriteDmaSlots = DmaScheduler.SpriteDmaSlots;
        LastLineCopperDmaSlots = DmaScheduler.CopperDmaSlots;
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
        _blitterStartedThisStep = false;
        _lineCpuStallUsed = 0;
        _cpuRequestedChipBus = false;
    }

    internal void OnCopperVideoWrite(ReadOnlySpan<byte> chipRam, int copperHorizontal) =>
        Denise.FlushForCopperWrite(chipRam, copperHorizontal, (_dmacon & 0x0300) == 0x0300);

    internal int AdvanceCopperHorizontal(int line, int horizontal, int evenSlotsNeeded) =>
        Denise.AdvanceCopperHorizontal(line, horizontal, evenSlotsNeeded, (_dmacon & 0x0300) == 0x0300);

    internal long TakeCpuStallCycles()
    {
        long stalls = _pendingCpuStallCycles;
        _pendingCpuStallCycles = 0;
        return stalls;
    }

    internal long TakeChipBusStallCycles(int chipBusAccessCount, long cpuCycles)
    {
        bool startedThisStep = _blitterStartedThisStep;
        _blitterStartedThisStep = false;
        _pendingCpuStallCycles = 0;
        _cpuBusSeen = true;
        if (chipBusAccessCount <= 0) return 0;
        _cpuRequestedChipBus = true;
        bool blitterActive = !startedThisStep && Blitter.Busy && (_dmacon & 0x0240) == 0x0240;
        if (!DmaScheduler.HasEvenSlotContention && !blitterActive) return 0;
        bool bltPri = (_dmacon & 0x0400) != 0;
        bool bltHalf = Blitter.UsesHalfBusBandwidth;
        // Cap per-scanline CPU stalls to the physical DMA contention budget of the scanline.
        int lineBudget = IsAga
            ? DmaScheduler.NonBlitterDmaSlots * 2
            : DmaScheduler.ContestedEvenSlots * 4;
        if (blitterActive)
        {
            int blitSlots = (int)Math.Min(DmaScheduler.FreeSlots, (Blitter.Remaining + 1) >> 1);
            lineBudget += bltPri && !bltHalf ? blitSlots * 2 : blitSlots;
        }
        lineBudget = Math.Min(lineBudget, AmigaProfile.CpuCyclesPerLine - 4);
        int remainingBudget = lineBudget - _lineCpuStallUsed;
        if (remainingBudget <= 0) return 0;
        int startLineCycle = Beam?.LineCycleRemainder ?? 0;
        int stall = DmaScheduler.CalculateCpuChipBusStallCycles(startLineCycle, cpuCycles, chipBusAccessCount, blitterActive, bltPri, Blitter.Remaining, bltHalf, anyFreeSlot: IsAga);
        int applied = Math.Min(stall, remainingBudget);
        _lineCpuStallUsed += applied;
        return applied;
    }

    public AmigaCustomSnapshot Capture() => new(_dmacon, _intena, _intreq, _adkcon, Copper.Capture(), (ushort)((_mouseY << 8) | _mouseX), _potgo, Blitter.Capture(), Floppy.Capture(), Paula.Capture(), PaulaSerial.Capture(), _joystickPort1Active, _joystickPort1, _joystickPort2, _currentLineFreeBlitterSlots, _blitterSlotRemainder, _pendingCpuStallCycles, _pot0dat, _pot1dat, LastLineBitplaneDmaSlots, LastLineSpriteDmaSlots, LastLineCopperDmaSlots, LastLineDiskDmaSlots, LastLineAudioDmaSlots, IsEcs, _beamcon0, _joystickPort1Buttons, _joystickPort2Buttons, _chipset);
    public void Restore(AmigaCustomSnapshot s)
    {
        _dmacon = s.Dmacon; _intena = s.Intena; _intreq = s.Intreq; _adkcon = s.Adkcon;
        _mouseX = (byte)s.Mouse; _mouseY = (byte)(s.Mouse >> 8); _potgo = s.PotGo; _pot0dat = s.Pot0Dat; _pot1dat = s.Pot1Dat;
        _joystickPort1Active = s.JoystickPort1Active; _joystickPort1 = s.JoystickPort1; _joystickPort2 = s.JoystickPort2;
        _joystickPort1Buttons = s.JoystickPort1Buttons; _joystickPort2Buttons = s.JoystickPort2Buttons;
        _beamcon0 = s.Beamcon0; Chipset = s.Chipset ?? (s.IsEcs ? AmigaChipset.Ecs : AmigaChipset.Ocs);
        _currentLineFreeBlitterSlots = Math.Clamp(s.CurrentLineFreeBlitterSlots, 0, DmaSlotsPerLine);
        _blitterSlotRemainder = Math.Clamp(s.BlitterSlotRemainder, 0, DmaSlotsPerLine - 1);
        _pendingCpuStallCycles = s.PendingCpuStallCycles;
        _lineBlitterCyclesConsumed = 0;
        _lineCpuStallUsed = 0;
        _blitterStartedThisStep = false;
        _cpuBusSeen = false;
        _cpuRequestedChipBus = false;
        if (s.Copper is null) Copper.Reset(); else Copper.Restore(s.Copper);
        if (s.Blitter is null) Blitter.Reset(); else Blitter.Restore(s.Blitter);
        if (s.Floppy is null) Floppy.Reset(); else Floppy.Restore(s.Floppy);
        if (s.Paula is null) Paula.Reset(); else Paula.Restore(s.Paula);
        if (s.PaulaSerial is null) PaulaSerial.Reset(); else PaulaSerial.Restore(s.PaulaSerial);
        Paula.SetControl(_dmacon, _adkcon);
        PaulaSerial.SetBreakEnabled((_adkcon & 0x0800) != 0);
        LastLineRefreshDmaSlots = AmigaDmaScheduler.RefreshSlotCount;
        LastLineDiskDmaSlots = s.LastLineDiskDmaSlots;
        LastLineAudioDmaSlots = s.LastLineAudioDmaSlots;
        LastLineBitplaneDmaSlots = s.LastLineBitplaneDmaSlots;
        LastLineSpriteDmaSlots = s.LastLineSpriteDmaSlots;
        LastLineCopperDmaSlots = s.LastLineCopperDmaSlots;
        DmaScheduler.UpdateSchedule(_dmacon, Floppy.DmaActive, s.LastLineSpriteDmaSlots, s.LastLineBitplaneDmaSlots, s.LastLineCopperDmaSlots, Denise.FetchStartSlot, Denise.FetchWordsLores);
        if (s.LastLineBitplaneDmaSlots == 0 && s.LastLineSpriteDmaSlots == 0 && s.LastLineCopperDmaSlots == 0 && s.LastLineDiskDmaSlots == 0 && s.LastLineAudioDmaSlots == 0 && s.CurrentLineFreeBlitterSlots >= DmaSlotsPerLine)
            _currentLineFreeBlitterSlots = DmaScheduler.FreeSlots;
        UpdateInterrupt();
    }
    public void Reset() { _dmacon=_intena=_intreq=_adkcon=_externalIrqMask=0; InterruptLevel=0; _mouseX=_mouseY=0; _potgo=0; _pot0dat=0; _pot1dat=0; _beamcon0=IsEcs ? (ushort)0x0020 : (ushort)0; _joystickPort1Buttons=_joystickPort2Buttons=0; RightMouseButton=false; DmaScheduler.Reset(); _currentLineFreeBlitterSlots=DmaScheduler.FreeSlots; _blitterSlotRemainder=0; _lineBlitterCyclesConsumed=0; _pendingCpuStallCycles=0; _lineCpuStallUsed=0; _blitterStartedThisStep=false; _cpuBusSeen=false; _cpuRequestedChipBus=false; LastLineRefreshDmaSlots=AmigaDmaScheduler.RefreshSlotCount; LastLineDiskDmaSlots=0; LastLineAudioDmaSlots=0; LastLineBitplaneDmaSlots=0; LastLineSpriteDmaSlots=0; LastLineCopperDmaSlots=0; LastLineBlitterDmaSlots=0; LastLineDmaSlots=0; FrameDmaSlots=0; LastFrameDmaSlots=0; FrameCpuStallCycles=0; LastFrameCpuStallCycles=0; Copper.Reset(); Blitter.Reset(); Floppy.Reset(); Paula.Reset(); PaulaSerial.Reset(); }
    // POTGOR bits: 14=DATRY (P2 pin9/fire2), 12=DATRX (P2 pin5/fire3), 10=DATLY (P1 pin9/RMB/fire2), 8=DATLX (P1 pin5/fire3).
    // Even bits (15,13,11,9) in POTGO are output enables; when enabled, POTGOR mirrors POTGO's corresponding data bit.
    private ushort ReadPotGor()
    {
        ushort inputs = 0x5500;
        if ((_joystickPort1Buttons & 2) != 0) inputs &= 0xFEFF; // bit 8: Port 1 pin 5 (Fire3)
        if (RightMouseButton || (_joystickPort1Buttons & 1) != 0) inputs &= 0xFBFF; // bit 10: Port 1 pin 9 (RMB / Fire2)
        if ((_joystickPort2Buttons & 2) != 0) inputs &= 0xEFFF; // bit 12: Port 2 pin 5 (Fire3)
        if ((_joystickPort2Buttons & 1) != 0) inputs &= 0xBFFF; // bit 14: Port 2 pin 9 (Fire2)

        ushort outMask = (ushort)((_potgo & 0xAA00) >> 1);
        ushort outVals = (ushort)(_potgo & 0x5500);
        ushort driven = (ushort)((inputs & ~outMask) | (outVals & outMask));
        return (ushort)((_potgo & 0xAA00) | (driven & inputs));
    }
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
