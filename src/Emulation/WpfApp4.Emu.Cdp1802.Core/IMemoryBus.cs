namespace Embersail.Core;

/// <summary>Memory interface used by a processor.</summary>
public interface IMemoryBus
{
    /// <summary>Reads a byte from the specified address.</summary>
    /// <param name="address">The memory address to read.</param>
    /// <returns>The byte stored at the address.</returns>
    byte Read(ushort address);

    /// <summary>Writes a byte to the specified address.</summary>
    /// <param name="address">The memory address to write.</param>
    /// <param name="value">The byte to store.</param>
    void Write(ushort address, byte value);
}
