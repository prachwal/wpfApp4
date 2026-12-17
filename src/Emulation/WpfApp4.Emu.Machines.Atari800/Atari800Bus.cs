using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Pia;
using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.Machines.Atari800;

public sealed class Atari800Bus : IBus, IDevice, IMachineFrameDisplay<Atari800Frame>, IAtariVideoOutput, IMachineTelevisionStandard, IAudioStreamAvailability, IJoystickInput, IAtariCartridgePort
{
    public const int NtscClockHz = 1_789_773;
    public const int PalClockHz = 1_773_447;
    private const ushort IoStart = 0xD000;
    private const ushort OsStart = 0xD800;
    private readonly object _gate = new();
    private readonly byte[] _ram;
    private readonly byte[] _osRom;
    private readonly byte[]? _basicRom;
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[4];
    private readonly long[] _xlPortBFloatHighUntil = new long[8];
    private readonly bool _xl;
    private byte _xlPortBDdr, _xlPortBOutput;
    private long _machineCycles;
    private byte _mainFloatingBus = 0xFF;
    private byte _ioFloatingBus = 0xFF;
    private byte _consoleButtons = 0x0F;
    private IAtariCartridge? _leftCartridge;
    private IAtariCartridge? _rightCartridge;
    private int _resetRequested;
    private int _cartridgeRestartRequested;

    public Atari800Bus(byte[] osRom, int ramKb, bool pal)
        : this(osRom, null, ramKb, pal)
    {
    }

    public Atari800Bus(byte[] osRom, byte[] basicRom, bool pal, int ramKb = 64)
        : this(osRom, basicRom, ramKb, pal)
    {
    }

    private Atari800Bus(byte[] osRom, byte[]? basicRom, int ramKb, bool pal)
    {
        ArgumentNullException.ThrowIfNull(osRom);
        _xl = basicRom is not null;
        var expectedOsSize = _xl ? 16_384 : 10_240;
        if (osRom.Length != expectedOsSize) throw new ArgumentException($"OS Atari {(_xl ? "800XL" : "400/800")} musi mieć {expectedOsSize} B.", nameof(osRom));
        if (_xl && basicRom!.Length != 8_192) throw new ArgumentException("BASIC Atari 800XL musi mieć 8 KiB.", nameof(basicRom));
        if (_xl ? ramKb is not (64 or 128) : ramKb is < 8 or > 48 || ramKb % 8 != 0) throw new ArgumentOutOfRangeException(nameof(ramKb));
        _osRom = (byte[])osRom.Clone();
        _basicRom = basicRom is null ? null : (byte[])basicRom.Clone();
        _ram = new byte[(_xl ? ramKb : ramKb) * 1024];
        Pal = pal;
        Gtia = new AtariGtia(pal);
        Pokey = new AtariPokey(pal ? AtariPokey.PalClockHz : AtariPokey.NtscClockHz);
        Pia = new Pia6820();
        Pia.PortBOutput += OnPortBOutputChanged;
        Antic = new AtariAntic(address => {
            var val = Read(address);
            if (_xl && _ram.Length == 131_072 && address is >= 0x4000 and <= 0x7FFF)
            {
                // For ANTIC fetches in $4000-$7FFF, check CPU vs ANTIC banking bit
                lock (_gate)
                {
                    var ramIdx = ResolveRamIndex((ushort)address, isCpu: false);
                    if (ramIdx < _ram.Length) return _ram[ramIdx];
                }
            }
            return val;
        }, Gtia, pal, () => _mainFloatingBus);
        Keyboard = new Atari800Keyboard(Pokey);
        Reset();
    }

    public string Name => "Atari 800 bus";
    public bool Pal { get; }
    public AtariVideoConnection VideoConnection { get; set; } = AtariVideoConnection.SVideo;
    public bool IsPal => Pal;
    public int ClockHz => Pal ? PalClockHz : NtscClockHz;
    public int RamKb => _ram.Length / 1024;
    public AtariAntic Antic { get; }
    public AtariGtia Gtia { get; }
    public AtariPokey Pokey { get; }
    public Pia6820 Pia { get; }
    public Atari800Keyboard Keyboard { get; }
    public bool NmiAsserted => Antic.NmiAsserted;
    public bool IrqAsserted => Pokey.Irq || Pia.IrqA || Pia.IrqB;
    public bool SioDataOut { get { lock (_gate) return Pokey.SerialOutputLine; } }
    public bool SioClockOut { get { lock (_gate) return Pokey.SerialClockOutput; } }
    public bool SioClockIn { get { lock (_gate) return Pokey.SerialClockInputLine; } }
    public bool SioDataIn { get { lock (_gate) return Pokey.SerialInputLine; } }
    public bool SioMotorOut { get { lock (_gate) return Pia.Ca2; } }
    public bool SioMotorActive { get { lock (_gate) return Pia.Ca2OutputEnabled && !Pia.Ca2; } }
    public bool SioCommandOut { get { lock (_gate) return Pia.Cb2; } }
    public int SampleRate => Pokey.SampleRate;
    public bool HasAudioStream => Pokey.HasAudioStream;
    public (int Width, int Height) FrameSize => (AtariGtia.Width, AtariGtia.Height);
    public long FrameVersion => Gtia.FrameVersion;
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => [];
    public int JoystickPorts => _xl ? 2 : 4;
    public bool IsXl => _xl;
    public IAtariCartridge? LeftCartridge { get { lock (_gate) return _leftCartridge; } }
    public IAtariCartridge? RightCartridge { get { lock (_gate) return _rightCartridge; } }
    public IAtariCartridge? GetCartridge(AtariCartridgeSlot slot) => slot == AtariCartridgeSlot.Left ? LeftCartridge : RightCartridge;
    public void Insert(IAtariCartridge cartridge) => InsertCartridge(cartridge);
    public void Eject(AtariCartridgeSlot slot) => EjectCartridge(slot);

    public void InsertCartridge(IAtariCartridge cartridge)
    {
        ArgumentNullException.ThrowIfNull(cartridge);
        lock (_gate)
        {
            if (_xl && cartridge.Slot == AtariCartridgeSlot.Right) throw new InvalidOperationException("Atari 800XL ma tylko jeden slot kartridża.");
            if (cartridge.Slot == AtariCartridgeSlot.Left) _leftCartridge = cartridge;
            else _rightCartridge = cartridge;
            UpdateCartridgeSense();
            RestartAfterCartridgeChange();
        }
    }

    public void EjectCartridge(AtariCartridgeSlot slot)
    {
        lock (_gate)
        {
            if (slot == AtariCartridgeSlot.Left) _leftCartridge = null;
            else _rightCartridge = null;
            UpdateCartridgeSense();
            RestartAfterCartridgeChange();
        }
    }

    public void PressReset() => Volatile.Write(ref _resetRequested, 1);
    public void RestartAfterCartridgeChange() => Volatile.Write(ref _cartridgeRestartRequested, 1);
    internal bool ResetPending => Volatile.Read(ref _resetRequested) != 0 || Volatile.Read(ref _cartridgeRestartRequested) != 0;
    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;
    internal bool TakeCartridgeRestartRequest() => Interlocked.Exchange(ref _cartridgeRestartRequested, 0) != 0;

    public byte Read(uint address)
    {
        if (address > 0xFFFF) return 0xFF;
        lock (_gate)
        {
            return ReadAndLatchLocked((ushort)address);
        }
    }

    internal byte ReadCpu(uint address)
    {
        if (address > 0xFFFF) return 0xFF;
        lock (_gate)
        {
            if (Antic.CpuStolenThisCycle) return _mainFloatingBus;
            return ReadAndLatchLocked((ushort)address);
        }
    }

    private byte ReadAndLatchLocked(ushort address)
    {
        var value = ReadLocked(address);
        UpdateCartridgeSense();
        _mainFloatingBus = value;
        if (!_xl && IsIoBusAddress(address)) _ioFloatingBus = value;
        return value;
    }

    public void Write(uint address, byte value)
    {
        if (address > 0xFFFF) return;
        lock (_gate)
        {
            var decodedAddress = (ushort)address;
            WriteLocked(decodedAddress, value);
            UpdateCartridgeSense();
            _mainFloatingBus = value;
            if (!_xl && IsIoBusAddress(decodedAddress)) _ioFloatingBus = value;
        }
    }

    private FujiNetSio? _sio;
    private bool _sioCommand;

    /// <summary>
    /// Level B: connects the serial lines (POKEY bytes, PIA command line) to FujiNet-PC, for programs with their own
    /// SIO routine. <paramref name="localD1"/> says whether D1: belongs to a local disk.
    /// </summary>
    internal void AttachSio(FujiNetSio? sio, Func<bool> localD1)
    {
        lock (_gate)
        {
            if (_sio is not null) Pokey.SerialByteSent -= _sio.OnByteSent;
            _sio = sio;
            _sioCommand = false;
            if (sio is null) return;
            RaiseSioInputs();
            sio.BeginSerial(localD1);
            Pokey.SerialByteSent += sio.OnByteSent;
        }
    }

    internal void DeliverSerialByte(byte value)
    {
        lock (_gate) Pokey.SetSerialInput(value);
    }

    // PROCEED and INTERRUPT idle high on the SIO connector, and the command line floats high after a PIA reset.
    private void RaiseSioInputs()
    {
        _sioCommand = false;
        Pia.SetCa1(true);
        Pia.SetCb1(true);
    }

    // The command line is low (asserted) only while CB2 drives it; after a reset it floats high.
    private void ReportSioCommand()
    {
        var asserted = Pia.Cb2OutputEnabled && !Pia.Cb2;
        if (asserted == _sioCommand) return;
        _sioCommand = asserted;
        _sio!.OnCommandLine(asserted);
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        // Outside the bus lock: it may wait for FujiNet's synchronisation response.
        _sio?.ProcessSerial(this, cycles);
        lock (_gate)
        {
            Antic.Advance(cycles);
            Gtia.SynchronizeCycle((int)((_machineCycles + cycles) % AtariAntic.CyclesPerLine));
            Pokey.Advance(cycles);
            Keyboard.Advance(cycles);
            Pia.Advance(cycles);
            _machineCycles += cycles;
            UpdateXlPortBInput();
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _machineCycles = 0;
            _xlPortBDdr = 0;
            _xlPortBOutput = 0;
            Array.Clear(_xlPortBFloatHighUntil);
            Array.Clear(_ram);
            if (!_xl && (_leftCartridge is not null || _rightCartridge is not null) && _ram.Length > 0x8000)
                // OS testuje początkowe zera i sprawdza, czy inkrementacja nie zawinęła do zera.
                Array.Fill(_ram, (byte)0x55, 0x8000, Math.Min(0x4000, _ram.Length - 0x8000));
            Array.Clear(_joysticks);
            Antic.Reset();
            Gtia.Reset();
            Pokey.Reset();
            if (_xl)
                for (var paddle = 4; paddle < 8; paddle++) Pokey.SetPaddle(paddle, 229);
            Pia.Reset();
            if (_sio is not null)
            {
                RaiseSioInputs();
                _sio.ResetSerial();
            }
            Keyboard.Reset();
            _leftCartridge?.Reset();
            _rightCartridge?.Reset();
            UpdateJoystickInputs();
            UpdateCartridgeSense();
            Gtia.SetConsole(_consoleButtons);
        }
    }

    public void PressSystemReset()
    {
        lock (_gate)
        {
            if (_xl)
            {
                Antic.ResetForSystemButton();
                Pia.Reset();
                if (_sio is not null) RaiseSioInputs();
                UpdateJoystickInputs();
                return;
            }

            Antic.SignalSystemReset();
        }
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != AtariGtia.Width * AtariGtia.Height)
            throw new ArgumentException("Bufor musi mieć rozmiar klatki Atari 800.", nameof(argb));
        lock (_gate)
        {
            if (VideoConnection == AtariVideoConnection.Composite)
                Gtia.CopyCompositeFrameTo(argb, _xl);
            else
                Gtia.Frame.CopyTo(argb);
            return Gtia.FrameVersion;
        }
    }

    public int ReadSamples(Span<short> destination) => Pokey.ReadSamples(destination);

    public void SetSioDataIn(bool high)
    {
        lock (_gate) Pokey.SetSerialInputLine(high);
    }

    public void SetSioClockIn(bool high)
    {
        lock (_gate) Pokey.SetSerialClockInputLine(high);
    }

    public void SetSioProceedIn(bool high)
    {
        lock (_gate) Pia.SetCa1(high);
    }

    public void SetSioInterruptIn(bool high)
    {
        lock (_gate) Pia.SetCb1(high);
    }

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port < 1 || port > JoystickPorts) throw new ArgumentOutOfRangeException(nameof(port));
        lock (_gate)
        {
            _joysticks[port - 1] = buttons;
            UpdateJoystickInputs();
            Gtia.SetTrigger(port - 1, (buttons & JoystickButtons.Fire) != 0);
        }
    }

    public void SetConsoleButtons(bool optionPressed, bool selectPressed, bool startPressed)
    {
        lock (_gate)
        {
            _consoleButtons = (byte)(0x0F
                & (optionPressed ? ~0x04 : 0x0F)
                & (selectPressed ? ~0x02 : 0x0F)
                & (startPressed ? ~0x01 : 0x0F));
            Gtia.SetConsole(_consoleButtons);
        }
    }

    public JoystickButtons GetJoystick(int port) =>
        port < 1 || port > JoystickPorts ? throw new ArgumentOutOfRangeException(nameof(port)) : _joysticks[port - 1];

    private byte ReadLocked(ushort address)
    {
        if (address is >= 0xD000 and <= 0xD0FF)
        {
            var register = address & 0x1F;
            return Gtia.Read((uint)register);
        }
        if (address is >= 0xD200 and <= 0xD2FF) return Pokey.Read((uint)(address & 0x0F));
        if (address is >= 0xD300 and <= 0xD3FF)
        {
            var register = PiaRegister(address);
            var value = Pia.Read(register);
            return register == 0 && (Pia.Read(1) & 0x04) != 0 ? (byte)(value & Pia.PortAInput) : value;
        }
        if (address is >= 0xD400 and <= 0xD4FF) return Antic.Read((uint)(address & 0x0F));
        if (address is >= 0xD500 and <= 0xD5FF)
        {
            _leftCartridge?.Access(address);
            _rightCartridge?.Access(address);
            return _leftCartridge?.ReadCctl(address) ?? _rightCartridge?.ReadCctl(address) ?? (_xl ? (byte)0xFF : _ioFloatingBus);
        }
        if (_leftCartridge?.ClaimsAddress(address) == true) return _leftCartridge.Read(address);
        if (_rightCartridge?.ClaimsAddress(address) == true) return _rightCartridge.Read(address);
        if (_xl)
        {
            if (IsXlBasicMapped(address)) return _basicRom![address - 0xA000];
            if (IsXlSelfTestMapped(address)) return _osRom[address - 0x4000];
            if (IsXlOsMapped(address)) return _osRom[address - 0xC000];
        }
        if (!_xl && address >= OsStart) return _osRom[address - OsStart];
        if (!_xl && IsIoBusAddress(address)) return _ioFloatingBus;
        if (address >= IoStart && address < OsStart) return 0xFF;
        var ramIdx = ResolveRamIndex(address, isCpu: true);
        return ramIdx >= _ram.Length ? (_xl ? (byte)0xFF : _mainFloatingBus) : _ram[ramIdx];
    }

    private void WriteLocked(ushort address, byte value)
    {
        if (address is >= 0xD000 and <= 0xD0FF)
        {
            Gtia.Write((uint)(address & 0x1F), value);
            if ((address & 0x1F) == 0x1F) Pokey.SetConsoleSpeakerSource((value & 0x08) == 0);
            return;
        }
        if (address is >= 0xD200 and <= 0xD2FF) { Pokey.Write((uint)(address & 0x0F), value); return; }
        if (address is >= 0xD300 and <= 0xD3FF)
        {
            Pia.Write(PiaRegister(address), value);
            if (_sio is not null) ReportSioCommand();
            return;
        }
        if (address is >= 0xD400 and <= 0xD4FF) { Antic.Write((uint)(address & 0x0F), value); return; }
        if (address is >= 0xD500 and <= 0xD5FF)
        {
            _leftCartridge?.Access(address);
            _rightCartridge?.Access(address);
            _leftCartridge?.Write(address, value);
            _rightCartridge?.Write(address, value);
            return;
        }
        if (_leftCartridge?.ClaimsAddress(address) == true) { _leftCartridge.Write(address, value); return; }
        if (_rightCartridge?.ClaimsAddress(address) == true) { _rightCartridge.Write(address, value); return; }
        if (_xl)
        {
            if (address is >= 0xD000 and <= 0xD7FF || IsXlBasicMapped(address) ||
                IsXlSelfTestMapped(address) || IsXlOsMapped(address)) return;
        }
        else if (address >= IoStart) return;
        var ramIdx = ResolveRamIndex(address, isCpu: true);
        if (ramIdx < _ram.Length) _ram[ramIdx] = value;
    }

    private void UpdateJoystickInputs()
    {
        Pia.PortAInput = (byte)(EncodeJoystick(_joysticks[0]) | (EncodeJoystick(_joysticks[1]) << 4));
        Pia.PortBInput = _xl ? XlPortBInput() : (byte)(EncodeJoystick(_joysticks[2]) | (EncodeJoystick(_joysticks[3]) << 4));
    }

    private void OnPortBOutputChanged(byte output)
    {
        if (!_xl) return;
        if ((Pia.Peek(3) & 0x04) == 0)
        {
            var dataDirection = Pia.Peek(2);
            var newlyFloating = (byte)(_xlPortBDdr & ~dataDirection & 0x7C);
            var decayCycles = ClockHz * 3L / 10;
            for (var bit = 2; bit <= 6; bit++)
                if ((newlyFloating & (1 << bit)) != 0)
                    _xlPortBFloatHighUntil[bit] = (_xlPortBOutput & (1 << bit)) != 0 ? _machineCycles + decayCycles : _machineCycles;
            _xlPortBDdr = dataDirection;
        }
        _xlPortBOutput = (byte)((_xlPortBOutput & ~_xlPortBDdr) | output);
        UpdateXlPortBInput();
    }

    private byte XlPortBInput()
    {
        byte value = 0x83;
        for (var bit = 2; bit <= 6; bit++)
            if (_xlPortBFloatHighUntil[bit] > _machineCycles)
                value |= (byte)(1 << bit);
        return value;
    }

    private void UpdateXlPortBInput()
    {
        if (_xl) Pia.PortBInput = XlPortBInput();
    }

    // Atari zamienia linie A0 i A1 względem kolejności rejestrów układu PIA.
    private static uint PiaRegister(ushort address) => (uint)(((address & 1) << 1) | ((address & 2) >> 1));

    private bool IsXlBasicMapped(ushort address) =>
        address is >= 0xA000 and <= 0xBFFF && (Pia.PortBPins & 0x02) == 0;

    private int ResolveRamIndex(ushort address, bool isCpu)
    {
        if (_xl && _ram.Length == 131_072 && address is >= 0x4000 and <= 0x7FFF)
        {
            var bankedOut = isCpu ? (Pia.PortBPins & 0x10) == 0 : (Pia.PortBPins & 0x20) == 0;
            if (bankedOut)
            {
                var bank = (Pia.PortBPins >> 2) & 0x03;
                return 0x10000 + (bank * 0x4000) + (address - 0x4000);
            }
        }
        return address;
    }
    private bool IsXlSelfTestMapped(ushort address) =>
        address is >= 0x5000 and <= 0x57FF && (Pia.PortBPins & 0x81) == 0x01;

    private bool IsXlOsMapped(ushort address) =>
        (address is >= 0xC000 and <= 0xCFFF || address >= 0xD800) && (Pia.PortBPins & 0x01) != 0;

    private bool HasMappedUpperCartridge() =>
        _rightCartridge?.ClaimsAddress(0xA000) == true || _leftCartridge?.ClaimsAddress(0xA000) == true;

    private void UpdateCartridgeSense()
    {
        if (_xl) Gtia.SetTrigger(3, pressed: !HasMappedUpperCartridge());
    }

    private static bool IsIoBusAddress(ushort address) =>
        address is >= 0xC000 and <= 0xCFFF or >= 0xD100 and <= 0xD3FF or >= 0xD500;

    private static byte EncodeJoystick(JoystickButtons buttons)
    {
        byte value = 0x0F;
        if ((buttons & JoystickButtons.Up) != 0) value &= 0x0E;
        if ((buttons & JoystickButtons.Down) != 0) value &= 0x0D;
        if ((buttons & JoystickButtons.Left) != 0) value &= 0x0B;
        if ((buttons & JoystickButtons.Right) != 0) value &= 0x07;
        return value;
    }

    public byte Peek(ushort address)
    {
        lock (_gate)
        {
            if (address is >= 0xD000 and <= 0xD0FF)
            {
                return (address & 0x1F) switch
                {
                    0x14 => Pal ? (byte)0x01 : (byte)0x0F,
                    0x1F => (byte)(_consoleButtons & 0x0F),
                    _ => 0xFF
                };
            }

            if (address is >= 0xD200 and <= 0xD2FF) return Pokey.ReadAudioRegister(address & 0x0F);
            if (address is >= 0xD300 and <= 0xD3FF) return Pia.Peek(PiaRegister(address));
            if (address is >= 0xD400 and <= 0xD4FF) return Antic.Read((uint)(address & 0x0F));
            if (address is >= 0xD500 and <= 0xD5FF)
            {
                return _leftCartridge?.ReadCctl(address) ?? _rightCartridge?.ReadCctl(address) ?? 0xFF;
            }

            if (_leftCartridge?.ClaimsAddress(address) == true) return _leftCartridge.Read(address);
            if (_rightCartridge?.ClaimsAddress(address) == true) return _rightCartridge.Read(address);
            if (_xl)
            {
                if (IsXlBasicMapped(address)) return _basicRom![address - 0xA000];
                if (IsXlSelfTestMapped(address)) return _osRom[address - 0x4000];
                if (IsXlOsMapped(address)) return _osRom[address - 0xC000];
            }

            if (!_xl && address >= OsStart) return _osRom[address - OsStart];
            if (address >= IoStart && address < OsStart) return 0xFF;
            var ramIdx = ResolveRamIndex(address, isCpu: true);
            return ramIdx < _ram.Length ? _ram[ramIdx] : (byte)0xFF;
        }
    }

    internal byte[] CaptureRam()
    {
        lock (_gate)
        {
            return (byte[])_ram.Clone();
        }
    }

    internal void RestoreRam(byte[] ram)
    {
        ArgumentNullException.ThrowIfNull(ram);
        lock (_gate)
        {
            Array.Clear(_ram);
            Array.Copy(ram, _ram, Math.Min(ram.Length, _ram.Length));
        }
    }

    internal (byte XlPortBDdr, byte XlPortBOutput, byte ConsoleButtons, long MachineCycles) CaptureBusRegisters()
    {
        lock (_gate)
        {
            return (_xlPortBDdr, _xlPortBOutput, _consoleButtons, _machineCycles);
        }
    }

    internal void RestoreBusRegisters(byte xlPortBDdr, byte xlPortBOutput, byte consoleButtons, long machineCycles)
    {
        lock (_gate)
        {
            _xlPortBDdr = xlPortBDdr;
            _xlPortBOutput = xlPortBOutput;
            _consoleButtons = consoleButtons;
            _machineCycles = machineCycles;
            Gtia.SetConsole(_consoleButtons);
            UpdateJoystickInputs();
            UpdateCartridgeSense();
        }
    }
}
