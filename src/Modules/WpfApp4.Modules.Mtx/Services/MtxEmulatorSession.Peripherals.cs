using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Mtx;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx.Services;

public sealed partial class MtxEmulatorSession
{
    private readonly string?[] _diskPaths = new string?[4];
    private readonly MtxDiskImage?[] _disks = new MtxDiskImage?[4];
    public string? DiskPath(int drive) { lock (_sync) return drive >= 0 && drive < DiskDriveCount ? _diskPaths[drive] : null; }
    public (bool Writable, bool Dirty) DiskFlags(int drive)
    {
        lock (_sync) return drive >= 0 && drive < DiskDriveCount && _disks[drive] is { } disk ? (disk.IsWritable, disk.Dirty) : (false, false);
    }
    public bool SaveDisk(int drive)
    {
        if (drive < 0 || drive >= DiskDriveCount) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_disks[drive] is not { IsWritable: true } disk) return false;
            try
            {
                if (disk.Dirty) disk.Save();
                _diskPaths[drive] = disk.FilePath;
                MediaLocks.Claim(this, $"drive{drive}", disk.FilePath, true);
                LastError = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { LastError = ex.Message; return false; }
        }
    }
    public bool LoadTape(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            string ext = Path.GetExtension(fullPath).ToLowerInvariant();
            if (ext is not (".mtx" or ".cas" or ".wav")) throw new NotSupportedException("MTX tape must be .mtx, .cas or .wav.");
            byte[] image = File.ReadAllBytes(fullPath);
            MtxTape tape = new(image, ext == ".cas", ext == ".wav");
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "tape", fullPath, false);
                _tape = tape; _tapeImage = image; _tapePath = fullPath; _tapeCas = ext == ".cas";
                _machine.Bus.SetTape(tape); LastError = null;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException)
        { LastError = ex is MediaInUseException ? MediaInUseException.MessageKey : ex.Message; return false; }
    }
    public bool TapeControl(string action)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (action.Equals("record", StringComparison.OrdinalIgnoreCase)) { _machine.Bus.TapeRecorder.Start(); return true; }
            if (action.Equals("stop", StringComparison.OrdinalIgnoreCase) && _machine.Bus.TapeRecorder.IsRecording)
            { _machine.Bus.TapeRecorder.Stop(); return true; }
            if (_tape is null) return false;
            switch (action.ToLowerInvariant())
            {
                case "play": _tape.Playing = true; break;
                case "stop": _tape.Playing = false; break;
                case "rewind": _tape.Rewind(); break;
                case "eject":
                    _tape = null; _tapeImage = null; _tapePath = null; _machine.Bus.SetTape(null); break;
                default: return false;
            }
            return true;
        }
    }
    public bool SaveTape(string filePath)
    {
        lock (_sync)
        {
            var recorder = _machine.Bus.TapeRecorder;
            if (!recorder.HasSignal) { LastError = "No cassette signal recorded."; return false; }
            if (!TapeWaveFile.Save(filePath, recorder.ToWave(MtxBus.ClockHz)))
            {
                LastError = "The recording could not be saved to a new WAV file.";
                return false;
            }
            recorder.Stop(); LastError = null; return true;
        }
    }
    public bool InsertDisk(string path, int drive = 0) => InsertDisk(path, drive, null);
    private bool InsertDisk(string path, int drive, MtxDiskState? state)
    {
        if (drive < 0 || drive >= DiskDriveCount) return false;
        try
        {
            string fullPath = Path.GetFullPath(path);
            MtxDiskImage image = new(fullPath, state);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                if (_disks[drive]?.Dirty == true && !SaveDisk(drive)) return false;
                MediaLocks.Claim(this, $"drive{drive}", fullPath, image.IsWritable);
                _disks[drive] = image; _diskPaths[drive] = fullPath;
                _machine.Bus.InsertDisk(drive, image); LastError = null;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { LastError = ex is MediaInUseException ? MediaInUseException.MessageKey : ex.Message; return false; }
    }
    public bool EjectDisk(int drive = 0)
    {
        if (drive < 0 || drive >= DiskDriveCount) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_disks[drive]?.Dirty == true && !SaveDisk(drive)) return false;
            _disks[drive] = null; _diskPaths[drive] = null; _machine.Bus.EjectDisk(drive); LastError = null;
            return true;
        }
    }
    private void AttachPeripherals(MtxMachine machine)
    {
        machine.Bus.SetTape(_tape);
        for (int i = 0; i < _disks.Length; i++) if (_disks[i] is { } disk) machine.Bus.InsertDisk(i, disk);
        if (_hdxImage is not null) machine.Bus.SetHdxImage(_hdxImage, _hdxWritable);
    }
    private void ServeSerialUnsafe()
    {
        MtxBus bus = _machine.Bus;
        if (!bus.CommunicationsAttached)
        {
            _serial.Serve(null);
            _serialB.Serve(null);
            return;
        }
        _serial.Serve(bus, received =>
        {
            bus.SerialTransmitted += received;
            return () => bus.SerialTransmitted -= received;
        }, bus.ReceiveSerial);
        _serialB.Serve(bus, received =>
        {
            bus.SerialTransmittedB += received;
            return () => bus.SerialTransmittedB -= received;
        }, bus.ReceiveSerialB);
    }
}
