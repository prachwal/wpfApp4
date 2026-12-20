using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Mtx;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx.Services;

public sealed partial class MtxEmulatorSession
{
    private readonly string?[] _diskPaths = new string?[2];
    private readonly IDiskImage?[] _disks = new IDiskImage?[2];
    public string? DiskPath(int drive) { lock (_sync) return drive is >= 0 and < 2 ? _diskPaths[drive] : null; }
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
    public bool InsertDisk(string path, int drive = 0)
    {
        if (drive is < 0 or > 1) return false;
        try
        {
            string fullPath = Path.GetFullPath(path);
            long size = new FileInfo(fullPath).Length;
            DiskGeometry geometry = size switch
            {
                163840 => new(40, 1, 16, 256),
                327680 => new(40, 2, 16, 256),
                655360 => new(80, 2, 16, 256),
                _ => throw new InvalidDataException("Unsupported SDX disk size.")
            };
            RawDiskImage image = RawDiskImage.Open(fullPath, geometry);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, $"drive{drive}", fullPath, false);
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
        if (drive is < 0 or > 1) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _disks[drive] = null; _diskPaths[drive] = null; _machine.Bus.EjectDisk(drive); LastError = null;
            return true;
        }
    }
    private void AttachPeripherals(MtxMachine machine)
    {
        machine.Bus.SetTape(_tape);
        for (int i = 0; i < _disks.Length; i++) if (_disks[i] is { } disk) machine.Bus.InsertDisk(i, disk);
    }
    private void ServeSerialUnsafe()
    {
        MtxBus bus = _machine.Bus;
        _serial.Serve(bus, received =>
        {
            bus.SerialTransmitted += received;
            return () => bus.SerialTransmitted -= received;
        }, bus.ReceiveSerial);
    }
}
