using System.Globalization;
using System.ComponentModel;
using System.IO;
using WpfApp4.Emu.Devices.GameBoy;
using WpfApp4.Modules.GameBoy.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.GameBoy.Tests;

public sealed class GameBoyEmulatorSessionTests
{
    [Fact]
    public void StepFrameReturnsWhenCartridgeDisablesLcd()
    {
        string path = Path.Combine(Path.GetTempPath(), $"gameboy-lcd-{Guid.NewGuid():N}.gb");
        byte[] rom = new byte[0x8000];
        byte[] program = [0x3E, 0, 0xE0, 0x40, 0x76];
        program.CopyTo(rom, 0x100);
        try
        {
            File.WriteAllBytes(path, rom);
            using var session = new GameBoyEmulatorSession(new TestLocalization());
            Assert.True(session.InsertCartridge(path));
            Assert.False(session.StepFrame());
            Assert.InRange(session.TotalCycles, 70224, 70240);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BatteryRtc_AdvancesWhilePoweredOffUnlessHalted(bool halted)
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"gameboy-rtc-{Guid.NewGuid():N}.gb");
        string savePath = Path.ChangeExtension(romPath, ".sav");
        byte[] rom = new byte[0x8000];
        rom[0x147] = 0x0F;
        // Enable RTC, select seconds, latch, then copy seconds to WRAM.
        byte[] program = [0x3E, 0x0A, 0xEA, 0x00, 0x00, 0x3E, 0x08, 0xEA, 0x00, 0x40,
            0xAF, 0xEA, 0x00, 0x60, 0x3C, 0xEA, 0x00, 0x60, 0xFA, 0x00, 0xA0,
            0xEA, 0x00, 0xC0, 0x18, 0xFE];
        program.CopyTo(rom, 0x100);
        rom[0x147] = 0x0F;
        var cartridge = new GameBoyCartridge(rom);
        cartridge.Write(0x0000, 0x0A);
        cartridge.Write(0x4000, 0x08);
        cartridge.Write(0xA000, 12);
        if (halted)
        {
            cartridge.Write(0x4000, 0x0C);
            cartridge.Write(0xA000, 0x40);
        }
        try
        {
            File.WriteAllBytes(romPath, rom);
            File.WriteAllBytes(savePath, cartridge.CopyBatteryState());
            File.SetLastWriteTimeUtc(savePath, DateTime.UtcNow.AddSeconds(-10));
            using var session = new GameBoyEmulatorSession(new TestLocalization());
            Assert.True(session.InsertCartridge(romPath));
            for (int i = 0; i < 10; i++) session.StepInstruction();
            byte seconds = session.ReadMemory(0xC000, 1)[0];
            if (halted) Assert.Equal(12, seconds);
            else Assert.InRange(seconds, (byte)21, (byte)23);
        }
        finally
        {
            File.Delete(romPath);
            File.Delete(savePath);
        }
    }

    [Fact]
    public void Session_Exposes_Dmg_And_Cgb_Profiles_And_Framebuffer()
    {
        using var session = new GameBoyEmulatorSession(new TestLocalization());
        var pixels = new uint[160 * 144];
        long version = -1;

        Assert.Equal("dmg", session.SelectedProfileId);
        Assert.Equal(["dmg", "cgb"], session.Profiles.Select(p => p.Id));
        Assert.True(session.SelectProfile("DMG"));
        Assert.Equal("dmg", session.SelectedProfileId);
        Assert.False(session.IsCgb);
        Assert.True(session.SelectProfile("cgb"));
        Assert.Equal("cgb", session.SelectedProfileId);
        Assert.True(session.IsCgb);
        Assert.False(session.SelectProfile("gba"));
        Assert.True(session.TryRender(ref version, pixels));
        Assert.False(session.TryRender(ref version, pixels));
        Assert.Equal(160, session.FrameWidth);
        Assert.Equal(144, session.FrameHeight);
    }

    [Fact]
    public void SelectProfile_Cgb_RecreatesMachineWithCgbHardwareAndPreservesCartridge()
    {
        using var session = new GameBoyEmulatorSession(new TestLocalization());
        string romPath = Path.Combine(Path.GetTempPath(), $"gameboy-cgb-{Guid.NewGuid():N}.gbc");
        byte[] rom = new byte[0x8000];
        rom[0x143] = 0x80;
        // LD ($FF70),A? First LD A,$03; LDH ($70),A; LD A,$42; LD ($D000),A; JR -2
        byte[] program = [0x3E, 0x03, 0xE0, 0x70, 0x3E, 0x42, 0xEA, 0x00, 0xD0, 0x18, 0xFE];
        Array.Copy(program, 0, rom, 0x0100, program.Length);
        File.WriteAllBytes(romPath, rom);

        try
        {
            Assert.True(session.InsertCartridge(romPath));
            Assert.Equal("dmg", session.SelectedProfileId);
            // In DMG mode, A starts at $01 and $FF70 reads $FF
            Assert.Equal((uint)0x01, session.ReadRegisters().Single(r => r.Name == "A").Value);
            Assert.Equal(0xFF, session.ReadMemory(0xFF70, 1)[0]);

            Assert.True(session.SelectProfile("cgb"));
            Assert.Equal("cgb", session.SelectedProfileId);
            Assert.True(session.IsCartridgeInserted);
            // In CGB mode, A starts at $11 and $FF70 is active WRAM bank register
            Assert.Equal((uint)0x11, session.ReadRegisters().Single(r => r.Name == "A").Value);

            session.StepFrame();
            Assert.Equal(0xF8 | 3, session.ReadMemory(0xFF70, 1)[0]);
            Assert.Equal(0x42, session.ReadMemory(0xD000, 1)[0]);

            // SaveState and LoadState restore CGB profile even after switching back to DMG
            var state = session.SaveState();
            Assert.True(session.SelectProfile("dmg"));
            Assert.Equal("dmg", session.SelectedProfileId);

            session.LoadState(state);
            Assert.Equal("cgb", session.SelectedProfileId);
            Assert.Equal(0xF8 | 3, session.ReadMemory(0xFF70, 1)[0]);
            Assert.Equal(0x42, session.ReadMemory(0xD000, 1)[0]);
        }
        finally
        {
            File.Delete(romPath);
        }
    }

    [Fact]
    public void SaveState_Restores_Cpu_And_Rejects_Invalid_Data()
    {
        using var session = new GameBoyEmulatorSession(new TestLocalization());
        session.StepInstruction();
        var expectedPc = session.ReadRegisters().Single(register => register.Name == "PC").Value;
        var state = session.SaveState();
        session.StepInstruction();

        session.LoadState(state);

        Assert.Equal(expectedPc, session.ReadRegisters().Single(register => register.Name == "PC").Value);
        Assert.Throws<InvalidDataException>(() => session.LoadState([1, 2, 3]));
    }

    private sealed class TestLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => string.Format(CurrentCulture, key, args);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }
}
