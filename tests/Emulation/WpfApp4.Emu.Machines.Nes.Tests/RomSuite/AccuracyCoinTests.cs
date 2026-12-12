using System.Globalization;
using System.Text;
using WpfApp4.Emu.Devices.Nes;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>
/// AccuracyCoin (100thCoin): 147 accuracy tests on one NROM cartridge. The test ROM presses Start on pad 1 at the top of the menu, which
/// runs every test and draws a table; the run is over when the screen shows "Tests passed: n / m". The per-test result is read from RAM
/// ($0400 and up, one byte per test, names and addresses from AccuracyCoin.asm): bit 0 set = passed (the bits above carry the number of
/// an alternative accepted behaviour), bit 0 clear = failed with error code value / 4, $00 = not run, $FF = skipped by the user.
/// The result is an observation, not a gate: there is no pass threshold, but the on-screen tally and the RAM bytes must agree, and
/// the counts go to the test output and to AccuracyCoin.results.txt next to the test assembly (T17 copies them into docs/emulation/nes/nes.md).
/// Every test that fails needs a written reason there; a test that starts failing after it passed is a regression.
/// </summary>
public sealed class AccuracyCoinTests
{
    private const string Rom = "AccuracyCoin/AccuracyCoin.nes";
    private const int MaxEmulatedSeconds = 600;
    private const int PostAllTestTallyAddress = 0x37;
    private const int PostAllPassTallyAddress = 0x38;

    private static readonly (string Suite, string Test, int Address)[] Tests =
    [
        ("CPU Behavior", "ROMnotWritable", 0x0405),
        ("CPU Behavior", "RAMMirror", 0x0403),
        ("CPU Behavior", "ProgramCounter_Wraparound", 0x044D),
        ("CPU Behavior", "DecimalFlag", 0x0474),
        ("CPU Behavior", "BFlag", 0x0475),
        ("CPU Behavior", "DummyReads", 0x0406),
        ("CPU Behavior", "DummyWrites", 0x0407),
        ("CPU Behavior", "OpenBus", 0x0408),
        ("CPU Behavior", "AllNOPs", 0x047D),
        ("Addressing mode wraparound", "AddrMode_AbsIndex", 0x046E),
        ("Addressing mode wraparound", "AddrMode_ZPgIndex", 0x046F),
        ("Addressing mode wraparound", "AddrMode_Indirect", 0x0470),
        ("Addressing mode wraparound", "AddrMode_IndIndeX", 0x0471),
        ("Addressing mode wraparound", "AddrMode_IndIndeY", 0x0472),
        ("Addressing mode wraparound", "AddrMode_Relative", 0x0473),
        ("SLO", "UnOp_SLO_03", 0x0409),
        ("SLO", "UnOp_SLO_07", 0x040A),
        ("SLO", "UnOp_SLO_0F", 0x040B),
        ("SLO", "UnOp_SLO_13", 0x040C),
        ("SLO", "UnOp_SLO_17", 0x040D),
        ("SLO", "UnOp_SLO_1B", 0x040E),
        ("SLO", "UnOp_SLO_1F", 0x040F),
        ("RLA", "UnOp_RLA_23", 0x0419),
        ("RLA", "UnOp_RLA_27", 0x041A),
        ("RLA", "UnOp_RLA_2F", 0x041B),
        ("RLA", "UnOp_RLA_33", 0x041C),
        ("RLA", "UnOp_RLA_37", 0x041D),
        ("RLA", "UnOp_RLA_3B", 0x041E),
        ("RLA", "UnOp_RLA_3F", 0x041F),
        ("SRE", "UnOp_SRE_43", 0x0420),
        ("SRE", "UnOp_SRE_47", 0x047F),
        ("SRE", "UnOp_SRE_4F", 0x0422),
        ("SRE", "UnOp_SRE_53", 0x0423),
        ("SRE", "UnOp_SRE_57", 0x0424),
        ("SRE", "UnOp_SRE_5B", 0x0425),
        ("SRE", "UnOp_SRE_5F", 0x0426),
        ("RRA", "UnOp_RRA_63", 0x0427),
        ("RRA", "UnOp_RRA_67", 0x0428),
        ("RRA", "UnOp_RRA_6F", 0x0429),
        ("RRA", "UnOp_RRA_73", 0x042A),
        ("RRA", "UnOp_RRA_77", 0x042B),
        ("RRA", "UnOp_RRA_7B", 0x042C),
        ("RRA", "UnOp_RRA_7F", 0x042D),
        ("*AX", "UnOp_SAX_83", 0x042E),
        ("*AX", "UnOp_SAX_87", 0x042F),
        ("*AX", "UnOp_SAX_8F", 0x0430),
        ("*AX", "UnOp_SAX_97", 0x0431),
        ("*AX", "UnOp_LAX_A3", 0x0432),
        ("*AX", "UnOp_LAX_A7", 0x0433),
        ("*AX", "UnOp_LAX_AF", 0x0434),
        ("*AX", "UnOp_LAX_B3", 0x0435),
        ("*AX", "UnOp_LAX_B7", 0x0436),
        ("*AX", "UnOp_LAX_BF", 0x0437),
        ("DCP", "UnOp_DCP_C3", 0x0438),
        ("DCP", "UnOp_DCP_C7", 0x0439),
        ("DCP", "UnOp_DCP_CF", 0x043A),
        ("DCP", "UnOp_DCP_D3", 0x043B),
        ("DCP", "UnOp_DCP_D7", 0x043C),
        ("DCP", "UnOp_DCP_DB", 0x043D),
        ("DCP", "UnOp_DCP_DF", 0x043E),
        ("ISC", "UnOp_ISC_E3", 0x043F),
        ("ISC", "UnOp_ISC_E7", 0x0440),
        ("ISC", "UnOp_ISC_EF", 0x0441),
        ("ISC", "UnOp_ISC_F3", 0x0442),
        ("ISC", "UnOp_ISC_F7", 0x0443),
        ("ISC", "UnOp_ISC_FB", 0x0444),
        ("ISC", "UnOp_ISC_FF", 0x0445),
        ("SH*", "UnOp_SHA_93", 0x0446),
        ("SH*", "UnOp_SHA_9F", 0x0447),
        ("SH*", "UnOp_SHS_9B", 0x0448),
        ("SH*", "UnOp_SHY_9C", 0x0449),
        ("SH*", "UnOp_SHX_9E", 0x044A),
        ("SH*", "UnOp_LAE_BB", 0x044B),
        ("Unofficial Immediates", "UnOp_ANC_0B", 0x0410),
        ("Unofficial Immediates", "UnOp_ANC_2B", 0x0411),
        ("Unofficial Immediates", "UnOp_ASR_4B", 0x0412),
        ("Unofficial Immediates", "UnOp_ARR_6B", 0x0413),
        ("Unofficial Immediates", "UnOp_ANE_8B", 0x0414),
        ("Unofficial Immediates", "UnOp_LXA_AB", 0x0415),
        ("Unofficial Immediates", "UnOp_AXS_CB", 0x0416),
        ("Unofficial Immediates", "UnOp_SBC_EB", 0x0417),
        ("CPU Interrupts", "IFlagLatency", 0x0461),
        ("CPU Interrupts", "NmiAndBrk", 0x0462),
        ("CPU Interrupts", "NmiAndIrq", 0x0463),
        ("APU Registers and DMA tests", "DMA_Plus_OpenBus", 0x046C),
        ("APU Registers and DMA tests", "DMA_Plus_2002R", 0x0488),
        ("APU Registers and DMA tests", "DMA_Plus_2007R", 0x044C),
        ("APU Registers and DMA tests", "DMA_Plus_2007W", 0x044F),
        ("APU Registers and DMA tests", "DMA_Plus_4015R", 0x045D),
        ("APU Registers and DMA tests", "DMA_Plus_4016R", 0x045E),
        ("APU Registers and DMA tests", "DMABusConflict", 0x046B),
        ("APU Registers and DMA tests", "DMCDMAPlusOAMDMA", 0x0477),
        ("APU Registers and DMA tests", "ExplicitDMAAbort", 0x0479),
        ("APU Registers and DMA tests", "ImplicitDMAAbort", 0x0478),
        ("APU Tests", "APULengthCounter", 0x0465),
        ("APU Tests", "APULengthTable", 0x0466),
        ("APU Tests", "FrameCounterIRQ", 0x0467),
        ("APU Tests", "FrameCounter4Step", 0x0468),
        ("APU Tests", "FrameCounter5Step", 0x0469),
        ("APU Tests", "DeltaModulationChannel", 0x046A),
        ("APU Tests", "APURegActivation", 0x045C),
        ("APU Tests", "ControllerStrobing", 0x045F),
        ("APU Tests", "ControllerClocking", 0x047A),
        ("CPU Behavior 2", "InstructionTiming", 0x0460),
        ("CPU Behavior 2", "ImpliedDummyRead", 0x046D),
        ("CPU Behavior 2", "BranchDummyRead", 0x048B),
        ("CPU Behavior 2", "JSREdgeCases", 0x047C),
        ("CPU Behavior 2", "InternalDataBus", 0x0490),
        ("CPU Behavior 2", "DMALandingOnWrite", 0x0496),
        ("CPU Behavior 2", "DMCReloadTiming", 0x0497),
        ("CPU Behavior 2", "DMCPlaybackRate", 0x0498),
        ("PPU Behavior", "CHRROMIsNotWritable", 0x0485),
        ("PPU Behavior", "PPURegMirror", 0x0404),
        ("PPU Behavior", "PPUIOOpenBus", 0x044E),
        ("PPU Behavior", "PPUReadBuffer", 0x0476),
        ("PPU Behavior", "PaletteRAMQuirks", 0x047E),
        ("PPU VBlank Timing", "VBlank_Beginning", 0x0450),
        ("PPU VBlank Timing", "VBlank_End", 0x0451),
        ("PPU VBlank Timing", "NMI_Control", 0x0452),
        ("PPU VBlank Timing", "NMI_Timing", 0x0453),
        ("PPU VBlank Timing", "NMI_Suppression", 0x0454),
        ("PPU VBlank Timing", "NMI_VBL_End", 0x0455),
        ("PPU VBlank Timing", "NMI_Disabled_VBL_Start", 0x0456),
        ("Sprite Evaluation", "SprOverflow_Behavior", 0x0459),
        ("Sprite Evaluation", "Sprite0Hit_Behavior", 0x0457),
        ("Sprite Evaluation", "2002FlagClearTiming", 0x048D),
        ("Sprite Evaluation", "SuddenlyResizeSprite", 0x0489),
        ("Sprite Evaluation", "MisalignedOAMDMA", 0x0494),
        ("Sprite Evaluation", "ArbitrarySpriteZero", 0x0458),
        ("Sprite Evaluation", "MisalignedOAM_Behavior", 0x045A),
        ("Sprite Evaluation", "OAM_Corruption", 0x047B),
        ("PPU Misc.", "tRegisterQuirks", 0x0482),
        ("PPU Misc.", "Address2004_Behavior", 0x045B),
        ("PPU Misc.", "INC4014", 0x0480),
        ("PPU Misc.", "RenderingFlagBehavior", 0x0486),
        ("PPU Misc.", "Rendering2007Read", 0x048A),
        ("PPU Misc.", "2004_Stress", 0x048C),
        ("PPU Misc.", "2007_Stress", 0x048E),
        ("Advanced Background Evaluation", "AttributesAsTiles", 0x0481),
        ("Advanced Background Evaluation", "StaleBGShiftRegisters", 0x0483),
        ("Advanced Background Evaluation", "BGSerialIn", 0x0487),
        ("Advanced Background Evaluation", "ALERead", 0x0491),
        ("Advanced Background Evaluation", "HybridAddresses", 0x0492),
        ("Advanced Sprite Evaluation", "Scanline0Sprites", 0x0484),
        ("Advanced Sprite Evaluation", "StaleSpriteShiftRegs", 0x048F),
        ("Advanced Sprite Evaluation", "FrozenOAM2Inc", 0x0493),
        ("Advanced Sprite Evaluation", "MisalignedOAM2Addr", 0x0495),
    ];

    private readonly ITestOutputHelper _output;

    public AccuracyCoinTests(ITestOutputHelper output) => _output = output;

    [NesrefFact(Rom)]
    public void AccuracyCoin_Runs_All_Tests_And_Reports_Counts()
    {
        var machine = NesMachine.Create(NesProfile.All[0], File.ReadAllBytes(NesRef.Resolve(Rom)));
        var bus = machine.Bus;

        for (int i = 0; i < 120; i++)
        {
            machine.StepFrame(); // boot and draw the menu
        }

        string menu = BlarggRunner.ScreenText(bus);
        Assert.False(string.IsNullOrWhiteSpace(menu), "AccuracyCoin drew nothing on the first nametable.");

        machine.SetButtons(1, 0x08); // Start at the top of the menu: run all tests
        for (int i = 0; i < 6; i++)
        {
            machine.StepFrame();
        }

        machine.SetButtons(1, 0);
        long frameLimit = MaxEmulatedSeconds * 60L; // NTSC: about 60.1 frames per second
        string screen = string.Empty;
        long frames = 0;
        bool finished = false;
        while (frames < frameLimit)
        {
            for (int i = 0; i < 30; i++)
            {
                machine.StepFrame();
            }

            frames += 30;
            screen = BlarggRunner.ScreenText(bus);
            if (screen.Contains("Tests passed:", StringComparison.Ordinal) || HasFinalTally(bus))
            {
                finished = true;
                break;
            }
        }

        int passed = 0;
        int failed = 0;
        int skipped = 0;
        int notRun = 0;
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"AccuracyCoin on {machine.Profile.Id}, {frames / 60.0:F0} s emulated, finished: {finished}");
        string suite = string.Empty;
        foreach (var (testSuite, test, address) in Tests)
        {
            byte value = bus.Ram[address];
            string verdict;
            if (value == 0xFF)
            {
                skipped++;
                verdict = "skipped";
            }
            else if (value == 0)
            {
                notRun++;
                verdict = "not run";
            }
            else if ((value & 1) != 0)
            {
                passed++;
                verdict = value >> 2 != 0 ? $"PASS (alternative {value >> 2})" : "PASS";
            }
            else
            {
                failed++;
                verdict = $"FAIL code {value >> 2}";
            }

            if (suite != testSuite)
            {
                suite = testSuite;
                report.AppendLine(CultureInfo.InvariantCulture, $"[{suite}]");
            }

            report.AppendLine(CultureInfo.InvariantCulture, $"  {test}: {verdict}");
        }

        report.AppendLine(CultureInfo.InvariantCulture, $"Total {Tests.Length}: passed {passed}, failed {failed}, not run {notRun}, skipped {skipped}");
        string summary = screen.Split('\n').FirstOrDefault(line => line.Contains("Tests passed:", StringComparison.Ordinal))?.Trim()
            ?? (finished ? "(custom tile text; RAM tally used)" : "(no tally on screen)");
        report.AppendLine(CultureInfo.InvariantCulture, $"Screen: {summary}; tallies in zero page: passed {bus.Ram[PostAllPassTallyAddress]}, tests {bus.Ram[PostAllTestTallyAddress]}");
        _output.WriteLine(report.ToString());
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "AccuracyCoin.results.txt"), report.ToString());

        // The ROM's result matrix and its zero-page tally are authoritative when custom tile graphics do not decode as ASCII.
        Assert.True(finished, $"AccuracyCoin did not reach its result table within {MaxEmulatedSeconds} s emulated.{Environment.NewLine}{report}");
        Assert.Equal(Tests.Length, bus.Ram[PostAllTestTallyAddress]);
        Assert.Equal(passed, bus.Ram[PostAllPassTallyAddress]);
    }

    private static bool HasFinalTally(NesBus bus)
    {
        if (bus.Ram[PostAllTestTallyAddress] != Tests.Length)
        {
            return false;
        }

        foreach (var (_, _, address) in Tests)
        {
            if (bus.Ram[address] == 0)
            {
                return false;
            }
        }

        return true;
    }
}
