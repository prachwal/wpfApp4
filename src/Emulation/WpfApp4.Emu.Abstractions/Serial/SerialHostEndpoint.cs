using System.Threading.Channels;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;

namespace WpfApp4.Emu.Abstractions.Serial;

/// <summary>Host endpoint kanału RS-232; input trafia do emulowanego urządzenia, output do hosta.</summary>
public sealed class SerialHostEndpoint : IDevice, IConsoleEndpoint
{
    private const int InputCapacity = 256;
    private readonly Channel<byte> _input = Channel.CreateBounded<byte>(new BoundedChannelOptions(InputCapacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
        SingleWriter = false
    });

    public string Name => "RS-232 host";

    public event Action<byte>? OutputByte;

    public bool TryEnqueueInput(byte value) => _input.Writer.TryWrite(value);

    public async ValueTask WaitForInputSpaceAsync(CancellationToken cancellationToken = default)
        => await _input.Writer.WaitToWriteAsync(cancellationToken).ConfigureAwait(false);

    public void Reset()
    {
        while (_input.Reader.TryRead(out _)) { }
    }

    public void Advance(long cycles) => ArgumentOutOfRangeException.ThrowIfNegative(cycles);

    public bool TryReadInput(out byte value) => _input.Reader.TryRead(out value);

    public void SendOutput(byte value) => OutputByte?.Invoke(value);
}
