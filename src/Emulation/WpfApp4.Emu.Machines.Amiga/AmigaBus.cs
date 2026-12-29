using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaBusSnapshot(byte[] ChipRam, byte[] SlowRam, AmigaCia8520Snapshot CiaA,
    AmigaCia8520Snapshot CiaB, AmigaCustomSnapshot Custom, AmigaKeyboardSnapshot? Keyboard = null,
    bool JoystickPort1Fire = false, bool JoystickPort2Fire = false, AmigaRtcSnapshot? Rtc = null,
    byte[]? FastRam = null, AmigaAutoconfigSnapshot? Autoconfig = null, AmigaPcmciaSnapshot? Pcmcia = null,
    byte[]? FastRam32 = null, AmigaZorro3AutoconfigSnapshot? Z3Autoconfig = null,
    AmigaRamseyAndGarySnapshot? RamseyAndGary = null, AmigaWd33c93ScsiSnapshot? Scsi = null);

/// <summary>
/// Amiga 500 OCS PAL bus with the address decoding Gary does (Hardware Reference Manual, appendix D): chip RAM repeats
/// through $000000-$1FFFFF with the Kickstart over it while OVL is set, the CIAs answer across $A00000-$BFFFFF, the
/// custom chips show through $C00000-$DFFFFF where nothing else does, and an empty autoconfig space reads $FF.
/// </summary>
public sealed class AmigaBus : IM68k32BitBus, ICpuStallSource
{
    public const uint AddressMask = 0x00FF_FFFF;
    public const uint ChipRamStart = 0x000000;
    public const uint SlowRamStart = 0xC00000;
    public const uint CustomStart = 0xDFF000;
    public const uint CiaBStart = 0xBFD000;
    public const uint CiaAStart = 0xBFE000;
    public const uint RtcStart = 0xDC0000;
    public const uint RtcEnd = 0xDD0000;
    private const uint ChipSpaceEnd = 0x200000, CiaSpaceStart = 0xA00000, ChipsetEnd = 0xE00000, RomStart = 0xF80000;
    private bool _leftButton;
    private bool _joystickPort1Fire, _joystickPort2Fire;
    private readonly byte[] _rom;
    private readonly byte[] _chipRam;
    private readonly uint _chipRamMask;
    private readonly byte[] _slowRam;
    private const uint MotherboardFastRamEnd = 0x0800_0000u;
    private readonly byte[] _fastRam;
    private readonly byte[] _fastRam32;
    private readonly uint _mbFastRamStart;
    private readonly AmigaAutoconfig? _autoconfig;
    private readonly AmigaZorro3Autoconfig? _z3Autoconfig;
    private readonly AmigaRamseyAndGary? _ramseyAndGary;
    private readonly AmigaWd33c93Scsi? _scsi;
    private readonly AmigaA2091Card? _a2091;
    private readonly AmigaA2065Card? _a2065;
    private readonly AmigaPicasso2Card? _picasso2;
    private readonly AmigaPicasso4Card? _picasso4;
    private readonly bool _has32BitAddressBus;
    private readonly uint _effectiveAddressMask;
    private readonly AmigaGayleIde? _ide;
    private readonly bool _hasA4000Ide;
    private readonly AmigaPcmciaSlot? _pcmcia;
    private readonly AmigaRtc? _rtc;
    private bool _busError;
    private int _chipBusAccessCount;
    private readonly int _clockMultiplier;
    private readonly bool _has32BitChipBus;

    public AmigaBus(byte[] rom, AmigaProfile profile, AmigaCustomChips custom, AmigaCia8520 ciaA, AmigaCia8520 ciaB,
        AmigaMemoryConfiguration? memory = null, byte[]? a2091Rom = null)
    {
        ArgumentNullException.ThrowIfNull(rom); ArgumentNullException.ThrowIfNull(profile);
        Custom = custom ?? throw new ArgumentNullException(nameof(custom)); CiaA = ciaA ?? throw new ArgumentNullException(nameof(ciaA)); CiaB = ciaB ?? throw new ArgumentNullException(nameof(ciaB));
        if (rom.Length is not (256 * 1024 or 512 * 1024)) throw new ArgumentException("Kickstart ROM must be 256 or 512 KiB.", nameof(rom));
        profile.ResolveMemory(memory, out int chipRamBytes, out int slowRamBytes, out bool hasRtc, out AmigaZorroFastRamSize fastRamSize, out AmigaPcmciaCard pcmciaCard);
        if (chipRamBytes is not (512 * 1024 or 1024 * 1024 or 2048 * 1024)) throw new ArgumentOutOfRangeException(nameof(profile));
        if (slowRamBytes is not (0 or 512 * 1024 or 1024 * 1024)) throw new ArgumentOutOfRangeException(nameof(profile));
        _rom = rom.ToArray();
        _chipRam = new byte[chipRamBytes];
        _chipRamMask = (uint)(_chipRam.Length - 1);
        _slowRam = new byte[slowRamBytes];
        _fastRam = fastRamSize == AmigaZorroFastRamSize.None ? [] : new byte[(int)fastRamSize];
        _autoconfig = fastRamSize == AmigaZorroFastRamSize.None ? null : new AmigaAutoconfig(fastRamSize);
        _has32BitAddressBus = profile.CpuModel >= M68kCpuModel.Mc68ec030;
        _effectiveAddressMask = _has32BitAddressBus ? 0xFFFF_FFFFu : AddressMask;
        _fastRam32 = _has32BitAddressBus && profile.FastRam32Bytes > 0 ? new byte[profile.FastRam32Bytes] : [];
        if (profile.HasRamsey)
        {
            _ramseyAndGary = new AmigaRamseyAndGary(_fastRam32.Length);
            _mbFastRamStart = _fastRam32.Length > 0 ? MotherboardFastRamEnd - (uint)_fastRam32.Length : 0u;
            _z3Autoconfig = null;
        }
        else
        {
            _z3Autoconfig = _fastRam32.Length > 0 ? new AmigaZorro3Autoconfig((uint)_fastRam32.Length) : null;
        }
        _ide = profile.HasIde ? new AmigaGayleIde() : null;
        _hasA4000Ide = profile.HasRamsey && profile.HasIde;
        _scsi = profile.HasScsi ? new AmigaWd33c93Scsi() : null;
        _scsi?.AttachDmaBus(ReadDmaByte, WriteDmaByte);
        _a2091 = profile.HasA2091 && a2091Rom is { Length: > 0 } ? new AmigaA2091Card(a2091Rom) : null;
        _a2091?.Scsi.AttachDmaBus(ReadDmaByte, WriteDmaByte);
        _a2065 = profile.HasA2065 ? new AmigaA2065Card() : null;
        _picasso2 = profile.HasPicasso2 ? new AmigaPicasso2Card() : null;
        _picasso4 = profile.HasPicasso4 ? new AmigaPicasso4Card() : null;
        _pcmcia = profile.HasPcmcia ? new AmigaPcmciaSlot(pcmciaCard, fastRamSize > AmigaZorroFastRamSize.Fast4M) : null;
        _rtc = hasRtc ? new AmigaRtc() : null;
        _clockMultiplier = profile.ClockMultiplier;
        _has32BitChipBus = profile.Chipset == AmigaChipset.Aga;
        Custom.Chipset = profile.Chipset;
        Custom.Blitter.Attach(_chipRam);
        Custom.Floppy.Attach(_chipRam);
        Action<bool> updateLevel2Irq = _ => Custom.SetInterruptSource(3, CiaA.IrqAsserted || (_ide is not null && (_hasA4000Ide ? _ide.IdeIrqPending : _ide.IrqAsserted)) || (_scsi?.IrqAsserted ?? false) || (_a2091?.Scsi.IrqAsserted ?? false) || (_a2065?.IrqAsserted ?? false) || (_pcmcia?.IrqAsserted ?? false));
        CiaA.IrqChanged = updateLevel2Irq;
        if (_ide is not null) _ide.IrqChanged = updateLevel2Irq;
        if (_scsi is not null) _scsi.IrqChanged = updateLevel2Irq;
        if (_a2091 is not null) _a2091.Scsi.IrqChanged = updateLevel2Irq;
        if (_a2065 is not null) _a2065.IrqChanged = updateLevel2Irq;
        if (_pcmcia is not null) _pcmcia.IrqChanged = updateLevel2Irq;
        CiaB.IrqChanged = active => Custom.SetInterruptSource(13, active);
        CiaA.SerialOutputEnded = Keyboard.Handshake;
        CiaB.PortBPinsChanged = Custom.Floppy.SetDriveControl;
        CiaB.PortAPinsChanged = UpdateSerialPins;
        Custom.PaulaSerial.DeviceLinesChanged = UpdateSerialInputs;
        ParallelPort.StatusChanged += UpdateSerialInputs;
        Custom.Floppy.PinsChanged = UpdateCiaAInputs;
        Reset();
    }

    public AmigaCustomChips Custom { get; }
    public AmigaKeyboard Keyboard { get; } = new();
    public AmigaParallelPort ParallelPort { get; } = new();
    public void SetPrinterCapture(PrintCapture? capture) => ParallelPort.SetPrinterCapture(capture);
    public void AdvanceParallelPort(int eClockTicks)
    {
        if (ParallelPort.AdvanceEClock(eClockTicks))
        {
            CiaA.SetFlag(false);
            CiaA.SetFlag(true);
        }
    }
    public AmigaRtc? Rtc => _rtc;
    /// <summary>The floppy drives DF0 and DF1: insert and eject images, read the dirty flag.</summary>
    public AmigaFloppy Floppy => Custom.Floppy;
    /// <summary>Left button on CIA-A PA6 (port 1 fire), right on POTGOR; both read low while pressed.</summary>
    public void SetMouseButtons(bool left, bool right) { _leftButton = left; UpdateCiaAInputs(); Custom.RightMouseButton = right; }
    public void SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire) =>
        SetJoystick(port, up, down, left, right, fire, fire2: false, fire3: false);

    public void SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire, bool fire2, bool fire3 = false)
    {
        if (port is 3 or 4)
        {
            ParallelPort.SetFourPlayerJoystick(port, up, down, left, right, fire);
            UpdateCiaAInputs();
            UpdateSerialInputs();
            return;
        }
        Custom.SetJoystickExtraButtons(port, fire2, fire3);
        Custom.SetJoystickDirections(port, up, down, left, right);
        if (port == 1) _joystickPort1Fire = fire;
        else if (port == 2) _joystickPort2Fire = fire;
        else throw new ArgumentOutOfRangeException(nameof(port));
        UpdateCiaAInputs();
    }
    // PA6 is the left button (low while pressed); PA5-PA2 are the drive status pins of the selected drive.
    private void UpdateCiaAInputs()
    {
        byte portA = Custom.Floppy.CiaAPins;
        if (_leftButton || _joystickPort1Fire) portA &= 0xBF;
        if (_joystickPort2Fire) portA &= 0x7F;
        CiaA.SetInputs(portA, ParallelPort.DataLines);
        // Paula's analog filter is enabled by CIA-A PA1 being low (A500 motherboard control).
        Custom.Paula.SetFilterEnabled((portA & 0x02) == 0);
    }
    private void UpdateSerialPins(byte pins)
    {
        Custom.PaulaSerial.SetControlLines((pins & 0x80) == 0, (pins & 0x40) == 0);
        UpdateSerialInputs();
    }
    private void UpdateSerialInputs()
    {
        SerialDeviceLines? lines = Custom.PaulaSerial.DeviceLines;
        byte portA = (byte)(0xF8 | (ParallelPort.StatusLines & 0x07));
        if (lines is { Dcd: true }) portA &= 0xDF;
        if (lines is { Cts: true }) portA &= 0xEF;
        if (lines is { Dsr: true }) portA &= 0xF7;
        CiaB.SetInputs(portA, 0xFF);
    }
    /// <summary>The 68000's RESET pulls /RST: both CIAs (so OVL comes back) and the custom chips, not the memory.</summary>
    public void OnResetInstruction()
    {
        bool right = Custom.RightMouseButton;
        Custom.Reset(); CiaA.Reset(); CiaB.Reset(); _autoconfig?.Reset(); _z3Autoconfig?.Reset(); _ramseyAndGary?.SoftReset(); _scsi?.Reset(); _a2091?.Reset(); _a2065?.Reset(); _picasso2?.Reset(); _picasso4?.Reset(); _ide?.Reset(); _pcmcia?.ResetRegisters();
        SetMouseButtons(_leftButton, right); // the host still holds them
    }
    public AmigaCia8520 CiaA { get; }
    public AmigaCia8520 CiaB { get; }
    public AmigaAutoconfig? Autoconfig => _autoconfig;
    public AmigaZorro3Autoconfig? Z3Autoconfig => _z3Autoconfig;
    public AmigaRamseyAndGary? RamseyAndGary => _ramseyAndGary;
    public AmigaWd33c93Scsi? Scsi => _scsi;
    public AmigaA2091Card? A2091 => _a2091;
    public AmigaA2065Card? A2065 => _a2065;
    public AmigaPicasso2Card? Picasso2 => _picasso2;
    public AmigaPicasso4Card? Picasso4 => _picasso4;
    public AmigaGayleIde? GayleIde => _ide;
    public AmigaHardDisk? HardDisk => _ide?.Disk ?? _scsi?.Disk ?? _a2091?.Disk;
    public AmigaPcmciaSlot? Pcmcia => _pcmcia;
    public byte[] ChipRam => _chipRam;
    public byte[] SlowRam => _slowRam;
    public byte[] FastRam => _fastRam;
    public byte[] FastRam32 => _fastRam32;
    public bool OverlayEnabled => CiaA.OverlayEnabled;
    public int InterruptLevel => Custom.InterruptLevel;

    /// <summary>Side-effect-free read for debugger and disassembler inspection; never increments Chip-bus stall counters.</summary>
    public byte PeekByte(uint address)
    {
        address &= _effectiveAddressMask;
        if (address >= 0x0100_0000u)
        {
            if (_mbFastRamStart != 0 && address >= _mbFastRamStart && address < MotherboardFastRamEnd)
                return _fastRam32[(int)(address - _mbFastRamStart)];
            if (_z3Autoconfig is not null)
            {
                if (_z3Autoconfig.ContainsConfiguredAddress(address)) return _fastRam32[(int)(address - _z3Autoconfig.BaseAddress)];
                if (address >= AmigaZorro3Autoconfig.StartAddress && address < AmigaZorro3Autoconfig.EndAddress && _z3Autoconfig.IsPresentInAutoconfigSpace) return _z3Autoconfig.ReadByte(address);
            }
            if (_picasso4 is not null)
            {
                if (_picasso4.ContainsConfiguredAddress(address)) return _picasso4.PeekByte(address);
                if (address >= AmigaZorro3Autoconfig.StartAddress && address < AmigaZorro3Autoconfig.EndAddress && _picasso4.IsPresentInAutoconfigSpace) return _picasso4.ReadAutoconfigByte(address);
            }
            return 0xFF;
        }
        if (address < ChipSpaceEnd)
            return OverlayEnabled
                ? _rom[(int)(address % (uint)_rom.Length)]
                : _chipRam[(int)(address & _chipRamMask)];
        if (address >= RomStart) return _rom[(int)((address - RomStart) % (uint)_rom.Length)];
        if (_autoconfig is not null)
        {
            if (_autoconfig.ContainsConfiguredAddress(address)) return _fastRam[(int)(address - _autoconfig.BaseAddress)];
            if (address >= AmigaAutoconfig.StartAddress && address < AmigaAutoconfig.EndAddress && _autoconfig.IsPresentInAutoconfigSpace)
                return _autoconfig.ReadByte(address);
        }
        if (_a2091 is not null && _a2091.ContainsConfiguredAddress(address)) return _a2091.PeekByte(address);
        if (_a2065 is not null && _a2065.ContainsConfiguredAddress(address)) return _a2065.PeekByte(address);
        if (_picasso2 is not null)
        {
            if (_picasso2.MemoryBoard.ContainsConfiguredAddress(address)) return _picasso2.MemoryBoard.ReadByte(address);
            if (_picasso2.RegisterBoard.ContainsConfiguredAddress(address)) return _picasso2.RegisterBoard.ReadByte(address);
        }
        if (address >= AmigaAutoconfig.StartAddress && address < AmigaAutoconfig.EndAddress)
            return ReadNextZorro2Autoconfig(address);
        if (_pcmcia is not null && address >= AmigaPcmciaSlot.CommonMemoryStart && address < AmigaPcmciaSlot.CommonMemoryEnd)
            return _pcmcia.ReadMemoryByte(address);
        if (address < CiaSpaceStart || address >= ChipsetEnd) return 0xFF;
        if (address < SlowRamStart)
        {
            if (_pcmcia is not null && address < AmigaPcmciaSlot.ResetSpaceEnd)
                return _pcmcia.ReadControlSpaceByte(address);
            if (!TryCia(address, out AmigaCia8520? cia, out int register)) return 0xFF;
            if (register == 13)
            {
                AmigaCia8520Snapshot s = cia.Capture();
                return (byte)((s.IcrFlags & 0x1F) | (cia.IrqAsserted ? 0x80 : 0));
            }
            if (register is 8 or 9 or 10)
            {
                AmigaCia8520Snapshot s = cia.Capture();
                uint tod = s.TodLatched ? s.TodReadLatch : s.Tod;
                return (byte)(tod >> ((register - 8) * 8));
            }
            return cia.ReadRegister(register);
        }
        if (address - SlowRamStart < (uint)_slowRam.Length) return _slowRam[(int)(address - SlowRamStart)];
        if (address >= RtcStart && address < RtcEnd) return _rtc is not null && (address & 1) != 0 ? _rtc.ReadRegister((int)((address >> 2) & 0x0F)) : (byte)0xFF;
        if (_hasA4000Ide && _ide is not null && address >= 0xDD2020 && address < 0xDD4000) return address >= 0xDD3020 ? (_ide.IdeIrqPending ? (byte)0x80 : (byte)0x00) : _ide.ReadByte(AmigaGayleIde.IdeStart + (address - 0xDD2020));
        if (_scsi is not null && address >= AmigaWd33c93Scsi.StartAddress && address < AmigaWd33c93Scsi.EndAddress) return _scsi.PeekByte(address);
        if (_ramseyAndGary is not null && address >= AmigaRamseyAndGary.StartAddress && address < AmigaRamseyAndGary.EndAddress) return _ramseyAndGary.PeekByte(address);
        if (_ide is not null || _pcmcia is not null)
        {
            if (address >= AmigaGayleIde.IdeStart && address < AmigaGayleIde.IdeEnd) return ReadGayleByte(address);
            if (_ide is not null && address >= AmigaGayleIde.GayleIdAddress && address < AmigaGayleIde.GayleIdAddress + 0x1000) return _ide.ReadGayleId();
        }
        if (!IsCustomSpace(address)) return 0xFF;
        ushort offset = (ushort)(address & 0x1FE);
        if (offset is 0x00E or 0x018 or 0x01A) return 0xFF;
        ushort value = Custom.ReadRegister(offset);
        return (address & 1) == 0 ? (byte)(value >> 8) : (byte)value;
    }
    public byte Read(uint address) => ReadByte(address & _effectiveAddressMask, M68kFunctionCode.SupervisorData);
    public void Write(uint address, byte value) => WriteByte(address & _effectiveAddressMask, value, M68kFunctionCode.SupervisorData);
    // perf-reviewed 2026-12-27: the two busy ranges (chip RAM, Kickstart) are tested first; Chip-bus contention counts transfers once per byte/word access (0 B allocated).
    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        byte value = ReadByteCore(address & _effectiveAddressMask, out bool isChipBus);
        if (isChipBus) _chipBusAccessCount++;
        return value;
    }
    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        WriteByteCore(address & _effectiveAddressMask, value, out bool isChipBus);
        if (isChipBus) _chipBusAccessCount++;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte ReadByteCore(uint address, out bool isChipBus)
    {
        if (address >= 0x0100_0000u)
        {
            isChipBus = false;
            if (_mbFastRamStart != 0 && address >= _mbFastRamStart && address < MotherboardFastRamEnd)
                return _fastRam32[(int)(address - _mbFastRamStart)];
            if (_z3Autoconfig is not null)
            {
                if (_z3Autoconfig.ContainsConfiguredAddress(address)) return _fastRam32[(int)(address - _z3Autoconfig.BaseAddress)];
                if (address >= AmigaZorro3Autoconfig.StartAddress && address < AmigaZorro3Autoconfig.EndAddress && _z3Autoconfig.IsPresentInAutoconfigSpace) return _z3Autoconfig.ReadByte(address);
            }
            if (_picasso4 is not null)
            {
                if (_picasso4.ContainsConfiguredAddress(address)) return _picasso4.ReadByte(address);
                if (address >= AmigaZorro3Autoconfig.StartAddress && address < AmigaZorro3Autoconfig.EndAddress && _picasso4.IsPresentInAutoconfigSpace) return _picasso4.ReadAutoconfigByte(address);
            }
            return 0xFF;
        }
        if (address < ChipSpaceEnd)
        {
            if (OverlayEnabled) { isChipBus = false; return _rom[(int)(address % (uint)_rom.Length)]; }
            isChipBus = true;
            return _chipRam[(int)(address & _chipRamMask)];
        }
        if (address >= RomStart) { isChipBus = false; return _rom[(int)((address - RomStart) % (uint)_rom.Length)]; }
        if (_autoconfig is not null)
        {
            if (_autoconfig.ContainsConfiguredAddress(address)) { isChipBus = false; return _fastRam[(int)(address - _autoconfig.BaseAddress)]; }
            if (address >= AmigaAutoconfig.StartAddress && address < AmigaAutoconfig.EndAddress && _autoconfig.IsPresentInAutoconfigSpace)
            { isChipBus = false; return _autoconfig.ReadByte(address); }
        }
        if (_a2091 is not null && _a2091.ContainsConfiguredAddress(address)) { isChipBus = false; return _a2091.ReadByte(address); }
        if (_a2065 is not null && _a2065.ContainsConfiguredAddress(address)) { isChipBus = false; return _a2065.ReadByte(address); }
        if (_picasso2 is not null)
        {
            if (_picasso2.MemoryBoard.ContainsConfiguredAddress(address)) { isChipBus = false; return _picasso2.MemoryBoard.ReadByte(address); }
            if (_picasso2.RegisterBoard.ContainsConfiguredAddress(address)) { isChipBus = false; return _picasso2.RegisterBoard.ReadByte(address); }
        }
        if (address >= AmigaAutoconfig.StartAddress && address < AmigaAutoconfig.EndAddress)
        { isChipBus = false; return ReadNextZorro2Autoconfig(address); }
        if (_pcmcia is not null && address >= AmigaPcmciaSlot.CommonMemoryStart && address < AmigaPcmciaSlot.CommonMemoryEnd)
        {
            isChipBus = false;
            return _pcmcia.ReadMemoryByte(address);
        }
        if (address < CiaSpaceStart || address >= ChipsetEnd) { isChipBus = false; return 0xFF; }
        if (address < SlowRamStart)
        {
            isChipBus = false;
            if (_pcmcia is not null && address < AmigaPcmciaSlot.ResetSpaceEnd)
                return _pcmcia.ReadControlSpaceByte(address);
            return TryCia(address, out AmigaCia8520? cia, out int register) ? cia.ReadRegister(register) : (byte)0xFF;
        }
        if (address - SlowRamStart < (uint)_slowRam.Length) { isChipBus = true; return _slowRam[(int)(address - SlowRamStart)]; }
        if (address >= RtcStart && address < RtcEnd) { isChipBus = false; return _rtc is not null && (address & 1) != 0 ? _rtc.ReadRegister((int)((address >> 2) & 0x0F)) : (byte)0xFF; }
        if (_hasA4000Ide && _ide is not null && address >= 0xDD2020 && address < 0xDD4000) { isChipBus = false; return address >= 0xDD3020 ? (_ide.IdeIrqPending ? (byte)0x80 : (byte)0x00) : _ide.ReadByte(AmigaGayleIde.IdeStart + (address - 0xDD2020)); }
        if (_scsi is not null && address >= AmigaWd33c93Scsi.StartAddress && address < AmigaWd33c93Scsi.EndAddress) { isChipBus = false; return _scsi.ReadByte(address); }
        if (_ramseyAndGary is not null && address >= AmigaRamseyAndGary.StartAddress && address < AmigaRamseyAndGary.EndAddress) { isChipBus = false; return _ramseyAndGary.ReadByte(address); }
        if (_ide is not null || _pcmcia is not null)
        {
            if (address >= AmigaGayleIde.IdeStart && address < AmigaGayleIde.IdeEnd) { isChipBus = false; return ReadGayleByte(address); }
            if (_ide is not null && address >= AmigaGayleIde.GayleIdAddress && address < AmigaGayleIde.GayleIdAddress + 0x1000) { isChipBus = false; return _ide.ReadGayleId(); }
        }
        if (!IsCustomSpace(address)) { isChipBus = false; return 0xFF; }
        isChipBus = true;
        ushort value = Custom.ReadRegister((ushort)(address & 0x1FE));
        return (address & 1) == 0 ? (byte)(value >> 8) : (byte)value;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteByteCore(uint address, byte value, out bool isChipBus)
    {
        if (address >= 0x0100_0000u)
        {
            isChipBus = false;
            if (_mbFastRamStart != 0 && address >= _mbFastRamStart && address < MotherboardFastRamEnd)
            { _fastRam32[(int)(address - _mbFastRamStart)] = value; return; }
            if (_z3Autoconfig is not null)
            {
                if (_z3Autoconfig.ContainsConfiguredAddress(address)) { _fastRam32[(int)(address - _z3Autoconfig.BaseAddress)] = value; return; }
                if (address >= AmigaZorro3Autoconfig.StartAddress && address < AmigaZorro3Autoconfig.EndAddress && _z3Autoconfig.IsPresentInAutoconfigSpace) { _z3Autoconfig.WriteByte(address, value); return; }
            }
            if (_picasso4 is not null)
            {
                if (_picasso4.ContainsConfiguredAddress(address)) { _picasso4.WriteByte(address, value); return; }
                if (address >= AmigaZorro3Autoconfig.StartAddress && address < AmigaZorro3Autoconfig.EndAddress && _picasso4.IsPresentInAutoconfigSpace) { _picasso4.WriteAutoconfigByte(address, value); return; }
            }
            return;
        }
        if (address < ChipSpaceEnd)
        {
            if (OverlayEnabled) { isChipBus = false; return; }
            isChipBus = true;
            _chipRam[(int)(address & _chipRamMask)] = value;
            return;
        }
        if (_autoconfig is not null)
        {
            if (_autoconfig.ContainsConfiguredAddress(address)) { isChipBus = false; _fastRam[(int)(address - _autoconfig.BaseAddress)] = value; return; }
            if (address >= AmigaAutoconfig.StartAddress && address < AmigaAutoconfig.EndAddress && _autoconfig.IsPresentInAutoconfigSpace)
            { isChipBus = false; _autoconfig.WriteByte(address, value); return; }
        }
        if (_a2091 is not null && _a2091.ContainsConfiguredAddress(address)) { isChipBus = false; _a2091.WriteByte(address, value); return; }
        if (_a2065 is not null && _a2065.ContainsConfiguredAddress(address)) { isChipBus = false; _a2065.WriteByte(address, value); return; }
        if (_picasso2 is not null)
        {
            if (_picasso2.MemoryBoard.ContainsConfiguredAddress(address)) { isChipBus = false; _picasso2.MemoryBoard.WriteByte(address, value); return; }
            if (_picasso2.RegisterBoard.ContainsConfiguredAddress(address)) { isChipBus = false; _picasso2.RegisterBoard.WriteByte(address, value); return; }
        }
        if (address >= AmigaAutoconfig.StartAddress && address < AmigaAutoconfig.EndAddress)
        { isChipBus = false; WriteNextZorro2Autoconfig(address, value); return; }
        if (_pcmcia is not null && address >= AmigaPcmciaSlot.CommonMemoryStart && address < AmigaPcmciaSlot.CommonMemoryEnd)
        {
            isChipBus = false;
            _pcmcia.WriteMemoryByte(address, value);
            return;
        }
        if (address < CiaSpaceStart || address >= ChipsetEnd) { isChipBus = false; return; }
        if (address < SlowRamStart)
        {
            isChipBus = false;
            if (_pcmcia is not null && address < AmigaPcmciaSlot.ResetSpaceEnd)
            {
                _pcmcia.WriteControlSpaceByte(address, value);
                return;
            }
            if (TryCia(address, out AmigaCia8520? cia, out int register))
            {
                cia.WriteRegister(register, value);
                if (ReferenceEquals(cia, CiaA) && register == 1 && CiaA.DataDirectionB != 0 && ParallelPort.Device == AmigaParallelDevice.Printer)
                    ParallelPort.WriteDataByte(value);
            }
            return;
        }
        if (address - SlowRamStart < (uint)_slowRam.Length) { isChipBus = true; _slowRam[(int)(address - SlowRamStart)] = value; return; }
        if (address >= RtcStart && address < RtcEnd) { isChipBus = false; if (_rtc is not null && (address & 1) != 0) _rtc.WriteRegister((int)((address >> 2) & 0x0F), value); return; }
        if (_hasA4000Ide && _ide is not null && address >= 0xDD2020 && address < 0xDD4000) { isChipBus = false; if (address < 0xDD3020) _ide.WriteByte(AmigaGayleIde.IdeStart + (address - 0xDD2020), value); return; }
        if (_scsi is not null && address >= AmigaWd33c93Scsi.StartAddress && address < AmigaWd33c93Scsi.EndAddress) { isChipBus = false; _scsi.WriteByte(address, value); return; }
        if (_ramseyAndGary is not null && address >= AmigaRamseyAndGary.StartAddress && address < AmigaRamseyAndGary.EndAddress) { isChipBus = false; _ramseyAndGary.WriteByte(address, value); return; }
        if (_ide is not null || _pcmcia is not null)
        {
            if (address >= AmigaGayleIde.IdeStart && address < AmigaGayleIde.IdeEnd) { isChipBus = false; WriteGayleByte(address, value); return; }
            if (_ide is not null && address >= AmigaGayleIde.GayleIdAddress && address < AmigaGayleIde.GayleIdAddress + 0x1000) { isChipBus = false; _ide.WriteGayleId(); return; }
        }
        // The 68000 puts a byte on both halves of the data bus and the custom chips ignore the byte strobes.
        if (IsCustomSpace(address)) { isChipBus = true; Custom.WriteRegister((ushort)(address & 0x1FE), (ushort)((value << 8) | value)); return; }
        isChipBus = false;
    }
    // $D80000-$DEFFFF is the clock's and reserved space, empty on an A500.
    private bool IsCustomSpace(uint address) =>
        address >= SlowRamStart && address < ChipsetEnd && (address < 0xD80000 || address >= 0xDF0000) && address - SlowRamStart >= (uint)_slowRam.Length;
    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode)
    {
        address &= _effectiveAddressMask;
        if ((address & 1) != 0) { _busError = true; return 0xFFFF; }
        if (address >= 0x0100_0000u)
        {
            if (_mbFastRamStart != 0 && address >= _mbFastRamStart && address + 1 < MotherboardFastRamEnd)
                return BinaryPrimitives.ReadUInt16BigEndian(_fastRam32.AsSpan((int)(address - _mbFastRamStart), 2));
            if (_z3Autoconfig is not null && _z3Autoconfig.ContainsConfiguredAddress(address) && address - _z3Autoconfig.BaseAddress + 1 < (uint)_fastRam32.Length)
                return BinaryPrimitives.ReadUInt16BigEndian(_fastRam32.AsSpan((int)(address - _z3Autoconfig.BaseAddress), 2));
            if (_picasso4 is not null && _picasso4.ContainsConfiguredAddress(address))
                return _picasso4.ReadWordBigEndian(address);
        }
        if (_a2091 is not null && _a2091.ContainsConfiguredAddress(address))
            return _a2091.ReadWordBigEndian(address);
        if (_a2065 is not null && _a2065.ContainsConfiguredAddress(address))
            return _a2065.ReadWordBigEndian(address);
        if (_picasso2 is not null && _picasso2.MemoryBoard.ContainsConfiguredAddress(address))
            return _picasso2.MemoryBoard.ReadWordBigEndian(address);
        if (_scsi is not null && address >= AmigaWd33c93Scsi.StartAddress && address < AmigaWd33c93Scsi.EndAddress)
            return _scsi.ReadWordBigEndian(address);
        if (_ide is not null && (IsIdeDataPort(address) || (_hasA4000Ide && address is 0xDD2020 or 0xDD2022)))
            return _ide.ReadDataWord();
        byte hi = ReadByteCore(address, out bool chipA);
        byte lo = ReadByteCore((address + 1) & _effectiveAddressMask, out bool chipB);
        if (chipA || chipB) _chipBusAccessCount++;
        return (ushort)((hi << 8) | lo);
    }
    public uint ReadLongBigEndian(uint address, M68kFunctionCode functionCode)
    {
        address &= _effectiveAddressMask;
        if ((address & 1) != 0) { _busError = true; return 0xFFFF_FFFF; }
        if (address >= 0x0100_0000u)
        {
            if (_mbFastRamStart != 0 && address >= _mbFastRamStart && address + 3 < MotherboardFastRamEnd)
                return BinaryPrimitives.ReadUInt32BigEndian(_fastRam32.AsSpan((int)(address - _mbFastRamStart), 4));
            if (_z3Autoconfig is not null && _z3Autoconfig.ContainsConfiguredAddress(address) && address - _z3Autoconfig.BaseAddress + 3 < (uint)_fastRam32.Length)
                return BinaryPrimitives.ReadUInt32BigEndian(_fastRam32.AsSpan((int)(address - _z3Autoconfig.BaseAddress), 4));
            if (_picasso4 is not null && _picasso4.ContainsConfiguredAddress(address))
                return _picasso4.ReadLongBigEndian(address);
        }
        if (_a2091 is not null && _a2091.ContainsConfiguredAddress(address))
            return _a2091.ReadLongBigEndian(address);
        if (_a2065 is not null && _a2065.ContainsConfiguredAddress(address))
            return _a2065.ReadLongBigEndian(address);
        if (_picasso2 is not null && _picasso2.MemoryBoard.ContainsConfiguredAddress(address))
            return _picasso2.MemoryBoard.ReadLongBigEndian(address);
        if (_scsi is not null && address >= AmigaWd33c93Scsi.StartAddress && address < AmigaWd33c93Scsi.EndAddress)
            return _scsi.ReadLongBigEndian(address);
        if (_has32BitChipBus && (address & 3) == 0 && (address < ChipSpaceEnd || address >= RomStart && address <= AddressMask))
        {
            byte b0 = ReadByteCore(address, out bool chip0);
            byte b1 = ReadByteCore((address + 1) & _effectiveAddressMask, out bool chip1);
            byte b2 = ReadByteCore((address + 2) & _effectiveAddressMask, out bool chip2);
            byte b3 = ReadByteCore((address + 3) & _effectiveAddressMask, out bool chip3);
            if (chip0 || chip1 || chip2 || chip3) _chipBusAccessCount++;
            return ((uint)b0 << 24) | ((uint)b1 << 16) | ((uint)b2 << 8) | b3;
        }
        ushort hi = ReadWordBigEndian(address, functionCode);
        ushort lo = ReadWordBigEndian((address + 2) & _effectiveAddressMask, functionCode);
        return ((uint)hi << 16) | lo;
    }
    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    {
        address &= _effectiveAddressMask;
        if ((address & 1) != 0) { _busError = true; return; }
        if (address >= 0x0100_0000u)
        {
            if (_mbFastRamStart != 0 && address >= _mbFastRamStart && address + 1 < MotherboardFastRamEnd)
            { BinaryPrimitives.WriteUInt16BigEndian(_fastRam32.AsSpan((int)(address - _mbFastRamStart), 2), value); return; }
            if (_z3Autoconfig is not null && _z3Autoconfig.ContainsConfiguredAddress(address) && address - _z3Autoconfig.BaseAddress + 1 < (uint)_fastRam32.Length)
            { BinaryPrimitives.WriteUInt16BigEndian(_fastRam32.AsSpan((int)(address - _z3Autoconfig.BaseAddress), 2), value); return; }
            if (_picasso4 is not null && _picasso4.ContainsConfiguredAddress(address))
            { _picasso4.WriteWordBigEndian(address, value); return; }
        }
        if (_a2091 is not null && _a2091.ContainsConfiguredAddress(address))
        { _a2091.WriteWordBigEndian(address, value); return; }
        if (_a2065 is not null && _a2065.ContainsConfiguredAddress(address))
        { _a2065.WriteWordBigEndian(address, value); return; }
        if (_picasso2 is not null && _picasso2.MemoryBoard.ContainsConfiguredAddress(address))
        { _picasso2.MemoryBoard.WriteWordBigEndian(address, value); return; }
        if (_scsi is not null && address >= AmigaWd33c93Scsi.StartAddress && address < AmigaWd33c93Scsi.EndAddress)
        { _scsi.WriteWordBigEndian(address, value); return; }
        if (_ide is not null && (IsIdeDataPort(address) || (_hasA4000Ide && address is 0xDD2020 or 0xDD2022)))
        { _ide.WriteDataWord(value); return; }
        if (IsCustomSpace(address))
        { _chipBusAccessCount++; Custom.WriteRegister((ushort)(address & 0x1FE), value); return; }
        WriteByteCore(address, (byte)(value >> 8), out bool chipA);
        WriteByteCore((address + 1) & _effectiveAddressMask, (byte)value, out bool chipB);
        if (chipA || chipB) _chipBusAccessCount++;
    }
    public void WriteLongBigEndian(uint address, uint value, M68kFunctionCode functionCode)
    {
        address &= _effectiveAddressMask;
        if ((address & 1) != 0) { _busError = true; return; }
        if (address >= 0x0100_0000u)
        {
            if (_mbFastRamStart != 0 && address >= _mbFastRamStart && address + 3 < MotherboardFastRamEnd)
            { BinaryPrimitives.WriteUInt32BigEndian(_fastRam32.AsSpan((int)(address - _mbFastRamStart), 4), value); return; }
            if (_z3Autoconfig is not null && _z3Autoconfig.ContainsConfiguredAddress(address) && address - _z3Autoconfig.BaseAddress + 3 < (uint)_fastRam32.Length)
            { BinaryPrimitives.WriteUInt32BigEndian(_fastRam32.AsSpan((int)(address - _z3Autoconfig.BaseAddress), 4), value); return; }
            if (_picasso4 is not null && _picasso4.ContainsConfiguredAddress(address))
            { _picasso4.WriteLongBigEndian(address, value); return; }
        }
        if (_a2091 is not null && _a2091.ContainsConfiguredAddress(address))
        { _a2091.WriteLongBigEndian(address, value); return; }
        if (_a2065 is not null && _a2065.ContainsConfiguredAddress(address))
        { _a2065.WriteLongBigEndian(address, value); return; }
        if (_picasso2 is not null && _picasso2.MemoryBoard.ContainsConfiguredAddress(address))
        { _picasso2.MemoryBoard.WriteLongBigEndian(address, value); return; }
        if (_scsi is not null && address >= AmigaWd33c93Scsi.StartAddress && address < AmigaWd33c93Scsi.EndAddress)
        { _scsi.WriteLongBigEndian(address, value); return; }
        if (_has32BitChipBus && (address & 3) == 0 && address < ChipSpaceEnd)
        {
            WriteByteCore(address, (byte)(value >> 24), out bool chip0);
            WriteByteCore((address + 1) & _effectiveAddressMask, (byte)(value >> 16), out bool chip1);
            WriteByteCore((address + 2) & _effectiveAddressMask, (byte)(value >> 8), out bool chip2);
            WriteByteCore((address + 3) & _effectiveAddressMask, (byte)value, out bool chip3);
            if (chip0 || chip1 || chip2 || chip3) _chipBusAccessCount++;
            return;
        }
        WriteWordBigEndian(address, (ushort)(value >> 16), functionCode);
        WriteWordBigEndian((address + 2) & _effectiveAddressMask, (ushort)value, functionCode);
    }
    public bool ConsumeBusError() { bool pending = _busError; _busError = false; return pending; }
    public long TakeStallCycles(long cpuCycles)
    {
        int accesses = _chipBusAccessCount;
        _chipBusAccessCount = 0;
        long chipCycles = _clockMultiplier > 1 && cpuCycles > 0 ? Math.Max(1, cpuCycles / _clockMultiplier) : cpuCycles;
        return Custom.TakeChipBusStallCycles(accesses, chipCycles) * _clockMultiplier;
    }
    public byte AcknowledgeInterrupt(int level) => 0xFF; // Custom interrupt sources remain asserted until guest clears INTREQ/CIA ICR.
    public AmigaBusSnapshot Capture() => new((byte[])_chipRam.Clone(), (byte[])_slowRam.Clone(), CiaA.Capture(), CiaB.Capture(), Custom.Capture(), Keyboard.Capture(), _joystickPort1Fire, _joystickPort2Fire, _rtc?.Capture(), _fastRam.Length > 0 ? (byte[])_fastRam.Clone() : null, _autoconfig?.Capture(), _pcmcia?.Capture(), _fastRam32.Length > 0 ? (byte[])_fastRam32.Clone() : null, _z3Autoconfig?.Capture(), _ramseyAndGary?.Capture(), _scsi?.Capture());
    public void Restore(AmigaBusSnapshot s)
    {
        if (s.ChipRam.Length != _chipRam.Length || s.SlowRam.Length != _slowRam.Length) throw new ArgumentException("Invalid Amiga bus snapshot.", nameof(s));
        // The CIAs go first: restoring CIA-B resets it, which reports its pins, and the custom chips (the drives) must win.
        s.ChipRam.CopyTo(_chipRam, 0); s.SlowRam.CopyTo(_slowRam, 0); CiaA.Restore(s.CiaA); CiaB.Restore(s.CiaB); Custom.Restore(s.Custom);
        if (_fastRam.Length > 0 && s.FastRam is { Length: > 0 } savedFast && savedFast.Length == _fastRam.Length)
            savedFast.CopyTo(_fastRam, 0);
        if (_autoconfig is not null)
        {
            if (s.Autoconfig is not null) _autoconfig.Restore(s.Autoconfig);
            else _autoconfig.Reset();
        }
        if (_fastRam32.Length > 0 && s.FastRam32 is { Length: > 0 } savedFast32 && savedFast32.Length == _fastRam32.Length)
            savedFast32.CopyTo(_fastRam32, 0);
        if (_z3Autoconfig is not null)
        {
            if (s.Z3Autoconfig is not null) _z3Autoconfig.Restore(s.Z3Autoconfig);
            else _z3Autoconfig.Reset();
        }
        _ramseyAndGary?.Restore(s.RamseyAndGary);
        _scsi?.Restore(s.Scsi);
        _pcmcia?.Restore(s.Pcmcia);
        _joystickPort1Fire = s.JoystickPort1Fire; _joystickPort2Fire = s.JoystickPort2Fire;
        if (s.Custom.Floppy is null) Custom.Floppy.SetDriveControl(CiaB.PortBPins); // an old state: the drive lines follow port B
        UpdateCiaAInputs(); Keyboard.Restore(s.Keyboard); _rtc?.Restore(s.Rtc); _busError = false; _chipBusAccessCount = 0;
    }
    public void Reset()
    {
        Array.Clear(_chipRam); Array.Clear(_slowRam); Array.Clear(_fastRam); Array.Clear(_fastRam32); _autoconfig?.Reset(); _z3Autoconfig?.Reset(); _ramseyAndGary?.HardReset(); _scsi?.Reset(); _a2091?.Reset(); _a2065?.Reset(); _picasso2?.Reset(); _picasso4?.Reset(); _ide?.Reset(); _pcmcia?.Reset(); _busError = false; _chipBusAccessCount = 0; _leftButton = _joystickPort1Fire = _joystickPort2Fire = false; Custom.Reset(); Custom.Denise.Reset(); CiaA.Reset(); CiaB.Reset(); Keyboard.Reset(); ParallelPort.Reset();
        UpdateCiaAInputs();
        UpdateSerialInputs();
    }
    public void ResetDevices()
    { _busError = false; _chipBusAccessCount = 0; _autoconfig?.Reset(); _z3Autoconfig?.Reset(); _ramseyAndGary?.HardReset(); _scsi?.Reset(); _a2091?.Reset(); _a2065?.Reset(); _picasso2?.Reset(); _picasso4?.Reset(); _ide?.Reset(); _pcmcia?.Reset(); Custom.Reset(); Custom.Denise.Reset(); CiaA.Reset(); CiaB.Reset(); Keyboard.Reset(); UpdateCiaAInputs(); }
    private byte ReadNextZorro2Autoconfig(uint address)
    {
        if (_a2091 is not null && _a2091.IsPresentInAutoconfigSpace) return _a2091.ReadAutoconfigByte(address);
        if (_a2065 is not null && _a2065.IsPresentInAutoconfigSpace) return _a2065.ReadAutoconfigByte(address);
        if (_picasso2 is not null && _picasso2.MemoryBoard.IsPresentInAutoconfigSpace) return _picasso2.MemoryBoard.ReadAutoconfigByte(address);
        if (_picasso2 is not null && _picasso2.RegisterBoard.IsPresentInAutoconfigSpace) return _picasso2.RegisterBoard.ReadAutoconfigByte(address);
        return 0xFF;
    }
    private void WriteNextZorro2Autoconfig(uint address, byte value)
    {
        if (_a2091 is not null && _a2091.IsPresentInAutoconfigSpace) { _a2091.WriteAutoconfigByte(address, value); return; }
        if (_a2065 is not null && _a2065.IsPresentInAutoconfigSpace) { _a2065.WriteAutoconfigByte(address, value); return; }
        if (_picasso2 is not null && _picasso2.MemoryBoard.IsPresentInAutoconfigSpace) { _picasso2.MemoryBoard.WriteAutoconfigByte(address, value); return; }
        if (_picasso2 is not null && _picasso2.RegisterBoard.IsPresentInAutoconfigSpace) { _picasso2.RegisterBoard.WriteAutoconfigByte(address, value); }
    }
    private byte ReadDmaByte(uint address)
    {
        if (address < ChipSpaceEnd) return _chipRam[(int)(address & _chipRamMask)];
        if (_mbFastRamStart != 0 && address >= _mbFastRamStart && address < MotherboardFastRamEnd)
            return _fastRam32[(int)(address - _mbFastRamStart)];
        if (_z3Autoconfig is not null && _z3Autoconfig.ContainsConfiguredAddress(address))
            return _fastRam32[(int)(address - _z3Autoconfig.BaseAddress)];
        if (_autoconfig is not null && _autoconfig.ContainsConfiguredAddress(address))
            return _fastRam[(int)(address - _autoconfig.BaseAddress)];
        if (address >= SlowRamStart && address - SlowRamStart < (uint)_slowRam.Length)
            return _slowRam[(int)(address - SlowRamStart)];
        return 0;
    }
    private void WriteDmaByte(uint address, byte value)
    {
        if (address < ChipSpaceEnd) { _chipRam[(int)(address & _chipRamMask)] = value; return; }
        if (_mbFastRamStart != 0 && address >= _mbFastRamStart && address < MotherboardFastRamEnd)
        { _fastRam32[(int)(address - _mbFastRamStart)] = value; return; }
        if (_z3Autoconfig is not null && _z3Autoconfig.ContainsConfiguredAddress(address))
        { _fastRam32[(int)(address - _z3Autoconfig.BaseAddress)] = value; return; }
        if (_autoconfig is not null && _autoconfig.ContainsConfiguredAddress(address))
        { _fastRam[(int)(address - _autoconfig.BaseAddress)] = value; return; }
        if (address >= SlowRamStart && address - SlowRamStart < (uint)_slowRam.Length)
            _slowRam[(int)(address - SlowRamStart)] = value;
    }
    private byte ReadGayleByte(uint address)
    {
        if (_pcmcia is not null)
        {
            uint reg = address & 0xF000;
            if (reg == 0x8000) return (byte)(((_ide?.ReadByte(address) ?? 0) & 0x80) | (_pcmcia.ReadGayleStatus() & 0x7F));
            if (reg == 0x9000) return (byte)(((_ide?.GayleIntReq ?? 0) & 0x80) | (_pcmcia.IntReq & 0x7F));
            if (reg == 0xA000) return (byte)(((_ide?.GayleIntEna ?? 0) & 0x80) | (_pcmcia.IntEna & 0x7F));
            if (reg == 0xB000) return _ide is not null ? _ide.ReadByte(address) : _pcmcia.ReadGayleConfig();
        }
        return _ide?.ReadByte(address) ?? 0xFF;
    }
    private void WriteGayleByte(uint address, byte value)
    {
        if (_pcmcia is not null)
        {
            uint reg = address & 0xF000;
            if (reg == 0x8000) { _pcmcia.WriteGayleStatus(value); return; }
            if (reg == 0x9000) { _ide?.WriteByte(address, value); _pcmcia.WriteGayleIntReq(value); return; }
            if (reg == 0xA000) { _ide?.WriteByte(address, value); _pcmcia.WriteGayleIntEna(value); return; }
            if (reg == 0xB000) { _ide?.WriteByte(address, value); _pcmcia.WriteGayleConfig(value); return; }
        }
        _ide?.WriteByte(address, value);
    }
    private static bool IsIdeDataPort(uint address) =>
        address is AmigaGayleIde.IdeStart or (AmigaGayleIde.IdeStart + 2)
            or (AmigaGayleIde.IdeStart + 0x2000) or (AmigaGayleIde.IdeStart + 0x2002);
    // A12 low selects CIA-A on the odd bytes, A13 low CIA-B on the even ones; A8-A11 are the register.
    private bool TryCia(uint address, out AmigaCia8520 cia, out int register)
    {
        bool odd = (address & 1) != 0;
        cia = odd ? CiaA : CiaB;
        register = (int)(address >> 8) & 0xF;
        return (address & (odd ? 0x1000u : 0x2000u)) == 0;
    }
}
