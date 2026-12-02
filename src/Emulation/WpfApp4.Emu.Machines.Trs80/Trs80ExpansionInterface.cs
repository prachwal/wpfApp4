using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>
/// The disk part of the Model I Expansion Interface, memory mapped at $37E0-$37EF. Up to four drives hang on its
/// cable; a new interface has drive 0. The computer also works without the interface (see
/// <see cref="Trs80Machine.Create"/>).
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
    public const int DriveCount = 4;
    private const int ClockInterruptsPerSecond = 40;
    // 5.25" single density: 125 kbit/s, one byte every 64 microseconds.
    private const int FloppyDataRate = 125_000;
    private const int SectorSearchCycles = 2_000;
    private const int DirectoryTrack = 17;
    private const long MaximumDmkLength = 2 * 1024 * 1024;

    private readonly long _clockPeriod;
    private readonly Wd1793 _fdc;
    private readonly FloppyDrive[] _drives;
    private readonly bool[] _connected = new bool[DriveCount];
    private long _clockCycles;
    private bool _clockInterrupt;

    public Trs80ExpansionInterface(long cpuClockHz = Trs80Machine.ClockHz, Trs80Printer? printer = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuClockHz);
        _clockPeriod = cpuClockHz / ClockInterruptsPerSecond;
        // The first byte of a sector arrives only when the sector has turned under the head. DOS drivers wait and check
        // the status for several hundred cycles before they start reading; without this delay they lose data.
        _fdc = new Wd1793(
            commandCycles: SectorSearchCycles, byteCycles: (int)Math.Ceiling(8.0 * cpuClockHz / FloppyDataRate),
            cpuClockHz: cpuClockHz);
        _drives = [.. Enumerable.Range(0, DriveCount).Select(
            index => new FloppyDrive(_fdc, index, index.ToString(System.Globalization.CultureInfo.InvariantCulture), DiskFormats))];
        _connected[0] = true;
        Printer = printer;
        _fdc.RecordTypeStatus = RecordType;
    }

    /// <summary>JV1 images: plain sector dumps of 35, 40 or 80 tracks with 10 sectors of 256 bytes.</summary>
    public static IReadOnlyList<FloppyFormat> DiskFormats { get; } =
    [
        FloppyFormats.Trs80Ssdd,
        new("trs80-jv1-40", "TRS-80 100 KB (JV1, 40 tracks)", new(40, 1, 10, 256, FirstSector: 0), "*.dsk;*.jv1"),
        new("trs80-jv1-80", "TRS-80 200 KB (JV1, 80 tracks)", new(80, 1, 10, 256, FirstSector: 0), "*.dsk;*.jv1"),
    ];

    public string Name => "TRS-80 Expansion Interface";

    public Trs80Printer? Printer { get; }

    /// <summary>Drive positions 0-3. A disk can only be inserted into a connected one.</summary>
    public IReadOnlyList<FloppyDrive> Drives => _drives;

    public bool IsConnected(int drive) => _connected[CheckDrive(drive)];

    /// <summary>Adds a drive to a position or removes it; a removed drive takes its disk with it.</summary>
    public void SetConnected(int drive, bool connected)
    {
        _connected[CheckDrive(drive)] = connected;
        if (!connected && _drives[drive].HasDisk)
        {
            _drives[drive].Eject();
        }
    }

    public Wd1793 Controller => _fdc;

    /// <summary>The level of the processor's INT line.</summary>
    public bool InterruptRequest => _clockInterrupt || _fdc.InterruptRequest;

    public byte Read(uint offset)
    {
        if (offset == 8)
        {
            return Printer?.ReadStatus() ?? 0xFF;
        }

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
            // The ROM looks with drive 0 selected; another selected drive answers for itself.
            return offset == 0x0C && _fdc.SelectedDrive == 0 && !_drives[0].HasDisk ? (byte)0xFF : _fdc.In((ushort)(offset & 3));
        }

        return 0xFF;
    }

    /// <summary>Register read without side effects, for the debugger.</summary>
    public static byte Peek(uint offset) => 0xFF;

    public void Write(uint offset, byte value)
    {
        if (offset == 8)
        {
            Printer?.Write(value);
        }
        else if (offset < 4)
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

    /// <summary>Inserts a JV1 (.dsk, .jv1) or a read only 35 track .dmk image, write protected.</summary>
    /// <exception cref="InvalidDataException">The image has another geometry.</exception>
    /// <exception cref="InvalidOperationException">No drive is connected at that position.</exception>
    public void Insert(string path, int drive = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!_connected[CheckDrive(drive)])
        {
            throw new InvalidOperationException($"No drive is connected at position {drive}.");
        }

        if (Path.GetExtension(path).Equals(".dmk", StringComparison.OrdinalIgnoreCase))
        {
            if (new FileInfo(path).Length > MaximumDmkLength)
            {
                throw new InvalidDataException("The DMK image is too large.");
            }

            _drives[drive].Attach(DmkDiskImage.Open(path), Path.GetFileName(path), FloppyFormats.Trs80Ssdd);
            return;
        }

        _drives[drive].Insert(path, writable: false);
    }

    private static int CheckDrive(int drive)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, DriveCount);
        return drive;
    }

    // A WD1771 reports the data address mark of the sector it read in status bits 6 and 5 ($FB = 00, $FA = 01,
    // $F8 = 11). TRSDOS and NEWDOS/80 write the directory on track 17 with $FA and reject it without that mark.
    // A JV1 file has no room for marks, so the position decides; a DMK image carries them.
    private static byte RecordType(IDiskImage image, int track, int side, int sector)
    {
        byte mark = image is DmkDiskImage dmk ? dmk.DataMark(track, sector) : track == DirectoryTrack ? (byte)0xFA : (byte)0xFB;
        return mark switch
        {
            0xFA => 0x20,
            0xF8 => 0x60,
            _ => 0x00,
        };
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
