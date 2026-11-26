using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services.Logging;

namespace WpfApp4.Services.Modules;

public static partial class ModuleLoader
{
    private static readonly ConcurrentDictionary<string, Assembly> LoadedModuleAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private static int _resolvingHookRegistered;

    public static ModuleCatalog LoadModules(
        IConfiguration configuration,
        ILogger? logger = null,
        string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        AppOptions appOptions = new();
        configuration.GetSection(AppOptions.SectionName).Bind(appOptions);
        ModulesOptions options = appOptions.Modules;

        string effectiveBaseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;

        string configuredDirectory = string.IsNullOrWhiteSpace(options.Directory)
            ? "Modules"
            : options.Directory;

        string modulesDirectory = Path.IsPathRooted(configuredDirectory)
            ? Path.GetFullPath(configuredDirectory)
            : Path.GetFullPath(Path.Combine(effectiveBaseDirectory, configuredDirectory));

        HashSet<string> disabledIds = new(StringComparer.OrdinalIgnoreCase);
        foreach (ModuleEntryOptions entry in options.Entries)
        {
            if (!entry.Enabled && !string.IsNullOrWhiteSpace(entry.Id))
            {
                disabledIds.Add(entry.Id.Trim());
            }
        }

        List<IAppModule> loadedModules = [];
        List<LoadedModuleInfo> entries = [];
        HashSet<string> loadedAssemblyPaths = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> loadedModuleIds = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> recordedEntryIds = new(StringComparer.OrdinalIgnoreCase);

        foreach (ModuleEntryOptions entry in options.Entries)
        {
            string entryId = entry.Id.Trim();

            if (!entry.Enabled)
            {
                if (!string.IsNullOrWhiteSpace(entry.Assembly))
                {
                    loadedAssemblyPaths.Add(ResolveModulePath(entry.Assembly, modulesDirectory, effectiveBaseDirectory));
                }

                if (!string.IsNullOrWhiteSpace(entryId))
                {
                    entries.Add(new LoadedModuleInfo(
                        entryId,
                        entryId,
                        entry.Assembly ?? string.Empty,
                        IsLoaded: false,
                        ErrorMessage: null));
                    recordedEntryIds.Add(entryId);
                    if (logger is not null)
                    {
                        LogModuleDisabled(logger, entryId);
                    }
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.Assembly))
            {
                continue;
            }

            string resolvedPath = ResolveModulePath(entry.Assembly, modulesDirectory, effectiveBaseDirectory);
            string fallbackId = string.IsNullOrWhiteSpace(entryId)
                ? Path.GetFileNameWithoutExtension(resolvedPath)
                : entryId;

            if (!File.Exists(resolvedPath))
            {
                string message = $"Module assembly not found: '{resolvedPath}'.";
                entries.Add(new LoadedModuleInfo(fallbackId, fallbackId, resolvedPath, IsLoaded: false, ErrorMessage: message));
                recordedEntryIds.Add(fallbackId);

                if (logger is not null)
                {
                    LogModuleFileNotFound(logger, fallbackId, resolvedPath);
                }
                else
                {
                    _ = BootstrapCrashLogger.TryWriteCrashLog(new FileNotFoundException(message, resolvedPath));
                }

                continue;
            }

            LoadModulesFromAssembly(
                resolvedPath,
                fallbackId,
                isExplicitEntry: true,
                disabledIds,
                loadedAssemblyPaths,
                loadedModuleIds,
                recordedEntryIds,
                loadedModules,
                entries,
                logger);
        }

        if (options.EnableAutoDiscovery && Directory.Exists(modulesDirectory))
        {
            IEnumerable<string> discoveredFiles = Directory
                .EnumerateFiles(modulesDirectory, "*.Modules.*.dll", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase);

            foreach (string filePath in discoveredFiles)
            {
                string fullPath = Path.GetFullPath(filePath);
                if (loadedAssemblyPaths.Contains(fullPath))
                {
                    continue;
                }

                string fallbackId = Path.GetFileNameWithoutExtension(fullPath);
                LoadModulesFromAssembly(
                    fullPath,
                    fallbackId,
                    isExplicitEntry: false,
                    disabledIds,
                    loadedAssemblyPaths,
                    loadedModuleIds,
                    recordedEntryIds,
                    loadedModules,
                    entries,
                    logger);
            }
        }

        IAppModule[] sortedModules = [.. loadedModules
            .OrderBy(module => module.Order)
            .ThenBy(module => module.Id, StringComparer.OrdinalIgnoreCase)];

        return new ModuleCatalog(sortedModules, entries.AsReadOnly());
    }

    private static void LoadModulesFromAssembly(
        string fullPath,
        string fallbackId,
        bool isExplicitEntry,
        HashSet<string> disabledIds,
        HashSet<string> loadedAssemblyPaths,
        HashSet<string> loadedModuleIds,
        HashSet<string> recordedEntryIds,
        List<IAppModule> loadedModules,
        List<LoadedModuleInfo> entries,
        ILogger? logger)
    {
        loadedAssemblyPaths.Add(fullPath);

        try
        {
            EnsureResolvingHook();

            ModuleAssemblyLoadContext loadContext = new(fullPath);
            Assembly assembly = loadContext.LoadFromAssemblyPath(fullPath);

            Type[] moduleTypes = [.. assembly.GetTypes()
                .Where(type => typeof(IAppModule).IsAssignableFrom(type)
                    && type is { IsInterface: false, IsAbstract: false })];

            if (moduleTypes.Length == 0)
            {
                if (isExplicitEntry)
                {
                    string message = $"No {nameof(IAppModule)} implementation found in '{fullPath}'.";
                    entries.Add(new LoadedModuleInfo(fallbackId, fallbackId, fullPath, IsLoaded: false, ErrorMessage: message));
                    recordedEntryIds.Add(fallbackId);
                    if (logger is not null)
                    {
                        LogModuleNoEntryType(logger, fullPath);
                    }
                }

                return;
            }

            foreach (Type moduleType in moduleTypes)
            {
                if (Activator.CreateInstance(moduleType) is not IAppModule module)
                {
                    continue;
                }

                if (disabledIds.Contains(module.Id))
                {
                    if (recordedEntryIds.Add(module.Id))
                    {
                        entries.Add(new LoadedModuleInfo(module.Id, module.Name, fullPath, IsLoaded: false, ErrorMessage: null));
                    }

                    if (logger is not null)
                    {
                        LogModuleDisabled(logger, module.Id);
                    }

                    continue;
                }

                if (!loadedModuleIds.Add(module.Id))
                {
                    continue;
                }

                if (assembly.GetName().Name is { } assemblySimpleName)
                {
                    LoadedModuleAssemblies[assemblySimpleName] = assembly;
                }

                loadedModules.Add(module);
                entries.Add(new LoadedModuleInfo(module.Id, module.Name, fullPath, IsLoaded: true));
                recordedEntryIds.Add(module.Id);

                if (logger is not null)
                {
                    LogModuleLoaded(logger, module.Id, module.Name, fullPath);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            entries.Add(new LoadedModuleInfo(fallbackId, fallbackId, fullPath, IsLoaded: false, ErrorMessage: ex.Message));
            recordedEntryIds.Add(fallbackId);

            if (logger is not null)
            {
                LogModuleLoadFailed(logger, fullPath, ex);
            }
            else
            {
                _ = BootstrapCrashLogger.TryWriteCrashLog(ex);
            }
        }
    }

    private static string ResolveModulePath(string assemblyPath, string modulesDirectory, string baseDirectory)
    {
        if (Path.IsPathRooted(assemblyPath))
        {
            return Path.GetFullPath(assemblyPath);
        }

        string underModules = Path.GetFullPath(Path.Combine(modulesDirectory, assemblyPath));
        if (File.Exists(underModules))
        {
            return underModules;
        }

        string underBase = Path.GetFullPath(Path.Combine(baseDirectory, assemblyPath));
        if (File.Exists(underBase))
        {
            return underBase;
        }

        return underModules;
    }

    private static void EnsureResolvingHook()
    {
        if (Interlocked.CompareExchange(ref _resolvingHookRegistered, 1, 0) == 0)
        {
            AssemblyLoadContext.Default.Resolving += static (_, assemblyName) =>
                assemblyName.Name is not null && LoadedModuleAssemblies.TryGetValue(assemblyName.Name, out Assembly? assembly)
                    ? assembly
                    : null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Loaded module '{ModuleId}' ({ModuleName}) from '{AssemblyPath}'.")]
    private static partial void LogModuleLoaded(ILogger logger, string moduleId, string moduleName, string assemblyPath);

    [LoggerMessage(Level = LogLevel.Information, Message = "Skipped disabled module '{ModuleId}'.")]
    private static partial void LogModuleDisabled(ILogger logger, string moduleId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Module '{ModuleId}' assembly not found at '{AssemblyPath}'.")]
    private static partial void LogModuleFileNotFound(ILogger logger, string moduleId, string assemblyPath);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Module assembly '{AssemblyPath}' contains no IAppModule implementation.")]
    private static partial void LogModuleNoEntryType(ILogger logger, string assemblyPath);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to load module from '{AssemblyPath}'.")]
    private static partial void LogModuleLoadFailed(ILogger logger, string assemblyPath, Exception exception);
}
