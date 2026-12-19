using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Services.Mcp;
using WpfApp4.Services.Modules;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Tests;

/// <summary>The start page machines, over the real machine modules.</summary>
public sealed class MachineInstancesTests
{
    internal sealed class MemorySettings : IUserSettingsService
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
            // Like the real service: display writes come from timers on several threads, so each update reads what was last saved.
            lock (this)
            {
                Current = updater(Current);
            }

            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            UpdateAsync(_ => new UserSettings(), cancellationToken);
    }

    // Scope validation makes resolving a machine from the root provider fail, which would create one that no tile shows.
    internal static ServiceProvider BuildProvider(MemorySettings settings, Action<IServiceCollection>? configure = null)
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

        configure?.Invoke(services);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private sealed class InlineDispatcher : IDispatcherService
    {
        public bool CheckAccess() => true;

        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public Task InvokeAsync(Func<Task> asyncAction) => asyncAction();
    }

    [Fact]
    public void SavedPcProfileFromAnOlderVersion_FallsBackToTheDefault_WithALogAndANotification()
    {
        MemorySettings settings = new();
        _ = settings.UpdateAsync(current => current with { Machines = [new MachineSetting("pc", 1, "ibm-pc-5150-mda")] });
        Warnings log = new();
        NotificationService notifications = new(NullLogger<NotificationService>.Instance, TimeProvider.System, new InlineDispatcher());
        using ServiceProvider provider = BuildProvider(settings, services =>
        {
            services.AddLogging(builder => builder.AddProvider(log));
            services.AddSingleton<INotificationService>(notifications);
        });
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();

        IEmulatorProfileSelector machine = (IEmulatorProfileSelector)machines.Open(Assert.Single(machines.Items));

        Assert.Equal("pc5150-cga", machine.SelectedProfileId);
        Assert.Equal("pc5150-cga", Assert.Single(settings.Current.Machines).ProfileId);
        Assert.Contains(log.Messages, message => message.StartsWith("Warning:", StringComparison.Ordinal) && message.Contains("ibm-pc-5150-mda", StringComparison.Ordinal));
        NotificationMessage note = Assert.Single(notifications.Notifications);
        Assert.Contains("ibm-pc-5150-mda", note.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoCopiesOfEveryMachine_AreSeparateMachines()
    {
        using ServiceProvider provider = BuildProvider(new MemorySettings());
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        Assert.Equal(42, machines.Available.Count);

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
    public void Copies_AreNumberedOnTheirPages_AndCpmKeepsADriveFolderForEach()
    {
        using ServiceProvider provider = BuildProvider(new MemorySettings());
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        MachineViewModelBase first = (MachineViewModelBase)machines.Open(machines.Add("cpm"));
        MachineViewModelBase second = (MachineViewModelBase)machines.Open(machines.Add("cpm"));

        Assert.Equal((string.Empty, " #2"), (first.CopySuffix, second.CopySuffix));
        Assert.Equal(
            ["CpmDrive", "CpmDrive-2"],
            new[] { first, second }.Select(machine =>
                Path.GetFileName(((IEmulatorRuntimeController)machine).GetStatus().MountedDiskPath)));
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
    public void ACopyRemembersItsProfile_EvenWhenItNeverChangedIt()
    {
        MemorySettings settings = new();
        using ServiceProvider provider = BuildProvider(settings);
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        IEmulatorProfileSelector machine = (IEmulatorProfileSelector)machines.Open(machines.Add("zxspectrum"));

        // Opened with whatever the shared setting gave it: that is this copy's profile from now on.
        Assert.Equal(machine.SelectedProfileId, Assert.Single(settings.Current.Machines).ProfileId);
    }

    [Fact]
    public void TheZxNetLead_StaysWithItsCopy_AcrossARestart()
    {
        MemorySettings settings = new();
        using (ServiceProvider provider = BuildProvider(settings))
        {
            MachineInstances machines = provider.GetRequiredService<MachineInstances>();
            IEmulatorExpansionController first = (IEmulatorExpansionController)machines.Open(machines.Add("zxspectrum"));
            _ = machines.Open(machines.Add("zxspectrum"));
            if (!first.SetExpansionAttached("interface1", true))
            {
                return; // no Interface 1 ROM here
            }

            Assert.True(first.SetExpansionAttached("zxnet", true));
        }

        using ServiceProvider restarted = BuildProvider(settings);
        MachineInstances restored = restarted.GetRequiredService<MachineInstances>();
        bool[] plugged =
        [
            .. restored.Items.Select(item => ((IEmulatorExpansionController)restored.Open(item)).Expansions.Single(e => e.Id == "zxnet").IsAttached)
        ];
        Assert.Equal([true, false], plugged);

        // Unplugging is remembered too, and a removed machine takes its lead with it.
        Assert.True(((IEmulatorExpansionController)restored.Open(restored.Items[0])).SetExpansionAttached("zxnet", false));
        Assert.All(settings.Current.Machines, saved => Assert.Null(saved.Expansions));
    }

    // The picture is drawn on a UI thread: the view models are made and used on one STA thread, as in the app.
    [Fact]
    public void DisplayOptions_AreKeptPerCopy_AndComeBackAfterARestart() => OnSta(() =>
    {
        MemorySettings settings = new();
        MachineDisplaySetting firstPicture;
        MachineDisplaySetting secondPicture;
        using (ServiceProvider provider = BuildProvider(settings))
        {
            MachineInstances machines = provider.GetRequiredService<MachineInstances>();
            IEmulatorDisplayOptions first = (IEmulatorDisplayOptions)machines.Open(machines.Add("vic20"));
            IEmulatorDisplayOptions second = (IEmulatorDisplayOptions)machines.Open(machines.Add("vic20"));
            first.ShowScanlines = true;
            first.CrtStrength = 40;
            second.PhosphorMode = MonitorPhosphorMode.Green;
            firstPicture = Picture(first);
            secondPicture = Picture(second);
            WaitUntil(() => Saved(settings, "vic20") == firstPicture && Saved(settings, "vic20-2") == secondPicture);
        }

        using ServiceProvider restarted = BuildProvider(settings);
        MachineInstances restoredMachines = restarted.GetRequiredService<MachineInstances>();
        Assert.Equal([firstPicture, secondPicture], restoredMachines.Items.Select(item => Picture((IEmulatorDisplayOptions)restoredMachines.Open(item))));
        Assert.Equal(2, settings.Current.MachineDisplays.Count);
    });

    [Fact]
    public void DisplayOptions_DefaultsStayUntilAnOptionChanges() => OnSta(() =>
    {
        MemorySettings settings = new();
        using ServiceProvider provider = BuildProvider(settings);
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        IEmulatorDisplayOptions machine = (IEmulatorDisplayOptions)machines.Open(machines.Add("vic20"));

        Assert.Equal(new MachineDisplaySetting(false, true, MonitorPhosphorMode.Color, 0, 0, 100), Picture(machine));
        Assert.Empty(settings.Current.MachineDisplays);
    });

    [Fact]
    public void DisplayOptions_OfARemovedCopy_AreForgotten_SoItsNumberStartsFresh() => OnSta(() =>
    {
        MemorySettings settings = new();
        using ServiceProvider provider = BuildProvider(settings);
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        IEmulatorDisplayOptions first = (IEmulatorDisplayOptions)machines.Open(machines.Add("vic20"));
        MachineInstance second = machines.Add("vic20");
        IEmulatorDisplayOptions secondMachine = (IEmulatorDisplayOptions)machines.Open(second);
        MachineDisplaySetting defaults = Picture(secondMachine);
        secondMachine.Saturation = 150;
        WaitUntil(() => Saved(settings, "vic20-2") is not null);

        // Removed before its write settles: the picture must not come back.
        secondMachine.CrtStrength = 20;
        Assert.True(machines.Remove(second));
        first.ShowScanlines = true;
        WaitUntil(() => Saved(settings, "vic20") is not null);
        Thread.Sleep(700);
        Assert.False(settings.Current.MachineDisplays.ContainsKey("vic20-2"));

        MachineInstance reused = machines.Add("vic20");
        Assert.Equal("vic20-2", reused.Key);
        Assert.Equal(defaults, Picture((IEmulatorDisplayOptions)machines.Open(reused)));
    });

    private static MachineDisplaySetting Picture(IEmulatorDisplayOptions display) =>
        new(display.ShowScanlines, display.EnableFrameBlending, display.PhosphorMode, display.CrtStrength, display.ColorBleed, display.Saturation, display.ScalingMode, display.PhosphorDecay, display.CrtCurvature, display.CrtGlow);

    private static MachineDisplaySetting? Saved(MemorySettings settings, string key) =>
        settings.Current.MachineDisplays.TryGetValue(key, out MachineDisplaySetting? picture) ? picture : null;

    private static void WaitUntil(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 400 && !condition(); attempt++)
        {
            Thread.Sleep(50);
        }

        Assert.True(condition());
    }

    private static void OnSta(Action test)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                test();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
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
        NavigationService navigation = new(provider, NullLogger<NavigationService>.Instance, [new MachineViewModelResolver(machines)]);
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

    [Fact]
    public async Task Mcp_ManagesTheMachines_AndLookingAddsNothing()
    {
        using ServiceProvider provider = BuildProvider(new MemorySettings());
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        using McpServerHostedService server = CreateServer(provider, machines);

        Assert.True((await Call(server, "emulator_control", """{"action":"status","machineId":"vic20"}""")).IsError);
        Assert.True((await Call(server, "emulator_media", """{"action":"status"}""")).IsError);
        Assert.Empty(machines.Items);

        Assert.False((await Call(server, "machines_control", """{"action":"add","type":"vic20"}""")).IsError);
        Assert.Contains("vic20-2", (await Call(server, "machines_control", """{"action":"add","type":"vic20"}""")).Text, StringComparison.Ordinal);
        Assert.False((await Call(server, "machines_control", """{"action":"add","type":"c64"}""")).IsError);
        Assert.Equal(["vic20", "vic20-2", "emulator"], machines.Items.Select(item => item.Key));

        // A running machine needs force, as the start page asks for confirmation.
        Assert.False((await Call(server, "emulator_control", """{"action":"start","machineId":"vic20-2"}""")).IsError);
        Assert.True((await Call(server, "machines_control", """{"action":"remove","instanceId":"vic20-2"}""")).IsError);
        Assert.Equal(3, machines.Items.Count);
        Assert.False((await Call(server, "machines_control", """{"action":"remove","instanceId":"vic20-2","force":true}""")).IsError);
        Assert.False((await Call(server, "machines_control", """{"action":"remove","instanceId":"c64"}""")).IsError);
        Assert.Equal(["vic20"], machines.Items.Select(item => item.Key));
    }

    [Theory]
    [InlineData("wic64", "wiC64")]
    [InlineData("rrnet", "rrNet")]
    public async Task Mcp_C64NetworkDeviceStaysWithItsCopyAfterRestart(string id, string statusProperty)
    {
        MemorySettings settings = new();
        using (ServiceProvider provider = BuildProvider(settings))
        {
            MachineInstances machines = provider.GetRequiredService<MachineInstances>();
            machines.Add("emulator");
            machines.Add("emulator");
            using McpServerHostedService server = CreateServer(provider, machines);
            Assert.False((await Call(server, "emulator_control",
                """{"action":"serial_interface","machineId":"c64-2","interfaceId":"none"}""")).IsError);
            var (error, text) = await Call(server, "emulator_control",
                $$"""{"action":"set_expansion","machineId":"c64-2","expansionId":"{{id}}","attached":true}""");
            Assert.False(error, text);
            Assert.NotNull(System.Text.Json.Nodes.JsonNode.Parse(text)![statusProperty]);
        }

        using ServiceProvider restarted = BuildProvider(settings);
        MachineInstances restored = restarted.GetRequiredService<MachineInstances>();
        Assert.Equal([false, true], restored.Items.Select(item =>
            ((IEmulatorExpansionController)restored.Open(item)).Expansions.Single(e => e.Id == id).IsAttached));
        using McpServerHostedService restoredServer = CreateServer(restarted, restored);
        Assert.False((await Call(restoredServer, "emulator_control",
            $$"""{"action":"set_expansion","machineId":"c64-2","expansionId":"{{id}}","attached":false}""")).IsError);
        Assert.All(settings.Current.Machines, saved => Assert.Null(saved.Expansions));
    }

    [Theory]
    [InlineData("msx", "printer-fx80")]
    [InlineData("msx", "printer-fx100")]
    public void LegacyExpansionStrings_StillRestore(string moduleId, string expansion)
    {
        // Settings written before the catalog existed keep their ids and must still attach the device.
        MemorySettings settings = new();
        _ = settings.UpdateAsync(current => current with { Machines = [new MachineSetting(moduleId, 1, null, expansion)] });

        using ServiceProvider provider = BuildProvider(settings);
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();
        IEmulatorExpansionController controller = (IEmulatorExpansionController)machines.Open(machines.Items.Single());

        Assert.True(controller.Expansions.Single(e => e.Id == expansion).IsAttached);
    }

    private static McpServerHostedService CreateServer(ServiceProvider provider, MachineInstances machines) =>
        new(
            Options.Create(new AppOptions()),
            NullLogger<McpServerHostedService>.Instance,
            new NoLogs(),
            new NavigationService(provider, NullLogger<NavigationService>.Instance, [new MachineViewModelResolver(machines)]),
            new CommandRegistry(),
            provider.GetRequiredService<IModuleCatalog>(),
            provider.GetRequiredService<ILocalizationService>(),
            new ThemeService(),
            new AppVersionProvider(),
            provider);

    private static async Task<(bool IsError, string Text)> Call(McpServerHostedService server, string tool, string arguments)
    {
        string response = await server.HandleJsonRpcAsync(
            $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}""");
        System.Text.Json.Nodes.JsonNode result = System.Text.Json.Nodes.JsonNode.Parse(response)!["result"]!;
        return (result["isError"]?.GetValue<bool>() == true, result["content"]![0]!["text"]!.GetValue<string>());
    }

    private sealed class NoLogs : ILogReaderService
    {
        public string LogDirectory => string.Empty;

        public Task<IReadOnlyList<LogEntry>> ReadLogsAsync(
            LogLevel? minimumLevel = null, string? searchText = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogEntry>>([]);
    }

    // A machine with a board configuration, standing in for the PC module: only the contract is under test.
    private sealed class ConfigurableMachine : MachineViewModelStub, IEmulatorConfigurationController
    {
        private MachineConfiguration _configuration = new("default", "Default", "xt", []);

        public ConfigurationCatalog Catalog { get; } = new("fake", [], [], [], []);

        public MachineConfiguration Configuration => _configuration;

        public MachineConfiguration? ActiveConfiguration => null;

        public bool SetConfiguration(MachineConfiguration configuration)
        {
            _configuration = configuration;
            OnPropertyChanged(nameof(Configuration));
            return true;
        }
    }

    private abstract class MachineViewModelStub : ViewModelBase, IEmulatorRuntimeController
    {
        public override string Title => "Fake";

        public string MachineId => "fakecfg";

        public bool IsPoweredOn => false;

        public bool IsRunning => false;

        public EmulatorRuntimeStatus GetStatus() => throw new NotSupportedException();

        public bool PowerOn() => false;

        public bool PowerOff() => true;

        public bool Start() => false;

        public bool Stop() => false;

        public bool InsertDisk(string filePath, int driveIndex = 0) => false;

        public bool EjectDisk(int driveIndex = 0) => false;

        public bool LoadTape(string filePath) => false;

        public bool TapeControl(string action) => false;

        public bool SendText(string text) => false;

        public bool Reset() => false;
    }

    private sealed class FakeModule : IAppModule
    {
        public string Id => "fakecfg";

        public string Name => "Fake";

        public int Order => 1;

        public void RegisterServices(IServiceCollection services, IConfiguration configuration) => services.AddScoped<ConfigurableMachine>();

        public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() => [new(Id, "Fake", "X", typeof(ConfigurableMachine), 1)];

        public IReadOnlyList<Uri> GetResourceDictionaryUris() => [];
    }

    private sealed class FakeCatalog : IModuleCatalog
    {
        public IReadOnlyList<IAppModule> LoadedModules { get; } = [new FakeModule()];

        public IReadOnlyList<LoadedModuleInfo> Entries => [];

        public bool IsModuleLoaded(string moduleId) => moduleId == "fakecfg";

        public IAppModule? GetModule(string moduleId) => LoadedModules.FirstOrDefault(module => module.Id == moduleId);
    }

    private sealed class Warnings : ILoggerProvider, ILogger
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(logLevel + ": " + formatter(state, exception));
    }

    private static ServiceProvider BuildFakeProvider(MemorySettings settings, Warnings log)
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(settings);
        services.AddSingleton<IModuleCatalog>(new FakeCatalog());
        services.AddSingleton<MachineInstances>();
        services.AddLogging(builder => builder.AddProvider(log));
        services.AddScoped<ConfigurableMachine>();
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static MachineConfiguration Board(string id) => new(id, id, "xt", [new PlacedComponent("cga", "slot1")]);

    [Fact]
    public void Configuration_SavedPerCopy_AndRestoredAfterProfile()
    {
        MemorySettings settings = new();
        Warnings log = new();
        using (ServiceProvider provider = BuildFakeProvider(settings, log))
        {
            MachineInstances machines = provider.GetRequiredService<MachineInstances>();
            ConfigurableMachine first = (ConfigurableMachine)machines.Open(machines.Add("fakecfg"));
            ConfigurableMachine second = (ConfigurableMachine)machines.Open(machines.Add("fakecfg"));
            Assert.True(first.SetConfiguration(Board("one")));
            Assert.True(second.SetConfiguration(Board("two")));
        }

        Assert.Equal(["one", "two"], settings.Current.Machines.Select(item => ConfigurationFile.Parse(item.Configuration!).Id));

        using ServiceProvider restarted = BuildFakeProvider(settings, log);
        MachineInstances restored = restarted.GetRequiredService<MachineInstances>();
        Assert.Equal(
            ["one", "two"],
            restored.Items.Select(item => ((ConfigurableMachine)restored.Open(item)).Configuration.Id));
        Assert.Equal("cga", ((ConfigurableMachine)restored.Open(restored.Items[0])).Configuration.Components[0].ComponentId);
        Assert.Empty(log.Messages);
    }

    [Fact]
    public void LegacySettingWithoutConfiguration_StillLoads()
    {
        // A settings.json written before the field existed has no "Configuration" key (the real service uses default JSON options).
        UserSettings legacy = System.Text.Json.JsonSerializer.Deserialize<UserSettings>(
            """{"Machines":[{"ModuleId":"fakecfg","Number":1,"ProfileId":"p"}]}""")!;
        MachineSetting saved = Assert.Single(legacy.Machines);
        Assert.Null(saved.Configuration);
        Assert.True(saved.FirstUseDone);

        MemorySettings settings = new();
        _ = settings.SaveAsync(legacy);
        using ServiceProvider provider = BuildFakeProvider(settings, new Warnings());
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();

        ConfigurableMachine machine = (ConfigurableMachine)machines.Open(Assert.Single(machines.Items));

        Assert.Equal("default", machine.Configuration.Id);
    }

    [Fact]
    public void CorruptConfiguration_IsLoggedAndKept()
    {
        MemorySettings settings = new();
        _ = settings.SaveAsync(new UserSettings { Machines = [new MachineSetting("fakecfg", 1, Configuration: "{ not json")] });
        Warnings log = new();
        using ServiceProvider provider = BuildFakeProvider(settings, log);
        MachineInstances machines = provider.GetRequiredService<MachineInstances>();

        ConfigurableMachine machine = (ConfigurableMachine)machines.Open(Assert.Single(machines.Items));

        // The copy starts with its own default, the text stays saved until the user changes the configuration.
        Assert.Equal("default", machine.Configuration.Id);
        Assert.Equal("{ not json", Assert.Single(settings.Current.Machines).Configuration);
        Assert.Contains(log.Messages, message => message.StartsWith("Warning:", StringComparison.Ordinal) && message.Contains("fakecfg", StringComparison.Ordinal));

        Assert.True(machine.SetConfiguration(Board("fixed")));
        Assert.Equal("fixed", ConfigurationFile.Parse(Assert.Single(settings.Current.Machines).Configuration!).Id);
    }
}
