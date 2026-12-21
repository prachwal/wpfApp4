"""Verify synthetic SASI vectors against the built local MTX transport."""

import argparse
from base64 import b64encode
from html import escape
import json
from pathlib import Path
import subprocess
import tempfile

from mtx_hdx_diagnostics import fixture_image
from mtx_hdx_vectors import local_vectors

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_DIR = ROOT / "src/Emulation/WpfApp4.Emu.Machines.Mtx/bin/Debug/net10.0"
HARNESS = """
using System.Security.Cryptography;
using System.Text.Json;
using WpfApp4.Emu.Machines.Mtx;

using var document = JsonDocument.Parse(Console.ReadLine()!);
int count = 0;
foreach (JsonElement test in document.RootElement.GetProperty("cases").EnumerateArray())
{
    string name = test.GetProperty("name").GetString()!;
    byte[] image = Convert.FromBase64String(document.RootElement.GetProperty("images").GetProperty(name).GetString()!);
    var bus = new MtxBus();
    bus.SetFdxAttached(true);
    bus.SetHdxImage(image, test.GetProperty("writable").GetBoolean());
    Action? restore = null;
    void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidDataException(name + ": " + detail);
    }
    void Phase(int phase) => Check(bus.In(0x20) == phase, "phase " + phase.ToString("X2"));
    foreach (JsonElement step in test.GetProperty("steps").EnumerateArray())
    {
        switch (step.GetProperty("op").GetString())
        {
            case "select":
                bus.Out(0x22, 0); Phase(0); bus.Out(0x24, 1);
                bus.Out(0x22, 0x40); Phase(0xb0); bus.Out(0x22, 0);
                break;
            case "cdb":
                foreach (byte value in Convert.FromHexString(step.GetProperty("hex").GetString()!))
                { Phase(0xb0); bus.Out(0x24, value); }
                break;
            case "write":
                foreach (byte value in Convert.FromHexString(step.GetProperty("hex").GetString()!))
                { Phase(0x90); bus.Out(0x24, value); }
                break;
            case "read":
                byte[] data = new byte[step.GetProperty("size").GetInt32()];
                for (int i = 0; i < data.Length; i++) { Phase(0x98); data[i] = bus.In(0x24); }
                Check(Convert.ToHexString(SHA256.HashData(data)) == step.GetProperty("sha256").GetString(), "read hash");
                break;
            case "finish":
                Phase(0xb8);
                Check(bus.In(0x24) == step.GetProperty("status").GetByte(), "status");
                Phase(0xf8);
                Check(bus.In(0x24) == step.GetProperty("message").GetByte(), "message");
                Phase(0);
                break;
            case "reset": bus.Reset(); break;
            case "snapshot":
                var snapshot = bus.CaptureState();
                restore = () => bus.RestoreState(snapshot);
                break;
            case "restore": (restore ?? throw new InvalidDataException("No snapshot"))(); break;
            case "idle": Phase(0); break;
            default: throw new InvalidDataException("Unknown step");
        }
    }
    Check(Convert.ToHexString(SHA256.HashData(image)) == test.GetProperty("final_image_sha256").GetString(), "image hash");
    count++;
}
Console.WriteLine(count);
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assembly-dir", type=Path, default=DEFAULT_DIR)
    args = parser.parse_args()
    dlls = []
    for path in sorted(args.assembly_dir.resolve().glob("WpfApp4.Emu.*.dll")):
        dlls.append(f'<Reference Include="{path.stem}"><HintPath>{escape(str(path))}</HintPath></Reference>')
    if not dlls:
        raise FileNotFoundError("Build the MTX project first")
    cases = local_vectors()
    images = {c["name"]: b64encode(fixture_image(c["blocks"], c["block_size"], c["fill"], c["seed"])).decode()
              for c in cases}
    request = json.dumps({"cases": cases, "images": images}) + "\n"
    with tempfile.TemporaryDirectory(prefix="hdx-sasi-") as directory:
        root = Path(directory)
        project = root / "Compare.csproj"
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
                           '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
                           '</PropertyGroup><ItemGroup>' + "".join(dlls) + '</ItemGroup></Project>', encoding="utf-8")
        (root / "Program.cs").write_text(HARNESS, encoding="utf-8")
        config = root / "NuGet.Config"
        config.write_text("<configuration><packageSources><clear /></packageSources></configuration>", encoding="utf-8")
        for command in (["dotnet", "restore", str(project), "--configfile", str(config), "--nologo"],
                        ["dotnet", "build", str(project), "--no-restore", "--nologo", "-v", "quiet"]):
            subprocess.run(command, check=True, capture_output=True, text=True)
        result = subprocess.run(["dotnet", str(root / "bin/Debug/net10.0/Compare.dll")],
                                input=request, capture_output=True, text=True)
        if result.returncode:
            raise RuntimeError(result.stderr)
        if int(result.stdout.strip()) != len(cases):
            raise AssertionError("Unexpected vector count")
    print(f"Local C# SASI transport passed {len(cases)} synthetic vectors")


if __name__ == "__main__":
    main()
