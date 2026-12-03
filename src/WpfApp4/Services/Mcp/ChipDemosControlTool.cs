using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfApp4.Services.Mcp;

/// <summary>
/// The <c>chip_demos</c> MCP tool: the chip demonstrations page. The demo list, the allowed ids and the parameter keys
/// come from the controller's catalog, so the schema follows the engine and is never written by hand.
/// </summary>
public static class ChipDemosControlTool
{
    public const string Name = "chip_demos";

    /// <summary>Actions of this tool (code, not a hand-written list in the schema).</summary>
    public static readonly string[] Actions = ["list", "status", "run", "stop", "result", "set_param", "frame"];

    /// <summary>Run modes: an interactive run keeps the demo running, an auto run checks it once and gives the verdict.</summary>
    public static readonly string[] Modes = ["interactive", "auto"];

    public static IChipDemosController Resolve(IServiceProvider services) =>
        services.GetService(typeof(IChipDemosController)) as IChipDemosController
        ?? throw new InvalidOperationException("IChipDemosController is not registered (Chip demos module may not be loaded).");

    public static JsonObject Schema(IChipDemosController? controller)
    {
        IReadOnlyList<ChipDemoInfo> catalog = controller?.Catalog ?? [];
        string overview = string.Join("; ", catalog.Select(demo => demo.Scenarios.Count == 0
            ? $"{demo.Id} ({demo.Chip})"
            : $"{demo.Id} ({demo.Chip}; scenarios: {string.Join("/", demo.Scenarios.Select(scenario => scenario.Id))})"));

        return new JsonObject
        {
            ["name"] = Name,
            ["description"] = "The chip demonstrations page. 'list' returns the catalog; 'run' selects a demo (and optional scenario) and runs it in mode 'interactive' (keeps running) or 'auto' (checks once); 'stop' stops it; 'status' returns the state, registers, signals, events, waveform summaries and the last verdict; 'result' returns the last verdict of one demo; 'set_param' sets one parameter; 'frame' returns the picture frame of a demo as a PNG (pngBase64, or written to filePath) with its resolution and pixel aspect. run and stop return at once: poll 'status' or 'result' for the outcome. Demos: " + overview + ".",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = ToJsonArray(Actions), ["default"] = "status" },
                    ["demo"] = new JsonObject { ["type"] = "string", ["enum"] = ToJsonArray(catalog.Select(demo => demo.Id)), ["description"] = "run, result, set_param: demo id." },
                    ["scenario"] = new JsonObject { ["type"] = "string", ["enum"] = ToJsonArray(catalog.SelectMany(demo => demo.Scenarios).Select(scenario => scenario.Id).Distinct()), ["description"] = "run: scenario id of the demo (optional)." },
                    ["mode"] = new JsonObject { ["type"] = "string", ["enum"] = ToJsonArray(Modes), ["default"] = "interactive", ["description"] = "run: interactive or auto." },
                    ["key"] = new JsonObject { ["type"] = "string", ["enum"] = ToJsonArray(catalog.SelectMany(demo => demo.Parameters).Select(parameter => parameter.Key).Distinct()), ["description"] = "set_param: parameter key of the demo." },
                    ["value"] = new JsonObject { ["type"] = "number", ["description"] = "set_param: new value, within the parameter's min and max." },
                    ["events"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 512, ["default"] = 50, ["description"] = "status: newest events to return." },
                    ["filePath"] = new JsonObject { ["type"] = "string", ["description"] = "frame: absolute path of the PNG file to write (optional; without it the PNG is returned as pngBase64)." },
                },
            },
        };
    }

    public static object Handle(IChipDemosController controller, JsonObject args)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(args);
        string action = args["action"]?.GetValue<string>() ?? "status";
        int events = args["events"]?.GetValue<int>() ?? 50;

        switch (action)
        {
            case "list":
                return new { action, demos = controller.Catalog, options = Options(controller) };
            case "status":
                return new { action, status = controller.GetStatus(events), options = Options(controller) };
            case "run":
                string demo = Required(args, "demo");
                string mode = args["mode"]?.GetValue<string>() ?? "interactive";
                controller.Run(demo, Optional(args, "scenario"), mode);
                return new { action, accepted = true, demo, scenario = Optional(args, "scenario"), mode, hint = "Poll status or result for the outcome." };
            case "stop":
                controller.StopRun();
                return new { action, accepted = true, hint = "Poll status for the outcome." };
            case "result":
                string resultDemo = Required(args, "demo");
                return new { action, demo = resultDemo, verdict = controller.GetResult(resultDemo) };
            case "set_param":
                string paramDemo = Required(args, "demo");
                string key = Required(args, "key");
                double value = args["value"]?.GetValue<double>() ?? throw new ArgumentException("Parameter 'value' is required for set_param.");
                controller.SetParameter(paramDemo, key, value);
                return new { action, demo = paramDemo, key, value };
            case "frame":
                string frameDemo = Required(args, "demo");
                ChipDemoFrameInfo frame = controller.GetFrame(frameDemo) ?? throw new InvalidOperationException($"Demo {frameDemo} has no picture frame.");
                byte[] png = EncodePng(frame);
                string? savePath = Optional(args, "filePath");
                string? savedPath = null;
                if (!string.IsNullOrWhiteSpace(savePath))
                {
                    savedPath = Path.GetFullPath(savePath);
                    string? dir = Path.GetDirectoryName(savedPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    File.WriteAllBytes(savedPath, png);
                }

                return new
                {
                    action,
                    demo = frameDemo,
                    width = frame.Width,
                    height = frame.Height,
                    resolution = new { width = frame.ResolutionWidth, height = frame.ResolutionHeight },
                    pixelAspect = frame.PixelAspect,
                    version = frame.Version,
                    bytes = png.Length,
                    savedPath,
                    pngBase64 = savedPath is null ? Convert.ToBase64String(png) : null,
                };
            default:
                throw new ArgumentException($"Unknown action '{action}'. Allowed: {string.Join(", ", Actions)}.");
        }
    }

    /// <summary>PNG of the frame as the engine has it (no pixel-aspect stretch; the aspect is in the reply).</summary>
    private static byte[] EncodePng(ChipDemoFrameInfo frame)
    {
        byte[] pixels = new byte[frame.Argb.Length * sizeof(uint)];
        Buffer.BlockCopy(frame.Argb, 0, pixels, 0, pixels.Length);
        BitmapSource bitmap = BitmapSource.Create(frame.Width, frame.Height, 96.0, 96.0, PixelFormats.Bgra32, null, pixels, frame.Width * sizeof(uint));
        bitmap.Freeze();
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using MemoryStream stream = new();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static object Options(IChipDemosController controller) => new
    {
        actions = Actions,
        modes = Modes,
        demos = controller.Catalog.Select(demo => demo.Id).ToArray(),
    };

    private static string Required(JsonObject args, string name) =>
        args[name]?.GetValue<string>() ?? throw new ArgumentException($"Parameter '{name}' is required for this action.");

    private static string? Optional(JsonObject args, string name) => args[name]?.GetValue<string>();

    private static JsonArray ToJsonArray(IEnumerable<string> values)
    {
        JsonArray array = [];
        foreach (string value in values)
        {
            array.Add(value);
        }

        return array;
    }
}
