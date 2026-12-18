using System.Globalization;
using System.ComponentModel;
using System.IO;
using WpfApp4.Modules.GameBoy.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.GameBoy.Tests;

public sealed class GameBoyEmulatorSessionTests
{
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
