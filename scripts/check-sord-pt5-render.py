"""Compare candidate graphics with the current C# preview at 216 DPI."""

import argparse
from html import escape
from pathlib import Path
import struct
import subprocess
import tempfile
import zlib

from sord_pt5 import parse, pixels

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_DLL = ROOT / "src/Emulation/WpfApp4.Emu.Devices.Printers/bin/Debug/net10.0/WpfApp4.Emu.Devices.Printers.dll"

HARNESS = """
using WpfApp4.Emu.Devices.Printers;
foreach (string input in args)
{
    using var stream = File.OpenRead(input);
    using var result = PrinterInterpreter.Render(stream, new(PrinterKind.SordPt5, Dpi: 216, Strict: true));
    if (result.Pages.Count > 0) File.WriteAllBytes(input + ".png", result.Pages.Single().ToPng());
}
"""


def block(data):
    return b"\x1bK" + len(data).to_bytes(2, "little") + data


def indexed_png(data):
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError("Not PNG")
    pos, compressed, palette = 8, bytearray(), None
    while pos < len(data):
        size = struct.unpack_from(">I", data, pos)[0]
        kind, payload = data[pos+4:pos+8], data[pos+8:pos+8+size]
        if kind == b"IHDR":
            width, height, depth, color, compression, filtering, interlace = struct.unpack(">IIBBBBB", payload)
            if (depth, color, compression, filtering, interlace) != (8, 3, 0, 0, 0):
                raise ValueError("Unexpected C# PNG format")
        elif kind == b"PLTE":
            palette = payload
        elif kind == b"IDAT":
            compressed.extend(payload)
        pos += size + 12
    if palette != bytes([255, 255, 255, 0, 0, 0]):
        raise ValueError("Unexpected C# palette")
    raw = zlib.decompress(compressed)
    if len(raw) != height * (width + 1):
        raise ValueError("Unexpected C# PNG length")
    rows = []
    for y in range(height):
        start = y * (width + 1)
        if raw[start] != 0:
            raise ValueError("Unexpected C# PNG filter")
        rows.append(raw[start+1:start+1+width])
    return width, height, b"".join(rows)


def compare(source, image):
    width, height, actual = indexed_png(image)
    _, _, dots = pixels(parse(source))
    expected = bytearray(width * height)
    # C# uses 216/2160 inch margins, 36/2160 and 30/2160 inch dot pitches.
    for x, y in dots:
        left, right = (216 + x * 36 + 5) // 10, (216 + (x + 1) * 36 + 5) // 10
        top, bottom = (216 + y * 30 + 5) // 10, (216 + (y + 1) * 30 + 5) // 10
        left, right = max(0, left), min(width, right)
        if left >= right:
            continue
        for row in range(max(0, top), min(height, bottom)):
            start = row * width + left
            expected[start:start+right-left] = b"\x01" * (right - left)
    if actual != expected:
        first = next(i for i, (a, b) in enumerate(zip(actual, expected)) if a != b)
        raise AssertionError(f"C# preview differs at {(first % width, first // width)}: "
                             f"actual={actual[first]} expected={expected[first]}, "
                             f"ink={actual.count(1)}/{expected.count(1)}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dll", type=Path, default=DEFAULT_DLL, help="Built current-workspace printer assembly")
    parser.add_argument("--stream", type=Path, action="append", default=[], help="Additional graphics-only capture")
    args = parser.parse_args()
    fixtures = [block(bytes([0x80, 0x01, 0x42, 0xfe, 0x00, 0xff])),
                block(b"\x1b\r\n") + block(b"\x81") + b"\r\n" + block(b"\x55\xaa"),
                block(bytes(range(256)))]
    fixtures.extend(path.read_bytes() for path in args.stream)
    with tempfile.TemporaryDirectory(prefix="sord-pt5-compare-") as directory:
        root = Path(directory)
        project = root / "Compare.csproj"
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
                           '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
                           '</PropertyGroup><ItemGroup><Reference Include="WpfApp4.Emu.Devices.Printers">'
                           f'<HintPath>{escape(str(args.dll.resolve()))}</HintPath></Reference></ItemGroup></Project>',
                           encoding="utf-8")
        (root / "Program.cs").write_text(HARNESS, encoding="utf-8")
        config = root / "NuGet.Config"
        config.write_text("<configuration><packageSources><clear /></packageSources></configuration>", encoding="utf-8")
        paths = []
        for i, data in enumerate(fixtures):
            path = root / f"fixture-{i}.bin"
            path.write_bytes(data)
            paths.append(path)
        subprocess.run(["dotnet", "restore", str(project), "--configfile", str(config), "--nologo"], check=True)
        subprocess.run(["dotnet", "run", "--project", str(project), "--no-restore", "--", *map(str, paths)], check=True)
        for path, data in zip(paths, fixtures):
            image = Path(str(path) + ".png")
            if image.exists():
                compare(data, image.read_bytes())
            elif pixels(parse(data))[2]:
                raise AssertionError(f"C# produced no page for {path.name}")
    print(f"C# MSB preview matches {len(fixtures)} graphics streams")


if __name__ == "__main__":
    main()
