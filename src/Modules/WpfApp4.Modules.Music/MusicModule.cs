using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WpfApp4.Emu.Music.Contracts;
using WpfApp4.Modules;
using WpfApp4.Modules.Music.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Music;

public sealed class MusicModule : IAppModule
{
    public const string ModuleId = "music";

    public string Id => ModuleId;

    public string Name => "Music Player";

    public int Order => 75;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        RegisterDiscoveredPlugins(services);

        services.AddSingleton<MusicFormatRegistry>(sp => new MusicFormatRegistry(sp.GetServices<IMusicFormat>()));
        services.AddSingleton<SoundChipTesterRegistry>(sp => new SoundChipTesterRegistry(sp.GetServices<ISoundChipTester>()));

        services.AddSingleton<IAdLibAudioOutput, WinMmAdLibAudioOutput>();
        services.AddSingleton<AdLibTesterViewModel>();
        services.AddSingleton<IAdLibTesterController>(sp => sp.GetRequiredService<AdLibTesterViewModel>());

        services.AddSingleton<MusicViewModel>(sp => new MusicViewModel(
            sp.GetRequiredService<MusicFormatRegistry>(),
            sp.GetRequiredService<IUserSettingsService>(),
            sp.GetRequiredService<ILocalizationService>(),
            sp.GetRequiredService<AdLibTesterViewModel>(),
            sp.GetRequiredService<SoundChipTesterRegistry>()));
        services.AddSingleton<IMusicPlaybackController>(sp => sp.GetRequiredService<MusicViewModel>());
    }

    private static void RegisterDiscoveredPlugins(IServiceCollection services)
    {
        // Load into the module's own AssemblyLoadContext so transitive dependencies resolve from the module folder.
        AssemblyLoadContext loadContext = AssemblyLoadContext.GetLoadContext(typeof(MusicModule).Assembly) ?? AssemblyLoadContext.Default;
        string? moduleDir = Path.GetDirectoryName(typeof(MusicModule).Assembly.Location);
        if (!string.IsNullOrWhiteSpace(moduleDir) && Directory.Exists(moduleDir))
        {
            foreach (string dllPath in Directory.EnumerateFiles(moduleDir, "WpfApp4.Emu.Music.*.dll", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    _ = loadContext.LoadFromAssemblyPath(dllPath);
                }
                catch (Exception ex) when (ex is IOException or BadImageFormatException or FileLoadException)
                {
                    // Skip unreadable/non-managed files and continue discovering valid plugins.
                }
            }
        }

        Type formatInterface = typeof(IMusicFormat);
        Type testerInterface = typeof(ISoundChipTester);

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? name = assembly.GetName().Name;
            if (name is null || !name.StartsWith("WpfApp4.Emu.Music.", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Type type in GetLoadableTypes(assembly))
            {
                if (type is not { IsAbstract: false, IsInterface: false } || type.GetConstructor(Type.EmptyTypes) is null)
                {
                    continue;
                }

                if (formatInterface.IsAssignableFrom(type))
                {
                    services.TryAddEnumerable(ServiceDescriptor.Singleton(formatInterface, type));
                }

                if (testerInterface.IsAssignableFrom(type))
                {
                    services.TryAddEnumerable(ServiceDescriptor.Singleton(testerInterface, type));
                }
            }
        }
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(static t => t is not null)!;
        }
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
    [
        new ModuleNavigationDescriptor(ModuleId, "Nav_Music", "\uE8D6", typeof(MusicViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Music;component/Views/MusicTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.music",
            localizationService.GetString("Cmd_GoMusic"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+7",
            async () => await navigationService.NavigateToAsync<MusicViewModel>()));
    }
}
