namespace WpfApp4.Services;

/// <summary>
/// Machine-agnostic snapshot of an active emulator's runtime state, mounted media, and optional text screen readout
/// exposed to the embedded MCP server for automated testing (disks, tapes, CP/M/BASIC verification).
/// </summary>
public sealed record EmulatorRuntimeStatus(
    string MachineId,
    string MachineName,
    bool IsRunning,
    string? MountedDiskPath,
    string? MountedTapePath,
    string? TapeState,
    string? ScreenText);

/// <summary>
/// Machine-agnostic contract implemented by emulator ViewModels (C64, Amstrad CPC, etc.) so the embedded MCP server
/// can insert/eject floppy disks, load/control cassette tapes, type commands, and inspect screen output uniformly.
/// </summary>
public interface IEmulatorRuntimeController
{
    string MachineId { get; }

    EmulatorRuntimeStatus GetStatus();

    bool InsertDisk(string filePath, int driveIndex = 0);

    bool EjectDisk(int driveIndex = 0);

    bool LoadTape(string filePath);

    bool TapeControl(string action);

    bool SendText(string text);

    bool Reset();
}
