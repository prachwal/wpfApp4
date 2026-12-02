using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>Rewizja firmware 810 emulowana przez logiczny napęd D1:.</summary>
public enum Atari810FirmwareRevision { B, C, E }

/// <summary>Jednostronna stacja Atari 810 podłączona do SIO jako D1:.</summary>
public sealed class AtariSioDiskDrive : IFloppyDrive, IDevice
{
    private const uint DcbAddress = 0x0300;
    private const int Success = 1;
    private const int DeviceTimeout = 138;
    private const int WriteProtected = 139;
    private const int InvalidCommand = 144;
    private static readonly IReadOnlyList<FloppyFormat> SupportedFormats =
        [new FloppyFormat("atari-810", "Atari 810 ATR · 90 KB", new DiskGeometry(40, 1, 18, 128), "*.atr", 92_176)];
    private readonly long _motorTimeoutCycles;
    private readonly int _rotationCycles;
    private readonly Atari810DriveCpu _driveCpu = new();
    private AtariAtrDiskImage? _image;
    private string? _imageName;
    private bool _writable;
    private byte _driveStatus;
    private byte _invertedFdcStatus = 0x7F;
    private long _motorCyclesRemaining;
    private long _userRoutineCycles;
    private long _activityUntil;
    private DriveActivity _activity;

    public string Name => "Atari 810 disk drive";
    public string Label => "D1:";
    public string? DriveStandard => "5,25″ · SS/SD · 90 KB";
    public IReadOnlyList<FloppyFormat> Formats => SupportedFormats;
    public bool HasDisk => _image is not null;
    public string? ImageName => _imageName;
    public FloppyFormat? Format => _image?.Format;
    public bool IsWritable => _image?.IsWritable ?? false;
    public DriveActivity Activity => Stopwatch.GetTimestamp() < Interlocked.Read(ref _activityUntil) ? _activity : DriveActivity.Idle;
    public Atari810FirmwareRevision FirmwareRevision { get; }

    public AtariSioDiskDrive(int clockHz, Atari810FirmwareRevision firmwareRevision = Atari810FirmwareRevision.C)
    {
        _motorTimeoutCycles = checked(clockHz * 20L);
        _rotationCycles = checked((int)(clockHz * 5L / 24));
        FirmwareRevision = firmwareRevision;
    }

    public void Insert(string path, bool writable)
    {
        var image = AtariAtrDiskImage.Open(path, writable);
        if (image.SectorSize != 128)
            throw new InvalidDataException("Stacja Atari 810 obsługuje wyłącznie sektory 128 B.");
        _image = image;
        _imageName = Path.GetFileName(path);
        _writable = writable;
        _driveStatus = 0;
        _invertedFdcStatus = 0xFF;
        _driveCpu.Insert(image);
    }

    public string? ImagePath => (_image as AtariAtrDiskImage)?.FilePath;

    public void Eject()
    {
        _image = null;
        _imageName = null;
        _writable = false;
        _driveStatus = 0;
        _invertedFdcStatus = 0x7F;
        _driveCpu.Eject();
    }

    private FujiNetSio? _fujiNet;

    /// <summary>The bus whose serial lines go to FujiNet; null for a drive on its own.</summary>
    internal Atari800Bus? SerialBus { get; set; }

    internal FujiNetSio? FujiNet
    {
        get => _fujiNet;
        set
        {
            _fujiNet = value;
            SerialBus?.AttachSio(value, () => HasDisk);
        }
    }
    internal CancellationToken SioCancellationToken { get; set; }
    internal AtariSioPrinter? Printer { get; set; }

    public void Reset() => FujiNet?.Reset();
    public void Advance(long cycles)
    {
        _motorCyclesRemaining = Math.Max(0, _motorCyclesRemaining - cycles);
        _driveCpu.Advance(cycles);
    }

    public TrapResult HandleSio(IDebuggableCpu cpu, IBus bus)
    {
        _userRoutineCycles = 0;
        var device = bus.Read(DcbAddress);
        var unit = bus.Read(DcbAddress + 1);
        var command = bus.Read(DcbAddress + 2);
        var direction = bus.Read(DcbAddress + 3);
        var buffer = (ushort)(bus.Read(DcbAddress + 4) | bus.Read(DcbAddress + 5) << 8);
        var length = bus.Read(DcbAddress + 8) | bus.Read(DcbAddress + 9) << 8;
        var sector = bus.Read(DcbAddress + 10) | bus.Read(DcbAddress + 11) << 8;
        var aux1 = bus.Read(DcbAddress + 10);
        var aux2 = bus.Read(DcbAddress + 11);
        var status = device == 0x40 && unit == 1 && Printer is not null
            ? Printer.Execute(command, buffer, length, aux1, aux2, bus)
            : device == 0x31 && unit == 1 && (HasDisk || FujiNet is null)
            ? ExecuteCommand(command, buffer, length, sector, bus)
            : FujiNet is not null
                ? FujiNet.Execute(unchecked((byte)(device + Math.Max(1, (int)unit) - 1)), command,
                    (byte)sector, (byte)(sector >> 8), direction, buffer, length,
                    bus.Read(DcbAddress + 6), bus, SioCancellationToken)
                : DeviceTimeout;
        bus.Write(DcbAddress + 3, (byte)status);
        cpu.SetRegister("Y", status);
        cpu.SetRegister("A", status);
        var flags = (byte)cpu.GetRegister("P");
        flags = (byte)(flags & 0x7C);
        if (status == 0) flags |= 0x02;
        if (status != Success) flags |= 0x01;
        flags |= (byte)(status & 0x80);
        cpu.SetRegister("P", flags);
        ReturnFromCall(cpu, bus);
        var cycles = 24 + Math.Min(length, 256) + _userRoutineCycles;
        if (status == Success && device == 0x31 && unit == 1 && (command is 0x57 or 0x4F))
            cycles = checked(cycles + _rotationCycles);
        return new TrapResult(checked((int)cycles));
    }

    private int ExecuteCommand(byte command, ushort buffer, int length, int sector, IBus bus)
    {
        // Pusty napęd zachowuje się jak wyłączony (jak w Altirra/atari800). Inaczej OS widzi stację na SIO
        // i w nieskończoność ponawia boot ("BOOT ERROR") zamiast przejść do BASIC lub Memo Pad.
        if (command == 0x53) return _image is null ? DeviceTimeout : Status(buffer, length, bus);
        if (FirmwareRevision == Atari810FirmwareRevision.E && command == 0x20)
            return DownloadAndExecute(buffer, length, bus);
        if (FirmwareRevision == Atari810FirmwareRevision.E && command == 0x54)
            return ReadDriveMemory(buffer, length, sector, bus);
        if (FirmwareRevision == Atari810FirmwareRevision.E && command == 0xFF)
            return ExecuteDownloadedCode();
        if (_image is null) return DeviceTimeout;
        if (command == 0x21) return FormatDisk(buffer, length, bus);
        var supportsWriteAlias = command == 0x4F && FirmwareRevision != Atari810FirmwareRevision.E;
        if ((command is not (0x52 or 0x50 or 0x57) && !supportsWriteAlias) ||
            sector is < 1 or > 720 || sector > _image.SectorCount)
            return InvalidCommand;

        StartMotor();
        if (command is 0x50 or 0x57 or 0x4F) _driveStatus &= 0xF3;

        try
        {
            if (command == 0x52)
            {
                var data = _image.ReadSector(sector).Span;
                if (length != data.Length) return 137;
                for (var index = 0; index < data.Length; index++) bus.Write((uint)(buffer + index), data[index]);
                _invertedFdcStatus |= 0x40;
                SetActivity(DriveActivity.Read);
            }
            else
            {
                if (!_writable)
                {
                    _invertedFdcStatus &= 0xBF;
                    _driveStatus |= 0x0C;
                    return WriteProtected;
                }
                if (length != 128) return PutError(137);
                var data = new byte[length];
                for (var index = 0; index < data.Length; index++) data[index] = bus.Read((uint)(buffer + index));
                _image.WriteSector(sector, data);
                if ((command is 0x57 or 0x4F) && !_image.ReadSector(sector).Span.SequenceEqual(data)) return PutError(144);
                _invertedFdcStatus |= 0x40;
                SetActivity(DriveActivity.Write);
            }
            return Success;
        }
        catch (ArgumentOutOfRangeException) { return command is 0x50 or 0x57 or 0x4F ? PutError(144) : 144; }
        catch (InvalidOperationException)
        {
            if (command is 0x50 or 0x57)
            {
                _invertedFdcStatus &= 0xBF;
                _driveStatus |= 0x0C;
                return WriteProtected;
            }
            return WriteProtected;
        }
        catch (IOException) { return command is 0x50 or 0x57 or 0x4F ? PutError(138) : 138; }
    }

    private int DownloadAndExecute(ushort buffer, int length, IBus bus)
    {
        if (length != 128) return 137;
        for (var index = 0; index < 128; index++)
            _driveCpu.Write((ushort)(0x0080 + index), bus.Read((uint)(buffer + index)));
        if (!_driveCpu.Execute(0x0080, 1_000_000, out _userRoutineCycles)) return DeviceTimeout;
        return Success;
    }

    private int ReadDriveMemory(ushort buffer, int length, int address, IBus bus)
    {
        if (length != 128) return 137;
        for (var index = 0; index < 128; index++)
            bus.Write((uint)(buffer + index), _driveCpu.Read((ushort)(address + index)));
        return Success;
    }

    private int ExecuteDownloadedCode()
    {
        if (!_driveCpu.Execute(0x0180, 1_000_000, out _userRoutineCycles)) return DeviceTimeout;
        return Success;
    }

    private int FormatDisk(ushort buffer, int length, IBus bus)
    {
        if (length != 128) return 137;
        StartMotor();
        if (!_writable)
        {
            _invertedFdcStatus &= 0xBF;
            _driveStatus |= 0x08;
            return WriteProtected;
        }
        try
        {
            _image!.FormatDisk();
            for (var index = 0; index < 128; index++) bus.Write((uint)(buffer + index), 0xFF);
            SetActivity(DriveActivity.Write);
            return Success;
        }
        catch (InvalidOperationException) { return InvalidCommand; }
        catch (IOException) { return 138; }
    }

    private int Status(ushort buffer, int length, IBus bus)
    {
        if (length != 4) return 137;
        bus.Write(buffer, (byte)((_motorCyclesRemaining > 0 ? 0x10 : 0) | _driveStatus));
        bus.Write((uint)(buffer + 1), FirmwareRevision == Atari810FirmwareRevision.E ? (byte)~_invertedFdcStatus : _invertedFdcStatus);
        bus.Write((uint)(buffer + 2), 0xE0);
        bus.Write((uint)(buffer + 3), 0x00);
        return Success;
    }

    private int PutError(int error)
    {
        _driveStatus |= 0x04;
        return error;
    }

    private void StartMotor() => _motorCyclesRemaining = _motorTimeoutCycles;

    private void SetActivity(DriveActivity activity)
    {
        _activity = activity;
        Interlocked.Exchange(ref _activityUntil, Stopwatch.GetTimestamp() + Stopwatch.Frequency / 4);
    }

    private static void ReturnFromCall(IDebuggableCpu cpu, IBus bus)
    {
        var sp = (int)cpu.GetRegister("SP");
        var low = bus.Read((uint)(0x100 + ((sp + 1) & 0xFF)));
        var high = bus.Read((uint)(0x100 + ((sp + 2) & 0xFF)));
        cpu.SetRegister("SP", (sp + 2) & 0xFF);
        cpu.SetRegister("PC", ((high << 8) | low) + 1);
    }
}
