using System.Threading;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Runtime.Memory;

public sealed class CompiledPortMap : IPortBus
{
    private const int PortCount = ushort.MaxValue + 1;

    private readonly IPortMapped?[] _devices = new IPortMapped?[PortCount];
    private long _unmappedReads;

    internal CompiledPortMap(PortRegion[] regions)
    {
        foreach (var region in regions)
        {
            var endExclusive = (uint)region.First + region.Count;
            for (var port = (uint)region.First; port < endExclusive; port++)
            {
                _devices[(int)port] = region.Device;
            }
        }
    }

    public long UnmappedReads => Interlocked.Read(ref _unmappedReads);

    public byte In(ushort port)
    {
        var device = _devices[port];
        if (device is null)
        {
            Interlocked.Increment(ref _unmappedReads);
            return 0xFF;
        }

        return device.In(port);
    }

    public void Out(ushort port, byte value)
    {
        _devices[port]?.Out(port, value);
    }
}
