"""Compare nominal FDX timing at cycle boundaries with the built C# controller."""

import argparse
from html import escape
from pathlib import Path
import subprocess
import tempfile

from mtx_fdx_timing import period_cycles, scenarios, simulate

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_DIR = ROOT / "src/Emulation/WpfApp4.Emu.Machines.Mtx/bin/Debug/net10.0"

HARNESS = """
using WpfApp4.Emu.Machines.Mtx;
using WpfApp4.Emu.Devices.Fdc;

MtxFdxController fdx = new();
void Advance(long cycles) => fdx.Advance(cycles, static _ => 0, static (_, _) => { });
string? line;
while ((line = Console.ReadLine()) is not null)
{
    string[] parts = line.Split(' ');
    switch (parts[0])
    {
        case "START":
            fdx = new();
            fdx.Insert(0, new Disk());
            fdx.Insert(1, new Disk(), new(EightInch: true));
            fdx.Out(4, 4);
            Advance(long.Parse(parts[1]));
            break;
        case "ADV": Advance(long.Parse(parts[1])); break;
        case "OUT45": fdx.Out(5, 0); break;
        case "SELECT5": fdx.Out(4, 4); break;
        case "SELECT8": fdx.Out(4, 5); break;
        case "DESELECT": fdx.Out(4, (byte)(fdx.Capture().Control & 3)); break;
        case "EJECT": fdx.Eject(fdx.Capture().Control & 3); break;
        case "INSERT": fdx.Insert(fdx.Capture().Control & 3, new Disk()); break;
        case "RESET": fdx.Reset(); break;
        case "Q": Console.WriteLine(fdx.In(4) & 0xc0); break;
        default: throw new InvalidDataException(line);
    }
}

sealed class Disk : IDiskImage
{
    public int Tracks => 40;
    public int Sides => 2;
    public int SectorsPerTrack => 16;
    public int SectorSize => 256;
    public bool IsWritable => false;
    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => new byte[256];
    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) => throw new NotSupportedException();
}
"""


def vectors():
    period = period_cycles(4_000_000, 300)
    commands, expected = [], []
    for phase in (0, 100_000, 799_996):
        for name, events in scenarios(period, phase).items():
            horizon = 5 * period
            rows = simulate(events, period, phase, horizon)
            samples = {0, int(horizon)}
            for time, _, _ in rows:
                if time.denominator != 1:
                    raise ValueError("C# comparison requires integral cycles")
                samples.update(int(time) + d for d in (-1, 0, 1) if 0 <= time + d <= horizon)
            for time, _ in events:
                samples.update(int(time) + d for d in (-1, 0, 1) if 0 <= time + d <= horizon)
            commands.append(f"START {phase}")
            prior_time, event_pos, row_pos = 0, 0, 0
            levels = {"RY5": None, "RY8": None}
            for time in sorted(samples):
                if time > prior_time:
                    commands.append(f"ADV {time - prior_time}")
                while event_pos < len(events) and events[event_pos][0] <= time:
                    at, signal = events[event_pos]
                    if at != time:
                        raise AssertionError("Missing stimulus sample")
                    commands.append(signal)
                    event_pos += 1
                while row_pos < len(rows) and rows[row_pos][0] <= time:
                    _, signal, level = rows[row_pos]
                    if signal in levels:
                        levels[signal] = level
                    row_pos += 1
                commands.append("Q")
                expected.append((name, phase, time, (levels["RY5"] << 6) | (levels["RY8"] << 7)))
                prior_time = time
    return "\n".join(commands) + "\n", expected


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assembly-dir", type=Path, default=DEFAULT_DIR, help="Built MTX output directory")
    args = parser.parse_args()
    commands, expected = vectors()
    with tempfile.TemporaryDirectory(prefix="fdx-compare-") as directory:
        root = Path(directory)
        project = root / "Compare.csproj"
        refs = []
        for name in ("WpfApp4.Emu.Machines.Mtx", "WpfApp4.Emu.Devices.Floppy",
                     "WpfApp4.Emu.Devices.WesternDigital"):
            path = args.assembly_dir.resolve() / (name + ".dll")
            if not path.is_file():
                raise FileNotFoundError(path)
            refs.append(f'<Reference Include="{name}"><HintPath>{escape(str(path))}</HintPath></Reference>')
        project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
                           '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
                           '<Nullable>enable</Nullable></PropertyGroup><ItemGroup>' + "".join(refs)
                           + '</ItemGroup></Project>', encoding="utf-8")
        (root / "Program.cs").write_text(HARNESS, encoding="utf-8")
        config = root / "NuGet.Config"
        config.write_text("<configuration><packageSources><clear /></packageSources></configuration>", encoding="utf-8")
        subprocess.run(["dotnet", "restore", str(project), "--configfile", str(config), "--nologo"], check=True)
        subprocess.run(["dotnet", "build", str(project), "--no-restore", "--nologo", "-v", "quiet"], check=True)
        result = subprocess.run(["dotnet", str(root / "bin/Debug/net10.0/Compare.dll")],
                                input=commands, capture_output=True, text=True, check=True)
        actual = [int(value) for value in result.stdout.splitlines()]
    if len(actual) != len(expected):
        raise AssertionError(f"Expected {len(expected)} samples, got {len(actual)}")
    for value, (case, phase, cycle, mask) in zip(actual, expected):
        if value != mask:
            raise AssertionError(f"{case}, phase {phase}, cycle {cycle}: C# {value:02x}, model {mask:02x}")
    print(f"C# FDX READY matches {len(expected)} cycle-boundary samples")


if __name__ == "__main__":
    main()
