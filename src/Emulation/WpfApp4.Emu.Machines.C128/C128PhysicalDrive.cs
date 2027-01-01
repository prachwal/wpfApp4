using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.C128;

public sealed record C128PhysicalDriveState(string RomHash, string? Path, string? FileHash, bool Writable,
    Cbm1571DriveState Drive);

/// <summary>Connects a ROM-backed 1571 and manages its mounted GCR image.</summary>
public sealed class C128PhysicalDrive : IDisposable
{
    private readonly Cbm1571DriveMachine _drive;
    private readonly Cbm1541IecBinding _iecBinding;
    private readonly Cbm1571BurstBinding _burst;
    private readonly C128Bus _hostBus;
    private readonly string _romHash;
    private D64Image? _d64;
    private D71Image? _d71;
    private MediaFileVersion? _version;

    internal C128PhysicalDrive(byte[] rom, Cia6526 cia, CbmIecBus iec, C128Bus hostBus, int deviceNumber = 8)
    {
        _romHash = Hash(rom);
        DeviceNumber = deviceNumber;
        _drive = new(rom, C128Machine.ClockHz);
        _iecBinding = new(_drive.Via1, iec, deviceNumber);
        _hostBus = hostBus;
        _burst = new(cia, _drive, () => hostBus.FastSerialOutput);
        _hostBus.FastSerialDirectionChanged += _burst.Synchronize;
    }

    public int DeviceNumber { get; }
    public string? Path { get; private set; }
    public bool Writable { get; private set; }
    public bool HasDisk => Path is not null;
    internal void Advance() => _drive.Advance(1);
    internal void Reset() { _drive.Reset(); _burst.Synchronize(); }

    public void Insert(string path, bool writable)
    {
        byte[] bytes = File.ReadAllBytes(path);
        bool isD71 = string.Equals(System.IO.Path.GetExtension(path), ".d71", StringComparison.OrdinalIgnoreCase);
        bool isPrg = string.Equals(System.IO.Path.GetExtension(path), ".prg", StringComparison.OrdinalIgnoreCase);
        D71Image? d71 = isD71 ? new(bytes) : null;
        D64Image? d64 = isD71 ? null : isPrg ? D64Image.FromPrg(System.IO.Path.GetFileName(path), bytes) : new(bytes);
        var version = MediaFileVersion.Of(path);
        Eject();
        if (d71 is not null) _drive.LoadD71(d71, !writable); else _drive.LoadD64(d64!, !writable);
        (_d64, _d71, _version, Path, Writable) = (d64, d71, version, path, writable && !isPrg);
    }

    public void Eject()
    {
        if (Path is { } path && Writable)
        {
            if (_d64 is not null) _drive.FlushD64(_d64);
            if (_d71 is not null) _drive.FlushD71(_d71);
            if (_d64?.IsDirty == true || _d71?.IsDirty == true)
            {
                string target = _version!.PathToWrite(path);
                File.WriteAllBytes(target, _d64?.ToBytes() ?? _d71!.ToBytes());
                _version.Wrote(path, target);
            }
        }
        _drive.EjectDisk();
        (_d64, _d71, _version, Path, Writable) = (null, null, null, null, false);
    }

    internal C128PhysicalDriveState Capture() => new(_romHash, Path, Path is null ? null : Hash(File.ReadAllBytes(Path)),
        Writable, _drive.CaptureState());

    internal void Validate(C128PhysicalDriveState state)
    {
        if (state.RomHash != _romHash || state.Path != Path || state.Writable != Writable
            || state.FileHash != (Path is null ? null : Hash(File.ReadAllBytes(Path))))
            throw new ArgumentException("1571 ROM or mounted media differs from the saved state.", nameof(state));
    }

    internal void Restore(C128PhysicalDriveState state)
    {
        Validate(state);
        _drive.RestoreState(state.Drive);
        _burst.Synchronize();
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public void Dispose() { Eject(); _hostBus.FastSerialDirectionChanged -= _burst.Synchronize; _burst.Dispose(); _iecBinding.Dispose(); }
}
