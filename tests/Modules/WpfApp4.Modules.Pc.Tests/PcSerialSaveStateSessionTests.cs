using System.IO;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcSerialSaveStateSessionTests
{
    [Fact]
    public void SaveState_WithSerialMouse_RestoresPendingHostMotion()
    {
        string folder = Directory.CreateTempSubdirectory("pc-serial-state").FullName;
        try
        {
            string biosPath = Path.Combine(folder, "bios.bin");
            string romPath = Path.Combine(folder, "vga.bin");
            byte[] bios = new byte[0x10000];
            Array.Fill(bios, (byte)0xF4);
            new byte[] { 0xEA, 0x00, 0xE0, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
            File.WriteAllBytes(biosPath, bios);
            byte[] rom = new byte[512];
            rom[0] = 0x55; rom[1] = 0xAA;
            File.WriteAllBytes(romPath, rom);
            using PcEmulatorSession session = new(name => name == PcEmulatorSession.Bios386File ? biosPath
                : name == PcEmulatorSession.VgaOptionRomFile ? romPath : null);
            Assert.True(session.SelectProfile("pc386-vga"));
            Assert.True(session.SetCom1(true));
            Assert.True(session.SetSerialMouse(true));
            session.PowerCycle();
            Assert.True(session.MoveMouse(17, -4, true));
            byte[] bytes = session.SaveState();
            PcSaveState saved = PcSaveState.Deserialize(bytes);
            Assert.NotNull(saved.AtBus!.Serial!.Com1);
            Assert.NotNull(saved.AtBus.Serial.Mouse);
            Assert.Equal(17, saved.AtBus.Serial.Mouse.X);
            Assert.True(session.MoveMouse(30, 20, false));
            session.LoadState(bytes);
            PcSaveState restored = PcSaveState.Deserialize(session.SaveState());
            Assert.Equal(saved.AtBus.Serial.Mouse, restored.AtBus!.Serial!.Mouse);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
