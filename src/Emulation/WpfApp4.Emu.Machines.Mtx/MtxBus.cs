using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.Z80Sio;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Mtx;

public sealed record MtxBusSnapshot(
    byte[] Ram,
    byte[] Rom,
    byte[] Cartridge,
    byte PageRegister,
    long FrameCycle,
    int NextLine,
    bool Is512,
    Z80SioStateSnapshot? Serial = null,
    MtxTapeSnapshot? Tape = null,
    MtxCtcSnapshot? Ctc = null,
    Wd1793Snapshot? Fdc = null,
    byte SdxControl = 0,
    bool TapeMotor = false, bool TapeOutput = false, CassetteSignalState? Recording = null, MtxFdxState? Fdx = null,
    byte[]? FdxBootRom = null, bool FdxBootMapped = false, bool CommunicationsAttached = true,
    MtxFdxVideoState? FdxVideo = null);

public sealed class MtxBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput, IMatrixKeyboard
{
    public const int ClockHz = 4_000_000; // 4.0 MHz Z80
    private const int FdcByteCycles = (int)(ClockHz * 32L / 1_000_000); // 32 µs per MFM byte
    public const int CyclesPerLine = 228;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int RomSize = 8 * 1024; // 8 KB OS ROM
    public const int PagedRomSize = 8 * 1024; // 8 KB Paged ROM
    public const int Ram500Size = 32 * 1024;
    public const int Ram512Size = 64 * 1024;

    private readonly byte[] _osRom = new byte[RomSize];
    private readonly byte[] _pagedRom = new byte[PagedRomSize * 2];
    private readonly byte[] _ram = new byte[Ram512Size];
    private readonly bool _is512;
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame = new uint[Tms9918a.FrameSize];
    private readonly Lock _frameLock = new();

    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[,] _keyMatrix = new bool[8, 10];
    private readonly MatrixKeyboardMap _keyboardMap;
    private readonly Queue<(PcKey Key, PcKeyModifiers Modifiers)> _typedKeys = new();
    private (PcKey Key, PcKeyModifiers Modifiers)? _typedKey;
    private int _typedDelay;
    private byte[] _cartridge = [];
    private IInterruptible? _cpu;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private int _resetRequested;

    private byte _pageRegister; // Port 0x00: RELCPMH (bit 7) + ROM page (bits 4..6) + RAM page (bits 0..3)
    private byte _keyboardRowMask = 0xFF; // Active-low row select written to port 0x05
    private byte _printerData;
    private bool _printerStrobe;
    private readonly Z80Sio _serial = new();
    public bool CommunicationsAttached { get; private set; } = true;

    public void SetCommunicationsAttached(bool attached)
    {
        if (!attached && Fdx is not null) throw new InvalidOperationException("FDX requires the communications board.");
        if (CommunicationsAttached == attached) return;
        CommunicationsAttached = attached;
        _serial.Reset();
        UpdateInterrupt();
    }
    private readonly MtxCtc _ctc = new();
    private readonly Wd1793 _fdc = new(byteCycles: FdcByteCycles, cpuClockHz: ClockHz);
    private readonly IDiskImage?[] _disks = new IDiskImage?[4];
    private byte _sdxControl;
    private byte[]? _sdxRom;
    private byte[]? _fdxBootRom;
    private bool _fdxBootMapped;
    private MtxFdxVideo? _fdxVideo;
    private MtxHdxController? _hdx;
    public MtxFdxController? Fdx { get; private set; }

    public bool HdxImageAttached => _hdx is not null;

    /// <summary>Mounts caller-owned 256-byte SASI blocks. Pass null to eject.</summary>
    public void SetHdxImage(byte[]? image, bool writable = true)
    {
        if (image is not null && Fdx is null)
            throw new InvalidOperationException("HDX requires the FDX expansion.");
        _hdx = image is null ? null : new MtxHdxController(image, writable);
    }
    public void SetSdxRom(byte[]? rom)
    {
        if (rom is not null && Fdx is not null) throw new InvalidOperationException("SDX and FDX cannot be attached together.");
        _sdxRom = rom is null ? null : (byte[])rom.Clone();
    }
    public void SetFdxAttached(bool attached, byte[]? bootRom = null)
    {
        if (attached && !CommunicationsAttached) throw new InvalidOperationException("FDX requires the communications board.");
        if (attached && _sdxRom is not null) throw new InvalidOperationException("SDX and FDX cannot be attached together.");
        if (bootRom is not null && bootRom.Length != RomSize) throw new ArgumentException("FDX bootstrap must be 8 KB.", nameof(bootRom));
        if (attached && Fdx is null)
        {
            Fdx = new();
            _fdxVideo = new();
            for (int i = 0; i < _disks.Length; i++)
                if (_disks[i] is { } disk) Fdx.Insert(i, disk);
        }
        else if (!attached && Fdx is not null)
        {
            Fdx = null;
            _fdxVideo = null;
            _hdx = null;
            for (int i = 0; i < 2; i++)
            {
                if (_disks[i] is { } disk) _fdc.Insert(i, disk);
                else _fdc.Eject(i);
            }
        }
        _fdxBootRom = attached && bootRom is not null ? (byte[])bootRom.Clone() : null;
        _fdxBootMapped = _fdxBootRom is not null;
        lock (_frameLock) _frameVersion++;
    }
    public void InsertDisk(int drive, IDiskImage image)
    {
        if (Fdx is { } fdx)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)drive, 3u);
            _disks[drive] = image;
            fdx.Insert(drive, image);
            return;
        }
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)drive, 1u);
        _disks[drive] = image;
        _fdc.Insert(drive, image);
    }
    public void EjectDisk(int drive)
    {
        if (Fdx is { } fdx)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)drive, 3u);
            _disks[drive] = null;
            fdx.Eject(drive);
            return;
        }
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)drive, 1u);
        _disks[drive] = null;
        _fdc.Eject(drive);
    }
    private MtxTape? _tape;
    private bool _tapeMotor;
    private bool _tapeOutput;
    public CassetteSignalRecorder TapeRecorder { get; } = new();
    public event Action<byte>? SerialTransmittedB
    {
        add => _serial.TransmitB += value;
        remove => _serial.TransmitB -= value;
    }
    public bool ReceiveSerialB(byte value)
    {
        if (!CommunicationsAttached) return false;
        bool accepted = _serial.TryReceive(1, value);
        UpdateInterrupt();
        return accepted;
    }
    private bool _lastVdpInterrupt;
    public event Action<byte>? SerialTransmitted
    {
        add => _serial.TransmitA += value;
        remove => _serial.TransmitA -= value;
    }
    public bool ReceiveSerial(byte value)
    {
        if (!CommunicationsAttached) return false;
        bool accepted = _serial.TryReceive(0, value);
        UpdateInterrupt();
        return accepted;
    }
    public void SetTape(MtxTape? tape)
    {
        _tape = tape;
        _tape?.SetMotor(_tapeMotor);
    }
    public Action<byte>? SetInterruptVector { get; set; }
    public void AcknowledgeInterrupt()
    {
        _ctc.Acknowledge();
        UpdateInterrupt();
    }
    private void UpdateInterrupt()
    {
        if (_ctc.InterruptVector is { } vector) SetInterruptVector?.Invoke(vector);
        else if (CommunicationsAttached && _serial.InterruptRequested && SetInterruptVector is { } setVector) setVector(0xff);
        else _cpu?.SetIrq(false);
    }
    public event Action<byte>? PrinterByte;
    public Func<bool>? PrinterReady { get; set; }

    public MtxBus(byte[]? osRom = null, byte[]? pagedRom = null, bool is512 = true)
    {
        _is512 = is512;
        if (osRom is not null)
        {
            Array.Copy(osRom, 0, _osRom, 0, Math.Min(osRom.Length, RomSize));
        }
        else
        {
            _osRom[0] = 0xF3; // DI
            _osRom[1] = 0xC3; // JP 0x0000
            _osRom[2] = 0x00;
            _osRom[3] = 0x00;
        }

        Array.Fill(_pagedRom, (byte)0xFF);
        if (pagedRom is not null)
        {
            Array.Copy(pagedRom, 0, _pagedRom, 0, Math.Min(pagedRom.Length, _pagedRom.Length));
        }

        Vdp = new Tms9918a();
        Psg = new Sn76489Psg();
        _keyboardMap = BuildKeyboardMap();
        Reset();
    }

    public string Name => "Memotech MTX Bus";
    public Tms9918a Vdp { get; }
    public Sn76489Psg Psg { get; }
    public bool Is512 => _is512;
    public byte PageRegister => _pageRegister;

    public (int Width, int Height) FrameSize => _fdxVideo is null
        ? (Tms9918a.FrameWidth, Tms9918a.FrameHeight) : (MtxFdxVideo.Width, MtxFdxVideo.Height);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => _fdxVideo is null ? 0 : MtxFdxVideo.Columns;
    public int Rows => _fdxVideo is null ? 0 : MtxFdxVideo.Rows;
    public ReadOnlySpan<byte> TextCells => _fdxVideo is { } video ? video.VisibleCells() : ReadOnlySpan<byte>.Empty;
    public string ReadFdxText() => _fdxVideo?.ReadText() ?? string.Empty;
    public int SampleRate => Sn76489Psg.SampleRate;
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
        Array.Clear(_ram);
        Vdp.Reset();
        Psg.Reset();
        _serial.Reset();
        _ctc.Reset();
        _fdc.Reset();
        Fdx?.Reset();
        _hdx?.Reset();
        _fdxVideo?.Reset();
        _fdxBootMapped = _fdxBootRom is not null;
        _sdxControl = 0;
        _fdc.MotorOn = false;
        _lastVdpInterrupt = false;
        _tapeMotor = false;
        _tape?.ResetMotor();
        _frameCycle = 0;
        _nextLine = 0;
        _pageRegister = 0;
        _keyboardRowMask = 0xFF;
        Vdp.RenderFramePreserveStatus(_indices);
        _cpu?.SetIrq(false);
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (_fdxBootMapped && _fdxBootRom is { } boot && address < 0x8000) return boot[address % RomSize];
        bool relcpmh = (_pageRegister & 0x80) != 0;

        if (!relcpmh && address < 0x2000)
        {
            // 0x0000–0x1FFF: 8 KB OS ROM
            return _osRom[address % RomSize];
        }
        else if (!relcpmh && address >= 0x2000 && address < 0x4000)
        {
            // 0x2000–0x3FFF: 8 KB Paged ROM (bits 4..6) / Cartridge
            int offset = address - 0x2000;
            int romPage = (_pageRegister >> 4) & 0x07;
            if (romPage == 0)
            {
                if (_cartridge.Length > 0 && offset < _cartridge.Length)
                {
                    return _cartridge[offset];
                }

                return _pagedRom[offset];
            }

            if (romPage == 1)
            {
                return _pagedRom[PagedRomSize + offset];
            }
            if (romPage == 5 && _sdxRom is { } sdx && offset < sdx.Length) return sdx[offset];

            return 0xFF;
        }
        else
        {
            // 0xC000–0xFFFF: common 16 KB RAM; 0x4000–0xBFFF: paged 32 KB RAM bank (bits 0..3)
            int ramPage = _pageRegister & 0x0F;
            if (address >= 0xC000)
            {
                return _ram[address];
            }

            if (address >= 0x4000 && ramPage == 0)
            {
                int ramLimit = _is512 ? 65536 : 32768;
                return address < ramLimit ? _ram[address] : (byte)0xFF;
            }

            if (address < 0x4000 && relcpmh && ramPage == 0)
            {
                return _ram[address];
            }

            return 0xFF;
        }
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        bool relcpmh = (_pageRegister & 0x80) != 0;
        int ramPage = _pageRegister & 0x0F;
        int ramLimit = _is512 ? 65536 : 32768;

        if (address >= 0xC000)
        {
            _ram[address] = value;
        }
        else if (address >= 0x4000 && ramPage == 0 && address < ramLimit)
        {
            _ram[address] = value;
        }
        else if (relcpmh && address < 0x4000 && ramPage == 0)
        {
            _ram[address] = value;
        }
    }

    public byte In(ushort port)
    {
        byte p = (byte)(port & 0xFF);
        if (_hdx is { } hdx && p is 0x20 or 0x24)
            return p == 0x20 ? hdx.ReadStatus() : hdx.ReadData();
        if (_fdxVideo is { } video && (p is >= 0x30 and <= 0x33 or 0x38 or 0x39)) return video.In(p);
        if (Fdx is not null && p is >= 0x40 and <= 0x47) return Fdx.In(p - 0x40);
        if (_sdxRom is not null && p is >= 0x10 and <= 0x14)
        {
            if (p != 0x14) return _fdc.In((ushort)(p - 0x10));
            IDiskImage? disk = _disks[_sdxControl & 1];
            return (byte)(0x10 | (disk?.Sides == 1 ? 2 : 0) | (disk?.Tracks == 40 ? 4 : 0)
                | (_fdc.MotorOn && disk is not null ? 0x20 : 0) | (_fdc.InterruptRequest ? 0x40 : 0) | (_fdc.Drq ? 0x80 : 0));
        }
        if (p is >= 0x08 and <= 0x0b) return _ctc.Read(p - 0x08);
        if (p is >= 0x0c and <= 0x0f)
        {
            if (!CommunicationsAttached) return 0xff;
            byte value = _serial.In((ushort)(p - 0x0c));
            UpdateInterrupt();
            return value;
        }
        // MTX manual, I/O ports: IN(0) asserts STROBE, IN(4) releases it.
        if (p == 0x00)
        {
            _printerStrobe = true;
            return 0xff;
        }
        if (p == 0x04)
        {
            if (_printerStrobe) PrinterByte?.Invoke(_printerData);
            _printerStrobe = false;
            return PrinterReady?.Invoke() == true ? (byte)0x0a : (byte)0xff;
        }
        if (p == 0x01)
        {
            // VRAM data read
            return Vdp.Read(0);
        }
        else if (p == 0x02)
        {
            // VDP status read
            byte status = Vdp.Read(1);
            _lastVdpInterrupt = Vdp.IntPending;
            UpdateInterrupt();
            return status;
        }
        else if (p == 0x05)
        {
            byte res = 0xFF;
            for (int row = 0; row < 8; row++)
            {
                if ((_keyboardRowMask & (1 << row)) == 0)
                {
                    for (int col = 0; col < 8; col++)
                    {
                        if (_keyMatrix[row, col])
                        {
                            res &= (byte)~(1 << col);
                        }
                    }
                }
            }
            return res;
        }
        else if (p == 0x06)
        {
            byte res = 0xFF;
            for (int row = 0; row < 8; row++)
            {
                if ((_keyboardRowMask & (1 << row)) == 0)
                {
                    if (_keyMatrix[row, 8]) res &= unchecked((byte)~0x01);
                    if (_keyMatrix[row, 9]) res &= unchecked((byte)~0x02);
                }
            }
            return res;
        }
        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);
        if (_hdx is { } hdx && p is 0x22 or 0x24)
        {
            if (p == 0x22) hdx.WriteControl(value);
            else hdx.WriteData(value);
            return;
        }
        if (_fdxVideo is { } video && (p is >= 0x30 and <= 0x33 or 0x38 or 0x39)) { video.Out(p, value); return; }
        if (Fdx is not null && p is >= 0x40 and <= 0x47) { Fdx.Out(p - 0x40, value); return; }
        if (_sdxRom is not null && p is >= 0x10 and <= 0x14)
        {
            if (p == 0x14)
            {
                _sdxControl = value;
                _fdc.SelectedDrive = value & 1;
                _fdc.SelectedSide = (value >> 1) & 1;
                _fdc.MotorOn = (value & 0x0c) == 0x0c;
            }
            else _fdc.Out((ushort)(p - 0x10), value);
            return;
        }
        if (p is >= 0x08 and <= 0x0b)
        {
            _ctc.Write(p - 0x08, value);
            UpdateInterrupt();
            return;
        }
        if (p is >= 0x0c and <= 0x0f)
        {
            if (!CommunicationsAttached) return;
            _serial.Out((ushort)(p - 0x0c), value);
            UpdateInterrupt();
            return;
        }
        if (p == 0x00)
        {
            // Memory page / ROM enable register (RELCPMH + ROM page + RAM page)
            _pageRegister = value;
            if (_fdxBootMapped) _fdxBootMapped = false;
        }
        else if (p == 0x04)
        {
            _printerData = value;
        }
        else if (p == 0x03)
        {
            _tapeOutput = (value & 1) != 0;
            _tape?.WriteSignal(_tapeOutput);
        }
        else if (p == 0x1f)
        {
            if (value is 0xaa or 0x55)
            {
                _tapeMotor = value == 0xaa;
                _tape?.SetMotor(_tapeMotor);
            }
        }
        else if (p == 0x01)
        {
            // VRAM data write
            Vdp.Write(0, value);
        }
        else if (p == 0x02)
        {
            // VDP control write
            Vdp.Write(1, value);
            UpdateInterrupt();
        }
        else if (p == 0x05)
        {
            // Active-low keyboard row drive mask
            _keyboardRowMask = value;
        }
        else if (p == 0x06)
        {
            // SN76489 PSG sound write
            Psg.Write(value);
        }
        else if (p >= 0x08 && p <= 0x0B)
        {
            // CTC-style counter/timer channels
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        Psg.Advance(cycles * 15, ClockHz * 15);
        _ctc.Advance(cycles);
        _fdc.Advance(cycles);
        Fdx?.Advance(cycles, ReadDmaMemory, WriteDmaMemory);
        _tape?.Advance(cycles, () => _ctc.Trigger(3));
        if (TapeRecorder.IsRecording) TapeRecorder.Advance(cycles, _tapeOutput, _tapeMotor);
        UpdateInterrupt();

        _frameCycle += cycles;
        while (true)
        {
            while (_nextLine < 192 && _frameCycle >= (_nextLine + 1) * CyclesPerLine)
            {
                Vdp.RenderLine(_indices, _nextLine);
                if (++_nextLine == 192)
                {
                    Vdp.EndFrame(_indices);
                    if (Vdp.IntPending && !_lastVdpInterrupt) _ctc.Trigger(0);
                    _lastVdpInterrupt = Vdp.IntPending;
                    UpdateInterrupt();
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

    public void InsertCartridge(byte[] romData)
    {
        ArgumentNullException.ThrowIfNull(romData);
        _cartridge = (byte[])romData.Clone();
        Interlocked.Exchange(ref _resetRequested, 1);
    }

    public void EjectCartridge()
    {
        _cartridge = [];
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
        List<(PcKey Key, PcKeyModifiers Modifiers)> keys = [];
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
            else if (ch == '"') { key = PcKey.D2; modifiers = PcKeyModifiers.Shift; }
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
        _typedDelay = 1;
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
        // Memotech MTX 8x10 keyboard matrix (active-low rows via port 0x05, cols 0..7 on 0x05, 8..9 on 0x06)
        new MatrixKeyboardMap(8, 10, (r, c, down) => _keyMatrix[r, c] = down)
            .Map(PcKey.D1, 0, 0).Map(PcKey.D3, 0, 1).Map(PcKey.D5, 0, 2).Map(PcKey.D7, 0, 3)
            .Map(PcKey.D9, 0, 4).Map(PcKey.OemMinus, 0, 5).Map(PcKey.OemPipe, 0, 6).Map(PcKey.Pause, 0, 7)
            .Map(PcKey.Escape, 1, 0).Map(PcKey.D2, 1, 1).Map(PcKey.D4, 1, 2).Map(PcKey.D6, 1, 3)
            .Map(PcKey.D8, 1, 4).Map(PcKey.D0, 1, 5).Map(PcKey.Backspace, 1, 8)
            .Map(PcKey.LeftCtrl, 2, 0).Map(PcKey.RightCtrl, 2, 0).Map(PcKey.W, 2, 1).Map(PcKey.R, 2, 2)
            .Map(PcKey.Y, 2, 3).Map(PcKey.I, 2, 4).Map(PcKey.P, 2, 5).Map(PcKey.OemOpenBrackets, 2, 6).Map(PcKey.Up, 2, 7).Map(PcKey.Tab, 2, 8)
            .Map(PcKey.Q, 3, 0).Map(PcKey.E, 3, 1).Map(PcKey.T, 3, 2).Map(PcKey.U, 3, 3)
            .Map(PcKey.O, 3, 4).Map(PcKey.Left, 3, 7).Map(PcKey.Delete, 3, 8)
            .Map(PcKey.CapsLock, 4, 0).Map(PcKey.S, 4, 1).Map(PcKey.F, 4, 2).Map(PcKey.H, 4, 3)
            .Map(PcKey.K, 4, 4).Map(PcKey.OemSemicolon, 4, 5).Map(PcKey.OemCloseBrackets, 4, 6).Map(PcKey.Right, 4, 7)
            .Map(PcKey.A, 5, 0).Map(PcKey.D, 5, 1).Map(PcKey.G, 5, 2).Map(PcKey.J, 5, 3)
            .Map(PcKey.L, 5, 4).Map(PcKey.OemQuotes, 5, 5).Map(PcKey.Enter, 5, 6)
            .Map(PcKey.LeftShift, 6, 0).Map(PcKey.X, 6, 1).Map(PcKey.V, 6, 2).Map(PcKey.N, 6, 3)
            .Map(PcKey.OemComma, 6, 4).Map(PcKey.OemQuestion, 6, 5).Map(PcKey.RightShift, 6, 6).Map(PcKey.Down, 6, 7)
            .Map(PcKey.Z, 7, 0).Map(PcKey.C, 7, 1).Map(PcKey.B, 7, 2).Map(PcKey.M, 7, 3)
            .Map(PcKey.OemPeriod, 7, 4).Map(PcKey.OemPlus, 7, 5).Map(PcKey.Space, 7, 8)
            .Map(PcKey.F1, 0, 9).Map(PcKey.F2, 2, 9).Map(PcKey.F3, 5, 9).Map(PcKey.F4, 7, 9).Map(PcKey.F5, 1, 9)
            .MapChord(PcKey.D2, PcKeyModifiers.Shift, 1, 1, new MatrixKeyPosition(6, 0))
            .MapChord(PcKey.OemQuotes, PcKeyModifiers.Shift, 1, 1, new MatrixKeyPosition(6, 0));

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

    public int ReadSamples(Span<short> destination) => Psg.ReadSamples(destination);

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be 1 or 2.");
        }
    }

    private void PublishFrame()
    {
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
            if (_fdxVideo is { } video)
            {
                if (argb.Length < MtxFdxVideo.Width * MtxFdxVideo.Height) return 0;
                video.Render().CopyTo(argb);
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

    public MtxBusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_osRom.Clone(),
        (byte[])_cartridge.Clone(),
        _pageRegister,
        _frameCycle,
        _nextLine,
        _is512, _serial.CaptureState(), _tape?.Capture(), _ctc.Capture(), _fdc.CaptureState(), _sdxControl, _tapeMotor,
        _tapeOutput, TapeRecorder.Capture(), Fdx?.Capture(),
        _fdxBootRom is null ? null : (byte[])_fdxBootRom.Clone(), _fdxBootMapped, CommunicationsAttached, _fdxVideo?.Capture());

    private byte ReadDmaMemory(ushort address) => _ram[address];
    private void WriteDmaMemory(ushort address, byte value) => _ram[address] = value;

    public void RestoreState(MtxBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        CommunicationsAttached = snapshot.CommunicationsAttached;
        ClearTypedKeys();
        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.Rom.CopyTo(_osRom, 0);
        _cartridge = (byte[])snapshot.Cartridge.Clone();
        _pageRegister = snapshot.PageRegister;
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        if (snapshot.Serial is { } serial) _serial.RestoreState(serial);
        if (snapshot.Ctc is { } ctc) _ctc.Restore(ctc);
        if (snapshot.Tape is { } tape) _tape?.Restore(tape);
        _tapeMotor = snapshot.Tape?.Motor ?? snapshot.TapeMotor;
        _tapeOutput = snapshot.TapeOutput;
        TapeRecorder.Restore(snapshot.Recording ?? new(0, false, [], false));
        if (snapshot.Fdc is { } fdc) _fdc.RestoreState(fdc);
        _sdxControl = snapshot.SdxControl;
        if (snapshot.Fdx is { } fdx)
        {
            SetFdxAttached(true, snapshot.FdxBootRom);
            _hdx?.Reset();
            Fdx!.Restore(fdx);
            if (snapshot.FdxVideo is { } video) _fdxVideo!.Restore(video);
            _fdxBootMapped = snapshot.FdxBootMapped && _fdxBootRom is not null;
        }
        else SetFdxAttached(false);
    }
}
