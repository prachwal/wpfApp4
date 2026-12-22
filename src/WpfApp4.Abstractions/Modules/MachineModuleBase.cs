using System.IO.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules;

/// <summary>
/// Base for machine modules: registers the scoped session and view model plus the emulator
/// contracts the view model implements, and derives the navigation entry, template URI and
/// palette command from those. Modules with extras override single members instead of
/// copying the whole pattern.
/// </summary>
public abstract class MachineModuleBase : IAppModule
{
    private readonly string _moduleId;
    private readonly string _navigationLabelKey;
    private readonly Type _sessionType;
    private readonly Type _viewModelType;
    private readonly Type[] _controllerInterfaces;
    private readonly MachinePresentation _presentation;

    /// <summary>Constructor taking the machine's presentation: navigation data and badge live in the module.</summary>
    protected MachineModuleBase(
        MachinePresentation presentation,
        Type sessionType,
        Type viewModelType,
        params Type[] controllerInterfaces)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentException.ThrowIfNullOrWhiteSpace(presentation.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(presentation.NavigationLabelKey);
        ArgumentNullException.ThrowIfNull(sessionType);
        ArgumentNullException.ThrowIfNull(viewModelType);

        foreach (Type contract in controllerInterfaces)
        {
            if (!contract.IsAssignableFrom(viewModelType))
            {
                throw new ArgumentException(
                    $"View model '{viewModelType.Name}' does not implement '{contract.Name}'.", nameof(controllerInterfaces));
            }
        }

        _moduleId = presentation.Id;
        _navigationLabelKey = presentation.NavigationLabelKey;
        _sessionType = sessionType;
        _viewModelType = viewModelType;
        _controllerInterfaces = controllerInterfaces;
        _presentation = presentation;
    }

    public string Id => _moduleId;

    /// <summary>The machine's presentation data: navigation entry and badge.</summary>
    public MachinePresentation Presentation => _presentation;

    public abstract string Name { get; }

    public int Order => _presentation.Order;

    /// <summary>Navigation glyph from the presentation.</summary>
    public string Glyph => _presentation.Glyph;

    /// <summary>Folder of the templates dictionary inside the module assembly.</summary>
    public virtual string TemplateFolder => "Resources";

    public virtual void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddScoped(_sessionType);
        services.AddScoped(_viewModelType);
        foreach (Type contract in _controllerInterfaces)
        {
            services.AddScoped(contract, provider => provider.GetRequiredService(_viewModelType));
        }
        if (typeof(IEmulatorConfigurationController).IsAssignableFrom(_viewModelType)
            && !_controllerInterfaces.Contains(typeof(IEmulatorConfigurationController)))
        {
            services.AddScoped(typeof(IEmulatorConfigurationController), provider => provider.GetRequiredService(_viewModelType));
        }
    }

    public virtual IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
        [new(_moduleId, _navigationLabelKey, Glyph, _viewModelType, Order)];

    public virtual IReadOnlyList<Uri> GetResourceDictionaryUris()
    {
        _ = PackUriHelper.UriSchemePack;
        string assembly = _viewModelType.Assembly.GetName().Name!;
        string shortName = _viewModelType.Name.EndsWith("ViewModel", StringComparison.Ordinal)
            ? _viewModelType.Name[..^"ViewModel".Length]
            : _viewModelType.Name;
        return [new Uri($"pack://application:,,,/{assembly};component/{TemplateFolder}/{shortName}Templates.xaml", UriKind.Absolute)];
    }

    public virtual void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(services);

        ILocalizationService localizationService = services.GetRequiredService<ILocalizationService>();
        INavigationService navigationService = services.GetRequiredService<INavigationService>();

        commandRegistry.Register(new CommandPaletteItem(
            $"nav.{_moduleId}",
            localizationService.GetString(_navigationLabelKey),
            localizationService.GetString("Cmd_CategoryNavigation"),
            string.Empty,
            async () => await navigationService.NavigateToAsync(_viewModelType).ConfigureAwait(true)));
    }
}
