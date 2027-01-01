using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Modules;
using WpfApp4.RasterDisplay;
using WpfApp4.ViewModels;

namespace WpfApp4.Services.Mcp;

/// <summary>
/// Embedded Streamable HTTP MCP (Model Context Protocol, JSON-RPC 2.0) server hosted inside WpfApp4.
/// Exposes full UI visual tree inspection, element interaction, window management, keyboard automation,
/// command execution, and range/level-filtered log reading on localhost.
/// </summary>
public sealed partial class McpServerHostedService : IMcpServerService, IHostedService, IDisposable
{
    private static readonly string IecPrinterExpansionIds = string.Join(", ", PrinterProfiles.For(PrinterTransport.Iec).Select(profile => $"'printer-{profile.Id}' (device {profile.DeviceNumber})"));
    private static readonly string CentronicsPrinterExpansionIds = string.Join(", ", PrinterProfiles.For(PrinterTransport.Centronics).Select(profile => $"'printer-{profile.Id}'"));
    private static readonly string PrinterSaveMachineIds = string.Join(", ", ["c64", "vic20", "plus4", "pet", "cpm", "trs80", "amstrad", "msx", "zxspectrum", "kaypro", "atari800", "pc", "apple2", "sordm5"]);
    private const string IecPrinterMachines = "c64, vic20 and plus4";
    private const string ProtocolVersion = "2024-11-05";
    public const int MaxRequestBodyBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly IOptions<AppOptions> _appOptions;
    private readonly ILogger<McpServerHostedService> _logger;
    private readonly ILogReaderService _logReaderService;
    private readonly INavigationService _navigationService;
    private readonly ICommandRegistry _commandRegistry;
    private readonly IModuleCatalog _moduleCatalog;
    private readonly ILocalizationService _localizationService;
    private readonly IThemeService _themeService;
    private readonly IAppVersionProvider _versionProvider;
    private readonly IServiceProvider _serviceProvider;

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _listenLoopTask;
    private Process? _profilerProcess;
    private string? _profilerTracePath;
    private Task<string>? _profilerStderrTask;
    private bool _disposed;

    public McpServerHostedService(
        IOptions<AppOptions> appOptions,
        ILogger<McpServerHostedService> logger,
        ILogReaderService logReaderService,
        INavigationService navigationService,
        ICommandRegistry commandRegistry,
        IModuleCatalog moduleCatalog,
        ILocalizationService localizationService,
        IThemeService themeService,
        IAppVersionProvider versionProvider,
        IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(appOptions);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(logReaderService);
        ArgumentNullException.ThrowIfNull(navigationService);
        ArgumentNullException.ThrowIfNull(commandRegistry);
        ArgumentNullException.ThrowIfNull(moduleCatalog);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(versionProvider);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        _appOptions = appOptions;
        _logger = logger;
        _logReaderService = logReaderService;
        _navigationService = navigationService;
        _commandRegistry = commandRegistry;
        _moduleCatalog = moduleCatalog;
        _localizationService = localizationService;
        _themeService = themeService;
        _versionProvider = versionProvider;
        _serviceProvider = serviceProvider;
    }

    public bool IsListening => _listener is { IsListening: true };

    public Uri? EndpointUri { get; private set; }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        McpServerOptions options = _appOptions.Value.McpServer;
        if (!options.Enabled)
        {
            LogMcpDisabled(_logger);
            return Task.CompletedTask;
        }

        string host = NormalizeLoopbackHost(options.Host);
        string endpointPath = NormalizePath(options.EndpointPath);
        string prefix = $"http://{host}:{options.Port}/";
        EndpointUri = new Uri($"http://{host}:{options.Port}{endpointPath}");

        try
        {
            HttpListener listener = new();
            listener.Prefixes.Add(prefix);
            listener.Start();

            _listener = listener;
            _cts = new CancellationTokenSource();
            _listenLoopTask = Task.Run(() => ListenLoopAsync(listener, endpointPath, _cts.Token), CancellationToken.None);

            LogMcpStarted(_logger, EndpointUri);
        }
        catch (HttpListenerException ex)
        {
            EndpointUri = null;
            LogMcpStartFailed(_logger, prefix, ex);
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        CancellationTokenSource? cts = _cts;
        HttpListener? listener = _listener;
        Task? loop = _listenLoopTask;

        _cts = null;
        _listener = null;
        _listenLoopTask = null;

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            cts.Dispose();
        }

        if (listener is not null)
        {
            try
            {
                listener.Stop();
                listener.Close();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (loop is not null)
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
            }
        }

        LogMcpStopped(_logger);
    }

    public async Task<string> HandleJsonRpcAsync(string requestJson, CancellationToken cancellationToken = default)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(requestJson);
        }
        catch (JsonException ex)
        {
            return BuildErrorResponse(null, -32700, $"Parse error: {ex.Message}");
        }

        if (root is not JsonObject request)
        {
            return BuildErrorResponse(null, -32600, "Invalid JSON-RPC request object.");
        }

        JsonNode? idNode = request["id"]?.DeepClone();
        string? method = request["method"]?.GetValue<string>();
        JsonObject? @params = request["params"] as JsonObject;

        if (string.IsNullOrWhiteSpace(method))
        {
            return BuildErrorResponse(idNode, -32600, "Missing 'method' field.");
        }

        // JSON-RPC notifications have no id and require no response
        if (method.StartsWith("notifications/", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        try
        {
            JsonNode result = method switch
            {
                "initialize" => HandleInitialize(),
                "ping" => new JsonObject(),
                "tools/list" => HandleToolsList(),
                "tools/call" => await HandleToolsCallAsync(@params, cancellationToken).ConfigureAwait(false),
                "resources/list" => HandleResourcesList(),
                "resources/read" => await HandleResourcesReadAsync(@params, cancellationToken).ConfigureAwait(false),
                _ => throw new KeyNotFoundException($"Method '{method}' not found.")
            };

            return BuildSuccessResponse(idNode, result);
        }
        catch (KeyNotFoundException ex)
        {
            return BuildErrorResponse(idNode, -32601, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BuildErrorResponse(idNode, -32602, ex.Message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogMcpRequestFailed(_logger, method, ex);
            return BuildErrorResponse(idNode, -32603, ex.Message);
        }
    }

    private async Task ListenLoopAsync(HttpListener listener, string endpointPath, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleHttpContextAsync(context, endpointPath, cancellationToken), CancellationToken.None);
        }
    }

    private async Task HandleHttpContextAsync(HttpListenerContext context, string endpointPath, CancellationToken cancellationToken)
    {
        try
        {
            string path = context.Request.Url?.AbsolutePath ?? "/";

            if (string.Equals(path, "/health", StringComparison.OrdinalIgnoreCase))
            {
                string healthJson = JsonSerializer.Serialize(new
                {
                    status = "ok",
                    listening = IsListening,
                    endpoint = EndpointUri?.ToString()
                }, SerializerOptions);

                await WriteHttpResponseAsync(context.Response, 200, "application/json; charset=utf-8", healthJson, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!string.Equals(path, endpointPath, StringComparison.OrdinalIgnoreCase))
            {
                await WriteHttpResponseAsync(context.Response, 404, "application/json; charset=utf-8", "{\"error\":\"Not found\"}", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (string.Equals(context.Request.HttpMethod, "DELETE", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = 200;
                context.Response.Close();
                return;
            }

            if (!string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            {
                await WriteHttpResponseAsync(context.Response, 405, "application/json; charset=utf-8", "{\"error\":\"Method not allowed. Use POST with JSON-RPC 2.0.\"}", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (!IsAllowedOrigin(context.Request.Headers["Origin"]))
            {
                await WriteHttpResponseAsync(context.Response, 403, "application/json; charset=utf-8", "{\"error\":\"Forbidden origin. Only loopback origins are allowed.\"}", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (context.Request.ContentLength64 > MaxRequestBodyBytes)
            {
                await WriteHttpResponseAsync(context.Response, 413, "application/json; charset=utf-8", "{\"error\":\"Request body exceeds maximum allowed size.\"}", cancellationToken).ConfigureAwait(false);
                return;
            }

            string body;
            using (StreamReader reader = new(context.Request.InputStream, context.Request.ContentEncoding ?? Encoding.UTF8))
            {
                char[] buffer = new char[8192];
                StringBuilder sb = new();
                int totalChars = 0;
                int read;
                while ((read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    totalChars += read;
                    if (totalChars > MaxRequestBodyBytes)
                    {
                        await WriteHttpResponseAsync(context.Response, 413, "application/json; charset=utf-8", "{\"error\":\"Request body exceeds maximum allowed size.\"}", cancellationToken).ConfigureAwait(false);
                        return;
                    }
                    sb.Append(buffer, 0, read);
                }
                body = sb.ToString();
            }

            string responseJson = await HandleJsonRpcAsync(body, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(responseJson))
            {
                context.Response.StatusCode = 202;
                context.Response.Close();
                return;
            }

            await WriteHttpResponseAsync(context.Response, 200, "application/json; charset=utf-8", responseJson, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogMcpHttpError(_logger, ex);
            try
            {
                context.Response.StatusCode = 500;
                context.Response.Close();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private JsonObject HandleInitialize() => new()
    {
        ["protocolVersion"] = ProtocolVersion,
        ["capabilities"] = new JsonObject
        {
            ["tools"] = new JsonObject { ["listChanged"] = false },
            ["resources"] = new JsonObject { ["subscribe"] = false, ["listChanged"] = false }
        },
        ["serverInfo"] = new JsonObject
        {
            ["name"] = "wpfapp4-runtime",
            ["version"] = _versionProvider.InformationalVersion
        }
    };

    private string DescribeExpansions(string machineId) => string.Join(", ",
        _serviceProvider.GetServices<ExpansionInfo>().Where(info => info.MachineId == machineId && info.McpNote is not null)
            .Select(info => $"'{info.Id}' ({info.McpNote})"));

    private static JsonObject HandleToolsList()
    {
        JsonArray tools =
        [
            BuildToolSchema("app", "Inspect app state, run commands, read logs, or collect a profiler trace. Details: wpfapp4-runtime-mcp skill.", new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
                ["properties"] = new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("state", "command", "logs", "profiler_start", "profiler_status") },
                    ["commandId"] = new JsonObject { ["type"] = "string" },
                    ["minLevel"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Trace", "Debug", "Information", "Warning", "Error", "Critical") },
                    ["exactLevel"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Trace", "Debug", "Information", "Warning", "Error", "Critical") },
                    ["category"] = new JsonObject { ["type"] = "string" },
                    ["search"] = new JsonObject { ["type"] = "string" },
                    ["offset"] = new JsonObject { ["type"] = "integer", ["default"] = 0 },
                    ["limit"] = new JsonObject { ["type"] = "integer", ["default"] = 100 },
                    ["order"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("desc", "asc"), ["default"] = "desc" },
                    ["durationSeconds"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 120, ["default"] = 12 }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("ui", "List/control WPF windows, inspect or interact with UI elements, send keys, answer file dialogs, or capture screenshots.", new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
                ["properties"] = new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("windows", "window", "tree", "interact", "keys", "file_dialog", "screenshot", "renderer_capture") },
                    ["subAction"] = new JsonObject { ["type"] = "string", ["description"] = "Action for window, interact, or file_dialog." },
                    ["windowIndex"] = new JsonObject { ["type"] = "integer" },
                    ["titleContains"] = new JsonObject { ["type"] = "string" },
                    ["elementPath"] = new JsonObject { ["type"] = "string" },
                    ["name"] = new JsonObject { ["type"] = "string" },
                    ["automationId"] = new JsonObject { ["type"] = "string" },
                    ["text"] = new JsonObject { ["type"] = "string" },
                    ["keys"] = new JsonObject { ["type"] = "string" },
                    ["value"] = new JsonObject { ["type"] = "string" },
                    ["filePath"] = new JsonObject { ["type"] = "string" },
                    ["outputPath"] = new JsonObject { ["type"] = "string" },
                    ["mode"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("window", "desktop") },
                    ["maxDepth"] = new JsonObject { ["type"] = "integer", ["default"] = 14 },
                    ["onlyInteractive"] = new JsonObject { ["type"] = "boolean", ["default"] = false },
                    ["toElement"] = new JsonObject { ["type"] = "boolean", ["default"] = false },
                    ["holdMs"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = MaxKeyHoldMs, ["default"] = DefaultKeyHoldMs },
                    ["includeBase64"] = new JsonObject { ["type"] = "boolean" },
                    ["applyPixelAspect"] = new JsonObject { ["type"] = "boolean", ["default"] = true },
                    ["scale"] = new JsonObject { ["type"] = "integer", ["default"] = 2 }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("machines", "List, add, open, remove, configure, verify profiles, or manage firmware for machine instances.", new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
                ["properties"] = new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("list", "add", "open", "remove", "configure", "firmware", "verify_profile") },
                    ["subAction"] = new JsonObject { ["type"] = "string", ["description"] = "Action for configure or firmware." },
                    ["type"] = new JsonObject { ["type"] = "string" },
                    ["instanceId"] = new JsonObject { ["type"] = "string" },
                    ["machineId"] = new JsonObject { ["type"] = "string" },
                    ["force"] = new JsonObject { ["type"] = "boolean" },
                    ["filePath"] = new JsonObject { ["type"] = "string" },
                    ["cardId"] = new JsonObject { ["type"] = "string" },
                    ["pageId"] = new JsonObject { ["type"] = "string" },
                    ["parameter"] = new JsonObject { ["type"] = "string" },
                    ["value"] = new JsonObject { ["type"] = "string" }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("emu", "Control emulator power, execution, reset, input, display, speed, save states, capture, expansions, serial, and printer. Details: MCP-TOOLS.md.", new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
                ["properties"] = new JsonObject
                {
                    ["machineId"] = new JsonObject { ["type"] = "string" },
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("status", "power_on", "power_off", "start", "stop", "reset", "send_text", "select_profile", "set_speed", "set_display", "set_video_connection", "set_joystick", "set_mouse", "set_light_pen", "get_pointer", "move_pointer", "onscreen_keyboard", "user_port_set", "user_port_strobe", "nes_set_buttons", "set_expansion", "set_cia_revision", "quicksave", "quickload", "save_state", "load_state", "screenshot", "wav_start", "wav_stop", "serial_attach", "serial_send", "serial_read", "serial_clear", "serial_configure", "serial_interface", "printer_raw", "printer_save", "printer_clear", "printer_file_attach", "printer_file_detach", "pcm_diagnostics_enable", "pcm_diagnostics_snapshot", "pcm_diagnostics_disable", "profiler_start", "profiler_status") },
                    ["text"] = new JsonObject { ["type"] = "string" },
                    ["filePath"] = new JsonObject { ["type"] = "string" },
                    ["profileId"] = new JsonObject { ["type"] = "string" },
                    ["speed"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("realtime", "unlimited") },
                    ["expansionId"] = new JsonObject { ["type"] = "string" },
                    ["attached"] = new JsonObject { ["type"] = "boolean" },
                    ["port"] = new JsonObject { ["type"] = "integer", ["default"] = 1 },
                    ["buttons"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("up", "down", "left", "right", "fire") } },
                    ["nesButtons"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("A", "B", "Select", "Start", "Up", "Down", "Left", "Right") } },
                    ["peripheralId"] = new JsonObject { ["type"] = "string" },
                    ["baud"] = new JsonObject { ["type"] = "integer", ["enum"] = new JsonArray(SerialLineOptions.BaudRates.Select(b => (JsonNode?)JsonValue.Create(b)).ToArray()) },
                    ["format"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(SerialLineOptions.Formats.Select(f => (JsonNode?)JsonValue.Create(f)).ToArray()) },
                    ["flow"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("none", "rtscts") },
                    ["serialPort"] = new JsonObject { ["type"] = "string" },
                    ["interfaceId"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(SerialInterfaceIds.C64.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()) },
                    ["ciaRevision"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("6526", "6526a") },
                    ["videoConnection"] = new JsonObject { ["type"] = "string" },
                    ["durationSeconds"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 120, ["default"] = 12 }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("emu_debug", "Step CPU, manage breakpoints, inspect registers/disassembly/memory, and read NES PPU memory.", new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
                ["properties"] = new JsonObject
                {
                    ["machineId"] = new JsonObject { ["type"] = "string" },
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("debug_open", "debug_close", "debug_step", "debug_bp_toggle", "debug_bp_clear", "debug_inspect", "debug_read_memory", "nes_ppu_state", "nes_ppu_palette", "nes_ppu_oam", "nes_ppu_nametables", "nes_ppu_patterns") },
                    ["address"] = new JsonObject
                    {
                        ["anyOf"] = new JsonArray(
                            new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = uint.MaxValue },
                            new JsonObject { ["type"] = "string", ["pattern"] = @"^\$[0-9A-Fa-f]{1,8}$" })
                    },
                    ["length"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = MaxMemoryReadLength, ["default"] = 64 },
                    ["count"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 64, ["default"] = 10 },
                    ["codeBitness"] = new JsonObject { ["type"] = "integer", ["enum"] = new JsonArray(16, 32) }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("emu_media", "Insert, eject, save, or configure floppy, hard disk, CD-ROM, tape, cartridge, Microdrive, and raw program slots.", new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
                ["properties"] = new JsonObject
                {
                    ["machineId"] = new JsonObject { ["type"] = "string" },
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("status", "disk_insert", "disk_eject", "disk_save", "disk_configure", "tape_load", "tape_play", "tape_record", "tape_stop", "tape_save", "tape_rewind", "tape_eject", "cartridge_insert", "cartridge_eject", "microdrive_insert", "microdrive_eject", "microdrive_new", "microdrive_save", "microdrive_protect", "harddisk_insert", "harddisk_eject", "cdrom_insert", "cdrom_eject", "program_load") },
                    ["filePath"] = new JsonObject { ["type"] = "string" },
                    ["driveIndex"] = new JsonObject { ["type"] = "integer", ["default"] = 0 },
                    ["writeProtected"] = new JsonObject { ["type"] = "boolean" },
                    ["loadAddress"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 65535 },
                    ["startAddress"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 65535 },
                    ["driveConfiguration"] = new JsonObject { ["type"] = "object" }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("media", "Browse, inspect, create, partition, edit, and extract files from disk and tape images in Media Explorer.", new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
                ["properties"] = new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("state", "open", "create_image", "partition", "select", "read_entry", "write_file", "delete_file", "segment", "sector", "extract", "mount_program", "run_program") },
                    ["path"] = new JsonObject { ["type"] = "string" },
                    ["partition"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 32 },
                    ["index"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0 },
                    ["limit"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 5000 },
                    ["side"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0 },
                    ["track"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0 },
                    ["sector"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0 },
                    ["name"] = new JsonObject { ["type"] = "string" },
                    ["text"] = new JsonObject { ["type"] = "string" },
                    ["base64"] = new JsonObject { ["type"] = "string" },
                    ["fileType"] = new JsonObject { ["type"] = "string" },
                    ["volumeName"] = new JsonObject { ["type"] = "string" },
                    ["blocks"] = new JsonObject { ["type"] = "integer", ["minimum"] = 16 }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("music", "Control the Music player or AdLib (YM3812) instrument tester.", new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
                ["properties"] = new JsonObject
                {
                    ["target"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("player", "adlib"), ["default"] = "player" },
                    ["action"] = new JsonObject { ["type"] = "string" },
                    ["path"] = new JsonObject { ["type"] = "string" },
                    ["enabled"] = new JsonObject { ["type"] = "boolean" },
                    ["name"] = new JsonObject { ["type"] = "string" },
                    ["role"] = new JsonObject { ["type"] = "string", ["enum"] = EnumValues<AdLibOperatorRole>() },
                    ["parameter"] = new JsonObject { ["type"] = "string", ["enum"] = EnumValues<AdLibOperatorParameter>() },
                    ["value"] = new JsonObject { ["type"] = "number" },
                    ["note"] = new JsonObject { ["type"] = "integer" }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("tools", "Control auxiliary workspace tools: Raster Display, Terminal, Chip Demos, and CPU Workbench.", new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
                ["properties"] = new JsonObject
                {
                    ["target"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("raster", "terminal", "chip_demos", "cpu_workbench") },
                    ["action"] = new JsonObject { ["type"] = "string" }
                },
                ["required"] = new JsonArray("target", "action")
            })
        ];

        return new JsonObject { ["tools"] = tools };
    }

    private static JsonObject CloneArgsWithAction(JsonObject args, string? action)
    {
        JsonObject clone = [];
        foreach (KeyValuePair<string, JsonNode?> kv in args)
        {
            if (string.Equals(kv.Key, "subAction", StringComparison.Ordinal)) continue;
            clone[kv.Key] = kv.Value?.DeepClone();
        }
        if (action is not null) clone["action"] = action;
        return clone;
    }

    private async Task<object> DispatchGroupedAppAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string action = GetOptionalString(args, "action") ?? throw new ArgumentException("Parameter 'action' is required for app.");
        return action switch
        {
            "state" => BuildAppStatePayload(),
            "command" => await RunOnUiAsync(() => HandleCommandsExecute(args), cancellationToken).ConfigureAwait(false),
            "logs" => await HandleLogsReadAsync(args, cancellationToken).ConfigureAwait(false),
            "profiler_start" => HandleProfiler(CloneArgsWithAction(args, "start")),
            "profiler_status" => HandleProfiler(CloneArgsWithAction(args, "status")),
            _ => throw new ArgumentException($"Unsupported app action '{action}'.")
        };
    }

    private async Task<object> DispatchGroupedUiAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string action = GetOptionalString(args, "action") ?? throw new ArgumentException("Parameter 'action' is required for ui.");
        string? subAction = GetOptionalString(args, "subAction");
        return action switch
        {
            "windows" => await WpfUiAutomationBridge.ListWindowsAsync(cancellationToken).ConfigureAwait(false),
            "window" => await HandleWindowControlAsync(CloneArgsWithAction(args, subAction ?? throw new ArgumentException("Parameter 'subAction' is required for ui.window.")), cancellationToken).ConfigureAwait(false),
            "tree" => await HandleInspectTreeAsync(args, cancellationToken).ConfigureAwait(false),
            "interact" => await HandleUiInteractAsync(CloneArgsWithAction(args, subAction ?? throw new ArgumentException("Parameter 'subAction' is required for ui.interact.")), cancellationToken).ConfigureAwait(false),
            "keys" => await HandleKeyboardSendAsync(args, cancellationToken).ConfigureAwait(false),
            "file_dialog" => HandleFileDialog(CloneArgsWithAction(args, subAction ?? throw new ArgumentException("Parameter 'subAction' is required for ui.file_dialog."))),
            "screenshot" => await HandleScreenScreenshotAsync(args, cancellationToken).ConfigureAwait(false),
            "renderer_capture" => HandleRendererCapture(args),
            _ => throw new ArgumentException($"Unsupported ui action '{action}'.")
        };
    }

    private async Task<object> DispatchGroupedMachinesAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string action = GetOptionalString(args, "action") ?? throw new ArgumentException("Parameter 'action' is required for machines.");
        string? subAction = GetOptionalString(args, "subAction");
        return action switch
        {
            "list" or "add" or "open" or "remove" => await RunOnUiAsync(() => HandleMachinesControl(args), cancellationToken).ConfigureAwait(false),
            "configure" => await RunOnUiAsync(() => HandleMachineConfigure(CloneArgsWithAction(args, subAction ?? throw new ArgumentException("Parameter 'subAction' is required for machines.configure."))), cancellationToken).ConfigureAwait(false),
            "firmware" => await RunOnUiAsync(() => HandleMachineFirmwareAsync(CloneArgsWithAction(args, subAction ?? throw new ArgumentException("Parameter 'subAction' is required for machines.firmware."))), cancellationToken).ConfigureAwait(false),
            "verify_profile" => await RunOnUiAsync(() => HandleProfileVerify(args), cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentException($"Unsupported machines action '{action}'.")
        };
    }

    private async Task<object> DispatchGroupedEmuAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string action = GetOptionalString(args, "action") ?? throw new ArgumentException("Parameter 'action' is required for emu.");
        if (action is "profiler_start" or "profiler_status")
        {
            return HandleProfiler(CloneArgsWithAction(args, action == "profiler_start" ? "start" : "status"));
        }

        return await RunOnUiAsync(() => HandleEmulatorControl(args), cancellationToken).ConfigureAwait(false);
    }

    private async Task<object> DispatchGroupedMusicAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string target = GetOptionalString(args, "target") ?? "player";
        return target switch
        {
            "player" => await RunOnUiAsync(() => HandleMusicControl(args), cancellationToken).ConfigureAwait(false),
            "adlib" => await RunOnUiAsync(() => HandleAdLibTester(args), cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentException($"Unsupported music target '{target}'.")
        };
    }

    private async Task<object> DispatchGroupedToolsAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string target = GetOptionalString(args, "target") ?? throw new ArgumentException("Parameter 'target' is required for tools.");
        return target switch
        {
            "raster" => await RunOnUiAsync(() => HandleRasterDisplay(args), cancellationToken).ConfigureAwait(false),
            "terminal" => await RunOnUiAsync(() => TerminalControlTool.Handle(TerminalControlTool.Resolve(_serviceProvider), args), cancellationToken).ConfigureAwait(false),
            "chip_demos" => await RunOnUiAsync(() => ChipDemosControlTool.Handle(ChipDemosControlTool.Resolve(_serviceProvider), args), cancellationToken).ConfigureAwait(false),
            "cpu_workbench" => await RunOnUiAsync(() => CpuWorkbenchTool.Handle(_serviceProvider, args), cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentException($"Unsupported tools target '{target}'.")
        };
    }

    private async Task<JsonObject> HandleToolsCallAsync(JsonObject? @params, CancellationToken cancellationToken)
    {
        string? toolName = @params?["name"]?.GetValue<string>();
        JsonObject args = @params?["arguments"] as JsonObject ?? new JsonObject();

        if (string.IsNullOrWhiteSpace(toolName))
        {
            throw new ArgumentException("Missing tool 'name'.");
        }

        try
        {
            object payload = toolName switch
            {
                // Grouped domain tools (advertised in tools/list).
                "app" => await DispatchGroupedAppAsync(args, cancellationToken).ConfigureAwait(false),
                "ui" => await DispatchGroupedUiAsync(args, cancellationToken).ConfigureAwait(false),
                "machines" => await DispatchGroupedMachinesAsync(args, cancellationToken).ConfigureAwait(false),
                "emu" or "emu_debug" => await DispatchGroupedEmuAsync(args, cancellationToken).ConfigureAwait(false),
                "emu_media" => await RunOnUiAsync(() => HandleEmulatorMedia(args), cancellationToken).ConfigureAwait(false),
                "media" => await RunOnUiAsync(() => HandleMediaBrowser(args), cancellationToken).ConfigureAwait(false),
                "music" => await DispatchGroupedMusicAsync(args, cancellationToken).ConfigureAwait(false),
                "tools" => await DispatchGroupedToolsAsync(args, cancellationToken).ConfigureAwait(false),

                // Legacy flat aliases (kept unlisted for backwards compatibility with existing scripts).
                "app_get_state" => BuildAppStatePayload(),
                "windows_list" => await WpfUiAutomationBridge.ListWindowsAsync(cancellationToken).ConfigureAwait(false),
                "window_control" => await HandleWindowControlAsync(args, cancellationToken).ConfigureAwait(false),
                "ui_inspect_tree" => await HandleInspectTreeAsync(args, cancellationToken).ConfigureAwait(false),
                "ui_interact" => await HandleUiInteractAsync(args, cancellationToken).ConfigureAwait(false),
                "keyboard_send" => await HandleKeyboardSendAsync(args, cancellationToken).ConfigureAwait(false),
                "commands_execute" => await RunOnUiAsync(() => HandleCommandsExecute(args), cancellationToken).ConfigureAwait(false),
                "screen_screenshot" => await HandleScreenScreenshotAsync(args, cancellationToken).ConfigureAwait(false),
                "renderer_capture" => HandleRendererCapture(args),
                "logs_read" => await HandleLogsReadAsync(args, cancellationToken).ConfigureAwait(false),
                "machines_control" => await RunOnUiAsync(() => HandleMachinesControl(args), cancellationToken).ConfigureAwait(false),
                "music_control" => await RunOnUiAsync(() => HandleMusicControl(args), cancellationToken).ConfigureAwait(false),
                "media_browser" => await RunOnUiAsync(() => HandleMediaBrowser(args), cancellationToken).ConfigureAwait(false),
                "adlib_tester" => await RunOnUiAsync(() => HandleAdLibTester(args), cancellationToken).ConfigureAwait(false),
                "file_dialog" => HandleFileDialog(args),
                "emulator_media" => await RunOnUiAsync(() => HandleEmulatorMedia(args), cancellationToken).ConfigureAwait(false),
                "emulator_control" => await DispatchGroupedEmuAsync(args, cancellationToken).ConfigureAwait(false),
                "machine_firmware" => await RunOnUiAsync(() => HandleMachineFirmwareAsync(args), cancellationToken).ConfigureAwait(false),
                "raster_display" => await RunOnUiAsync(() => HandleRasterDisplay(args), cancellationToken).ConfigureAwait(false),
                "terminal_control" => await RunOnUiAsync(() => TerminalControlTool.Handle(TerminalControlTool.Resolve(_serviceProvider), args), cancellationToken).ConfigureAwait(false),
                "chip_demos" => await RunOnUiAsync(() => ChipDemosControlTool.Handle(ChipDemosControlTool.Resolve(_serviceProvider), args), cancellationToken).ConfigureAwait(false),
                "cpu_workbench" => await RunOnUiAsync(() => CpuWorkbenchTool.Handle(_serviceProvider, args), cancellationToken).ConfigureAwait(false),
                "machine_configure" => await RunOnUiAsync(() => HandleMachineConfigure(args), cancellationToken).ConfigureAwait(false),
                "profiler" => HandleProfiler(args),
                "profile_verify" => await RunOnUiAsync(() => HandleProfileVerify(args), cancellationToken).ConfigureAwait(false),
                _ => throw new KeyNotFoundException($"Unknown MCP tool '{toolName}'.")
            };

            return BuildToolResult(JsonSerializer.Serialize(payload, SerializerOptions), isError: false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return BuildToolResult(JsonSerializer.Serialize(new { error = ex.Message }, SerializerOptions), isError: true);
        }
    }

    private static async Task<object> RunOnUiAsync(Func<object> action, CancellationToken cancellationToken)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            return action();
        }

        return await dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken);
    }

    private static async Task<object> RunOnUiAsync(Func<Task<object>> action, CancellationToken cancellationToken)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            return await action().ConfigureAwait(false);
        }

        Task<object> onUi = await dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(false);
        return await onUi.ConfigureAwait(false);
    }

    private const int MaxMemoryReadLength = 4096;

    private object HandleProfiler(JsonObject args)
    {
        string action = GetOptionalString(args, "action") ?? throw new ArgumentException("Parameter 'action' is required.");
        if (action == "start")
        {
            int durationSeconds = args["durationSeconds"]?.GetValue<int>() ?? 12;
            if (durationSeconds is < 1 or > 120)
            {
                throw new ArgumentException("Profiler duration must be from 1 to 120 seconds.");
            }

            if (_profilerProcess is { HasExited: false })
            {
                throw new InvalidOperationException("A profiler trace is already running.");
            }

            _profilerProcess?.Dispose();
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "Profiles");
            Directory.CreateDirectory(directory);
            _profilerTracePath = Path.Combine(directory, $"wpfapp4-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.nettrace");

            ProcessStartInfo startInfo = new("dotnet-trace")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("collect");
            startInfo.ArgumentList.Add("--process-id");
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--profile");
            startInfo.ArgumentList.Add("dotnet-sampled-thread-time");
            startInfo.ArgumentList.Add("--providers");
            startInfo.ArgumentList.Add("Microsoft-Windows-DotNETRuntime:0x4000:5");
            startInfo.ArgumentList.Add("--duration");
            startInfo.ArgumentList.Add(TimeSpan.FromSeconds(durationSeconds).ToString("c", CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--output");
            startInfo.ArgumentList.Add(_profilerTracePath);

            _profilerProcess = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start dotnet-trace.");
            _ = _profilerProcess.StandardOutput.ReadToEndAsync();
            _profilerStderrTask = _profilerProcess.StandardError.ReadToEndAsync();
            return new { status = "started", processId = Environment.ProcessId, durationSeconds, tracePath = _profilerTracePath };
        }

        if (action != "status")
        {
            throw new ArgumentException("Profiler action must be 'start' or 'status'.");
        }

        Process? process = _profilerProcess;
        if (process is null)
        {
            return new { status = "idle", tracePath = (string?)null };
        }

        if (!process.HasExited)
        {
            return new { status = "collecting", processId = process.Id, tracePath = _profilerTracePath };
        }

        return new
        {
            status = process.ExitCode == 0 ? "complete" : "failed",
            exitCode = process.ExitCode,
            tracePath = _profilerTracePath,
            standardError = _profilerStderrTask?.GetAwaiter().GetResult()
        };
    }

    // Several 50 Hz frames: emulated keyboards are scanned once per frame.
    private const int DefaultKeyHoldMs = 100;
    private const int MaxKeyHoldMs = 5000;

    private object HandleEmulatorMedia(JsonObject args)
    {
        string action = GetOptionalString(args, "action") ?? "status";
        IEmulatorRuntimeController controller = ResolveEmulatorController(args, mayAdd: !IsReadOnlyAction(action));
        string? filePath = GetOptionalString(args, "filePath");
        int driveIndex = GetOptionalInt(args, "driveIndex") ?? 0;

        bool ok = action.ToLowerInvariant() switch
        {
            "status" => true,
            "disk_insert" => !string.IsNullOrWhiteSpace(filePath)
                ? controller.InsertDisk(filePath, driveIndex)
                : throw new ArgumentException("Parameter 'filePath' is required for disk_insert."),
            "disk_eject" => controller.EjectDisk(driveIndex),
            "disk_save" => Require<IEmulatorDiskDrives>(controller).SaveDisk(driveIndex),
            "disk_configure" => ConfigureDiskDrive(controller, driveIndex, args),
            "tape_load" => !string.IsNullOrWhiteSpace(filePath)
                ? controller.LoadTape(filePath)
                : throw new ArgumentException("Parameter 'filePath' is required for tape_load."),
            "tape_play" => controller.TapeControl("play"),
            // Machines without a recorder return false.
            "tape_record" => controller.TapeControl("record"),
            "tape_stop" => controller.TapeControl("stop"),
            "tape_save" => !string.IsNullOrWhiteSpace(filePath)
                ? Require<IEmulatorTapeWriter>(controller).SaveTape(filePath)
                : throw new ArgumentException("Parameter 'filePath' is required for tape_save."),
            "tape_rewind" => controller.TapeControl("rewind"),
            "tape_eject" => controller.TapeControl("eject"),
            "cartridge_insert" => !string.IsNullOrWhiteSpace(filePath)
                ? Require<IEmulatorCartridgeController>(controller).InsertCartridge(filePath)
                : throw new ArgumentException("Parameter 'filePath' is required for cartridge_insert."),
            "cartridge_eject" => Require<IEmulatorCartridgeController>(controller).EjectCartridge(),
            "microdrive_insert" => !string.IsNullOrWhiteSpace(filePath)
                ? ApplyMicrodrive(controller, drives => drives.InsertMicrodriveCartridge(driveIndex, filePath))
                : throw new ArgumentException("Parameter 'filePath' is required for microdrive_insert."),
            "microdrive_eject" => ApplyMicrodrive(controller, drives => drives.EjectMicrodriveCartridge(driveIndex)),
            "microdrive_new" => !string.IsNullOrWhiteSpace(filePath)
                ? ApplyMicrodrive(controller, drives => drives.CreateMicrodriveCartridge(driveIndex, filePath))
                : throw new ArgumentException("Parameter 'filePath' is required for microdrive_new."),
            "microdrive_save" => ApplyMicrodrive(controller, drives => drives.SaveMicrodriveCartridge(driveIndex)),
            "microdrive_protect" => GetOptionalBool(args, "writeProtected") is { } writeProtected
                ? ApplyMicrodrive(controller, drives => drives.SetMicrodriveWriteProtection(driveIndex, writeProtected))
                : throw new ArgumentException("Parameter 'writeProtected' is required for microdrive_protect."),
            "harddisk_insert" => !string.IsNullOrWhiteSpace(filePath)
                ? Require<IEmulatorHardDiskController>(controller).InsertHardDisk(filePath, GetOptionalBool(args, "writeProtected") != true)
                : throw new ArgumentException("Parameter 'filePath' is required for harddisk_insert."),
            "harddisk_eject" => Require<IEmulatorHardDiskController>(controller).EjectHardDisk(),
            "cdrom_insert" => !string.IsNullOrWhiteSpace(filePath)
                ? Require<IEmulatorCdRomController>(controller).InsertCdRom(filePath)
                : throw new ArgumentException("Parameter 'filePath' is required for cdrom_insert."),
            "cdrom_eject" => Require<IEmulatorCdRomController>(controller).EjectCdRom(),
            "program_load" => ApplyProgramLoad(controller, filePath, GetOptionalInt(args, "loadAddress"), GetOptionalInt(args, "startAddress")),
            _ => throw new ArgumentException($"Unsupported emulator_media action '{action}'.")
        };

        return new
        {
            success = ok,
            action,
            instanceId = InstanceIdOf(controller),
            status = controller.GetStatus(),
            cartridgeInserted = (controller as IEmulatorCartridgeController)?.IsCartridgeInserted,
            hardDisk = (controller as IEmulatorHardDiskController)?.HardDisk,
            hardDiskError = (controller as IEmulatorHardDiskController)?.HardDiskError,
            cdRom = (controller as IEmulatorCdRomController)?.CdRom is { } cd ? new { image = cd.ImageName, hasDisc = cd.HasDisc, removalPrevented = cd.RemovalPrevented, description = cd.Description } : null,
            cdRomError = (controller as IEmulatorCdRomController)?.CdRomError,
            disks = (controller as IEmulatorDiskDrives)?.DiskDrives
                .Select(d => new { driveIndex = d.DriveIndex, path = d.Path, writable = d.Writable, unsavedChanges = d.UnsavedChanges }),
            driveConfigurations = (controller as IEmulatorDiskDriveConfiguration)?.DiskDriveConfigurations,
            microdrives = (controller as IEmulatorMicrodriveController)?.Microdrives
                .Select(d => new { driveIndex = d.Index, cartridge = d.CartridgeName, sectors = d.SectorCount, motorOn = d.IsMotorOn, writeProtected = d.IsWriteProtected, unsavedChanges = d.HasUnsavedChanges })
        };
    }

    private static bool ConfigureDiskDrive(IEmulatorRuntimeController controller, int driveIndex, JsonObject args)
    {
        var target = Require<IEmulatorDiskDriveConfiguration>(controller);
        int? stepRate = args["driveConfiguration"] is JsonObject settings ? GetOptionalInt(settings, "stepRate") : null;
        if (args["driveConfiguration"] is not JsonObject config ||
            GetOptionalBool(config, "eightInch") is not { } eightInch ||
            GetOptionalBool(config, "doubleSided") is not { } doubleSided ||
            GetOptionalBool(config, "doubleTrack") is not { } doubleTrack ||
            stepRate is not (>= 0 and <= 3))
            throw new ArgumentException("disk_configure requires a complete driveConfiguration with stepRate from 0 to 3.");
        return target.ConfigureDiskDrive(new(driveIndex, eightInch, doubleSided, doubleTrack, (byte)stepRate.Value));
    }

    private static bool ApplyProgramLoad(IEmulatorRuntimeController controller, string? filePath, int? loadAddress, int? startAddress)
    {
        IEmulatorProgramController programs = Require<IEmulatorProgramController>(controller);
        if (string.IsNullOrWhiteSpace(filePath) || loadAddress is not (>= 0 and <= 0xFFFF) || startAddress is < 0 or > 0xFFFF)
        {
            throw new ArgumentException("program_load requires 'filePath' and 'loadAddress' (0-65535); 'startAddress' is optional.");
        }

        return programs.LoadProgram(filePath, (ushort)loadAddress.Value, (ushort?)startAddress)
            ? true
            : throw new ArgumentException(programs.ProgramError ?? "The program could not be loaded.");
    }

    private object HandleProfileVerify(JsonObject args)
    {
        if (GetOptionalString(args, "machineId") is null)
            throw new ArgumentException("Parameter 'machineId' is required.");
        IEmulatorRuntimeController machine = ResolveEmulatorController(args, mayAdd: false);
        IEmulatorConfigurationController controller = Require<IEmulatorConfigurationController>(machine);
        IProfileVerificationService? service = _serviceProvider.GetService<IProfileVerificationService>();
        bool valid = new ConfigurationValidator(controller.Catalog).Validate(controller.Configuration).IsValid;
        ProfileVerification result = valid
            ? service?.Inspect(controller.Catalog, controller.Configuration) ?? new("unsupported")
            : new("invalid");
        return new
        {
            machineId = InstanceIdOf(machine) ?? machine.MachineId,
            configurationId = controller.Configuration.Id,
            result.State,
            result.IsVerified,
            result.ProfileId,
            result.Timing
        };
    }

    private object HandleMachineConfigure(JsonObject args)
    {
        string action = (GetOptionalString(args, "action") ?? "get").ToLowerInvariant();
        ConfigurationStore? store = _serviceProvider.GetService<ConfigurationStore>();
        if (MachineConfigureTool.IsLibraryOnly(action))
        {
            LogMachineConfigure(action, null);
            return MachineConfigureTool.Library(store, action, args);
        }

        IEmulatorRuntimeController machine = ResolveEmulatorController(args, mayAdd: !MachineConfigureTool.IsReadOnly(action));
        IEmulatorConfigurationController controller = Require<IEmulatorConfigurationController>(machine);
        string? instanceId = InstanceIdOf(machine);
        LogMachineConfigure(action, instanceId ?? machine.MachineId);
        return MachineConfigureTool.Handle(machine, controller, instanceId, store, action, args, _localizationService.GetString);
    }

    private async Task<object> HandleMachineFirmwareAsync(JsonObject args)
    {
        string action = GetOptionalString(args, "action") ?? "status";
        IEmulatorRuntimeController machine = ResolveEmulatorController(args, mayAdd: false);
        string normalizedAction = action.ToLowerInvariant();
        if (normalizedAction is "card_select_rom" or "card_clear_rom")
        {
            IEmulatorCardFirmwareController cardFirmware = Require<IEmulatorCardFirmwareController>(machine);
            string? cardId = GetOptionalString(args, "cardId");
            if (string.IsNullOrWhiteSpace(cardId)) throw new ArgumentException($"Parameter 'cardId' is required for {normalizedAction}.");
            string? cardRomPath = GetOptionalString(args, "filePath");
            if (normalizedAction == "card_select_rom" && string.IsNullOrWhiteSpace(cardRomPath))
                throw new ArgumentException("Parameter 'filePath' is required for card_select_rom.");
            IEmulatorFirmwareController cardStatus = Require<IEmulatorFirmwareController>(machine);
            bool cardSuccess = await cardFirmware.SelectCardFirmwareAsync(cardId,
                normalizedAction == "card_clear_rom" ? null : cardRomPath).ConfigureAwait(true);
            return new { success = cardSuccess, firmware = cardStatus.FirmwareStatus, cardFirmware = cardFirmware.CardFirmwareStatus };
        }
        if (normalizedAction is "disk2_select_p5" or "disk2_select_p6" or "disk2_clear")
        {
            IEmulatorDiskFirmwareController diskFirmware = Require<IEmulatorDiskFirmwareController>(machine);
            string? diskRomPath = GetOptionalString(args, "filePath");
            bool diskSuccess = normalizedAction switch
            {
                "disk2_select_p5" => !string.IsNullOrWhiteSpace(diskRomPath)
                    ? await diskFirmware.SelectDisk2P5FirmwareAsync(diskRomPath).ConfigureAwait(true)
                    : throw new ArgumentException("Parameter 'filePath' is required for disk2_select_p5."),
                "disk2_select_p6" => !string.IsNullOrWhiteSpace(diskRomPath)
                    ? await diskFirmware.SelectDisk2P6FirmwareAsync(diskRomPath).ConfigureAwait(true)
                    : throw new ArgumentException("Parameter 'filePath' is required for disk2_select_p6."),
                _ => await diskFirmware.ClearDisk2FirmwareAsync().ConfigureAwait(true)
            };
            IEmulatorFirmwareController diskStatus = Require<IEmulatorFirmwareController>(machine);
            return new { success = diskSuccess, firmware = diskStatus.FirmwareStatus, diskFirmware = diskFirmware.DiskFirmwareStatus };
        }
        IEmulatorFirmwareController firmware = Require<IEmulatorFirmwareController>(machine);
        string? path = GetOptionalString(args, "filePath");
        string? page = GetOptionalString(args, "pageId");
        bool success = action.ToLowerInvariant() switch
        {
            "status" => true,
            "diagnostic" => await firmware.UseDiagnosticFirmwareAsync().ConfigureAwait(true),
            "select_main" => !string.IsNullOrWhiteSpace(path)
                ? await firmware.SelectMainFirmwareAsync(path).ConfigureAwait(true)
                : throw new ArgumentException("Parameter 'filePath' is required for select_main."),
            "select_page" => !string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(page)
                ? await firmware.SelectFirmwarePageAsync(page, path).ConfigureAwait(true)
                : throw new ArgumentException("Parameters 'pageId' and 'filePath' are required for select_page."),
            "select_aid" => !string.IsNullOrWhiteSpace(path)
                ? await firmware.SelectExtensionFirmwareAsync(path).ConfigureAwait(true)
                : throw new ArgumentException("Parameter 'filePath' is required for select_aid."),
            "clear_aid" => await firmware.SelectExtensionFirmwareAsync(null).ConfigureAwait(true),
            _ => throw new ArgumentException($"Unsupported machine_firmware action '{action}'.")
        };
        return new { success, firmware = firmware.FirmwareStatus, cardFirmware = (machine as IEmulatorCardFirmwareController)?.CardFirmwareStatus,
            diskFirmware = (machine as IEmulatorDiskFirmwareController)?.DiskFirmwareStatus };
    }

    private object HandleEmulatorControl(JsonObject args)
    {
        string action = GetOptionalString(args, "action") ?? "status";
        IEmulatorRuntimeController controller = ResolveEmulatorController(args, mayAdd: !IsReadOnlyAction(action));
        string? text = GetOptionalString(args, "text");
        string? filePath = GetOptionalString(args, "filePath");
        string? profileId = GetOptionalString(args, "profileId");
        IEmulatorDebuggerController? debugger = controller as IEmulatorDebuggerController;
        uint maxAddress = debugger?.MaximumDebugAddress ?? ushort.MaxValue;
        uint? addressArg = GetDebugAddress(args["address"], maxAddress);

        int countArg = Math.Clamp(GetOptionalInt(args, "count") ?? 10, 1, 64);
        object? memory = null;
        IReadOnlyList<string>? printoutFiles = null;
        IEmulatorNesController? nesController = controller as IEmulatorNesController;
        EmulatorNesPpuState? nesPpuState = null;
        byte[]? nesPpuData = null;
        byte[]? printerRaw = null;
        EmulatorPcmWriteSnapshot? pcmDiagnostics = null;

        bool ok = action.ToLowerInvariant() switch
        {
            "status" => true,
            "power_on" or "on" => controller.PowerOn(),
            "power_off" or "off" => controller.PowerOff(),
            "start" or "resume" => controller.Start(),
            "stop" or "pause" => controller.Stop(),
            "send_text" => !string.IsNullOrEmpty(text)
                ? controller.SendText(text)
                : throw new ArgumentException("Parameter 'text' is required for send_text."),
            "reset" => controller.Reset(),
            "pcm_diagnostics_enable" => EnablePcmDiagnostics(controller, ref pcmDiagnostics),
            "pcm_diagnostics_snapshot" => (pcmDiagnostics = Require<IEmulatorPcmWriteDiagnostics>(controller).GetPcmWriteSnapshot()) is not null,
            "pcm_diagnostics_disable" => DisablePcmDiagnostics(controller, ref pcmDiagnostics),
            "screenshot" => controller is IEmulatorCaptureController capShot && !string.IsNullOrWhiteSpace(filePath)
                ? capShot.SaveScreenshotToFile(filePath)
                : throw new ArgumentException("Emulator must implement IEmulatorCaptureController and 'filePath' is required."),
            "wav_start" => controller is IEmulatorCaptureController capStart && !string.IsNullOrWhiteSpace(filePath)
                ? capStart.StartWavRecording(filePath)
                : throw new ArgumentException("Emulator must implement IEmulatorCaptureController and 'filePath' is required."),
            "wav_stop" => controller is IEmulatorCaptureController capStop
                ? capStop.StopWavRecording() is not null
                : throw new ArgumentException("Emulator does not implement IEmulatorCaptureController."),
            "select_profile" => controller is IEmulatorProfileSelector profSel && !string.IsNullOrWhiteSpace(profileId)
                ? profSel.SelectProfile(profileId)
                : throw new ArgumentException("Emulator must implement IEmulatorProfileSelector and 'profileId' is required."),
            "quicksave" => controller is IEmulatorStateController stateQs
                ? stateQs.QuickSave()
                : throw new ArgumentException("Emulator does not implement IEmulatorStateController."),
            "quickload" => controller is IEmulatorStateController stateQl
                ? stateQl.QuickLoad()
                : throw new ArgumentException("Emulator does not implement IEmulatorStateController."),
            "save_state" => controller is IEmulatorStateController stateSave && !string.IsNullOrWhiteSpace(filePath)
                ? stateSave.SaveStateToFile(filePath)
                : throw new ArgumentException("Emulator must implement IEmulatorStateController and 'filePath' is required."),
            "load_state" => controller is IEmulatorStateController stateLoad && !string.IsNullOrWhiteSpace(filePath)
                ? stateLoad.LoadStateFromFile(filePath)
                : throw new ArgumentException("Emulator must implement IEmulatorStateController and 'filePath' is required."),
            "debug_open" => controller is IEmulatorDebuggerController dbgOpen && (dbgOpen.IsDebuggerOpen = true),
            "debug_close" => controller is IEmulatorDebuggerController dbgClose && !(dbgClose.IsDebuggerOpen = false),
            "debug_step" => ExecuteDebugStep(controller),
            "debug_bp_toggle" => controller is IEmulatorDebuggerController dbgBp && addressArg.HasValue
                ? dbgBp.ToggleBreakpoint(addressArg.Value) || true
                : throw new ArgumentException("Emulator must implement IEmulatorDebuggerController and 'address' is required."),
            "debug_bp_clear" => ExecuteDebugClearBreakpoints(controller),
            "debug_inspect" => controller is IEmulatorDebuggerController,
            "debug_read_memory" => (memory = ReadEmulatorMemory(controller, addressArg, GetOptionalInt(args, "length") ?? 64)) is not null,
            "set_display" => ApplyDisplayOptions(controller, args),
            "set_video_connection" => ApplyVideoConnection(controller, GetOptionalString(args, "videoConnection")),
            "set_speed" => ApplySpeed(controller, GetOptionalString(args, "speed")),
            "set_joystick" => ApplyJoystick(controller, args),
            "user_port_set" => Require<IEmulatorUserPortController>(controller).SetUserPortInput(
                GetOptionalInt(args, "userPortValue") is >= 0 and <= 255 and var portValue
                    ? (byte)portValue : throw new ArgumentException("Parameter 'userPortValue' must be a byte (0–255).")),
            "user_port_strobe" => Require<IEmulatorUserPortController>(controller).StrobeUserPort(),
            "nes_set_buttons" => ApplyNesButtons(controller, args),
            "nes_ppu_state" => (nesPpuState = Require<IEmulatorNesController>(controller).ReadPpuState()) is not null,
            "nes_ppu_palette" => (nesPpuData = Require<IEmulatorNesController>(controller).CapturePpuPalette()) is not null,
            "nes_ppu_oam" => (nesPpuData = Require<IEmulatorNesController>(controller).CapturePpuOam()) is not null,
            "nes_ppu_nametables" => (nesPpuData = Require<IEmulatorNesController>(controller).CapturePpuNametables()) is not null,
            "nes_ppu_patterns" => (nesPpuData = Require<IEmulatorNesController>(controller).CapturePpuPatterns()) is not null,
            "serial_attach" => RequireSerial(controller, args).AttachSerialDevice(GetOptionalString(args, "peripheralId")),
            "serial_send" => !string.IsNullOrEmpty(text)
                ? RequireSerial(controller, args).SendSerial(text)
                : throw new ArgumentException("Parameter 'text' is required for serial_send."),
            "serial_read" => RequireSerial(controller, args) is not null,
            "serial_clear" => ClearSerial(RequireSerial(controller, args)),
            "serial_configure" => ConfigureSerialLine(RequireSerial(controller, args), args),
            "serial_interface" => SelectSerialInterface(RequireSerial(controller, args), GetOptionalString(args, "interfaceId")),
            "set_cia_revision" => SelectCiaRevision(controller, GetOptionalString(args, "ciaRevision")),
            "set_expansion" => ApplyExpansion(controller, GetOptionalString(args, "expansionId"), GetOptionalBool(args, "attached")),
            "printer_raw" => (printerRaw = Require<IEmulatorPrinterController>(controller).RawPrintout()) is not null,
            "set_mouse" => Require<IEmulatorPointerInput>(controller).SetMouse(
                GetOptionalInt(args, "deltaX") ?? throw new ArgumentException("Parameter 'deltaX' is required for set_mouse."),
                GetOptionalInt(args, "deltaY") ?? throw new ArgumentException("Parameter 'deltaY' is required for set_mouse."),
                GetOptionalBool(args, "leftButton") ?? false),
            "set_light_pen" => Require<IEmulatorPointerInput>(controller).SetLightPen(
                GetOptionalInt(args, "lightPenX") ?? throw new ArgumentException("Parameter 'lightPenX' is required for set_light_pen."),
                GetOptionalInt(args, "lightPenY") ?? throw new ArgumentException("Parameter 'lightPenY' is required for set_light_pen."),
                GetOptionalBool(args, "lightPenPressed") ?? false),
            "get_pointer" => Require<IEmulatorPointerPosition>(controller).GetPointerPosition().Valid,
            "move_pointer" => MovePointer(controller, args),
            "onscreen_keyboard" => ApplyOnScreenKeyboard(controller, GetOptionalString(args, "keyId"), GetOptionalBool(args, "visible")),
            "printer_save" => !string.IsNullOrWhiteSpace(filePath)
                ? (printoutFiles = Require<IEmulatorPrinterController>(controller).SavePrintout(filePath)).Count > 0
                : throw new ArgumentException("Parameter 'filePath' is required for printer_save."),
            "printer_clear" => ClearPrintout(Require<IEmulatorPrinterController>(controller)),
            "printer_file_attach" => !string.IsNullOrWhiteSpace(filePath)
                ? SetPrinterFile(controller, filePath)
                : throw new ArgumentException("Parameter 'filePath' is required for printer_file_attach."),
            "printer_file_detach" => SetPrinterFile(controller, null),
            _ => throw new ArgumentException($"Unsupported emulator_control action '{action}'.")
        };

        bool includeDebugDetails = action.StartsWith("debug_", StringComparison.OrdinalIgnoreCase) && debugger is not null;
        IReadOnlyList<CpuRegisterSnapshot>? registers = includeDebugDetails ? debugger!.ReadRegisters() : null;
        uint disasmAddr = addressArg ??
            ((registers?.FirstOrDefault(static r => string.Equals(r.Name, "PC", StringComparison.OrdinalIgnoreCase)).Value ?? 0) & maxAddress);

        IEmulatorDisplayOptions? display = controller as IEmulatorDisplayOptions;
        IEmulatorJoystickController? joystick = controller as IEmulatorJoystickController;
        UserSettings settings = _serviceProvider.GetService<IUserSettingsService>()?.Current ?? new UserSettings();

        return new
        {
            success = ok,
            action,
            // A refused save or load has the machine's own reason (IEmulatorStateRefusal); a refused send_text has a fixed one.
            reason = ok ? null : action switch
            {
                "quicksave" or "quickload" or "save_state" or "load_state" => (controller as IEmulatorStateRefusal)?.LastStateRefusal,
                "send_text" => "Nothing was typed: the machine is off, or the text does not fit its keyboard queue (256 characters on c64, amstrad, msx and kaypro, including what is still waiting). Send it in shorter parts.",
                _ => null,
            },
            instanceId = InstanceIdOf(controller),
            status = controller.GetStatus(),
            disks = (controller as IEmulatorDiskDrives)?.DiskDrives
                .Select(d => new { driveIndex = d.DriveIndex, path = d.Path, writable = d.Writable, unsavedChanges = d.UnsavedChanges }),
            display = display is null
                ? null
                : new
                {
                    mode = display.DisplayMode,
                    showScanlines = display.ShowScanlines,
                    frameBlending = display.EnableFrameBlending,
                    phosphorMode = display.PhosphorMode.ToString(),
                    scalingMode = display.ScalingMode.ToString().ToLowerInvariant(),
                    crtStrength = display.CrtStrength,
                    colorBleed = display.ColorBleed,
                    saturation = display.Saturation,
                    phosphorDecay = display.PhosphorDecay,
                    crtCurvature = display.CrtCurvature,
                    crtGlow = display.CrtGlow,
                },
            speed = controller is IEmulatorSpeedController speedState ? (speedState.IsUnlimitedSpeed ? "unlimited" : "realtime") : null,
            joystickPorts = joystick?.JoystickPorts,
            gamepadAssignments = joystick is { JoystickPorts.Count: > 0 }
                ? joystick.JoystickPorts.Select(p =>
                {
                    GamepadPortAssignment a = GamepadBindingEvaluator.ResolveAssignment(
                        settings, p, fallbackPort: joystick.JoystickPorts[0], machineKey: controller.MachineId);
                    return new { port = p, slotIndex = a.SlotIndex, targetProfileId = a.TargetProfileId, deadzonePercent = a.DeadzonePercent };
                }).ToArray()
                : null,
            nesPpuState = nesPpuState ?? nesController?.ReadPpuState(),
            nesPpuData,
            printerRaw = printerRaw is null ? null : Convert.ToBase64String(printerRaw),
            serial = DescribeSerial(controller),
            userPort = (controller as IEmulatorUserPortController)?.UserPort,
            serialPorts = (controller as IEmulatorMultiSerialHost)?.SerialControllers
                .ToDictionary(pair => pair.Key, pair => DescribeSerialController(pair.Value)),
            ciaRevision = (controller as IEmulatorCiaRevision) is { } cia ? new { selected = cia.SelectedCiaRevisionId, available = cia.CiaRevisionIds } : null,
            // Read-only: the user ticks the consent box in the machine's panel; no MCP action sets it.
            hostFolder = controller is IEmulatorHostFolderStatus hostFolder
                ? new { status = hostFolder.HostFolderStatus, consent = hostFolder.HostFolderConsent, folders = hostFolder.HostFolders, lastError = hostFolder.HostFolderError, conflicts = hostFolder.HostFolderConflicts, mediaProblems = hostFolder.ConfiguredMediaProblems }
                : null,
            // Read-only: the NE2000 of the Generic PC 386. backend is what is connected (net-none: frames are dropped), requestedBackend what the configuration stores (net-hub, net-slirp). Those two connect only while consent is true (the user's box in the panel; no MCP action sets it); host counts what the SLIRP did.
            network = (controller as IEmulatorNetworkStatus)?.Network is { } net
                ? new { card = net.Card, backend = net.Backend, requestedBackend = net.RequestedBackend, connected = net.Connected, consent = net.Consent, allowLocalTargets = net.AllowLocalTargets, allowPrivateTargets = net.AllowPrivateTargets, host = net.Host, basePort = net.BasePort, irq = net.Irq, mac = net.MacAddress, txFrames = net.TxFrames, rxFrames = net.RxFrames, txBytes = net.TxBytes, rxBytes = net.RxBytes, droppedRxFrames = net.DroppedRxFrames }
                : null,
            // Read only for get_pointer; move_pointer carries the move out in the running machine, so poll get_pointer (moving, reached, timedOut).
            pointer = controller is IEmulatorPointerPosition pointer && pointer.GetPointerPosition() is { } guestPointer
                ? new { guest = guestPointer, host = HostPointerMap.Describe(controller, guestPointer) }
                : null,
            wiC64 = (controller as IEmulatorWiC64Status)?.WiC64Status,
            rrNet = (controller as IEmulatorRrNetStatus)?.RrNetStatus,
            fujiNet = (controller as IEmulatorFujiNetStatus)?.FujiNetStatus,
            spectranet = (controller as IEmulatorSpectranetStatus)?.SpectranetStatus,
            printer = controller is IEmulatorPrinterController printer ? new { status = printer.PrinterStatus, savedFiles = printoutFiles } : null,
            pcmWriteDiagnostics = pcmDiagnostics,
            telemetry = (controller as IEmulatorTelemetryController)?.Telemetry,
            ports = controller is IEmulatorPortsController portsController
                ? new { rearPanel = portsController.RearPanelPorts, expansionSlots = portsController.ExpansionSlots }
                : null,
            printerFile = (controller as IEmulatorPrinterFileOutput)?.PrinterOutputFile,
            onScreenKeyboard = (controller as IEmulatorOnScreenKeyboard)?.IsOnScreenKeyboardVisible,
            videoConnection = (controller as IEmulatorVideoConnection)?.VideoConnection,
            expansions = (controller as IEmulatorExpansionController)?.Expansions
                .Select(e => new { id = e.Id, name = e.Name, available = e.IsAvailable, attached = e.IsAttached, unavailableReason = e.UnavailableReason }),
            cartridgeInserted = (controller as IEmulatorCartridgeController)?.IsCartridgeInserted,
            memory,
            selectedProfileId = (controller as IEmulatorProfileSelector)?.SelectedProfileId,
            availableProfileIds = (controller as IEmulatorProfileSelector)?.AvailableProfileIds,
            isRecordingWav = (controller as IEmulatorCaptureController)?.IsRecordingWav ?? false,
            hasQuickSave = (controller as IEmulatorStateController)?.HasQuickSave ?? false,
            stateFileExtension = (controller as IEmulatorStateController)?.StateFileExtension,
            cpuArchitecture = debugger?.CpuArchitecture,
            isDebuggerOpen = debugger?.IsDebuggerOpen ?? false,
            breakpoints = includeDebugDetails ? debugger!.GetBreakpoints() : null,
            registers,
            disassembly = includeDebugDetails
                ? GetOptionalInt(args, "codeBitness") is { } bitness
                    ? debugger!.DisassembleAt(disasmAddr, countArg, bitness)
                    : debugger!.DisassembleAt(disasmAddr, countArg)
                : null
        };
    }

    private static IEmulatorSerialController RequireSerial(IEmulatorRuntimeController controller, JsonObject args)
    {
        string? port = GetOptionalString(args, "serialPort");
        if (port is not null)
        {
            if (controller is IEmulatorMultiSerialHost multi && multi.SerialControllers.TryGetValue(port, out var selected)
                && selected.IsSerialAvailable) return selected;
            throw new ArgumentException($"Unknown or unavailable serialPort '{port}'. See serialPorts.");
        }
        return (controller as IEmulatorSerialHost)?.SerialController is { IsSerialAvailable: true } serial
            ? serial
            : throw new ArgumentException($"'{controller.MachineId}' has no serial port with the current model.");
    }

    private static bool ClearSerial(IEmulatorSerialController serial)
    {
        serial.ClearSerialOutput();
        return true;
    }

    // Omitted arguments keep the current value. Only the panel's values are accepted, so the panel can show what was set.
    private static bool ConfigureSerialLine(IEmulatorSerialController serial, JsonObject args)
    {
        SerialConfiguration current = serial.Configuration;
        int baud = current.Baud;
        if (args["baud"] is { } baudNode)
        {
            if (baudNode is not JsonValue { } baudValue || baudValue.GetValueKind() != JsonValueKind.Number || !baudValue.TryGetValue(out int parsed))
            {
                throw new ArgumentException($"Parameter 'baud' must be an integer, one of: {string.Join(", ", SerialLineOptions.BaudRates)}.");
            }

            baud = SerialLineOptions.BaudRates.Contains(parsed)
                ? parsed
                : throw new ArgumentException($"Parameter 'baud' must be one of: {string.Join(", ", SerialLineOptions.BaudRates)}.");
        }

        string format = current.Format;
        if (args["format"] is { } formatNode)
        {
            if (formatNode is not JsonValue { } formatValue || formatValue.GetValueKind() != JsonValueKind.String || !formatValue.TryGetValue(out string? text))
            {
                throw new ArgumentException($"Parameter 'format' must be a string, one of: {string.Join(", ", SerialLineOptions.Formats)}.");
            }

            format = SerialLineOptions.Formats.FirstOrDefault(f => string.Equals(f, text, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Parameter 'format' must be one of: {string.Join(", ", SerialLineOptions.Formats)}.");
        }

        bool rtsCts = current.RtsCtsFlow;
        if (args["flow"] is { } flowNode)
        {
            string? flow = flowNode is JsonValue { } flowValue && flowValue.GetValueKind() == JsonValueKind.String && flowValue.TryGetValue(out string? flowText)
                ? flowText.ToLowerInvariant()
                : null;
            rtsCts = flow switch
            {
                "rtscts" => true,
                "none" => false,
                _ => throw new ArgumentException("Parameter 'flow' must be a string: 'none' or 'rtscts'."),
            };
        }

        return serial.ConfigureSerial(baud, format, rtsCts)
            ? true
            : throw new ArgumentException("The serial port is not available with the current model.");
    }

    private static bool SelectSerialInterface(IEmulatorSerialController serial, string? interfaceId)
    {
        if (serial.SerialInterfaces.Count == 0)
        {
            throw new ArgumentException("The current model has no serial interface choice; 'interfaceId' does not apply.");
        }

        if (string.IsNullOrWhiteSpace(interfaceId))
        {
            throw new ArgumentException($"Parameter 'interfaceId' is required for serial_interface, one of: {string.Join(", ", serial.SerialInterfaces.Select(i => i.Id))}.");
        }

        if (!serial.SerialInterfaces.Any(i => string.Equals(i.Id, interfaceId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"Parameter 'interfaceId' must be one of: {string.Join(", ", serial.SerialInterfaces.Select(i => i.Id))}.");
        }

        return serial.SelectSerialInterface(interfaceId)
            ? true
            : throw new InvalidOperationException(
                $"Serial interface '{interfaceId}' cannot be selected now: another device uses its port. Detach it with set_expansion (see 'expansions' in the response).");
    }

    private static object? DescribeSerial(IEmulatorRuntimeController controller)
    {
        if ((controller as IEmulatorSerialHost)?.SerialController is not { IsSerialAvailable: true } serial)
        {
            return null;
        }

        return DescribeSerialController(serial);
    }

    private static object DescribeSerialController(IEmulatorSerialController serial)
    {
        SerialConfiguration configuration = serial.Configuration;
        SerialLineSnapshot lines = serial.SerialLines;
        return new
        {
            devices = serial.SerialDevices,
            interfaces = serial.SerialInterfaces,
            @interface = serial.SerialInterface,
            attached = serial.AttachedSerialDevice,
            status = serial.SerialStatus,
            output = serial.ReadSerialOutput(),
            settings = new { baud = configuration.Baud, format = configuration.Format, flow = configuration.RtsCtsFlow ? "rtscts" : "none" },
            lines = new { dtr = lines.Dtr, rts = lines.Rts, cts = lines.Cts, dsr = lines.Dsr, dcd = lines.Dcd, ri = lines.Ri },
            errors = new { framing = serial.FramingErrors, parity = serial.ParityErrors },
            lineSettingsApply = serial.UsesLineSettings,
            // Read-only: the user switches network connections on in the serial panel; no MCP action sets it.
            networkConsent = serial.NetworkConsent,
        };
    }

    private static T Require<T>(IEmulatorRuntimeController controller)
        where T : class =>
        controller as T
            ?? throw new ArgumentException($"Emulator '{controller.MachineId}' does not implement {typeof(T).Name}.");

    private static uint? GetDebugAddress(JsonNode? node, uint maxAddress)
    {
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value &&
            (value.TryGetValue<uint>(out uint address) ||
                (value.TryGetValue<string>(out string? hex) && hex.Length is >= 2 and <= 9 && hex[0] == '$' &&
                    uint.TryParse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out address))) &&
            address <= maxAddress)
        {
            return address;
        }

        throw new ArgumentException($"Parameter 'address' must be between 0 and ${maxAddress:X} (decimal integer or hex string prefixed with '$').");
    }

    private static bool MovePointer(IEmulatorRuntimeController controller, JsonObject args)
    {
        IEmulatorPointerPosition pointer = Require<IEmulatorPointerPosition>(controller);
        EmulatorPointerPosition now = pointer.GetPointerPosition();
        bool left = GetOptionalBool(args, "leftButton") ?? false;
        if (GetOptionalInt(args, "pointerX") is { } px && GetOptionalInt(args, "pointerY") is { } py) return pointer.MovePointerTo(px, py, left);
        if (args["hostX"] is not null && args["hostY"] is not null)
        {
            double hx = args["hostX"]!.GetValue<double>(), hy = args["hostY"]!.GetValue<double>();
            if (!HostPointerMap.TryHostToGuest(controller, hx, hy, now.ScreenWidth, now.ScreenHeight, out int x, out int y))
                throw new ArgumentException("hostX/hostY is outside the machine's picture on the desktop, or its page is not shown.");
            return pointer.MovePointerTo(x, y, left);
        }
        throw new ArgumentException("move_pointer needs pointerX and pointerY (guest pixels), or hostX and hostY (Windows desktop pixels).");
    }

    private static object ReadEmulatorMemory(IEmulatorRuntimeController controller, uint? address, int length)
    {
        IEmulatorDebuggerController debugger = Require<IEmulatorDebuggerController>(controller);
        if (address is not { } start)
        {
            throw new ArgumentException("Parameter 'address' is required for debug_read_memory.");
        }

        if (length is < 1 or > MaxMemoryReadLength)
        {
            throw new ArgumentException($"Parameter 'length' must be between 1 and {MaxMemoryReadLength}.");
        }

        ulong available = (ulong)debugger.MaximumDebugAddress - start + 1;
        byte[] bytes = debugger.ReadMemory(start, (int)Math.Min((ulong)length, available));
        return new { address = start, length = bytes.Length, hex = Convert.ToHexString(bytes) };
    }

    private static bool ApplyDisplayOptions(IEmulatorRuntimeController controller, JsonObject args)
    {
        IEmulatorDisplayOptions display = Require<IEmulatorDisplayOptions>(controller);
        bool? scanlines = GetOptionalBool(args, "showScanlines");
        bool? blending = GetOptionalBool(args, "frameBlending");
        MonitorPhosphorMode? phosphor = GetOptionalString(args, "phosphorMode")?.ToLowerInvariant() switch
        {
            null => null,
            "color" => MonitorPhosphorMode.Color,
            "green" => MonitorPhosphorMode.Green,
            "amber" => MonitorPhosphorMode.Amber,
            "monochrome" => MonitorPhosphorMode.Monochrome,
            string other => throw new ArgumentException($"Unsupported phosphorMode '{other}'.")
        };
        MonitorScalingMode? scalingMode = GetOptionalString(args, "scalingMode")?.ToLowerInvariant() switch
        {
            null => null,
            "integer" => MonitorScalingMode.Integer,
            "fit" => MonitorScalingMode.Fit,
            string other => throw new ArgumentException($"Unsupported scalingMode '{other}'.")
        };

        int? crtStrength = GetOptionalInt(args, "crtStrength");
        int? colorBleed = GetOptionalInt(args, "colorBleed");
        int? saturation = GetOptionalInt(args, "saturation");
        int? phosphorDecay = GetOptionalInt(args, "phosphorDecay");
        int? crtCurvature = GetOptionalInt(args, "crtCurvature");
        int? crtGlow = GetOptionalInt(args, "crtGlow");

        if (scanlines is null && blending is null && phosphor is null && crtStrength is null && colorBleed is null && saturation is null && scalingMode is null && phosphorDecay is null && crtCurvature is null && crtGlow is null)
        {
            throw new ArgumentException("set_display needs 'showScanlines', 'frameBlending', 'phosphorMode', 'crtStrength', 'colorBleed', 'saturation', 'scalingMode', 'phosphorDecay', 'crtCurvature' or 'crtGlow'.");
        }

        ValidateRange(crtStrength, "crtStrength", CrtColorFilter.MaxStrength);
        ValidateRange(colorBleed, "colorBleed", CrtColorFilter.MaxBleed);
        ValidateRange(saturation, "saturation", CrtColorFilter.MaxSaturation);
        ValidateRange(phosphorDecay, "phosphorDecay", 100);
        ValidateRange(crtCurvature, "crtCurvature", 100);
        ValidateRange(crtGlow, "crtGlow", 100);

        display.ShowScanlines = scanlines ?? display.ShowScanlines;
        display.EnableFrameBlending = blending ?? display.EnableFrameBlending;
        display.PhosphorMode = phosphor ?? display.PhosphorMode;
        display.ScalingMode = scalingMode ?? display.ScalingMode;
        display.CrtStrength = crtStrength ?? display.CrtStrength;
        display.ColorBleed = colorBleed ?? display.ColorBleed;
        display.Saturation = saturation ?? display.Saturation;
        display.PhosphorDecay = phosphorDecay ?? display.PhosphorDecay;
        display.CrtCurvature = crtCurvature ?? display.CrtCurvature;
        display.CrtGlow = crtGlow ?? display.CrtGlow;
        return true;

        static void ValidateRange(int? value, string name, int max)
        {
            if (value is { } v && (v < 0 || v > max))
            {
                throw new ArgumentException($"Parameter '{name}' must be between 0 and {max}.");
            }
        }
    }

    private static bool ApplyVideoConnection(IEmulatorRuntimeController controller, string? option)
    {
        IEmulatorVideoConnection video = Require<IEmulatorVideoConnection>(controller);
        if (option is null || !video.SetVideoConnection(option))
        {
            throw new ArgumentException($"Parameter 'videoConnection' must be one of: {string.Join(", ", video.VideoConnectionOptions)}.");
        }

        return true;
    }

    // Null detaches. The machine's own exception (a file that cannot be opened) becomes the tool error.
    // Visibility is set when given; a key press holds the key for the real hold time. Both are refused for an unknown id.
    private static bool ApplyOnScreenKeyboard(IEmulatorRuntimeController controller, string? keyId, bool? visible)
    {
        IEmulatorOnScreenKeyboard keyboard = Require<IEmulatorOnScreenKeyboard>(controller);
        if (visible is { } shown)
        {
            keyboard.IsOnScreenKeyboardVisible = shown;
        }

        return string.IsNullOrEmpty(keyId) || keyboard.PressOnScreenKey(keyId);
    }

    private static bool SetPrinterFile(IEmulatorRuntimeController controller, string? filePath)
    {
        Require<IEmulatorPrinterFileOutput>(controller).SetPrinterOutputFile(filePath);
        return true;
    }

    private static bool ApplySpeed(IEmulatorRuntimeController controller, string? speed)
    {
        IEmulatorSpeedController speedController = Require<IEmulatorSpeedController>(controller);
        speedController.IsUnlimitedSpeed = speed?.ToLowerInvariant() switch
        {
            "realtime" => false,
            "unlimited" => true,
            _ => throw new ArgumentException("Parameter 'speed' must be 'realtime' or 'unlimited'.")
        };
        return true;
    }

    private bool ApplyJoystick(IEmulatorRuntimeController controller, JsonObject args)
    {
        if (!_appOptions.Value.McpServer.AllowInputSimulation)
        {
            throw new InvalidOperationException("Input simulation is disabled in App:McpServer:AllowInputSimulation.");
        }

        IEmulatorJoystickController joystick = Require<IEmulatorJoystickController>(controller);
        if (joystick.JoystickUnavailableReason is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        int port = GetOptionalInt(args, "port") ?? 1;
        if (!joystick.JoystickPorts.Contains(port))
        {
            throw new ArgumentException($"Joystick port {port} does not exist. Available: {string.Join(", ", joystick.JoystickPorts)}.");
        }

        if (args["buttons"] is not JsonArray buttons)
        {
            throw new ArgumentException("Parameter 'buttons' (array, [] to release) is required for set_joystick.");
        }

        HashSet<string> held = [.. buttons.Select(b => b?.GetValue<string>().ToLowerInvariant() ?? string.Empty)];
        string? unknown = held.FirstOrDefault(b => b is not ("up" or "down" or "left" or "right" or "fire"));
        return unknown is null
            ? joystick.SetJoystick(port, held.Contains("up"), held.Contains("down"), held.Contains("left"), held.Contains("right"), held.Contains("fire"))
            : throw new ArgumentException($"Unknown joystick button '{unknown}'.");
    }

    private bool ApplyNesButtons(IEmulatorRuntimeController controller, JsonObject args)
    {
        if (!_appOptions.Value.McpServer.AllowInputSimulation)
        {
            throw new InvalidOperationException("Input simulation is disabled in App:McpServer:AllowInputSimulation.");
        }

        if (args["nesButtons"] is not JsonArray buttons)
        {
            throw new ArgumentException("Parameter 'nesButtons' (array, [] to release) is required for nes_set_buttons.");
        }

        string[] names = [.. buttons.Select(button => button?.GetValue<string>()
            ?? throw new ArgumentException("Each NES button must be a string."))];
        string? unknown = names.FirstOrDefault(name => !new[] { "A", "B", "Select", "Start", "Up", "Down", "Left", "Right" }
            .Contains(name, StringComparer.OrdinalIgnoreCase));
        if (unknown is not null)
        {
            throw new ArgumentException($"Unknown NES button '{unknown}'.");
        }

        int port = GetOptionalInt(args, "port") ?? 1;
        return Require<IEmulatorNesController>(controller).SetButtons(port, names);
    }

    private static bool ClearPrintout(IEmulatorPrinterController printer)
    {
        printer.ClearPrintout();
        return true;
    }

    private static bool SelectCiaRevision(IEmulatorRuntimeController controller, string? revision)
    {
        IEmulatorCiaRevision cia = Require<IEmulatorCiaRevision>(controller);
        if (!cia.CiaRevisionIds.Any(id => string.Equals(id, revision, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"Parameter 'ciaRevision' must be one of: {string.Join(", ", cia.CiaRevisionIds)}.");
        }

        return cia.SelectCiaRevision(revision!);
    }

    private static bool ApplyExpansion(IEmulatorRuntimeController controller, string? id, bool? attached)
    {
        IEmulatorExpansionController expansions = Require<IEmulatorExpansionController>(controller);
        IReadOnlyList<EmulatorExpansion> known = expansions.Expansions;
        EmulatorExpansion device = known.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(
                $"Parameter 'expansionId' must be one of: {string.Join(", ", known.Select(e => e.Id))}.");
        bool value = attached ?? throw new ArgumentException("Parameter 'attached' is required for set_expansion.");
        if (!device.IsAvailable)
        {
            throw new InvalidOperationException($"{device.Name} is not available: {device.UnavailableReason}");
        }

        return expansions.SetExpansionAttached(device.Id, value);
    }

    private static bool ApplyMicrodrive(IEmulatorRuntimeController controller, Func<IEmulatorMicrodriveController, bool> operation)
    {
        IEmulatorMicrodriveController drives = Require<IEmulatorMicrodriveController>(controller);
        return operation(drives) ? true : throw new InvalidOperationException(drives.MicrodriveError ?? "The Microdrive operation failed.");
    }

    private static bool ExecuteDebugStep(IEmulatorRuntimeController controller)
    {
        if (controller is not IEmulatorDebuggerController debugger)
        {
            throw new ArgumentException("Emulator does not implement IEmulatorDebuggerController.");
        }

        debugger.StepInstruction();
        return true;
    }

    private static bool ExecuteDebugClearBreakpoints(IEmulatorRuntimeController controller)
    {
        if (controller is not IEmulatorDebuggerController debugger)
        {
            throw new ArgumentException("Emulator does not implement IEmulatorDebuggerController.");
        }

        debugger.ClearBreakpoints();
        return true;
    }

    // Looking at a machine must not change the start page.
    private static bool IsReadOnlyAction(string action) =>
        action.ToLowerInvariant() is "status" or "screenshot" or "serial_read" or "printer_raw" or "debug_inspect" or "debug_read_memory"
            or "nes_ppu_state" or "nes_ppu_palette" or "nes_ppu_oam" or "nes_ppu_nametables" or "nes_ppu_patterns" or "pcm_diagnostics_snapshot";

    private static bool EnablePcmDiagnostics(IEmulatorRuntimeController controller, ref EmulatorPcmWriteSnapshot? snapshot)
    {
        var diagnostics = Require<IEmulatorPcmWriteDiagnostics>(controller);
        diagnostics.SetPcmWriteDiagnostics(enabled: true, reset: true);
        snapshot = diagnostics.GetPcmWriteSnapshot();
        return true;
    }

    private static bool DisablePcmDiagnostics(IEmulatorRuntimeController controller, ref EmulatorPcmWriteSnapshot? snapshot)
    {
        var diagnostics = Require<IEmulatorPcmWriteDiagnostics>(controller);
        diagnostics.SetPcmWriteDiagnostics(enabled: false, reset: false);
        snapshot = diagnostics.GetPcmWriteSnapshot();
        return true;
    }

    private IEmulatorRuntimeController ResolveEmulatorController(JsonObject args, bool mayAdd)
    {
        string? machineId = GetOptionalString(args, "machineId");
        if (_serviceProvider.GetService<MachineInstances>() is { Available.Count: > 0 } machines)
        {
            return ResolveMachine(machines, machineId, mayAdd);
        }

        List<IEmulatorRuntimeController> controllers = [.. _serviceProvider.GetServices<IEmulatorRuntimeController>()];
        if (controllers.Count == 0)
        {
            throw new InvalidOperationException("No emulator modules implementing IEmulatorRuntimeController are loaded.");
        }

        if (!string.IsNullOrWhiteSpace(machineId))
        {
            return controllers.FirstOrDefault(c => string.Equals(c.MachineId, machineId, StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"Emulator '{machineId}' not found. Available: {string.Join(", ", controllers.Select(c => c.MachineId))}");
        }

        if (_navigationService.CurrentViewModel is IEmulatorRuntimeController active)
        {
            return active;
        }

        return controllers[0];
    }

    // The id MCP clients use: the module id, except that the C64 module is "emulator" and its machine "c64".
    private static string BaseMachineId(string moduleId) => moduleId == "emulator" ? "c64" : moduleId;

    private static string InstanceId(MachineInstance machine) => machine.WithNumber(BaseMachineId(machine.ModuleId));

    /// <summary>
    /// Only the start page's machines are controlled. An action on a machine type that is not there adds it; a read-only
    /// one is refused instead.
    /// </summary>
    private IEmulatorRuntimeController ResolveMachine(MachineInstances machines, string? machineId, bool mayAdd)
    {
        MachineInstance? target;
        if (!string.IsNullOrWhiteSpace(machineId))
        {
            target = machines.Items.FirstOrDefault(item => string.Equals(InstanceId(item), machineId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                ModuleNavigationDescriptor type = machines.Available.FirstOrDefault(
                    item => string.Equals(BaseMachineId(item.Id), machineId, StringComparison.OrdinalIgnoreCase))
                    ?? throw new KeyNotFoundException(
                        $"Emulator '{machineId}' not found. Machines: {string.Join(", ", machines.Items.Select(InstanceId))}. "
                        + $"Types that can be added: {string.Join(", ", machines.Available.Select(item => BaseMachineId(item.Id)))}.");
                target = mayAdd
                    ? machines.FirstOrAdd(type.ViewModelType)
                    : machines.Items.Where(item => item.ModuleId == type.Id).MinBy(item => item.Number)
                        ?? throw new KeyNotFoundException($"'{machineId}' is not on the start page. Add it with machines_control.");
            }
        }
        else if (_navigationService.CurrentViewModel is IEmulatorRuntimeController active)
        {
            return active;
        }
        else
        {
            target = machines.Items.Count > 0 ? machines.Items[0]
                : mayAdd ? machines.Add(machines.Available[0].Id)
                : throw new KeyNotFoundException("The start page has no machines. Add one with machines_control.");
        }

        return (IEmulatorRuntimeController)machines.Open(target);
    }

    private string? InstanceIdOf(IEmulatorRuntimeController controller) =>
        _serviceProvider.GetService<MachineInstances>()?.Items.FirstOrDefault(item => ReferenceEquals(item.ViewModel, controller)) is { } machine
            ? InstanceId(machine)
            : null;

    private object HandleMusicControl(JsonObject args)
    {
        IMusicPlaybackController music = _serviceProvider.GetService<IMusicPlaybackController>()
            ?? throw new InvalidOperationException("The music player is not available. Enable the Music module.");
        string action = (GetOptionalString(args, "action") ?? "state").ToLowerInvariant();
        bool loaded = false;
        switch (action)
        {
            case "state":
                break;
            case "load":
                string path = GetOptionalString(args, "path") ?? throw new ArgumentException("Parameter 'path' is required for load.");
                loaded = music.LoadFile(path);
                break;
            case "loop":
                music.SetLooping(GetOptionalBool(args, "enabled") ?? throw new ArgumentException("Parameter 'enabled' is required for loop."));
                break;
            case "play":
                music.Transport(MusicTransportAction.Play);
                break;
            case "pause":
                music.Transport(MusicTransportAction.Pause);
                break;
            case "stop":
                music.Transport(MusicTransportAction.Stop);
                break;
            case "restart":
                music.Transport(MusicTransportAction.Restart);
                break;
            case "next_subtune":
                music.Transport(MusicTransportAction.NextSubtune);
                break;
            case "previous_subtune":
                music.Transport(MusicTransportAction.PreviousSubtune);
                break;
            default:
                throw new ArgumentException($"Unsupported music_control action '{action}'.");
        }

        return new
        {
            success = action != "load" || loaded,
            action,
            loaded,
            state = music.GetState(),
        };
    }

    private object HandleAdLibTester(JsonObject args)
    {
        IAdLibTesterController tester = _serviceProvider.GetService<IAdLibTesterController>()
            ?? throw new InvalidOperationException("The AdLib tester is not available. Enable the Music module.");
        string action = (GetOptionalString(args, "action") ?? "state").ToLowerInvariant();
        switch (action)
        {
            case "state":
                break;
            case "preset":
                string presetName = GetOptionalString(args, "name") ?? throw new ArgumentException("Parameter 'name' is required for preset.");
                if (!tester.SelectPreset(presetName)) throw new ArgumentException($"Unknown AdLib preset '{presetName}'. The names are in state.presets.");
                break;
            case "operator":
                tester.SetOperatorParameter(
                    ParseAdLibEnum<AdLibOperatorRole>(args, "role"),
                    ParseAdLibEnum<AdLibOperatorParameter>(args, "parameter"),
                    GetOptionalInt(args, "value") ?? throw new ArgumentException("Parameter 'value' is required for operator."));
                break;
            case "feedback":
                tester.SetFeedback(GetOptionalInt(args, "value") ?? throw new ArgumentException("Parameter 'value' is required for feedback."));
                break;
            case "additive":
                tester.SetAdditive(GetOptionalBool(args, "enabled") ?? throw new ArgumentException("Parameter 'enabled' is required for additive."));
                break;
            case "octave":
                tester.SetOctave(GetOptionalInt(args, "value") ?? throw new ArgumentException("Parameter 'value' is required for octave."));
                break;
            case "volume":
                tester.SetVolume(GetOptionalDouble(args, "value") ?? throw new ArgumentException("Parameter 'value' is required for volume."));
                break;
            case "note_on":
                tester.NoteOn(GetOptionalInt(args, "note") ?? throw new ArgumentException("Parameter 'note' is required for note_on."));
                break;
            case "note_off":
                tester.NoteOff(GetOptionalInt(args, "note") ?? throw new ArgumentException("Parameter 'note' is required for note_off."));
                break;
            case "all_notes_off":
                tester.AllNotesOff();
                break;
            default:
                throw new ArgumentException($"Unsupported adlib_tester action '{action}'.");
        }

        return new
        {
            success = true,
            action,
            state = tester.GetState(),
        };
    }

    private static T ParseAdLibEnum<T>(JsonObject args, string key) where T : struct, Enum
    {
        string text = GetOptionalString(args, key) ?? throw new ArgumentException($"Parameter '{key}' is required.");
        if (Enum.TryParse(text, ignoreCase: true, out T value) && Enum.IsDefined(value)) return value;
        throw new ArgumentException($"Parameter '{key}' must be one of: {string.Join(", ", Enum.GetNames<T>())}.");
    }

    private static JsonArray EnumValues<T>() where T : struct, Enum =>
        new(Enum.GetNames<T>().Select(static name => (JsonNode?)JsonValue.Create(name)).ToArray());

    private object HandleMediaBrowser(JsonObject args)
    {
        IMediaBrowserController media = _serviceProvider.GetService<IMediaBrowserController>()
            ?? throw new InvalidOperationException("The media browser is not available. Enable the Media module.");
        string action = (GetOptionalString(args, "action") ?? "state").ToLowerInvariant();
        bool ok = true;
        object? entryPreview = null;
        switch (action)
        {
            case "state":
                break;
            case "open":
                ok = media.OpenFile(
                    GetOptionalString(args, "path") ?? throw new ArgumentException("Parameter 'path' is required for open."),
                    GetOptionalInt(args, "partition") ?? 0);
                break;
            case "create_image":
                ok = media.CreateImage(
                    GetOptionalString(args, "path") ?? throw new ArgumentException("Parameter 'path' is required for create_image."),
                    GetOptionalString(args, "volumeName"),
                    GetOptionalInt(args, "blocks") ?? 0);
                break;
            case "partition":
                ok = media.SelectPartition(GetOptionalInt(args, "partition") ?? throw new ArgumentException("Parameter 'partition' is required for partition."));
                break;
            case "select":
                ok = media.SelectEntry(GetOptionalInt(args, "index") ?? throw new ArgumentException("Parameter 'index' is required for select."));
                break;
            case "read_entry":
                if (GetOptionalInt(args, "index") is { } entryIdx) ok = media.SelectEntry(entryIdx);
                if (ok && media.ReadSelectedPreview() is { } preview)
                    entryPreview = new { preview.Title, preview.TextKind, preview.Text, Size = preview.Raw.Length };
                else ok = false;
                break;
            case "write_file":
            {
                string fileName = GetOptionalString(args, "name") ?? throw new ArgumentException("Parameter 'name' is required for write_file.");
                byte[] payload = GetOptionalString(args, "base64") is { } b64
                    ? Convert.FromBase64String(b64)
                    : Encoding.ASCII.GetBytes((GetOptionalString(args, "text") ?? string.Empty).Replace("\r\n", "\r").Replace('\n', '\r'));
                ok = media.WriteFile(fileName, payload, GetOptionalString(args, "fileType"));
                break;
            }
            case "delete_file":
                ok = media.DeleteFile(GetOptionalString(args, "name") ?? throw new ArgumentException("Parameter 'name' is required for delete_file."));
                break;
            case "segment":
                ok = media.SelectSegment(GetOptionalInt(args, "index") ?? throw new ArgumentException("Parameter 'index' is required for segment."));
                break;
            case "sector":
                ok = media.SelectSector(
                    GetOptionalInt(args, "side") ?? throw new ArgumentException("Parameter 'side' is required for sector."),
                    GetOptionalInt(args, "track") ?? throw new ArgumentException("Parameter 'track' is required for sector."),
                    GetOptionalInt(args, "sector") ?? throw new ArgumentException("Parameter 'sector' is required for sector."));
                break;
            case "extract":
                ok = media.ExtractSelected(GetOptionalString(args, "path") ?? throw new ArgumentException("Parameter 'path' is required for extract."));
                break;
            case "mount_program":
                ok = media.MountProgram(run: false);
                break;
            case "run_program":
                ok = media.MountProgram(run: true);
                break;
            default:
                throw new ArgumentException($"Unsupported media_browser action '{action}'.");
        }

        return new
        {
            success = ok,
            action,
            preview = entryPreview,
            state = media.GetState(Math.Clamp(GetOptionalInt(args, "limit") ?? 200, 1, 5000)),
        };
    }

    private object HandleMachinesControl(JsonObject args)
    {
        MachineInstances machines = _serviceProvider.GetService<MachineInstances>()
            ?? throw new InvalidOperationException("The machine list is not available.");
        string action = (GetOptionalString(args, "action") ?? "list").ToLowerInvariant();
        string? changed = null;
        switch (action)
        {
            case "list":
                break;
            case "add":
                string type = GetOptionalString(args, "type") ?? throw new ArgumentException("Parameter 'type' is required for add.");
                ModuleNavigationDescriptor added = machines.Available.FirstOrDefault(
                    item => string.Equals(BaseMachineId(item.Id), type, StringComparison.OrdinalIgnoreCase))
                    ?? throw new KeyNotFoundException(
                        $"Unknown machine type '{type}'. Types: {string.Join(", ", machines.Available.Select(item => BaseMachineId(item.Id)))}.");
                changed = InstanceId(machines.Add(added.Id));
                break;
            case "open":
                MachineInstance opened = RequireInstance(machines, args);
                changed = InstanceId(opened);
                _ = _navigationService.NavigateToAsync(opened.Machine.ViewModelType, opened);
                break;
            case "remove":
                RemoveMachine(machines, RequireInstance(machines, args), GetOptionalBool(args, "force") == true);
                changed = GetOptionalString(args, "instanceId");
                break;
            default:
                throw new ArgumentException($"Unsupported machines_control action '{action}'.");
        }

        return new
        {
            success = true,
            action,
            instanceId = changed,
            machines = machines.Items.Select(DescribeMachine).ToArray(),
            types = machines.Available.Select(item => BaseMachineId(item.Id)).ToArray()
        };
    }

    private static MachineInstance RequireInstance(MachineInstances machines, JsonObject args)
    {
        string id = GetOptionalString(args, "instanceId") ?? throw new ArgumentException("Parameter 'instanceId' is required.");
        return machines.Items.FirstOrDefault(item => string.Equals(InstanceId(item), id, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"No machine '{id}'. Machines: {string.Join(", ", machines.Items.Select(InstanceId))}.");
    }

    // 'force' stands for the confirmation dialog the start page shows.
    private void RemoveMachine(MachineInstances machines, MachineInstance machine, bool force)
    {
        if (!force && machine.ViewModel is MachineViewModelBase { Activity: not MachineActivity.Off })
        {
            throw new InvalidOperationException(
                $"'{InstanceId(machine)}' is running or paused; removing it loses its memory and unsaved media. Pass force: true.");
        }

        // Its page must not stay on screen after the machine is disposed.
        if (machine.ViewModel is not null && ReferenceEquals(_navigationService.CurrentViewModel, machine.ViewModel))
        {
            Type home = _moduleCatalog.GetModule("home")?.GetNavigationItems() is [var page, ..]
                ? page.ViewModelType
                : throw new InvalidOperationException("Open another page before removing the machine on screen.");
            _ = NavigateToHomeAfterMachineRemovalAsync(home);
        }

        _ = machines.Remove(machine);
    }

    private async Task NavigateToHomeAfterMachineRemovalAsync(Type home)
    {
        try
        {
            await _navigationService.NavigateToAsync(home).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogHomeNavigationAfterRemovalFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to navigate home after machine removal.")]
    private partial void LogHomeNavigationAfterRemovalFailed(Exception exception);

    private static object DescribeMachine(MachineInstance machine) => new
    {
        instanceId = InstanceId(machine),
        moduleId = machine.ModuleId,
        profileId = machine.ProfileId,
        created = machine.ViewModel is not null,
        activity = ((machine.ViewModel as MachineViewModelBase)?.Activity ?? MachineActivity.Off).ToString()
    };

    private static object HandleFileDialog(JsonObject args)
    {
        string action = (GetOptionalString(args, "action") ?? "status").ToLowerInvariant();
        switch (action)
        {
            case "answer":
                FileDialogs.AnswerNext(
                    GetOptionalString(args, "filePath") ?? throw new ArgumentException("Parameter 'filePath' is required for answer."),
                    GetOptionalBool(args, "overwrite") == true);
                break;
            case "cancel_next":
                FileDialogs.AnswerNext(null);
                break;
            case "clear":
                FileDialogs.Clear();
                break;
            case "status":
                break;
            default:
                throw new ArgumentException($"Unsupported file_dialog action '{action}'.");
        }

        return new
        {
            success = true,
            action,
            pending = FileDialogs.HasPendingAnswer,
            expiresAfterSeconds = (int)FileDialogs.AnswerLifetime.TotalSeconds,
            lastOutcome = FileDialogs.LastOutcome
        };
    }

    private static JsonObject HandleResourcesList() => new()
    {
        ["resources"] = new JsonArray
        {
            new JsonObject
            {
                ["uri"] = "wpfapp4://state",
                ["name"] = "Application State",
                ["mimeType"] = "application/json"
            },
            new JsonObject
            {
                ["uri"] = "wpfapp4://logs/recent",
                ["name"] = "Recent Application Logs",
                ["mimeType"] = "application/json"
            }
        }
    };

    private async Task<JsonObject> HandleResourcesReadAsync(JsonObject? @params, CancellationToken cancellationToken)
    {
        string? uri = @params?["uri"]?.GetValue<string>();
        string json = uri switch
        {
            "wpfapp4://state" => JsonSerializer.Serialize(BuildAppStatePayload(), SerializerOptions),
            "wpfapp4://logs/recent" => JsonSerializer.Serialize(await HandleLogsReadAsync(new JsonObject { ["limit"] = 50 }, cancellationToken).ConfigureAwait(false), SerializerOptions),
            _ => throw new KeyNotFoundException($"Resource '{uri}' not found.")
        };

        return new JsonObject
        {
            ["contents"] = new JsonArray
            {
                new JsonObject
                {
                    ["uri"] = uri,
                    ["mimeType"] = "application/json",
                    ["text"] = json
                }
            }
        };
    }

    private object BuildAppStatePayload() => new
    {
        version = _versionProvider.InformationalVersion,
        culture = _localizationService.CurrentCulture.Name,
        theme = _themeService.CurrentTheme.ToString(),
        currentViewModel = _navigationService.CurrentViewModel?.GetType().FullName,
        isFullScreen = _serviceProvider.GetRequiredService<IWindowFullscreenService>().IsFullScreen,
        logDirectory = _logReaderService.LogDirectory,
        mcpEndpoint = EndpointUri?.ToString(),
        machines = _serviceProvider.GetService<MachineInstances>()?.Items.ToArray().Select(DescribeMachine).ToArray(),
        modules = _moduleCatalog.LoadedModules.Select(m => new { m.Id, m.Name, m.Order }).ToArray(),
        commands = _commandRegistry.Commands.Select(c => new { c.Id, c.Title, c.Category, shortcut = c.ShortcutGesture }).ToArray()
    };

    private async Task<WpfUiAutomationBridge.WindowControlResult> HandleWindowControlAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string action = GetOptionalString(args, "action") ?? throw new ArgumentException("Missing 'action'.");
        if (string.Equals(action, "fullscreen", StringComparison.OrdinalIgnoreCase)
            || string.Equals(action, "exit_fullscreen", StringComparison.OrdinalIgnoreCase))
        {
            bool fullScreen = string.Equals(action, "fullscreen", StringComparison.OrdinalIgnoreCase);
            IWindowFullscreenService fullscreen = _serviceProvider.GetRequiredService<IWindowFullscreenService>();
            await RunOnUiAsync(() =>
            {
                fullscreen.SetFullScreen(fullScreen);
                return true;
            }, cancellationToken).ConfigureAwait(false);

            return new WpfUiAutomationBridge.WindowControlResult(
                true,
                fullScreen ? "Window entered fullscreen." : "Window exited fullscreen.");
        }

        return await WpfUiAutomationBridge.ControlWindowAsync(
            GetOptionalInt(args, "windowIndex"),
            GetOptionalString(args, "titleContains"),
            action,
            GetOptionalDouble(args, "left"),
            GetOptionalDouble(args, "top"),
            GetOptionalDouble(args, "width"),
            GetOptionalDouble(args, "height"),
            GetOptionalString(args, "outputPath"),
            cancellationToken).ConfigureAwait(false);
    }

    private static Task<IReadOnlyList<WpfUiAutomationBridge.UiElementSnapshot>> HandleInspectTreeAsync(JsonObject args, CancellationToken cancellationToken)
    {
        return WpfUiAutomationBridge.InspectVisualTreeAsync(
            GetOptionalInt(args, "windowIndex"),
            GetOptionalString(args, "titleContains"),
            GetOptionalInt(args, "maxDepth") ?? 14,
            GetOptionalString(args, "typeFilter"),
            GetOptionalString(args, "nameFilter"),
            GetOptionalString(args, "textFilter"),
            GetOptionalBool(args, "onlyInteractive") ?? false,
            cancellationToken);
    }

    private Task<WpfUiAutomationBridge.UiInteractResult> HandleUiInteractAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string action = GetOptionalString(args, "action") ?? throw new ArgumentException("Missing 'action'.");
        if (!string.Equals(action, "get_properties", StringComparison.OrdinalIgnoreCase) && !_appOptions.Value.McpServer.AllowInputSimulation)
        {
            throw new InvalidOperationException("Input simulation is disabled in App:McpServer:AllowInputSimulation.");
        }

        return WpfUiAutomationBridge.InteractWithElementAsync(
            GetOptionalInt(args, "windowIndex"),
            GetOptionalString(args, "titleContains"),
            GetOptionalString(args, "elementPath"),
            GetOptionalString(args, "name"),
            GetOptionalString(args, "automationId"),
            GetOptionalString(args, "text"),
            action,
            GetOptionalString(args, "value"),
            GetOptionalInt(args, "itemIndex"),
            cancellationToken);
    }

    private Task<WpfUiAutomationBridge.UiInteractResult> HandleKeyboardSendAsync(JsonObject args, CancellationToken cancellationToken)
    {
        if (!_appOptions.Value.McpServer.AllowInputSimulation)
        {
            throw new InvalidOperationException("Input simulation is disabled in App:McpServer:AllowInputSimulation.");
        }

        int holdMs = GetOptionalInt(args, "holdMs") ?? DefaultKeyHoldMs;
        if (holdMs is < 0 or > MaxKeyHoldMs)
        {
            throw new ArgumentException($"Parameter 'holdMs' must be between 0 and {MaxKeyHoldMs}.");
        }

        return WpfUiAutomationBridge.SendKeyboardAsync(
            GetOptionalInt(args, "windowIndex"),
            GetOptionalString(args, "titleContains"),
            GetOptionalString(args, "keys"),
            GetOptionalString(args, "text"),
            _commandRegistry,
            GetOptionalBool(args, "toElement") ?? false,
            holdMs,
            cancellationToken);
    }

    private async Task<object> HandleCommandsExecute(JsonObject args)
    {
        string commandId = GetOptionalString(args, "commandId") ?? throw new ArgumentException("Missing 'commandId'.");
        CommandPaletteItem? command = _commandRegistry.Commands.FirstOrDefault(
            c => string.Equals(c.Id, commandId, StringComparison.OrdinalIgnoreCase));

        if (command is null)
        {
            throw new KeyNotFoundException($"Command '{commandId}' is not registered.");
        }

        await command.Execute().ConfigureAwait(true);
        return new { success = true, commandId = command.Id, title = command.Title };
    }

    private static async Task<object> HandleScreenScreenshotAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string mode = GetOptionalString(args, "mode") ?? "window";
        string? outputPath = GetOptionalString(args, "outputPath");
        bool includeBase64 = GetOptionalBool(args, "includeBase64") ?? string.IsNullOrWhiteSpace(outputPath);

        if (string.Equals(mode, "desktop", StringComparison.OrdinalIgnoreCase))
        {
            WpfUiAutomationBridge.WindowControlResult desktopResult = WpfUiAutomationBridge.CaptureDesktopScreenshot(outputPath, includeBase64);
            return new
            {
                desktopResult.Success,
                mode = "desktop",
                desktopResult.Message,
                desktopResult.SavedPath,
                desktopResult.ScreenshotBase64
            };
        }

        WpfUiAutomationBridge.WindowControlResult result = await WpfUiAutomationBridge.ControlWindowAsync(
            GetOptionalInt(args, "windowIndex"),
            GetOptionalString(args, "titleContains"),
            "screenshot",
            left: null,
            top: null,
            width: null,
            height: null,
            outputPath,
            cancellationToken).ConfigureAwait(false);

        return new
        {
            result.Success,
            mode = "window",
            result.Message,
            result.Window,
            result.SavedPath,
            screenshotBase64 = includeBase64 ? result.ScreenshotBase64 : null
        };
    }

    private object HandleRendererCapture(JsonObject args)
    {
        IRasterDisplaySurface? surface = _serviceProvider.GetService<IRasterDisplaySurface>();
        if (surface is null)
        {
            throw new InvalidOperationException("IRasterDisplaySurface is not registered (RasterDisplay module may not be loaded).");
        }

        RasterDisplayConfig initialConfig = surface.Config;
        uint[] buffer = new uint[initialConfig.Width * initialConfig.Height];
        if (!surface.TryCopyCurrentFrameBgra32(buffer, out RasterDisplayConfig config))
        {
            buffer = new uint[config.Width * config.Height];
            if (!surface.TryCopyCurrentFrameBgra32(buffer, out config))
            {
                throw new InvalidOperationException("Failed to copy current raster framebuffer.");
            }
        }

        int srcW = config.Width;
        int srcH = config.Height;
        bool applyPar = GetOptionalBool(args, "applyPixelAspect") ?? true;
        int scale = Math.Clamp(GetOptionalInt(args, "scale") ?? 2, 1, 8);
        string? outputPath = GetOptionalString(args, "outputPath");
        bool includeBase64 = GetOptionalBool(args, "includeBase64") ?? string.IsNullOrWhiteSpace(outputPath);

        int outW;
        int outH;
        uint[] outputPixels;

        if (applyPar)
        {
            double par = config.PixelAspectX / config.PixelAspectY;
            outW = Math.Max(1, (int)Math.Round((par >= 1.0 ? srcW * par : srcW) * scale));
            outH = Math.Max(1, (int)Math.Round((par >= 1.0 ? srcH : srcH / par) * scale));
        }
        else
        {
            outW = srcW * scale;
            outH = srcH * scale;
        }

        if (outW == srcW && outH == srcH)
        {
            outputPixels = buffer;
        }
        else
        {
            outputPixels = new uint[outW * outH];
            for (int y = 0; y < outH; y++)
            {
                int sy = Math.Min(srcH - 1, (y * srcH) / outH);
                int srcRow = sy * srcW;
                int dstRow = y * outW;
                for (int x = 0; x < outW; x++)
                {
                    int sx = Math.Min(srcW - 1, (x * srcW) / outW);
                    outputPixels[dstRow + x] = buffer[srcRow + sx];
                }
            }
        }

        ApplyMonitorModeForCapture(outputPixels, config.MonitorMode);

        byte[] rawBytes = new byte[outputPixels.Length * sizeof(uint)];
        Buffer.BlockCopy(outputPixels, 0, rawBytes, 0, rawBytes.Length);

        BitmapSource bitmap = BitmapSource.Create(outW, outH, 96.0, 96.0, PixelFormats.Bgr32, null, rawBytes, outW * sizeof(uint));
        bitmap.Freeze();

        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using MemoryStream ms = new();
        encoder.Save(ms);
        byte[] pngBytes = ms.ToArray();

        string? savedPath = null;
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            savedPath = Path.GetFullPath(outputPath);
            string? dir = Path.GetDirectoryName(savedPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllBytes(savedPath, pngBytes);
        }

        return new
        {
            success = true,
            rawWidth = srcW,
            rawHeight = srcH,
            imageWidth = outW,
            imageHeight = outH,
            pixelAspectX = config.PixelAspectX,
            pixelAspectY = config.PixelAspectY,
            displayAspectRatio = config.DisplayAspectRatio,
            monitorMode = config.MonitorMode.ToString(),
            frameVersion = surface.FrameVersion,
            savedPath,
            screenshotBase64 = includeBase64 ? Convert.ToBase64String(pngBytes) : null,
            metrics = surface.Metrics,
            runtime = _serviceProvider.GetService<IRasterDisplayController>() is { } controller ? RasterDisplayState(controller) : null
        };
    }

    private object HandleRasterDisplay(JsonObject args)
    {
        IRasterDisplayController controller = _serviceProvider.GetService<IRasterDisplayController>()
            ?? throw new InvalidOperationException("IRasterDisplayController is not registered (RasterDisplay module may not be loaded).");

        string action = GetOptionalString(args, "action") ?? "status";
        switch (action)
        {
            case "status":
                break;

            case "start":
                controller.Play();
                break;

            case "stop":
                controller.Halt();
                break;

            case "set":
                ApplyRasterDisplaySettings(controller, args);
                break;

            default:
                throw new ArgumentException($"Parameter 'action' must be one of: {string.Join(", ", RasterActions)}.");
        }

        return new
        {
            success = true,
            state = RasterDisplayState(controller),
            options = new
            {
                patterns = OptionNames<RasterTestPattern>(),
                refreshModes = OptionNames<RasterRefreshMode>(),
                filters = OptionNames<RasterFilterMode>(),
                renderers = OptionNames<RasterRendererMode>(),
                fpsLimit = new { min = 1, max = IRasterDisplayController.MaxFrameRateLimit },
                delayFrames = new { min = 1, max = IRasterDisplayController.MaxDelayFrames },
                crtStrength = new { min = 0, max = RasterDisplayConfig.MaxCrtStrength }
            }
        };
    }

    private static readonly string[] RasterActions = ["status", "start", "stop", "set"];

    private static void ApplyRasterDisplaySettings(IRasterDisplayController controller, JsonObject args)
    {
        string? pattern = GetOptionalString(args, "pattern");
        string? refreshMode = GetOptionalString(args, "refreshMode");
        int? fpsLimit = GetOptionalInt(args, "fpsLimit");
        int? delayFrames = GetOptionalInt(args, "delayFrames");
        string? filter = GetOptionalString(args, "filter");
        string? renderer = GetOptionalString(args, "renderer");
        int? crtStrength = GetOptionalInt(args, "crtStrength");

        if (pattern is null && refreshMode is null && fpsLimit is null && delayFrames is null && filter is null && renderer is null && crtStrength is null)
        {
            throw new ArgumentException("raster_display set needs 'pattern', 'refreshMode', 'fpsLimit', 'delayFrames', 'filter', 'renderer' or 'crtStrength'.");
        }

        // Validate everything before the first change, so a refused call changes nothing.
        RasterTestPattern? patternValue = pattern is null ? null : ParseOption<RasterTestPattern>(pattern, "pattern");
        RasterRefreshMode? refreshValue = refreshMode is null ? null : ParseOption<RasterRefreshMode>(refreshMode, "refreshMode");
        RasterFilterMode? filterValue = filter is null ? null : ParseOption<RasterFilterMode>(filter, "filter");
        RasterRendererMode? rendererValue = renderer is null ? null : ParseOption<RasterRendererMode>(renderer, "renderer");
        ValidateRasterRange(fpsLimit, "fpsLimit", IRasterDisplayController.MaxFrameRateLimit, min: 1);
        ValidateRasterRange(delayFrames, "delayFrames", IRasterDisplayController.MaxDelayFrames, min: 1);
        ValidateRasterRange(crtStrength, "crtStrength", RasterDisplayConfig.MaxCrtStrength);

        if (patternValue is { } p)
        {
            controller.Pattern = p;
        }

        if (refreshValue is { } r)
        {
            controller.RefreshMode = r;
        }

        if (fpsLimit is { } fps)
        {
            controller.FrameRateLimit = fps;
        }

        if (delayFrames is { } delay)
        {
            controller.DelayFrames = delay;
        }

        if (filterValue is { } f)
        {
            controller.FilterMode = f;
        }

        if (rendererValue is { } rv)
        {
            controller.Renderer = rv;
        }

        if (crtStrength is { } crt)
        {
            controller.CrtStrength = crt;
        }
    }

    private static object RasterDisplayState(IRasterDisplayController controller) => new
    {
        running = controller.IsRunning,
        pattern = OptionName(controller.Pattern),
        refreshMode = OptionName(controller.RefreshMode),
        fpsLimit = controller.FrameRateLimit,
        delayFrames = controller.DelayFrames,
        filter = OptionName(controller.FilterMode),
        renderer = OptionName(controller.Renderer),
        activeRenderer = OptionName(controller.ActiveRenderer),
        rendererReason = OptionName(controller.RendererReason),
        crtStrength = controller.CrtStrength
    };

    // Option names are the enum names in lower case; the lists come from the enums, so they cannot go stale.
    private static string OptionName<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private static string[] OptionNames<T>() where T : struct, Enum => Enum.GetNames<T>().Select(n => n.ToLowerInvariant()).ToArray();

    private static JsonArray OptionSchema<T>() where T : struct, Enum =>
        new(OptionNames<T>().Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());

    private static T ParseOption<T>(string value, string name) where T : struct, Enum
    {
        if (Enum.TryParse(value, ignoreCase: true, out T parsed) && Enum.IsDefined(parsed))
        {
            return parsed;
        }

        throw new ArgumentException($"Parameter '{name}' must be one of: {string.Join(", ", OptionNames<T>())}.");
    }

    private static void ValidateRasterRange(int? value, string name, int max, int min = 0)
    {
        if (value is { } v && (v < min || v > max))
        {
            throw new ArgumentException($"Parameter '{name}' must be between {min} and {max}.");
        }
    }

    private static void ApplyMonitorModeForCapture(uint[] pixels, RasterMonitorMode mode)
    {
        if (mode == RasterMonitorMode.Color)
        {
            return;
        }

        (byte bgR, byte bgG, byte bgB, byte midR, byte midG, byte midB, byte hiR, byte hiG, byte hiB) = mode switch
        {
            RasterMonitorMode.MonochromeAmber => ((byte)0x0C, (byte)0x06, (byte)0x00, (byte)0xFF, (byte)0xA8, (byte)0x00, (byte)0xFF, (byte)0xE8, (byte)0x99),
            RasterMonitorMode.MonochromeGreen => ((byte)0x00, (byte)0x0E, (byte)0x05, (byte)0x28, (byte)0xF0, (byte)0x58, (byte)0xC8, (byte)0xFF, (byte)0xD8),
            _ => ((byte)0x08, (byte)0x08, (byte)0x0A, (byte)0xD8, (byte)0xDC, (byte)0xE2, (byte)0xFF, (byte)0xFF, (byte)0xFF)
        };

        for (int i = 0; i < pixels.Length; i++)
        {
            uint px = pixels[i];
            uint luma = (((px >> 16) & 0xFFu) * 77u + ((px >> 8) & 0xFFu) * 150u + (px & 0xFFu) * 29u) >> 8;
            double t = luma / 255.0;
            byte r, g, b;
            if (t <= 0.78)
            {
                double u = t / 0.78;
                r = (byte)(bgR + (midR - bgR) * u);
                g = (byte)(bgG + (midG - bgG) * u);
                b = (byte)(bgB + (midB - bgB) * u);
            }
            else
            {
                double u = (t - 0.78) / 0.22;
                r = (byte)(midR + (hiR - midR) * u);
                g = (byte)(midG + (hiG - midG) * u);
                b = (byte)(midB + (hiB - midB) * u);
            }

            pixels[i] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
        }
    }

    private async Task<object> HandleLogsReadAsync(JsonObject args, CancellationToken cancellationToken)
    {
        LogLevel? minLevel = ParseOptionalLogLevel(GetOptionalString(args, "minLevel"));
        LogLevel? exactLevel = ParseOptionalLogLevel(GetOptionalString(args, "exactLevel"));
        DateTimeOffset? fromTimestamp = ParseOptionalTimestamp(GetOptionalString(args, "fromTimestamp"));
        DateTimeOffset? toTimestamp = ParseOptionalTimestamp(GetOptionalString(args, "toTimestamp"));
        string? category = GetOptionalString(args, "category");
        string? search = GetOptionalString(args, "search");
        int offset = Math.Max(0, GetOptionalInt(args, "offset") ?? 0);
        int maxAllowed = Math.Clamp(_appOptions.Value.McpServer.MaxLogEntriesPerRequest, 1, 5000);
        int limit = Math.Clamp(GetOptionalInt(args, "limit") ?? 100, 1, maxAllowed);
        string order = GetOptionalString(args, "order") ?? "desc";

        IReadOnlyList<LogEntry> all = await _logReaderService.ReadLogsAsync(minLevel, search, cancellationToken).ConfigureAwait(false);
        IEnumerable<LogEntry> query = all;

        if (exactLevel.HasValue)
        {
            LogLevel exact = exactLevel.Value;
            query = query.Where(e => e.Level == exact);
        }

        if (fromTimestamp.HasValue)
        {
            DateTimeOffset from = fromTimestamp.Value;
            query = query.Where(e => e.Timestamp >= from);
        }

        if (toTimestamp.HasValue)
        {
            DateTimeOffset to = toTimestamp.Value;
            query = query.Where(e => e.Timestamp <= to);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(e => e.Category.Contains(category, StringComparison.OrdinalIgnoreCase));
        }

        query = string.Equals(order, "asc", StringComparison.OrdinalIgnoreCase)
            ? query.OrderBy(e => e.Timestamp)
            : query.OrderByDescending(e => e.Timestamp);

        LogEntry[] matched = query.ToArray();
        var slice = matched
            .Skip(offset)
            .Take(limit)
            .Select(e => new
            {
                timestamp = e.Timestamp.ToString("O", CultureInfo.InvariantCulture),
                level = e.Level.ToString(),
                category = e.Category,
                message = e.Message,
                exception = e.ExceptionText
            })
            .ToArray();

        return new
        {
            logDirectory = _logReaderService.LogDirectory,
            totalMatched = matched.Length,
            offset,
            limit,
            returned = slice.Length,
            entries = slice
        };
    }

    private static JsonObject BuildToolSchema(string name, string description, JsonObject inputSchema) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["inputSchema"] = inputSchema
    };

    private static JsonObject BuildToolResult(string text, bool isError) => new()
    {
        ["content"] = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "text",
                ["text"] = text
            }
        },
        ["isError"] = isError
    };

    private static string BuildSuccessResponse(JsonNode? id, JsonNode result) => new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["result"] = result
    }.ToJsonString(SerializerOptions);

    private static string BuildErrorResponse(JsonNode? id, int code, string message) => new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        }
    }.ToJsonString(SerializerOptions);

    private static async Task WriteHttpResponseAsync(
        HttpListenerResponse response,
        int statusCode,
        string contentType,
        string body,
        CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        response.StatusCode = statusCode;
        response.ContentType = contentType;
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        response.Close();
    }

    public static bool IsAllowedOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
        {
            return true;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return false;
        }

        return uri.IsLoopback;
    }

    private static string NormalizeLoopbackHost(string? host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            return host!;
        }

        return "127.0.0.1";
    }

    private static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "/mcp";
        }

        string trimmed = path.Trim();
        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }

    private static string? GetOptionalString(JsonObject obj, string name) =>
        obj[name]?.GetValue<string>();

    private static int? GetOptionalInt(JsonObject obj, string name) =>
        obj[name] is JsonNode n ? n.GetValue<int>() : null;

    private static double? GetOptionalDouble(JsonObject obj, string name) =>
        obj[name] is JsonNode n ? n.GetValue<double>() : null;

    private static bool? GetOptionalBool(JsonObject obj, string name) =>
        obj[name] is JsonNode n ? n.GetValue<bool>() : null;

    private static LogLevel? ParseOptionalLogLevel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Enum.TryParse(value, ignoreCase: true, out LogLevel level))
        {
            return level;
        }

        throw new ArgumentException($"Invalid LogLevel '{value}'.");
    }

    private static DateTimeOffset? ParseOptionalTimestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed))
        {
            return parsed;
        }

        throw new ArgumentException($"Invalid ISO-8601 timestamp '{value}'.");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_profilerProcess is { HasExited: false } process)
        {
            process.Kill(entireProcessTree: true);
        }

        _profilerProcess?.Dispose();
        _cts?.Dispose();
        _listener?.Close();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Embedded MCP server is disabled in configuration.")]
    private static partial void LogMcpDisabled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Embedded MCP server listening at '{Endpoint}'.")]
    private static partial void LogMcpStarted(ILogger logger, Uri endpoint);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Embedded MCP server failed to start on '{Prefix}'.")]
    private static partial void LogMcpStartFailed(ILogger logger, string prefix, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Embedded MCP server stopped.")]
    private static partial void LogMcpStopped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "MCP machine_configure {Action} on '{Machine}'.")]
    private partial void LogMachineConfigure(string action, string? machine);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MCP JSON-RPC method '{Method}' failed.")]
    private static partial void LogMcpRequestFailed(ILogger logger, string method, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MCP HTTP request handling failed.")]
    private static partial void LogMcpHttpError(ILogger logger, Exception exception);
}
