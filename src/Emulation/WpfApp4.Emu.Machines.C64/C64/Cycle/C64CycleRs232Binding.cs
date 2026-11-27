using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Serial;

namespace WpfApp4.Emu.Machines.C64.Cycle;

/// <summary>Łączy UART bitowy z CIA2, zegarem cyklowym C64 i endpointem hosta.</summary>
internal sealed class C64CycleRs232Binding : IDevice, IDisposable
{
    private readonly C64CycleBus _bus;
    private readonly SerialHostEndpoint _endpoint;
    private readonly Rs232Uart _uart;

    public C64CycleRs232Binding(C64CycleBus bus, C64CycleUserPortAdapter port, SerialHostEndpoint endpoint, int clockHz)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        ArgumentNullException.ThrowIfNull(port);
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _uart = new Rs232Uart(port, Math.Max(2, clockHz / 300));
        _uart.ByteReceived += _endpoint.SendOutput;
    }

    public string Name => "C64 RS-232 UART";

    public void Reset()
    {
        _uart.Reset();
        _endpoint.Reset();
    }

    public void Dispose()
    {
        _uart.ByteReceived -= _endpoint.SendOutput;
        _uart.Dispose();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        RefreshBitTiming();
        while (_endpoint.TryReadInput(out var value)) _uart.QueueReceive(value);
        _uart.Advance(cycles);
    }

    private void RefreshBitTiming()
    {
        // $0293 wybiera baud; BAUDOF ($0299-$029A) zawiera pełny czas komórki bitu obliczony przez KERNAL.
        var bitCycles = _bus.ReadRam(0x0299) | (_bus.ReadRam(0x029A) << 8);
        if (bitCycles >= 2) _uart.CyclesPerBit = bitCycles;
    }
}
