using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Services;

public static class ConfigurationSummary
{
    public static string Describe(IEmulatorConfigurationController controller, ILocalizationService localization)
    {
        var configuration = controller.ActiveConfiguration ?? controller.Configuration;
        var board = controller.Catalog.Board(configuration.BoardKey);
        List<string> lines = [localization.GetString("Configurator_Board") + ": " + (board?.DisplayName ?? configuration.BoardKey)];
        foreach (var parameter in board?.ParameterList ?? [])
        {
            string value = configuration.Parameter(parameter.Key, parameter.Default) ?? parameter.Default;
            string label = parameter.Kind == ParameterKind.RomSet
                ? board!.RomSetList.FirstOrDefault(set => set.Id == value)?.Label ?? value
                : parameter.Options.FirstOrDefault(option => option.Value == value)?.Label ?? value;
            lines.Add(localization.GetString(parameter.Label) + ": " + localization.GetString(label));
        }
        return string.Join(Environment.NewLine, lines);
    }
}
