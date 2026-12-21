using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Svi;
using WpfApp4.Services;

namespace WpfApp4.Modules.Svi.Services;

public sealed record SviDiskState(string Path, byte[] Data, bool Writable, bool Dirty = false);

public sealed partial class SviEmulatorSession
{
    private sealed record MountedDisk(string Path, SviDiskImage Image, MediaFileVersion Version);
    private readonly MountedDisk?[] _disks = new MountedDisk?[2];
    private readonly SerialSocket _serial = new();
    private readonly SerialSocket _modemSerial = new();
    private readonly PrinterHost _printerHost;
    private PrintCapture? _printCapture;
    private string? _tapePath;
    private bool _diskEnabled;
    private bool _serialEnabled, _printerEnabled, _modemEnabled;

    public SerialSocket SerialSocket => _serial;
    public SerialSocket ModemSocket => _modemSerial;
    public bool ModemAttached { get { lock (_sync) return _modemEnabled; } }
    public string? TapePath { get { lock (_sync) return _tapePath; } }
    public bool DiskControllerAttached { get { lock (_sync) return _diskEnabled; } }
    public bool SerialCardAttached { get { lock (_sync) return _serialEnabled; } }
    public bool PrinterCardAttached { get { lock (_sync) return _printerEnabled; } }
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives
    {
        get
        {
            lock (_sync) return [.. _disks.Select((d, i) => new EmulatorDiskDriveStatus(i, d?.Path, d?.Image.IsWritable == true, d?.Image.Dirty == true))];
        }
    }

    public PrinterStatus? PrinterStatus => _printerHost.Status is { } s
        ? new(s.ProfileId, s.Name, null, s.BytesReceived, s.Overflowed) : null;
    public bool SetPrinter(string? id) => _printerHost.SetPrinter(id);
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public void ClearPrintout() => _printerHost.Clear();
    public IReadOnlyList<string> SavePrintout(string path) => PrintoutExporter.SavePng(RenderPrintout(), path);

    private void ConnectPeripheralsUnsafe()
    {
        SviBus bus = _machine.Bus;
        bus.SetDiskEnabled(_diskEnabled);
        bus.SerialEnabled = _serialEnabled;
        bus.SetModemEnabled(_modemEnabled);
        bus.PrinterEnabled = _printerEnabled;
        bus.PrinterByte = value => _printCapture?.Add(value);
        bus.PrinterReady = () => _printCapture is not null;
        bus.Set80ColumnRom(_column80Rom);
        bus.Use80ColumnDisplay = _column80Selected;
        if (_diskEnabled)
            for (int i = 0; i < _disks.Length; i++)
                if (_disks[i] is { } disk) bus.Fdc.Insert(i, disk.Image);
    }

    public bool SetSerialCard(bool attached)
    {
        lock (_sync)
        {
            _serialEnabled = _machine.Bus.SerialEnabled = attached;
            if (!attached) { _serial.Serve(null); _machine.Bus.Uart.Reset(); }
        }
        return true;
    }

    public bool SetModem(bool attached)
    {
        lock (_sync)
        {
            _modemEnabled = attached;
            _machine.Bus.SetModemEnabled(attached);
            if (!attached) _modemSerial.Serve(null);
        }
        return true;
    }

    public bool SetPrinterCard(bool attached)
    {
        lock (_sync) _printerEnabled = _machine.Bus.PrinterEnabled = attached;
        return true;
    }

    private void RecreateMachineUnsafe(byte[]? cartridge)
    {
        SviCassetteState tape = _machine.Bus.Cassette.Capture();
        _machine = CreateMachine(_currentProfile, cartridge);
        _machine.Bus.Cassette.Restore(tape);
        ConnectPeripheralsUnsafe();
    }

    public bool SetDiskController(bool attached)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_diskEnabled == attached) return true;
            if (!attached)
            {
                if (_disks.Any(d => d?.Image.Dirty == true)) { LastError = "Disk has unsaved changes."; return false; }
                for (int i = 0; i < _disks.Length; i++) _machine.Bus.Fdc.Eject(i);
                Array.Clear(_disks);
            }
            _diskEnabled = attached;
            _machine.Bus.SetDiskEnabled(attached);
            LastError = null;
        }
        StateChanged?.Invoke();
        return true;
    }

    public bool LoadTape(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            byte[] data = File.ReadAllBytes(full);
            if (data.Length == 0) return false;
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "tape", full, false);
                _machine.Bus.Cassette.Load(data);
                _tapePath = full;
                LastError = null;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LastError = ex is MediaInUseException ? MediaInUseException.MessageKey : ex.Message;
            return false;
        }
    }

    public bool TapeControl(string action)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (action.Equals("record", StringComparison.OrdinalIgnoreCase))
            {
                _machine.Bus.Cassette.Control("stop");
                _machine.Bus.TapeRecorder.Start();
                return true;
            }
            if (action.Equals("stop", StringComparison.OrdinalIgnoreCase) && _machine.Bus.TapeRecorder.IsRecording)
            {
                _machine.Bus.TapeRecorder.Stop();
                return true;
            }
            bool result = _machine.Bus.Cassette.Control(action);
            if (result && action.Equals("eject", StringComparison.OrdinalIgnoreCase)) _tapePath = null;
            return result;
        }
    }

    public bool SaveTape(string filePath)
    {
        lock (_sync)
        {
            var recorder = _machine.Bus.TapeRecorder;
            return recorder.HasSignal && !recorder.IsRecording && TapeWaveFile.Save(filePath, recorder.ToWave(SviBus.ClockHz));
        }
    }

    public bool InsertDisk(string path, int driveIndex = 0)
    {
        if (driveIndex is < 0 or > 1) return false;
        try
        {
            string full = Path.GetFullPath(path);
            byte[] bytes = File.ReadAllBytes(full);
            bool writable = (File.GetAttributes(full) & FileAttributes.ReadOnly) == 0;
            SviDiskImage image = new(bytes, writable);
            MediaFileVersion version = MediaFileVersion.Of(full);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                if (!_diskEnabled || _disks[driveIndex]?.Image.Dirty == true) return false;
                MediaLocks.Claim(this, $"drive{driveIndex}", full, writable);
                _machine.Bus.Fdc.Insert(driveIndex, image);
                _disks[driveIndex] = new(full, image, version);
                LastError = null;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LastError = ex is MediaInUseException ? MediaInUseException.MessageKey : ex.Message;
            return false;
        }
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (driveIndex is < 0 or > 1 || _disks[driveIndex] is null) return false;
            if (_disks[driveIndex]!.Image.Dirty) { LastError = "Disk has unsaved changes."; return false; }
            _machine.Bus.Fdc.Eject(driveIndex);
            _disks[driveIndex] = null;
            LastError = null;
            return true;
        }
    }

    public bool SaveDisk(int driveIndex = 0)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (driveIndex is < 0 or > 1 || _disks[driveIndex] is not { Image.IsWritable: true } disk) return false;
            try
            {
                string destination = disk.Version.PathToWrite(disk.Path);
                MediaLocks.Claim(this, $"drive{driveIndex}", destination, true);
                File.WriteAllBytes(destination, disk.Image.ToArray());
                disk.Version.Wrote(disk.Path, destination);
                _disks[driveIndex] = disk with { Path = destination };
                disk.Image.MarkSaved();
                LastError = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    private void RestoreDisksUnsafe(SviDiskState?[]? disks)
    {
        Array.Clear(_disks);
        if (disks is null) return;
        for (int i = 0; i < Math.Min(disks.Length, _disks.Length); i++)
        {
            if (disks[i] is not { } disk) continue;
            MediaLocks.Claim(this, $"drive{i}", disk.Path, disk.Writable);
            _disks[i] = new(disk.Path, new SviDiskImage(disk.Data, disk.Writable, disk.Dirty), MediaFileVersion.Unseen());
        }
    }
}
