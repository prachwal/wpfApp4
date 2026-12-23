using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Cpc;

// perf-reviewed 2026-12-02: CPC 6128 +65%, 317 FPS (commit 80f5d4f, liczba dla całej maszyny).
/// <summary>
/// Magistrala CPC: pamięć (<see cref="CpcMemory"/>), porty dekodowane bitami adresu (jedno OUT może trafić kilka układów,
/// IN z kilku układów = AND, nieobsłużone = 0xFF) i takt urządzeń: co 4 T (1 µs) Gate Array + CRTC i AY (1 MHz);
/// klawiatura, magnetofon i kontroler dyskietek (6128, DDI-1) dostają T-stany 4 MHz. Wzór portów: personal-004 <c>Cpc464Bus</c> (tam dekodowanie po całym bajcie).
/// </summary>
public sealed class CpcBus : IBus, IPortBus, IDevice, IMachineFrameDisplay<CpcFrame>, IAudioStreamSource, IJoystickInput, IDeviceAccessSync
{
    private readonly PcmRing _pcm = new(Ay38910.SampleRateHz);
    private readonly CpcScreenText _screenText;
    private IInterruptible? _cpu;
    private long _cycleRemainder;
    private short _lastSample;
    private JoystickButtons _joystick1;
    private JoystickButtons _joystick2;
    private bool _tapeIn;

    public CpcBus(CpcMemory memory, CpcKeyboard keyboard, bool fiftyHz = true, Fdc765? fdc = null, CpcPrinter? printer = null)
    {
        Fdc = fdc;
        Memory = memory ?? throw new ArgumentNullException(nameof(memory));
        Keyboard = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        Printer = printer ?? new CpcPrinter();
        Crtc = new Crtc6545();
        GateArray = new CpcGateArray(Crtc, memory);
        Ay = new Ay38910(1_000_000);
        Ay.AttachOutput(_pcm);
        Ppi = new CpcPpi(Ay, keyboard, () => Crtc.VSync, () => _tapeIn, fiftyHz, () => Printer.IsBusy);
        Cassette = new CassetteDeck(() => Ppi.MotorOn, level => _tapeIn = level, () => Ppi.TapeOut, 4_000_000, "CPC");
        _screenText = new CpcScreenText(memory.Font);
    }

    public string Name => "Amstrad CPC bus";
    public CpcMemory Memory { get; }
    public CpcKeyboard Keyboard { get; }
    public Crtc6545 Crtc { get; }
    public CpcGateArray GateArray { get; }
    public Ay38910 Ay { get; }
    public CpcPpi Ppi { get; }
    public CpcPrinter Printer { get; }
    public CassetteDeck Cassette { get; }
    /// <summary>µPD765 (CPC 6128 / DDI-1); null w gołym 464.</summary>
    public Fdc765? Fdc { get; }
    public Action? BeforeDeviceAccess { get; set; }

    public void AttachCpu(IInterruptible cpu) => _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

    public byte Read(uint address) => Memory.Read((ushort)address);
    public void Write(uint address, byte value) => Memory.Write((ushort)address, value);

    public byte In(ushort port)
    {
        BeforeDeviceAccess?.Invoke();
        byte value = 0xFF;
        if ((port & 0x4000) == 0 && ((port >> 8) & 3) == 3) value &= Crtc.Read(1);
        if ((port & 0x0800) == 0) value &= Ppi.Read((port >> 8) & 3);
        if (Fdc is not null && (port & 0x0480) == 0 && (port & 0x0100) != 0)
            value &= (port & 1) == 0 ? Fdc.ReadStatus() : Fdc.ReadData();
        return value;
    }

    public void Out(ushort port, byte value)
    {
        BeforeDeviceAccess?.Invoke();
        if ((port & 0xC000) == 0x4000) GateArray.Write(value);
        if ((port & 0x4000) == 0)
        {
            switch ((port >> 8) & 3)
            {
                case 0: Crtc.Write(0, value); break;
                case 1: Crtc.Write(1, value); break;
            }
        }
        if ((port & 0x2000) == 0) Memory.UpperRom = value;
        if ((port & 0x0800) == 0) Ppi.Write((port >> 8) & 3, value);
        if (Fdc is not null && (port & 0x0480) == 0)
        {
            if ((port & 0x0100) == 0) Fdc.SetMotor((value & 1) != 0); // FA7E: silnik obu napędów
            else if ((port & 1) != 0) Fdc.WriteData(value);           // FB7F: dane
        }
        if ((port & 0x1000) == 0) Printer.Write(value);
    }

    public void Reset()
    {
        Memory.Reset();
        Crtc.Reset();
        GateArray.Reset();
        Ay.Reset();
        Keyboard.Reset();
        Ppi.Reset();
        Printer.Reset();
        Cassette.Reset();
        Fdc?.Reset();
        _cycleRemainder = 0;
        _tapeIn = false;
        _cpu?.SetIrq(false);
    }

    public CpcBusState CaptureState() => new(_cycleRemainder, _tapeIn);

    public void RestoreState(CpcBusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfNegative(state.CycleRemainder);
        _cycleRemainder = state.CycleRemainder;
        _tapeIn = state.TapeIn;
        _cpu?.SetIrq(GateArray.Irq);
    }

    /// <summary>Takty CPU (T-stany 4 MHz): co pełne 4 T jedna mikrosekunda Gate Array/CRTC/AY, potem linia IRQ do Z80.</summary>
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;
        Keyboard.Advance(cycles);
        Cassette.Advance(cycles);
        Fdc?.Advance(cycles);
        _cycleRemainder += cycles;
        int ticks = (int)(_cycleRemainder >> 2);
        if (ticks > 0)
        {
            _cycleRemainder &= 3;
            GateArray.Advance(ticks);
            Ay.Advance(ticks);
        }
        _cpu?.SetIrq(GateArray.Irq);
    }

    // --- obraz ---
    public (int Width, int Height) FrameSize => (CpcGateArray.FrameWidth, CpcGateArray.FrameHeight);
    public long CopyFrameTo(Span<uint> argb) => GateArray.CopyFrameTo(argb);
    public long FrameVersion => GateArray.FrameVersion;
    public int Columns => CpcScreenText.Columns(Crtc, GateArray.Mode);
    public int Rows => CpcScreenText.Rows(Crtc);

    /// <summary>Tekst ekranu rozpoznany z RAM (ASCII), patrz <see cref="CpcScreenText"/>.</summary>
    public ReadOnlySpan<byte> TextCells
    {
        get
        {
            var mode = GateArray.Mode;
            var length = CpcScreenText.Columns(Crtc, mode) * CpcScreenText.Rows(Crtc);
            var text = new byte[length];
            _screenText.Read(Memory, Crtc, mode, text);
            return text;
        }
    }

    /// <summary>Tryb albo R1/R6 mogą się zmienić między odczytem <see cref="Columns"/> a kopią – kopiuje część wspólną.</summary>
    public long CopyTextCellsTo(Span<byte> destination)
    {
        var text = TextCells;
        var count = Math.Min(text.Length, destination.Length);
        text[..count].CopyTo(destination);
        destination[count..].Fill((byte)' ');
        return FrameVersion;
    }

    public void CopyDisplayTextTo(Span<char> destination)
    {
        var cells = new byte[destination.Length];
        _screenText.Read(Memory, Crtc, GateArray.Mode, cells, destination);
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

    // --- joystick: port 1 = wiersz 9, port 2 = wiersz 6 (↑ ↓ ← → = bity 0–3, ogień = Fire 2, bit 4 – pin 6, jedyny przycisk zwykłego joysticka) ---
    public int JoystickPorts => 2;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        byte bits = (byte)(((int)buttons & 0x0F) | ((buttons & JoystickButtons.Fire) != 0 ? 0x10 : 0));
        switch (port)
        {
            case 1:
                _joystick1 = buttons;
                Keyboard.SetJoystick(bits);
                break;
            case 2:
                _joystick2 = buttons;
                Keyboard.SetJoystick2(bits);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(port));
        }
    }

    public JoystickButtons GetJoystick(int port) => port switch
    {
        1 => _joystick1,
        2 => _joystick2,
        _ => throw new ArgumentOutOfRangeException(nameof(port)),
    };
}

public sealed record CpcBusState(long CycleRemainder, bool TapeIn);
