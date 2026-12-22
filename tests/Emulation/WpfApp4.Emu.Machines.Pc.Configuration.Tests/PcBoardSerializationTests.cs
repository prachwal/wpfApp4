using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Configuration.Tests;

public sealed class PcBoardSerializationTests
{
    [Fact]
    public void AllBoards_RoundTripWithParametersAndTiming()
    {
        foreach (var board in PcBoards.All)
        {
            var json = BoardCatalog.SerializeBoard(board);
            var parsed = BoardCatalog.ParseBoard(json);
            Assert.Equal(board.Key, parsed.Key);
            Assert.Equal(board.ParameterList.Count, parsed.ParameterList.Count);
            Assert.Equal(json, BoardCatalog.SerializeBoard(parsed));
        }
    }

    [Fact]
    public void Embedded5150Board_IsLoadedIntoCatalogAndValidated()
    {
        using var stream = typeof(PcBoards).Assembly.GetManifestResourceStream("board.ibm-pc-5150");
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream);
        var parsed = BoardCatalog.ParseBoard(reader.ReadToEnd());
        Assert.Equal(BoardCatalog.SerializeBoard(parsed), BoardCatalog.SerializeBoard(PcBoards.Ibm5150));
        Assert.Same(PcBoards.Ibm5150, PcCatalogs.Xt.Board(PcBoards.Ibm5150Key));
        var config = new MachineConfiguration("test", "Test", PcBoards.Ibm5150Key, [],
            Parameters: new Dictionary<string, string> { ["cpu"] = "invalid" });
        var issue = Assert.Single(new ConfigurationValidator(PcCatalogs.Xt).Validate(config).Issues);
        Assert.Equal("parameter-value", issue.Code);
        Assert.Equal("cpu", issue.ParameterKey);
    }
}
