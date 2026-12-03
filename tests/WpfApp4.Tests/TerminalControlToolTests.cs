using System.Reflection;
using System.Text.Json.Nodes;
using WpfApp4.Services;
using WpfApp4.Services.Mcp;
using Xunit;

namespace WpfApp4.Tests;

public sealed class TerminalControlToolTests
{
    /// <summary>Records every call; the only connection it can open is the loopback, as on the real page.</summary>
    private sealed class RecordingTerminal : ITerminalController
    {
        public List<string> Calls { get; } = [];

        public IReadOnlyList<string> KeyNames { get; } = ["Up", "Pf1", "Enter"];

        public IReadOnlyList<int> ColumnModes { get; } = [80, 132];

        public TerminalStateInfo GetState() => new(Calls.Contains("loopback"), Calls.Contains("loopback") ? "loopback" : null, 80, false, null);

        public void ConnectLoopback() => Calls.Add("loopback");

        public void Disconnect() => Calls.Add("disconnect");

        public int SendText(string text)
        {
            Calls.Add("text:" + text);
            return text.Length;
        }

        public int SendKey(string key)
        {
            Calls.Add("key:" + key);
            return 3;
        }

        public string ScreenText()
        {
            Calls.Add("screen");
            return "READY";
        }

        public void SetColumns(int columns)
        {
            Calls.Add("columns:" + columns);
        }
    }

    private static JsonObject Args(params (string Name, JsonNode? Value)[] values)
    {
        var args = new JsonObject();
        foreach ((string name, JsonNode? value) in values)
        {
            args[name] = value;
        }

        return args;
    }

    [Fact]
    public void Status_ReturnsTheAllowedValuesFromCode()
    {
        var terminal = new RecordingTerminal();

        var payload = System.Text.Json.JsonSerializer.Serialize(TerminalControlTool.Handle(terminal, Args(("action", "status"))));

        Assert.Contains("\"keys\"", payload);
        Assert.Contains("\"Pf1\"", payload);
        Assert.Contains("\"loopback\"", payload);
        Assert.Empty(terminal.Calls);
    }

    [Fact]
    public void Connect_OpensOnlyTheLoopback()
    {
        var terminal = new RecordingTerminal();

        TerminalControlTool.Handle(terminal, Args(("action", "connect")));

        Assert.Equal(new List<string> { "loopback" }, terminal.Calls);
    }

    [Fact]
    public void SendTextAndKey_ReachTheController()
    {
        var terminal = new RecordingTerminal();

        TerminalControlTool.Handle(terminal, Args(("action", "send_text"), ("text", "ls")));
        TerminalControlTool.Handle(terminal, Args(("action", "send_key"), ("key", "Pf1")));

        Assert.Equal(new List<string> { "text:ls", "key:Pf1" }, terminal.Calls);
    }

    [Fact]
    public void ScreenText_AndSetMode_ReachTheController()
    {
        var terminal = new RecordingTerminal();

        var payload = System.Text.Json.JsonSerializer.Serialize(TerminalControlTool.Handle(terminal, Args(("action", "screen_text"))));
        TerminalControlTool.Handle(terminal, Args(("action", "set_mode"), ("columns", 132)));

        Assert.Contains("READY", payload);
        Assert.Equal(new List<string> { "screen", "columns:132" }, terminal.Calls);
    }

    [Fact]
    public void UnknownAction_IsRefused()
    {
        var terminal = new RecordingTerminal();

        var error = Assert.Throws<ArgumentException>(() => TerminalControlTool.Handle(terminal, Args(("action", "tcp_connect"))));
        Assert.Contains("tcp_connect", error.Message);
        Assert.Empty(terminal.Calls);
    }

    [Fact]
    public void Schema_EnumsComeFromTheController()
    {
        var schema = TerminalControlTool.Schema(new RecordingTerminal());

        var keyEnum = schema["inputSchema"]!["properties"]!["key"]!["enum"]!.AsArray().Select(node => node!.GetValue<string>());
        Assert.Equal(new List<string> { "Up", "Pf1", "Enter" }, keyEnum);
        Assert.Equal("terminal_control", schema["name"]!.GetValue<string>());
    }

    [Fact]
    public void ControllerContract_HasNoWayToOpenTcpOrStartAProcess()
    {
        // The MCP tool can only reach what ITerminalController offers. Network and shell connections are started only
        // by the page's own commands (consent toggle and Connect button), so no method of the contract may open one.
        string[] methods = typeof(ITerminalController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => method.Name)
            .ToArray();

        Assert.DoesNotContain(methods, name => name.Contains("Tcp", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Shell", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Process", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Serial", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Wsl", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Telnet", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new List<string> { "ConnectLoopback" }, methods.Where(name => name.StartsWith("Connect", StringComparison.Ordinal)));
    }
}
