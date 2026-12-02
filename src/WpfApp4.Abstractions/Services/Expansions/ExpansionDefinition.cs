using Microsoft.Extensions.DependencyInjection;

namespace WpfApp4.Services;

/// <summary>One device of one machine. Delegates get the view model; never capture it, the array is static.</summary>
public sealed record ExpansionDefinition<THost>(
    ExpansionInfo Info,
    Func<THost, bool> IsAttached,
    Func<THost, bool, bool> SetAttached,
    Func<THost, string?>? UnavailableReasonKey = null,
    Func<THost, string?>? DisplayName = null);

public static class ExpansionServiceCollectionExtensions
{
    public static IServiceCollection AddExpansions<THost>(this IServiceCollection services, IEnumerable<ExpansionDefinition<THost>> definitions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (ExpansionDefinition<THost> definition in definitions)
        {
            services.AddSingleton(definition.Info);
        }

        return services;
    }
}
