using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Svi;

public sealed record SviBusSnapshot(
    byte[] Ram,
    byte[] RomBank,
    int SelectedRomBank,
    long FrameCycle,
    int NextLine,
    bool VdpIntPending,
    SviCassetteState? Cassette = null,
    Wd1793Snapshot? Fdc = null,
    Uart8250State? Uart = null,
    bool DiskEnabled = false,
    byte DiskSelect = 0,
    byte Density = 0,
    byte PrinterData = 0,
    bool PrinterStrobe = true,
    byte PpiPortC = 0,
    bool SerialEnabled = false,
    bool PrinterEnabled = false,
    CassetteSignalState? TapeRecording = null,
    Svi80ColumnState? Column80 = null,
    Svi701ModemState? Modem = null,
    bool ModemEnabled = false);

public sealed partial class SviBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput, IMatrixKeyboard
{
    public const int ClockHz = 3_579_545;
    private const int FdcByteCycles = (int)(ClockHz * 32L / 1_000_000); // 32 µs per MFM byte
    public const int CyclesPerLine = 228;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int RomSize = 32 * 1024;
    public const int RamSize318 = 32 * 1024;
    public const int RamSize328 = 64 * 1024;

    private readonly byte[] _rom = new byte[RomSize];
    private readonly byte[] _ram = new byte[RamSize318];
    private readonly byte[] _lowRam = new byte[RamSize318];
    private byte[] _lowRom;
    private byte[] _lowMemory;
    private readonly bool _isSvi318;
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame = new uint[Tms9918a.FrameSize];
    private readonly Lock _frameLock = new();
    
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[,] _keyMatrix = new bool[11, 8];
    private readonly MatrixKeyboardMap _keyboardMap;
    private readonly Queue<(PcKey Key, PcKeyModifiers Modifiers)> _typedKeys = new();
    private (PcKey Key, PcKeyModifiers Modifiers)? _typedKey;
    private int _typedDelay;
    private readonly PcmRing _pcm = new();
    private byte _ppiPortCOut;
    private byte[] _cartridge = [];
    private IInterruptible? _cpu;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private int _resetRequested;
    private int _selectedRomBank;
    private byte _diskSelect, _density, _printerData;
    private bool _printerStrobe = true;
    private bool _diskEnabled;

    public SviBus(byte[]? biosRom = null, bool isSvi318 = false)
    {
        _isSvi318 = isSvi318;
        if (biosRom is not null)
        {
            Array.Copy(biosRom, 0, _rom, 0, Math.Min(biosRom.Length, RomSize));
        }
        else
        {
            _rom[0] = 0xF3;
            _rom[1] = 0x18;
            _rom[2] = 0xFE;
        }
        _lowRom = _lowMemory = _rom;

        Vdp = new Tms9918a();
        Psg = new Ay38910(ClockHz);
        Psg.AttachOutput(_pcm);
        Fdc = new Wd1793(byteCycles: FdcByteCycles, cpuClockHz: ClockHz);
        Uart = new Uart8250(() => { }, ClockHz, 0x28, 3_072_000);
        Psg.PortBOutput += value =>
        {
            _selectedRomBank = value;
            UpdateLowMemory();
        };
        _keyboardMap = BuildKeyboardMap();
        Reset();
    }

    public string Name => "Spectravideo SVI Bus";
    public Tms9918a Vdp { get; }
    public Ay38910 Psg { get; }
    public SviCassetteDeck Cassette { get; } = new();
    public CassetteSignalRecorder TapeRecorder { get; } = new();
    public Wd1793 Fdc { get; private set; }
    public Uart8250 Uart { get; private set; }
    public Svi701Modem Modem { get; } = new(() => { });
    public bool ModemEnabled { get; private set; }

    public void SetModemEnabled(bool enabled)
    {
        ModemEnabled = enabled;
        if (!enabled) Modem.Reset();
        UpdateIrq();
    }

    private void UpdateIrq() => _cpu?.SetIrq(Vdp.IntPending || (ModemEnabled && Modem.InterruptActive));
    public bool DiskEnabled => _diskEnabled;
    public bool SerialEnabled { get; set; }
    public bool PrinterEnabled { get; set; }
    public Action<byte>? PrinterByte { get; set; }
    public Func<bool>? PrinterReady { get; set; }

    public void SetDiskEnabled(bool enabled)
    {
        _diskEnabled = enabled;
        UpdateLowMemory();
        if (!enabled) Fdc.MotorOn = false;
    }

    private void UpdateLowMemory() => _lowMemory =
        (_selectedRomBank & 2) == 0 && (!_isSvi318 || _diskEnabled) ? _lowRam : _lowRom;

    private void UpdateCartridgeRom()
    {
        _lowRom = _rom;
        if (_cartridge.Length > 0)
        {
            _lowRom = (byte[])_rom.Clone();
            for (int i = 0x4000; i < RomSize; i++)
                _lowRom[i] = _cartridge[(i - 0x4000) % _cartridge.Length];
        }
        UpdateLowMemory();
    }

    private byte[] CaptureRam()
    {
        byte[] data = new byte[RamSize328];
        _ram.CopyTo(data, 0);
        _lowRam.CopyTo(data, RamSize318);
        return data;
    }
    public bool IsSvi318 => _isSvi318;
    public bool HasCartridge => _cartridge.Length > 0;

    public (int Width, int Height) FrameSize => Use80ColumnDisplay
        ? (Column80FrameWidth, Column80FrameHeight) : (Tms9918a.FrameWidth, Tms9918a.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int SampleRate => Ay38910.SampleRateHz;
    public bool HasAudioStream => true;
    public int JoystickPorts => 2;

    public void AttachCpu(IInterruptible cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpu = cpu;
    }

    public void Reset()
    {
        ClearTypedKeys();
        _column80Bank = 0;
        _column80Crtc.Reset();
        Array.Clear(_ram);
        Array.Clear(_lowRam);
        Vdp.Reset();
        Psg.Reset();
        _frameCycle = 0;
        _nextLine = 0;
        _selectedRomBank = 0xFF;
        UpdateLowMemory();
        _ppiPortCOut = 0x10;
        _diskSelect = _density = _printerData = 0;
        _printerStrobe = true;
        Fdc = new Wd1793(byteCycles: FdcByteCycles, cpuClockHz: ClockHz) { MotorOn = false };
        Uart = new Uart8250(() => { }, ClockHz, 0x28, 3_072_000);
        Modem.Reset();
        Cassette.Control("stop");
        TapeRecorder.Stop();
        Vdp.RenderFramePreserveStatus(_indices);
        UpdateIrq();
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    // perf-reviewed 2026-12-20: Release Z80 JP loop, 120 frames, best of five,
    // 95.257 ms before / 94.932 ms after across three runs. 40 B each from Stopwatch.
    public byte Read(ushort address)
    {
        if (Column80Mapped(address)) return _column80Ram[address & 0x7ff];
        if (address < 0x8000)
        {
            return _lowMemory[address];
        }
        else
        {
            int ramAddr = address - 0x8000;
            if (_isSvi318 && ramAddr >= RamSize318)
            {
                return 0xFF;
            }
            return _ram[ramAddr % _ram.Length];
        }
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (Column80Mapped(address)) { _column80Ram[address & 0x7ff] = value; return; }
        if (address < 0x8000 && ReferenceEquals(_lowMemory, _lowRam))
        {
            _lowRam[address] = value;
            return;
        }
        if (address >= 0x8000)
        {
            int ramAddr = address - 0x8000;
            if (!_isSvi318 || ramAddr < RamSize318)
            {
                _ram[ramAddr % _ram.Length] = value;
            }
        }
    }

    public byte In(ushort port)
    {
        byte p = (byte)(port & 0xFF);
        if (Is80ColumnEnabled && p == 0x51) return _column80Crtc.Read(1);
        if (ModemEnabled && p is >= 0x20 and <= 0x27)
        {
            byte value = Modem.In(p);
            UpdateIrq();
            return value;
        }
        return p switch
        {
            0x12 when PrinterEnabled => (byte)(PrinterReady?.Invoke() == false ? 1 : 0),
            >= 0x28 and <= 0x2F when SerialEnabled => Uart.In(p),
            >= 0x30 and <= 0x33 when _diskEnabled => Fdc.In(p),
            0x34 when _diskEnabled => (byte)((Fdc.Drq ? 0x80 : 0) | (Fdc.InterruptRequest ? 0x40 : 0)),
            0x84 => Vdp.Read((ushort)(p & 1)),
            0x85 => ReadVdpStatus(),
            0x90 => ReadPsg(),
            0x98 => ReadPpiPortA(),
            0x99 => ReadPpiPortB(),
            0x9A => _ppiPortCOut,
            _ => 0xFF
        };
    }

    public void Out(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);
        if (ModemEnabled && p is >= 0x20 and <= 0x27)
        {
            Modem.Out(p, value);
            UpdateIrq();
            return;
        }
        if (Is80ColumnEnabled)
        {
            if (p == 0x50) { _column80Crtc.Write(0, value); return; }
            if (p == 0x51) { _column80Crtc.Write(1, value); return; }
            if (p == 0x58) { _column80Bank = (byte)(value & 1); return; }
        }
        switch (p)
        {
            case 0x10 when PrinterEnabled: _printerData = value; break;
            case 0x11 when PrinterEnabled:
                bool strobe = (value & 1) != 0;
                if (_printerStrobe && !strobe) PrinterByte?.Invoke(_printerData);
                _printerStrobe = strobe;
                break;
            case >= 0x28 and <= 0x2F when SerialEnabled: Uart.Out(p, value); break;
            case >= 0x30 and <= 0x33 when _diskEnabled: Fdc.Out(p, value); break;
            case 0x34 when _diskEnabled:
                _diskSelect = value;
                if ((value & 1) != 0) Fdc.SelectedDrive = 0;
                else if ((value & 2) != 0) Fdc.SelectedDrive = 1;
                Fdc.MotorOn = (value & ((value & 1) != 0 ? 4 : 8)) != 0 && (value & 3) != 0;
                break;
            case 0x38 when _diskEnabled:
                _density = value;
                Fdc.SelectedSide = (value >> 1) & 1;
                break;
            case 0x80 or 0x81:
                Vdp.Write((ushort)(p & 1), value);
                UpdateIrq();
                break;
            case 0x88:
                Psg.Out(0, value);
                break;
            case 0x8C:
                Psg.Out(1, value);
                break;
            case 0x96 or 0x9A:
                _ppiPortCOut = value;
                break;
            case 0x97 or 0x9B:
                if ((value & 0x80) == 0)
                {
                    int bit = (value >> 1) & 0x07;
                    if ((value & 0x01) != 0) _ppiPortCOut |= (byte)(1 << bit);
                    else _ppiPortCOut &= (byte)~(1 << bit);
                }
                else _ppiPortCOut = 0; // Mode set clears the 8255 output latches.
                break;
        }
    }

    // perf-reviewed 2026-12-20: Release, 5M reads, 29.49 -> 29.59 ms, 40 B (stopwatch).
    private byte ReadPpiPortA()
    {
        int b = 0xCF;
        if ((_joysticks[0] & JoystickButtons.Fire) == 0) b |= 0x10;
        if ((_joysticks[1] & JoystickButtons.Fire) == 0) b |= 0x20;
        if (!Cassette.InputHigh) b &= ~0x80;
        // Cassette ready is active low on PPI port A, bit 6.
        if ((Cassette.HasTape && Cassette.Playing) || TapeRecorder.IsRecording) b &= ~0x40;
        return (byte)b;
    }

    private byte ReadPsg()
    {
        int value = 0xFF;
        for (int i = 0; i < 2; i++)
        {
            JoystickButtons j = _joysticks[i];
            if ((j & JoystickButtons.Up) != 0) value &= ~(1 << (i * 4));
            if ((j & JoystickButtons.Down) != 0) value &= ~(2 << (i * 4));
            if ((j & JoystickButtons.Left) != 0) value &= ~(4 << (i * 4));
            if ((j & JoystickButtons.Right) != 0) value &= ~(8 << (i * 4));
        }
        Psg.PortAInput = (byte)value;
        return Psg.In(0);
    }

    private byte ReadPpiPortB()
    {
        byte b = 0xFF;
        int row = _ppiPortCOut & 0x0F;
        if (row < 11)
        {
            for (int col = 0; col < 8; col++)
            {
                if (_keyMatrix[row, col])
                {
                    b &= (byte)~(1 << col);
                }
            }
        }
        return b;
    }

    // perf-reviewed 2026-12-20: Release, 120 frames, 124.82 -> 123.62 ms with idle text queue, 40 B (stopwatch).
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        Psg.Advance(cycles);
        if (Is80ColumnEnabled) _column80Crtc.Advance(cycles);
        if (TapeRecorder.IsRecording)
            TapeRecorder.Advance(cycles, (_ppiPortCOut & 0x20) != 0, (_ppiPortCOut & 0x10) == 0);
        if (Cassette.Playing) Cassette.Advance(cycles, (_ppiPortCOut & 0x10) == 0);
        if (_diskEnabled) Fdc.Advance(cycles);
        if (SerialEnabled) Uart.Advance(cycles);
        if (ModemEnabled) { Modem.Advance(cycles); UpdateIrq(); }

        _frameCycle += cycles;
        while (true)
        {
            while (_nextLine < 192 && _frameCycle >= (_nextLine + 1) * CyclesPerLine)
            {
                Vdp.RenderLine(_indices, _nextLine);
                if (++_nextLine == 192)
                {
                    Vdp.EndFrame(_indices);
                    UpdateIrq();
                    PublishFrame();
                }
            }

            if (_frameCycle < CyclesPerFrame)
            {
                break;
            }

            _frameCycle -= CyclesPerFrame;
            _nextLine = 0;
            if (_typedKey.HasValue || _typedKeys.Count != 0) StepTypedKeys();
        }
    }

    private byte ReadVdpStatus()
    {
        byte status = Vdp.Read(1);
        UpdateIrq();
        return status;
    }

    public void InsertCartridge(byte[] romData)
    {
        ArgumentNullException.ThrowIfNull(romData);
        _cartridge = (byte[])romData.Clone();
        UpdateCartridgeRom();
        Interlocked.Exchange(ref _resetRequested, 1);
    }

    public void EjectCartridge()
    {
        _cartridge = [];
        UpdateCartridgeRom();
        Interlocked.Exchange(ref _resetRequested, 1);
    }

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ValidatePort(port);
        _joysticks[port - 1] = buttons;
    }

    public JoystickButtons GetJoystick(int port)
    {
        ValidatePort(port);
        return _joysticks[port - 1];
    }

    public void SetKey(string keyName, bool pressed)
    {
        if (PcKeyParser.TryParse(keyName, out PcKey key))
        {
            _ = SetPcKey(key, PcKeyModifiers.None, pressed);
        }
    }

    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed) =>
        _keyboardMap.SetPcKey(key, modifiers, pressed);

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<(PcKey, PcKeyModifiers)> keys = [];
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\n' && i > 0 && text[i - 1] == '\r') continue;
            PcKey key;
            PcKeyModifiers modifiers = PcKeyModifiers.None;
            if (ch is >= 'A' and <= 'Z') key = PcKey.A + (ch - 'A');
            else if (ch is >= 'a' and <= 'z') key = PcKey.A + (ch - 'a');
            else if (ch is >= '0' and <= '9') key = PcKey.D0 + (ch - '0');
            else if (ch == ' ') key = PcKey.Space;
            else if (ch is '\r' or '\n') key = PcKey.Enter;
            else if (ch == '"') { key = PcKey.OemQuotes; modifiers = PcKeyModifiers.Shift; }
            else return false;
            keys.Add((key, modifiers));
        }
        if (keys.Count == 0 || _typedKeys.Count + keys.Count > 256) return false;
        foreach (var key in keys) _typedKeys.Enqueue(key);
        return true;
    }

    private void StepTypedKeys()
    {
        if (_typedDelay > 0) { _typedDelay--; return; }
        if (_typedKey is { } active)
        {
            _keyboardMap.SetPcKey(active.Key, active.Modifiers, false);
            _typedKey = null;
        }
        else if (_typedKeys.TryDequeue(out var next))
        {
            _keyboardMap.SetPcKey(next.Key, next.Modifiers, true);
            _typedKey = next;
        }
        _typedDelay = 4;
    }

    private void ClearTypedKeys()
    {
        if (_typedKey is { } active) _keyboardMap.SetPcKey(active.Key, active.Modifiers, false);
        _typedKey = null;
        _typedKeys.Clear();
        _typedDelay = 0;
    }

    public void ReleaseAllKeys() => _keyboardMap.ReleaseAll();

    private MatrixKeyboardMap BuildKeyboardMap() =>
        // Spectravideo SVI-318/328 11x8 keyboard matrix (active-low columns on PPI Port B)
        new MatrixKeyboardMap(11, 8, (r, c, down) => _keyMatrix[r, c] = down)
            .Map(PcKey.D0, 0, 0).Map(PcKey.D1, 0, 1).Map(PcKey.D2, 0, 2).Map(PcKey.D3, 0, 3)
            .Map(PcKey.D4, 0, 4).Map(PcKey.D5, 0, 5).Map(PcKey.D6, 0, 6).Map(PcKey.D7, 0, 7)
            .Map(PcKey.D8, 1, 0).Map(PcKey.D9, 1, 1).Map(PcKey.OemSemicolon, 1, 2).Map(PcKey.OemQuotes, 1, 3)
            .Map(PcKey.OemComma, 1, 4).Map(PcKey.OemPlus, 1, 5).Map(PcKey.OemPeriod, 1, 6).Map(PcKey.OemQuestion, 1, 7)
            .Map(PcKey.OemMinus, 2, 0).Map(PcKey.A, 2, 1).Map(PcKey.B, 2, 2).Map(PcKey.C, 2, 3)
            .Map(PcKey.D, 2, 4).Map(PcKey.E, 2, 5).Map(PcKey.F, 2, 6).Map(PcKey.G, 2, 7)
            .Map(PcKey.H, 3, 0).Map(PcKey.I, 3, 1).Map(PcKey.J, 3, 2).Map(PcKey.K, 3, 3)
            .Map(PcKey.L, 3, 4).Map(PcKey.M, 3, 5).Map(PcKey.N, 3, 6).Map(PcKey.O, 3, 7)
            .Map(PcKey.P, 4, 0).Map(PcKey.Q, 4, 1).Map(PcKey.R, 4, 2).Map(PcKey.S, 4, 3)
            .Map(PcKey.T, 4, 4).Map(PcKey.U, 4, 5).Map(PcKey.V, 4, 6).Map(PcKey.W, 4, 7)
            .Map(PcKey.X, 5, 0).Map(PcKey.Y, 5, 1).Map(PcKey.Z, 5, 2).Map(PcKey.OemOpenBrackets, 5, 3)
            .Map(PcKey.OemPipe, 5, 4).Map(PcKey.OemCloseBrackets, 5, 5).Map(PcKey.Backspace, 5, 6).Map(PcKey.Up, 5, 7)
            .Map(PcKey.LeftShift, 6, 0).Map(PcKey.RightShift, 6, 0)
            .Map(PcKey.LeftCtrl, 6, 1).Map(PcKey.RightCtrl, 6, 1)
            .Map(PcKey.Escape, 6, 4).Map(PcKey.Enter, 6, 6).Map(PcKey.Left, 6, 7)
            .Map(PcKey.F1, 7, 0).Map(PcKey.F2, 7, 1).Map(PcKey.F3, 7, 2).Map(PcKey.F4, 7, 3)
            .Map(PcKey.F5, 7, 4).Map(PcKey.Delete, 7, 5).Map(PcKey.Insert, 7, 6).Map(PcKey.Down, 7, 7)
              .Map(PcKey.Space, 8, 0).Map(PcKey.Tab, 8, 1).Map(PcKey.CapsLock, 8, 3).Map(PcKey.Right, 8, 6)
              .MapChord(PcKey.OemQuotes, PcKeyModifiers.Shift, 1, 3, new MatrixKeyPosition(6, 0))
              .MapChord(PcKey.D2, PcKeyModifiers.Shift, 1, 3, new MatrixKeyPosition(6, 0));

    public int ReadAudioStream(Span<float> buffer)
    {
        Span<short> shortBuffer = stackalloc short[buffer.Length];
        int count = ReadSamples(shortBuffer);
        for (int i = 0; i < count; i++)
        {
            buffer[i] = shortBuffer[i] / 32768f;
        }
        return count;
    }

    public int ReadSamples(Span<short> destination) => _pcm.Read(destination);

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be 1 or 2.");
        }
    }

    private void PublishFrame()
    {
        if (Use80ColumnDisplay) { Publish80ColumnFrame(); return; }
        ReadOnlySpan<uint> palette = Tms9918a.Palette;
        lock (_frameLock)
        {
            for (int i = 0; i < _indices.Length; i++)
            {
                _frame[i] = palette[_indices[i]];
            }
            _frameVersion++;
        }
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        lock (_frameLock)
        {
            if (Use80ColumnDisplay)
            {
                if (argb.Length < _column80Frame.Length) return 0;
                _column80Frame.CopyTo(argb);
                return _frameVersion;
            }
            if (argb.Length < _frame.Length)
            {
                return 0;
            }
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public SviBusSnapshot CaptureState() => new(
        CaptureRam(),
        (byte[])_rom.Clone(),
        _selectedRomBank,
        _frameCycle,
        _nextLine,
        false, Cassette.Capture(), Fdc.CaptureState(), Uart.CaptureState(), _diskEnabled,
        _diskSelect, _density, _printerData, _printerStrobe, _ppiPortCOut, SerialEnabled, PrinterEnabled, TapeRecorder.Capture(), Capture80Column(),
        Modem.CaptureState(), ModemEnabled);

    public void RestoreState(SviBusSnapshot snapshot)
    {
        ClearTypedKeys();
        ArgumentNullException.ThrowIfNull(snapshot);
        Restore80Column(snapshot.Column80);
        snapshot.Ram.AsSpan(0, RamSize318).CopyTo(_ram);
        snapshot.Ram.AsSpan(RamSize318, RamSize318).CopyTo(_lowRam);
        snapshot.RomBank.CopyTo(_rom, 0);
        _selectedRomBank = snapshot.SelectedRomBank;
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        if (snapshot.Cassette is not null) Cassette.Restore(snapshot.Cassette);
        if (snapshot.TapeRecording is { } recording) TapeRecorder.Restore(recording);
        _diskEnabled = snapshot.DiskEnabled;
        UpdateCartridgeRom();
        _diskSelect = snapshot.DiskSelect;
        _density = snapshot.Density;
        _printerData = snapshot.PrinterData;
        _printerStrobe = snapshot.PrinterStrobe;
        _ppiPortCOut = snapshot.PpiPortC;
        SerialEnabled = snapshot.SerialEnabled;
        PrinterEnabled = snapshot.PrinterEnabled;
        if (snapshot.Fdc is not null) Fdc.RestoreState(snapshot.Fdc);
        if (snapshot.Uart is not null) Uart.RestoreState(snapshot.Uart);
        ModemEnabled = snapshot.ModemEnabled;
        if (snapshot.Modem is { } modem) Modem.RestoreState(modem);
        else Modem.Reset();
        UpdateIrq();
    }
}
