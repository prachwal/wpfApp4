using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>
/// The disk part of the Model I Expansion Interface, memory mapped at $37E0-$37EF, with one drive.
/// <list type="bullet">
/// <item>Write $37E0-$37E3: drive select latch, bit n selects drive n and turns its motor on (see
/// https://www.trs-80.com/main-internal-ports-and-i-o.htm; the bit decoding follows MAME trs80_m.cpp).</item>
/// <item>Read $37E0-$37E3: interrupt latch, bit 7 the 40 Hz clock (cleared by the read), bit 6 the disk
/// controller.</item>
/// <item>$37EC-$37EF: WD1771/1793 status/command, track, sector and data.</item>
/// </list>
/// </summary>
public sealed class Trs80ExpansionInterface : IMemoryMapped
{
    public const int BaseAddress = 0x37E0;
    public const int Length = 16;
    private const int ClockInterruptsPerSecond = 40;
    private const int FloppyDataRate = 250_000;
    private const long MaximumDmkLength = 2 * 1024 * 1024;

    private readonly long _clockPeriod;
    private readonly Wd1793 _fdc;
    private long _clockCycles;
    private bool _clockInterrupt;

    public Trs80ExpansionInterface(long cpuClockHz = Trs80Machine.ClockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuClockHz);
        _clockPeriod = cpuClockHz / ClockInterruptsPerSecond;
        _fdc = new Wd1793(byteCycles: (int)Math.Ceiling(8.0 * cpuClockHz / FloppyDataRate), cpuClockHz: cpuClockHz);
        Drive = new FloppyDrive(_fdc, 0, "A", [FloppyFormats.Trs80Ssdd]);
    }

    public string Name => "TRS-80 Expansion Interface";

    public FloppyDrive Drive { get; }

    public Wd1793 Controller => _fdc;

    /// <summary>The level of the processor's INT line.</summary>
    public bool InterruptRequest => _clockInterrupt || _fdc.InterruptRequest;

    public byte Read(uint offset)
    {
        if (offset < 4)
        {
            byte latch = (byte)((_clockInterrupt ? 0x80 : 0) | (_fdc.InterruptRequest ? 0x40 : 0));
            _clockInterrupt = false;
            return latch;
        }

        if (offset is >= 0x0C and <= 0x0F)
        {
            // Level II boots from disk unless $37EC reads $00 or $FF. With no diskette it would wait for data forever,
            // so an empty drive reads like an absent controller and the ROM continues to BASIC.
            return offset == 0x0C && !Drive.HasDisk ? (byte)0xFF : _fdc.In((ushort)(offset & 3));
        }

        return 0xFF;
    }

    /// <summary>Register read without side effects, for the debugger.</summary>
    public static byte Peek(uint offset) => 0xFF;

    public void Write(uint offset, byte value)
    {
        if (offset < 4)
        {
            if ((value & 0x0F) != 0)
            {
                // With several bits set the highest selected drive wins.
                _fdc.SelectedDrive = System.Numerics.BitOperations.Log2((uint)(value & 0x0F));
            }

            _fdc.MotorOn = (value & 0x0F) != 0;
        }
        else if (offset is >= 0x0C and <= 0x0F)
        {
            _fdc.Out((ushort)(offset & 3), value);
        }
    }

    /// <summary>Inserts a .dsk (JV1, 35 tracks of 10 x 256 bytes) or a read only .dmk image, write protected.</summary>
    /// <exception cref="InvalidDataException">The image has another geometry.</exception>
    public void Insert(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Path.GetExtension(path).Equals(".dmk", StringComparison.OrdinalIgnoreCase))
        {
            if (new FileInfo(path).Length > MaximumDmkLength)
            {
                throw new InvalidDataException("The DMK image is too large.");
            }

            Drive.Attach(DmkDiskImage.Open(path), Path.GetFileName(path), FloppyFormats.Trs80Ssdd);
            return;
        }

        Drive.Insert(path, writable: false);
    }

    public void Reset()
    {
        _clockCycles = 0;
        _clockInterrupt = false;
        _fdc.Reset();
    }

    public void Advance(long cycles)
    {
        _fdc.Advance(cycles);
        _clockCycles += cycles;
        if (_clockCycles >= _clockPeriod)
        {
            _clockCycles %= _clockPeriod;
            _clockInterrupt = true;
        }
    }
}
