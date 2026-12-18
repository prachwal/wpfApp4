using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Machines.X68000;

public sealed record X68000BusSnapshot(byte[] Ram, byte[] Sram, byte[] Gvram, byte[] Tvram, ushort[] TextPalette,
    bool IplOverlay, bool BusError, byte[]? Mfp = null, Scc8530Snapshot? Scc = null, bool SramWriteEnabled = false,
    byte[]? KeyboardBytes = null, int KeyboardIndex = 0, long KeyboardCycleRemainder = 0, bool KeyboardTransmitEnabled = false, bool KeyboardEnabled = false,
    ushort[]? CrtcRegisters = null, byte[]? Joysticks = null, byte PpiControl = 0x92, byte PpiPortC = 0x0B, X68000RtcState? Rtc = null,
    X68000OpmSnapshot? Opm = null, X68000CrtcState? Crtc = null, X68000StorageState? Storage = null, X68000AdpcmState? Adpcm = null,
    X68000SpriteState? Sprite = null);

/// <summary>Verified CZ-600C memory subset. Function code is accepted but no unverified privilege policy is invented.</summary>
public sealed class X68000Bus : IM68kBus, IDevice
{
    public const uint AddressMask = 0x00FF_FFFF;
    public const uint IplBase = 0x00FE_0000;
    public const uint IplOverlayBase = 0x00FF_0000;
    public const uint CgRomBase = 0x00F0_0000;
    public const uint GvramBase = 0x00C0_0000;
    public const uint TvramBase = 0x00E0_0000;
    public const uint TextPaletteBase = 0x00E8_2200;
    public const uint MfpBase = 0x00E8_8000;
    public const uint RtcBase = 0x00E8_A000;
    public const uint SystemPortBase = 0x00E8_E000;
    public const uint CrtcBase = 0x00E8_0000;
    public const uint SccBase = 0x00E9_8000;
    public const uint PpiBase = 0x00E9_A000;
    public const uint SramBase = 0x00ED_0000;

    private readonly byte[] _iplRom;
    private readonly byte[] _cgRom;
    private readonly byte[] _ram;
    private readonly byte[] _sram = new byte[X68000Profile.SramBytes];
    private readonly byte[] _gvram = new byte[X68000Profile.GvramBytes];
    private readonly byte[] _tvram = new byte[X68000Profile.TvramBytes];
    private readonly ushort[] _textPalette = new ushort[256];
    private readonly X68000SpriteVideo _spriteVideo = new();
    private readonly ushort[] _crtcRegisters = new ushort[24];
    private readonly byte[] _joysticks = [0xFF, 0xFF];
    private readonly Mfp68901 _mfp;
    private readonly int _cpuClockHz;
    private readonly Scc8530 _scc = new();
    private readonly X68000Opm _opm = new();
    private readonly X68000Rtc _rtc;
    private readonly X68000Crtc _crtc;
    private readonly X68000Storage _storage;
    private readonly X68000Adpcm _adpcm;
    private Cpu68000? _cpu;
    private bool _overlay = true;
    private bool _busError;
    private bool _sramWriteEnabled;
    private byte[] _keyboardBytes = [];
    private int _keyboardIndex;
    private long _keyboardCycleRemainder;
    private bool _keyboardTransmitEnabled;
    private bool _keyboardEnabled;
    private byte _ppiControl = 0x92;
    private byte _ppiPortC = 0x0B;

    public X68000Bus(X68000Profile profile, byte[] iplRom, byte[] cgRom, Mfp68901? mfp = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(iplRom);
        ArgumentNullException.ThrowIfNull(cgRom);
        if (iplRom.Length != X68000Profile.IplRomBytes) throw new ArgumentException("X68000 IPL ROM must be 128 KiB.", nameof(iplRom));
        if (cgRom.Length != X68000Profile.CgRomBytes) throw new ArgumentException("X68000 CGROM must be 768 KiB.", nameof(cgRom));
        if (profile.RamBytes != 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(profile));
        _iplRom = (byte[])iplRom.Clone(); _cgRom = (byte[])cgRom.Clone(); _ram = new byte[profile.RamBytes];
        _mfp = mfp ?? new Mfp68901(profile.CpuClockHz, 4_000_000, serialClockFromTimerB: true);
        // MAME x68k machine_reset drives GPIP2 low for the power switch during startup.
        _mfp.GpipInput = (byte)(_mfp.GpipInput & ~4);
        _rtc = new X68000Rtc(profile.CpuClockHz);
        _cpuClockHz = profile.CpuClockHz;
        ResetCrtcRegisters();
        _crtc = new X68000Crtc(_crtcRegisters, _tvram, _mfp, _cpuClockHz);
        _storage = new X68000Storage(this, _cpuClockHz);
        _adpcm = new X68000Adpcm(_cpuClockHz, _storage);
        _adpcm.Configure(_ppiPortC, _opm.AdpcmHalfClock);
        _mfp.Transmitted += HandleKeyboardCommand;
    }

    public byte[] Ram => _ram;
    public Mfp68901 Mfp => _mfp;
    public Scc8530 Scc => _scc;
    public X68000Opm Opm => _opm;
    public X68000Storage Storage => _storage;
    public X68000Adpcm Adpcm => _adpcm;
    public string Name => "X68000 bus devices";
    public byte[] Sram => _sram;
    public byte[] Gvram => _gvram;
    public byte[] Tvram => _tvram;
    public ReadOnlySpan<ushort> TextPalette => _textPalette;
    public X68000SpriteVideo SpriteVideo => _spriteVideo;
    public ReadOnlySpan<ushort> CrtcRegisters => _crtcRegisters;
    public bool IplOverlayEnabled => _overlay;
    public ReadOnlySpan<byte> CgRom => _cgRom;

    public byte Read(uint address) => ReadByte(address & AddressMask, M68kFunctionCode.SupervisorData);
    public void Write(uint address, byte value) => WriteByte(address & AddressMask, value, M68kFunctionCode.SupervisorData);

    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (_overlay && address < 0x0001_0000) return _iplRom[0x1_0000 + (int)address];
        if (address < (uint)_ram.Length) return _ram[(int)address];
        if (address is >= GvramBase and < 0x00E0_0000) return ReadGraphicsByte(address - GvramBase);
        if (address is >= TvramBase and < 0x00E8_0000) return _tvram[(int)(address - TvramBase)];
        if ((address is >= 0xEB0000 and < 0xEC0000 or >= 0xE82000 and < 0xE82200 or >= 0xE82400 and < 0xE83E00)
            && _spriteVideo.TryRead(address, out byte videoByte)) return videoByte;
        if (address is >= CrtcBase and < CrtcBase + 0x30)
        {
            int index = (int)((address - CrtcBase) >> 1);
            ushort register = index switch
            {
                9 => 0,
                >= 10 and <= 13 => (ushort)(_crtcRegisters[index] & 0x03FF),
                >= 14 and <= 19 => (ushort)(_crtcRegisters[index] & 0x01FF),
                _ => _crtcRegisters[index]
            };
            return (address & 1) == 0 ? (byte)(register >> 8) : (byte)register;
        }
        if (address is CrtcBase + 0x480 or CrtcBase + 0x481)
            return (address & 1) == 0 ? (byte)(_crtc.Operation >> 8) : (byte)_crtc.Operation;
        if (address is >= MfpBase + 1 and <= MfpBase + 0x2F) return (address & 1) != 0 ? _mfp.Read((int)((address - MfpBase - 1) >> 1)) : (byte)0xFF;
        if (address is X68000Opm.AddressPort or X68000Opm.DataPort) return _opm.ReadStatus();
        if (address is 0xE92001 or 0xE92003) return _adpcm.Status;
        if (address is >= 0xE84000 and < 0xE86000 or >= 0xE94000 and <= 0xE94007 or >= 0xE9C000 and < 0xE9E000) return _storage.Read(address);
        if (address is >= RtcBase and < RtcBase + 0x2000) return _rtc.Read(address - RtcBase);
        if (address is >= PpiBase and < PpiBase + 0x2000)
        {
            if ((address & 1) == 0) return 0xFF;
            return ((address - PpiBase) & 7) switch
            {
                1 => (_ppiControl & 0x10) != 0 ? _joysticks[0] : (byte)0xFF,
                3 => (_ppiControl & 0x02) != 0 ? _joysticks[1] : (byte)0xFF,
                5 => _ppiPortC,
                7 => _ppiControl,
                _ => 0xFF
            };
        }
        if (address is >= SccBase and < SccBase + 0x2000 && (address & 1) != 0)
        {
            return (address & 7) switch
            {
                1 => _scc.ReadControl(1),
                3 => _scc.ReadData(1),
                5 => _scc.ReadControl(0),
                7 => _scc.ReadData(0),
                _ => 0xFF
            };
        }
        if (address is >= TextPaletteBase and < TextPaletteBase + 512)
        {
            ushort color = _textPalette[(address - TextPaletteBase) >> 1];
            return (address & 1) == 0 ? (byte)(color >> 8) : (byte)color;
        }
        if (address is >= SramBase and < SramBase + X68000Profile.SramBytes) return _sram[(int)(address - SramBase)];
        if (address == SystemPortBase + 0x0D) return 0xFF; // System Port #7 is write-only.
        if (address is >= CgRomBase and < CgRomBase + X68000Profile.CgRomBytes) return _cgRom[(int)(address - CgRomBase)];
        if (address is >= IplBase and <= 0x00FF_FFFF)
        {
            if (address >= IplOverlayBase) _overlay = false;
            return _iplRom[(int)(address - IplBase)];
        }
        return 0xFF;
    }

    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (address < (uint)_ram.Length) { _ram[(int)address] = value; return; }
        if (address is >= GvramBase and < 0x00E0_0000) { WriteGraphicsByte(address - GvramBase, value); return; }
        if (address is >= TvramBase and < 0x00E8_0000) { _crtc.WriteTextByte((int)(address - TvramBase), value); return; }
        if ((address is >= 0xEB0000 and < 0xEC0000 or >= 0xE82000 and < 0xE82200 or >= 0xE82400 and < 0xE83E00)
            && _spriteVideo.TryWrite(address, value)) return;
        if (address is >= CrtcBase and < CrtcBase + 0x30)
        {
            int register = (int)((address - CrtcBase) >> 1);
            ushort prior = _crtcRegisters[register];
            _crtcRegisters[register] = (address & 1) == 0
                ? (ushort)((prior & 0x00FF) | (value << 8))
                : (ushort)((prior & 0xFF00) | value);
            if (register <= 9 || register == 20) _crtc.Configure();
            UpdateInterruptLevel();
            return;
        }
        if (address is CrtcBase + 0x480 or CrtcBase + 0x481)
        {
            ushort prior = _crtc.Operation;
            _crtc.Operation = (address & 1) == 0 ? (ushort)((prior & 255) | value << 8) : (ushort)((prior & 0xFF00) | value);
            return;
        }
        if (address is >= MfpBase + 1 and <= MfpBase + 0x2F)
        {
            if ((address & 1) != 0) _mfp.Write((int)((address - MfpBase - 1) >> 1), value);
            UpdateInterruptLevel();
            return;
        }
        if (address == X68000Opm.AddressPort) { _opm.WriteAddress(value); return; }
        if (address == X68000Opm.DataPort) { _opm.WriteData(value); _adpcm.Configure(_ppiPortC, _opm.AdpcmHalfClock); SyncOpmIrq(); return; }
        if (address == 0xE92001) { _adpcm.Control(value); return; }
        if (address == 0xE92003) { _adpcm.WriteData(value); return; }
        if (address is >= 0xE84000 and < 0xE86000 or >= 0xE94000 and <= 0xE94007 or >= 0xE9C000 and < 0xE9E000)
        { _storage.Write(address, value); UpdateInterruptLevel(); return; }
        if (address is >= RtcBase and < RtcBase + 0x2000) { _rtc.Write(address - RtcBase, value); return; }
        if (address is >= PpiBase and < PpiBase + 0x2000)
        {
            if ((address & 1) == 0) return;
            switch ((address - PpiBase) & 7)
            {
                case 5: _ppiPortC = value; _adpcm.Configure(_ppiPortC, _opm.AdpcmHalfClock); break;
                case 7:
                    if ((value & 0x80) != 0) _ppiControl = value;
                    else
                    {
                        int bit = (value >> 1) & 7; byte mask = (byte)(1 << bit);
                        _ppiPortC = (value & 1) != 0 ? (byte)(_ppiPortC | mask) : (byte)(_ppiPortC & ~mask);
                        _adpcm.Configure(_ppiPortC, _opm.AdpcmHalfClock);
                    }
                    break;
            }
            return;
        }
        if (address is >= SccBase and < SccBase + 0x2000 && (address & 1) != 0)
        {
            switch (address & 7)
            {
                case 1: _scc.WriteControl(1, value); break;
                case 3: _scc.WriteData(1, value); break;
                case 5: _scc.WriteControl(0, value); break;
                case 7: _scc.WriteData(0, value); break;
                default: return;
            }
            UpdateInterruptLevel();
            return;
        }
        if (address is >= TextPaletteBase and < TextPaletteBase + 512)
        {
            int index = (int)((address - TextPaletteBase) >> 1); ushort prior = _textPalette[index];
            _textPalette[index] = (address & 1) == 0 ? (ushort)((prior & 0x00FF) | (value << 8)) : (ushort)((prior & 0xFF00) | value);
            return;
        }
        if (address == SystemPortBase + 0x07) { _keyboardTransmitEnabled = (value & 0x08) != 0; UpdateInterruptLevel(); return; }
        if (address == SystemPortBase + 0x0D) { _sramWriteEnabled = value == 0x31; return; }
        if (address is >= SramBase and < SramBase + X68000Profile.SramBytes)
        {
            if (_sramWriteEnabled) _sram[(int)(address - SramBase)] = value;
            return;
        }
    }

    private byte ReadGraphicsByte(uint offset)
    {
        int mode = _crtcRegisters[20];
        if ((mode & 0x0800) != 0) return offset < 0x80000 ? _gvram[(int)offset] : (byte)0xFF;
        int page = (int)(offset >> 19);
        int index = (int)(offset & 0x7FFFF);
        int depth = (mode >> 8) & 3;
        if (depth == 3) return page == 0 ? _gvram[index] : (byte)0xFF;
        if (depth == 2 || page >= (depth == 1 ? 2 : 4)) return 0xFF;
        if ((index & 1) == 0) return 0;
        int word = (_gvram[index - 1] << 8) | _gvram[index];
        return (byte)(depth == 1 ? (word >> (page * 8)) & 0xFF : (word >> (page * 4)) & 15);
    }

    private void WriteGraphicsByte(uint offset, byte value)
    {
        int mode = _crtcRegisters[20];
        if ((mode & 0x0800) != 0)
        {
            if (offset < 0x80000) _gvram[(int)offset] = value;
            return;
        }
        int page = (int)(offset >> 19);
        int index = (int)(offset & 0x7FFFF);
        int depth = (mode >> 8) & 3;
        if (depth == 3) { if (page == 0) _gvram[index] = value; return; }
        if (depth == 2 || page >= (depth == 1 ? 2 : 4) || (index & 1) == 0) return;
        if (depth == 1) { _gvram[index - page] = value; return; }
        int shift = page * 4;
        int target = index - (shift >= 8 ? 1 : 0);
        int bits = shift & 7;
        _gvram[target] = (byte)((_gvram[target] & ~(15 << bits)) | ((value & 15) << bits));
    }

    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 1) != 0) { _busError = true; return 0xFFFF; }
        return (ushort)((ReadByte(address, functionCode) << 8) | ReadByte((address + 1) & AddressMask, functionCode));
    }
    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 1) != 0) { _busError = true; return; }
        WriteByte(address, (byte)(value >> 8), functionCode); WriteByte((address + 1) & AddressMask, (byte)value, functionCode);
    }
    public byte AcknowledgeInterrupt(int level)
    {
        byte vector = level == 6 ? _mfp.Acknowledge() : (byte)0xFF;
        if (level == 5 && _scc.Irq) vector = 0x1D;
        if (level is 1 or 3) vector = _storage.Acknowledge(level);
        UpdateInterruptLevel();
        return vector;
    }
    public int InterruptLevel => Math.Max(Math.Max(_mfp.InterruptLevel, _scc.Irq ? 5 : 0), _storage.InterruptLevel);
    public void AttachCpu(Cpu68000 cpu) => _cpu = cpu;
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!X68000Keyboard.TryEncode(text, out byte[] bytes)) return false;
        _keyboardBytes = [.. _keyboardBytes.AsSpan(_keyboardIndex), .. bytes]; _keyboardIndex = 0;
        return true;
    }
    public void SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if ((uint)port >= 2) throw new ArgumentOutOfRangeException(nameof(port));
        _joysticks[port] = (byte)(0xFF & (up ? ~1 : 0xFF) & (down ? ~2 : 0xFF) & (left ? ~4 : 0xFF) & (right ? ~8 : 0xFF) & (fire ? ~0x20 : 0xFF));
    }
    private void HandleKeyboardCommand(byte command)
    {
        if ((command & 0xF8) == 0x48) _keyboardEnabled = (command & 0x01) != 0;
    }
    // perf-reviewed 2026-12-18: paired Release best-of-five, 1M Advance(10): baseline 25.2–33.1 ms, timed hardware 45.8–51.4 ms;
    // active FM 39.1–39.3 -> 45.2–47.9 ms. 0 B allocated. One-day advance 0.003 -> 0.035–0.336 ms.
    public void Advance(long cycles)
    {
        _mfp.Advance(cycles); _crtc.Advance(cycles); _scc.Advance(cycles); _rtc.Advance(cycles); _opm.Advance(cycles); SyncOpmIrq(); _storage.Advance(cycles); _adpcm.Advance(cycles);
        if (_keyboardIndex < _keyboardBytes.Length && _keyboardTransmitEnabled && _keyboardEnabled && _mfp.ReceiveEnabled && !_mfp.ReceiveBufferFull)
        {
            _keyboardCycleRemainder += cycles * 2400;
            long frameThreshold = (long)_cpuClockHz * 10;
            while (_keyboardIndex < _keyboardBytes.Length && _keyboardCycleRemainder >= frameThreshold && !_mfp.ReceiveBufferFull)
            {
                _keyboardCycleRemainder -= frameThreshold;
                _mfp.Receive(_keyboardBytes[_keyboardIndex++]);
            }
            if (_keyboardIndex == _keyboardBytes.Length) _keyboardCycleRemainder = 0;
        }
        UpdateInterruptLevel();
    }
    private void UpdateInterruptLevel() => _cpu?.SetInterruptLevel(InterruptLevel);
    public int ReadAudioSamples(Span<short> destination)
    {
        Span<short> adpcm = stackalloc short[256];
        int total = 0;
        while (total < destination.Length)
        {
            int count = _opm.ReadSamples(destination.Slice(total, Math.Min(256, destination.Length - total)));
            if (count == 0) break;
            int available = _adpcm.ReadSamples(adpcm[..count]);
            for (int i = 0; i < available; i++) destination[total + i] = (short)Math.Clamp(destination[total + i] + adpcm[i], short.MinValue, short.MaxValue);
            total += count;
        }
        return total;
    }

    public int ReadStereoSamples(Span<short> interleaved)
    {
        Span<short> adpcm = stackalloc short[512];
        int total = 0;
        while (total < interleaved.Length / 2)
        {
            int count = _opm.ReadStereoSamples(interleaved.Slice(total * 2, Math.Min(512, interleaved.Length - total * 2)));
            if (count == 0) break;
            int available = _adpcm.ReadStereoSamples(adpcm[..(count * 2)]);
            for (int i = 0; i < available * 2; i++)
                interleaved[total * 2 + i] = (short)Math.Clamp(interleaved[total * 2 + i] + adpcm[i], short.MinValue, short.MaxValue);
            total += count;
        }
        return total;
    }
    private void SyncOpmIrq()
    {
        byte pins = _opm.Irq ? (byte)(_mfp.GpipInput & ~8) : (byte)(_mfp.GpipInput | 8);
        if (pins != _mfp.GpipInput) _mfp.GpipInput = pins;
    }
    private void ResetCrtcRegisters()
    {
        Array.Clear(_crtcRegisters);
        // MAME's CRTC device_reset initializes the standard text-mode timing registers.
        _crtcRegisters[0] = 137; _crtcRegisters[1] = 14; _crtcRegisters[2] = 28; _crtcRegisters[3] = 124;
        _crtcRegisters[4] = 567; _crtcRegisters[5] = 5; _crtcRegisters[6] = 40; _crtcRegisters[7] = 552; _crtcRegisters[8] = 27;
    }
    public bool ConsumeBusError() { bool pending = _busError; _busError = false; return pending; }

    public void Reset() { _overlay = true; _busError = false; _sramWriteEnabled = false; _keyboardBytes = []; _keyboardIndex = 0; _keyboardCycleRemainder = 0; _keyboardTransmitEnabled = false; _keyboardEnabled = false; Array.Fill(_joysticks, (byte)0xFF); _ppiControl = 0x92; _ppiPortC = 0x0B; _rtc.Reset(); _opm.Reset(); _storage.Reset(); _adpcm.Reset(); _adpcm.Configure(_ppiPortC, _opm.AdpcmHalfClock); ResetCrtcRegisters(); _spriteVideo.Reset(); _mfp.Reset(); _mfp.GpipInput = (byte)(_mfp.GpipInput & ~4); _crtc.Reset(); _scc.Reset(); UpdateInterruptLevel(); }
    public X68000BusSnapshot Capture() => new((byte[])_ram.Clone(), (byte[])_sram.Clone(), (byte[])_gvram.Clone(), (byte[])_tvram.Clone(), (ushort[])_textPalette.Clone(), _overlay, _busError, _mfp.CaptureState(), _scc.Capture(), _sramWriteEnabled, (byte[])_keyboardBytes.Clone(), _keyboardIndex, _keyboardCycleRemainder, _keyboardTransmitEnabled, _keyboardEnabled, (ushort[])_crtcRegisters.Clone(), (byte[])_joysticks.Clone(), _ppiControl, _ppiPortC, _rtc.Capture(), _opm.Capture(), _crtc.Capture(), _storage.Capture(), _adpcm.Capture(), _spriteVideo.Capture());
    public void Restore(X68000BusSnapshot snapshot)
    {
        if (snapshot.Ram.Length != _ram.Length || snapshot.Sram.Length != _sram.Length || snapshot.Gvram.Length != _gvram.Length || snapshot.Tvram.Length != _tvram.Length || snapshot.TextPalette.Length is not (16 or 256) || snapshot.CrtcRegisters is { Length: not 24 } || snapshot.Joysticks is { Length: not 2 })
            throw new ArgumentException("Invalid X68000 bus snapshot.", nameof(snapshot));
        byte[] keyboardBytes = snapshot.KeyboardBytes ?? [];
        if (snapshot.KeyboardIndex < 0 || snapshot.KeyboardIndex > keyboardBytes.Length || snapshot.KeyboardCycleRemainder < 0 || snapshot.KeyboardCycleRemainder >= (long)_cpuClockHz * 10)
            throw new ArgumentException("Invalid X68000 keyboard snapshot.", nameof(snapshot));
        snapshot.Ram.CopyTo(_ram, 0); snapshot.Sram.CopyTo(_sram, 0); snapshot.Gvram.CopyTo(_gvram, 0); snapshot.Tvram.CopyTo(_tvram, 0); Array.Clear(_textPalette); snapshot.TextPalette.CopyTo(_textPalette, 0);
        _spriteVideo.Restore(snapshot.Sprite);
        if (snapshot.CrtcRegisters is null) ResetCrtcRegisters(); // Snapshots written before X3 had no CRTC state.
        else snapshot.CrtcRegisters.CopyTo(_crtcRegisters, 0);
        _crtc.Reset();
        if (snapshot.Crtc is not null) _crtc.Restore(snapshot.Crtc);
        if (snapshot.Joysticks is null) Array.Fill(_joysticks, (byte)0xFF); else snapshot.Joysticks.CopyTo(_joysticks, 0);
        _ppiControl = snapshot.PpiControl; _ppiPortC = snapshot.PpiPortC;
        if (snapshot.Rtc is null) _rtc.Reset(); else _rtc.Restore(snapshot.Rtc);
        if (snapshot.Opm is null) _opm.Reset(); else _opm.Restore(snapshot.Opm);
        if (snapshot.Storage is null) _storage.Reset(); else _storage.Restore(snapshot.Storage);
        _adpcm.Configure(_ppiPortC, _opm.AdpcmHalfClock);
        if (snapshot.Adpcm is null) _adpcm.Reset(); else _adpcm.Restore(snapshot.Adpcm);
        _adpcm.Configure(_ppiPortC, _opm.AdpcmHalfClock);
        if (snapshot.Mfp is not null) _mfp.RestoreState(snapshot.Mfp); else _mfp.Reset();
        if (snapshot.Scc is not null) _scc.Restore(snapshot.Scc); else _scc.Reset();
        _overlay = snapshot.IplOverlay; _busError = snapshot.BusError; _sramWriteEnabled = snapshot.SramWriteEnabled;
        _keyboardBytes = (byte[])keyboardBytes.Clone(); _keyboardIndex = snapshot.KeyboardIndex; _keyboardCycleRemainder = snapshot.KeyboardCycleRemainder; _keyboardTransmitEnabled = snapshot.KeyboardTransmitEnabled; _keyboardEnabled = snapshot.KeyboardEnabled;
        UpdateInterruptLevel();
    }
}
