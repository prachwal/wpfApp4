using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.RasterDisplay;
using WpfApp4.Services;
using WpfApp4.Services.Mcp;
using WpfApp4.Services.Modules;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Tests;

public sealed class McpServerTests
{
    private static readonly string[] NesControllerButtonNames = ["A", "B", "Select", "Start", "Up", "Down", "Left", "Right"];
    private static readonly string[] NesStartButtons = ["A", "Start"];

    private sealed class StubRasterController : IRasterDisplayController
    {
        public bool IsRunning { get; private set; }

        public RasterTestPattern Pattern { get; set; }

        public RasterRefreshMode RefreshMode { get; set; }

        public int FrameRateLimit { get; set; } = 60;

        public int DelayFrames { get; set; } = 30;

        public RasterFilterMode FilterMode { get; set; }

        public int CrtStrength { get; set; }

        public RasterRendererMode Renderer { get; set; }

        public RasterRendererMode ActiveRenderer => RasterRendererMode.Managed;

        public RasterRendererReason RendererReason => RasterRendererReason.ManagedRequested;

        public void Play() => IsRunning = true;

        public void Halt() => IsRunning = false;
    }

    private sealed class StubRasterSurface : IRasterDisplaySurface
    {
        private readonly uint[] _pixels;

        public StubRasterSurface(RasterDisplayConfig config)
        {
            Config = config;
            _pixels = new uint[config.Width * config.Height];
            _pixels.AsSpan().Fill(0xFF3366CCu);
        }

        public RasterDisplayConfig Config { get; private set; }

        public RasterDisplayMetrics Metrics => new(60.0, 60.0, 16.6, 42.0, 10, 10, 0);

        public long FrameVersion => 10;

        public event EventHandler<RasterDisplayConfig>? ConfigChanged
        {
            add { }
            remove { }
        }

        public void Configure(RasterDisplayConfig config) => Config = config;

        public void SetPalette(ReadOnlySpan<uint> bgra32Palette) { }

        public Span<uint> AcquireWriteBuffer() => _pixels;

        public void CommitWriteBuffer() { }

        public void SubmitFrameBgra32(ReadOnlySpan<uint> pixels) { }

        public void SubmitFrameBgra32(ReadOnlySpan<byte> bytes, int sourceStrideBytes) { }

        public void SubmitFrameIndexed8(ReadOnlySpan<byte> indices, int sourceStrideBytes) { }

        public void SubmitFrameRgb565(ReadOnlySpan<ushort> pixels, int sourceStridePixels) { }

        public bool TryCopyCurrentFrameBgra32(Span<uint> destination, out RasterDisplayConfig config)
        {
            config = Config;
            if (destination.Length < _pixels.Length)
            {
                return false;
            }

            _pixels.CopyTo(destination);
            return true;
        }

        public void ResetMetrics() { }
    }
    private sealed class StubLogReaderService(IReadOnlyList<LogEntry> entries) : ILogReaderService
    {
        public string LogDirectory => @"C:\Temp\WpfApp4\Logs";

        public Task<IReadOnlyList<LogEntry>> ReadLogsAsync(
            LogLevel? minimumLevel = null,
            string? searchText = null,
            CancellationToken cancellationToken = default)
        {
            IEnumerable<LogEntry> query = entries;
            if (minimumLevel.HasValue)
            {
                query = query.Where(e => e.Level >= minimumLevel.Value);
            }

            if (!string.IsNullOrWhiteSpace(searchText))
            {
                query = query.Where(e =>
                    e.Message.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                    || e.Category.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                    || (e.ExceptionText?.Contains(searchText, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            return Task.FromResult<IReadOnlyList<LogEntry>>(query.ToArray());
        }
    }

    private static McpServerHostedService CreateServer(
        McpServerOptions? mcpOptions = null,
        IReadOnlyList<LogEntry>? logs = null,
        ICommandRegistry? commandRegistry = null,
        IRasterDisplaySurface? rasterSurface = null,
        IEmulatorRuntimeController? emulator = null,
        IRasterDisplayController? rasterController = null,
        IChipDemosController? chipDemos = null,
        ConfigurationStore? configurationStore = null,
        IUserSettingsService? userSettingsService = null)
    {
        AppOptions appOptions = new()
        {
            McpServer = mcpOptions ?? new McpServerOptions { Enabled = true, Port = 51923 }
        };

        ServiceCollection services = new();
        if (rasterSurface is not null)
        {
            services.AddSingleton(rasterSurface);
        }

        if (rasterController is not null)
        {
            services.AddSingleton<IRasterDisplayController>(rasterController);
        }

        if (emulator is not null)
        {
            services.AddSingleton(emulator);
        }

        if (chipDemos is not null)
        {
            services.AddSingleton<IChipDemosController>(chipDemos);
        }

        if (configurationStore is not null)
        {
            services.AddSingleton(configurationStore);
            services.AddSingleton(FakeConfigurable.CatalogOfTheTests);
        }

        if (userSettingsService is not null)
        {
            services.AddSingleton(userSettingsService);
        }

        ServiceProvider provider = services.BuildServiceProvider();

        return new McpServerHostedService(
            Options.Create(appOptions),
            NullLogger<McpServerHostedService>.Instance,
            new StubLogReaderService(logs ?? []),
            new NavigationService(provider),
            commandRegistry ?? new CommandRegistry(),
            ModuleCatalog.Empty,
            new LocalizationService(),
            new ThemeService(),
            new AppVersionProvider(),
            provider);
    }

    [Fact]
    public async Task JsonRpc_InitializePingAndToolsList_ReturnsExpectedCapabilitiesAndTools()
    {
        using McpServerHostedService server = CreateServer();

        string initResponse = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        JsonObject initJson = JsonNode.Parse(initResponse)!.AsObject();
        Assert.Equal("wpfapp4-runtime", initJson["result"]!["serverInfo"]!["name"]!.GetValue<string>());

        string pingResponse = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":2,"method":"ping"}""");
        JsonObject pingJson = JsonNode.Parse(pingResponse)!.AsObject();
        Assert.NotNull(pingJson["result"]);

        string toolsResponse = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}""");
        JsonArray tools = JsonNode.Parse(toolsResponse)!["result"]!["tools"]!.AsArray();
        string[] names = tools.Select(t => t!["name"]!.GetValue<string>()).ToArray();

        Assert.Collection(
            names,
            n => Assert.Equal("app", n),
            n => Assert.Equal("ui", n),
            n => Assert.Equal("machines", n),
            n => Assert.Equal("emu", n),
            n => Assert.Equal("emu_debug", n),
            n => Assert.Equal("emu_media", n),
            n => Assert.Equal("media", n),
            n => Assert.Equal("music", n),
            n => Assert.Equal("tools", n));
    }

    [Fact]
    public async Task ToolsList_SerialInterfaceIdEnum_IsTheSharedInterfaceIdList()
    {
        using McpServerHostedService server = CreateServer();

        string response = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":5,"method":"tools/list"}""");
        JsonObject tool = JsonNode.Parse(response)!["result"]!["tools"]!.AsArray()
            .Select(t => t!.AsObject()).Single(t => t["name"]!.GetValue<string>() == "emu");

        string[] enumValues = tool["inputSchema"]!["properties"]!["interfaceId"]!["enum"]!.AsArray()
            .Select(a => a!.GetValue<string>()).ToArray();
        Assert.Equal(SerialInterfaceIds.C64, enumValues);
    }

    [Fact]
    public async Task StateRefusal_ReturnsSuccessFalseWithTheLocalizedReason()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"quicksave"}""");

        Assert.False(isError);
        Assert.False(payload["success"]!.GetValue<bool>());
        Assert.Equal(emulator.StateRefusal, payload["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task ToolsList_EmulatorControlSchema_DeclaresDebuggerAndStateActions()
    {
        using McpServerHostedService server = CreateServer();

        string response = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":4,"method":"tools/list"}""");
        JsonArray tools = JsonNode.Parse(response)!["result"]!["tools"]!.AsArray();
        JsonObject emuTool = tools.Select(t => t!.AsObject()).Single(t => t["name"]!.GetValue<string>() == "emu");
        JsonObject debugTool = tools.Select(t => t!.AsObject()).Single(t => t["name"]!.GetValue<string>() == "emu_debug");

        string[] emuActions = emuTool["inputSchema"]!["properties"]!["action"]!["enum"]!.AsArray()
            .Select(a => a!.GetValue<string>()).ToArray();
        foreach (string expected in new[]
                 {
                     "quicksave", "quickload", "save_state", "load_state",
                     "set_display", "set_speed", "set_joystick", "nes_set_buttons",
                     "set_expansion", "printer_raw"
                 })
        {
            Assert.Contains(expected, emuActions);
        }

        string[] debugActions = debugTool["inputSchema"]!["properties"]!["action"]!["enum"]!.AsArray()
            .Select(a => a!.GetValue<string>()).ToArray();
        foreach (string expected in new[]
                 {
                     "debug_open", "debug_close", "debug_step", "debug_bp_toggle", "debug_bp_clear",
                     "debug_inspect", "debug_read_memory",
                     "nes_ppu_state", "nes_ppu_palette", "nes_ppu_oam", "nes_ppu_nametables", "nes_ppu_patterns"
                 })
        {
            Assert.Contains(expected, debugActions);
        }

        JsonObject debugProperties = debugTool["inputSchema"]!["properties"]!.AsObject();
        Assert.True(debugProperties.ContainsKey("address"));
        Assert.True(debugProperties.ContainsKey("count"));
        string[] nesButtons = emuTool["inputSchema"]!["properties"]!["nesButtons"]!["items"]!["enum"]!.AsArray()
            .Select(button => button!.GetValue<string>()).ToArray();
        Assert.Equal(NesControllerButtonNames, nesButtons);
    }

    [Fact]
    public async Task ToolsList_MachineFirmwareSchema_ExposesExpansionCardRomActions()
    {
        using McpServerHostedService server = CreateServer();
        JsonArray tools = JsonNode.Parse(await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":7,"method":"tools/list"}"""))!["result"]!["tools"]!.AsArray();
        JsonObject tool = tools.Select(t => t!.AsObject()).Single(t => t["name"]!.GetValue<string>() == "machines");
        JsonObject schema = tool["inputSchema"]!.AsObject();

        string[] actions = schema["properties"]!["action"]!["enum"]!.AsArray().Select(a => a!.GetValue<string>()).ToArray();
        Assert.Contains("firmware", actions);
        Assert.Contains("configure", actions);
        Assert.Contains("verify_profile", actions);
        Assert.True(schema["properties"]!.AsObject().ContainsKey("cardId"));
        Assert.True(schema["properties"]!.AsObject().ContainsKey("pageId"));
        Assert.True(schema["properties"]!.AsObject().ContainsKey("subAction"));
    }

    [Fact]
    public async Task ToolsList_EmulatorMediaSchema_ExposesDiskTapeAndProgramActions()
    {
        using McpServerHostedService server = CreateServer();
        JsonArray tools = JsonNode.Parse(await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":8,"method":"tools/list"}"""))!["result"]!["tools"]!.AsArray();
        JsonObject tool = tools.Select(t => t!.AsObject()).Single(t => t["name"]!.GetValue<string>() == "emu_media");
        JsonObject properties = tool["inputSchema"]!["properties"]!.AsObject();

        string[] actions = properties["action"]!["enum"]!.AsArray().Select(a => a!.GetValue<string>()).ToArray();
        Assert.Contains("disk_insert", actions);
        Assert.Contains("harddisk_insert", actions);
        Assert.Contains("tape_load", actions);
        Assert.Contains("program_load", actions);
        Assert.True(properties.ContainsKey("filePath"));
        Assert.True(properties.ContainsKey("driveIndex"));
    }

    [Fact]
    public async Task MachineFirmware_CardRomSelectionReturnsCardStatus()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "machine_firmware",
            """{"action":"card_select_rom","cardId":"silentype","filePath":"C:\\roms\\silentype.bin"}""");

        Assert.False(isError);
        Assert.True(payload["success"]!.GetValue<bool>());
        Assert.Equal("silentype", emulator.LastCardFirmwareId);
        Assert.Equal("C:\\roms\\silentype.bin", emulator.LastCardFirmwarePath);
        Assert.Equal("silentype", payload["cardFirmware"]![0]!["cardId"]!.GetValue<string>());
        Assert.Equal("C:\\roms\\silentype.bin", payload["cardFirmware"]![0]!["filePath"]!.GetValue<string>());

        (bool clearError, JsonObject cleared) = await CallToolAsync(server, "machine_firmware",
            """{"action":"card_clear_rom","cardId":"silentype"}""");
        Assert.False(clearError);
        Assert.Null(emulator.LastCardFirmwarePath);
        Assert.Null(cleared["cardFirmware"]![0]!["filePath"]);
    }

    [Fact]
    public async Task EmulatorControl_PrinterRaw_ReturnsCapturedBytesAsBase64()
    {
        FakeEmulator emulator = new() { PrinterBytes = [0x41, 0x0D, 0x0A] };
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"printer_raw"}""");

        Assert.False(isError);
        Assert.Equal(Convert.ToBase64String([0x41, 0x0D, 0x0A]), payload["printerRaw"]!.GetValue<string>());
        Assert.Equal(3, payload["printer"]!["status"]!["bytesReceived"]!.GetValue<int>());
    }

    [Fact]
    public async Task NesSetButtons_HoldsUntilEmptyListAndRejectsUnknownNames()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool heldError, JsonObject held) = await CallToolAsync(server, "emulator_control",
            """{"action":"nes_set_buttons","port":2,"nesButtons":["A","Start"]}""");

        Assert.False(heldError);
        Assert.Equal(2, emulator.NesPort);
        Assert.Equal(NesStartButtons, emulator.NesButtons);
        Assert.True(held["success"]!.GetValue<bool>());

        (bool unknownError, _) = await CallToolAsync(server, "emulator_control",
            """{"action":"nes_set_buttons","port":2,"nesButtons":["Turbo"]}""");
        Assert.True(unknownError);
        Assert.Equal(NesStartButtons, emulator.NesButtons);

        (bool releaseError, _) = await CallToolAsync(server, "emulator_control",
            """{"action":"nes_set_buttons","port":2,"nesButtons":[]}""");

        Assert.False(releaseError);
        Assert.Empty(emulator.NesButtons);
    }

    [Fact]
    public async Task NesPpuState_ActionReportsCurrentRaster()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool error, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            """{"action":"nes_ppu_state"}""");

        Assert.False(error);
        Assert.Equal(241, payload["nesPpuState"]!["scanline"]!.GetValue<int>());
        Assert.Equal(7, payload["nesPpuState"]!["dot"]!.GetValue<int>());
        Assert.Equal(42, payload["nesPpuState"]!["frameCount"]!.GetValue<long>());
    }

    [Fact]
    public async Task PcmWriteDiagnostics_AreEnabledSnapshottedAndDisabled()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool enableError, JsonObject enabled) = await CallToolAsync(server, "emulator_control", """{"action":"pcm_diagnostics_enable"}""");
        Assert.False(enableError);
        Assert.True(emulator.PcmDiagnosticsEnabled);
        Assert.True(emulator.PcmDiagnosticsReset);
        Assert.Equal(123, enabled["pcmWriteDiagnostics"]!["timestamp"]!.GetValue<long>());
        Assert.Equal(1, enabled["pcmWriteDiagnostics"]!["rings"]![0]!["dropped"]!.GetValue<long>());
        Assert.Equal(4, enabled["pcmWriteDiagnostics"]!["rings"]![0]!["missing"]!.GetValue<long>());
        Assert.Equal(8, enabled["pcmWriteDiagnostics"]!["rings"]![0]!["buffered"]!.GetValue<int>());

        (bool snapshotError, JsonObject snapshot) = await CallToolAsync(server, "emulator_control", """{"action":"pcm_diagnostics_snapshot"}""");
        Assert.False(snapshotError);
        Assert.Equal("pc-speaker", snapshot["pcmWriteDiagnostics"]!["rings"]![0]!["device"]!.GetValue<string>());

        (bool disableError, _) = await CallToolAsync(server, "emulator_control", """{"action":"pcm_diagnostics_disable"}""");
        Assert.False(disableError);
        Assert.False(emulator.PcmDiagnosticsEnabled);
        Assert.False(emulator.PcmDiagnosticsReset);
    }

    [Fact]
    public async Task NesPpuMemoryActions_ReturnBase64Captures()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());

        foreach ((string action, int length) in new[]
        {
            ("nes_ppu_palette", 32),
            ("nes_ppu_oam", 256),
            ("nes_ppu_nametables", 4096),
            ("nes_ppu_patterns", 8192)
        })
        {
            (bool error, JsonObject payload) = await CallToolAsync(server, "emulator_control", $$"""{"action":"{{action}}"}""");

            Assert.False(error);
            Assert.Equal(length, Convert.FromBase64String(payload["nesPpuData"]!.GetValue<string>()).Length);
        }
    }

    [Fact]
    public async Task EmulatorControl_VideoConnectionAndPrinterFile_ReportTheCurrentValue()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool videoError, JsonObject video) = await CallToolAsync(server, "emulator_control",
            """{"action":"set_video_connection","videoConnection":"composite"}""");
        Assert.False(videoError);
        Assert.Equal("composite", video["videoConnection"]!.GetValue<string>());

        (bool badVideoError, _) = await CallToolAsync(server, "emulator_control",
            """{"action":"set_video_connection","videoConnection":"pal"}""");
        Assert.True(badVideoError);
        Assert.Equal("composite", emulator.VideoConnection);

        (bool attachError, JsonObject attached) = await CallToolAsync(server, "emulator_control",
            """{"action":"printer_file_attach","filePath":"C:\\out\\kaypro.txt"}""");
        Assert.False(attachError);
        Assert.Equal("C:\\out\\kaypro.txt", attached["printerFile"]!.GetValue<string>());

        (bool lockedError, _) = await CallToolAsync(server, "emulator_control",
            """{"action":"printer_file_attach","filePath":"C:\\locked"}""");
        Assert.True(lockedError);
        Assert.Equal("C:\\out\\kaypro.txt", emulator.PrinterOutputFile);

        (bool detachError, JsonObject detached) = await CallToolAsync(server, "emulator_control", """{"action":"printer_file_detach"}""");
        Assert.False(detachError);
        Assert.Null(detached["printerFile"]);
    }

    [Fact]
    public async Task ToolsList_VideoConnectionActionIsDeclaredOnEmu()
    {
        using McpServerHostedService server = CreateServer();

        string response = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":5,"method":"tools/list"}""");
        JsonArray tools = JsonNode.Parse(response)!["result"]!["tools"]!.AsArray();
        JsonObject tool = tools.Select(t => t!.AsObject()).Single(t => t["name"]!.GetValue<string>() == "emu");
        JsonObject properties = tool["inputSchema"]!["properties"]!.AsObject();

        Assert.True(properties.ContainsKey("videoConnection"));
        Assert.Contains("set_video_connection", properties["action"]!["enum"]!.AsArray().Select(a => a!.GetValue<string>()));
    }

    /// <summary>Records what the chip demos tool asks for; the real page is tested in the module's own tests.</summary>
    private sealed class RecordingChipDemos : IChipDemosController
    {
        private static readonly ChipDemoInfo Speaker = new(
            "pit8253.speaker",
            "PIT + PPI speaker",
            "PC speaker",
            "PIT 8253 + PPI 8255",
            "IBM PC",
            "Sound",
            1_193_182,
            ["Audio"],
            [new ChipDemoScenarioInfo("tone", "Tone", "A tone.")],
            []);

        public List<string> Calls { get; } = [];

        public IReadOnlyList<ChipDemoInfo> Catalog { get; } = [Speaker];

        public ChipDemoStatusInfo GetStatus(int maxEvents)
        {
            Calls.Add("status:" + maxEvents);
            return new ChipDemoStatusInfo(null, null, "Inactive", false, null, [], [], [], [], [], null, null);
        }

        public void Run(string demoId, string? scenarioId, string mode) => Calls.Add($"run:{demoId}:{scenarioId}:{mode}");

        public void StopRun() => Calls.Add("stop");

        public ChipDemoVerdictInfo? GetResult(string demoId)
        {
            Calls.Add("result:" + demoId);
            return null;
        }

        public void SetParameter(string demoId, string key, double value) => Calls.Add($"param:{demoId}:{key}:{value}");

        public ChipDemoFrameInfo? GetFrame(string demoId)
        {
            Calls.Add("frame:" + demoId);
            return demoId == "pit8253.speaker"
                ? new ChipDemoFrameInfo(2, 2, 2, 2, 1.0, 7, [0xFFFF0000u, 0xFF00FF00u, 0xFF0000FFu, 0xFFFFFFFFu])
                : null;
        }
    }

    [Fact]
    public async Task ChipDemos_FrameAction_ReturnsPngOrWritesFile()
    {
        RecordingChipDemos demos = new();
        using McpServerHostedService server = CreateServer(chipDemos: demos);

        (bool error, JsonObject frame) = await CallToolAsync(server, "chip_demos", """{"action":"frame","demo":"pit8253.speaker"}""");
        Assert.False(error);
        Assert.Equal(2, frame["width"]!.GetValue<int>());
        Assert.Equal(7L, frame["version"]!.GetValue<long>());
        byte[] png = Convert.FromBase64String(frame["pngBase64"]!.GetValue<string>());
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png.Take(4).ToArray());
        Assert.Null(frame["savedPath"]?.GetValue<string?>());

        string path = Path.Combine(Path.GetTempPath(), $"chip-frame-{Guid.NewGuid():N}.png");
        try
        {
            JsonObject args = new() { ["action"] = "frame", ["demo"] = "pit8253.speaker", ["filePath"] = path };
            (bool fileError, JsonObject saved) = await CallToolAsync(server, "chip_demos", args.ToJsonString());
            Assert.False(fileError);
            Assert.Equal(path, saved["savedPath"]!.GetValue<string>());
            Assert.Null(saved["pngBase64"]?.GetValue<string?>());
            Assert.Equal(png, await File.ReadAllBytesAsync(path));
        }
        finally
        {
            File.Delete(path);
        }

        (bool missingError, _) = await CallToolAsync(server, "chip_demos", """{"action":"frame","demo":"pit8253.modes"}""");
        Assert.True(missingError);
        Assert.Contains("frame:pit8253.modes", demos.Calls);
    }

    [Fact]
    public async Task ChipDemos_ToolSchemaComesFromTheCatalog_AndActionsReachTheController()
    {
        RecordingChipDemos demos = new();
        using McpServerHostedService server = CreateServer(chipDemos: demos);

        string toolsResponse = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}""");
        JsonObject tool = JsonNode.Parse(toolsResponse)!["result"]!["tools"]!.AsArray()
            .Single(t => t!["name"]!.GetValue<string>() == "tools")!.AsObject();
        string[] targets = [.. tool["inputSchema"]!["properties"]!["target"]!["enum"]!.AsArray().Select(t => t!.GetValue<string>())];
        Assert.Contains("chip_demos", targets);

        (bool runError, JsonObject run) = await CallToolAsync(server, "tools", """{"target":"chip_demos","action":"run","demo":"pit8253.speaker","mode":"auto"}""");
        Assert.False(runError);
        Assert.True(run["accepted"]!.GetValue<bool>());
        Assert.Contains("run:pit8253.speaker::auto", demos.Calls);

        (bool paramError, _) = await CallToolAsync(server, "chip_demos", """{"action":"set_param","demo":"pit8253.speaker","key":"frequencyHz","value":440}""");
        Assert.False(paramError);
        Assert.Contains("param:pit8253.speaker:frequencyHz:440", demos.Calls);

        (bool missingError, _) = await CallToolAsync(server, "chip_demos", """{"action":"run"}""");
        Assert.True(missingError);

        (bool unknownError, _) = await CallToolAsync(server, "chip_demos", """{"action":"fly"}""");
        Assert.True(unknownError);
    }

    private static async Task<(bool IsError, JsonObject Payload)> CallToolAsync(McpServerHostedService server, string tool, string argumentsJson)
    {
        JsonObject request = new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 9,
            ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonNode.Parse(argumentsJson) }
        };
        JsonObject result = JsonNode.Parse(await server.HandleJsonRpcAsync(request.ToJsonString()))!["result"]!.AsObject();
        string text = result["content"]![0]!["text"]!.GetValue<string>();
        return (result["isError"]!.GetValue<bool>(), JsonNode.Parse(text)!.AsObject());
    }

    [Fact]
    public async Task EmulatorControl_SetDisplaySpeedAndJoystick_AppliesThroughContracts()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool displayError, JsonObject display) = await CallToolAsync(server, "emulator_control",
            """{"action":"set_display","showScanlines":true,"frameBlending":true,"phosphorMode":"amber"}""");
        Assert.False(displayError);
        Assert.True(emulator.ShowScanlines);
        Assert.True(emulator.EnableFrameBlending);
        Assert.Equal(MonitorPhosphorMode.Amber, emulator.PhosphorMode);
        Assert.Equal("Amber", display["display"]!["phosphorMode"]!.GetValue<string>());
        Assert.Equal("80x25", display["display"]!["mode"]!.GetValue<string>());

        (bool crtError, JsonObject crt) = await CallToolAsync(server, "emulator_control",
            """{"action":"set_display","crtStrength":60,"colorBleed":35,"saturation":120,"phosphorDecay":45,"crtCurvature":55,"crtGlow":70}""");
        Assert.False(crtError);
        Assert.Equal((60, 35, 120, 45, 55, 70), (emulator.CrtStrength, emulator.ColorBleed, emulator.Saturation, emulator.PhosphorDecay, emulator.CrtCurvature, emulator.CrtGlow));
        Assert.Equal(60, crt["display"]!["crtStrength"]!.GetValue<int>());
        Assert.Equal(35, crt["display"]!["colorBleed"]!.GetValue<int>());
        Assert.Equal(120, crt["display"]!["saturation"]!.GetValue<int>());
        Assert.Equal(45, crt["display"]!["phosphorDecay"]!.GetValue<int>());
        Assert.Equal(55, crt["display"]!["crtCurvature"]!.GetValue<int>());
        Assert.Equal(70, crt["display"]!["crtGlow"]!.GetValue<int>());
        Assert.True(emulator.ShowScanlines); // untouched by a call that does not name it

        (bool speedError, JsonObject speed) = await CallToolAsync(server, "emulator_control", """{"action":"set_speed","speed":"unlimited"}""");
        Assert.False(speedError);
        Assert.True(emulator.IsUnlimitedSpeed);
        Assert.Equal("unlimited", speed["speed"]!.GetValue<string>());

        (bool joystickError, _) = await CallToolAsync(server, "emulator_control", """{"action":"set_joystick","port":2,"buttons":["up","fire"]}""");
        Assert.False(joystickError);
        Assert.Equal((2, true, false, false, false, true), emulator.Joystick);
    }

    [Theory]
    [InlineData("""{"action":"set_display"}""")]
    [InlineData("""{"action":"set_display","showScanlines":true,"phosphorMode":"pink"}""")]
    [InlineData("""{"action":"set_display","showScanlines":true,"crtStrength":101}""")]
    [InlineData("""{"action":"set_display","showScanlines":true,"colorBleed":-1}""")]
    [InlineData("""{"action":"set_display","showScanlines":true,"saturation":201}""")]
    [InlineData("""{"action":"set_display","showScanlines":true,"phosphorDecay":101}""")]
    [InlineData("""{"action":"set_display","showScanlines":true,"crtCurvature":-1}""")]
    [InlineData("""{"action":"set_display","showScanlines":true,"crtGlow":101}""")]
    [InlineData("""{"action":"set_speed","speed":"warp"}""")]
    [InlineData("""{"action":"set_joystick","buttons":["up","jump"]}""")]
    [InlineData("""{"action":"set_joystick","port":7,"buttons":[]}""")]
    [InlineData("""{"action":"set_joystick"}""")]
    [InlineData("""{"action":"debug_read_memory"}""")]
    [InlineData("""{"action":"debug_read_memory","address":0,"length":5000}""")]
    [InlineData("""{"action":"debug_read_memory","address":65536}""")]
    public async Task EmulatorControl_InvalidArguments_ReturnErrorWithoutChangingState(string arguments)
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, _) = await CallToolAsync(server, "emulator_control", arguments);

        Assert.True(isError);
        Assert.False(emulator.ShowScanlines);
        Assert.False(emulator.IsUnlimitedSpeed);
        Assert.Equal(default, emulator.Joystick);
    }

    [Fact]
    public async Task EmulatorControl_DebugReadMemory_ReturnsHexClampedToAddressSpace()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            """{"action":"debug_read_memory","address":65534,"length":16}""");

        Assert.False(isError);
        Assert.Equal(65534, payload["memory"]!["address"]!.GetValue<int>());
        Assert.Equal("FEFF", payload["memory"]!["hex"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("16515072")]
    [InlineData("\"$FC0000\"")]
    [InlineData("4278190080")]
    [InlineData("\"$FF000000\"")]
    public async Task EmulatorControl_DebugReadMemory_PassesHighAddressToDebugger(string address)
    {
        FakeEmulator emulator = new() { MaximumDebugAddress = uint.MaxValue };
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            $$"""{"action":"debug_read_memory","address":{{address}},"length":4}""");

        Assert.False(isError);
        uint expected = address.Contains("FF000000", StringComparison.Ordinal) || address == "4278190080" ? 0xFF00_0000u : 0xFC_0000u;
        Assert.Equal(expected, payload["memory"]!["address"]!.GetValue<uint>());
        Assert.Equal("00010203", payload["memory"]!["hex"]!.GetValue<string>());
        Assert.Equal(expected, emulator.LastMemoryReadAddress);
    }

    [Fact]
    public async Task EmulatorControl_DebugInspect_PassesCodeBitness()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());
        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            """{"action":"debug_inspect","address":"$FF000000","codeBitness":32}""");
        Assert.True(isError); // The fake's address space ends at 65535.

        (isError, payload) = await CallToolAsync(server, "emulator_control",
            """{"action":"debug_inspect","address":123,"codeBitness":32}""");
        Assert.False(isError);
        Assert.Equal("123:32", payload["disassembly"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(0u, 4)]
    [InlineData(uint.MaxValue, 1)]
    public async Task EmulatorControl_DebugReadMemory_HandlesFullUintAddressSpace(uint address, int length)
    {
        FakeEmulator emulator = new() { MaximumDebugAddress = uint.MaxValue };
        using McpServerHostedService server = CreateServer(emulator: emulator);
        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            System.Text.Json.JsonSerializer.Serialize(new { action = "debug_read_memory", address, length = 4 }));
        Assert.False(isError);
        Assert.Equal(length, payload["memory"]!["length"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(0xFF_FFFF, 16777216)]
    [InlineData(0x0F_FFFF, 1048576)]
    public async Task EmulatorControl_DebugReadMemory_ReturnsErrorBeyondMachineAddressSpace(uint maximum, int address)
    {
        FakeEmulator emulator = new() { MaximumDebugAddress = maximum };
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, _) = await CallToolAsync(server, "emulator_control",
            $$"""{"action":"debug_read_memory","address":{{address}}}""");

        Assert.True(isError);
        Assert.Null(emulator.LastMemoryReadAddress);
    }

    [Fact]
    public async Task EmulatorControl_DebugInspectUsesFullProgramCounter()
    {
        FakeEmulator emulator = new() { MaximumDebugAddress = 0xFF_FFFF, DebugProgramCounter = 0xFC_0008 };
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            """{"action":"debug_inspect"}""");

        Assert.False(isError);
        Assert.Equal("$FC0008", payload["disassembly"]!.GetValue<string>());
    }

    [Fact]
    public async Task EmulatorControl_SetExpansion_AttachesAndListsDevices()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool error, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            """{"action":"set_expansion","expansionId":"sound","attached":true}""");

        Assert.False(error);
        Assert.True(payload["success"]!.GetValue<bool>());
        Assert.True(emulator.IsAttached("sound"));
        JsonObject listed = payload["expansions"]!.AsArray().Select(e => e!.AsObject()).Single(e => e["id"]!.GetValue<string>() == "sound");
        Assert.Equal("Fake sound", listed["name"]!.GetValue<string>());
        Assert.True(listed["attached"]!.GetValue<bool>());
        Assert.True(listed["available"]!.GetValue<bool>());
    }

    [Fact]
    public async Task EmulatorControl_ReportsFujiNetStatus()
    {
        FakeEmulator emulator = new() { FujiNetStatus = new(9997, true, "31 52 01 00", 2) };
        using McpServerHostedService server = CreateServer(emulator: emulator);
        (bool error, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            """{"action":"set_expansion","expansionId":"sound","attached":true}""");
        Assert.False(error);
        Assert.Equal(9997, payload["fujiNet"]!["port"]!.GetValue<int>());
        Assert.True(payload["fujiNet"]!["connected"]!.GetValue<bool>());
        Assert.Equal("31 52 01 00", payload["fujiNet"]!["lastFrame"]!.GetValue<string>());
        Assert.Equal(2, payload["fujiNet"]!["timeouts"]!.GetValue<int>());
    }

    [Fact]
    public async Task EmulatorControl_ReportsRrNetStatus()
    {
        FakeEmulator emulator = new() { RrNetStatus = new("02:00:00:00:00:01", 3, 4, 5, "internal") };
        using McpServerHostedService server = CreateServer(emulator: emulator);
        (bool error, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            """{"action":"set_expansion","expansionId":"sound","attached":true}""");
        Assert.False(error);
        Assert.Equal("02:00:00:00:00:01", payload["rrNet"]!["macAddress"]!.GetValue<string>());
        Assert.Equal("internal", payload["rrNet"]!["network"]!.GetValue<string>());
        Assert.Equal(3, payload["rrNet"]!["sentFrames"]!.GetValue<int>());
        Assert.Equal(4, payload["rrNet"]!["receivedFrames"]!.GetValue<int>());
        Assert.Equal(5, payload["rrNet"]!["droppedFrames"]!.GetValue<int>());
    }

    [Fact]
    public async Task EmulatorControl_ReportsWiC64Status()
    {
        FakeEmulator emulator = new() { WiC64Status = new(0x21, "example.test:23", 0, false) };
        using McpServerHostedService server = CreateServer(emulator: emulator);
        (bool error, JsonObject payload) = await CallToolAsync(server, "emulator_control",
            """{"action":"set_expansion","expansionId":"sound","attached":true}""");
        Assert.False(error);
        Assert.Equal(0x21, payload["wiC64"]!["lastCommand"]!.GetValue<int>());
        Assert.Equal("example.test:23", payload["wiC64"]!["lastAddress"]!.GetValue<string>());
        Assert.Equal(0, payload["wiC64"]!["lastStatus"]!.GetValue<int>());
        Assert.False(payload["wiC64"]!["isBusy"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("""{"action":"set_expansion"}""", "expansionId")]
    [InlineData("""{"action":"set_expansion","expansionId":"sound"}""", "attached")]
    [InlineData("""{"action":"set_expansion","expansionId":"printer","attached":true}""", "joystick, sound, builtin")]
    [InlineData("""{"action":"set_expansion","expansionId":"builtin","attached":true}""", "Already built in.")]
    public async Task EmulatorControl_SetExpansion_InvalidRequests_ExplainWhy(string arguments, string reason)
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool error, JsonObject payload) = await CallToolAsync(server, "emulator_control", arguments);

        Assert.True(error);
        Assert.Contains(reason, payload["error"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.False(emulator.IsAttached("sound"));
        Assert.False(emulator.IsAttached("builtin"));
    }

    [Fact]
    public async Task EmulatorControl_SetJoystick_ReportsWhyTheJoystickIsUnavailable()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);
        _ = await CallToolAsync(server, "emulator_control", """{"action":"set_expansion","expansionId":"joystick","attached":false}""");

        (bool error, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"set_joystick","buttons":["fire"]}""");

        Assert.True(error);
        Assert.Equal("Fake joystick interface is not attached.", payload["error"]!.GetValue<string>());
        Assert.Equal(default, emulator.Joystick);
    }

    [Fact]
    public async Task EmulatorMedia_Microdrive_InsertsEjectsAndExplainsFailures()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());

        (bool error, JsonObject inserted) = await CallToolAsync(server, "emulator_media",
            """{"action":"microdrive_insert","filePath":"tape.mdr"}""");
        Assert.False(error);
        Assert.Equal("tape.mdr", inserted["microdrives"]![0]!["cartridge"]!.GetValue<string>());
        Assert.True(inserted["microdrives"]![0]!["writeProtected"]!.GetValue<bool>());

        (bool failed, JsonObject reason) = await CallToolAsync(server, "emulator_media",
            """{"action":"microdrive_insert","filePath":"tape.mdr","driveIndex":3}""");
        Assert.True(failed);
        Assert.Equal("No such drive.", reason["error"]!.GetValue<string>());

        (bool ejectError, JsonObject ejected) = await CallToolAsync(server, "emulator_media", """{"action":"microdrive_eject"}""");
        Assert.False(ejectError);
        Assert.Null(ejected["microdrives"]![0]!["cartridge"]);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData(" 1\r")]
    public async Task EmulatorControl_SendText_AcceptsWhitespaceKeys(string text)
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);
        string arguments = new JsonObject { ["action"] = "send_text", ["text"] = text }.ToJsonString();

        (bool error, _) = await CallToolAsync(server, "emulator_control", arguments);

        Assert.False(error);
        Assert.Equal([text], emulator.Typed);
    }

    [Theory]
    [InlineData("""{"action":"send_text"}""")]
    [InlineData("""{"action":"send_text","text":""}""")]
    public async Task EmulatorControl_SendText_RejectsMissingText(string arguments)
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool error, _) = await CallToolAsync(server, "emulator_control", arguments);

        Assert.True(error);
        Assert.Empty(emulator.Typed);
    }

    [Fact]
    public async Task EmulatorControl_SendText_ARefusalSaysWhy()
    {
        FakeEmulator emulator = new() { RefusesText = true };
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool error, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"send_text","text":"HELLO"}""");

        Assert.False(error);
        Assert.False(payload["success"]!.GetValue<bool>());
        Assert.Contains("256", payload["reason"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5001)]
    public async Task KeyboardSend_HoldMsOutOfRange_IsRejected(int holdMs)
    {
        using McpServerHostedService server = CreateServer();

        (bool error, JsonObject payload) = await CallToolAsync(server, "keyboard_send",
            $$"""{"keys":"Down","toElement":true,"holdMs":{{holdMs}}}""");

        Assert.True(error);
        Assert.Contains("holdMs", payload["error"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmulatorMedia_Microdrive_NewSaveAndProtect()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());

        (bool newError, JsonObject created) = await CallToolAsync(server, "emulator_media", """{"action":"microdrive_new","filePath":"blank.mdr"}""");
        Assert.False(newError);
        Assert.True(created["microdrives"]![0]!["unsavedChanges"]!.GetValue<bool>());

        (bool saveError, JsonObject saved) = await CallToolAsync(server, "emulator_media", """{"action":"microdrive_save"}""");
        Assert.False(saveError);
        Assert.False(saved["microdrives"]![0]!["unsavedChanges"]!.GetValue<bool>());

        (bool missing, _) = await CallToolAsync(server, "emulator_media", """{"action":"microdrive_protect"}""");
        Assert.True(missing);
        (bool protectError, JsonObject locked) = await CallToolAsync(server, "emulator_media", """{"action":"microdrive_protect","writeProtected":true}""");
        Assert.False(protectError);
        Assert.True(locked["microdrives"]![0]!["writeProtected"]!.GetValue<bool>());

        (bool noPath, _) = await CallToolAsync(server, "emulator_media", """{"action":"microdrive_new"}""");
        Assert.True(noPath);
    }

    [Fact]
    public async Task EmulatorControl_Status_ReportsTheNetworkCardReadOnly_AndOffersNoActionToConnect()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"status"}""");

        Assert.False(isError);
        JsonNode network = payload["network"]!;
        Assert.Equal("net-none", network["backend"]!.GetValue<string>());
        Assert.Equal("net-slirp", network["requestedBackend"]!.GetValue<string>());
        Assert.False(network["connected"]!.GetValue<bool>());
        Assert.False(network["consent"]!.GetValue<bool>()); // read only: the user's box in the panel, no action sets it
        Assert.False(network["allowLocalTargets"]!.GetValue<bool>());
        Assert.False(network["allowPrivateTargets"]!.GetValue<bool>());
        Assert.Equal(768, network["basePort"]!.GetValue<int>());
        Assert.Equal(10, network["irq"]!.GetValue<int>());
        Assert.Equal(3, network["txFrames"]!.GetValue<long>());
        Assert.Equal("52:54:00:12:34:56", network["mac"]!.GetValue<string>());
    }

    [Fact]
    public async Task EmulatorMedia_CdRom_InsertsEjectsAndReportsTheDisc()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());

        (bool insertError, JsonObject inserted) = await CallToolAsync(server, "emulator_media", """{"action":"cdrom_insert","filePath":"disc.iso"}""");
        Assert.False(insertError);
        Assert.True(inserted["success"]!.GetValue<bool>());
        Assert.Equal("disc.iso", inserted["cdRom"]!["image"]!.GetValue<string>());
        Assert.True(inserted["cdRom"]!["hasDisc"]!.GetValue<bool>());

        (bool refused, JsonObject reason) = await CallToolAsync(server, "emulator_media", """{"action":"cdrom_insert","filePath":"disc.txt"}""");
        Assert.False(refused);
        Assert.False(reason["success"]!.GetValue<bool>());
        Assert.Equal("Not a CD image.", reason["cdRomError"]!.GetValue<string>());

        (bool noPath, _) = await CallToolAsync(server, "emulator_media", """{"action":"cdrom_insert"}""");
        Assert.True(noPath);

        (bool ejectError, JsonObject ejected) = await CallToolAsync(server, "emulator_media", """{"action":"cdrom_eject"}""");
        Assert.False(ejectError);
        Assert.False(ejected["cdRom"]!["hasDisc"]!.GetValue<bool>());
    }

    [Fact]
    public async Task EmulatorMedia_CartridgeInsertAndEject_UsesCartridgeContract()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());

        (bool insertError, JsonObject inserted) = await CallToolAsync(server, "emulator_media",
            """{"action":"cartridge_insert","filePath":"game.rom"}""");
        Assert.False(insertError);
        Assert.True(inserted["cartridgeInserted"]!.GetValue<bool>());

        (bool ejectError, JsonObject ejected) = await CallToolAsync(server, "emulator_media", """{"action":"cartridge_eject"}""");
        Assert.False(ejectError);
        Assert.False(ejected["cartridgeInserted"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("""{"action":"serial_configure","baud":14400}""", "baud", "50, 110")]
    [InlineData("""{"action":"serial_configure","baud":0}""", "baud", "50, 110")]
    [InlineData("""{"action":"serial_configure","format":"8M1"}""", "format", "8N1")]
    [InlineData("""{"action":"serial_configure","format":"9N1"}""", "format", "8N1")]
    [InlineData("""{"action":"serial_configure","baud":"1200"}""", "baud", "integer")]
    [InlineData("""{"action":"serial_configure","baud":1200.5}""", "baud", "integer")]
    [InlineData("""{"action":"serial_configure","format":7}""", "format", "string")]
    [InlineData("""{"action":"serial_configure","flow":true}""", "flow", "string")]
    [InlineData("""{"action":"serial_configure","flow":"xonxoff"}""", "flow", "rtscts")]
    public async Task SerialConfigure_RefusesValuesThePanelCannotShow(string arguments, string parameter, string expectedHint)
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", arguments);

        Assert.True(isError);
        string error = payload["error"]!.GetValue<string>();
        Assert.Contains($"'{parameter}'", error, StringComparison.Ordinal);
        Assert.Contains(expectedHint, error, StringComparison.Ordinal);
        Assert.Equal(new SerialConfiguration(2400, "8N1", false), emulator.Serial.Configuration);
    }

    [Fact]
    public async Task SerialConfigure_AcceptsThePanelValues()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"serial_configure","baud":1200,"format":"7E1","flow":"rtscts"}""");

        Assert.False(isError);
        Assert.Equal(new SerialConfiguration(1200, "7E1", true), emulator.Serial.Configuration);
        Assert.Equal(1200, payload["serial"]!["settings"]!["baud"]!.GetValue<int>());
    }

    [Fact]
    public async Task ToolsList_SerialConfigureSchemaListsThePanelValues()
    {
        using McpServerHostedService server = CreateServer();

        string response = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":5,"method":"tools/list"}""");
        JsonArray tools = JsonNode.Parse(response)!["result"]!["tools"]!.AsArray();
        JsonObject schema = tools.Select(t => t!.AsObject()).Single(t => t["name"]!.GetValue<string>() == "emu")["inputSchema"]!.AsObject();
        JsonObject properties = schema["properties"]!.AsObject();

        Assert.Equal(SerialLineOptions.BaudRates,
            properties["baud"]!["enum"]!.AsArray().Select(v => v!.GetValue<int>()).ToArray());
        Assert.Equal(SerialLineOptions.Formats,
            properties["format"]!["enum"]!.AsArray().Select(v => v!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task SerialNetworkConsent_HasNoMcpAction_AndDialingWithoutItLeavesItOff()
    {
        using McpServerHostedService server = CreateServer();
        string response = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":5,"method":"tools/list"}""");
        JsonObject tool = JsonNode.Parse(response)!["result"]!["tools"]!.AsArray()
            .Select(t => t!.AsObject()).Single(t => t["name"]!.GetValue<string>() == "emu");
        string[] actions = tool["inputSchema"]!["properties"]!["action"]!["enum"]!.AsArray().Select(a => a!.GetValue<string>()).ToArray();
        Assert.DoesNotContain(actions, action => action.Contains("consent", StringComparison.OrdinalIgnoreCase) || action.Contains("network", StringComparison.OrdinalIgnoreCase));

        using SerialLink link = new([new NetworkDeviceFactory()]);
        FakeEmulator emulator = new()
        {
            Serial = new SerialPortViewModel(link, new LocalizationService(), () => true),
        };
        using McpServerHostedService serverWithDevice = CreateServer(emulator: emulator);
        _ = await CallToolAsync(serverWithDevice, "emulator_control", """{"action":"serial_attach","peripheralId":"network"}""");

        (bool isError, JsonObject payload) = await CallToolAsync(serverWithDevice, "emulator_control", """{"action":"serial_send","text":"ATDT 93.184.216.34:23\r"}""");

        Assert.False(isError);
        Assert.False(payload["serial"]!["networkConsent"]!.GetValue<bool>());
        Assert.False(link.AttachedPeripheral<ISerialNetworkConsent>()!.NetworkConsent);
    }

    private sealed class NetworkDevice : ISerialPeripheral, ISerialNetworkConsent, ISerialTextInput
    {
        public bool CanCallNetwork => true;

        public bool NetworkConsent { get; private set; }

        public bool DialRefused { get; private set; }

        public string Status => "network";

        public void SetNetworkConsent(bool allowed) => NetworkConsent = allowed;

        // Like the modem: a dial without the user's consent is refused.
        public bool Send(string text)
        {
            DialRefused = !NetworkConsent;
            return true;
        }

        public void Receive(byte value) { }

        public bool TryRead(out byte value)
        {
            value = 0;
            return false;
        }

        public void Dispose() { }
    }

    private sealed class NetworkDeviceFactory : ISerialPeripheralFactory
    {
        public string Id => "network";

        public string NameKey => "Network";

        public ISerialPeripheral Create() => new NetworkDevice();
    }

    [Fact]
    public async Task SetCiaRevision_SelectsTheChipVersionAndReportsIt()
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"set_cia_revision","ciaRevision":"6526A"}""");

        Assert.False(isError);
        Assert.Equal("6526a", emulator.SelectedCiaRevisionId);
        Assert.Equal("6526a", payload["ciaRevision"]!["selected"]!.GetValue<string>());
        Assert.Equal(2, payload["ciaRevision"]!["available"]!.AsArray().Count);
    }

    [Theory]
    [InlineData("""{"action":"set_cia_revision"}""")]
    [InlineData("""{"action":"set_cia_revision","ciaRevision":"8520"}""")]
    public async Task SetCiaRevision_NamesTheParameterWhenTheValueIsMissingOrUnknown(string arguments)
    {
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", arguments);

        Assert.True(isError);
        Assert.Contains("'ciaRevision'", payload["error"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("6526", emulator.SelectedCiaRevisionId);
    }

    [Fact]
    public async Task SerialInterface_SelectsTheInterfaceAndReportsIt()
    {
        FakeInterfaceSelector selector = new();
        FakeEmulator emulator = new()
        {
            Serial = new SerialPortViewModel(new SerialLink([]), new LocalizationService(), () => true, interfaceSelector: selector),
        };
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"serial_interface","interfaceId":"swiftlink-de"}""");

        Assert.False(isError);
        Assert.Equal("swiftlink-de", selector.CurrentInterfaceId);
        Assert.Equal("swiftlink-de", payload["serial"]!["interface"]!.GetValue<string>());
        Assert.Equal(7, payload["serial"]!["interfaces"]!.AsArray().Count);
    }

    [Theory]
    [InlineData("""{"action":"serial_interface"}""")]
    [InlineData("""{"action":"serial_interface","interfaceId":"swiftlink-xx"}""")]
    public async Task SerialInterface_NamesTheParameterWhenTheIdIsMissingOrUnknown(string arguments)
    {
        FakeInterfaceSelector selector = new();
        FakeEmulator emulator = new()
        {
            Serial = new SerialPortViewModel(new SerialLink([]), new LocalizationService(), () => true, interfaceSelector: selector),
        };
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", arguments);

        Assert.True(isError);
        Assert.Contains("'interfaceId'", payload["error"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("userport", selector.CurrentInterfaceId);
    }

    [Fact]
    public async Task SerialInterface_ABusyPortIsNotReportedAsAWrongValue()
    {
        FakeInterfaceSelector selector = new() { Busy = "up9600" };
        FakeEmulator emulator = new()
        {
            Serial = new SerialPortViewModel(new SerialLink([]), new LocalizationService(), () => true, interfaceSelector: selector),
        };
        using McpServerHostedService server = CreateServer(emulator: emulator);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"serial_interface","interfaceId":"up9600"}""");

        Assert.True(isError);
        string message = payload["error"]!.GetValue<string>();
        Assert.DoesNotContain("must be one of", message, StringComparison.Ordinal);
        Assert.Contains("'up9600' cannot be selected", message, StringComparison.Ordinal);
        Assert.Contains("set_expansion", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SerialInterface_OnAMachineWithoutAChoice_IsACleanError()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emulator_control", """{"action":"serial_interface","interfaceId":"userport"}""");

        Assert.True(isError);
        Assert.Contains("no serial interface choice", payload["error"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    private sealed class FakeInterfaceSelector : ISerialInterfaceSelector
    {
        public IReadOnlyList<string> InterfaceIds { get; } = SerialInterfaceIds.C64;

        public string CurrentInterfaceId { get; private set; } = "userport";

        public string? Busy { get; init; }

        public bool SelectInterface(string id)
        {
            if (!InterfaceIds.Contains(id) || id == Busy)
            {
                return false;
            }

            CurrentInterfaceId = id;
            return true;
        }
    }

    /// <summary>A small board with three 8-bit slots, a video card, a serial card (two allowed) and a mouse, enough to exercise machine_configure.</summary>
    private static class FakeConfigurable
    {
        private static ResourceSpec Port(int io, int irq) => new(Io: [new(io, io + 7)], Irq: irq);

        public static readonly ConfigurationCatalog CatalogOfTheTests = new(
            "fake",
            [new("xt", "Test XT", [new("slot1", SlotBus.Isa8, "Slot 1"), new("slot2", SlotBus.Isa8, "Slot 2"), new("slot3", SlotBus.Isa8, "Slot 3")], [64, 256], 64, [4_770_000], 4_770_000)],
            [
                new("cga", ComponentCategory.Video, "CGA", "Pc_Card_Cga", "Pc_Card_Cga_Desc", SlotBus.Isa8, "video", ["xt"], [], OriginalName: "CGA card"),
                new("serial", ComponentCategory.Serial, "COM", "Pc_Card_Serial", "Pc_Card_Serial_Desc", SlotBus.Isa8, null, ["xt"], [],
                    AttachmentPoints: [new("port", AttachmentKinds.Serial, "COM")],
                    Jumpers: [new("port", "Pc_Jumper_Address", [new("0x3F8", "COM1", Port(0x3F8, 4)), new("0x2F8", "COM2", Port(0x2F8, 3))], "0x3F8")],
                    MaxInstances: 2),
            ],
            [new("serial-mouse", AttachmentKinds.Serial, "MOUSE", "Pc_Att_SerialMouse", "Pc_Att_SerialMouse_Desc", [])],
            [new("test-preset", "Test preset", "xt", [new("cga", "slot1")])]);

        public static readonly MachineConfiguration Empty = new("test-preset", "Test preset", "xt", [new("cga", "slot1")]);
    }

    private sealed class FakeEmulator :
        IEmulatorRuntimeController,
        IEmulatorDisplayOptions,
        IEmulatorSpeedController,
        IEmulatorJoystickController,
        IEmulatorNesController,
        IEmulatorCartridgeController,
        IEmulatorCdRomController,
        IEmulatorNetworkStatus,
        IEmulatorExpansionController,
        IEmulatorWiC64Status,
        IEmulatorRrNetStatus,
        IEmulatorFujiNetStatus,
        IEmulatorMicrodriveController,
        IEmulatorDebuggerController,
        IEmulatorSerialHost,
        IEmulatorStateController,
        IEmulatorStateRefusal,
        IEmulatorVideoConnection,
        IEmulatorPrinterFileOutput,
        IEmulatorPrinterController,
        IEmulatorFirmwareController,
        IEmulatorCardFirmwareController,
        IEmulatorConfigurationController,
        IEmulatorCiaRevision,
        IEmulatorPcmWriteDiagnostics
    {
        public bool PcmDiagnosticsEnabled { get; private set; }
        public bool PcmDiagnosticsReset { get; private set; }
        public void SetPcmWriteDiagnostics(bool enabled, bool reset) { PcmDiagnosticsEnabled = enabled; PcmDiagnosticsReset = reset; }
        public EmulatorPcmWriteSnapshot GetPcmWriteSnapshot() => new(123, [new("pc-speaker", 2, 3, 5, [1, 2, 0, 0, 0, 0, 0, 0], 1, 4, 8)]);

        public IReadOnlyList<string> CiaRevisionIds { get; } = ["6526", "6526a"];
        public string SelectedCiaRevisionId { get; private set; } = "6526";
        public bool SelectCiaRevision(string revisionId) { SelectedCiaRevisionId = revisionId.ToLowerInvariant(); return true; }

        public WiC64Status? WiC64Status { get; set; }
        public RrNetStatus? RrNetStatus { get; set; }
        public FujiNetStatus? FujiNetStatus { get; set; }

        public SerialPortViewModel Serial { get; set; } = new(new SerialLink([]), new LocalizationService(), () => true);

        /// <summary>The localized reason every save and load is refused with.</summary>
        public string? StateRefusal { get; set; } = "Save states are not available with this serial interface.";

        public string StateFileExtension => ".fake";

        public bool HasQuickSave => false;

        public bool QuickSave() => false;

        public bool QuickLoad() => false;

        public bool SaveStateToFile(string filePath) => false;

        public bool LoadStateFromFile(string filePath) => false;

        string? IEmulatorStateRefusal.LastStateRefusal => StateRefusal;

        IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

        private string? _cartridge;

        public IReadOnlyList<EmulatorMicrodrive> Microdrives => [new(0, _cartridge, _cartridge is null ? 0 : 10, false, _protected, _unsaved)];

        private bool _protected = true;
        private bool _unsaved;

        public bool CreateMicrodriveCartridge(int index, string filePath)
        {
            _cartridge = filePath;
            _protected = false;
            _unsaved = true;
            return true;
        }

        public bool SaveMicrodriveCartridge(int index)
        {
            _unsaved = false;
            return true;
        }

        public bool SetMicrodriveWriteProtection(int index, bool writeProtected)
        {
            _protected = writeProtected;
            return true;
        }

        public string? MicrodriveError { get; private set; }

        public bool InsertMicrodriveCartridge(int index, string filePath)
        {
            if (index != 0)
            {
                MicrodriveError = "No such drive.";
                return false;
            }

            _cartridge = filePath;
            return true;
        }

        public bool EjectMicrodriveCartridge(int index)
        {
            _cartridge = null;
            return true;
        }

        private readonly HashSet<string> _attached = ["joystick"];

        public IReadOnlyList<EmulatorExpansion> Expansions =>
        [
            new("joystick", "Fake joystick", true, IsAttached("joystick"), null),
            new("sound", "Fake sound", true, IsAttached("sound"), null),
            new("builtin", "Fake built-in", false, false, "Already built in.")
        ];

        public bool IsAttached(string id) => _attached.Contains(id);

        public bool SetExpansionAttached(string id, bool attached)
        {
            _ = attached ? _attached.Add(id) : _attached.Remove(id);
            return true;
        }

        public string? JoystickUnavailableReason => IsAttached("joystick") ? null : "Fake joystick interface is not attached.";

        public (int Port, bool Up, bool Down, bool Left, bool Right, bool Fire) Joystick { get; private set; }
        public int NesPort { get; private set; }
        public IReadOnlyList<string> NesButtons { get; private set; } = [];
        public EmulatorNesPpuState NesPpuState { get; set; } = new(241, 7, 42, 0x1234, 0x0567, 3, true, true, true, false, true);
        public string MachineId => "fake";

        public ConfigurationCatalog Catalog => FakeConfigurable.CatalogOfTheTests;

        public MachineConfiguration Configuration { get; private set; } = FakeConfigurable.Empty;

        public MachineConfiguration? ActiveConfiguration { get; set; }

        public string? ConfigurationRefusal { get; set; }

        public int ResetCalls { get; private set; }

        public bool SetConfiguration(MachineConfiguration configuration)
        {
            if (Catalog.Board(configuration.BoardKey) is null)
            {
                return false;
            }

            Configuration = configuration;
            return true;
        }
        public bool IsPoweredOn => true;
        public bool IsRunning => false;
        public EmulatorRuntimeStatus GetStatus() => new(MachineId, "Fake", false, null, null, null, null);
        public bool PowerOn() => true;
        public bool PowerOff() => true;
        public bool Start() => true;
        public bool Stop() => true;
        public bool Reset()
        {
            ResetCalls++;
            return true;
        }
        public bool InsertDisk(string filePath, int driveIndex = 0) => false;
        public bool EjectDisk(int driveIndex = 0) => false;
        public bool LoadTape(string filePath) => false;
        public bool TapeControl(string action) => false;
        public List<string> Typed { get; } = [];

        public bool RefusesText { get; init; }

        public bool SendText(string text)
        {
            Typed.Add(text);
            return !RefusesText;
        }

        public string? DisplayMode => "80x25";
        public bool ShowScanlines { get; set; }
        public MonitorPhosphorMode PhosphorMode { get; set; }
        public bool EnableFrameBlending { get; set; }
        public int CrtStrength { get; set; }
        public int ColorBleed { get; set; }
        public int Saturation { get; set; } = 100;
        public int PhosphorDecay { get; set; }
        public int CrtCurvature { get; set; }
        public int CrtGlow { get; set; }
        public bool IsUnlimitedSpeed { get; set; }
        public IReadOnlyList<string> VideoConnectionOptions { get; } = ["rgb", "svideo", "composite"];
        public string VideoConnection { get; private set; } = "svideo";
        public bool SetVideoConnection(string value)
        {
            if (!VideoConnectionOptions.Contains(value, StringComparer.OrdinalIgnoreCase)) return false;
            VideoConnection = value.ToLowerInvariant();
            return true;
        }

        public string? PrinterOutputFile { get; private set; }
        public byte[] PrinterBytes { get; set; } = [0x41];
        public string? LastCardFirmwareId { get; private set; }
        public string? LastCardFirmwarePath { get; private set; }
        public PrinterStatus? PrinterStatus => new("fx80", "Epson FX-80", null, PrinterBytes.Length, false);
        public IReadOnlyList<EmulatorCardFirmwareStatus> CardFirmwareStatus => LastCardFirmwareId is { } id
            ? [new(id, id, id == "silentype" ? 1 : 2, LastCardFirmwarePath, 2_048, LastCardFirmwarePath is not null, "ready")]
            : [];
        public EmulatorFirmwareStatus FirmwareStatus => new("Local ROM", "Disabled", new Dictionary<string, string?>(), null);
        public Task<bool> UseDiagnosticFirmwareAsync() => Task.FromResult(true);
        public Task<bool> SelectMainFirmwareAsync(string filePath) => Task.FromResult(true);
        public Task<bool> SelectFirmwarePageAsync(string pageId, string filePath) => Task.FromResult(true);
        public Task<bool> SelectExtensionFirmwareAsync(string? filePath) => Task.FromResult(true);
        public Task<bool> SelectCardFirmwareAsync(string cardId, string? filePath)
        {
            LastCardFirmwareId = cardId;
            LastCardFirmwarePath = filePath;
            return Task.FromResult(true);
        }
        public IReadOnlyList<string> SavePrintout(string filePath) => [];
        public void ClearPrintout() => PrinterBytes = [];
        public IReadOnlyList<PrintoutPage> RenderPrintout() => [];
        public byte[] RawPrintout() => PrinterBytes;
        public void SetPrinterOutputFile(string? filePath)
        {
            if (filePath is "C:\\locked") throw new UnauthorizedAccessException("Access to the path is denied.");
            PrinterOutputFile = filePath;
        }
        public IReadOnlyList<int> JoystickPorts => [1, 2];

        public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
        {
            Joystick = (port, up, down, left, right, fire);
            return true;
        }

        public bool SetButtons(int port, IReadOnlyList<string> buttons)
        {
            NesPort = port;
            NesButtons = [.. buttons];
            return port is 1 or 2;
        }

        public EmulatorNesPpuState ReadPpuState() => NesPpuState;

        public byte[] CapturePpuPalette() => new byte[32];

        public byte[] CapturePpuOam() => new byte[256];

        public byte[] CapturePpuNametables() => new byte[4096];

        public byte[] CapturePpuPatterns() => new byte[8192];

        private string? _cdImage;
        public EmulatorCdRom? CdRom => new(_cdImage, _cdImage is not null, false, null);

        public EmulatorNetwork? Network => new("ne2000", "net-none", "net-slirp", false, 0x300, 10, "52:54:00:12:34:56", 3, 0, 180, 0, 0);
        public string? CdRomError { get; private set; }

        public bool InsertCdRom(string filePath)
        {
            CdRomError = filePath.EndsWith(".iso", StringComparison.Ordinal) ? null : "Not a CD image.";
            if (CdRomError is null) _cdImage = filePath;
            return CdRomError is null;
        }

        public bool EjectCdRom()
        {
            _cdImage = null;
            return true;
        }

        public bool IsCartridgeInserted { get; private set; }
        public bool InsertCartridge(string filePath) => IsCartridgeInserted = true;

        public bool EjectCartridge()
        {
            IsCartridgeInserted = false;
            return true;
        }

        public string CpuArchitecture => "Fake CPU";
        public uint MaximumDebugAddress { get; init; } = ushort.MaxValue;
        public bool IsDebuggerOpen { get; set; }
        public uint DebugProgramCounter { get; init; }
        public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters() => [new("PC", DebugProgramCounter, 24)];
        public uint? LastMemoryReadAddress { get; private set; }
        public byte[] ReadMemory(uint address, int length)
        {
            LastMemoryReadAddress = address;
            return [.. Enumerable.Range(0, length).Select(i => (byte)(address + (uint)i))];
        }
        public string DisassembleAt(uint address, int instructionCount) =>
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"${address:X6}");
        public string DisassembleAt(uint address, int instructionCount, int codeBitness) =>
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{address}:{codeBitness}");
        public void StepInstruction() { }
        public bool ToggleBreakpoint(uint address) => true;
        public void ClearBreakpoints() { }
        public IReadOnlyList<uint> GetBreakpoints() => [];
    }

    [Fact]
    public async Task RasterDisplayTool_SetsOptionsAndReportsState()
    {
        StubRasterController controller = new();
        using McpServerHostedService server = CreateServer(rasterController: controller);

        string response = await server.HandleJsonRpcAsync("""
        {
          "jsonrpc": "2.0",
          "id": 30,
          "method": "tools/call",
          "params": {
            "name": "raster_display",
            "arguments": { "action": "set", "pattern": "delayedscene", "refreshMode": "unlimited", "fpsLimit": 24, "delayFrames": 7, "filter": "sharpbilinear", "crtStrength": 35, "renderer": "shader" }
          }
        }
        """);

        JsonObject root = JsonNode.Parse(response)!.AsObject();
        Assert.False(root["result"]!["isError"]!.GetValue<bool>());
        JsonObject payload = JsonNode.Parse(root["result"]!["content"]![0]!["text"]!.GetValue<string>())!.AsObject();

        Assert.Equal(RasterTestPattern.DelayedScene, controller.Pattern);
        Assert.Equal(RasterRefreshMode.Unlimited, controller.RefreshMode);
        Assert.Equal(24, controller.FrameRateLimit);
        Assert.Equal(7, controller.DelayFrames);
        Assert.Equal(RasterFilterMode.SharpBilinear, controller.FilterMode);
        Assert.Equal(35, controller.CrtStrength);
        Assert.Equal(RasterRendererMode.Shader, controller.Renderer);
        Assert.Equal("delayedscene", payload["state"]!["pattern"]!.GetValue<string>());
        Assert.Equal("shader", payload["state"]!["renderer"]!.GetValue<string>());
        Assert.Equal(3, payload["options"]!["filters"]!.AsArray().Count);
        Assert.Equal(2, payload["options"]!["renderers"]!.AsArray().Count);
    }

    [Fact]
    public async Task RasterDisplayTool_RefusesBadValueAndChangesNothing()
    {
        StubRasterController controller = new();
        using McpServerHostedService server = CreateServer(rasterController: controller);

        string response = await server.HandleJsonRpcAsync("""
        {
          "jsonrpc": "2.0",
          "id": 31,
          "method": "tools/call",
          "params": {
            "name": "raster_display",
            "arguments": { "action": "set", "fpsLimit": 30, "filter": "bogus" }
          }
        }
        """);

        JsonObject root = JsonNode.Parse(response)!.AsObject();
        Assert.True(root["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal(60, controller.FrameRateLimit);
    }

    [Fact]
    public async Task RendererCaptureTool_ExportsParCorrectedPngFromRasterSurface()
    {
        StubRasterSurface surface = new(RasterDisplayPresets.VgaMode13h.Config);
        using McpServerHostedService server = CreateServer(rasterSurface: surface);

        string response = await server.HandleJsonRpcAsync("""
        {
          "jsonrpc": "2.0",
          "id": 21,
          "method": "tools/call",
          "params": {
            "name": "renderer_capture",
            "arguments": {
              "applyPixelAspect": true,
              "scale": 2,
              "includeBase64": true
            }
          }
        }
        """);

        JsonObject root = JsonNode.Parse(response)!.AsObject();
        Assert.False(root["result"]!["isError"]!.GetValue<bool>());

        string payloadText = root["result"]!["content"]![0]!["text"]!.GetValue<string>();
        JsonObject payload = JsonNode.Parse(payloadText)!.AsObject();

        // VGA 320x200 with PAR 5:6 (4:3) at scale 2 -> 640x480
        Assert.Equal(320, payload["rawWidth"]!.GetValue<int>());
        Assert.Equal(200, payload["rawHeight"]!.GetValue<int>());
        Assert.Equal(640, payload["imageWidth"]!.GetValue<int>());
        Assert.Equal(480, payload["imageHeight"]!.GetValue<int>());

        byte[] pngBytes = Convert.FromBase64String(payload["screenshotBase64"]!.GetValue<string>());
        Assert.True(pngBytes.Length > 100);
        // Verify PNG magic signature: 89 50 4E 47
        Assert.Equal(0x89, pngBytes[0]);
        Assert.Equal(0x50, pngBytes[1]);
        Assert.Equal(0x4E, pngBytes[2]);
        Assert.Equal(0x47, pngBytes[3]);
    }

    [Fact]
    public async Task LogsReadTool_FiltersByLevelTimeRangeCategoryAndPagination()
    {
        DateTimeOffset t0 = new(2026, 11, 27, 9, 0, 0, TimeSpan.FromHours(1));
        LogEntry[] entries =
        [
            new(t0, LogLevel.Information, "WpfApp4.App", "Started", null, "Started"),
            new(t0.AddMinutes(1), LogLevel.Warning, "WpfApp4.Raster", "Slow frame", null, "Slow frame"),
            new(t0.AddMinutes(2), LogLevel.Error, "WpfApp4.Raster", "Stride mismatch", "ArgumentOutOfRangeException", "Stride mismatch"),
            new(t0.AddMinutes(3), LogLevel.Critical, "WpfApp4.App", "Crash", "Fatal", "Crash"),
            new(t0.AddMinutes(4), LogLevel.Error, "WpfApp4.Raster", "Second error", null, "Second error")
        ];

        using McpServerHostedService server = CreateServer(logs: entries);

        string request = $$"""
        {
          "jsonrpc": "2.0",
          "id": 10,
          "method": "tools/call",
          "params": {
            "name": "logs_read",
            "arguments": {
              "minLevel": "Warning",
              "fromTimestamp": "{{t0.AddMinutes(1):O}}",
              "toTimestamp": "{{t0.AddMinutes(3):O}}",
              "category": "Raster",
              "order": "asc",
              "offset": 0,
              "limit": 10
            }
          }
        }
        """;

        string response = await server.HandleJsonRpcAsync(request);
        JsonObject root = JsonNode.Parse(response)!.AsObject();
        Assert.False(root["result"]!["isError"]!.GetValue<bool>());

        string payloadText = root["result"]!["content"]![0]!["text"]!.GetValue<string>();
        JsonObject payload = JsonNode.Parse(payloadText)!.AsObject();

        Assert.Equal(2, payload["totalMatched"]!.GetValue<int>());
        JsonArray returned = payload["entries"]!.AsArray();
        Assert.Equal("Slow frame", returned[0]!["message"]!.GetValue<string>());
        Assert.Equal("Stride mismatch", returned[1]!["message"]!.GetValue<string>());
        Assert.Equal("ArgumentOutOfRangeException", returned[1]!["exception"]!.GetValue<string>());
    }

    [Fact]
    public async Task CommandsExecuteTool_InvokesRegisteredCommand()
    {
        CommandRegistry registry = new();
        bool executed = false;
        registry.Register(new CommandPaletteItem("test.cmd", "Run test", "Test", "Ctrl+9", () => { executed = true; return Task.CompletedTask; }));

        using McpServerHostedService server = CreateServer(commandRegistry: registry);

        string response = await server.HandleJsonRpcAsync("""
        {
          "jsonrpc": "2.0",
          "id": 11,
          "method": "tools/call",
          "params": {
            "name": "commands_execute",
            "arguments": { "commandId": "test.cmd" }
          }
        }
        """);

        JsonObject root = JsonNode.Parse(response)!.AsObject();
        Assert.False(root["result"]!["isError"]!.GetValue<bool>());
        Assert.True(executed);
    }

    [Fact]
    public async Task KeyboardSend_WhenInputSimulationDisabled_ReturnsToolError()
    {
        using McpServerHostedService server = CreateServer(new McpServerOptions
        {
            Enabled = true,
            AllowInputSimulation = false
        });

        string response = await server.HandleJsonRpcAsync("""
        {
          "jsonrpc": "2.0",
          "id": 12,
          "method": "tools/call",
          "params": {
            "name": "keyboard_send",
            "arguments": { "keys": "Ctrl+4" }
          }
        }
        """);

        JsonObject root = JsonNode.Parse(response)!.AsObject();
        Assert.True(root["result"]!["isError"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("Ctrl+4", Key.D4, ModifierKeys.Control)]
    [InlineData("Ctrl+,", Key.OemComma, ModifierKeys.Control)]
    [InlineData("Alt+F4", Key.F4, ModifierKeys.Alt)]
    [InlineData("Shift+Tab", Key.Tab, ModifierKeys.Shift)]
    [InlineData("Enter", Key.Return, ModifierKeys.None)]
    [InlineData("Esc", Key.Escape, ModifierKeys.None)]
    public void TryParseKeyChord_ParsesValidChords(string chord, Key expectedKey, ModifierKeys expectedModifiers)
    {
        Assert.True(WpfUiAutomationBridge.TryParseKeyChord(chord, out Key key, out ModifierKeys modifiers));
        Assert.Equal(expectedKey, key);
        Assert.Equal(expectedModifiers, modifiers);
    }

    [Fact]
    public async Task HttpListener_ServesHealthAndStreamableMcpRequests()
    {
        int freePort = GetFreeTcpPort();
        using McpServerHostedService server = CreateServer(new McpServerOptions
        {
            Enabled = true,
            Host = "127.0.0.1",
            Port = freePort,
            EndpointPath = "/mcp"
        });

        await server.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(server.IsListening);
            using HttpClient client = new();

            HttpResponseMessage health = await client.GetAsync($"http://127.0.0.1:{freePort}/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);

            using StringContent content = new("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", Encoding.UTF8, "application/json");
            HttpResponseMessage rpc = await client.PostAsync($"http://127.0.0.1:{freePort}/mcp", content);
            Assert.Equal(HttpStatusCode.OK, rpc.StatusCode);

            string body = await rpc.Content.ReadAsStringAsync();
            Assert.Contains("\"jsonrpc\":\"2.0\"", body, StringComparison.Ordinal);
        }
        finally
        {
            await server.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// A window that cannot take keyboard focus (here: never shown; live: minimized) still has to move its logical focus,
    /// because keyboard_send falls back to it. Otherwise the keys go to whatever was focused before.
    /// </summary>
    [Fact]
    public void FocusElement_WithoutKeyboardFocus_MovesLogicalFocusAwayFromThePreviousElement()
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                ComboBox previous = new();
                Border screen = new() { Focusable = true };
                StackPanel scope = new();
                scope.Children.Add(previous);
                scope.Children.Add(screen);
                FocusManager.SetIsFocusScope(scope, true);
                FocusManager.SetFocusedElement(scope, previous);

                WpfUiAutomationBridge.FocusElement(screen);

                Assert.Same(screen, FocusManager.GetFocusedElement(scope));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void FocusElement_InANestedFocusScope_UpdatesEveryEnclosingScope()
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                Border previous = new() { Focusable = true };
                Border screen = new() { Focusable = true };
                StackPanel inner = new();
                inner.Children.Add(screen);
                FocusManager.SetIsFocusScope(inner, true);
                StackPanel outer = new();
                outer.Children.Add(previous);
                outer.Children.Add(inner);
                FocusManager.SetIsFocusScope(outer, true);
                FocusManager.SetFocusedElement(outer, previous);

                WpfUiAutomationBridge.FocusElement(screen);

                Assert.Same(screen, FocusManager.GetFocusedElement(inner));
                Assert.Same(inner, FocusManager.GetFocusedElement(outer));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void CanBeFocused_RefusesAnInvisibleElement()
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                Border shown = new() { Focusable = true };
                Border collapsed = new() { Focusable = true, Visibility = System.Windows.Visibility.Collapsed };
                System.Windows.Window host = new() { Content = new StackPanel { Children = { shown, collapsed } } };
                host.Show();
                try
                {
                    Assert.True(WpfUiAutomationBridge.CanBeFocused(shown));
                    Assert.False(WpfUiAutomationBridge.CanBeFocused(collapsed));
                    Assert.False(WpfUiAutomationBridge.CanBeFocused(new Border { Focusable = false }));
                }
                finally
                {
                    host.Close();
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    private sealed class LibraryDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("machine-configure").FullName;

        public ConfigurationStore Store() => new(FakeConfigurable.CatalogOfTheTests.Presets, Path);

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private static string TwoSerialsOnOnePort() =>
        """{"id":"clash","name":"Clash","boardKey":"xt","components":[{"componentId":"cga","slotId":"slot1"},{"componentId":"serial","slotId":"slot2"},{"componentId":"serial","slotId":"slot3"}]}""";

    [Fact]
    public async Task MachineConfigure_ToolSchema_ListsActionsAndTheCatalogOfTheMachine()
    {
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator(), configurationStore: library.Store());

        JsonArray tools = JsonNode.Parse(await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}"""))!["result"]!["tools"]!.AsArray();
        JsonObject tool = tools.Single(t => t!["name"]!.GetValue<string>() == "machines")!.AsObject();

        string[] actions = [.. tool["inputSchema"]!["properties"]!["action"]!["enum"]!.AsArray().Select(a => a!.GetValue<string>())];
        Assert.Contains("configure", actions);
        Assert.True(tool["inputSchema"]!["properties"]!.AsObject().ContainsKey("subAction"));
    }

    [Fact]
    public async Task MachineConfigure_Get_ListsCardsResourcesAndIssues()
    {
        FakeEmulator emulator = new();
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: emulator, configurationStore: library.Store());
        _ = await CallToolAsync(server, "machine_configure", $$"""{"action":"set","configuration":{{TwoSerialsOnOnePort()}}}""");

        (bool isError, JsonObject get) = await CallToolAsync(server, "machine_configure", """{"action":"get","includeCatalog":true}""");

        Assert.False(isError);
        Assert.False(get["valid"]!.GetValue<bool>());
        JsonObject serial = get["cards"]!.AsArray()[1]!.AsObject();
        Assert.Equal("slot2", serial["slot"]!.GetValue<string>());
        Assert.Equal("0x3F8-0x3FF", serial["resources"]!["io"]![0]!.GetValue<string>());
        Assert.Equal(4, serial["resources"]!["irq"]![0]!.GetValue<int>());
        Assert.Equal("0x3F8", serial["jumpers"]![0]!["value"]!.GetValue<string>());
        Assert.Equal("port", serial["connectors"]![0]!["id"]!.GetValue<string>());
        Assert.Empty(get["freeSlots"]!.AsArray());
        JsonArray issues = get["issues"]!.AsArray();
        Assert.Contains(issues, issue => issue!["code"]!.GetValue<string>() == "io-overlap");
        Assert.DoesNotContain("io-overlap:", issues.First(issue => issue!["code"]!.GetValue<string>() == "io-overlap")!["message"]!.GetValue<string>());
        Assert.Equal("serial", get["catalog"]!["cards"]![1]!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task MachineConfigure_Set_StoresInvalidAndReportsResetPending()
    {
        FakeEmulator emulator = new() { ActiveConfiguration = FakeConfigurable.Empty };
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: emulator, configurationStore: library.Store());

        (bool isError, JsonObject result) = await CallToolAsync(server, "machine_configure", $$"""{"action":"set","configuration":{{TwoSerialsOnOnePort()}}}""");

        Assert.False(isError);
        Assert.Equal("clash", emulator.Configuration.Id);
        Assert.True(result["resetPending"]!.GetValue<bool>());
        Assert.Equal(0, emulator.ResetCalls);

        (_, JsonObject reverted) = await CallToolAsync(server, "machine_configure", """{"action":"revert"}""");
        Assert.Equal("test-preset", emulator.Configuration.Id);
        Assert.False(reverted["resetPending"]!.GetValue<bool>());
    }

    [Fact]
    public async Task MachineConfigure_Apply_ResetsAValidConfiguration_AndRefusesErrorsWithTheFirstThree()
    {
        FakeEmulator emulator = new();
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: emulator, configurationStore: library.Store());
        _ = await CallToolAsync(server, "machine_configure", $$"""{"action":"set","configuration":{{TwoSerialsOnOnePort()}}}""");

        (bool refused, JsonObject error) = await CallToolAsync(server, "machine_configure", """{"action":"apply"}""");
        Assert.True(refused);
        Assert.Contains("Configuration 'clash' has errors", error["error"]!.GetValue<string>());
        Assert.Equal(0, emulator.ResetCalls);

        _ = await CallToolAsync(server, "machine_configure", """{"action":"jumper","componentId":"serial","slotId":"slot3","key":"port","value":"0x2F8"}""");
        (bool ok, JsonObject applied) = await CallToolAsync(server, "machine_configure", """{"action":"apply"}""");
        Assert.False(ok);
        Assert.True(applied["valid"]!.GetValue<bool>());
        Assert.Equal(1, emulator.ResetCalls);

        emulator.ConfigurationRefusal = "The machine cannot do this yet.";
        (bool unsupported, JsonObject why) = await CallToolAsync(server, "machine_configure", """{"action":"apply"}""");
        Assert.True(unsupported);
        Assert.Equal("The machine cannot do this yet.", why["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task MachineConfigure_UnknownBoardAndUnknownPreset_ListTheAllowedValues()
    {
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator(), configurationStore: library.Store());

        (bool boardError, JsonObject board) = await CallToolAsync(server, "machine_configure",
            """{"action":"set","configuration":{"id":"x","name":"X","boardKey":"nope","components":[]}}""");
        (bool presetError, JsonObject preset) = await CallToolAsync(server, "machine_configure", """{"action":"load","presetId":"missing"}""");

        Assert.True(boardError);
        Assert.Contains("one of: xt", board["error"]!.GetValue<string>());
        Assert.True(presetError);
        Assert.Contains("test-preset", preset["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task MachineConfigure_PlaceAttachAndDetach_ChangeOneThingAtATime()
    {
        FakeEmulator emulator = new();
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: emulator, configurationStore: library.Store());

        (bool placeError, JsonObject placed) = await CallToolAsync(server, "machine_configure", """{"action":"place","componentId":"serial"}""");
        Assert.False(placeError);
        Assert.Equal("slot2", placed["cards"]![1]!["slot"]!.GetValue<string>());

        _ = await CallToolAsync(server, "machine_configure", """{"action":"attach","componentId":"serial","pointId":"port","attachmentId":"serial-mouse"}""");
        Assert.Equal("serial-mouse", emulator.Configuration.Find("serial")!.Attachments!["port"].AttachmentId);

        _ = await CallToolAsync(server, "machine_configure", """{"action":"detach","componentId":"serial","pointId":"port"}""");
        Assert.Null(emulator.Configuration.Find("serial")!.Attachments);

        (bool twiceError, _) = await CallToolAsync(server, "machine_configure", """{"action":"place","componentId":"cga"}""");
        Assert.True(twiceError);
    }

    [Fact]
    public async Task MachineConfigure_BoardAndParameter_UseTheBoardsOwnOptions()
    {
        FakeEmulator emulator = new();
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: emulator, configurationStore: library.Store());

        (bool ramError, _) = await CallToolAsync(server, "machine_configure", """{"action":"parameter","key":"ram","value":"256"}""");
        Assert.False(ramError);
        Assert.Equal(256, emulator.Configuration.NumberParameter("ram"));

        (bool badRam, JsonObject refused) = await CallToolAsync(server, "machine_configure", """{"action":"parameter","key":"ram","value":"100"}""");
        Assert.True(badRam);
        Assert.Contains("parameter-value", refused["error"]!.GetValue<string>());
        Assert.Equal(256, emulator.Configuration.NumberParameter("ram"));

        (bool badParameter, JsonObject unknown) = await CallToolAsync(server, "machine_configure", """{"action":"parameter","key":"cpu","value":"8088"}""");
        Assert.True(badParameter);
        Assert.Contains("unknown-parameter", unknown["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task MachineConfigure_LoadFile_GoesThroughTheFileChecks()
    {
        FakeEmulator emulator = new();
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: emulator, configurationStore: library.Store());
        string good = Path.Combine(library.Path, "outside", "good.json");
        string bad = Path.Combine(library.Path, "outside", "bad.json");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(good)!);
        File.WriteAllText(good, TwoSerialsOnOnePort());
        File.WriteAllText(bad, """{"id":"bad","name":"Bad","boardKey":"xt","components":[{"componentId":"serial","slotId":"slot2","attachments":{"port":{"attachmentId":"serial-mouse","settings":{"image":"..\\..\\Windows\\x"}}}}]}""");

        (bool goodError, _) = await CallToolAsync(server, "machine_configure", $$"""{"action":"load","filePath":{{JsonValue.Create(good)!.ToJsonString()}}}""");
        (bool badError, JsonObject rejected) = await CallToolAsync(server, "machine_configure", $$"""{"action":"load","filePath":{{JsonValue.Create(bad)!.ToJsonString()}}}""");
        (bool relativeError, _) = await CallToolAsync(server, "machine_configure", """{"action":"load","filePath":"good.json"}""");

        Assert.False(goodError);
        Assert.Equal("clash", emulator.Configuration.Id);
        Assert.True(badError);
        Assert.Contains("..", rejected["error"]!.GetValue<string>());
        Assert.True(relativeError);
        Assert.Equal("clash", emulator.Configuration.Id); // the refused file changed nothing
    }

    [Fact]
    public async Task MachineConfigure_Library_SavesInsideItsDirectoryOnly_ListsAndDeletes()
    {
        FakeEmulator emulator = new();
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: emulator, configurationStore: library.Store());

        // The configuration came from a built-in preset, so it is saved under a new id.
        (bool saveError, JsonObject saved) = await CallToolAsync(server, "machine_configure", """{"action":"save","name":"My XT"}""");
        Assert.False(saveError);
        Assert.Equal("my-xt", saved["configuration"]!["id"]!.GetValue<string>());
        Assert.True(File.Exists(Path.Combine(library.Path, "my-xt.json")));

        (bool outsideError, _) = await CallToolAsync(server, "machine_configure",
            $$"""{"action":"save","filePath":{{JsonValue.Create(Path.Combine(Path.GetTempPath(), "elsewhere.json"))!.ToJsonString()}}}""");
        Assert.True(outsideError);

        (_, JsonObject list) = await CallToolAsync(server, "machine_configure", """{"action":"list"}""");
        Assert.Equal("my-xt", list["library"]![0]!["id"]!.GetValue<string>());
        Assert.Equal("test-preset", list["presets"]![0]!["id"]!.GetValue<string>());

        (bool presetDelete, _) = await CallToolAsync(server, "machine_configure", """{"action":"delete","configId":"test-preset"}""");
        (bool deleteError, JsonObject afterDelete) = await CallToolAsync(server, "machine_configure", """{"action":"delete","configId":"my-xt"}""");
        Assert.True(presetDelete);
        Assert.False(deleteError);
        Assert.Empty(afterDelete["library"]!.AsArray());
    }

    [Fact]
    public async Task MachineConfigure_Save_WithAnotherName_CreatesANewProfile_AndKeepsTheOld()
    {
        FakeEmulator emulator = new();
        using LibraryDirectory library = new();
        using McpServerHostedService server = CreateServer(emulator: emulator, configurationStore: library.Store());

        _ = await CallToolAsync(server, "machine_configure", """{"action":"save","name":"My XT"}""");
        (_, JsonObject again) = await CallToolAsync(server, "machine_configure", """{"action":"save","name":"My XT"}"""); // same name: overwrites
        (bool error, JsonObject other) = await CallToolAsync(server, "machine_configure", """{"action":"save","name":"Other XT"}"""); // another name: new profile

        Assert.False(error);
        Assert.Equal("my-xt", again["configuration"]!["id"]!.GetValue<string>());
        Assert.Equal("other-xt", other["configuration"]!["id"]!.GetValue<string>());
        Assert.True(File.Exists(Path.Combine(library.Path, "my-xt.json")));
        Assert.True(File.Exists(Path.Combine(library.Path, "other-xt.json")));
        Assert.Equal(2, Directory.GetFiles(library.Path, "*.json").Length);
        Assert.Equal("My XT", ConfigurationFile.Read(Path.Combine(library.Path, "my-xt.json")).Name);
    }

    [Fact]
    public async Task Profiler_ListsTraceActions_AndRejectsOutOfRangeDuration()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());

        JsonArray tools = JsonNode.Parse(await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}"""))!["result"]!["tools"]!.AsArray();
        JsonObject tool = tools.Single(item => item!["name"]!.GetValue<string>() == "app")!.AsObject();
        string[] actions = [.. tool["inputSchema"]!["properties"]!["action"]!["enum"]!.AsArray().Select(item => item!.GetValue<string>())];
        Assert.Contains("profiler_start", actions);
        Assert.Contains("profiler_status", actions);

        (bool isError, JsonObject _) = await CallToolAsync(server, "app", """{"action":"profiler_start","durationSeconds":121}""");
        Assert.True(isError);
    }

    [Fact]
    public async Task EmuProfilerAliases_WorkWithoutAnEmulatorController()
    {
        using McpServerHostedService server = CreateServer();

        JsonArray tools = JsonNode.Parse(await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}"""))!["result"]!["tools"]!.AsArray();
        JsonObject tool = tools.Single(item => item!["name"]!.GetValue<string>() == "emu")!.AsObject();
        string[] actions = [.. tool["inputSchema"]!["properties"]!["action"]!["enum"]!.AsArray().Select(item => item!.GetValue<string>())];
        Assert.Contains("profiler_start", actions);
        Assert.Contains("profiler_status", actions);

        (bool statusError, JsonObject status) = await CallToolAsync(server, "emu", """{"action":"profiler_status"}""");
        Assert.False(statusError);
        Assert.Equal("idle", status["status"]!.GetValue<string>());

        (bool legacyStatusError, JsonObject legacyStatus) = await CallToolAsync(server, "emulator_control", """{"action":"profiler_status"}""");
        Assert.False(legacyStatusError);
        Assert.Equal("idle", legacyStatus["status"]!.GetValue<string>());

        (bool startError, _) = await CallToolAsync(server, "emulator_control", """{"action":"profiler_start","durationSeconds":121}""");
        Assert.True(startError);
    }

    [Fact]
    public async Task Profiler_CollectsAThreadTimeTraceThroughDotnetTrace()
    {
        using McpServerHostedService server = CreateServer(emulator: new FakeEmulator());
        (bool startError, JsonObject started) = await CallToolAsync(server, "profiler", """{"action":"start","durationSeconds":1}""");
        Assert.False(startError);
        string tracePath = started["tracePath"]!.GetValue<string>();

        try
        {
            JsonObject status = new();
            for (int attempt = 0; attempt < 20; attempt++)
            {
                await Task.Delay(250);
                (bool statusError, JsonObject currentStatus) = await CallToolAsync(server, "profiler", """{"action":"status"}""");
                Assert.False(statusError);
                status = currentStatus;
                if (status["status"]!.GetValue<string>() != "collecting")
                {
                    break;
                }
            }

            Assert.Equal("complete", status["status"]!.GetValue<string>());
            Assert.True(File.Exists(tracePath));
            Assert.True(new FileInfo(tracePath).Length > 0);
        }
        finally
        {
            if (File.Exists(tracePath))
            {
                File.Delete(tracePath);
            }
        }
    }

    [Fact]
    public async Task ToolsList_ShouldExposeUniqueGroupedTools_AndHandleInvalidCalls()
    {
        using McpServerHostedService server = CreateServer();

        string initRaw = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        JsonObject init = JsonNode.Parse(initRaw)!.AsObject();
        Assert.Equal("2024-11-05", init["result"]?["protocolVersion"]?.GetValue<string>());

        string listRaw = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        JsonObject list = JsonNode.Parse(listRaw)!.AsObject();
        JsonArray tools = list["result"]!["tools"]!.AsArray();
        List<string> names = [.. tools.Select(t => t!["name"]!.GetValue<string>())];

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        string[] expectedGrouped = ["app", "ui", "machines", "emu", "emu_debug", "emu_media", "media", "music", "tools"];
        foreach (string expected in expectedGrouped)
        {
            Assert.Contains(expected, names);
        }

        // Every advertised tool must dispatch to a handler (never "Unknown MCP tool").
        foreach (string name in names)
        {
            (bool _, JsonObject payload) = await CallToolAsync(server, name, "{}");
            Assert.DoesNotContain("Unknown MCP tool", payload.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        }

        // Unknown tool must report error.
        (bool unknownError, JsonObject unknownPayload) = await CallToolAsync(server, "does_not_exist", "{}");
        Assert.True(unknownError);
        Assert.Contains("Unknown MCP tool", unknownPayload["error"]?.GetValue<string>() ?? string.Empty);

        // Malformed JSON must return JSON-RPC parse error -32700.
        string parseRaw = await server.HandleJsonRpcAsync("{not-json");
        JsonObject parseErr = JsonNode.Parse(parseRaw)!.AsObject();
        Assert.Equal(-32700, parseErr["error"]?["code"]?.GetValue<int>());
    }

    [Fact]
    public async Task EmuStatus_IncludesGamepadAssignmentsPerJoystickPort()
    {
        StubUserSettingsService settings = new(new UserSettings
        {
            ControllerSlotIndex = 2,
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["fake"] =
                [
                    new GamepadPortAssignment(1, 0, TargetProfileId: "joystick-2btn", DeadzonePercent: 18),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });
        FakeEmulator emulator = new();
        using McpServerHostedService server = CreateServer(emulator: emulator, userSettingsService: settings);

        (bool isError, JsonObject payload) = await CallToolAsync(server, "emu", """{"action":"status"}""");

        Assert.False(isError);
        JsonArray assignments = payload["gamepadAssignments"]!.AsArray();
        Assert.Equal(2, assignments.Count);

        JsonObject port1 = assignments[0]!.AsObject();
        Assert.Equal(1, port1["port"]!.GetValue<int>());
        Assert.Equal(0, port1["slotIndex"]!.GetValue<int>());
        Assert.Equal("joystick-2btn", port1["targetProfileId"]!.GetValue<string>());
        Assert.Equal(18, port1["deadzonePercent"]!.GetValue<int>());

        JsonObject port2 = assignments[1]!.AsObject();
        Assert.Equal(2, port2["port"]!.GetValue<int>());
        Assert.Equal(1, port2["slotIndex"]!.GetValue<int>());
        Assert.Null(port2["targetProfileId"]);
        Assert.Null(port2["deadzonePercent"]);
    }

    [Fact]
    public async Task ToolsList_ShouldNotExposeConsentMutationActions()
    {
        using McpServerHostedService server = CreateServer();
        string listRaw = await server.HandleJsonRpcAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        Assert.DoesNotContain("set_consent", listRaw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hostFolderConsent", listRaw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("networkConsent", listRaw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("enable_network", listRaw, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class StubUserSettingsService(UserSettings current) : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = current;
        public string SettingsFilePath => string.Empty;
#pragma warning disable CS0067
        public event EventHandler<UserSettings>? SettingsChanged;
#pragma warning restore CS0067
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            return Task.CompletedTask;
        }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            return Task.FromResult(Current);
        }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
    }

    private static int GetFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
