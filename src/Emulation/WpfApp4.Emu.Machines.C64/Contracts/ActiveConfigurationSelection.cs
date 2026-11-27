using System.Collections.Concurrent;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Configurations;

/// <summary>
/// Konfiguracja wybrana dla płyty (klucz = klucz płyty, np. "ibm-pc-5150"). Brak wpisu = maszyna działa jak dotąd
/// (globalny <c>PcHardwareSelection</c>). Ustawiana przed startem przez <see cref="ConfigurationMachineResolver"/>.
/// </summary>
public sealed class ActiveConfigurationSelection
{
    private readonly ConcurrentDictionary<string, MachineConfiguration> _items = new(StringComparer.OrdinalIgnoreCase);

    public MachineConfiguration? Get(string machineKey) => _items.TryGetValue(machineKey, out var configuration) ? configuration : null;

    /// <summary>Ustawia konfigurację dla płyty; <c>null</c> przywraca zachowanie bez konfiguracji.</summary>
    public void Set(string machineKey, MachineConfiguration? configuration)
    {
        ArgumentException.ThrowIfNullOrEmpty(machineKey);
        if (configuration is null) _items.TryRemove(machineKey, out _);
        else _items[machineKey] = configuration;
    }
}
