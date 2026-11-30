using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Services.Modules;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Tests;

/// <summary>The start page machines, over the real machine modules.</summary>
public sealed class MachineInstancesTests
{
    private sealed class MemorySettings : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = new();

        public string SettingsFilePath => string.Empty;

        public event EventHandler<UserSettings>? SettingsChanged;

        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, settings);
            return Task.CompletedTask;
        }

        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            UpdateAsync(_ => new UserSettings(), cancellationToken);
    }

    // Scope validation makes resolving a machine from the root provider fail, which would create one that no tile shows.
    private static ServiceProvider BuildProvider(MemorySettings settings)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:Modules:Directory"] = "Modules",
                ["App:Modules:EnableAutoDiscovery"] = "true"
            })
            .Build();
        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, AppContext.BaseDirectory);

        ServiceCollection services = new();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IUserSettingsService>(settings);
        services.AddSingleton<IModuleCatalog>(catalog);
        services.AddSingleton(Options.Create(new AppOptions()));
        services.AddSingleton<MachineInstances>();
        services.AddLogging();
        foreach (IAppModule module in catalog.LoadedModules)
        {
            module.RegisterServices(services, configuration);
        }

        return services.BuildServiceProvider(validateScopes: true);
    }

    [Fact]
    public void TwoCopiesOfEveryMachine_AreSeparateMachines()
    {
        using ServiceProvider provider = BuildProvider(new MemorySettings());
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        Assert.Equal(13, machines.Available.Count);

        foreach (ModuleNavigationDescriptor type in machines.Available)
        {
            MachineInstance first = machines.Add(type.Id);
            MachineInstance second = machines.Add(type.Id);

            Assert.Equal((type.Id, $"{type.Id}-2"), (first.Key, second.Key));
            Assert.NotSame(machines.Open(first), machines.Open(second));
            Assert.Same(machines.Open(first), machines.Open(first));

            IEmulatorRuntimeController one = (IEmulatorRuntimeController)machines.Open(first);
            IEmulatorRuntimeController two = (IEmulatorRuntimeController)machines.Open(second);
            _ = one.PowerOff();
            Assert.Equal((type.Id, false, true), (type.Id, one.IsPoweredOn, two.IsPoweredOn));
        }
    }

    [Fact]
    public void SavedMachines_ComeBack_EachWithItsOwnProfile_AndWithoutBeingCreated()
    {
        MemorySettings settings = new();
        string moduleId;
        string[] chosen;
        using (ServiceProvider provider = BuildProvider(settings))
        {
            MachineInstances machines = provider.GetRequiredService<MachineInstances>();
            moduleId = "zxspectrum";
            IEmulatorProfileSelector first = (IEmulatorProfileSelector)machines.Open(machines.Add(moduleId));
            IEmulatorProfileSelector second = (IEmulatorProfileSelector)machines.Open(machines.Add(moduleId));
            chosen = [first.AvailableProfileIds[0], first.AvailableProfileIds[1]];

            // The first one is switched away and back, so that both copies have a recorded choice.
            Assert.True(first.SelectProfile(chosen[1]));
            Assert.True(first.SelectProfile(chosen[0]));
            Assert.True(second.SelectProfile(chosen[1]));
        }

        using ServiceProvider restarted = BuildProvider(settings);
        MachineInstances restored = restarted.GetRequiredService<MachineInstances>();
        Assert.Equal([moduleId, $"{moduleId}-2"], restored.Items.Select(item => item.Key));
        Assert.All(restored.Items, item => Assert.Null(item.ViewModel));
        Assert.Equal(chosen, restored.Items.Select(item => ((IEmulatorProfileSelector)restored.Open(item)).SelectedProfileId));
    }

    [Fact]
    public void Remove_FreesTheNumber_AndKeepsMachinesOfUnloadedModules()
    {
        MemorySettings settings = new();
        _ = settings.UpdateAsync(current => current with { Machines = [new MachineSetting("not-installed", 1)] });
        using ServiceProvider provider = BuildProvider(settings);
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        MachineInstance first = machines.Add("vic20");
        _ = machines.Add("vic20");

        Assert.True(machines.Remove(first));
        Assert.False(machines.Remove(first));
        Assert.Throws<InvalidOperationException>(() => machines.Open(first));
        Assert.Equal("vic20", machines.Add("vic20").Key);
        Assert.Contains(new MachineSetting("not-installed", 1), settings.Current.Machines);
        Assert.Equal(3, settings.Current.Machines.Count);
    }

    [Fact]
    public async Task Navigation_OpensTheAskedCopy_AndSkipsRemovedOnesOnTheWayBack()
    {
        using ServiceProvider provider = BuildProvider(new MemorySettings());
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        NavigationService navigation = new(provider, NullLogger<NavigationService>.Instance, machines);
        Type vic20 = machines.Available.Single(type => type.Id == "vic20").ViewModelType;

        // By type alone, as a shortcut or the command palette asks: the first copy, added when missing.
        Assert.True(await navigation.NavigateToAsync(vic20));
        MachineInstance first = Assert.Single(machines.Items);
        ViewModelBase firstPage = navigation.CurrentViewModel!;
        Assert.Same(first.ViewModel, firstPage);
        Assert.False(await navigation.NavigateToAsync(vic20)); // already there

        MachineInstance second = machines.Add("vic20");
        Assert.True(await navigation.NavigateToAsync(vic20, second));
        Assert.Same(second.ViewModel, navigation.CurrentViewModel);
        Assert.NotSame(firstPage, navigation.CurrentViewModel);

        Assert.True(await navigation.GoBackAsync());
        Assert.Same(firstPage, navigation.CurrentViewModel);

        Assert.True(await navigation.NavigateToAsync(vic20, second));
        _ = machines.Remove(first);
        Assert.False(await navigation.GoBackAsync());
        Assert.Single(machines.Items);
    }
}
