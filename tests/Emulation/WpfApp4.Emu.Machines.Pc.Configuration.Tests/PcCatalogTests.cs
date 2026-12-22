using System.Text.RegularExpressions;
using System.Xml.Linq;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Configuration.Tests;

/// <summary>Katalog PC: zgodność płyt i kart z tabelą wpf-app, zworki, klucze resx i identyfikatory. Bez CPU i ROM-ów.</summary>
public sealed class PcCatalogTests
{
    /// <summary>
    /// Oczekiwane karty na płycie: wyliczone z tabeli wykluczeń wpf-app (<c>ComponentCatalog.cs:143-176</c>) i pól <c>Boards</c> (pusta lista = każda płyta).
    /// Kolejność jak w katalogu.
    /// </summary>
    private static readonly Dictionary<string, string[]> ExpectedCompatibility = new(StringComparer.Ordinal)
    {
        ["ibm-pc-5150"] = ["coprocessor", "virtmouse", "cassette", "exacttiming", "cga", "mda", "hercules", "ega", "vga", "adlib", "sb", "fdc", "fdc-at", "fdc-gladisk", "hdc", "serial", "parallel", "multiio"],
        ["ibm-pc-5160"] = ["coprocessor", "virtmouse", "cassette", "exacttiming", "cga", "mda", "hercules", "ega", "vga", "adlib", "sb", "fdc", "fdc-at", "fdc-gladisk", "hdc", "serial", "parallel", "multiio"],
        ["ibm-pc-5170"] = ["coprocessor", "ps2mouse", "virtmouse", "cassette", "exacttiming", "cga", "mda", "hercules", "ega", "vga", "adlib", "sb", "sb16", "fdc-at", "fdc-hdc-at", "serial", "parallel", "multiio", "ne2000"],
        ["generic-pc-386"] = ["coprocessor", "ps2mouse", "virtmouse", "cassette", "exacttiming", "cga", "ega", "vga", "adlib", "sb", "sb16", "fdc-hdc-at", "serial", "parallel", "multiio", "ne2000"],
        ["generic-pc-486"] = ["coprocessor", "ps2mouse", "virtmouse", "cassette", "exacttiming", "cga", "ega", "vga", "adlib", "sb", "sb16", "fdc-hdc-at", "serial", "parallel", "multiio", "ne2000"],
        ["ibm-ps2-25"] = ["coprocessor", "virtmouse", "adlib", "sb", "mcga", "planar-fdc", "planar-hdc", "planar-serial", "planar-parallel"],
        ["ibm-ps2-30"] = ["coprocessor", "virtmouse", "adlib", "sb", "mcga", "planar-fdc", "planar-hdc", "planar-serial", "planar-parallel"],
        ["ibm-ps2-30-286"] = ["coprocessor", "virtmouse", "adlib", "sb", "sb16", "ne2000", "planar-vga", "planar-fdc-144", "planar-hdc-at", "planar-serial", "planar-parallel"],
        ["ibm-ps2-50"] = ["coprocessor", "virtmouse", "planar-vga", "planar-fdc-144", "planar-hdc-at", "planar-serial", "planar-parallel"],
        ["ibm-ps2-60"] = ["coprocessor", "virtmouse", "planar-vga", "planar-fdc-144", "planar-hdc-at", "planar-serial", "planar-parallel"],
    };

    private static readonly Regex KebabCase = new("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant);

    [Fact]
    public void CompatibleWith_MatchesWpfAppExclusionTable()
    {
        Assert.Equal(PcBoards.All.Select(board => board.Key).Order(StringComparer.Ordinal), ExpectedCompatibility.Keys.Order(StringComparer.Ordinal));

        foreach (var (board, expected) in ExpectedCompatibility)
        {
            var catalog = PcCatalogs.All.First(item => item.Boards.Any(candidate => candidate.Key == board));

            Assert.Equal(expected, catalog.CompatibleWith(board).Select(card => card.Id));
        }
    }

    [Fact]
    public void EveryJumperDefaultIsOneOfItsOptions()
    {
        foreach (var card in PcCards.All)
        {
            foreach (var jumper in card.JumperList)
            {
                Assert.Contains(jumper.Default, jumper.Options.Select(option => option.Value));
            }
        }
    }

    [Fact]
    public void TextKeysExistInBothResx()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var catalog in PcCatalogs.All)
        {
            foreach (var card in catalog.Components)
            {
                keys.Add(card.Caption);
                keys.Add(card.Description);
                foreach (var jumper in card.JumperList) keys.Add(jumper.Label);
            }
            foreach (var attachment in catalog.Attachments)
            {
                keys.Add(attachment.Caption);
                keys.Add(attachment.Description);
            }
            foreach (var board in catalog.Boards)
            {
                foreach (var parameter in board.ParameterList)
                {
                    keys.Add(parameter.Label);
                    if (parameter.Help is { } help) keys.Add(help);
                    if (parameter.Kind is not (ParameterKind.Ram or ParameterKind.Clock))
                        foreach (var option in parameter.Options) keys.Add(option.Label);
                }
            }
        }

        string resources = Path.Combine(FindRepository(), "src", "WpfApp4", "Resources");
        foreach (string file in new[] { "Strings.resx", "Strings.pl.resx" })
        {
            HashSet<string> defined = XDocument.Load(Path.Combine(resources, file)).Descendants("data")
                .Select(data => (string?)data.Attribute("name")).OfType<string>().ToHashSet(StringComparer.Ordinal);
            Assert.Empty(keys.Where(key => !defined.Contains(key)).Select(key => $"{file}: {key}"));
        }
    }

    [Fact]
    public void IdsAreKebabCase()
    {
        var ids = PcCards.All.Select(card => card.Id)
            .Concat(PcAttachments.All.Select(attachment => attachment.Id))
            .Concat(PcBoards.All.Select(board => board.Key));

        Assert.All(ids, id => Assert.Matches(KebabCase, id));
    }

    [Fact]
    public void Ne2000OnlyOnIsa16Boards()
    {
        var boards = PcBoards.All.ToDictionary(board => board.Key, StringComparer.Ordinal);
        var ne2000 = PcCards.Ne2000;

        Assert.NotEmpty(ne2000.Boards);
        foreach (var key in ne2000.Boards)
        {
            Assert.Contains(boards[key].Slots, slot => slot.Bus == SlotBus.Isa16);
        }
    }

    private static string FindRepository()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WpfApp4.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new FileNotFoundException("WpfApp4.slnx not found above the test output directory.");
    }
}
