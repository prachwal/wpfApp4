namespace Embersail.Core;

/// <summary>I/O bus contract shared by processor implementations.</summary>
public interface IIoBus
{
    /// <summary>Reads a byte from a port.</summary>
    /// <param name="port">The port number.</param>
    /// <returns>The byte read from the port.</returns>
    byte ReadPort(byte port);

    /// <summary>Writes a byte to a port.</summary>
    /// <param name="port">The port number.</param>
    /// <param name="value">The byte to write.</param>
    void WritePort(byte port, byte value);
}
