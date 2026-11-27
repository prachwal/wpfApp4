using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Runtime.Debugging;

public sealed class WatchBus : IBus
{
    private readonly IBus _inner;
    private readonly IMachineObserver _observer;

    public WatchBus(IBus inner, IMachineObserver observer)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(observer);
        _inner = inner;
        _observer = observer;
    }

    public byte Read(uint address)
    {
        var value = _inner.Read(address);
        try
        {
            _observer.OnBusAccess(address, value, false);
        }
        catch (Exception exception)
        {
            ObserverExceptionReporter.Report(exception);
        }
        return value;
    }

    public void Write(uint address, byte value)
    {
        _inner.Write(address, value);
        try
        {
            _observer.OnBusAccess(address, value, true);
        }
        catch (Exception exception)
        {
            ObserverExceptionReporter.Report(exception);
        }
    }
}
