namespace Embersail.Core.Memory;

/// <summary>A byte-addressable device that can be mapped into the processor address space.</summary>
public interface IMemoryDevice
{
    /// <summary>Gets the number of bytes exposed by the device.</summary>
    int Size { get; }

    /// <summary>Reads a byte at a zero-based offset inside the device.</summary>
    /// <param name="offset">The device-local offset.</param>
    /// <returns>The byte exposed by the device.</returns>
    byte Read(int offset);

    /// <summary>Writes a byte at a zero-based offset inside the device.</summary>
    /// <param name="offset">The device-local offset.</param>
    /// <param name="value">The byte to write.</param>
    void Write(int offset, byte value);
}
