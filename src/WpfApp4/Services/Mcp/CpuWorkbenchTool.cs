using System.Text.Json.Nodes;

namespace WpfApp4.Services.Mcp;

public static class CpuWorkbenchTool
{
    public const string Name = "cpu_workbench";
    public static JsonObject Schema() => new()
    {
        ["name"] = Name,
        ["description"] = "Control the standalone CPU workbench. list, status, select, load, reset, step, run, pause, breakpoint and memory. Run returns immediately; poll status for the stop reason.",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["action"] = new JsonObject { ["type"] = "string", ["default"] = "status" },
                ["profile"] = new JsonObject { ["type"] = "string" },
                ["address"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 4294967295L },
                ["entry"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 4294967295L },
                ["hex"] = new JsonObject { ["type"] = "string", ["description"] = "load: hexadecimal bytes, whitespace allowed." },
                ["length"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 65536 }
            }
        }
    };

    public static object Handle(IServiceProvider services, JsonObject args)
    {
        ICpuWorkbenchController controller = services.GetService(typeof(ICpuWorkbenchController)) as ICpuWorkbenchController
            ?? throw new InvalidOperationException("CPU workbench module is not loaded.");
        string action = args["action"]?.GetValue<string>() ?? "status";
        uint Address(string key) => args[key]?.GetValue<uint>() ?? throw new ArgumentException($"Missing {key}.");
        switch (action)
        {
            case "list": return new { profiles = controller.Profiles };
            case "status": return controller.GetStatus();
            case "select": controller.SelectProfile(args["profile"]?.GetValue<string>() ?? throw new ArgumentException("Missing profile.")); break;
            case "load":
                string hex = args["hex"]?.GetValue<string>() ?? throw new ArgumentException("Missing hex.");
                byte[] bytes = Convert.FromHexString(string.Concat(hex.Where(c => !char.IsWhiteSpace(c))));
                controller.Load(Address("address"), bytes, Address("entry"));
                break;
            case "reset": controller.Reset(); break;
            case "step": controller.StepInstruction(); break;
            case "run": controller.Run(); break;
            case "pause": controller.Pause(); break;
            case "breakpoint": return new { added = controller.ToggleBreakpoint(Address("address")) };
            case "memory":
                return new { bytes = Convert.ToHexString(controller.ReadMemory(Address("address"), args["length"]?.GetValue<int>() ?? 128)) };
            default: throw new ArgumentException("Unknown CPU workbench action.");
        }
        return controller.GetStatus();
    }
}
