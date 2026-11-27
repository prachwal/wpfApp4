using System.Diagnostics.CodeAnalysis;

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
    string? ScreenText,
    bool IsPoweredOn = true);

/// <summary>
/// Machine-agnostic contract implemented by emulator ViewModels (C64, Amstrad CPC, MSX, etc.) so the UI
/// and the embedded MCP server can control power (ON/OFF), execution (Start/Stop), reset, mounted media,
/// text input, and screen readout uniformly across every emulated machine.
/// </summary>
public interface IEmulatorRuntimeController
{
    string MachineId { get; }

    bool IsPoweredOn { get; }

    bool IsRunning { get; }

    EmulatorRuntimeStatus GetStatus();

    bool PowerOn();

    bool PowerOff();

    bool Start();

    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Standard Start/Stop machine execution contract in C#.")]
    bool Stop();

    bool InsertDisk(string filePath, int driveIndex = 0);

    bool EjectDisk(int driveIndex = 0);

    bool LoadTape(string filePath);

    bool TapeControl(string action);

    bool SendText(string text);

    bool Reset();
}
