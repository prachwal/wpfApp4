using WpfApp4.Services;

namespace WpfApp4.Modules.SordM5.Services;

public sealed partial class SordM5EmulatorSession
{
    public SerialSocket SerialSocket { get; } = new();

    public bool Si5Attached
    {
        get { lock (_sync) return _machine.Bus.Si5 is not null; }
    }

    public bool SetSi5Attached(bool attached)
    {
        lock (_sync)
        {
            _machine.Bus.SetSi5Attached(attached);
            if (!attached) SerialSocket.Serve(null);
            return true;
        }
    }

    private void ServeSerial()
    {
        if (_machine.Bus.Si5 is not { } serial) return;
        SerialSocket.Serve(serial, receive =>
        {
            serial.Transmitted += receive;
            return () => serial.Transmitted -= receive;
        }, serial.TryReceive);
    }
}
