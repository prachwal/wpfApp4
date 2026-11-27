using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;
using WpfApp4.Services.Mcp;
using WpfApp4.Services.Modules;
using Xunit;

namespace WpfApp4.Tests;

public sealed class McpServerTests
{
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
        ICommandRegistry? commandRegistry = null)
    {
        AppOptions appOptions = new()
        {
            McpServer = mcpOptions ?? new McpServerOptions { Enabled = true, Port = 51923 }
        };

        return new McpServerHostedService(
            Options.Create(appOptions),
            NullLogger<McpServerHostedService>.Instance,
            new StubLogReaderService(logs ?? []),
            new NavigationService(new ServiceCollection().BuildServiceProvider()),
            commandRegistry ?? new CommandRegistry(),
            ModuleCatalog.Empty,
            new LocalizationService(),
            new ThemeService(),
            new AppVersionProvider());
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

        Assert.Contains("app_get_state", names);
        Assert.Contains("windows_list", names);
        Assert.Contains("window_control", names);
        Assert.Contains("ui_inspect_tree", names);
        Assert.Contains("ui_interact", names);
        Assert.Contains("keyboard_send", names);
        Assert.Contains("commands_execute", names);
        Assert.Contains("logs_read", names);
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
        registry.Register(new CommandPaletteItem("test.cmd", "Run test", "Test", "Ctrl+9", () => executed = true));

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

    private static int GetFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
