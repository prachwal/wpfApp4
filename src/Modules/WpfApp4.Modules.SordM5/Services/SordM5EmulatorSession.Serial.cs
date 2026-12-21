using WpfApp4.Services;
using WpfApp4.Emu.Machines.SordM5;

namespace WpfApp4.Modules.SordM5.Services;

public sealed partial class SordM5EmulatorSession
{
    public SerialSocket SerialSocket { get; } = new();

    public bool Si5Attached
    {
        get { lock (_sync) return _machine.Bus.Si5 is not null; }
    }

    public bool Si5ExternalMemorySelect
    {
        get { lock (_sync) return _machine.Bus.Si5ExternalMemorySelect; }
    }

    public bool SetSi5ExternalMemorySelect(bool external)
    {
        lock (_sync)
        {
            if (_machine.Bus.Si5 is null) return false;
            if (!external && _machine.Bus.Si5HasRom && _machine.Bus.HasCartridge)
            {
                LastError = "SI-5 ROM overlaps the cartridge.";
                return false;
            }
            _machine.Bus.SetSi5Attached(true, _machine.Bus.GetSi5Rom(), external);
            LastError = null;
            return true;
        }
    }

    public bool SetSi5Attached(bool attached)
    {
        lock (_sync)
        {
            byte[]? rom = attached ? TryLoadLocalRom("si5.rom") : null;
            bool external = _machine.Bus.Si5ExternalMemorySelect;
            if (rom is not null && (rom.Length != SordM5Bus.RomSize || (external ? _cartridgeImage?.Length > 0x4000 : _machine.Bus.HasCartridge)))
            {
                LastError = "SI-5 ROM requires 8 KB and an empty cartridge slot.";
                return false;
            }
            _machine.Bus.SetSi5Attached(attached, rom, external);
            if (!attached) SerialSocket.Serve(null);
            return true;
        }
    }

    private void ServeSerial()
    {
        if (_machine.Bus.Si5 is not { } serial) return;
        SerialSocket.Serve(serial, receive =>
        {
            serial.Transmitted += receive;
            return () => serial.Transmitted -= receive;
        }, serial.TryReceive);
    }
}
