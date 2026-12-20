using System.IO;
using WpfApp4.Emu.Machines.Einstein;
using WpfApp4.Services;

namespace WpfApp4.Modules.Einstein.Services;

public sealed partial class EinsteinEmulatorSession
{
    public string? TapeState
    {
        get { lock (_sync) return !_machine.HasTape ? null : _machine.IsTapePlaying ? "playing" : "stopped"; }
    }

    public bool LoadTape(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string fullPath = Path.GetFullPath(path);
            byte[] data = File.ReadAllBytes(fullPath);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                if (_currentProfile != EinsteinMachine.ProfileEinstein256) return false;
                MediaLocks.Claim(this, "tape", fullPath, false);
                if (!_machine.LoadTape(data))
                {
                    LastError = "Einstein_InvalidTape";
                    return false;
                }
                _tapePath = fullPath;
                _tapeData = data;
                LastError = null;
                _frameVersion++;
            }
            StateChanged?.Invoke();
            return true;
        }
        catch (MediaInUseException)
        {
            LastError = MediaInUseException.MessageKey;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public bool TapeControl(string action)
    {
        lock (_sync)
        {
            if (string.Equals(action, "eject", StringComparison.OrdinalIgnoreCase))
            {
                if (_tapeData is null) return false;
                _tapeData = null;
                _tapePath = null;
                _ = _machine.TapeControl("eject");
                return true;
            }
            return _machine.TapeControl(action);
        }
    }
}
