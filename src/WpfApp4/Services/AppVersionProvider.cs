using System.Reflection;

namespace WpfApp4.Services;

public sealed class AppVersionProvider : IAppVersionProvider
{
    private readonly Assembly _assembly;

    public AppVersionProvider()
        : this(typeof(App).Assembly)
    {
    }

    public AppVersionProvider(Assembly assembly)
    {
        _assembly = assembly ?? throw new ArgumentNullException(nameof(assembly));
    }

    public string InformationalVersion =>
        _assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? _assembly.GetName().Version?.ToString(3)
        ?? "0.0.1";

    public string FileVersion =>
        _assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version
        ?? _assembly.GetName().Version?.ToString()
        ?? "0.0.1.0";
}
