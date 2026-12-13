using System.ComponentModel;
using System.IO;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Modules.AppleLisa;
using WpfApp4.Modules.AppleLisa.Services;
using WpfApp4.Services;
using Xunit.Abstractions;

namespace WpfApp4.Modules.AppleLisa.Tests;

public sealed class AppleLisaModuleTests(ITestOutputHelper output)
{
    private static readonly string[] ProfileIds = ["lisa2-5", "lisa2-10"];
    [Fact]
    public void ModuleRegistersScopedControllerAndMissingRomPreventsStepping()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        new AppleLisaModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        AppleLisaViewModel viewModel = scope.ServiceProvider.GetRequiredService<AppleLisaViewModel>();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        AppleLisaEmulatorSession session = scope.ServiceProvider.GetRequiredService<AppleLisaEmulatorSession>();

        Assert.Same(viewModel, controller);
        Assert.True(Assert.IsAssignableFrom<IEmulatorSerialHost>(viewModel).SerialController.IsSerialAvailable);
        Assert.Equal("applelisa", controller.MachineId);
        Assert.Equal("Motorola 68000 + Lisa MMU", session.CpuArchitecture);
        Assert.Equal(ProfileIds, session.Profiles.Select(profile => profile.Id));

        // The registered session loads roms/applelisa/boot_h.rom when the local dump is installed, so the missing-ROM
        // path is checked on a session with an empty locator instead of depending on the developer's roms/ tree.
        using AppleLisaEmulatorSession withoutRom = new(new StubLocalization(), _ => null);
        Assert.False(withoutRom.HasRom);
        Assert.False(withoutRom.StepFrame());
        Assert.Equal(0, withoutRom.TotalCycles);
        Assert.False(withoutRom.TypeText("1")); // nothing to type without firmware
        Assert.False(withoutRom.SetMouse(4, 4, true)); // and no pointer either
        Assert.False(withoutRom.GetPointerPosition().Valid);
        Assert.False(withoutRom.MovePointerTo(400, 200, false));
        Assert.False(withoutRom.FollowPointer(400, 200));   // the host pointer has nothing to steer without a ROM
        Assert.False(withoutRom.SetPointerButton(true));
        Assert.True(Assert.IsAssignableFrom<IEmulatorPointerInput>(viewModel).SetMouse(1, 1, false) || !session.HasRom);
        Assert.True(Assert.IsAssignableFrom<IEmulatorPointerPosition>(viewModel).GetPointerPosition() is { ScreenWidth: 720, ScreenHeight: 364 });
        Assert.Same(viewModel, scope.ServiceProvider.GetRequiredService<IEmulatorPointerInput>());
        Assert.Same(viewModel, scope.ServiceProvider.GetRequiredService<IEmulatorPointerPosition>());

        // The host pointer over the picture goes through the same sink the shared raster view binds; the calls must not
        // throw, and before the ROM has set its cursor up ($486/$488 still zero) they move nothing.
        Assert.IsAssignableFrom<IHostMouseSink>(viewModel);
        AppleLisaViewModel sink = viewModel;
        Assert.Equal(session.HasRom, sink.HostMouseActive); // nothing to steer without firmware
        sink.HostMouseSync(300, 200);
        sink.HostMouseMove(4, -4);
        sink.HostMouseButtons(true, false);
        sink.HostMouseButtons(false, false);
        Assert.False(session.GetPointerPosition().Valid);
    }

    /// <summary>
    /// The click as the module sees it: with the local boot ROM installed, the pointer is steered onto "STARTUP FROM ..."
    /// with <see cref="AppleLisaEmulatorSession.MovePointerTo"/> and <c>set_mouse</c> with a zero delta and the button down
    /// is the click itself. The ROM answers by leaving its hit loop and drawing the next stage, which the session shows as
    /// a different frame and a program counter outside $FE2D0C-$FE2D34. Skipped when the local ROM is not installed.
    /// </summary>
    [LisaRomFact]
    public void ClickOnTheStartupFromRegionThroughTheSessionLeavesTheHitLoop()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), LisaRom.Path);
        Assert.True(session.HasRom);

        int frames = 0;
        while (frames++ < 1_000 && !session.GetPointerPosition().Valid) Assert.False(session.StepFrame());
        Assert.True(session.GetPointerPosition().Valid, "the ROM has to set its pointer up");

        Assert.True(session.MovePointerTo(420, 182, false)); // onto the "STARTUP FROM ..." region
        for (int i = 0; i < 120 && !session.GetPointerPosition().Reached; i++) _ = session.StepFrame();
        Assert.True(session.GetPointerPosition().Reached, "the servo has to reach the region");
        Assert.Equal((420, 182), (session.GetPointerPosition().X, session.GetPointerPosition().Y));
        int hovered = DarkPixels(session);

        Assert.True(session.SetMouse(0, 0, true)); // the click: a button event and no motion
        for (int i = 0; i < 60; i++) _ = session.StepFrame();
        int afterClick = DarkPixels(session);
        uint pc = ReadProgramCounter(session);
        output.WriteLine($"session click: dark {hovered} -> {afterClick} PC=${pc:X6} frames={frames}");
        Assert.NotEqual(hovered, afterClick);
        Assert.False(pc is >= 0x00FE_2D0C and <= 0x00FE_2D34, $"the hit loop has to be left, PC=${pc:X6}");
        Assert.True(session.GetPointerPosition().LeftButton); // the button is held until the host releases it
    }

    private static uint ReadProgramCounter(AppleLisaEmulatorSession session) =>
        (uint)session.ReadRegisters().First(register => register.Name == "PC").Value;

    private static int DarkPixels(AppleLisaEmulatorSession session)
    {
        long version = 0;
        uint[] pixels = new uint[session.FrameWidth * session.FrameHeight];
        Assert.True(session.TryRender(ref version, pixels));
        int dark = 0;
        foreach (uint pixel in pixels) if ((pixel & 0x00FF_FFFF) != 0x00FF_FFFF) dark++;
        return dark;
    }

    [Fact]
    public void SerialPanelCarriesSccChannelABothWaysAndFollowsARebuiltMachine()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
        StubSerialFactory factory = new();
        SerialLink link = new([factory]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("stub"));
        Assert.False(session.StepFrame()); // no ROM: the cable is served anyway

        Scc8530 scc = session.Machine.Bus.Scc;
        WriteRegister(scc, 5, 0x08);
        scc.WriteData(0, 0x41);
        WriteRegister(scc, 3, 0x01);
        factory.Peripheral!.Input.Enqueue((byte)'B');
        Assert.False(session.StepFrame());

        Assert.Equal((byte)'B', scc.ReadData(0));
        session.PowerCycle();
        Assert.False(session.StepFrame());
        WriteRegister(session.Machine.Bus.Scc, 5, 0x08);
        session.Machine.Bus.Scc.WriteData(0, 0x43);
        Assert.Equal("AC"u8.ToArray(), factory.Peripheral.Received);
    }

    /// <summary>
    /// Version 1 of the save state stored the user context as a whole number per MMU latch, which can be 2 or 3; the current
    /// MMU keeps one bit per latch and refuses anything above 1. The loader therefore masks the two fields of an old file
    /// (<see cref="AppleLisaEmulatorSession"/>, <c>Migrate</c>) instead of rejecting it, and the next save writes version 2.
    /// </summary>
    [Fact]
    public void AnOldSaveStateMigratesItsUserContextBitsInsteadOfFailing()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
        JsonNode state = JsonNode.Parse(session.SaveState())!;
        Assert.Equal(2, state["Version"]!.GetValue<int>());

        state["Version"] = 1; // a file written before the MMU kept one bit per latch
        JsonNode mmu = state["Machine"]!["Bus"]!["Mmu"]!;
        mmu["Segment1Context"] = 3;
        mmu["Segment2Context"] = 2;
        session.LoadState(Encoding.UTF8.GetBytes(state.ToJsonString()));

        JsonNode saved = JsonNode.Parse(session.SaveState())!;
        output.WriteLine($"migrated: version={saved["Version"]!.GetValue<int>()} " +
                         $"latches={saved["Machine"]!["Bus"]!["Mmu"]!["Segment1Context"]!.GetValue<int>()}/" +
                         $"{saved["Machine"]!["Bus"]!["Mmu"]!["Segment2Context"]!.GetValue<int>()}");
        Assert.Equal(2, saved["Version"]!.GetValue<int>());
        Assert.Equal(1, saved["Machine"]!["Bus"]!["Mmu"]!["Segment1Context"]!.GetValue<int>()); // 3 & 1
        Assert.Equal(0, saved["Machine"]!["Bus"]!["Mmu"]!["Segment2Context"]!.GetValue<int>()); // 2 & 1
    }

    /// <summary>A version this build does not know is refused instead of being guessed at.</summary>
    [Fact]
    public void AnUnknownSaveStateVersionIsRefused()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
        JsonNode state = JsonNode.Parse(session.SaveState())!;
        state["Version"] = 3;
        Assert.Throws<InvalidDataException>(() => session.LoadState(Encoding.UTF8.GetBytes(state.ToJsonString())));
    }

    private static void WriteRegister(Scc8530 scc, byte register, byte value)
    {
        scc.WriteControl(0, register);
        scc.WriteControl(0, value);
    }

    /// <summary>The local boot ROM of the Lisa, if the developer has it: the ROM-gated test is skipped otherwise.</summary>
    private static class LisaRom
    {
        internal static readonly string? Found = Find();

        internal static string? Path(string _) => Found;

        private static string? Find()
        {
            for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                string candidate = System.IO.Path.Combine(directory.FullName, "roms", "applelisa", "boot_h.rom");
                if (File.Exists(candidate) && new FileInfo(candidate).Length == 0x4000) return candidate;
            }
            return null;
        }
    }

    private sealed class LisaRomFactAttribute : FactAttribute
    {
        public LisaRomFactAttribute()
        {
            if (LisaRom.Found is null) Skip = "Optional local Apple Lisa boot ROM is not present.";
        }
    }

    private sealed class StubSerialFactory : ISerialPeripheralFactory
    {
        public string Id => "stub";
        public string NameKey => "stub";
        public StubSerialPeripheral? Peripheral { get; private set; }
        public ISerialPeripheral Create() => Peripheral = new StubSerialPeripheral();
    }

    private sealed class StubSerialPeripheral : ISerialPeripheral
    {
        public List<byte> Received { get; } = [];
        public Queue<byte> Input { get; } = new();
        public string Status => "ready";
        public void Receive(byte value) => Received.Add(value);
        public bool TryRead(out byte value) => Input.TryDequeue(out value);
        public void Dispose() { }
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key;
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubSettings : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
