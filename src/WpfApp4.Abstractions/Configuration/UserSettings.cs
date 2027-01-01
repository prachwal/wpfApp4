using System.Diagnostics.CodeAnalysis;
using WpfApp4.Services;

namespace WpfApp4.Configuration;

/// <summary>A saved start page machine; <see cref="Number"/> tells copies of one machine apart.</summary>
/// <param name="Expansions">Comma separated ids of the copy's own attached devices (see IEmulatorCopyExpansions), or null.</param>
/// <param name="FirstUseDone">True once the copy was first opened and its default media was offered (see IEmulatorFirstUseMedia). Saved copies default to true.</param>
/// <param name="Configuration">The copy's board configuration as compact JSON (see IEmulatorConfigurationController), or null.</param>
public sealed record MachineSetting(string ModuleId, int Number, string? ProfileId = null, string? Expansions = null, bool FirstUseDone = true, string? Configuration = null);

/// <summary>The picture options of one machine copy (see <see cref="IEmulatorDisplayOptions"/>), saved under its copy key.</summary>
public sealed record MachineDisplaySetting(
    bool ShowScanlines,
    bool EnableFrameBlending,
    MonitorPhosphorMode PhosphorMode,
    int CrtStrength,
    int ColorBleed,
    int Saturation,
    MonitorScalingMode ScalingMode = MonitorScalingMode.Fit,
    int PhosphorDecay = 0,
    int CrtCurvature = 0,
    int CrtGlow = 0);

/// <summary>Local firmware paths for one machine copy, keyed by its machine key in <see cref="UserSettings.MachineFirmwares"/>.</summary>
public sealed record MachineFirmwareSetting(
    string? MainRomPath = null,
    string? ExtensionRomPath = null,
    string? Page0Path = null,
    string? Page1Path = null,
    string? Page2Path = null,
    string? Page3Path = null,
    bool UseDiagnosticFirmware = false,
    string? Disk2P5Path = null,
      string? Disk2P6Path = null,
    string? SuperSerialRomPath = null,
    string? SilentypeRomPath = null,
    string? ParallelPrinterRomPath = null,
    string? MemoryExpansionRomPath = null,
    string? ClockRomPath = null,
    string? EightyColumnRomPath = null,
    string? GrapplerPlusRomPath = null,
    string? MouseRomPath = null);

public sealed record UserSettings
{
    public const int MinAutoSaveSeconds = 5;

    public const int MaxAutoSaveSeconds = 300;

    public AppTheme Theme { get; init; } = AppTheme.System;

    public bool ShowStatusBar { get; init; } = true;

    public bool ConfirmBeforeExit { get; init; }

    public bool MinimizeToTray { get; set; }

    public int AutoSaveIntervalSeconds { get; init; } = 30;

    public string Language { get; init; } = "pl-PL";

    public WindowPlacementSettings? WindowPlacement { get; init; }

    public bool IsNavigationPaneOpen { get; set; } = true;

    public string AudioDeviceId { get; init; } = IAudioDeviceService.DefaultDeviceId;

    public string AudioInputDeviceId { get; init; } = IAudioDeviceService.DefaultDeviceId;

    public int AudioVolumePercent { get; init; } = 80;

    public bool AudioMuted { get; init; }

    public AudioOutputChannelMode AudioOutputChannelMode { get; init; } = AudioOutputChannelMode.Both;

    public AudioInputChannelMode AudioInputChannelMode { get; init; } = AudioInputChannelMode.MonoMix;

    public AudioInputSource AudioInputSource { get; init; } = AudioInputSource.HostInput;

    public int AudioInputVolumePercent { get; init; } = 100;

    public int AudioOutputSampleRate { get; init; } = 44_100;

    public int AudioOutputBufferMs { get; init; } = 20;

    public int AudioInputSampleRate { get; init; } = 44_100;

    public int AudioInputBitsPerSample { get; init; } = 16;

    public string ControllerProfileId { get; init; } = "xbox";

    public int ControllerSlotIndex { get; init; }

    public int ControllerDeadzonePercent { get; init; } = 12;

    public string ControllerTargetProfileId { get; init; } = "joystick-1btn";

    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings dictionary.")]
    public Dictionary<string, string> ControllerMappings { get; set; } = new(StringComparer.Ordinal);

    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings dictionary.")]
    public Dictionary<string, Dictionary<string, string>> ControllerTargetMappings { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Per-machine ("c64", "nes") or global ("*") physical XInput slot assignments per emulator port (SlotIndex -1 = unassigned).</summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings dictionary.")]
    public Dictionary<string, List<GamepadPortAssignment>> ControllerPortAssignments { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings dictionary.")]
    public Dictionary<string, string> MachineProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The machines on the start page.</summary>
    [SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "JSON-serializable user settings collection.")]
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings collection.")]
    public List<MachineSetting> Machines { get; set; } = [];

    /// <summary>Picture options per machine copy, keyed by its copy key ("c64", "c64-2"); an entry is removed with its copy.</summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings dictionary.")]
    public Dictionary<string, MachineDisplaySetting> MachineDisplays { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Firmware file paths per machine copy; the files remain local and are never copied into the repository.</summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings dictionary.")]
    public Dictionary<string, MachineFirmwareSetting> MachineFirmwares { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "JSON-serializable user settings collection.")]
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings collection.")]
    public List<RecentFileEntry> RecentFiles { get; set; } = [];

    /// <summary>The chip demo selected on the Chip demos page (its id).</summary>
    public string? ChipDemoSelected { get; init; }

    /// <summary>The scenario chosen per chip demo (demo id to scenario id).</summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings dictionary.")]
    public Dictionary<string, string> ChipDemoScenarios { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Parameter values per chip demo (demo id to key to value). Actions are not stored.</summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "JSON-serializable user settings dictionary.")]
    public Dictionary<string, Dictionary<string, double>> ChipDemoParameters { get; set; } = new(StringComparer.Ordinal);

    public static UserSettings Default { get; } = new();

    public static UserSettings CreateDefault(AppTheme defaultTheme) => new()
    {
        Theme = defaultTheme
    };

    public bool Equals(UserSettings? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return Theme == other.Theme
            && ShowStatusBar == other.ShowStatusBar
            && ConfirmBeforeExit == other.ConfirmBeforeExit
            && MinimizeToTray == other.MinimizeToTray
            && AutoSaveIntervalSeconds == other.AutoSaveIntervalSeconds
            && string.Equals(Language, other.Language, StringComparison.Ordinal)
            && Equals(WindowPlacement, other.WindowPlacement)
            && IsNavigationPaneOpen == other.IsNavigationPaneOpen
            && string.Equals(AudioDeviceId, other.AudioDeviceId, StringComparison.Ordinal)
            && string.Equals(AudioInputDeviceId, other.AudioInputDeviceId, StringComparison.Ordinal)
            && AudioVolumePercent == other.AudioVolumePercent
            && AudioMuted == other.AudioMuted
            && AudioOutputChannelMode == other.AudioOutputChannelMode
            && AudioInputChannelMode == other.AudioInputChannelMode
            && AudioInputSource == other.AudioInputSource
            && AudioInputVolumePercent == other.AudioInputVolumePercent
            && AudioOutputSampleRate == other.AudioOutputSampleRate
            && AudioOutputBufferMs == other.AudioOutputBufferMs
            && AudioInputSampleRate == other.AudioInputSampleRate
            && AudioInputBitsPerSample == other.AudioInputBitsPerSample
            && string.Equals(ControllerProfileId, other.ControllerProfileId, StringComparison.Ordinal)
            && ControllerSlotIndex == other.ControllerSlotIndex
            && ControllerDeadzonePercent == other.ControllerDeadzonePercent
            && string.Equals(ControllerTargetProfileId, other.ControllerTargetProfileId, StringComparison.Ordinal)
            && DictionariesEqual(ControllerMappings, other.ControllerMappings)
            && NestedDictionariesEqual(ControllerTargetMappings, other.ControllerTargetMappings)
            && PortAssignmentsEqual(ControllerPortAssignments, other.ControllerPortAssignments)
            && DictionariesEqual(MachineProfiles, other.MachineProfiles)
            && Machines.SequenceEqual(other.Machines)
            && MachineDisplays.Count == other.MachineDisplays.Count
            && MachineDisplays.All(pair => other.MachineDisplays.TryGetValue(pair.Key, out MachineDisplaySetting? value) && pair.Value == value)
            && MachineFirmwares.Count == other.MachineFirmwares.Count
            && MachineFirmwares.All(pair => other.MachineFirmwares.TryGetValue(pair.Key, out MachineFirmwareSetting? value) && pair.Value == value)
            && RecentFiles.SequenceEqual(other.RecentFiles)
            && string.Equals(ChipDemoSelected, other.ChipDemoSelected, StringComparison.Ordinal)
            && DictionariesEqual(ChipDemoScenarios, other.ChipDemoScenarios)
            && ChipDemoParametersEqual(ChipDemoParameters, other.ChipDemoParameters);
    }

    private static bool NestedDictionariesEqual(
        Dictionary<string, Dictionary<string, string>> a,
        Dictionary<string, Dictionary<string, string>> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach ((string key, Dictionary<string, string> value) in a)
        {
            if (!b.TryGetValue(key, out Dictionary<string, string>? otherValue) || !DictionariesEqual(value, otherValue))
            {
                return false;
            }
        }

        return true;
    }

    private static bool PortAssignmentsEqual(
        Dictionary<string, List<GamepadPortAssignment>> a,
        Dictionary<string, List<GamepadPortAssignment>> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach ((string key, List<GamepadPortAssignment> value) in a)
        {
            if (!b.TryGetValue(key, out List<GamepadPortAssignment>? otherValue) || !value.SequenceEqual(otherValue))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ChipDemoParametersEqual(Dictionary<string, Dictionary<string, double>> a, Dictionary<string, Dictionary<string, double>> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach ((string key, Dictionary<string, double> values) in a)
        {
            if (!b.TryGetValue(key, out Dictionary<string, double>? other) || other.Count != values.Count)
            {
                return false;
            }

            foreach ((string name, double value) in values)
            {
                if (!other.TryGetValue(name, out double otherValue) || otherValue != value)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool DictionariesEqual(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach ((string key, string value) in a)
        {
            if (!b.TryGetValue(key, out string? otherValue) || !string.Equals(value, otherValue, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Theme);
        hash.Add(ShowStatusBar);
        hash.Add(ConfirmBeforeExit);
        hash.Add(MinimizeToTray);
        hash.Add(AutoSaveIntervalSeconds);
        hash.Add(Language, StringComparer.Ordinal);
        hash.Add(WindowPlacement);
        hash.Add(IsNavigationPaneOpen);
        hash.Add(AudioDeviceId, StringComparer.Ordinal);
        hash.Add(AudioInputDeviceId, StringComparer.Ordinal);
        hash.Add(AudioVolumePercent);
        hash.Add(AudioMuted);
        hash.Add(AudioOutputChannelMode);
        hash.Add(AudioInputChannelMode);
        hash.Add(AudioInputSource);
        hash.Add(AudioInputVolumePercent);
        hash.Add(AudioOutputSampleRate);
        hash.Add(AudioOutputBufferMs);
        hash.Add(AudioInputSampleRate);
        hash.Add(AudioInputBitsPerSample);
        hash.Add(ControllerProfileId, StringComparer.Ordinal);
        hash.Add(ControllerSlotIndex);
        hash.Add(ControllerDeadzonePercent);
        hash.Add(ControllerTargetProfileId, StringComparer.Ordinal);
        hash.Add(ControllerMappings.Count);
        hash.Add(ControllerTargetMappings.Count);
        hash.Add(ControllerPortAssignments.Count);
        hash.Add(MachineProfiles.Count);
        hash.Add(Machines.Count);
        hash.Add(MachineDisplays.Count);
        hash.Add(MachineFirmwares.Count);
        hash.Add(ChipDemoSelected, StringComparer.Ordinal);
        hash.Add(ChipDemoScenarios.Count);
        hash.Add(ChipDemoParameters.Count);

        foreach (RecentFileEntry entry in RecentFiles)
        {
            hash.Add(entry);
        }

        return hash.ToHashCode();
    }
}
