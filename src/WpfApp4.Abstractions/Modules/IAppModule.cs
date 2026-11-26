using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Services;

namespace WpfApp4.Modules;

public interface IAppModule
{
    string Id { get; }

    string Name { get; }

    int Order { get; }

    void RegisterServices(IServiceCollection services, IConfiguration configuration);

    IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems();

    IReadOnlyList<Uri> GetResourceDictionaryUris();

    void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
    }
}
