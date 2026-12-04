using Microsoft.Win32;
using WpfApp4.Services;

namespace WpfApp4.Modules.Configurator.Services;

/// <summary>The two file dialogs of the designer (import and export of one configuration file).</summary>
public interface IConfigurationFileDialogs
{
    /// <summary>The file to import, or null when the user cancelled.</summary>
    string? ChooseImport();

    /// <summary>Where to export, or null when the user cancelled.</summary>
    string? ChooseExport(string suggestedName);
}

/// <summary>Native dialogs, always through <see cref="FileDialogs.Show"/> so MCP <c>file_dialog</c> can answer them.</summary>
public sealed class ConfigurationFileDialogs : IConfigurationFileDialogs
{
    private readonly ILocalizationService _localization;

    public ConfigurationFileDialogs(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        _localization = localization;
    }

    public string? ChooseImport()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("Configurator_ImportTitle"),
            Filter = _localization.GetString("Configurator_FileFilter"),
            CheckFileExists = true,
        };
        return FileDialogs.Show(dialog) ? dialog.FileName : null;
    }

    public string? ChooseExport(string suggestedName)
    {
        SaveFileDialog dialog = new()
        {
            Title = _localization.GetString("Configurator_ExportTitle"),
            Filter = _localization.GetString("Configurator_FileFilter"),
            DefaultExt = ".json",
            FileName = suggestedName,
            OverwritePrompt = true,
        };
        return FileDialogs.Show(dialog) ? dialog.FileName : null;
    }
}
