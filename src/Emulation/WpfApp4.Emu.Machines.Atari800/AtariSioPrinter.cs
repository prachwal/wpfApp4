using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>Text printer on SIO device $40, compatible with the Atari OS P: handler.</summary>
public sealed class AtariSioPrinter(PrintCapture capture)
{
    private const int Success = 1;
    private const int InvalidCommand = 144;
    private byte _mode = 0x4E;

    public int Execute(byte command, ushort buffer, int length, byte aux1, byte aux2, IBus bus)
    {
        if (command == 0x53)
        {
            if (length < 4) return InvalidCommand;
            bus.Write(buffer, 0);
            bus.Write((uint)(buffer + 1), _mode);
            bus.Write((uint)(buffer + 2), 6);
            bus.Write((uint)(buffer + 3), 0);
            return Success;
        }

        if (command != 0x57) return InvalidCommand;

        // OS P: passes the requested mode in AUX2; some SIO clients use AUX1.
        byte mode = aux2 is 0x4E or 0x53 ? aux2 : aux1;
        if (mode is 0x4E or 0x53) _mode = mode;
        for (int index = 0; index < length; index++) capture.Add(bus.Read((uint)(buffer + index)));
        return Success;
    }
}
