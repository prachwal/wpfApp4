using System.Text.Json.Nodes;

namespace WpfApp4.Services.Mcp;

/// <summary>
/// The <c>terminal_control</c> MCP tool. It reads the VT100 page, types into a connection the user already opened
/// and captures the screen. It has no way to open TCP or start a shell: <see cref="ITerminalController"/> has no such
/// method, and the only connection it can open is the loopback.
/// </summary>
public static class TerminalControlTool
{
    public const string Name = "terminal_control";

    /// <summary>Actions of this tool (code, not a hand-written list in the schema).</summary>
    public static readonly string[] Actions = ["status", "connect", "disconnect", "send_text", "send_key", "screen_text", "set_mode"];

    public static ITerminalController Resolve(IServiceProvider services) =>
        services.GetService(typeof(ITerminalController)) as ITerminalController
        ?? throw new InvalidOperationException("ITerminalController is not registered (Terminal module may not be loaded).");

    public static JsonObject Schema(ITerminalController? controller)
    {
        JsonArray keys = ToJsonArray(controller?.KeyNames ?? []);
        JsonArray columns = [];
        if (controller is not null)
        {
            foreach (int value in controller.ColumnModes)
            {
                columns.Add(value);
            }
        }

        return new JsonObject
        {
            ["name"] = Name,
            ["description"] = "The VT100 terminal page. status shows the state and the allowed values in 'options'; connect opens the loopback (echoes what is sent) and nothing else; disconnect closes it. send_text types text and send_key sends one named key to the open connection; screen_text returns the screen; set_mode sets 80 or 132 columns. TCP, shells and serial ports are opened only by the user on the page, never through MCP.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = ToJsonArray(Actions), ["default"] = "status" },
                    ["text"] = new JsonObject { ["type"] = "string", ["description"] = "send_text: text to send. A newline is sent as CR (Enter); a control character such as \u0003 is sent as is." },
                    ["key"] = new JsonObject { ["type"] = "string", ["enum"] = keys, ["description"] = "send_key: one VT100 key from 'options.keys' in the response." },
                    ["columns"] = new JsonObject { ["type"] = "integer", ["enum"] = columns, ["description"] = "set_mode: 80 or 132." },
                },
            },
        };
    }

    public static object Handle(ITerminalController controller, JsonObject args)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(args);
        string action = args["action"]?.GetValue<string>() ?? "status";
        int? sent = null;
        string? screen = null;

        switch (action)
        {
            case "status":
                break;
            case "connect":
                controller.ConnectLoopback();
                break;
            case "disconnect":
                controller.Disconnect();
                break;
            case "send_text":
                sent = controller.SendText(Required(args, "text"));
                break;
            case "send_key":
                sent = controller.SendKey(Required(args, "key"));
                break;
            case "screen_text":
                screen = controller.ScreenText();
                break;
            case "set_mode":
                controller.SetColumns(args["columns"]?.GetValue<int>() ?? throw new ArgumentException("Parameter 'columns' is required for set_mode (80 or 132)."));
                break;
            default:
                throw new ArgumentException($"Unknown action '{action}'. Allowed: {string.Join(", ", Actions)}.");
        }

        return new
        {
            action,
            state = controller.GetState(),
            sent,
            screen,
            options = new
            {
                actions = Actions,
                keys = controller.KeyNames,
                columns = controller.ColumnModes,
                connect = "loopback",
            },
        };
    }

    private static string Required(JsonObject args, string name) =>
        args[name]?.GetValue<string>() ?? throw new ArgumentException($"Parameter '{name}' is required for this action.");

    private static JsonArray ToJsonArray(IEnumerable<string> values)
    {
        var array = new JsonArray();
        foreach (string value in values)
        {
            array.Add(value);
        }

        return array;
    }
}
