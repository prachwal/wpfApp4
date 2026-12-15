using System.IO;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcBreakpointAddressTests
{
    [Theory]
    [InlineData("pc386-vga")]
    [InlineData("pc486dx2-vga")]
    public void BreakpointsMatchFullEipWithoutAliasingLowWord(string profile)
    {
        string folder = Directory.CreateTempSubdirectory("pc-breakpoint-eip").FullName;
        try
        {
            string biosPath = Path.Combine(folder, "bios.bin");
            string romPath = Path.Combine(folder, "vga.bin");
            byte[] bios = new byte[0x10000];
            Array.Fill(bios, (byte)0xF4);
            // Write HLT to 1000:0000, then enter a flat 32-bit code segment and jump to EIP 10000h.
            byte[] setup = [0xB8, 0x00, 0x10, 0x8E, 0xC0, 0x26, 0xC6, 0x06, 0x00, 0x00, 0xF4,
                0xB8, 0x00, 0xF0, 0x8E, 0xD8, 0x0F, 0x01, 0x16, 0x80, 0xE0,
                0x0F, 0x20, 0xC0, 0x0D, 0x01, 0x00, 0x0F, 0x22, 0xC0,
                0x66, 0xEA, 0x00, 0x00, 0x01, 0x00, 0x08, 0x00];
            setup.CopyTo(bios, 0xE000);
            new byte[] { 0x0F, 0x00, 0x90, 0xE0, 0x0F, 0x00 }.CopyTo(bios, 0xE080);
            new byte[] { 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9A, 0xCF, 0x00 }.CopyTo(bios, 0xE098);
            new byte[] { 0xEA, 0x00, 0xE0, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
            File.WriteAllBytes(biosPath, bios);
            byte[] rom = new byte[512];
            rom[0] = 0x55; rom[1] = 0xAA;
            File.WriteAllBytes(romPath, rom);

            using PcEmulatorSession session = new(name => name == PcEmulatorSession.Bios386File ? biosPath
                : name == PcEmulatorSession.VgaOptionRomFile ? romPath : null);
            Assert.True(session.SelectProfile(profile));
            session.PowerCycle();
            Assert.True(session.ToggleBreakpoint(0));
            Assert.True(session.ToggleBreakpoint(1));
            Assert.True(session.ToggleBreakpoint(0x10001));
            Assert.False(session.ToggleBreakpoint(1));
            Assert.Equal([0u, 0x10001u], session.GetBreakpoints());

            Assert.True(session.StepFrame());
            Assert.Contains(session.ReadRegisters(), register => register.Name == "EIP" && register.Value == 0x10001);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
