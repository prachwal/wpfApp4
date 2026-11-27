using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;

namespace WpfApp4.Services.Mcp;

/// <summary>
/// Embedded Streamable HTTP MCP (Model Context Protocol, JSON-RPC 2.0) server hosted inside WpfApp4.
/// Exposes full UI visual tree inspection, element interaction, window management, keyboard automation,
/// command execution, and range/level-filtered log reading on localhost.
/// </summary>
public sealed partial class McpServerHostedService : IMcpServerService, IHostedService, IDisposable
{
    private const string ProtocolVersion = "2024-11-05";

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

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _listenLoopTask;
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
        IAppVersionProvider versionProvider)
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

        _appOptions = appOptions;
        _logger = logger;
        _logReaderService = logReaderService;
        _navigationService = navigationService;
        _commandRegistry = commandRegistry;
        _moduleCatalog = moduleCatalog;
        _localizationService = localizationService;
        _themeService = themeService;
        _versionProvider = versionProvider;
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

            string body;
            using (StreamReader reader = new(context.Request.InputStream, context.Request.ContentEncoding ?? Encoding.UTF8))
            {
                body = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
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

    private static JsonObject HandleToolsList()
    {
        JsonArray tools =
        [
            BuildToolSchema("app_get_state", "Get overall application state: version, culture, theme, loaded modules, active ViewModel, and registered commands.", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject()
            }),
            BuildToolSchema("windows_list", "List all open WPF windows with bounds, state, title, and DataContext type.", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject()
            }),
            BuildToolSchema("window_control", "Control an open WPF window: activate, minimize, maximize, restore, close, move_resize, or capture a PNG screenshot.", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["windowIndex"] = new JsonObject { ["type"] = "integer", ["description"] = "0-based window index from windows_list." },
                    ["titleContains"] = new JsonObject { ["type"] = "string", ["description"] = "Case-insensitive substring match against window title." },
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("activate", "minimize", "maximize", "restore", "close", "move_resize", "screenshot") },
                    ["left"] = new JsonObject { ["type"] = "number" },
                    ["top"] = new JsonObject { ["type"] = "number" },
                    ["width"] = new JsonObject { ["type"] = "number" },
                    ["height"] = new JsonObject { ["type"] = "number" },
                    ["outputPath"] = new JsonObject { ["type"] = "string", ["description"] = "Optional PNG file path for screenshot action." }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("ui_inspect_tree", "Inspect every WPF element in a window visual tree with elementPath, type, name, automationId, text, state, bounds, and DataContext.", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["windowIndex"] = new JsonObject { ["type"] = "integer" },
                    ["titleContains"] = new JsonObject { ["type"] = "string" },
                    ["maxDepth"] = new JsonObject { ["type"] = "integer", ["default"] = 14 },
                    ["typeFilter"] = new JsonObject { ["type"] = "string" },
                    ["nameFilter"] = new JsonObject { ["type"] = "string" },
                    ["textFilter"] = new JsonObject { ["type"] = "string" },
                    ["onlyInteractive"] = new JsonObject { ["type"] = "boolean", ["default"] = false }
                }
            }),
            BuildToolSchema("ui_interact", "Interact with any UI element by elementPath, name, automationId, or text: click, set_text, select_item, toggle, focus, or get_properties.", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["windowIndex"] = new JsonObject { ["type"] = "integer" },
                    ["titleContains"] = new JsonObject { ["type"] = "string" },
                    ["elementPath"] = new JsonObject { ["type"] = "string" },
                    ["name"] = new JsonObject { ["type"] = "string" },
                    ["automationId"] = new JsonObject { ["type"] = "string" },
                    ["text"] = new JsonObject { ["type"] = "string" },
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("click", "set_text", "select_item", "toggle", "focus", "get_properties") },
                    ["value"] = new JsonObject { ["type"] = "string", ["description"] = "Text to set or item substring to select." },
                    ["itemIndex"] = new JsonObject { ["type"] = "integer", ["description"] = "0-based item index for select_item." }
                },
                ["required"] = new JsonArray("action")
            }),
            BuildToolSchema("keyboard_send", "Send keyboard key chords (e.g. 'Ctrl+4', 'Ctrl+K', 'Enter', 'Tab', 'Escape') and/or text input to a window.", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["windowIndex"] = new JsonObject { ["type"] = "integer" },
                    ["titleContains"] = new JsonObject { ["type"] = "string" },
                    ["keys"] = new JsonObject { ["type"] = "string", ["description"] = "Key chord such as 'Ctrl+4', 'Enter', 'Escape', 'Alt+F4'." },
                    ["text"] = new JsonObject { ["type"] = "string", ["description"] = "Optional text string to type into the focused control." }
                }
            }),
            BuildToolSchema("commands_execute", "Execute a registered application command by commandId (e.g. 'nav.raster-display', 'nav.settings').", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["commandId"] = new JsonObject { ["type"] = "string" }
                },
                ["required"] = new JsonArray("commandId")
            }),
            BuildToolSchema("logs_read", "Read application logs filtered by minimum or exact LogLevel, time range (fromTimestamp/toTimestamp), category, search query, and offset/limit range.", new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["minLevel"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Trace", "Debug", "Information", "Warning", "Error", "Critical") },
                    ["exactLevel"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Trace", "Debug", "Information", "Warning", "Error", "Critical") },
                    ["fromTimestamp"] = new JsonObject { ["type"] = "string", ["description"] = "ISO-8601 start timestamp (inclusive)." },
                    ["toTimestamp"] = new JsonObject { ["type"] = "string", ["description"] = "ISO-8601 end timestamp (inclusive)." },
                    ["category"] = new JsonObject { ["type"] = "string" },
                    ["search"] = new JsonObject { ["type"] = "string" },
                    ["offset"] = new JsonObject { ["type"] = "integer", ["default"] = 0 },
                    ["limit"] = new JsonObject { ["type"] = "integer", ["default"] = 100 },
                    ["order"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("desc", "asc"), ["default"] = "desc" }
                }
            })
        ];

        return new JsonObject { ["tools"] = tools };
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
                "app_get_state" => BuildAppStatePayload(),
                "windows_list" => await WpfUiAutomationBridge.ListWindowsAsync(cancellationToken).ConfigureAwait(false),
                "window_control" => await HandleWindowControlAsync(args, cancellationToken).ConfigureAwait(false),
                "ui_inspect_tree" => await HandleInspectTreeAsync(args, cancellationToken).ConfigureAwait(false),
                "ui_interact" => await HandleUiInteractAsync(args, cancellationToken).ConfigureAwait(false),
                "keyboard_send" => await HandleKeyboardSendAsync(args, cancellationToken).ConfigureAwait(false),
                "commands_execute" => HandleCommandsExecute(args),
                "logs_read" => await HandleLogsReadAsync(args, cancellationToken).ConfigureAwait(false),
                _ => throw new KeyNotFoundException($"Unknown MCP tool '{toolName}'.")
            };

            return BuildToolResult(JsonSerializer.Serialize(payload, SerializerOptions), isError: false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return BuildToolResult(JsonSerializer.Serialize(new { error = ex.Message }, SerializerOptions), isError: true);
        }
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
        logDirectory = _logReaderService.LogDirectory,
        mcpEndpoint = EndpointUri?.ToString(),
        modules = _moduleCatalog.LoadedModules.Select(m => new { m.Id, m.Name, m.Order }).ToArray(),
        commands = _commandRegistry.Commands.Select(c => new { c.Id, c.Title, c.Category, shortcut = c.ShortcutGesture }).ToArray()
    };

    private static Task<WpfUiAutomationBridge.WindowControlResult> HandleWindowControlAsync(JsonObject args, CancellationToken cancellationToken)
    {
        string action = GetOptionalString(args, "action") ?? throw new ArgumentException("Missing 'action'.");
        return WpfUiAutomationBridge.ControlWindowAsync(
            GetOptionalInt(args, "windowIndex"),
            GetOptionalString(args, "titleContains"),
            action,
            GetOptionalDouble(args, "left"),
            GetOptionalDouble(args, "top"),
            GetOptionalDouble(args, "width"),
            GetOptionalDouble(args, "height"),
            GetOptionalString(args, "outputPath"),
            cancellationToken);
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

        return WpfUiAutomationBridge.SendKeyboardAsync(
            GetOptionalInt(args, "windowIndex"),
            GetOptionalString(args, "titleContains"),
            GetOptionalString(args, "keys"),
            GetOptionalString(args, "text"),
            _commandRegistry,
            cancellationToken);
    }

    private object HandleCommandsExecute(JsonObject args)
    {
        string commandId = GetOptionalString(args, "commandId") ?? throw new ArgumentException("Missing 'commandId'.");
        CommandPaletteItem? command = _commandRegistry.Commands.FirstOrDefault(
            c => string.Equals(c.Id, commandId, StringComparison.OrdinalIgnoreCase));

        if (command is null)
        {
            throw new KeyNotFoundException($"Command '{commandId}' is not registered.");
        }

        command.Execute();
        return new { success = true, commandId = command.Id, title = command.Title };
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "MCP JSON-RPC method '{Method}' failed.")]
    private static partial void LogMcpRequestFailed(ILogger logger, string method, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MCP HTTP request handling failed.")]
    private static partial void LogMcpHttpError(ILogger logger, Exception exception);
}
