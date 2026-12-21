"""Compare logical UART vectors with the byte-level Sord SI-5 model."""

import argparse
from html import escape
import json
from pathlib import Path
import subprocess
import tempfile

from sord_uart_vectors import vectors

ROOT = Path(__file__).resolve().parents[1]
DEFAULT = ROOT / "src/Emulation/WpfApp4.Emu.Machines.SordM5/bin/Debug/net10.0"
HARNESS = """
using System.Text.Json;
using WpfApp4.Emu.Machines.SordM5;
using var doc = JsonDocument.Parse(Console.ReadLine()!);
int count = 0;
foreach (var v in doc.RootElement.EnumerateArray())
{
    int mode = v.GetProperty("mode").GetInt32(), divisor = v.GetProperty("divisor").GetInt32();
    byte value = (byte)v.GetProperty("byte").GetInt32();
    int cycles = v.GetProperty("bits").GetArrayLength() * divisor * 8;
    void Check(bool condition, string detail)
    {
        if (!condition) throw new InvalidDataException($"mode={mode:X2} byte={value:X2}: {detail}");
    }
    var bus = new SordM5Bus();
    bus.SetSi5Attached(true);
    bus.Out(0, 0xe0); bus.Out(0, 0xcd); bus.Out(0, 1);
    bus.Out(2, 0x47); bus.Out(2, 1);
    bus.Out(0x61, (byte)mode); bus.Out(0x61, 5);
    Check(bus.In(0x61) == 0x85, "idle status");
    bus.Out(0x60, value);
    bus.Advance(cycles / 2);
    Check((bus.In(0x61) & 5) == 1, "holding empty, shift busy");
    var state = bus.CaptureState();
    var restored = new SordM5Bus();
    restored.RestoreState(state);
    byte? sent = null;
    restored.Si5!.Transmitted += b => sent = b;
    restored.Advance(cycles - cycles / 2 - 1);
    Check(sent is null, "early transmit");
    restored.Advance(1);
    Check(sent == value && restored.In(0x61) == 0x85, $"transmit complete sent={sent} status={restored.In(0x61):X2}");
    Check(restored.Si5.TryReceive(value), "receive accepted");
    restored.Advance(cycles - 1);
    Check((restored.In(0x61) & 2) == 0, "early receive");
    restored.Advance(1);
    Check(restored.In(0x61) == 0x87 && restored.Si5.ReceiveReady, "receive ready");
    Check(restored.CaptureState().Ctc!.Pending[0], "RX interrupt pending");
    Check(restored.In(0x60) == value && restored.In(0x61) == 0x85, "read clears RX ready");
    restored.Si5.TryReceive(value); restored.Si5.TryReceive(value);
    restored.Advance(cycles * 2);
    Check((restored.In(0x61) & 0x12) == 0x12, "overrun");
    restored.Out(0x61, 0x14);
    Check((restored.In(0x61) & 0x10) == 0, "error reset");
    restored.Out(0x61, 0x40);
    Check(restored.In(0x61) == 0x85, "internal reset");
    count++;
}
Console.WriteLine(count);
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assembly-dir", type=Path, default=DEFAULT)
    args = parser.parse_args()
    directory = args.assembly_dir.resolve()
    if not (directory / "WpfApp4.Emu.Machines.SordM5.dll").is_file():
        parser.error("Build the SordM5 project first")
    references = "".join(f'<Reference Include="{p.stem}"><HintPath>{escape(str(p))}</HintPath></Reference>'
                         for p in sorted(directory.glob("WpfApp4.Emu.*.dll")))
    with tempfile.TemporaryDirectory(prefix="sord-uart-") as temp:
        root = Path(temp)
        project = root / "Compare.csproj"
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
                           '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
                           '</PropertyGroup><ItemGroup>' + references + '</ItemGroup></Project>', encoding="utf-8")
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
            raise AssertionError("Unexpected vector count")
    print(f"SI-5 byte-level model passed {len(cases)} logical UART vectors")


if __name__ == "__main__":
    main()
