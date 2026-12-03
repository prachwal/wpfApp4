namespace WpfApp4.Services;

/// <summary>One parameter of a chip demo. Kind is "Number", "Choice", "Toggle" or "Action" (the values the page uses).</summary>
public sealed record ChipDemoParameterInfo(
    string Key,
    string Label,
    string Kind,
    double Min,
    double Max,
    double Step,
    double Default,
    string? Unit,
    IReadOnlyList<double> ChoiceValues);

public sealed record ChipDemoScenarioInfo(string Id, string Title, string Description);

/// <summary>A demo of the catalog. Family is "Graphics", "Sound" or "Scenario"; Capabilities are the flag names.</summary>
public sealed record ChipDemoInfo(
    string Id,
    string Title,
    string Description,
    string Chip,
    string Group,
    string Family,
    long ClockHz,
    IReadOnlyList<string> Capabilities,
    IReadOnlyList<ChipDemoScenarioInfo> Scenarios,
    IReadOnlyList<ChipDemoParameterInfo> Parameters);

public sealed record ChipDemoCheckInfo(string Name, bool Passed, string Expected, string Actual, string? Detail);

/// <summary>The verdict of a demo run. Status is "Passed", "Failed", "Error" or "Cancelled".</summary>
public sealed record ChipDemoVerdictInfo(
    string DemoId,
    string? ScenarioId,
    string Status,
    int PassedCount,
    int FailedCount,
    double ElapsedMs,
    string? Error,
    IReadOnlyList<ChipDemoCheckInfo> Checks);

public sealed record ChipDemoValueInfo(string Key, double Value);

public sealed record ChipDemoRegisterInfo(string Name, int Offset, string Hex, string? Text);

public sealed record ChipDemoLedInfo(string Name, bool Lit);

public sealed record ChipDemoEventInfo(long Cycle, string Source, string Text);

/// <summary>Summary of a waveform trace (no samples). FrequencyHz is set for analog traces, PeriodCycles for digital ones.</summary>
public sealed record ChipDemoTraceInfo(string Name, double Min, double Max, double Rms, double? FrequencyHz, double? PeriodCycles);

/// <summary>The chip demos page as seen by MCP. State is "Inactive", "Active" or "Running".</summary>
public sealed record ChipDemoStatusInfo(
    string? SelectedId,
    string? ScenarioId,
    string State,
    bool Running,
    string? Error,
    IReadOnlyList<ChipDemoValueInfo> Values,
    IReadOnlyList<ChipDemoRegisterInfo> Registers,
    IReadOnlyList<ChipDemoLedInfo> Leds,
    IReadOnlyList<ChipDemoEventInfo> Events,
    IReadOnlyList<ChipDemoTraceInfo> Traces,
    string? Text,
    ChipDemoVerdictInfo? Verdict);

/// <summary>
/// A picture frame of a demo (ARGB, 0xAARRGGBB per pixel, row by row). Width and Height are the frame size;
/// ResolutionWidth and ResolutionHeight are the mode resolution (equal to the frame size when not stretched);
/// PixelAspect is the width over height of one frame pixel on a 4:3 screen (1 = square).
/// </summary>
public sealed record ChipDemoFrameInfo(int Width, int Height, int ResolutionWidth, int ResolutionHeight, double PixelAspect, long Version, uint[] Argb);

/// <summary>
/// The chip demos page as seen by MCP. Run and Stop return at once: the page does the work on its own
/// thread, so read the outcome with <see cref="GetStatus"/> or <see cref="GetResult"/>.
/// </summary>
public interface IChipDemosController
{
    /// <summary>The demo catalog in page order. Ids, scenario ids and parameter keys are the only values MCP accepts.</summary>
    IReadOnlyList<ChipDemoInfo> Catalog { get; }

    /// <summary>Current state; <paramref name="maxEvents"/> limits the event list (newest last).</summary>
    ChipDemoStatusInfo GetStatus(int maxEvents);

    /// <summary>Selects a demo (and scenario) and runs it. Mode "interactive" keeps it running; "auto" runs its checks once.</summary>
    void Run(string demoId, string? scenarioId, string mode);

    /// <summary>Stops the running demo, if any.</summary>
    void StopRun();

    /// <summary>The last verdict of a demo, or null when it has not run.</summary>
    ChipDemoVerdictInfo? GetResult(string demoId);

    /// <summary>Sets one parameter of a demo; throws when the key is unknown or the value is out of range.</summary>
    void SetParameter(string demoId, string key, double value);

    /// <summary>The current picture frame of a demo, or null when the demo has none.</summary>
    ChipDemoFrameInfo? GetFrame(string demoId);
}
