using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStBusSnapshot(bool VectorShadow, bool BusError, byte[] Mfp, AtariStIkbdSnapshot Ikbd,
    AtariStMidiAciaSnapshot Midi, AtariStDmaSnapshot Dma, AtariStShifterSnapshot Shifter, Ay38910StateSnapshot Ym);

/// <summary>24-bit ST bus. It intentionally does not expose a direct RAM path because FC, vector shadow, ROM and I/O must be decoded.</summary>
public sealed class AtariStBus : IM68kBus, IDevice, IAudioStreamAvailability
{
    public const uint AddressMask = 0x00FF_FFFF;
    public const uint IoStart = 0x00FF_8000;
    private readonly byte[] _rom;
    private readonly uint _romBase;
    private readonly uint _romEnd;
    private readonly byte[] _ram;
    private readonly AtariStProfile _profile;
    private readonly AtariStShifter _shifter;
    private readonly Mfp68901 _mfp;
    private readonly AtariStIkbd _ikbd;
    private readonly AtariStMidiAcia _midi = new();
    private readonly AtariStDmaFdc _dma;
    private readonly Ay38910 _ym;
    private readonly PcmRing _pcm = new();
    private bool _vectorShadow = true;
    private bool _busError;
    private Cpu68000? _cpu;
    private PrintCapture? _printerCapture;
    private bool _printerStrobeHigh = true;
    private bool _printerPortAOutput;
    private bool _printerPortBOutput;
    private bool _restoring;
    private bool _configuringPsgDirections;
    private byte _printerData;

    public AtariStBus(AtariStProfile profile, byte[] rom, AtariStShifter shifter, Mfp68901 mfp, AtariStIkbd ikbd, AtariStDmaFdc dma, Ay38910 ym)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(rom);
        if (!AtariStProfile.IsValidRomLength(rom.Length)) throw new ArgumentException("Atari ST TOS ROM must be 192 KiB (TOS 1.x), 256 KiB (TOS 1.6x/2.0x), or 512 KiB (TOS 3.x/4.x).", nameof(rom));
        _profile = profile; _rom = rom.ToArray(); _ram = new byte[profile.RamBytes];
        _romBase = rom.Length == AtariStProfile.TosRomBytes ? 0x00FC_0000u : 0x00E0_0000u;
        _romEnd = _romBase + (uint)rom.Length - 1;
        _shifter = shifter; _mfp = mfp; _ikbd = ikbd; _dma = dma; _ym = ym;
        _ym.AttachOutput(_pcm);
        _ym.PortAOutput += _dma.ApplyPsgPort;
        _ym.PortAOutput += OnPsgPortAOutput;
        _ym.PortBOutput += OnPsgPortBOutput;
        _dma.AttachRam(ReadRamByte, WriteRamByte);
    }

    public byte[] Ram => _ram;
    public string Name => "Atari ST bus and devices";
    public bool VectorShadow => _vectorShadow;
    public bool PrinterBusy => _printerCapture is null || _printerCapture.Overflowed;
    public byte YmPortA => _ym.ReadRegister(14);
    public int SampleRate => _pcm.SampleRate;
    public bool HasAudioStream => true;
    public int ReadSamples(Span<short> destination) => _pcm.Read(destination);
    public byte Read(uint address) => ReadByte(address, M68kFunctionCode.UserData);
    public void Write(uint address, byte value) => WriteByte(address, value, M68kFunctionCode.UserData);

    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (address < 0x800)
        {
            if (IsUser(functionCode)) { _busError = true; return 0xFF; }
            if (_vectorShadow && address < 8) return _rom[(int)address];
            return _ram[(int)address];
        }
        if (address < 0x0040_0000) return address < _ram.Length ? _ram[(int)address] : (byte)0xFF;
        if (address >= _romBase && address <= _romEnd) return _rom[(int)(address - _romBase)];
        if (address < IoStart) return 0xFF;
        if (IsUser(functionCode) || IsAbsentBlitter(address)) { _busError = true; return 0xFF; }
        if (address is >= 0x00FF_8200 and <= 0x00FF_8260) return _shifter.Read(address - 0x00FF_8200);
        if (address == 0x00FF_8800) return _ym.ReadRegister(_ym.SelectedRegister);
        if (address is >= 0x00FF_FA01 and <= 0x00FF_FA2F) return ((address & 1) != 0) ? _mfp.Read((int)((address - 0x00FF_FA01) >> 1)) : (byte)0xFF;
        if (address == 0x00FF_FC00) return _ikbd.Read(0);
        if (address == 0x00FF_FC02) return _ikbd.Read(1);
        if (address == 0x00FF_FC04) return _midi.Read(0);
        if (address == 0x00FF_FC06) return _midi.Read(1);
        if (address is >= 0x00FF_8604 and <= 0x00FF_860D) return _dma.ReadByte(address);
        return 0xFF;
    }

    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (address < 0x800)
        {
            if (IsUser(functionCode)) { _busError = true; return; }
            _ram[(int)address] = value;
            if (address < 8) _vectorShadow = false;
            return;
        }
        if (address < 0x0040_0000) { if (address < _ram.Length) _ram[(int)address] = value; return; }
        if (address < IoStart) return;
        if (IsUser(functionCode) || IsAbsentBlitter(address)) { _busError = true; return; }
        if (address is >= 0x00FF_8200 and <= 0x00FF_8260) { _shifter.Write(address - 0x00FF_8200, value); return; }
        if (address == 0x00FF_8800) { _ym.Out(0, value); return; }
        if (address == 0x00FF_8802) { WriteYmRegister(value); return; }
        if (address is >= 0x00FF_FA01 and <= 0x00FF_FA2F) { if ((address & 1) != 0) _mfp.Write((int)((address - 0x00FF_FA01) >> 1), value); return; }
        if (address == 0x00FF_FC00) { _ikbd.Write(0, value); return; }
        if (address == 0x00FF_FC02) { _ikbd.Write(1, value); return; }
        if (address == 0x00FF_FC04) { _midi.Write(0, value); return; }
        if (address == 0x00FF_FC06) { _midi.Write(1, value); return; }
        if (address is >= 0x00FF_8604 and <= 0x00FF_860D) _dma.WriteByte(address, value);
    }

    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode) =>
        (ushort)((ReadByte(address, functionCode) << 8) | ReadByte(address + 1, functionCode));

    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (address >= IoStart && IsUser(functionCode)) { _busError = true; return; }
        if (address is >= 0x00FF_8604 and <= 0x00FF_860D && (address & 1) == 0)
        { _dma.WriteWord(address & AddressMask, value); return; }
        if (address is >= 0x00FF_8800 and <= 0x00FF_88FF)
        {
            byte data = (byte)(value >> 8);
            if ((address & 2) == 0) _ym.Out(0, data); else WriteYmRegister(data);
            return;
        }
        WriteByte(address, (byte)(value >> 8), functionCode);
        WriteByte(address + 1, (byte)value, functionCode);
    }

    public byte AcknowledgeInterrupt(int level)
    {
        if (level == 6) return _mfp.Acknowledge();
        _shifter.AcknowledgeInterrupt(level);
        return 0xFF;
    }
    public bool ConsumeBusError() { var pending = _busError; _busError = false; return pending; }
    public void Reset() { _vectorShadow = true; _busError = false; _mfp.Reset(); _ikbd.Reset(); _midi.Reset(); _dma.Reset(); _ym.Reset(); _printerPortAOutput = _printerPortBOutput = false; _printerStrobeHigh = true; _printerData = 0; UpdatePrinterBusy(); _shifter.Reset(); }
    public void SetPrinterCapture(PrintCapture? capture)
    {
        if (ReferenceEquals(_printerCapture, capture)) return;
        if (_printerCapture is not null) _printerCapture.Changed -= OnPrinterCaptureChanged;
        _printerCapture = capture;
        if (capture is not null) capture.Changed += OnPrinterCaptureChanged;
        _printerStrobeHigh = (_ym.ReadRegister(14) & 0x20) != 0;
        UpdatePrinterBusy();
    }
    public void AttachCpu(Cpu68000 cpu) => _cpu = cpu;
    public void Advance(long cycles)
    {
        _mfp.Advance(cycles); _ikbd.Advance(cycles); _dma.Advance(cycles); _ym.Advance(cycles);
        _shifter.Advance(cycles, _profile, _ram);
        _cpu?.SetInterruptLevel(InterruptLevel);
    }
    public int InterruptLevel => Math.Max(_mfp.InterruptLevel, _shifter.InterruptLevel);
    public AtariStBusSnapshot CaptureState() => new(_vectorShadow, _busError, _mfp.CaptureState(), _ikbd.CaptureState(),
        _midi.CaptureState(), _dma.CaptureState(), _shifter.CaptureState(), _ym.CaptureState());
    public void RestoreState(AtariStBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _vectorShadow = snapshot.VectorShadow; _busError = snapshot.BusError;
        _ikbd.RestoreState(snapshot.Ikbd); _midi.RestoreState(snapshot.Midi); _dma.RestoreState(snapshot.Dma);
        _shifter.RestoreState(snapshot.Shifter);
        _restoring = true;
        _ym.RestoreState(snapshot.Ym);
        _printerPortAOutput = (_ym.ReadRegister(7) & 0x40) != 0;
        _printerPortBOutput = (_ym.ReadRegister(7) & 0x80) != 0;
        _printerStrobeHigh = (_ym.ReadRegister(14) & 0x20) != 0;
        _printerData = _ym.ReadRegister(15);
        _restoring = false;
        _mfp.RestoreState(snapshot.Mfp);
        UpdatePrinterBusy();
        _cpu?.SetInterruptLevel(InterruptLevel);
    }

    private void WriteYmRegister(byte value)
    {
        if (_ym.SelectedRegister == 7)
        {
            _printerPortAOutput = (value & 0x40) != 0;
            _printerPortBOutput = (value & 0x80) != 0;
            _printerStrobeHigh = (_ym.ReadRegister(14) & 0x20) != 0;
            _configuringPsgDirections = true;
        }
        try { _ym.WriteRegister(_ym.SelectedRegister, value); }
        finally { _configuringPsgDirections = false; }
    }

    private void OnPsgPortAOutput(byte value)
    {
        bool strobeHigh = (value & 0x20) != 0;
        if (!_restoring && !_configuringPsgDirections && _printerCapture is not null && _printerPortAOutput && _printerPortBOutput && _printerStrobeHigh && !strobeHigh)
            _printerCapture.Add(_printerData);
        _printerStrobeHigh = strobeHigh;
    }

    private void OnPsgPortBOutput(byte value) => _printerData = value;

    private void OnPrinterCaptureChanged() => UpdatePrinterBusy();

    private void UpdatePrinterBusy()
    {
        byte gpip = _mfp.GpipInput;
        _mfp.GpipInput = PrinterBusy ? (byte)(gpip | 1) : (byte)(gpip & 0xFE);
    }

    private byte ReadRamByte(uint address) => address < _ram.Length ? _ram[address] : (byte)0xFF;
    private void WriteRamByte(uint address, byte value) { if (address < _ram.Length) _ram[address] = value; }
    private static bool IsUser(M68kFunctionCode fc) => fc is M68kFunctionCode.UserData or M68kFunctionCode.UserProgram;

    // 520/1040 ST has no blitter ($FF8A00-$FF8A3F): TOS detects it by the bus error. Reading $FF instead
    // left EmuTOS waiting forever on the busy bit of $FF8A3C (empty menu bar, no mouse pointer).
    // perf-reviewed 2026-12-08: one range test on the I/O path only (Release, best of 7, 20M reads): RAM 26.0 -> 26.1 ms,
    // ROM 25.5 -> 25.5 ms, palette 54.5 -> 59.9 ms, MFP 66.5 -> 71.3 ms.
    private static bool IsAbsentBlitter(uint address) => address is >= 0x00FF_8A00 and <= 0x00FF_8A3F;
}
