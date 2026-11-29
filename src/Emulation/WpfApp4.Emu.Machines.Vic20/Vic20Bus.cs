using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Devices.Vic6560;
using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Machines.Vic20;

public sealed record Vic20RomSet(byte[] Basic, byte[] Kernal, byte[] Chargen)
{
    public const int BasicSize = 0x2000;
    public const int KernalSize = 0x2000;
    public const int ChargenSize = 0x1000;

    public void Validate()
    {
        if (Basic.Length != BasicSize) throw new ArgumentException("VIC-20 BASIC ROM musi miec 8 KiB.", nameof(Basic));
        if (Kernal.Length != KernalSize) throw new ArgumentException("VIC-20 KERNAL ROM musi miec 8 KiB.", nameof(Kernal));
        if (Chargen.Length != ChargenSize) throw new ArgumentException("VIC-20 ROM znakow musi miec 4 KiB.", nameof(Chargen));
    }
}

/// <summary>
/// Magistrala VIC-20: RAM (5 KB podstawowe + rozszerzenia 3K/8K/16K/24K), ROM znakow $8000, VIC-I $9000, VIA1 $9110 (NMI, joystick, kaseta), VIA2 $9120 (IRQ, klawiatura),
/// RAM koloru $9400 (nibble), BASIC $C000 i KERNAL $E000. Obraz to klatka VIC-I z ramka (<see cref="IMachineFrameDisplay{Vic20Frame}"/>).
/// </summary>
public sealed class Vic20Bus : IBus, IDevice, IMachineFrameDisplay<Vic20Frame>, IJoystickInput, IPaddleInput, ILightPenInput, IAudioStreamSource, IVic20ExpansionPort, WpfApp4.Emu.Machines.Commodore.IC64LoaderBus
{
    public const int CanvasWidth = 216;
    public const int CanvasHeight = 240;
    private readonly object _gate = new();
    private readonly byte[] _ram = new byte[0xC000];
    private readonly bool[] _ramPage = new bool[0xC0]; // strony 256 B; $0000-$03FF i $1000-$1FFF zawsze, rozszerzenia wg konfiguracji
    private readonly byte[] _colorRam = new byte[0x400];
    private readonly byte[] _basic, _kernal, _chargen;
    private readonly Vic20Keyboard _keyboard;
    private readonly uint[] _canvas = new uint[CanvasWidth * CanvasHeight];
    private byte[] _text = [];
    private volatile int _joystick; // bity JoystickButtons
    private int _paddle = PackPaddle(PaddleState.Disconnected);
    private volatile int _lightPenButton;
    private long _frameVersion;
    private IVic20Cartridge? _cart;
    private int _resetRequested;

    public Vic20Bus(Vic20RomSet roms, Vic20Keyboard keyboard, Vic6560Standard standard, int ramKb, Vic20RamBlocks? ramBlocks = null)
    {
        ArgumentNullException.ThrowIfNull(roms);
        roms.Validate();
        _basic = roms.Basic.ToArray();
        _kernal = roms.Kernal.ToArray();
        _chargen = roms.Chargen.ToArray();
        _keyboard = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        for (var page = 0; page < 4; page++) _ramPage[page] = true;           // $0000-$03FF
        for (var page = 0x10; page < 0x20; page++) _ramPage[page] = true;     // $1000-$1FFF
        if (ramBlocks is { } selectedBlocks)
        {
            if ((selectedBlocks & Vic20RamBlocks.At0400) != 0) for (var page = 4; page < 0x10; page++) _ramPage[page] = true;
            if ((selectedBlocks & Vic20RamBlocks.At2000) != 0) for (var page = 0x20; page < 0x40; page++) _ramPage[page] = true;
            if ((selectedBlocks & Vic20RamBlocks.At4000) != 0) for (var page = 0x40; page < 0x60; page++) _ramPage[page] = true;
            if ((selectedBlocks & Vic20RamBlocks.AtA000) != 0) for (var page = 0xA0; page < 0xC0; page++) _ramPage[page] = true;
        }
        else
        {
            if (ramKb >= 8) for (var page = 4; page < 0x10; page++) _ramPage[page] = true;
            var blocks = ramKb switch { >= 32 => 3, >= 24 => 2, >= 16 => 1, _ => 0 };
            for (var page = 0x20; page < 0x20 + (blocks * 0x20); page++) _ramPage[page] = true;
        }
        Via1 = new Via6522();
        Via2 = new Via6522();
        Vic = new Vic6560(ReadVicMemory, offset => (byte)(_colorRam[offset & 0x3FF] & 0x0F), standard);
        Tape = new Vic20TapeDeck(Via1, Via2, (long)Vic.ClockHz);
        Via1.SetCa1(true); // linia RESTORE spoczywa wysoko (zbocze opadajace = NMI)
        _keyboard.RestoreChanged += pressed => { lock (_gate) Via1.SetCa1(!pressed); };
        Reset();
    }

    public Vic6560 Vic { get; }
    public Via6522 Via1 { get; }
    public Via6522 Via2 { get; }
    public CbmIecBus? IecBus { get; set; }
    internal Vic20IecBinding? IecBinding { get; set; }
    internal Vic20UserPortAdapter? UserPort { get; set; }

    /// <summary>Magnetofon (.tap) na porcie kasety.</summary>
    public Vic20TapeDeck Tape { get; }
    public string Name => "VIC-20 memory and I/O";

    public Vic20BusState CaptureState()
    {
        lock (_gate)
        {
            if (_cart is not null) throw new NotSupportedException("Snapshot VIC-20 z włożonym kartridżem nie jest obsługiwany.");
            return new Vic20BusState(Vic20BusState.CurrentVersion, _ram.Length, (byte[])_ram.Clone(), (byte[])_colorRam.Clone(),
                (bool[])_ramPage.Clone(), Via1.CaptureState(), Via2.CaptureState(), Vic.CaptureState(), _joystick,
                _paddle, _lightPenButton != 0, _frameVersion);
        }
    }

    public void RestoreState(Vic20BusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_gate)
        {
            if (_cart is not null) throw new NotSupportedException("Snapshot VIC-20 z włożonym kartridżem nie jest obsługiwany.");
            if (state.Version != Vic20BusState.CurrentVersion || state.RamSize != _ram.Length || state.Ram.Length != _ram.Length
                || state.ColorRam.Length != _colorRam.Length || state.RamPages.Length != _ramPage.Length || !state.RamPages.SequenceEqual(_ramPage))
                throw new ArgumentException("Snapshot VIC-20 nie pasuje do konfiguracji pamięci.", nameof(state));
            state.Ram.CopyTo(_ram, 0); state.ColorRam.CopyTo(_colorRam, 0);
            Via1.RestoreState(state.Via1); Via2.RestoreState(state.Via2); Vic.RestoreState(state.Vic);
            _joystick = state.Joystick; _paddle = state.Paddle; _lightPenButton = state.LightPenButton ? 1 : 0;
            ApplyPaddleToVic(); ComposeFrame(); _frameVersion = state.FrameVersion;
        }
    }

    /// <summary>Linia IRQ procesora: VIA2.</summary>
    public bool Irq { get { lock (_gate) return Via2.Irq; } }

    /// <summary>Linia NMI procesora: VIA1 (RESTORE na CA1, timery VIA1).</summary>
    public bool NmiAsserted { get { lock (_gate) return Via1.Irq; } }

    public byte Read(uint address)
    {
        if (address > 0xFFFF) return 0xFF;
        lock (_gate) return ReadLocked((ushort)address);
    }

    /// <summary>Odczyt dla debuggera: bez skutków ubocznych (odczyt VIA kasuje flagi, a bloku 5 Final Expansion zmienia blokadę).</summary>
    public byte Peek(ushort address)
    {
        lock (_gate)
        {
            if (address is >= 0x9110 and <= 0x911F)
            {
                DriveVia1Inputs();
                return Via1.Peek((uint)(address & 0x0F));
            }
            if (address is >= 0x9120 and <= 0x912F)
            {
                DriveVia2Inputs();
                return Via2.Peek((uint)(address & 0x0F));
            }
            if (_cart is Vic20FinalExpansionCartridge && IsCartridgeAddress(address)) return (byte)(address >> 8);
            return ReadLocked(address);
        }
    }

    public void Write(uint address, byte value)
    {
        if (address > 0xFFFF) return;
        lock (_gate)
        {
            if (_cart is { } cartridge && IsCartridgeAddress((ushort)address) && cartridge.TryWrite((ushort)address, value)) return;
            if (address < 0x8000)
            {
                if (_ramPage[address >> 8]) _ram[address] = value;
                return;
            }
            if (address is >= 0xA000 and < 0xC000)
            {
                if (_ramPage[address >> 8]) _ram[address] = value;
                return;
            }
            switch (address)
            {
                case >= 0x9000 and <= 0x900F: Vic.Write(address, value); break;
                case >= 0x9110 and <= 0x911F: Via1.Write(address, value); break;
                case >= 0x9120 and <= 0x912F: Via2.Write(address, value); break;
                case >= 0x9400 and <= 0x97FF: _colorRam[address & 0x3FF] = (byte)(value & 0x0F); break;
            }
        }
    }

    // Okna kartridza: RAM123, bloki $2000-$7FFF, I/O2/I/O3 $9800-$9FFF i $A000-$BFFF.
    private static bool IsCartridgeAddress(ushort address) => address is >= 0x0400 and < 0x1000 or >= 0x2000 and < 0x8000 or >= 0x9800 and < 0xC000;

    public IVic20Cartridge? Cartridge { get { lock (_gate) return _cart; } }

    public void Insert(IVic20Cartridge cartridge)
    {
        ArgumentNullException.ThrowIfNull(cartridge);
        lock (_gate) _cart = cartridge;
        PressReset();
    }

    public void Eject()
    {
        lock (_gate) _cart = null;
        PressReset();
    }

    public void PressReset() => Volatile.Write(ref _resetRequested, 1);

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    /// <summary>Zapisuje bajty wprost do RAM (pod ROM/IO), np. przy ladowaniu z dysku; strony bez RAM sa pomijane.</summary>
    public void LoadRam(int start, ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            for (var index = 0; index < data.Length && start + index < _ram.Length; index++)
                if (_ramPage[(start + index) >> 8]) _ram[start + index] = data[index];
            _frameVersion++;
        }
    }

    byte WpfApp4.Emu.Machines.Commodore.IC64LoaderBus.Read(uint address) => Read(address);

    private byte ReadLocked(ushort address)
    {
        if (_cart is { } cartridge && IsCartridgeAddress(address) && cartridge.TryRead(address, out var romValue)) return romValue;
        if (address < 0x8000 || address is >= 0xA000 and < 0xC000)
            return _ramPage[address >> 8] ? _ram[address] : (byte)(address >> 8);
        return address switch
        {
            < 0x9000 => _chargen[address & 0x0FFF],
            >= 0x9000 and <= 0x900F => Vic.Read(address),
            >= 0x9110 and <= 0x911F => ReadVia1(address),
            >= 0x9120 and <= 0x912F => ReadVia2(address),
            >= 0x9400 and <= 0x97FF => (byte)(0xF0 | (_colorRam[address & 0x3FF] & 0x0F)),
            >= 0xC000 and <= 0xDFFF => _basic[address - 0xC000],
            >= 0xE000 => _kernal[address - 0xE000],
            _ => (byte)(address >> 8)
        };
    }

    // VIA1 port A: PA2 gora, PA3 dol, PA4 lewo, PA5 ogien (aktywne niskim); PA0/PA1 szyna szeregowa, PA6 kaseta - spoczynkowo wysoko.
    private byte ReadVia1(ushort address)
    {
        DriveVia1Inputs();
        return Via1.Read(address);
    }

    private void DriveVia1Inputs()
    {
        var joystick = _joystick | (GetPaddle(1).Button || _lightPenButton != 0 ? (int)JoystickButtons.Fire : 0); // przycisk paddle i pióra to linia Fire
        var input = (byte)0xFF;
        if ((joystick & (int)JoystickButtons.Up) != 0) input &= 0xFB;
        if ((joystick & (int)JoystickButtons.Down) != 0) input &= 0xF7;
        if ((joystick & (int)JoystickButtons.Left) != 0) input &= 0xEF;
        if ((joystick & (int)JoystickButtons.Fire) != 0) input &= 0xDF;
        if (Tape.PlayPressed) input &= 0xBF; // PA6 = 0: klawisz PLAY wcisniety
        if (IecBus is { } iec)
        {
            if (!iec.ClockReleased) input &= 0xFE;
            if (!iec.DataReleased) input &= 0xFD;
        }
        Via1.PortAInput = input;
        Via1.PortBInput = UserPort?.PortBInput ?? 0xFF;
    }

    internal void SyncIecInputs(bool clockReleased, bool dataReleased)
    {
        var input = Via1.PortAInput;
        Via1.PortAInput = (byte)((clockReleased ? input | 0x01 : input & ~0x01) &
            (dataReleased ? 0xFF : 0xFD));
    }

    // VIA2: PB = kolumny klawiatury (wyjscie) + PB7 joystick w prawo (wejscie), PA = wiersze klawiatury (wejscie).
    private byte ReadVia2(ushort address)
    {
        DriveVia2Inputs();
        return Via2.Read(address);
    }

    private void DriveVia2Inputs()
    {
        var ddrb = Via2.Peek(2);
        var selected = (byte)(Via2.PortBOutput | ~ddrb);
        Via2.PortAInput = _keyboard.ReadRows(selected);
        Via2.PortBInput = (_joystick & (int)JoystickButtons.Right) != 0 ? (byte)0x7F : (byte)0xFF;
    }

    // Adres VIC (14 bit) -> fizyczna pamiec: RAM, ROM znakow (bez rejestrow I/O).
    private byte ReadVicMemory(ushort vicAddress)
    {
        var cpu = Vic6560.ToCpuAddress(vicAddress);
        if (cpu < 0x8000) return _ramPage[cpu >> 8] ? _ram[cpu] : (byte)0;
        if (cpu < 0x9000) return _chargen[cpu & 0x0FFF];
        return 0;
    }

    public void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_ram);
            Array.Clear(_colorRam);
            _cart?.Reset();
            _keyboard.Reset();
            Via1.Reset();
            Via1.PortBInput = 0xFF;
            Via2.Reset();
            Via1.SetCa1(true);
            Vic.Reset();
            ApplyPaddleToVic();
            _frameVersion++;
        }
    }

    /// <summary>Taktuje VIC i oba VIA o <paramref name="cycles"/> cykli procesora; po ukonczonej klatce VIC sklada obraz.</summary>
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;
        lock (_gate)
        {
            _keyboard.Advance(cycles);
            Via1.Advance(cycles);
            Via2.Advance(cycles);
            Tape.Advance(cycles);
            var line = Vic.RasterLine;
            Vic.Advance(cycles);
            if (Vic.RasterLine < line) ComposeFrame(); // zawinieciu rastra towarzyszy nowa klatka VIC
        }
    }

    private void ComposeFrame()
    {
        var border = Vic6560.Palette[Vic.BorderColor];
        Array.Fill(_canvas, border);
        var frame = Vic.FrameBuffer;
        var width = Vic.FrameWidth;
        var height = Vic.FrameHeight;
        if (width > 0 && height > 0)
        {
            var left = Math.Max((CanvasWidth - width) / 2, 0);
            var top = Math.Max((CanvasHeight - height) / 2, 0);
            var copyWidth = Math.Min(width, CanvasWidth - left);
            var copyHeight = Math.Min(height, CanvasHeight - top);
            for (var y = 0; y < copyHeight; y++)
                frame.Slice(y * width, copyWidth).CopyTo(_canvas.AsSpan(((top + y) * CanvasWidth) + left, copyWidth));
        }
        _frameVersion++;
    }

    public (int Width, int Height) FrameSize => (CanvasWidth, CanvasHeight);

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != _canvas.Length) throw new ArgumentException("Bufor musi miec rozmiar klatki VIC-20.", nameof(argb));
        lock (_gate)
        {
            _canvas.CopyTo(argb);
            return _frameVersion;
        }
    }

    public long FrameVersion { get { lock (_gate) return _frameVersion; } }
    public int Columns { get { lock (_gate) return Math.Max(Vic.Columns, 1); } }
    public int Rows { get { lock (_gate) return Math.Max(Vic.Rows, 1); } }

    /// <summary>Kody ekranowe macierzy znakow VIC (tekst do emu_screen i testow).</summary>
    public ReadOnlySpan<byte> TextCells
    {
        get
        {
            lock (_gate)
            {
                var columns = Math.Max(Vic.Columns, 1);
                var rows = Math.Max(Vic.Rows, 1);
                if (_text.Length != columns * rows) _text = new byte[columns * rows];
                for (var index = 0; index < _text.Length; index++)
                {
                    var cpu = Vic6560.ToCpuAddress((Vic.ScreenMatrixBase + index) & 0x3FFF);
                    _text[index] = cpu < 0x8000 && _ramPage[cpu >> 8] ? _ram[cpu] : (byte)0x20;
                }
                return _text;
            }
        }
    }

    public int SampleRate => Vic.SampleRate;
    public int ReadSamples(Span<short> destination) => Vic.ReadSamples(destination);

    public int JoystickPorts => 1;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(port)); // jedyny port; 2 to alias 1 (wspolny wybor portu w GUI)
        _joystick = (int)buttons & 0x1F;
    }

    public JoystickButtons GetJoystick(int port) =>
        port is < 1 or > 2 ? throw new ArgumentOutOfRangeException(nameof(port)) : (JoystickButtons)((_joystick & 0x1F) | (GetPaddle(1).Button || _lightPenButton != 0 ? (int)JoystickButtons.Fire : 0));

    // Paddle: jeden port sterowania (port 2 to alias 1, jak w joysticku); osie czyta CPU z $9008/$9009, przycisk to linia Fire (PA5).
    private static int PackPaddle(PaddleState state) => state.X | (state.Y << 8) | (state.Button ? 1 << 16 : 0);

    public void SetPaddle(int port, PaddleState state)
    {
        if (port is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(port));
        Interlocked.Exchange(ref _paddle, PackPaddle(state));
        lock (_gate) ApplyPaddleToVic();
    }

    public PaddleState GetPaddle(int port)
    {
        if (port is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(port));
        var packed = Volatile.Read(ref _paddle);
        return new PaddleState((byte)packed, (byte)(packed >> 8), (packed & (1 << 16)) != 0);
    }

    private void ApplyPaddleToVic()
    {
        var state = GetPaddle(1);
        Vic.PaddleX = state.X;
        Vic.PaddleY = state.Y;
    }

    /// <summary>
    /// Pióro świetlne: piksel obrazu (<see cref="CanvasWidth"/>×<see cref="CanvasHeight"/>) przeliczany na rejestry <c>$9006/$9007</c> w tych samych
    /// jednostkach co początek ekranu <c>$9000/$9001</c>: X co 4 piksele, Y co 2 linie, liczone od lewego górnego rogu obszaru znaków.
    /// (ponytail: rejestry nie są zatrzaskiwane przez wiązkę, więc program widzi pozycję od razu; wystarcza do testów i myszy)
    /// </summary>
    public bool TriggerLightPenAtVisiblePixel(int x, int y)
    {
        if (x is < 0 or >= CanvasWidth || y is < 0 or >= CanvasHeight) return false;
        lock (_gate)
        {
            var width = Vic.FrameWidth;
            var height = Vic.FrameHeight;
            if (width <= 0 || height <= 0) return false;
            var left = Math.Max((CanvasWidth - width) / 2, 0);
            var top = Math.Max((CanvasHeight - height) / 2, 0);
            Vic.LightPenX = (byte)Math.Clamp(Vic.OriginX + (int)Math.Floor((x - left) / 4.0), 0, 255);
            Vic.LightPenY = (byte)Math.Clamp(Vic.OriginY + (int)Math.Floor((y - top) / 2.0), 0, 255);
        }
        return true;
    }

    public void SetLightPenButton(bool pressed) => _lightPenButton = pressed ? 1 : 0;
}
