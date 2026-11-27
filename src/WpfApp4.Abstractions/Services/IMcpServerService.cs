namespace WpfApp4.Services;

/// <summary>
/// Embedded in-app MCP (Model Context Protocol) server providing runtime UI inspection,
/// window control, keyboard automation, command execution, and filtered log reading.
/// </summary>
public interface IMcpServerService
{
    bool IsListening { get; }

    Uri? EndpointUri { get; }

    /// <summary>
    /// Processes a single MCP JSON-RPC 2.0 request payload and returns the JSON-RPC 2.0 response string
    /// (or empty string for notifications that produce no response).
    /// </summary>
    Task<string> HandleJsonRpcAsync(string requestJson, CancellationToken cancellationToken = default);
}
