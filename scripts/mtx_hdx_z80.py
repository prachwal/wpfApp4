"""Use the repository's Z80 disassembler for local HDX control-flow diagnostics."""

from base64 import b64encode
from html import escape
import json
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_DLL = ROOT / "src/Emulation/WpfApp4.Emu.Cpu.Z80/bin/Debug/net10.0/WpfApp4.Emu.Cpu.Z80.dll"
HARNESS = """
using System.Text.Json;
using WpfApp4.Emu.Cpu.Z80;
record Input(int Base, string Data);
class Program
{
    static void Main()
    {
        var input = JsonSerializer.Deserialize<Input>(Console.ReadLine()!)!;
        byte[] bytes = Convert.FromBase64String(input.Data);
        byte Read(ushort address) => address >= input.Base && address - input.Base < bytes.Length
            ? bytes[address - input.Base] : (byte)0;
        var result = new List<object?>();
        for (int i = 0; i < bytes.Length; i++)
        {
            string mnemonic = DisassemblerZ80.DisassembleInstruction(Read, (ushort)(input.Base + i), out int length);
            result.Add(i + length <= bytes.Length ? new { length, mnemonic } : null);
        }
        Console.WriteLine(JsonSerializer.Serialize(result));
    }
}
"""


def decode_z80(data, base, dll=DEFAULT_DLL):
    if base < 0 or base + len(data) > 65536 or not data:
        raise ValueError("Expected a non-empty 16-bit address range")
    dll = Path(dll).resolve()
    if not dll.is_file():
        raise FileNotFoundError(f"Build the Z80 project first: {dll}")
    with tempfile.TemporaryDirectory(prefix="hdx-z80-") as directory:
        root = Path(directory)
        project = root / "Decode.csproj"
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
                           '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
                           '<Nullable>enable</Nullable></PropertyGroup><ItemGroup>'
                           '<Reference Include="WpfApp4.Emu.Cpu.Z80">'
                           f'<HintPath>{escape(str(dll))}</HintPath></Reference></ItemGroup></Project>', encoding="utf-8")
        (root / "Program.cs").write_text(HARNESS, encoding="utf-8")
        config = root / "NuGet.Config"
        config.write_text("<configuration><packageSources><clear /></packageSources></configuration>", encoding="utf-8")
        for command in (["dotnet", "restore", str(project), "--configfile", str(config), "--nologo"],
                        ["dotnet", "build", str(project), "--no-restore", "--nologo", "-v", "quiet"]):
            subprocess.run(command, check=True, capture_output=True, text=True)
        request = json.dumps({"Base": base, "Data": b64encode(data).decode("ascii")}) + "\n"
        result = subprocess.run(["dotnet", str(root / "bin/Debug/net10.0/Decode.dll")],
                                input=request, capture_output=True, text=True, check=True)
        return json.loads(result.stdout)
