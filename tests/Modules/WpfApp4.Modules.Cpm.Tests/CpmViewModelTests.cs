using System.IO;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Cpm;
using WpfApp4.Modules.Cpm.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Cpm.Tests.Stubs;

namespace WpfApp4.Modules.Cpm.Tests;

public sealed class CpmViewModelTests : IDisposable
{
    // MVI C,9 / LXI D,0109h / CALL 5 / RST 0 / "Hello$"
    private static readonly byte[] Hello = [0x0E, 0x09, 0x11, 0x09, 0x01, 0xCD, 0x05, 0x00, 0xC7, .. "Hello$"u8];
    private static readonly byte[] PrintA = [0x0E, 0x05, 0x1E, (byte)'A', 0xCD, 0x05, 0x00, 0xC7];
    private static readonly byte[] PrintB = [0x0E, 0x05, 0x1E, (byte)'B', 0xCD, 0x05, 0x00, 0xC7];

    private readonly string _folder = Directory.CreateTempSubdirectory("cpm-vm").FullName;
    private readonly StubUserSettingsService _settings = new();
    private readonly CpmEmulatorSession _session;
    private readonly CpmViewModel _vm;

    public CpmViewModelTests()
    {
        _session = new CpmEmulatorSession(PathOf("default-drive"));
        _vm = new CpmViewModel(_session, _settings, new StubLocalizationService());
        _ = _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private string PathOf(string name) => Path.Combine(_folder, name);

    private void Run(int frames = 10)
    {
        for (int i = 0; i < frames; i++)
        {
            _vm.StepSingleFrame();
        }
    }

    private string Screen => _vm.GetStatus().ScreenText!;

    [Fact]
    public void ConfigurationAppliesOnResetAndSurvivesStateRestore()
    {
        MachineConfiguration config = CpmConfigurations.For(CpmProfile.All[1]).WithNumberParameter(MachineConfiguration.ClockParameter, 3_000_000);
        Assert.True(_vm.SetConfiguration(config));
        Assert.Equal("Zilog Z80", _vm.CpuArchitecture);
        Assert.True(_vm.Reset());
        Assert.Equal("Intel 8080", _vm.CpuArchitecture);
        Assert.Equal(3_000_000, _session.ClockHz);
        byte[] state = _session.SaveState();
        Assert.True(_session.SelectProfile("cpm-z80"));
        _session.LoadState(state);
        Assert.Equal(3_000_000, _session.ClockHz);
        Assert.Equal("Intel 8080", _vm.CpuArchitecture);
        Assert.True(_vm.Reset());
        Assert.Equal(3_000_000, _session.ClockHz);
    }

    [Fact]
    public void BootsToThePromptAndRunsACommand()
    {
        Run();
        Assert.Equal("WpfApp4 CP/M-lite 2.2 (Zilog Z80)\nA>", Screen);

        Assert.True(_vm.SendText("help\n"));
        Run();

        Assert.Contains("DIR [pattern]", Screen, StringComparison.Ordinal);
    }

    [Fact]
    public void ProfileChangesTheProcessorOfTheDebugger()
    {
        Assert.Equal("Zilog Z80", _vm.CpuArchitecture);
        Assert.Contains(_vm.ReadRegisters(), r => r.Name == "IX");

        Assert.True(_vm.SelectProfile("cpm-8080"));
        Run();

        Assert.Equal("Intel 8080", _vm.CpuArchitecture);
        Assert.EndsWith("Intel 8080", _vm.Debugger.Title, StringComparison.Ordinal);
        Assert.DoesNotContain(_vm.ReadRegisters(), r => r.Name == "IX");
        Assert.Contains("(Intel 8080)", Screen, StringComparison.Ordinal);
        Assert.Equal("cpm-8080", _settings.Current.MachineProfiles["cpm"]);
        _vm.IsDebuggerOpen = true;
        RegisterCellViewModel pc = _vm.Debugger.Groups.SelectMany(static g => g.Cells).First(static c => c.Name == "PC");
        Assert.Equal("$F010", pc.Text);
    }

    [Fact]
    public void DebuggerListsEvery8080RegisterWithItsWidth()
    {
        Assert.True(_vm.SelectProfile("cpm-8080"));
        Run();

        Dictionary<string, int> widths = new()
        {
            ["A"] = 8, ["F"] = 8, ["B"] = 8, ["C"] = 8, ["D"] = 8, ["E"] = 8, ["H"] = 8, ["L"] = 8,
            ["SP"] = 16, ["PC"] = 16,
        };
        IReadOnlyList<CpuRegisterSnapshot> registers = _vm.ReadRegisters();

        foreach ((string name, int width) in widths)
        {
            Assert.Equal(width, registers.Single(register => register.Name == name).BitWidth);
        }
    }

    [Fact]
    public void DebuggerWritesRegistersThroughToTheProcessor()
    {
        Assert.True(_vm.SelectProfile("cpm-8080"));
        Run();

        Assert.True(_vm.CanWriteRegisters);
        _vm.SetRegister("A", 0x42);
        _vm.SetRegister("B", 0x12);
        _vm.SetRegister("C", 0x34);
        _vm.SetRegister("PC", 0x1234);
        _vm.SetRegister("F", 0xFF);

        IReadOnlyList<CpuRegisterSnapshot> registers = _vm.ReadRegisters();
        Assert.Equal(0x42u, registers.Single(register => register.Name == "A").Value);
        Assert.Equal(0x12u, registers.Single(register => register.Name == "B").Value);
        Assert.Equal(0x34u, registers.Single(register => register.Name == "C").Value);
        Assert.Equal(0x1234u, registers.Single(register => register.Name == "BC").Value);
        Assert.Equal(0x1234u, registers.Single(register => register.Name == "PC").Value);
        // The 8080 keeps bit 1 of F set and drops the two unused bits.
        Assert.Equal(0xD7u, registers.Single(register => register.Name == "F").Value);

        _session.SetRegister("F", 0x00);
        Assert.Equal(0x02u, _session.ReadRegisters().Single(register => register.Name == "F").Value);
        Assert.Throws<ArgumentException>(() => _session.SetRegister("Q", 1));
    }

    [Fact]
    public void LoadsAndRunsAComFileAndRefusesWrongAddressOrSize()
    {
        Run();
        File.WriteAllBytes(PathOf("hello.com"), Hello);

        Assert.False(_vm.LoadProgram(PathOf("hello.com"), 0x0200));
        Assert.False(_vm.LoadProgram(PathOf("hello.com"), 0x0100, 0x0105));
        File.WriteAllBytes(PathOf("empty.com"), []);
        Assert.False(_vm.LoadProgram(PathOf("empty.com"), 0x0100));
        File.WriteAllBytes(PathOf("big.com"), new byte[0xEF01]);
        Assert.False(_vm.LoadProgram(PathOf("big.com"), 0x0100));
        Assert.False(_vm.LoadProgram(PathOf("missing.com"), 0x0100));
        Assert.NotNull(_vm.ProgramError);

        Assert.True(_vm.LoadProgram(PathOf("hello.com"), 0x0100));
        Run();

        Assert.EndsWith("Hello\nA>", Screen, StringComparison.Ordinal);
    }

    [Fact]
    public void PrinterExpansionCapturesListOutputAndSavesAPage()
    {
        Run();
        File.WriteAllBytes(PathOf("print.com"), PrintA);

        Assert.Contains("printer-fx80", _vm.CopyExpansionIds);
        Assert.True(_vm.SetExpansionAttached("printer-fx80", true));
        Assert.Equal("fx80", _vm.PrinterPanel!.PrinterId);
        Assert.True(_vm.PrinterPanel.IsAvailable);
        Assert.True(_vm.LoadProgram(PathOf("print.com"), 0x0100));
        Run();

        Assert.Equal(1, _vm.PrinterStatus!.BytesReceived);
        Assert.Equal([(byte)'A'], _vm.RawPrintout());
        Assert.Single(_vm.RenderPrintout());
        IReadOnlyList<string> files = _vm.SavePrintout(PathOf("print"));
        Assert.Single(files);
        Assert.True(File.Exists(files[0]));

        Assert.True(_vm.SetExpansionAttached("printer-fx80", false));
        Assert.Null(_vm.PrinterStatus);
        Assert.Empty(_vm.RenderPrintout());
    }

    [Fact]
    public void PrinterAndJobSurviveProfileRebuildAndStateLoad()
    {
        Run();
        File.WriteAllBytes(PathOf("print-a.com"), PrintA);
        File.WriteAllBytes(PathOf("print-b.com"), PrintB);
        Assert.True(_vm.SetExpansionAttached("printer-fx80", true));
        Assert.True(_vm.LoadProgram(PathOf("print-a.com"), 0x0100));
        Run();
        Assert.True(_vm.SaveStateToFile(PathOf("printer.cpmstate")));

        Assert.True(_vm.SelectProfile("cpm-8080"));
        Assert.Equal("fx80", _vm.PrinterStatus!.ProfileId);
        Assert.True(_vm.LoadStateFromFile(PathOf("printer.cpmstate")));
        Assert.Equal(1, _vm.PrinterStatus!.BytesReceived);
        Assert.True(_vm.LoadProgram(PathOf("print-b.com"), 0x0100));
        Run();

        Assert.Equal("AB", System.Text.Encoding.ASCII.GetString(_vm.RawPrintout()));
    }

    [Fact]
    public void SaveStatePreservesPrinterEchoAndReadsVersionOneStates()
    {
        Run();
        Assert.True(_vm.SetExpansionAttached("printer-fx80", true));
        Assert.True(_vm.SendText("\u0010"));
        Run();
        Assert.True(_vm.SaveStateToFile(PathOf("echo-v2.cpmstate")));

        Assert.True(_vm.LoadStateFromFile(PathOf("echo-v2.cpmstate")));
        Assert.True(_vm.SendText("Q"));
        Run();
        Assert.Contains((byte)'Q', _vm.RawPrintout());

        JsonObject oldState = JsonNode.Parse(File.ReadAllText(PathOf("echo-v2.cpmstate")))!.AsObject();
        oldState["Version"] = 1;
        oldState["Bdos"]!.AsObject().Remove("PrinterEcho");
        File.WriteAllText(PathOf("echo-v1.cpmstate"), oldState.ToJsonString());
        Assert.True(_vm.LoadStateFromFile(PathOf("echo-v1.cpmstate")));
        Assert.Equal(1, _vm.PrinterStatus!.BytesReceived);
        Assert.True(_vm.SendText("R"));
        Run();
        Assert.Equal([(byte)'Q'], _vm.RawPrintout());
    }

    [Fact]
    public void ChosenFolderStartsWriteProtected_UntilTheUserAllowsWrites()
    {
        string drive = Directory.CreateDirectory(PathOf("mine")).FullName;
        File.WriteAllBytes(Path.Combine(drive, "HELLO.COM"), Hello);
        // make NEW.TXT
        File.WriteAllBytes(PathOf("make.com"), [0x0E, 0x16, 0x11, 0x0B, 0x01, 0xCD, 0x05, 0x00, 0xC7, 0x00, 0x00, 0x00, .. "NEW     TXT"u8, .. new byte[24]]);
        Run();

        Assert.False(_vm.InsertDisk(PathOf("nowhere")));
        Assert.False(_vm.InsertDisk(drive, 1));
        Assert.True(_vm.InsertDisk(drive));
        Assert.Equal(drive, _vm.GetStatus().MountedDiskPath);
        Assert.False(_vm.IsDriveWritable);
        Assert.True(_vm.SendText("hello\r"));
        Run();
        Assert.Contains("Hello", Screen, StringComparison.Ordinal);
        Assert.True(_vm.LoadProgram(PathOf("make.com"), 0x0100));
        Run();
        Assert.False(File.Exists(Path.Combine(drive, "NEW.TXT")));

        Assert.True(_vm.SetExpansionAttached("drive-a-write", true));
        Assert.True(_vm.Expansions.Single(expansion => expansion.Id == CpmViewModel.DriveWriteExpansionId).IsAttached);
        Assert.False(_vm.SetExpansionAttached("other", true));
        Assert.True(_vm.LoadProgram(PathOf("make.com"), 0x0100));
        Run();
        Assert.True(File.Exists(Path.Combine(drive, "NEW.TXT")));

        Assert.True(_vm.EjectDisk());
        Assert.Equal(_session.DefaultDriveDirectory, _vm.GetStatus().MountedDiskPath);
        Assert.True(_vm.IsDriveWritable);
    }

    [Fact]
    public void DriveAndProtectionSurviveReset()
    {
        string drive = Directory.CreateDirectory(PathOf("mine")).FullName;
        Assert.True(_vm.InsertDisk(drive));

        Assert.True(_vm.Reset());

        Assert.Equal(drive, _session.DriveDirectory);
        Assert.False(_session.IsDriveWritable);
    }

    [Theory]
    [InlineData("cpm-z80")]
    [InlineData("cpm-8080")]
    public void SaveStateRestoresHalfTypedCommand(string profileId)
    {
        _ = _vm.SelectProfile(profileId);
        Run();
        Assert.True(_vm.SendText("hel"));
        Run();
        Assert.True(_vm.SaveStateToFile(PathOf("s.cpmstate")));
        Assert.True(_vm.SendText("xx\r"));
        Run();

        Assert.True(_vm.LoadStateFromFile(PathOf("s.cpmstate")));
        Assert.True(_vm.SendText("p\r"));
        Run();

        Assert.Contains("DIR [pattern]", Screen, StringComparison.Ordinal);
        Assert.DoesNotContain("HELXX?", Screen, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Version\":1,\"ProfileId\":\"cpm-z80\"}")]
    public void BrokenStateFileIsRejectedAndMachineKeepsRunning(string content)
    {
        Run();
        File.WriteAllText(PathOf("bad.cpmstate"), content);

        Assert.False(_vm.LoadStateFromFile(PathOf("bad.cpmstate")));

        Assert.True(_vm.SendText("help\r"));
        Run();
        Assert.Contains("DIR [pattern]", Screen, StringComparison.Ordinal);
    }

    [Fact]
    public void InputThatDoesNotFitIsRefusedAsAWhole() =>
        Assert.False(_vm.SendText(new string('a', CpmEmulatorSession.MaxPendingInput + 1)));

    [Fact]
    public void HaltedProcessorIsReported_AndResetRecovers()
    {
        File.WriteAllBytes(PathOf("halt.com"), [0x76]);
        Assert.True(_vm.LoadProgram(PathOf("halt.com"), 0x0100));
        Run();

        Assert.True(_session.IsHalted);
        Assert.Equal("Cpm_Halted", _vm.MachineNoteText);

        Assert.True(_vm.Reset());
        Run();
        Assert.False(_session.IsHalted);
        Assert.EndsWith("A>", Screen, StringComparison.Ordinal);
    }

    [Fact]
    public void DebuggerStopsAtBreakpoint()
    {
        File.WriteAllBytes(PathOf("hello.com"), Hello);
        Assert.True(_vm.ToggleBreakpoint(0x0105));
        Assert.True(_vm.LoadProgram(PathOf("hello.com"), 0x0100));

        _vm.StepSingleFrame();

        Assert.Equal(0x0105u, _vm.ReadRegisters().Single(r => r.Name == "PC").Value);
        Assert.Contains("CALL", _vm.DisassembleAt(0x0105, 1), StringComparison.Ordinal);
        _vm.StepInstruction(); // CALL 0005h
        Assert.Equal(0x0005u, _vm.ReadRegisters().Single(r => r.Name == "PC").Value);
        _vm.StepInstruction(); // the host BDOS runs and returns
        Assert.Contains("Hello", Screen, StringComparison.Ordinal);
    }

    [Fact]
    public void ScreenshotIsAPng()
    {
        Run();

        Assert.True(_vm.SaveScreenshotToFile(PathOf("s.png")));
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], File.ReadAllBytes(PathOf("s.png")).Take(4).ToArray());
        Assert.False(_vm.StartWavRecording(PathOf("s.wav")));
    }

    [Fact]
    public void ModuleRegistersViewModelAsRuntimeController()
    {
        CpmModule module = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService>(_settings);
        services.AddSingleton<ILocalizationService, StubLocalizationService>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        IEmulatorRuntimeController controller = provider.GetRequiredService<IEmulatorRuntimeController>();

        Assert.Same(provider.GetRequiredService<CpmViewModel>(), controller);
        Assert.Equal("cpm", controller.MachineId);
        Assert.Equal("cpm", module.Id);
    }
}
