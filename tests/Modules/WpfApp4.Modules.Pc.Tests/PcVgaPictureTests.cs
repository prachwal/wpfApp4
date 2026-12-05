using System.IO;
using System.Reflection;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.RasterDisplay.Glyphs;
using Xunit;
using static WpfApp4.Modules.Pc.Tests.PcVgaPerformanceBenchmarkTests;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>VGA picture height per mode, rows of 480/350-line modes shown 1:1, and the snapshot that lets TryRender draw outside the emulation lock.</summary>
public sealed class PcVgaPictureTests : IDisposable
{
    private const int Width = PcEmulatorSession.ScreenWidth;
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-vga-picture").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static VgaAdapter Vga(Mode mode)
    {
        VgaAdapter vga = new();
        SetMode(vga, mode);
        return vga;
    }

    [Theory]
    [InlineData(Mode.Text03, 400)]
    [InlineData(Mode.Vga13, 400)]
    [InlineData(Mode.Vga12, 480)]
    [InlineData(Mode.Vga10, 350)]
    public void PictureHeight_FollowsTheDisplayedLines(Mode mode, int lines)
    {
        VgaAdapter vga = Vga(mode);

        Assert.Equal(640, vga.PictureWidth);
        Assert.Equal(lines, vga.PictureHeight);
    }

    [Theory]
    [InlineData(Mode.Vga12, 1)]
    [InlineData(Mode.Vga10, 1)]
    [InlineData(Mode.Vga13, 2)]
    public void EverySourceRow_IsShownTheSameNumberOfTimes(Mode mode, int times)
    {
        VgaAdapter vga = Vga(mode);
        int rows = vga.GraphicsHeight;
        int height = vga.PictureHeight;
        uint[] bgra = new uint[Width * height];
        int[] seen = new int[rows];
        if (mode == Mode.Vga13)
        {
            // Chain-4: one byte per pixel; pixel 0 of row r gets colour (r & 0xFF) + 1 and the default DAC tells the values apart.
            for (int r = 0; r < rows; r++) vga.WriteMemory((uint)(0xA0000 + (r * 320)), (byte)(r + 1));
            uint[] dac = new uint[VgaAdapter.DacEntries];
            vga.CopyDacPaletteTo(dac);
            new PcFrameRenderer(BuiltInRetroFont.Instance).Render(vga, monochrome: false, bgra);
            for (int y = 0; y < height; y++)
            {
                int index = Array.IndexOf(dac, bgra[y * Width], 1);
                Assert.InRange(index, 1, rows);
                seen[index - 1]++;
                Assert.Equal(bgra[y * Width], bgra[(y * Width) + 1]);   // 320 dots doubled to 640
            }
        }
        else
        {
            // Planar: each row carries its number in its first 16 pixels (bit set = colour 15).
            for (uint a = 0; a < 0x10000; a++) vga.WriteMemory(0xA0000 + a, 0);
            for (int r = 0; r < rows; r++)
            {
                vga.WriteMemory((uint)(0xA0000 + (r * 80)), (byte)r);
                vga.WriteMemory((uint)(0xA0000 + (r * 80) + 1), (byte)(r >> 8));
            }

            new PcFrameRenderer(BuiltInRetroFont.Instance).Render(vga, monochrome: false, bgra);
            for (int y = 0; y < height; y++)
            {
                int value = 0;
                for (int x = 0; x < 8; x++)
                {
                    value |= (bgra[(y * Width) + x] != 0xFF000000 ? 1 : 0) << (7 - x);
                    value |= (bgra[(y * Width) + 8 + x] != 0xFF000000 ? 1 : 0) << (15 - x);
                }

                Assert.Equal(y, value);   // 1:1, in order
                seen[value]++;
            }
        }

        Assert.All(seen, count => Assert.Equal(times, count));
    }

    [Theory]
    [InlineData(Mode.Text03)]
    [InlineData(Mode.Vga13)]
    [InlineData(Mode.Vga12)]
    [InlineData(Mode.Vga10)]
    public void Snapshot_DrawsTheStateOfTheCapture_NotLaterWrites(Mode mode)
    {
        VgaAdapter vga = Vga(mode);
        int height = vga.PictureHeight;
        uint[] expected = new uint[Width * height];
        new PcFrameRenderer(BuiltInRetroFont.Instance).Render(vga, monochrome: false, expected);

        PcFrameRenderer renderer = new(BuiltInRetroFont.Instance);
        renderer.Capture(vga, monochrome: false, version: 7);
        // The machine runs on: memory and palette change after the snapshot.
        for (uint a = 0; a < 0x8000; a++) vga.WriteMemory(0xA0000 + a, 0x5A);
        for (uint a = 0; a < 80 * 25 * 2; a++) vga.WriteMemory(0xB8000 + a, 0x21);
        vga.Out(0x3C8, 0);
        for (int i = 0; i < 48; i++) vga.Out(0x3C9, 0x3F);
        uint[] actual = new uint[Width * height];
        renderer.Draw(actual);

        Assert.Equal(7, renderer.SnapshotVersion);
        Assert.Equal(height, renderer.SnapshotHeight);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(Mode.Text03)]
    [InlineData(Mode.Vga13)]
    [InlineData(Mode.Vga12)]
    [InlineData(Mode.Vga10)]
    public void Session_RendersTheAdapterPicture_AtItsHeight(Mode mode)
    {
        using PcEmulatorSession session = Session386();
        VgaAdapter vga = VgaOf(session);
        SetMode(vga, mode);
        _ = session.StepFrame();

        Assert.Equal(vga.PictureHeight, session.FrameHeight);
        uint[] expected = new uint[Width * session.FrameHeight];
        new PcFrameRenderer(session.TextFont()).Render(vga, monochrome: false, expected);
        uint[] actual = new uint[Width * session.FrameHeight];
        long version = -1;
        Assert.True(session.TryRender(ref version, actual));
        Assert.Equal(expected, actual);
        Assert.False(session.TryRender(ref version, actual), "an unchanged frame is not drawn again");
        Assert.False(session.TryRender(ref version, new uint[Width * 123]), "a buffer of another size waits for the next call");
    }

    [Fact]
    public void Session_RendersWhileFramesRun_AndEveryFrameIsWhole()
    {
        using PcEmulatorSession session = Session386();
        SetMode(VgaOf(session), Mode.Vga12);
        using CancellationTokenSource stop = new();
        Thread emulation = new(() =>
        {
            while (!stop.IsCancellationRequested) _ = session.StepFrame();
        });
        emulation.Start();
        try
        {
            uint[] frame = new uint[Width * session.FrameHeight];
            long version = -1;
            int drawn = 0;
            DateTime until = DateTime.UtcNow.AddSeconds(10);
            while (drawn < 5 && DateTime.UtcNow < until)
            {
                if (session.TryRender(ref version, frame)) drawn++;
                else Thread.Sleep(1);
            }

            Assert.Equal(5, drawn);
        }
        finally
        {
            stop.Cancel();
            emulation.Join();
        }
    }

    private PcEmulatorSession Session386()
    {
        string bios = Path.Combine(_folder, "bios.bin");
        byte[] image = new byte[0x10000];
        Array.Fill(image, (byte)0xF4);
        new byte[] { 0xEB, 0xFE }.CopyTo(image, 0xE000);   // JMP $
        new byte[] { 0xEA, 0x00, 0xE0, 0x00, 0xF0 }.CopyTo(image, 0xFFF0);
        File.WriteAllBytes(bios, image);
        string vgaRom = Path.Combine(_folder, "vga.bin");
        byte[] option = new byte[0x2000];
        option[0] = 0x55;
        option[1] = 0xAA;
        option[2] = 0x10;
        File.WriteAllBytes(vgaRom, option);
        PcEmulatorSession session = new(name => name switch
        {
            PcEmulatorSession.Bios386File => bios,
            PcEmulatorSession.VgaOptionRomFile => vgaRom,
            _ => null,
        }, cmosDirectory: Path.Combine(_folder, "cmos"));
        Assert.True(session.SelectProfile(Pc386SessionTests.Profile));
        _ = session.StepFrame();
        return session;
    }

    private static VgaAdapter VgaOf(PcEmulatorSession session)
    {
        object build = typeof(PcEmulatorSession).GetField("_build", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;
        return Assert.IsType<VgaAdapter>(build.GetType().GetProperty("Video")!.GetValue(build));
    }
}
