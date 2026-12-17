using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Tms9918;

namespace WpfApp4.Emu.Machines.Sg1000;

public sealed record Sg1000BusSnapshot(
    string Profile,
    byte[] Ram,
    long FrameCycle,
    int NextLine,
    Ppi8255State? Ppi);

public sealed class Sg1000Bus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IJoystickInput
{
    public const int ClockHz = 3_579_545;
    public const int CyclesPerLine = 228;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int MaxCartridgeSize = 0xC000; // 48 KiB ($0000-$BFFF)

    private readonly byte[] _rom = new byte[MaxCartridgeSize];
    private readonly byte[] _ram = new byte[0x0800]; // 1 KiB SG-1000, 2 KiB SC-3000
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame = new uint[Tms9918a.FrameSize];
    private readonly Lock _frameLock = new();
    private readonly Ppi8255? _ppi;
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly string _profile;
    private IInterruptible? _cpu;
    private byte _joy1 = 0xFF;
    private byte _joy2 = 0xFF;
    private int _romSize;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private int _resetRequested;

    public Sg1000Bus(string profile = "sg1000")
    {
        ArgumentNullException.ThrowIfNull(profile);
        _profile = profile.ToLowerInvariant();
        Vdp = new Tms9918a();
        Psg = new Sn76489Psg();
        if (_profile == "sc3000")
        {
            _ppi = new Ppi8255();
        }

        Reset();
    }

    public string Name => _profile == "sc3000" ? "Sega SC-3000 bus" : "Sega SG-1000 bus";
    public string Profile => _profile;
    public Tms9918a Vdp { get; }
    public Sn76489Psg Psg { get; }
    public Ppi8255? Ppi => _ppi;
    public bool HasCartridge => _romSize > 0;
    public int RamSize => _profile == "sc3000" ? 0x0800 : 0x0400;

    public (int Width, int Height) FrameSize => (Tms9918a.FrameWidth, Tms9918a.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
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
        Array.Clear(_ram, 0, _ram.Length);
        Vdp.Reset();
        Psg.Reset();
        _ppi?.Reset();
        _frameCycle = 0;
        _nextLine = 0;
        _cpu?.SetIrq(false);
        Vdp.RenderFramePreserveStatus(_indices);
        PublishFrame();
    }

    public void LoadCartridge(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Array.Clear(_rom, 0, _rom.Length);
        _romSize = Math.Min(data.Length, _rom.Length);
        if (_romSize > 0)
        {
            Array.Copy(data, 0, _rom, 0, _romSize);
        }
    }

    public void InsertCartridge(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0 || data.Length > MaxCartridgeSize)
        {
            throw new ArgumentException($"SG-1000 cartridge ROM must be between 1 and {MaxCartridgeSize} bytes.", nameof(data));
        }

        LoadCartridge(data);
        _ = Interlocked.Exchange(ref _resetRequested, 1);
    }

    public void EjectCartridge()
    {
        Array.Clear(_rom, 0, _rom.Length);
        _romSize = 0;
        _ = Interlocked.Exchange(ref _resetRequested, 1);
    }

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    public void SetJoystick(int port, byte state)
    {
        if (port == 1)
        {
            _joy1 = state;
        }
        else if (port == 2)
        {
            _joy2 = state;
        }
    }

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "SG-1000 supports joystick ports 1 and 2.");
        }

        _joysticks[port - 1] = buttons;
        UpdateJoystickPorts();
    }

    public JoystickButtons GetJoystick(int port) =>
        port is 1 or 2
            ? _joysticks[port - 1]
            : throw new ArgumentOutOfRangeException(nameof(port), port, "SG-1000 supports joystick ports 1 and 2.");

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public byte Read(ushort address)
    {
        if (address < 0xC000)
        {
            return _romSize == 0 ? (byte)0xFF : _rom[address % _romSize];
        }

        return _profile == "sc3000"
            ? _ram[address & 0x07FF]
            : _ram[address & 0x03FF];
    }

    public void Write(ushort address, byte value)
    {
        if (address < 0xC000)
        {
            return;
        }

        if (_profile == "sc3000")
        {
            _ram[address & 0x07FF] = value;
        }
        else
        {
            _ram[address & 0x03FF] = value;
        }
    }

    public byte In(ushort port) => ReadIo(port);

    public void Out(ushort port, byte value) => WriteIo(port, value);

    public byte ReadIo(ushort port)
    {
        byte p = (byte)(port & 0xFF);
        if (p is >= 0x80 and <= 0xBF)
        {
            byte value = Vdp.Read(p);
            _cpu?.SetIrq(Vdp.IntPending);
            return value;
        }

        if (p is >= 0xC0 and <= 0xFF)
        {
            if (_profile == "sc3000" && _ppi is not null && p is >= 0xDC and <= 0xDF)
            {
                return _ppi.In((ushort)(p & 0x03));
            }

            return (p & 1) == 0 ? _joy1 : _joy2;
        }

        return 0xFF;
    }

    public void WriteIo(ushort port, byte value)
    {
        byte p = (byte)(port & 0xFF);
        if (p is >= 0x40 and <= 0x7F)
        {
            Psg.Write(value);
        }
        else if (p is >= 0x80 and <= 0xBF)
        {
            Vdp.Write(p, value);
            _cpu?.SetIrq(Vdp.IntPending);
        }
        else if (p is >= 0xC0 and <= 0xFF)
        {
            if (_profile == "sc3000" && _ppi is not null && p is >= 0xDC and <= 0xDF)
            {
                _ppi.Out((ushort)(p & 0x03), value);
            }
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        Psg.Advance(cycles * 15, ClockHz * 15);

        _frameCycle += cycles;
        while (true)
        {
            while (_nextLine < 192 && _frameCycle >= (_nextLine + 1) * CyclesPerLine)
            {
                Vdp.RenderLine(_indices, _nextLine);
                if (++_nextLine == 192)
                {
                    Vdp.EndFrame(_indices);
                    PublishFrame();
                }
            }

            if (_frameCycle < CyclesPerFrame)
            {
                break;
            }

            _frameCycle -= CyclesPerFrame;
            _nextLine = 0;
        }

        _cpu?.SetIrq(Vdp.IntPending);
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != Tms9918a.FrameSize)
        {
            throw new ArgumentException($"SG-1000 frame must be {Tms9918a.FrameWidth}x{Tms9918a.FrameHeight} pixels.", nameof(argb));
        }

        lock (_frameLock)
        {
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public int ReadSamples(Span<short> destination) => Psg.ReadSamples(destination);

    public byte[] CaptureRam() => (byte[])_ram.Clone();

    public void RestoreRam(byte[] ram)
    {
        ArgumentNullException.ThrowIfNull(ram);
        if (ram.Length <= _ram.Length)
        {
            Array.Copy(ram, _ram, ram.Length);
        }
    }

    public Sg1000BusSnapshot CaptureState() =>
        new(_profile, (byte[])_ram.Clone(), _frameCycle, _nextLine, _ppi?.CaptureState());

    public void RestoreState(Sg1000BusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram is null || snapshot.Ram.Length != _ram.Length)
        {
            throw new ArgumentException("Invalid SG-1000 RAM snapshot.", nameof(snapshot));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.FrameCycle);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.NextLine);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(snapshot.NextLine, 192);

        snapshot.Ram.CopyTo(_ram, 0);
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        if (_ppi is not null && snapshot.Ppi is not null)
        {
            _ppi.RestoreState(snapshot.Ppi);
        }

        Volatile.Write(ref _resetRequested, 0);
        Vdp.RenderFramePreserveStatus(_indices);
        PublishFrame();
        _cpu?.SetIrq(Vdp.IntPending);
    }

    private void UpdateJoystickPorts()
    {
        JoystickButtons p1 = _joysticks[0];
        JoystickButtons p2 = _joysticks[1];

        byte dc = 0xFF;
        if ((p1 & JoystickButtons.Up) != 0) dc = (byte)(dc & ~0x01);
        if ((p1 & JoystickButtons.Down) != 0) dc = (byte)(dc & ~0x02);
        if ((p1 & JoystickButtons.Left) != 0) dc = (byte)(dc & ~0x04);
        if ((p1 & JoystickButtons.Right) != 0) dc = (byte)(dc & ~0x08);
        if ((p1 & JoystickButtons.Fire) != 0) dc = (byte)(dc & ~0x10);
        if ((p2 & JoystickButtons.Up) != 0) dc = (byte)(dc & ~0x40);
        if ((p2 & JoystickButtons.Down) != 0) dc = (byte)(dc & ~0x80);
        _joy1 = dc;

        byte dd = 0xFF;
        if ((p2 & JoystickButtons.Left) != 0) dd = (byte)(dd & ~0x01);
        if ((p2 & JoystickButtons.Right) != 0) dd = (byte)(dd & ~0x02);
        if ((p2 & JoystickButtons.Fire) != 0) dd = (byte)(dd & ~0x04);
        _joy2 = dd;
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
}
