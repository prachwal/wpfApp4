using System.IO;
using System.Xml.Linq;
using Xunit;

namespace WpfApp4.Tests;

/// <summary>
/// The serial card returns focus to the screen that takes the keys. Each real view declares that screen, either on the
/// card it hosts or, for the raster views, as the card's own default. This ties the two together.
/// </summary>
public sealed class SerialPortCardFocusTargetTests
{
    private const string TargetAttribute = "ReturnFocusBehavior.TargetAutomationId";
    private const string AutomationIdAttribute = "AutomationProperties.AutomationId";

    [Theory]
    [InlineData("src/Modules/WpfApp4.Modules.Emulator/Views/EmulatorView.xaml")]
    [InlineData("src/Modules/WpfApp4.Modules.Kaypro/Views/KayproView.xaml")]
    [InlineData("src/WpfApp4.Abstractions/Views/RasterMachineView.xaml")]
    public void CardInTheView_TargetsTheScreenThatTakesTheKeys(string viewPath)
    {
        XDocument view = XDocument.Load(FindRepoFile(viewPath));
        XDocument card = XDocument.Load(FindRepoFile("src/WpfApp4.Abstractions/Views/SerialPortCard.xaml"));

        string screen = view.Descendants()
            .First(element => element.Attributes().Any(attribute => attribute.Name.LocalName.EndsWith(".Sink", StringComparison.Ordinal)))
            .Attributes().First(attribute => attribute.Name.LocalName == AutomationIdAttribute).Value;
        string? hostedTarget = view.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "SerialPortCard")?
            .Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == TargetAttribute)?.Value;
        string? cardDefault = card.Root!.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == TargetAttribute)?.Value;

        Assert.Equal(screen, hostedTarget ?? cardDefault);
    }

    [Fact]
    public void RasterMachineScreenTakesKeyboardFocusWhenItBecomesVisible()
    {
        XDocument view = XDocument.Load(FindRepoFile("src/WpfApp4.Abstractions/Views/RasterMachineView.xaml"));
        XElement screen = view.Descendants().Single(element => element.Attributes()
            .Any(attribute => attribute.Name.LocalName == AutomationIdAttribute && attribute.Value == "MachineScreenBorder"));

        XAttribute focusOnVisible = Assert.Single(screen.Attributes(), attribute => attribute.Name.LocalName == "FocusBehavior.FocusOnVisible");
        Assert.Equal("True", focusOnVisible.Value);
    }

    private static string FindRepoFile(string relativePath)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WpfApp4.slnx")))
            {
                return Path.Combine(dir.FullName, relativePath);
            }
        }

        throw new FileNotFoundException("WpfApp4.slnx not found above the test output directory.");
    }
}
