using System.IO;
using WpfApp4.Emu.Machines.Svi;

namespace WpfApp4.Modules.Svi.Services;

public sealed partial class SviEmulatorSession
{
    private byte[]? _column80Rom;
    private bool _column80Selected;

    public bool Column80Attached { get { lock (_sync) return _column80Rom is not null; } }
    public bool Column80Selected { get { lock (_sync) return _column80Selected; } }

    public bool SetColumn80Attached(bool attached)
    {
        lock (_sync)
        {
            if (attached == (_column80Rom is not null)) return true;
            if (attached)
            {
                string path = Path.Combine(AppContext.BaseDirectory, "roms", "svi", "svi806.rom");
                return LoadColumn80RomUnsafe(path);
            }
            _column80Rom = null;
            _column80Selected = false;
            _machine.Bus.Set80ColumnRom(null);
            _machine.Bus.Use80ColumnDisplay = false;
            _frameVersion++;
            LastError = null;
            return true;
        }
    }

    public bool LoadColumn80Rom(string path)
    {
        lock (_sync) return LoadColumn80RomUnsafe(path);
    }

    private bool LoadColumn80RomUnsafe(string path)
    {
        try
        {
            byte[] rom = File.ReadAllBytes(path);
            if (rom.Length != 4096) { LastError = "Svi_80RomRequired"; return false; }
            _column80Rom = rom;
            _machine.Bus.Set80ColumnRom(rom);
            _column80Selected = true;
            _machine.Bus.Use80ColumnDisplay = true;
            _frameVersion++;
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LastError = "Svi_80RomRequired";
            return false;
        }
    }

    public bool SetColumn80Selected(bool selected)
    {
        lock (_sync)
        {
            if (selected && _column80Rom is null) return false;
            _column80Selected = selected;
            _machine.Bus.Use80ColumnDisplay = selected;
            _frameVersion++;
            return true;
        }
    }
}
