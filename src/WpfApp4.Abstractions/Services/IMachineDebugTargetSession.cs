using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Services;

/// <summary>One CPU target exposed by a machine debugger.</summary>
public sealed record MachineDebugTarget(string Id, string DisplayName);

/// <summary>Optional extension for a machine debugger that can switch between multiple CPUs.</summary>
public interface IMachineDebugTargetSession : IMachineDebugSession
{
    IReadOnlyList<MachineDebugTarget> DebugTargets { get; }

    string SelectedDebugTargetId { get; }

    uint SelectedMaximumDebugAddress { get; }

    bool SelectDebugTarget(string id);
}
