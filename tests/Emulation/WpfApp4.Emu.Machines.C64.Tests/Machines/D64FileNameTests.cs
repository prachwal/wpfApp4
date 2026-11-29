using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.C64.Tests.Machines;

public sealed class D64FileNameTests
{
    [Fact]
    public void NamesWithDots_StayDistinct_AndAPrgHostFileLosesItsExtension()
    {
        var image = D64Image.CreateBlank();
        image.WriteFile("PROG.1", [0x01, 0x08, 1]);
        image.WriteFile("PROG.2", [0x01, 0x08, 2]);

        Assert.Equal(["PROG.1", "PROG.2"], image.DirectoryEntries().Select(e => System.Text.Encoding.ASCII.GetString(e.Name)));
        Assert.Equal("DEMO", System.Text.Encoding.ASCII.GetString(D64Image.FromPrg("demo.prg", [0x01, 0x08, 0]).DirectoryEntries()[0].Name));
    }
}
