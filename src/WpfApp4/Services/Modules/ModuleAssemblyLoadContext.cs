using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace WpfApp4.Services.Modules;

internal sealed class ModuleAssemblyLoadContext : AssemblyLoadContext
{
    private static readonly string[] SharedAssemblyPrefixes =
    [
        "WpfApp4.Abstractions",
        // Exact name, not a prefix: the host's copy is shared, so other WpfApp4.Emu.* assemblies still load per module.
        "WpfApp4.Emu.Abstractions",
        "CommunityToolkit.Mvvm",
        "Microsoft.Extensions.",
        "System.",
        "Microsoft.CSharp",
        "WindowsBase",
        "PresentationCore",
        "PresentationFramework",
        "ReachFramework",
        "UIAutomation",
        "netstandard",
        "mscorlib"
    ];

    private readonly AssemblyDependencyResolver _resolver;

    public ModuleAssemblyLoadContext(string moduleAssemblyPath)
        : base(name: Path.GetFileNameWithoutExtension(moduleAssemblyPath), isCollectible: false)
    {
        _resolver = new AssemblyDependencyResolver(moduleAssemblyPath);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is { } name && IsSharedHostAssembly(name))
        {
            return null;
        }

        string? assemblyPath = _resolver.ResolveAssemblyToPath(assemblyName);
        return assemblyPath is not null ? LoadFromAssemblyPath(assemblyPath) : null;
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        string? libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return libraryPath is not null ? LoadUnmanagedDllFromPath(libraryPath) : nint.Zero;
    }

    private static bool IsSharedHostAssembly(string assemblyName)
    {
        foreach (string prefix in SharedAssemblyPrefixes)
        {
            if (prefix.EndsWith('.'))
            {
                if (assemblyName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            else if (string.Equals(assemblyName, prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
