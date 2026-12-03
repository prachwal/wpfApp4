using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Services;

namespace WpfApp4.Modules.SerialDevices;

/// <summary>
/// Devices for the emulators' virtual RS-232 cable. It has no screen of its own; another module can register more
/// <see cref="ISerialPeripheralFactory"/> services the same way.
/// </summary>
public sealed class SerialDevicesModule : IAppModule
{
    public const string ModuleId = "serial-devices";

    /// <summary>Lets the network modem call this computer (a local BBS, for example). Off by default.</summary>
    public const string AllowLocalTargetsKey = "SerialDevices:AllowLocalTargets";

    public string Id => ModuleId;

    public string Name => "RS-232 devices";

    public int Order => 90;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton<ISerialPeripheralFactory, TerminalPeripheralFactory>();
        services.AddSingleton<ISerialPeripheralFactory, LoopbackPeripheralFactory>();
        services.AddSingleton<ISerialPeripheralFactory, BbsPeripheralFactory>();
        services.AddSingleton<ISerialPeripheralFactory, FileSerialPeripheralFactory>();
        services.AddSingleton<ISerialPeripheralFactory>(_ => new ModemPeripheralFactory(allowNetwork: false));
        var allowLocal = bool.TryParse(configuration[AllowLocalTargetsKey], out var value) && value;
        services.AddSingleton<ISerialPeripheralFactory>(_ => new ModemPeripheralFactory(allowNetwork: true, allowLocal));
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() => [];
}
