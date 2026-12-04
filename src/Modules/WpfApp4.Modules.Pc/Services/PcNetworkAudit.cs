using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using WpfApp4.Emu.Devices.Network;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>Turns what the network gate and the backends report into log lines. No packet contents, no names; a refusal is logged at most once per reason every 10 s.</summary>
public sealed partial class PcNetworkAudit(ILogger logger) : INetworkAudit
{
    public const string AllowLocalTargetsKey = "Network:AllowLocalTargets";
    public const string AllowPrivateTargetsKey = "Network:AllowPrivateTargets";

    private static readonly Lock Sync = new();
    private static bool _installed;

    /// <summary>
    /// Makes the host network of the process (options from the settings file or the environment, audit to the log) the first time a session is built; later calls do nothing.
    /// The two exceptions are read only here and have no other source.
    /// </summary>
    public static void EnsureInstalled(ILogger logger, IConfiguration? configuration)
    {
        lock (Sync)
        {
            if (_installed)
            {
                return;
            }

            _installed = true;
            var options = new NetworkOptions
            {
                AllowLocalTargets = bool.TryParse(configuration?[AllowLocalTargetsKey], out bool local) && local,
                AllowPrivateTargets = bool.TryParse(configuration?[AllowPrivateTargetsKey], out bool privateTargets) && privateTargets,
            };
            NetworkHost.Default = new NetworkHost(options, new PcNetworkAudit(logger));
        }
    }

    public void ConsentChanged(string backend, bool granted) => LogConsent(backend, granted ? "on" : "off");

    public void ConnectionOpened(string protocol, string address, int port) => LogOpened(protocol, address, port);

    public void Denied(DenyReason reason, string protocol, long suppressed)
    {
        string name = reason.ToString();
        LogDenied(protocol, name, suppressed);
    }

    public void Notice(string message) => LogNotice(message);

    [LoggerMessage(Level = LogLevel.Information, Message = "Network: {Backend} consent is {State}")]
    private partial void LogConsent(string backend, string state);

    [LoggerMessage(Level = LogLevel.Information, Message = "Network: guest opened {Protocol} to {Address}:{Port}")]
    private partial void LogOpened(string protocol, string address, int port);

    [LoggerMessage(Level = LogLevel.Information, Message = "Network: refused {Protocol} ({Reason}); {Suppressed} more since the last report")]
    private partial void LogDenied(string protocol, string reason, long suppressed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Network: {Message}")]
    private partial void LogNotice(string message);
}
