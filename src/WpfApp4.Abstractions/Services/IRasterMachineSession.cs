namespace WpfApp4.Services;

/// <summary>A selectable model or firmware of a machine.</summary>
public sealed record EmulatorProfileInfo(string Id, string DisplayName);

/// <summary>
/// Thread-safe emulated machine with a bitmap picture and a 6502-style debugger, as hosted by
/// <see cref="ViewModels.RasterMachineViewModel"/>.
/// </summary>
public interface IRasterMachineSession
{
    int FrameWidth { get; }

    int FrameHeight { get; }

    int FramesPerSecond { get; }

    int ClockHz { get; }

    /// <summary>CPU of the selected profile.</summary>
    string CpuArchitecture => "MOS 6502";

    /// <summary>One line register summary for the debugger; null keeps the 6502 layout.</summary>
    string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) => null;

    long TotalCycles { get; }

    bool BreakpointHit { get; }

    IReadOnlyList<EmulatorProfileInfo> Profiles { get; }

    string SelectedProfileId { get; }

    /// <summary>Switches profile and power cycles. False (nothing changed) when it is unknown or lacks a ROM.</summary>
    bool SelectProfile(string profileId);

    /// <summary>Switching on: RAM and screen start from scratch. Breakpoints are kept.</summary>
    void PowerCycle();

    /// <summary>The machine's reset button.</summary>
    void Reset();

    /// <summary>Runs one frame. Returns true when it stopped on a breakpoint.</summary>
    bool StepFrame();

    void StepInstruction();

    /// <summary>Queues keyboard input. Returns false if nothing was accepted.</summary>
    bool TypeText(string text);

    string ReadScreenText();

    /// <summary>Draws the screen into a BGRA buffer when it changed since <paramref name="lastVersion"/>.</summary>
    bool TryRender(ref long lastVersion, Span<uint> bgra);

    IReadOnlyList<CpuRegisterSnapshot> ReadRegisters();

    byte[] ReadMemory(ushort address, int length);

    string DisassembleAt(ushort address, int instructionCount);

    bool ToggleBreakpoint(ushort address);

    void ClearBreakpoints();

    IReadOnlyList<ushort> GetBreakpoints();

    byte[] SaveState();

    /// <exception cref="InvalidDataException">The data is not a usable state; the machine is unchanged.</exception>
    void LoadState(byte[] data);
}
