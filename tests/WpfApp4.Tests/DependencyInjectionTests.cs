using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.DependencyInjection;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Services.Modules;
using WpfApp4.ViewModels;
using WpfApp4.Views.Dialogs;
using Xunit;

namespace WpfApp4.Tests;

public sealed partial class DependencyInjectionTests : IDisposable
{
    private readonly string _tempLogDirectory;

    public DependencyInjectionTests()
    {
        _tempLogDirectory = Path.Combine(Path.GetTempPath(), $"WpfApp4DiTests_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempLogDirectory))
        {
            Directory.Delete(_tempLogDirectory, recursive: true);
        }
    }

    private IConfiguration BuildConfiguration(IDictionary<string, string?>? overrides = null)
    {
        Dictionary<string, string?> values = new(StringComparer.Ordinal)
        {
            ["App:ApplicationTitle"] = "WpfApp4",
            ["App:DefaultTheme"] = "System",
            ["App:RememberWindowPlacement"] = "true",
            ["App:MaxRecentFiles"] = "10",
            ["App:EnableSingleInstance"] = "false",
            ["App:Logging:LogDirectory"] = _tempLogDirectory,
            ["App:Logging:MinimumLevel"] = "Information",
            ["App:Logging:RetentionDays"] = "7",
            ["Logging:LogLevel:Default"] = "Information",
            ["Logging:LogLevel:Microsoft"] = "Warning",
            ["Logging:LogLevel:WpfApp4.DebugCategory"] = "Debug"
        };

        if (overrides is not null)
        {
            foreach ((string key, string? value) in overrides)
            {
                values[key] = value;
            }
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }

    private static ServiceProvider BuildServiceProvider(IConfiguration configuration, IModuleCatalog? moduleCatalog = null)
    {
        ServiceCollection services = new();
        services.AddLogging(logging => logging.AddAppLogging(configuration));
        services
            .AddAppConfiguration(configuration)
            .AddCoreServices()
            .AddDesktopServices();

        if (moduleCatalog is not null)
        {
            services.AddModules(moduleCatalog, configuration);
        }

        services.AddPresentation();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
    }

    [Fact]
    public void ServiceCollectionExtensions_BuildWithValidationAndResolveAllNonWindowServicesAndViewModels()
    {
        IConfiguration configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["App:Modules:Directory"] = "Modules",
            ["App:Modules:EnableAutoDiscovery"] = "true"
        });
        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, AppContext.BaseDirectory);
        Assert.Equal(35, catalog.LoadedModules.Count);

        using ServiceProvider provider = BuildServiceProvider(configuration, catalog);

        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
        Assert.NotNull(provider.GetRequiredService<IDispatcherService>());
        Assert.NotNull(provider.GetRequiredService<IAppVersionProvider>());
        Assert.NotNull(provider.GetRequiredService<IUserSettingsService>());
        Assert.NotNull(provider.GetRequiredService<ILocalizationService>());
        Assert.NotNull(provider.GetRequiredService<IThemeService>());
        Assert.NotNull(provider.GetRequiredService<INavigationService>());
        Assert.NotNull(provider.GetRequiredService<IDialogService>());
        Assert.NotNull(provider.GetRequiredService<IFileDialogService>());
        Assert.NotNull(provider.GetRequiredService<IClipboardService>());
        Assert.NotNull(provider.GetRequiredService<IShellService>());
        Assert.NotNull(provider.GetRequiredService<IWindowStateService>());
        Assert.NotNull(provider.GetRequiredService<Func<DialogViewModel, FluentDialogWindow>>());

        Assert.NotNull(provider.GetRequiredService<INotificationService>());
        Assert.NotNull(provider.GetRequiredService<IBackgroundTaskService>());
        Assert.NotNull(provider.GetRequiredService<ILogReaderService>());
        Assert.NotNull(provider.GetRequiredService<IRecentFilesService>());
        Assert.NotNull(provider.GetRequiredService<ISingleInstanceService>());
        Assert.NotNull(provider.GetRequiredService<ITrayIconService>());
        Assert.NotNull(provider.GetRequiredService<ICommandRegistry>());

        AutoSaveService autoSaveService = provider.GetRequiredService<AutoSaveService>();
        Assert.Same(autoSaveService, provider.GetRequiredService<IAutoSaveService>());
        Assert.Contains(autoSaveService, provider.GetServices<IHostedService>());

        IMcpServerService mcpServer = provider.GetRequiredService<IMcpServerService>();
        Assert.Contains(mcpServer, provider.GetServices<IHostedService>().OfType<IMcpServerService>());

        Assert.Same(catalog, provider.GetRequiredService<IModuleCatalog>());

        Dictionary<string, HomeTabDescriptor> homeTabs = provider.GetServices<HomeTabDescriptor>()
            .ToDictionary(tab => tab.Id, StringComparer.OrdinalIgnoreCase);

        foreach (IAppModule module in catalog.LoadedModules)
        {
            IReadOnlyList<ModuleNavigationDescriptor> navItems = module.GetNavigationItems();
            if (navItems.Count == 0 && !homeTabs.ContainsKey(module.Id))
            {
                continue; // a module that only adds services, like the serial devices
            }

            IEnumerable<Type> viewModelTypes = navItems.Count > 0
                ? navItems.Select(item => item.ViewModelType)
                : [homeTabs[module.Id].ViewModelType];
            foreach (Type viewModelType in viewModelTypes)
            {
                // A machine lives in a scope of its own. Not through MachineInstances.Add: it would write the real settings file.
                using IServiceScope? scope = typeof(IEmulatorRuntimeController).IsAssignableFrom(viewModelType) ? provider.CreateScope() : null;
                object viewModel = (scope?.ServiceProvider ?? provider).GetRequiredService(viewModelType);
                Assert.NotNull(viewModel);

                if (module.Id == "workspace")
                {
                    Assert.Contains(viewModel, provider.GetServices<IAutoSaveParticipant>());
                }
            }
        }

        Assert.NotNull(provider.GetRequiredService<MainWindowViewModel>());
    }

    [Theory]
    [InlineData("App:MaxRecentFiles", "0")]
    [InlineData("App:MaxRecentFiles", "-5")]
    [InlineData("App:Logging:RetentionDays", "-1")]
    [InlineData("App:McpServer:Port", "80")]
    [InlineData("App:McpServer:MaxLogEntriesPerRequest", "0")]
    public void AddAppConfiguration_InvalidOptions_ThrowsOptionsValidationException(string key, string invalidValue)
    {
        IConfiguration configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            [key] = invalidValue
        });

        using ServiceProvider provider = BuildServiceProvider(configuration);

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<AppOptions>>().Value);
    }

    [Fact]
    public void AddAppLogging_AppliesLoggingLogLevelCategoryFiltersNatively()
    {
        IConfiguration configuration = BuildConfiguration();
        using (ServiceProvider provider = BuildServiceProvider(configuration))
        {
            ILoggerFactory loggerFactory = provider.GetRequiredService<ILoggerFactory>();

            ILogger microsoftLogger = loggerFactory.CreateLogger("Microsoft.Hosting.Lifetime");
            ILogger debugCategoryLogger = loggerFactory.CreateLogger("WpfApp4.DebugCategory");

            LogTestInformation(microsoftLogger, "Filtered microsoft info");
            LogTestWarning(microsoftLogger, "Allowed microsoft warning");
            LogTestDebug(debugCategoryLogger, "Allowed debug message");
        }

        string[] logFiles = Directory.GetFiles(_tempLogDirectory, "app-*.log");
        string logFile = Assert.Single(logFiles);
        string content = File.ReadAllText(logFile);

        Assert.DoesNotContain("Filtered microsoft info", content, StringComparison.Ordinal);
        Assert.Contains("[WRN] Microsoft.Hosting.Lifetime: Allowed microsoft warning", content, StringComparison.Ordinal);
        Assert.Contains("[DBG] WpfApp4.DebugCategory: Allowed debug message", content, StringComparison.Ordinal);
    }

    [Fact]
    public void AddCoreServices_ConfiguresHostOptions()
    {
        IConfiguration configuration = BuildConfiguration();
        using ServiceProvider provider = BuildServiceProvider(configuration);

        HostOptions hostOptions = provider.GetRequiredService<IOptions<HostOptions>>().Value;

        Assert.Equal(BackgroundServiceExceptionBehavior.Ignore, hostOptions.BackgroundServiceExceptionBehavior);
        Assert.Equal(TimeSpan.FromSeconds(5), hostOptions.ShutdownTimeout);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Message}")]
    private static partial void LogTestInformation(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Message}")]
    private static partial void LogTestWarning(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Message}")]
    private static partial void LogTestDebug(ILogger logger, string message);
}
