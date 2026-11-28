namespace WpfApp4.Services;

/// <summary>
/// Monitor phosphor / monochrome display filter mode shared across all emulated machines.
/// </summary>
public enum MonitorPhosphorMode
{
    Color = 0,
    Green = 1,
    Amber = 2,
    Monochrome = 3
}

/// <summary>
/// Machine-agnostic contract for capturing PNG screenshots and recording 16-bit mono PCM WAV audio.
/// </summary>
public interface IEmulatorCaptureController
{
    bool IsRecordingWav { get; }

    bool SaveScreenshotToFile(string filePath);

    bool StartWavRecording(string filePath);

    string? StopWavRecording();
}

/// <summary>
/// Machine-agnostic display post-processing options (CRT scanlines, phosphor filter, and temporal frame blending).
/// </summary>
public interface IEmulatorDisplayOptions
{
    bool ShowScanlines { get; set; }

    MonitorPhosphorMode PhosphorMode { get; set; }

    bool EnableFrameBlending { get; set; }
}

/// <summary>
/// Machine-agnostic emulation speed switch (real time or unlimited).
/// </summary>
public interface IEmulatorSpeedController
{
    bool IsUnlimitedSpeed { get; set; }
}

/// <summary>
/// Optional contract for machines with joystick ports, used to drive them remotely (MCP).
/// A remotely set state is held until replaced; pass all <c>false</c> to release.
/// </summary>
public interface IEmulatorJoystickController
{
    IReadOnlyList<int> JoystickPorts { get; }

    bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire);
}

/// <summary>
/// Optional contract for machines whose joystick port is a removable add-on (ZX Spectrum Kempston).
/// Changing the attachment power-cycles the machine, as on real hardware.
/// </summary>
public interface IEmulatorJoystickInterface
{
    string JoystickInterfaceName { get; }

    bool IsJoystickInterfaceAttached { get; set; }
}

/// <summary>
/// Optional contract for machines that accept a removable sound interface (ZX Spectrum 48K Melodik).
/// Changing the attachment power-cycles the machine.
/// </summary>
public interface IEmulatorSoundInterface
{
    string SoundInterfaceName { get; }

    /// <summary>False when the current model cannot take the interface (it has its own sound chip).</summary>
    bool CanAttachSoundInterface { get; }

    bool IsSoundInterfaceAttached { get; set; }
}

/// <summary>
/// Optional contract for machines with a cartridge slot.
/// </summary>
public interface IEmulatorCartridgeController
{
    bool IsCartridgeInserted { get; }

    bool InsertCartridge(string filePath);

    bool EjectCartridge();
}

/// <summary>
/// Machine-agnostic model / ROM profile selection and persistence contract.
/// </summary>
public interface IEmulatorProfileSelector
{
    string SelectedProfileId { get; }

    IReadOnlyList<string> AvailableProfileIds { get; }

    bool SelectProfile(string profileId);
}

/// <summary>
/// Machine-agnostic save state and snapshot persistence contract (F5 QuickSave / F9 QuickLoad + file save/load).
/// </summary>
public interface IEmulatorStateController
{
    string StateFileExtension { get; }

    bool HasQuickSave { get; }

    bool QuickSave();

    bool QuickLoad();

    bool SaveStateToFile(string filePath);

    bool LoadStateFromFile(string filePath);
}

/// <summary>
/// Snapshot of a single CPU register value exposed by <see cref="IEmulatorDebuggerController"/>.
/// </summary>
public readonly record struct CpuRegisterSnapshot(string Name, uint Value, int BitWidth);

/// <summary>
/// Machine-agnostic CPU &amp; RAM live debugger contract (registers, disassembler, memory inspector, stepping, breakpoints).
/// </summary>
public interface IEmulatorDebuggerController
{
    string CpuArchitecture { get; }

    bool IsDebuggerOpen { get; set; }

    IReadOnlyList<CpuRegisterSnapshot> ReadRegisters();

    byte[] ReadMemory(ushort address, int length);

    string DisassembleAt(ushort address, int instructionCount);

    void StepInstruction();

    bool ToggleBreakpoint(ushort address);

    void ClearBreakpoints();

    IReadOnlyList<ushort> GetBreakpoints();
}
