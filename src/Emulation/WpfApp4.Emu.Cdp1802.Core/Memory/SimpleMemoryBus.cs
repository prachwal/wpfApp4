namespace Embersail.Core.Memory;

/// <summary>Simple flat 64 KiB RAM bus for examples and tests.</summary>
public sealed class SimpleMemoryBus : IMemoryBus
{
    private readonly byte[] memory = new byte[ushort.MaxValue + 1];

    /// <inheritdoc />
    public byte Read(ushort address) => memory[address];

    /// <inheritdoc />
    public void Write(ushort address, byte value) => memory[address] = value;
}
