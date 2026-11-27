namespace WpfApp4.Configuration;

/// <summary>
/// Configuration options for the embedded in-app MCP (Model Context Protocol) server.
/// </summary>
public sealed class McpServerOptions
{
    public const int MinPort = 1024;
    public const int MaxPort = 65535;
    public const int DefaultPort = 51923;

    public bool Enabled { get; set; } = true;

    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = DefaultPort;

    public string EndpointPath { get; set; } = "/mcp";

    public bool AllowInputSimulation { get; set; } = true;

    public int MaxLogEntriesPerRequest { get; set; } = 500;
}
