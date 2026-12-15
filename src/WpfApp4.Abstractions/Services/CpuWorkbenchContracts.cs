namespace WpfApp4.Services;

public sealed record CpuWorkbenchStatus(
    string Profile, bool Running, string StopReason, uint Pc,
    IReadOnlyList<CpuRegisterSnapshot> Registers, IReadOnlyList<uint> Breakpoints);

/// <summary>Controls the standalone CPU workbench on the UI thread.</summary>
public interface ICpuWorkbenchController
{
    IReadOnlyList<string> Profiles { get; }
    CpuWorkbenchStatus GetStatus();
    void SelectProfile(string profile);
    void Load(uint address, byte[] bytes, uint entry);
    void Reset();
    void StepInstruction();
    void Run();
    void Pause();
    bool ToggleBreakpoint(uint address);
    byte[] ReadMemory(uint address, int length);
}
