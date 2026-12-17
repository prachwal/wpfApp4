using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Atari800;
using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.Machines.Atari5200;

public sealed record Atari5200BusSnapshot(
    byte[] Ram,
    long MachineCycles,
    byte MainFloatingBus,
    AtariPokeyStateSnapshot Pokey,
    AtariAnticStateSnapshot Antic,
    AtariGtiaStateSnapshot Gtia);

public sealed class Atari5200Bus :
    IBus,
    IDevice,
    IMachineFrameDisplay<Atari800Frame>,
    IAtariVideoOutput,
    IMachineTelevisionStandard,
    IAudioStreamAvailability,
    IJoystickInput
{
    public const int NtscClockHz = 1_789_773;
    public const int CyclesPerLine = AtariAntic.CyclesPerLine;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int BiosSize = 2048;
    public const int RamSize = 16 * 1024;
    public const int MaxCartridgeSize = 32 * 1024;

    private readonly object _gate = new();
    private readonly byte[] _ram = new byte[RamSize]; // $0000-$3FFF: 16 KiB RAM
    private readonly byte[] _biosRom;
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[4];
    private readonly byte[] _keypadStates = new byte[4];
    private byte[] _cartridge = [];
    private long _machineCycles;
    private byte _mainFloatingBus = 0xFF;
    private int _resetRequested;

    public Atari5200Bus(byte[]? biosRom = null)
    {
        if (biosRom is not null)
        {
            if (biosRom.Length != BiosSize)
            {
                throw new ArgumentException($"Atari 5200 BIOS must be {BiosSize} bytes.", nameof(biosRom));
            }

            _biosRom = (byte[])biosRom.Clone();
        }
        else
        {
            _biosRom = new byte[BiosSize];
            // Minimal reset stub at top of BIOS ($FFFC-$FFFD vector -> $F800)
            _biosRom[0x7FC] = 0x00;
            _biosRom[0x7FD] = 0xF8;
            // JMP $F800 at $F800
            _biosRom[0x000] = 0x4C;
            _biosRom[0x001] = 0x00;
            _biosRom[0x002] = 0xF8;
        }

        Gtia = new AtariGtia(false);
        Pokey = new AtariPokey(AtariPokey.NtscClockHz);
        Antic = new AtariAntic(Read, Gtia, false, () => _mainFloatingBus);
        Reset();
    }

    public string Name => "Atari 5200 bus";
    public bool Pal => Gtia.Pal;
    public AtariVideoConnection VideoConnection { get; set; } = AtariVideoConnection.SVideo;
    public bool IsPal => Gtia.Pal;
    public int ClockHz => Pal ? 1_773_447 : NtscClockHz;
    public int RamKb => _ram.Length / 1024;
    public AtariAntic Antic { get; }
    public AtariGtia Gtia { get; }
    public AtariPokey Pokey { get; }
    public bool NmiAsserted => Antic.NmiAsserted;
    public bool IrqAsserted => Pokey.Irq;
    public int SampleRate => Pokey.SampleRate;
    public bool HasAudioStream => Pokey.HasAudioStream;
    public (int Width, int Height) FrameSize => (AtariGtia.Width, AtariGtia.Height);
    public long FrameVersion => Gtia.FrameVersion;
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => [];
    public int JoystickPorts => 4;
    public bool HasCartridge { get { lock (_gate) return _cartridge.Length > 0; } }
    public ReadOnlyMemory<byte> Cartridge { get { lock (_gate) return _cartridge; } }
    internal bool ResetPending => Volatile.Read(ref _resetRequested) != 0;

    public void Reset()
    {
        lock (_gate)
        {
            _machineCycles = 0;
            _mainFloatingBus = 0xFF;
            Array.Clear(_ram);
            Array.Clear(_joysticks);
            Array.Clear(_keypadStates);
            Gtia.Reset();
            Pokey.Reset();
            Antic.Reset();
            for (var i = 0; i < 8; i++)
            {
                Pokey.SetPaddle(i, 114);
            }
            for (var port = 0; port < 4; port++)
            {
                Gtia.SetTrigger(port, false);
            }
            _resetRequested = 0;
        }
    }

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    public byte Read(uint address) => address > 0xFFFF ? (byte)0xFF : Read((ushort)address);

    internal byte ReadCpu(uint address)
    {
        if (address > 0xFFFF) return 0xFF;
        lock (_gate)
        {
            if (Antic.CpuStolenThisCycle) return _mainFloatingBus;
            return ReadLocked((ushort)address);
        }
    }

    public byte Read(ushort address)
    {
        lock (_gate)
        {
            return ReadLocked(address);
        }
    }

    private byte ReadLocked(ushort address)
    {
        byte value;
        if (address <= 0x3FFF)
        {
            value = _ram[address];
        }
        else if (address is >= 0x4000 and <= 0xBFFF)
        {
            value = _cartridge.Length > 0
                ? _cartridge[(address - 0x4000) % _cartridge.Length]
                : (byte)0xFF;
        }
        else if (address is >= 0xC000 and <= 0xCFFF)
        {
            value = Gtia.Read((uint)(address & 0x1F));
        }
        else if (address is >= 0xD400 and <= 0xD4FF)
        {
            value = Antic.Read((uint)(address & 0x0F));
        }
        else if (address is >= 0xE800 and <= 0xEFFF)
        {
            value = Pokey.Read((uint)(address & 0x0F));
        }
        else if (address >= 0xF800)
        {
            value = _biosRom[address - 0xF800];
        }
        else
        {
            value = _mainFloatingBus;
        }

        _mainFloatingBus = value;
        return value;
    }

    public void Write(uint address, byte value)
    {
        if (address <= 0xFFFF)
        {
            Write((ushort)address, value);
        }
    }

    public void Write(ushort address, byte value)
    {
        lock (_gate)
        {
            _mainFloatingBus = value;
            if (address <= 0x3FFF)
            {
                _ram[address] = value;
            }
            else if (address is >= 0xC000 and <= 0xCFFF)
            {
                var reg = (uint)(address & 0x1F);
                Gtia.Write(reg, value);
                if (reg == 0x1F)
                {
                    Pokey.SetConsoleSpeakerSource((value & 0x08) == 0);
                }
            }
            else if (address is >= 0xD400 and <= 0xD4FF)
            {
                Antic.Write((uint)(address & 0x0F), value);
            }
            else if (address is >= 0xE800 and <= 0xEFFF)
            {
                Pokey.Write((uint)(address & 0x0F), value);
            }
        }
    }

    public byte Peek(ushort address)
    {
        lock (_gate)
        {
            if (address <= 0x3FFF) return _ram[address];
            if (address is >= 0x4000 and <= 0xBFFF)
            {
                return _cartridge.Length > 0
                    ? _cartridge[(address - 0x4000) % _cartridge.Length]
                    : (byte)0xFF;
            }
            if (address is >= 0xC000 and <= 0xCFFF)
            {
                return (address & 0x1F) switch
                {
                    0x14 => 0x0F,
                    0x1F => 0x0F,
                    _ => Gtia.Read((uint)(address & 0x1F))
                };
            }
            if (address is >= 0xD400 and <= 0xD4FF) return Antic.Read((uint)(address & 0x0F));
            if (address is >= 0xE800 and <= 0xEFFF) return Pokey.ReadAudioRegister(address & 0x0F);
            if (address >= 0xF800) return _biosRom[address - 0xF800];
            return 0xFF;
        }
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        lock (_gate)
        {
            Antic.Advance(cycles);
            Gtia.SynchronizeCycle((int)((_machineCycles + cycles) % AtariAntic.CyclesPerLine));
            Pokey.Advance(cycles);
            _machineCycles += cycles;
        }
    }

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ValidatePort(port);
        lock (_gate)
        {
            var index = port - 1;
            _joysticks[index] = buttons;
            Gtia.SetTrigger(index, (buttons & JoystickButtons.Fire) != 0);

            byte potX = 114;
            byte potY = 114;
            if ((buttons & JoystickButtons.Left) != 0) potX = 16;
            else if ((buttons & JoystickButtons.Right) != 0) potX = 228;
            if ((buttons & JoystickButtons.Up) != 0) potY = 16;
            else if ((buttons & JoystickButtons.Down) != 0) potY = 228;

            Pokey.SetPaddle(index * 2, potX);
            Pokey.SetPaddle(index * 2 + 1, potY);
        }
    }

    public JoystickButtons GetJoystick(int port)
    {
        ValidatePort(port);
        lock (_gate)
        {
            return _joysticks[port - 1];
        }
    }

    public void SetKeypad(int port, byte keyCode)
    {
        ValidatePort(port);
        lock (_gate)
        {
            _keypadStates[port - 1] = keyCode;
        }
    }

    public void InsertCartridge(byte[] romData)
    {
        ArgumentNullException.ThrowIfNull(romData);
        if (romData.Length == 0 || romData.Length > MaxCartridgeSize)
        {
            throw new ArgumentException($"Atari 5200 cartridge ROM must be between 1 and {MaxCartridgeSize} bytes.", nameof(romData));
        }

        lock (_gate)
        {
            _cartridge = (byte[])romData.Clone();
            Interlocked.Exchange(ref _resetRequested, 1);
        }
    }

    public void EjectCartridge()
    {
        lock (_gate)
        {
            _cartridge = [];
            Interlocked.Exchange(ref _resetRequested, 1);
        }
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != AtariGtia.Width * AtariGtia.Height)
        {
            throw new ArgumentException("Frame buffer must match Atari 5200 frame size.", nameof(argb));
        }

        lock (_gate)
        {
            if (VideoConnection == AtariVideoConnection.Composite)
            {
                Gtia.CopyCompositeFrameTo(argb, xl: false);
            }
            else
            {
                Gtia.Frame.CopyTo(argb);
            }

            return Gtia.FrameVersion;
        }
    }

    public int ReadSamples(Span<short> destination) => Pokey.ReadSamples(destination);

    public Atari5200BusSnapshot CaptureState()
    {
        lock (_gate)
        {
            return new Atari5200BusSnapshot(
                (byte[])_ram.Clone(),
                _machineCycles,
                _mainFloatingBus,
                Pokey.CaptureState(),
                Antic.CaptureState(),
                Gtia.CaptureState());
        }
    }

    public void RestoreState(Atari5200BusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram is null || snapshot.Ram.Length != RamSize)
        {
            throw new ArgumentException($"Atari 5200 bus snapshot must contain {RamSize} bytes of RAM.", nameof(snapshot));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.MachineCycles);

        lock (_gate)
        {
            snapshot.Ram.CopyTo(_ram, 0);
            _machineCycles = snapshot.MachineCycles;
            _mainFloatingBus = snapshot.MainFloatingBus;
            Pokey.RestoreState(snapshot.Pokey);
            Antic.RestoreState(snapshot.Antic);
            Gtia.RestoreState(snapshot.Gtia);
            Volatile.Write(ref _resetRequested, 0);
        }
    }

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Atari 5200 supports controller ports 1 through 4.");
        }
    }
}
