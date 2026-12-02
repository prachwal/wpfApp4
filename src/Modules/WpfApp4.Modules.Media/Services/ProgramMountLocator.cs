using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Modules;
using WpfApp4.Services;

namespace WpfApp4.Modules.Media.Services;

/// <summary>A machine that takes a program from the media browser, with the contract it uses.</summary>
public sealed record ProgramMountTarget(IEmulatorRuntimeController Machine, IEmulatorProgramDiskController Disk);

/// <summary>Finds the machine for a program mount.</summary>
public interface IProgramMountLocator
{
    /// <summary>The oldest copy on the start page whose type has the program-disk contract; a new copy is added when there is none. Null when no type has it.</summary>
    ProgramMountTarget? Find();
}

/// <remarks>The start page is resolved when a program is mounted, not when the module is registered.</remarks>
public sealed class ProgramMountLocator(IServiceProvider services) : IProgramMountLocator
{
    private readonly IServiceProvider _services = services ?? throw new ArgumentNullException(nameof(services));

    public ProgramMountTarget? Find()
    {
        if (_services.GetService<MachineInstances>() is not { } machines)
        {
            return null;
        }

        ModuleNavigationDescriptor? type = machines.Available
            .FirstOrDefault(item => typeof(IEmulatorProgramDiskController).IsAssignableFrom(item.ViewModelType));
        if (type is null)
        {
            return null;
        }

        MachineInstance instance = machines.Items
            .Where(item => item.Machine.ViewModelType == type.ViewModelType)
            .MinBy(item => item.Number) ?? machines.Add(type.Id);
        return machines.Open(instance) is IEmulatorRuntimeController runtime && runtime is IEmulatorProgramDiskController disk
            ? new ProgramMountTarget(runtime, disk)
            : null;
    }
}
