using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Apple2;

public sealed record Apple2SilentypeState(byte[] Buffer, byte Control, ushort Shift,
    byte HorizontalPhase, byte VerticalPhase, byte Head, int X, int Y, int Direction, byte[][] Pages, bool NewPage,
    double[] Temperatures, long CyclesSinceLatch, bool SerialReadEnabled = false, int[]? HeadOnCycles = null);

/// <summary>Apple Silentype synchronous interface and thermal print head.</summary>
public sealed class Apple2SilentypeCard : IApple2ExpansionCard
{
    public const int Slot = 1;
    public const int RomLength = 2 * 1024;
    public const int BufferLength = 256;
    private const int PaperWidth = 498;
    private const int PaperHeight = 660;
    private const int SafetyCycles = (int)(Apple2Machine.ClockHz / 100);
    private static readonly byte[] Phases = [3, 9, 12, 6];
    private readonly byte[] _rom;
    private readonly byte[] _buffer = new byte[BufferLength];
    private readonly List<byte[]> _pages = [];
    private readonly double[] _temperatures = new double[7];
    private readonly int[] _headOnCycles = new int[7];
    private byte _control, _horizontalPhase, _verticalPhase, _head;
    private ushort _shift;
    private int _x = PaperWidth / 2, _y = 10, _direction = 1;
    private long _cyclesSinceLatch;
    private bool _newPage = true, _serialReadEnabled;

    public Apple2SilentypeCard(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != RomLength) throw new ArgumentException("Silentype firmware must be 2 KiB.", nameof(rom));
        _rom = rom.ToArray();
    }

    public string Name => "Apple Silentype interface card (slot 1)";
    public bool HasSlotRom => true;
    public bool HasExpansionRom => true;
    public int PageCount => _pages.Count;
    public event Action? Printed;

    public byte ReadIo(uint offset)
    {
        if ((offset & 2) != 0)
            return (byte)(((_control & 0x10) != 0 ? 0x40 : 0)
                | (_serialReadEnabled && (_shift & 0x8000) != 0 ? 0x80 : 0));
        return offset == 4 && _x == 0 ? (byte)0x80 : (byte)0;
    }

    public void WriteIo(uint offset, byte value)
    {
        if (offset != 1) return;
        byte previousControl = _control;
        _control = value;
        bool clockA = (value & 0x10) != 0;
        bool clockB = (value & 0x02) != 0;
        if (!clockA)
        {
            // A falling latched clock also shifts. With the store clock low,
            // both clocks low clear the serial register.
            if (!clockB && (value & 0x04) == 0) _shift = 0;
            else if (clockB || (previousControl & 0x10) != 0)
                _shift = (ushort)((_shift << 1) | (value & 1));
            return;
        }
        if ((value & 0x04) != 0) return;

        DrawHead();
        _head = (byte)(_shift >> 9);
        for (int pin = 0; pin < 7; pin++)
            if ((_head & (1 << pin)) == 0) _headOnCycles[pin] = 0;
        // Parallel bit 8 selects serial readback on the interface card.
        // https://forums.bannister.org/ubbthreads.php?Number=119517&ubb=showflat
        _serialReadEnabled = (_shift & 0x100) != 0;
        int dx = Step((byte)(_shift & 15), ref _horizontalPhase);
        if (dx != 0)
        {
            _direction = dx;
            _x = Math.Clamp(_x + dx, 0, PaperWidth);
        }
        int dy = Step((byte)((_shift >> 4) & 15), ref _verticalPhase);
        _y = Math.Max(0, _y + dy);
        if (_y * 7 / 4 >= PaperHeight - 7) { _y = 10; _newPage = true; }
    }

    private static int Step(byte phase, ref byte previous)
    {
        if (phase == 0 || phase is 1 or 2 or 4 or 8) return 0;
        int before = Array.IndexOf(Phases, previous);
        int after = Array.IndexOf(Phases, phase);
        previous = phase;
        if (before < 0 || after < 0) return 0;
        if ((before + 1) % 4 == after) return 1;
        return (before + 3) % 4 == after ? -1 : 0;
    }

    private void DrawHead()
    {
        // The thermal head heats and cools between parallel-register transfers.
        long elapsedCycles = _cyclesSinceLatch;
        double microseconds = elapsedCycles * (1_000_000.0 / Apple2Machine.ClockHz);
        _cyclesSinceLatch = 0;
        // The printer's safety timer cuts head current after about 10 ms.
        // https://www.folklore.org/What_Hath_Woz_Wrought.html
        Span<double> ink = stackalloc double[7];
        for (int pin = 0; pin < 7; pin++)
        {
            bool heated = (_head & (1 << pin)) != 0;
            int heatingCycles = heated ? (int)Math.Min(elapsedCycles, SafetyCycles - _headOnCycles[pin]) : 0;
            _headOnCycles[pin] += heatingCycles;
            double heating = heatingCycles * (1_000_000.0 / Apple2Machine.ClockHz);
            double peak = Math.Clamp(_temperatures[pin] + heating / 350, 0, 1);
            _temperatures[pin] = Math.Max(0, peak - (microseconds - heating) / 200);
            ink[pin] = heatingCycles > 0 ? peak : _temperatures[pin];
        }
        int x = _x + (_direction < 0 ? 3 : 0);
        if (x >= PaperWidth) return;
        int y = _y * 7 / 4;
        if (y + 6 >= PaperHeight) return;
        bool marked = false;
        for (int pin = 0; pin < 7; pin++) marked |= ink[pin] >= 1.0 / 7;
        if (!marked) return;
        bool newPage = _newPage || _pages.Count == 0;
        if (newPage) { _pages.Add(new byte[PaperWidth * PaperHeight]); _newPage = false; }
        byte[] page = _pages[^1];
        for (int pin = 0; pin < 7; pin++)
        {
            int intensity = (int)(ink[pin] * 7);
            if (intensity == 0) continue;
            int pixel = (y + 6 - pin) * PaperWidth + x;
            page[pixel] = (byte)Math.Min(8, page[pixel] + intensity + 1);
        }
        if (newPage) Printed?.Invoke();
    }

    public byte ReadRom(uint offset) => _rom[offset & 0xFF];

    public byte ReadExpansionRom(uint offset) => (offset & 0x7FF) >= 0x700 && (_control & 0x20) == 0
        ? _buffer[offset & 0xFF] : _rom[offset & 0x7FF];

    public void WriteExpansion(uint offset, byte value)
    {
        if ((offset & 0x7FF) >= 0x700) _buffer[offset & 0xFF] = value;
    }

    public Apple2SilentypeState CaptureState() => new(_buffer.ToArray(), _control, _shift,
        _horizontalPhase, _verticalPhase, _head, _x, _y, _direction, _pages.Select(page => page.ToArray()).ToArray(), _newPage,
        _temperatures.ToArray(), _cyclesSinceLatch, _serialReadEnabled, _headOnCycles.ToArray());

    public static void ValidateState(Apple2SilentypeState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Buffer is not { Length: BufferLength } || state.Pages is null
            || state.Pages.Any(page => page is null || page.Length != PaperWidth * PaperHeight || Array.Exists(page, pixel => pixel > 8))
            || state.X < 0 || state.X > PaperWidth || state.Y < 0 || state.Y * 7L / 4 >= PaperHeight
            || state.Direction is not (-1 or 1) || state.Temperatures is not { Length: 7 }
            || state.Temperatures.Any(value => !double.IsFinite(value) || value is < 0 or > 1)
            || (state.HeadOnCycles is { } on && (on.Length != 7 || on.Any(value => value is < 0 or > SafetyCycles)))
            || state.CyclesSinceLatch is < 0 or > 1_000_000)
            throw new ArgumentException("Invalid Silentype state.", nameof(state));
    }

    public void RestoreState(Apple2SilentypeState state)
    {
        ValidateState(state);
        state.Buffer.CopyTo(_buffer, 0);
        _control = state.Control;
        _shift = state.Shift;
        _horizontalPhase = state.HorizontalPhase;
        _verticalPhase = state.VerticalPhase;
        _head = state.Head;
        _x = state.X;
        _y = state.Y;
        _direction = state.Direction;
        _newPage = state.NewPage;
        state.Temperatures.CopyTo(_temperatures, 0);
        if (state.HeadOnCycles is { } on) on.CopyTo(_headOnCycles, 0);
        else Array.Clear(_headOnCycles);
        _cyclesSinceLatch = state.CyclesSinceLatch;
        _serialReadEnabled = state.SerialReadEnabled;
        _pages.Clear();
        _pages.AddRange(state.Pages.Select(page => page.ToArray()));
    }

    public IReadOnlyList<PrintoutPage> RenderPrintout()
    {
        List<PrintoutPage> result = [];
        foreach (byte[] pixels in _pages)
        {
            PageBitmap page = new(PaperWidth, PaperHeight);
            byte[] colors = new byte[9];
            for (int level = 1; level < colors.Length; level++)
            {
                int shade = Math.Max(0, 255 - (level * 34 + 17));
                colors[level] = page.ColorIndex($"#{shade:X2}{shade:X2}{shade:X2}");
            }
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i] != 0) page.FillRect(i % PaperWidth, i / PaperWidth, 1, 1, 1, colors[pixels[i]]);
            result.Add(new PrintoutPage(PaperWidth, PaperHeight, 60, page.ToPng()));
        }
        return result;
    }

    public void ClearPrintout() { _pages.Clear(); _newPage = true; }
    public void Reset() { _control = 0; _shift = 0; }
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        _cyclesSinceLatch += Math.Min(cycles, 1_000_000 - _cyclesSinceLatch);
    }
}
