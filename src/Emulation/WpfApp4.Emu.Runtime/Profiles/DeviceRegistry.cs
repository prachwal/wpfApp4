using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Runtime.Profiles;

public sealed class DeviceRegistry
{
    private readonly Dictionary<string, Func<DeviceSpec, IDevice>> _factories = new(StringComparer.OrdinalIgnoreCase);

    public void Register(string type, Func<DeviceSpec, IDevice> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(factory);
        if (!_factories.TryAdd(type, factory)) throw new InvalidOperationException($"Typ urządzenia '{type}' jest już zarejestrowany.");
    }

    public IDevice Create(DeviceSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (!_factories.TryGetValue(spec.Type, out var factory)) throw new ProfileException($"Nieznany typ urządzenia '{spec.Type}'.");
        return factory(spec) ?? throw new ProfileException($"Fabryka urządzenia '{spec.Type}' zwróciła null.");
    }
}
