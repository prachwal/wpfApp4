using System.IO;
using System.IO.Packaging;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using WpfApp4.Modules;
using WpfApp4.Views;
using Xunit;

namespace WpfApp4.Tests;

/// <summary>
/// Every machine module's badge override XAML must load through the same path the app uses
/// (pack URI + LoadComponent), so the "Add machine" dialog never falls back for those machines.
/// </summary>
public sealed class MachineBadgeTests
{
    public static TheoryData<string, string> BadgeOverrides()
    {
        TheoryData<string, string> data = new();
        foreach ((string assembly, string path) in DiscoverBadgeOverrides())
        {
            data.Add(assembly, path);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(BadgeOverrides))]
    public void BadgeOverride_LoadsViaPackUri(string assemblyName, string componentPath)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                _ = PackUriHelper.UriSchemePack;
                Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "Modules", assemblyName, $"{assemblyName}.dll"));
                object badge = Application.LoadComponent(
                    new Uri($"/{assemblyName};component/{componentPath}", UriKind.Relative));
                _ = Assert.IsAssignableFrom<FrameworkElement>(badge);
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
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>Regression: the app stores BadgeOverride as an absolute pack URI string, and
    /// MachineBadgeView must normalize it to the relative form LoadComponent requires.</summary>
    [Theory]
    [MemberData(nameof(BadgeOverrides))]
    public void MachineBadgeView_RendersAbsoluteOverride(string assemblyName, string componentPath)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                _ = PackUriHelper.UriSchemePack;
                Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "Modules", assemblyName, $"{assemblyName}.dll"));
                MachinePresentation presentation = new(
                    "probe", "Nav_Probe", 1, "\uE7FC", "X", "#000000",
                    BadgeOverride: $"pack://application:,,,/{assemblyName};component/{componentPath}");
                MachineBadgeView view = new() { Presentation = presentation };
                Border root = Assert.IsType<Border>(view.Content);
                _ = Assert.IsAssignableFrom<UIElement>(root.Child);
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
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static List<(string Assembly, string Path)> DiscoverBadgeOverrides()
    {
        List<(string, string)> overrides = [];
        StringBuilder diagnostics = new();
        string modulesRoot = Path.Combine(AppContext.BaseDirectory, "Modules");
        if (!Directory.Exists(modulesRoot))
        {
            throw new FileNotFoundException($"Modules root not found: {modulesRoot}");
        }

        foreach (string dll in Directory.EnumerateFiles(modulesRoot, "WpfApp4.Modules.*.dll", SearchOption.AllDirectories))
        {
            Assembly assembly = Assembly.LoadFrom(dll);
            Type[] types;
            List<string?> loaderErrors = [];
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                loaderErrors.AddRange(exception.LoaderExceptions.Select(e => e?.Message));
                types = exception.Types.Where(t => t is not null).Select(t => t!).ToArray();
            }

            foreach (Type type in types)
            {
                if (type.IsAbstract || !typeof(MachineModuleBase).IsAssignableFrom(type))
                {
                    continue;
                }

                MachineModuleBase module = (MachineModuleBase)Activator.CreateInstance(type)!;
                string? badge = module.Presentation.BadgeOverride;
                if (badge is not null)
                {
                    const string marker = ";component/";
                    int start = badge.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
                    overrides.Add((assembly.GetName().Name!, badge[start..]));
                }
            }

            diagnostics.Append(Path.GetFileName(dll))
                .Append(": ").Append(types.Length).Append(" types, ")
                .Append(loaderErrors.Count).AppendLine(" load errors");
        }

        if (overrides.Count == 0)
        {
            throw new InvalidOperationException(
                $"No badge overrides discovered under {modulesRoot}.\n{diagnostics}");
        }

        return overrides;
    }
}
