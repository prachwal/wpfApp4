using WpfApp4.Emu.Devices.Serial;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Connects a 1541 serial VIA to the shared open-collector IEC lines.</summary>
public sealed class Cbm1541IecBinding : IDisposable
{
    private readonly Via6522 _via;
    private readonly CbmIecBus _bus;
    private readonly CbmIecLineEndpoint _endpoint;
    private readonly int _deviceNumber;
    private bool _disposed;

    public Cbm1541IecBinding(Cbm1541DriveMachine drive, CbmIecBus bus, int deviceNumber = 8)
        : this(drive.Via1, bus, deviceNumber) { }

    public Cbm1541IecBinding(Via6522 via, CbmIecBus bus, int deviceNumber = 8)
    {
        ArgumentNullException.ThrowIfNull(via);
        ArgumentNullException.ThrowIfNull(bus);
        if (deviceNumber is < 8 or > 11) throw new ArgumentOutOfRangeException(nameof(deviceNumber));

        _via = via;
        _bus = bus;
        _deviceNumber = deviceNumber;
        _bus.EnableLineLevelMode();
        _endpoint = _bus.ConnectLineEndpoint();
        _via.PortBOutputChanged += OnDrivePortBOutput;
        _bus.LinesChanged += OnBusLinesChanged;
        UpdateDriveOutputs(_via.PortBOutput);
        UpdateDriveInputs();
    }

    private void OnDrivePortBOutput(byte output) => UpdateDriveOutputs(output);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _via.PortBOutputChanged -= OnDrivePortBOutput;
        _bus.LinesChanged -= OnBusLinesChanged;
        _bus.DisconnectLineEndpoint(_endpoint);
    }

    private void OnBusLinesChanged()
    {
        UpdateDriveInputs();
        UpdateDriveOutputs(_via.PortBOutput);
    }

    private void UpdateDriveOutputs(byte output)
    {
        var ddr = _via.Peek(2);
        bool PullsLow(int pin) => (ddr & pin) != 0 && (output & pin) != 0;

        var clockReleased = !PullsLow(0x08); // PB3 CLK OUT
        var dataLow = PullsLow(0x02); // PB1 DATA OUT
        if (!_bus.AtNHigh && !PullsLow(0x10)) dataLow = true; // PB4 disables the board's automatic ATN acknowledge
        _endpoint.SetLines(clockReleased, !dataLow);
    }

    private void UpdateDriveInputs()
    {
        byte input = (byte)((_deviceNumber - 8) << 5); // PB5/PB6 device address
        if (!_bus.DataReleased) input |= 0x01; // PB0 DATA IN, inverted by the drive board
        if (!_bus.ClockReleased) input |= 0x04; // PB2 CLK IN, inverted by the drive board
        if (!_bus.AtNHigh) input |= 0x80; // PB7 ATN IN, active high after board inversion
        _via.PortBInput = input;
        _via.SetCa1(!_bus.AtNHigh); // ATN interrupt input is inverted on the drive board
    }
}
