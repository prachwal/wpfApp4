using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Serial;

namespace WpfApp4.Emu.Machines.Vic20;

/// <summary>Łączy UART RS-232 z VIA1 i KERNAL-em VIC-20.</summary>
internal sealed class Vic20Rs232Binding : IDevice, IDisposable
{
    private readonly Vic20Bus _bus;
    private readonly SerialHostEndpoint _endpoint;
    private readonly Rs232Uart _uart;

    public Vic20Rs232Binding(Vic20Bus bus, Vic20UserPortAdapter port, SerialHostEndpoint endpoint, int clockHz)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        ArgumentNullException.ThrowIfNull(port);
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _uart = new Rs232Uart(port, Math.Max(2, clockHz / 300));
        _uart.ByteReceived += _endpoint.SendOutput;
    }

    public string Name => "VIC-20 RS-232 UART";

    public void Reset()
    {
        _uart.Reset();
        _endpoint.Reset();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        var bitCycles = _bus.Read(0x0299) | (_bus.Read(0x029A) << 8);
        if (bitCycles >= 2) _uart.CyclesPerBit = (int)bitCycles;
        while (_endpoint.TryReadInput(out var value)) _uart.QueueReceive(value);
        _uart.Advance(cycles);
    }

    public void Dispose()
    {
        _uart.ByteReceived -= _endpoint.SendOutput;
        _uart.Dispose();
    }
}
