using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Modules;
using WpfApp4.Modules.Media.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Media;

public sealed class MediaModule : IAppModule
{
    public const string ModuleId = "media";

    public string Id => ModuleId;

    public string Name => "Media Explorer";

    public int Order => 70;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        RegisterDiscoveredFormats(services);

        services.AddSingleton<MediaFormatRegistry>(sp => new MediaFormatRegistry(sp.GetServices<IMediaFormat>()));
        services.AddSingleton<IProgramMountLocator, ProgramMountLocator>();
        services.AddSingleton<MediaViewModel>();
        services.AddSingleton<IMediaBrowserController>(sp => sp.GetRequiredService<MediaViewModel>());
    }

    private static void RegisterDiscoveredFormats(IServiceCollection services)
    {
        // Load into the module's own AssemblyLoadContext so transitive dependencies (e.g. WpfApp4.Emu.Machines.Amiga)
        // resolve from the module directory instead of failing in AssemblyLoadContext.Default.
        AssemblyLoadContext loadContext = AssemblyLoadContext.GetLoadContext(typeof(MediaModule).Assembly) ?? AssemblyLoadContext.Default;
        string? moduleDir = Path.GetDirectoryName(typeof(MediaModule).Assembly.Location);
        if (!string.IsNullOrWhiteSpace(moduleDir) && Directory.Exists(moduleDir))
        {
            foreach (string dllPath in Directory.EnumerateFiles(moduleDir, "WpfApp4.Emu.Media.*.dll", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    _ = loadContext.LoadFromAssemblyPath(dllPath);
                }
                catch (Exception ex) when (ex is IOException or BadImageFormatException or FileLoadException)
                {
                    // Skip unreadable/non-managed files and continue discovering valid formats.
                }
            }
        }

        // Also include assemblies already loaded in the host (including modules loaded via appsettings.json).
        Type formatInterface = typeof(IMediaFormat);
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? name = assembly.GetName().Name;
            if (name is null || !name.StartsWith("WpfApp4.Emu.Media.", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Type type in GetLoadableTypes(assembly))
            {
                if (type is { IsAbstract: false, IsInterface: false }
                    && formatInterface.IsAssignableFrom(type)
                    && type.GetConstructor(Type.EmptyTypes) is not null)
                {
                    services.TryAddEnumerable(ServiceDescriptor.Singleton(formatInterface, type));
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
        new ModuleNavigationDescriptor(ModuleId, "Nav_Media", "\uEDA2", typeof(MediaViewModel), Order)
    ];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
    [
        new Uri("pack://application:,,,/WpfApp4.Modules.Media;component/Views/MediaTemplates.xaml", UriKind.Absolute)
    ];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            "nav.media",
            localizationService.GetString("Cmd_GoMedia"),
            localizationService.GetString("Cmd_CategoryNavigation"),
            "Ctrl+6",
            async () => await navigationService.NavigateToAsync<MediaViewModel>()));
    }
}
