using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Emu.ChipDemos;
using WpfApp4.Services;

namespace WpfApp4.Modules.ChipDemos.ViewModels;

/// <summary>One row of the demo list: the engine demo, its last verdict and what its page sections show.</summary>
public sealed partial class ChipDemoItemViewModel(ChipDemo demo, ILocalizationService localization) : ObservableObject
{
    public ChipDemo Demo { get; } = demo;

    public string Id => Demo.Id;

    public string Title => Demo.Title;

    public string Description => Demo.Description;

    public string Chip => Demo.Chip;

    /// <summary>The group of the list (the platform or the chip family), as the engine names it.</summary>
    public string Group => Demo.Group;

    public string ClockText => localization.Format("ChipDemos_Clock", Demo.ClockHz.ToString("N0", CultureInfo.CurrentCulture));

    public bool HasScenarios => Demo.Scenarios.Count > 0;

    public bool HasParameters => Demo.Parameters.Count > 0;

    public bool HasRegisters => Demo.Capabilities.HasFlag(DemoCapabilities.Registers);

    public bool HasEvents => Demo.Capabilities.HasFlag(DemoCapabilities.Events);

    public bool HasLeds => Demo.Capabilities.HasFlag(DemoCapabilities.Leds);

    public bool HasWaveform => Demo.Capabilities.HasFlag(DemoCapabilities.Waveform);

    /// <summary>The last verdict of this demo (kept until a run of another scenario replaces it).</summary>
    [ObservableProperty]
    private DemoVerdict? _lastVerdict;

    public bool HasVerdict => LastVerdict is not null;

    public string StatusGlyph => LastVerdict?.Status switch
    {
        VerdictStatus.Passed => "✓",
        VerdictStatus.Failed or VerdictStatus.Error => "✗",
        _ => "·",
    };

    public string VerdictText => LastVerdict switch
    {
        null => localization.GetString("ChipDemos_NotRun"),
        { Status: VerdictStatus.Passed } verdict => localization.Format("ChipDemos_Passed", verdict.PassedCount, verdict.Checks.Count, Milliseconds(verdict)),
        { Status: VerdictStatus.Failed } verdict => localization.Format("ChipDemos_Failed", verdict.FailedCount, verdict.Checks.Count, Milliseconds(verdict)),
        { Status: VerdictStatus.Error } verdict => localization.Format("ChipDemos_Error", verdict.Error ?? string.Empty),
        { Status: VerdictStatus.Cancelled } => localization.GetString("ChipDemos_Cancelled"),
        _ => localization.GetString("ChipDemos_Running"),
    };

    /// <summary>Refreshes the verdict texts; the list and the result section bind to them.</summary>
    partial void OnLastVerdictChanged(DemoVerdict? value)
    {
        OnPropertyChanged(nameof(HasVerdict));
        OnPropertyChanged(nameof(StatusGlyph));
        OnPropertyChanged(nameof(VerdictText));
    }

    /// <summary>The clock text depends on parameters (for example the region), so the page refreshes it after a change.</summary>
    public void NotifyClockChanged() => OnPropertyChanged(nameof(ClockText));

    private static string Milliseconds(DemoVerdict verdict) => verdict.ElapsedMs.ToString("0", CultureInfo.CurrentCulture);
}
