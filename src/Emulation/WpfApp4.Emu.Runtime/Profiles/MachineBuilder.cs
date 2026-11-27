using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Runtime.Profiles;

public sealed class MachineBuilder
{
    private readonly DeviceRegistry _devices;
    private readonly Func<string, IBus, IPortBus, ICpuCore> _cpuFactory;
    private readonly RomResolver _roms;

    public MachineBuilder(DeviceRegistry devices, Func<string, IBus, IPortBus, ICpuCore> cpuFactory, RomResolver roms)
    {
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _cpuFactory = cpuFactory ?? throw new ArgumentNullException(nameof(cpuFactory));
        _roms = roms ?? throw new ArgumentNullException(nameof(roms));
    }

    public BuiltMachine Build(MachineProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ProfileLoader.Validate(profile);
        try
        {
            var deviceInstances = profile.Devices
                .Select(spec => (Spec: spec, Device: _devices.Create(spec)))
                .ToArray();
            var devices = deviceInstances.ToDictionary(static item => item.Spec.Name, static item => item.Device, StringComparer.Ordinal);
            var memoryBuilder = new MemoryMapBuilder();
            foreach (var region in profile.Memory)
            {
                switch (region.Kind)
                {
                    case "ram": memoryBuilder.Ram(region.Start, region.Length); break;
                    case "rom":
                        var image = _roms.Resolve(region.Rom!, profile.Name);
                        if (image.Length != region.Length) throw new ProfileException($"Profil '{profile.Name}', pole Memory ROM '{region.Rom}' ma długość {image.Length}, oczekiwano {region.Length}.");
                        memoryBuilder.Rom(region.Start, image); break;
                    case "device":
                        var mappedSpec = profile.Devices.SingleOrDefault(spec => spec.Start == region.Start && spec.Length == region.Length);
                        if (mappedSpec is null || devices[mappedSpec.Name] is not IMemoryMapped mapped)
                            throw new ProfileException($"Profil '{profile.Name}', pole Memory urządzenia wymaga DeviceSpec z tym samym Start/Length i urządzeniem IMemoryMapped.");
                        memoryBuilder.Device(region.Start, region.Length, (IMemoryMapped)mapped); break;
                    default: throw new ProfileException($"Profil '{profile.Name}': nieznany rodzaj regionu '{region.Kind}'.");
                }
            }
            var memory = memoryBuilder.Build();
            var portBuilder = new PortMapBuilder();
            foreach (var port in profile.Ports)
            {
                if (!devices.TryGetValue(port.Device, out var device) || device is not IPortMapped mapped)
                    throw new ProfileException($"Profil '{profile.Name}', pole Ports wskazuje nieznane lub niemapowane urządzenie '{port.Device}'.");
                if (!port.DecodeLowByte) portBuilder.Device(port.Start, port.Count, mapped);
                else for (var high = 0; high < 0x100; high++) portBuilder.Device((ushort)((high << 8) | port.Start), port.Count, mapped);
            }
            var ports = portBuilder.Build();
            var cpu = _cpuFactory(profile.Cpu, memory, ports) ?? throw new ProfileException($"Profil '{profile.Name}', nieznany CPU '{profile.Cpu}'.");
            var machine = new Machine(cpu, memory, deviceInstances.Select(static item => item.Device).ToArray(), new MachineTiming(profile.CpuClockHz, profile.DeviceClockHz));
            return new BuiltMachine(machine, devices);
        }
        catch (ProfileException exception) when (!exception.Message.StartsWith($"Profil '{profile.Name}'", StringComparison.Ordinal))
        { throw new ProfileException($"Profil '{profile.Name}': {exception.Message}", exception); }
        catch (Exception exception) when (exception is KeyNotFoundException or ArgumentException or InvalidOperationException)
        { throw new ProfileException($"Nie można zbudować profilu '{profile.Name}': {exception.Message}", exception); }
    }
}
