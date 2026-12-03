using System.IO;
using System.IO.Ports;

namespace WpfApp4.Modules.Terminal.Connections;

/// <summary>Opens a host serial port for the terminal. The page calls it only on the user's Connect click; not reachable from MCP.</summary>
public interface ITerminalSerialOpener
{
    Stream Open(string portName, int baudRate);
}

/// <summary>Real opener: 8 data bits, no parity, one stop bit, no flow control. Disposing the returned stream closes the port.</summary>
public sealed class SerialPortOpener : ITerminalSerialOpener
{
    public Stream Open(string portName, int baudRate)
    {
        var port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            ReadTimeout = SerialPort.InfiniteTimeout,
            WriteTimeout = 1000,
        };
        port.Open();
        return port.BaseStream;
    }
}
