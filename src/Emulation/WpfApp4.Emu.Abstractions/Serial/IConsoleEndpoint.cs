namespace WpfApp4.Emu.Devices.Console;

public interface IConsoleEndpoint
{
    event Action<byte>? OutputByte;

    bool TryEnqueueInput(byte value);

    ValueTask WaitForInputSpaceAsync(CancellationToken cancellationToken = default);
}
