"""Compare independent mode-2 vectors with the built shared 8255 model."""

import argparse
from html import escape
import json
from pathlib import Path
import subprocess
import tempfile

from pi5_mode2_vectors import vectors

ROOT = Path(__file__).resolve().parents[1]
DEFAULT = ROOT / "src/Emulation/WpfApp4.Emu.Abstractions/bin/Debug/net10.0/WpfApp4.Emu.Abstractions.dll"
HARNESS = """
using System.Text.Json;
using WpfApp4.Emu.Abstractions.Chips;
using var doc = JsonDocument.Parse(Console.ReadLine()!);
int count = 0;
foreach (var test in doc.RootElement.EnumerateArray())
{
    var ppi = new Ppi8255();
    Ppi8255State? saved = null;
    string name = test.GetProperty("name").GetString()!;
    foreach (var step in test.GetProperty("steps").EnumerateArray())
    {
        string op = step.GetProperty("op").GetString()!;
        var value = step.GetProperty("value");
        switch (op)
        {
            case "reset": ppi.Reset(); break;
            case "mode": case "bsr": ppi.Out(3, value.GetByte()); break;
            case "write": ppi.Out(0, value.GetByte()); break;
            case "input": ppi.PortAInput = value.GetByte(); break;
            case "stb": case "ack":
                var wire = step.GetProperty("wire");
                ppi.SetPortCInput(wire.GetProperty("bit").GetInt32(), wire.GetProperty("level").GetInt32() != 0);
                break;
            case "read":
                if (ppi.In(0) != step.GetProperty("read").GetByte()) throw new Exception(name + ": read");
                break;
            case "save": saved = ppi.CaptureState(); break;
            case "restore": ppi.RestoreState(saved!); break;
            default: throw new Exception(op);
        }
        int mask = step.GetProperty("pc_mask").GetInt32(), expected = step.GetProperty("pc").GetInt32();
        int actual = ppi.In(2) & mask;
        if (actual != expected)
            throw new Exception($"{name} {op} cycle={step.GetProperty("cycle")} PC={actual:X2} expected={expected:X2}");
    }
    count++;
}
Console.WriteLine(count);
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assembly", type=Path, default=DEFAULT)
    args = parser.parse_args()
    assembly = args.assembly.resolve()
    if not assembly.is_file():
        parser.error("Build WpfApp4.Emu.Abstractions first")
    with tempfile.TemporaryDirectory(prefix="pi5-mode2-") as temp:
        root = Path(temp)
        project = root / "Compare.csproj"
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
                           '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
                           '</PropertyGroup><ItemGroup><Reference Include="WpfApp4.Emu.Abstractions">'
                           f'<HintPath>{escape(str(assembly))}</HintPath></Reference></ItemGroup></Project>', encoding="utf-8")
        (root / "Program.cs").write_text(HARNESS, encoding="utf-8")
        config = root / "NuGet.Config"
        config.write_text("<configuration><packageSources><clear /></packageSources></configuration>", encoding="utf-8")
        for cmd in (["dotnet", "restore", str(project), "--configfile", str(config), "--nologo"],
                    ["dotnet", "build", str(project), "--no-restore", "--nologo", "-v", "quiet"]):
            subprocess.run(cmd, check=True, capture_output=True, text=True)
        cases = vectors()
        result = subprocess.run(["dotnet", str(root / "bin/Debug/net10.0/Compare.dll")],
                                input=json.dumps(cases) + "\n", capture_output=True, text=True)
        if result.returncode:
            raise RuntimeError(result.stderr)
        if int(result.stdout.strip()) != len(cases):
            raise AssertionError("Unexpected case count")
    print(f"8255 mode-2 model passed {len(cases)} independent synthetic cases")


if __name__ == "__main__":
    main()
