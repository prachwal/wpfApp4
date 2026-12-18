using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.V9938;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Msx;

public sealed record MsxBusStateSnapshot(
    byte PortC,
    byte R15,
    long FrameCycle,
    int NextLine,
    long AyRemainder);

/// <summary>
/// Magistrala MSX1: sloty (<see cref="MsxMemory"/>), porty dekodowane młodszym bajtem (VDP 0x98/0x99, AY 0xA0–0xA2,
/// PPI 0xA8–0xAB; nieobsłużone IN = 0xFF), takt urządzeń: AY co 2 T (1,79 MHz), VDP raz na ramkę 59 736 T
/// (klatka po linii 192, flaga F → IRQ przy R1 bit 5). Joystick przez AY R14 (port wybrany R15 bit 6).
/// Wzór: personal-003 <c>Msx1Machine</c>/<c>Msx1Ports</c>; PPI tylko tryb 0 (A = sloty, B = wiersz klawiatury, C = wybór wiersza).
/// </summary>
public sealed class MsxBus : IBus, IPortBus, IDevice, IMachineFrameDisplay<MsxFrame>, IAudioStreamSource, IJoystickInput, IMsxCartridgePort
{
    private const int TextRows = 24;
    private readonly PcmRing _pcm = new(Ay38910.SampleRateHz);
    private readonly Ppi8255 _ppi = new();
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame;
    private readonly uint[] _renderFrame;
    private readonly Lock _frameLock = new();
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private IInterruptible? _cpu;
    private long _frameCycle;
    private int _nextLine; // następna linia obszaru aktywnego (0–191) do narysowania w bieżącej klatce
    private long _ayRemainder;
    private int _portAdvanced;
    private long _frameVersion;
    private short _lastSample;
    // Pins 6/7 float high and pin 8 is low until software drives them through PSG port B (R15).
    private const byte IdleRegister15 = 0x0F;
    private byte _r15 = IdleRegister15;
    private int _resetRequested;

    public MsxBus(MsxMemory memory, MsxKeyboard keyboard, MsxDiskInterface? disk = null, MsxPrinter? printer = null)
    {
        Memory = memory ?? throw new ArgumentNullException(nameof(memory));
        Keyboard = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        Disk = disk;
        Printer = printer ?? new MsxPrinter();
        if (disk is not null)
        {
            memory.DiskRead = disk.Read;
            memory.DiskWrite = disk.Write;
        }
        Vdp = new Tms9918a();
        Vdp2 = memory.IsMsx2 ? new V9938() : null;
        _frame = new uint[Vdp2 is null ? Tms9918a.FrameSize : V9938.FrameSize];
        _renderFrame = Vdp2 is null ? [] : new uint[V9938.FrameSize];
        Ay = new Ay38910(1_789_773);
        Ay.AttachOutput(_pcm);
        Ay.PortBOutput += value => { _r15 = value; UpdateJoystickPort(); };
        _ppi.Out(3, 0x82); // tryb 0: A wyjście (sloty), B wejście (klawiatura), C wyjście (wiersz/kaseta/klik)
        UpdateJoystickPort();
    }

    public string Name => Vdp2 is null ? "MSX1 bus" : "MSX2 bus";
    public MsxMemory Memory { get; }
    public MsxKeyboard Keyboard { get; }
    public Tms9918a Vdp { get; }
    public V9938? Vdp2 { get; }
    public Ay38910 Ay { get; }
    /// <summary>CF-3300 (okno FDC w slocie 3-1); null bez dysku.</summary>
    public MsxDiskInterface? Disk { get; }
    public MsxPrinter Printer { get; }
    public Ppi8255 Ppi => _ppi;

    /// <summary>PPI port C: bity 0–3 wiersz klawiatury, 4 silnik kasety (0 = wł.), 5 zapis kasety, 6 LED CAPS, 7 klik.</summary>
    public byte PortC => _ppi.PortC;

    public void AttachCpu(IInterruptible cpu) => _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

    public byte Read(uint address) => Memory.Read((ushort)address);
    public void Write(uint address, byte value) => Memory.Write((ushort)address, value);

    public byte In(ushort port) => (byte)port switch
    {
        >= 0x98 and <= 0x9B when Vdp2 is not null => Vdp2.Read(port),
        0x98 or 0x99 => Vdp.Read(port),
        >= 0xFC => Memory.ReadMapper(port & 3),
        0xA2 => Ay.ReadRegister(Ay.SelectedRegister),
        0xA8 => Memory.PrimarySlots,
        0xA9 => ReadPpiPortB(),
        0xAA => _ppi.In(2),
        0x90 => Printer.ReadStatus(),
        _ => 0xFF,
    };

    private byte ReadPpiPortB()
    {
        _ppi.PortBInput = Keyboard.ReadRow(_ppi.PortC & 0x0F);
        return _ppi.In(1);
    }

    public void Out(ushort port, byte value)
    {
        switch ((byte)port)
        {
            case >= 0x98 and <= 0x9B when Vdp2 is not null: Vdp2.Write(port, value); break;
            case 0x98 or 0x99: Vdp.Write(port, value); break;
            case >= 0xFC: Memory.WriteMapper(port & 3, value); break;
            case 0xA0: Ay.Out(0, value); break;
            case 0xA1: Ay.Out(1, value); break;
            case 0x90: Printer.WriteStrobe(value); break;
            case 0x91: Printer.WriteData(value); break;
            case 0xA8:
                Memory.PrimarySlots = value;
                _ppi.Out(0, value);
                break;
            case 0xAA:
                _ppi.Out(2, value);
                break;
            case 0xAB when (value & 0x80) == 0: // set/reset bitu C; słowo trybu ignorowane (MSX: A wyj., B wej., C wyj.)
                _ppi.Out(3, value);
                break;
        }
    }

    public void Reset()
    {
        _portAdvanced = 0;
        Memory.Reset();
        Vdp.Reset();
        Vdp2?.Reset();
        Ay.Reset();
        Keyboard.Reset();
        Disk?.Reset();
        Printer.Reset();
        _ppi.Reset();
        _ppi.Out(3, 0x82);
        _r15 = IdleRegister15;
        UpdateJoystickPort();
        _frameCycle = 0;
        _nextLine = 0;
        _ayRemainder = 0;
        _cpu?.SetIrq(false);
    }

    public MsxBusStateSnapshot CaptureState() => new(
        _ppi.PortC,
        _r15,
        _frameCycle,
        _nextLine,
        _ayRemainder);

    public void RestoreState(MsxBusStateSnapshot snapshot)
    {
        _portAdvanced = 0;
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.FrameCycle);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.NextLine);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(snapshot.NextLine, Vdp2 is null ? 192 : Vdp2.FrameLines);
        if (Vdp2 is not null && snapshot.FrameCycle >= (long)Vdp2.FrameLines * MsxModel.CyclesPerLine)
            throw new InvalidDataException("Invalid MSX2 frame cycle.");
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.AyRemainder);

        _ppi.Reset();
        _ppi.Out(3, 0x82);
        _ppi.Out(0, Memory.PrimarySlots);
        _ppi.Out(2, snapshot.PortC);
        _r15 = snapshot.R15;
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        _ayRemainder = snapshot.AyRemainder;
        Printer.Reset();
        Volatile.Write(ref _resetRequested, 0);
        UpdateJoystickPort();
        if (Vdp2 is null)
        {
            Vdp.RenderFramePreserveStatus(_indices);
            PublishFrame();
        }
        else
        {
            var state = Vdp2.CaptureState();
            for (int line = 0; line < Vdp2.ScreenHeight; line++) Vdp2.RenderLine(_renderFrame, line, false);
            Vdp2.RestoreState(state);
            lock (_frameLock) { _renderFrame.CopyTo(_frame, 0); _frameVersion++; }
        }
        _cpu?.SetIrq(Vdp2?.IntPending ?? Vdp.IntPending);
    }

    // perf-reviewed 2026-12-18: Release 20k MSX2 steps, best of 5, port sync off/on 14.20/14.52 ms.
    internal void SynchronizePortAccess(int tState)
    {
        // The runtime advances the whole instruction after Step; deduct this prefix then.
        ArgumentOutOfRangeException.ThrowIfLessThan(tState, _portAdvanced);
        int elapsed = tState - _portAdvanced;
        AdvanceDevices(elapsed);
        _portAdvanced = tState;
    }

    /// <summary>T-stany Z80: klawiatura, FDC, AY, raster i IRQ.</summary>
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        ArgumentOutOfRangeException.ThrowIfLessThan(cycles, _portAdvanced);
        cycles -= _portAdvanced;
        _portAdvanced = 0;
        AdvanceDevices(cycles);
    }

    private void AdvanceDevices(long cycles)
    {
        if (cycles == 0) return;
        Keyboard.Advance(cycles);
        Disk?.Advance(cycles);
        _ayRemainder += cycles;
        Ay.Advance(_ayRemainder >> 1);
        _ayRemainder &= 1;

        if (Vdp2 is not null)
        {
            while (cycles > 0)
            {
                int lines = Vdp2.FrameLines;
                long frameLength = (long)lines * MsxModel.CyclesPerLine;
                long advance = Math.Min(cycles, frameLength - _frameCycle);
                Vdp2.Advance(advance);
                _frameCycle += advance;
                cycles -= advance;
                while (_nextLine < lines && _frameCycle >= (_nextLine + 1) * MsxModel.CyclesPerLine)
                {
                    if (_nextLine < Vdp2.ScreenHeight) Vdp2.RenderLine(_renderFrame, _nextLine);
                    Vdp2.Scanline(_nextLine++);
                }
                if (_frameCycle == frameLength)
                {
                    _frameCycle = 0;
                    _nextLine = 0;
                    lock (_frameLock) { _renderFrame.CopyTo(_frame, 0); _frameVersion++; }
                }
            }
            _cpu?.SetIrq(Vdp2.IntPending);
            return;
        }

        _frameCycle += cycles;
        while (true)
        {
            // Linia n obszaru aktywnego jest rysowana na jej końcu (rejestry z chwili końca linii – efekty rastrowe), po linii 191 F i publikacja klatki.
            while (_nextLine < 192 && _frameCycle >= (_nextLine + 1) * MsxModel.CyclesPerLine)
            {
                Vdp.RenderLine(_indices, _nextLine);
                if (++_nextLine == 192)
                {
                    Vdp.EndFrame(_indices);
                    PublishFrame();
                }
            }
            if (_frameCycle < MsxModel.CyclesPerFrame) break;
            _frameCycle -= MsxModel.CyclesPerFrame;
            _nextLine = 0;
        }
        _cpu?.SetIrq(Vdp.IntPending);
    }

    private void PublishFrame()
    {
        var palette = Tms9918a.Palette;
        lock (_frameLock)
        {
            for (var i = 0; i < _indices.Length; i++) _frame[i] = palette[_indices[i]];
            _frameVersion++;
        }
    }

    // --- obraz ---
    public (int Width, int Height) FrameSize => Vdp2 is null
        ? (Tms9918a.FrameWidth, Tms9918a.FrameHeight) : (V9938.FrameWidth, V9938.FrameHeight);

    public long CopyFrameTo(Span<uint> argb)
    {
        lock (_frameLock)
        {
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => Vdp2 is not null ? Vdp2.Mode == 9 ? 80 : Vdp2.Mode == 1 ? 40 : 32 : Vdp.TextMode ? 40 : 32;
    public int Rows => Vdp2?.ScreenHeight == 212 ? 26 : TextRows;

    /// <summary>Tablica nazw z VRAM (BIOS w trybach tekstowych trzyma tam ASCII).</summary>
    public ReadOnlySpan<byte> TextCells
    {
        get
        {
            var text = new byte[Columns * TextRows];
            // Graphics II i Multicolor: tablica nazw to indeksy kafli, nie znaki – zwracamy spacje zamiast śmieci.
            if (Vdp2 is not null)
            {
                if (Vdp2.Mode is not (1 or 9 or 0)) { Array.Fill(text, (byte)' '); return text; }
                int address = (Vdp2.Registers[2] & 127) << 10;
                for (int i = 0; i < text.Length; i++) text[i] = Vdp2.ReadDisplayByte(address + i);
                return text;
            }
            if ((Vdp.Registers[0] & 0x02) != 0 || (Vdp.Registers[1] & 0x08) != 0) { Array.Fill(text, (byte)' '); return text; }
            var start = Vdp.NameTableAddress;
            for (var i = 0; i < text.Length; i++) text[i] = Vdp.Vram[(start + i) & 0x3FFF];
            return text;
        }
    }

    /// <summary>Tryb może się zmienić między odczytem <see cref="Columns"/> a kopią – kopiuje część wspólną.</summary>
    public long CopyTextCellsTo(Span<byte> destination)
    {
        var text = TextCells;
        var count = Math.Min(text.Length, destination.Length);
        text[..count].CopyTo(destination);
        destination[count..].Fill((byte)' ');
        return FrameVersion;
    }

    // --- dźwięk (AY mono) ---
    public int SampleRate => _pcm.SampleRate;

    public int ReadSamples(Span<short> destination)
    {
        var count = _pcm.Read(destination);
        if (count > 0) _lastSample = destination[count - 1];
        destination[count..].Fill(_lastSample);
        return count;
    }

    // --- joystick: AY R14 = port wybrany R15 bit 6 (bity 0–5 ↑ ↓ ← → spust A, spust B; aktywne 0), bit 6 = 1, bit 7 = kaseta (1) ---
    public int JoystickPorts => 2;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 2);
        _joysticks[port - 1] = buttons;
        UpdateJoystickPort();
    }

    public JoystickButtons GetJoystick(int port) => port is 1 or 2 ? _joysticks[port - 1] : throw new ArgumentOutOfRangeException(nameof(port));

    // JoystickButtons (Up=1, Down=2, Left=4, Right=8, Fire=16) ma ten sam układ bitów co R14.
    private void UpdateJoystickPort()
    {
        int port = (_r15 >> 6) & 1;

        // A standard stick returns its contacts to pin 8 (R15 bit 4 / 5): with that pin high nothing reads pressed.
        bool pin8High = (_r15 & (0x10 << port)) != 0;
        int value = 0xC0 | (~(pin8High ? 0 : (int)_joysticks[port]) & 0x3F);

        // Pins 6 and 7 are bidirectional: software driving one low (R15 bits 0-3) reads that trigger as 0.
        if ((_r15 & (0x01 << (port * 2))) == 0) value &= ~0x10;
        if ((_r15 & (0x02 << (port * 2))) == 0) value &= ~0x20;

        Ay.PortAInput = (byte)value;
    }

    // --- port kartridża: włożenie/wysunięcie i Reset zgłaszają impuls /RESET (odbiera MsxCpuCore) ---
    public IMsxCartridge? Cartridge => Memory.Cartridge;

    public void Insert(IMsxCartridge cartridge)
    {
        Memory.Insert(cartridge);
        PressReset();
    }

    public void Eject()
    {
        Memory.Eject();
        PressReset();
    }

    public void PressReset() => Volatile.Write(ref _resetRequested, 1);

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;
}
