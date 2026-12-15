namespace Embersail.Core;

/// <summary>DMA bus contract shared by processor implementations.</summary>
public interface IDmaBus
{
    /// <summary>Reads a byte supplied by a DMA device.</summary>
    /// <returns>The input byte.</returns>
    byte ReadInput();

    /// <summary>Writes a byte to a DMA device.</summary>
    /// <param name="value">The byte to output.</param>
    void WriteOutput(byte value);
}
