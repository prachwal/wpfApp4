using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.C128;

/// <summary>Drive implementation attached to one Commodore 128 IEC slot (#8–#11).</summary>
public enum C128DriveType
{
    None = 0,
    Hle1541 = 1,
    Physical1571 = 2,
    Physical1541 = 3
}

/// <summary>One configurable Commodore 128 IEC drive slot (#8–#11).</summary>
public sealed class C128DriveSlot : IDisposable
{
    private readonly Cia6526 _cia1;
    private readonly CbmIecBus _iec;
    private readonly C128Bus _hostBus;
    private readonly C64DiskDrive? _sharedHleDrive;
    private Cbm1541IecBinding? _physical1541Binding;
    private D64Image? _physical1541D64;
    private MediaFileVersion? _physical1541Version;
    private string? _physical1541Path;
    private bool _physical1541Writable;
    private bool _disposed;

    internal C128DriveSlot(int deviceNumber, Cia6526 cia1, CbmIecBus iec, C128Bus hostBus, C64DiskDrive? sharedHleDrive = null)
    {
        if (deviceNumber is < 8 or > 11) throw new ArgumentOutOfRangeException(nameof(deviceNumber));
        DeviceNumber = deviceNumber;
        _cia1 = cia1;
        _iec = iec;
        _hostBus = hostBus;
        _sharedHleDrive = sharedHleDrive;
    }

    public int DeviceNumber { get; }
    public C128DriveType DriveType { get; private set; }
    public C64DiskDrive? HleDrive { get; private set; }
    public C128PhysicalDrive? Physical1571 { get; private set; }
    public Cbm1541DriveMachine? Physical1541 { get; private set; }
    internal bool HasPhysicalDrive => Physical1571 is not null || Physical1541 is not null;

    public bool HasDisk => DriveType switch
    {
        C128DriveType.Hle1541 => HleDrive?.HasDisk ?? false,
        C128DriveType.Physical1571 => Physical1571?.HasDisk ?? false,
        C128DriveType.Physical1541 => _physical1541Path is not null,
        _ => false
    };

    public string? Path => DriveType switch
    {
        C128DriveType.Hle1541 => HleDrive?.ImagePath,
        C128DriveType.Physical1571 => Physical1571?.Path,
        C128DriveType.Physical1541 => _physical1541Path,
        _ => null
    };

    public bool Writable => DriveType switch
    {
        C128DriveType.Hle1541 => HleDrive?.IsWritable ?? false,
        C128DriveType.Physical1571 => Physical1571?.Writable ?? false,
        C128DriveType.Physical1541 => _physical1541Writable,
        _ => false
    };

    internal void Configure(C128DriveType type, byte[]? rom = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(nameof(type));
        if (type == C128DriveType.Physical1571 && rom is not { Length: Cbm1571DriveMachine.RomSize })
            throw new ArgumentException($"A 1571 ROM must contain {Cbm1571DriveMachine.RomSize} bytes.", nameof(rom));
        if (type == C128DriveType.Physical1541 && rom is not { Length: Cbm1541DriveMachine.RomSize })
            throw new ArgumentException($"A 1541 ROM must contain {Cbm1541DriveMachine.RomSize} bytes.", nameof(rom));

        ClearDrive();
        DriveType = type;

        switch (type)
        {
            case C128DriveType.Hle1541:
                C64DiskDrive hle = _sharedHleDrive ?? new C64DiskDrive(primaryAddress: DeviceNumber);
                HleDrive = hle;
                _iec.Attach(hle);
                break;
            case C128DriveType.Physical1571:
                Physical1571 = new C128PhysicalDrive(rom!, _cia1, _iec, _hostBus, DeviceNumber);
                break;
            case C128DriveType.Physical1541:
                Physical1541 = new Cbm1541DriveMachine(rom!, C128Machine.ClockHz);
                _physical1541Binding = new Cbm1541IecBinding(Physical1541, _iec, DeviceNumber);
                break;
        }
    }

    public void Insert(string path, bool writable)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        switch (DriveType)
        {
            case C128DriveType.Hle1541:
                HleDrive!.Insert(path, writable);
                break;
            case C128DriveType.Physical1571:
                Physical1571!.Insert(path, writable);
                break;
            case C128DriveType.Physical1541:
                InsertPhysical1541(path, writable);
                break;
            default:
                throw new InvalidOperationException($"Drive #{DeviceNumber} is not attached.");
        }
    }

    public void Eject()
    {
        switch (DriveType)
        {
            case C128DriveType.Hle1541:
                HleDrive?.Eject();
                break;
            case C128DriveType.Physical1571:
                Physical1571?.Eject();
                break;
            case C128DriveType.Physical1541:
                EjectPhysical1541();
                break;
        }
    }

    public void Reset()
    {
        HleDrive?.Reset();
        Physical1571?.Reset();
        Physical1541?.Reset();
    }

    internal void AdvancePhysical()
    {
        Physical1571?.Advance();
        Physical1541?.Advance(1);
    }

    private void InsertPhysical1541(string path, bool writable)
    {
        byte[] bytes = File.ReadAllBytes(path);
        string ext = System.IO.Path.GetExtension(path);
        bool isG64 = string.Equals(ext, ".g64", StringComparison.OrdinalIgnoreCase);
        bool isPrg = string.Equals(ext, ".prg", StringComparison.OrdinalIgnoreCase);
        Commodore1541G64Parser.DiskImage? g64 = isG64 ? Commodore1541G64Parser.Parse(bytes) : null;
        D64Image? d64 = isG64 ? null : isPrg ? D64Image.FromPrg(System.IO.Path.GetFileName(path), bytes) : new(bytes);
        MediaFileVersion version = MediaFileVersion.Of(path);
        EjectPhysical1541();
        bool effectiveWritable = writable && !isG64 && !isPrg;
        if (g64 is not null) Physical1541!.LoadG64(g64, !effectiveWritable);
        else Physical1541!.LoadD64(d64!, !effectiveWritable);
        (_physical1541D64, _physical1541Version, _physical1541Path, _physical1541Writable) =
            (d64, version, path, effectiveWritable);
    }

    private void EjectPhysical1541()
    {
        if (Physical1541 is null) return;
        if (_physical1541Path is { } path && _physical1541Writable && _physical1541D64 is not null)
        {
            Physical1541.FlushD64(_physical1541D64);
            if (_physical1541D64.IsDirty)
            {
                string target = _physical1541Version!.PathToWrite(path);
                File.WriteAllBytes(target, _physical1541D64.ToBytes());
                _physical1541Version.Wrote(path, target);
            }
        }
        Physical1541.EjectDisk();
        (_physical1541D64, _physical1541Version, _physical1541Path, _physical1541Writable) = (null, null, null, false);
    }

    private void ClearDrive()
    {
        if (HleDrive is not null)
        {
            HleDrive.Eject();
            _iec.Detach(DeviceNumber);
            HleDrive = null;
        }
        if (Physical1571 is not null)
        {
            Physical1571.Dispose();
            Physical1571 = null;
        }
        if (Physical1541 is not null)
        {
            EjectPhysical1541();
            _physical1541Binding?.Dispose();
            _physical1541Binding = null;
            Physical1541 = null;
        }
        DriveType = C128DriveType.None;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearDrive();
    }
}
