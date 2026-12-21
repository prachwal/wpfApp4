using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Einstein;

public sealed record EinsteinPrinterState(byte Data, bool StrobeHigh, int Phase, long Remaining, byte Pending);

public sealed partial class EinsteinBus
{
    private byte _printerData;
    private bool _printerStrobeHigh;
    private int _printerPhase;
    private long _printerRemaining;
    private byte _printerPending;

    // Einstein 256 replaces the PIO with direct nibble ports. Signal mapping and
    // Centronics timing follow MAME's einstein.cpp and centronics/printer.cpp.
    private void ResetPrinter256()
    {
        _printerData = 0;
        _printerStrobeHigh = true;
        _printerPhase = 0;
        _printerRemaining = 0;
        _printerPending = 0;
    }

    private void WritePrinter256(byte port, byte value)
    {
        if (port == 0x32)
        {
            _printerData = (byte)((_printerData & 0x0f) | ((value & 0x0f) << 4));
        }
        else if (port == 0x30)
        {
            _printerData = (byte)((_printerData & 0xf0) | (value & 0x0f));
            bool high = (value & 0x10) != 0;
            if (_printerStrobeHigh && !high && _printerPhase == 0 && PrinterReady?.Invoke() == true)
            {
                _printerPending = _printerData;
                _printerPhase = 1;
                _printerRemaining = 40; // 10 microseconds at 4 MHz
            }
            _printerStrobeHigh = high;
        }
        // Port 31 controls port A interrupts, which are unused for printing.
    }

    private byte ReadPrinter256(byte port)
    {
        bool ready = PrinterReady?.Invoke() == true;
        bool busy = !ready || _printerPhase is 1 or 2;
        bool ackHigh = _printerPhase is not (2 or 3);
        if (port == 0x20)
        {
            int buttons = 3;
            if ((_joysticks[0] & JoystickButtons.Fire) != 0) buttons &= ~1;
            if ((_joysticks[1] & JoystickButtons.Fire) != 0) buttons &= ~2;
            return (byte)(buttons | (busy ? 4 : 0) | (ready ? 0x10 : 0) | 0xe0);
        }
        int joystick = (int)_joysticks[port == 0x30 ? 0 : 1] & 0x1f;
        int input = (~joystick) & 0x1f;
        return (byte)(input | (port == 0x30
            ? (ready ? 0x40 : 0)
            : (busy ? 0x20 : 0) | (ackHigh ? 0x40 : 0)));
    }

    private void AdvancePrinter256(long cycles)
    {
        while (_printerRemaining > 0 && cycles >= _printerRemaining)
        {
            cycles -= _printerRemaining;
            switch (_printerPhase)
            {
                case 1:
                    _printerPhase = 2;
                    _printerRemaining = 28;
                    PrinterByte?.Invoke(_printerPending);
                    break;
                case 2:
                    _printerPhase = 3;
                    _printerRemaining = 20;
                    break;
                default:
                    _printerPhase = 0;
                    _printerRemaining = 0;
                    break;
            }
        }
        if (_printerRemaining > 0) _printerRemaining -= cycles;
    }

    private EinsteinPrinterState CapturePrinter256() =>
        new(_printerData, _printerStrobeHigh, _printerPhase, _printerRemaining, _printerPending);

    private void RestorePrinter256(EinsteinPrinterState state)
    {
        _printerData = state.Data;
        _printerStrobeHigh = state.StrobeHigh;
        _printerPhase = state.Phase;
        _printerRemaining = state.Remaining;
        _printerPending = state.Pending;
    }
}
