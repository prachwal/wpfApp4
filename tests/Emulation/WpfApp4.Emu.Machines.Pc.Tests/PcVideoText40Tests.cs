using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Tryb tekstowy 40×25 (np. ADPLAY88) i 80×25: komórka VRAM jest powielona w dwóch kolumnach siatki (wyświetlacz rozciąga glif),
/// rząd ma 40 komórek. Źródło: wpf-app test/Emulation/WpfApp.Emu.Tests/Machines/PcVideoText40Tests.cs (przeniesione),
/// bit 0 rejestru 3D8h = 80 kolumn (IBM CGA Technical Reference).
/// </summary>
public sealed class PcVideoText40Tests
{
    private static (PcBus Bus, PcVideo Video) Build()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        var built = PcMachine.Create(new WpfApp4.Emu.Runtime.Profiles.MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []), bios);
        return ((PcBus)built.Machine.Bus, (PcVideo)built.Devices["video"]);
    }

    [Fact]
    public void Text40_ShouldStretchCellsAcrossTwoColumns()
    {
        var video = new PcVideo();
        video.SetCgaMode(0x28);
        video.Write(2 * 40, (byte)'A');          // rząd 1, kolumna 0
        video.Write(2 * 40 + 2, 0xDB);           // rząd 1, kolumna 1: blok jest powielany
        var cells = new byte[PcVideo.Columns * PcVideo.Rows];
        video.CopyFrameTo(cells, new ushort[cells.Length]);
        cells[80].Should().Be((byte)'A');
        cells[81].Should().Be((byte)'A');
        ((IPcGraphicsDisplay)video).IsWideText.Should().BeTrue();
        cells[82].Should().Be(0xDB);
        cells[83].Should().Be(0xDB);
    }

    [Fact]
    public void Text40_ThroughThePorts_ShouldUseTheSameStretchedCells()
    {
        var (bus, video) = Build();
        bus.Out(0x3D8, 0x28);                    // 40 kolumn, wideo włączone
        bus.Write(0xB8000 + 2 * 40, (byte)'A');   // rząd 1, kolumna 0 w siatce 40
        var cells = new byte[PcVideo.Columns * PcVideo.Rows];
        video.CopyFrameTo(cells, new ushort[cells.Length]);
        cells[80].Should().Be((byte)'A');
        cells[81].Should().Be((byte)'A');
        ((IPcGraphicsDisplay)video).IsWideText.Should().BeTrue();
    }

    [Fact]
    public void Text80_ShouldMapEachCellToOneColumnWithoutStretching()
    {
        var (bus, video) = Build();
        bus.Out(0x3D8, 0x29);                    // 80 kolumn, wideo włączone (BIOS: 29h)
        bus.Write(0xB8000 + 2 * 80, (byte)'B');   // rząd 1, kolumna 0
        bus.Write(0xB8000 + 2 * 81, (byte)'C');   // rząd 1, kolumna 1
        bus.Write(0xB8000 + 2 * 81 + 1, 0x1E);    // bajt atrybutu komórki 81
        var cells = new byte[PcVideo.Columns * PcVideo.Rows];
        var attributes = new ushort[cells.Length];
        video.CopyFrameTo(cells, attributes);
        cells[80].Should().Be((byte)'B');
        cells[81].Should().Be((byte)'C');
        cells[82].Should().Be((byte)' ');
        attributes[81].Should().Be(0x1E);
        ((IPcGraphicsDisplay)video).IsWideText.Should().BeFalse();
    }
}
