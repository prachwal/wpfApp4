"""Build cmdcycles SCREEN 5–7 variants from an upstream source checkout."""

import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile


def prepare(source, destination, screen):
    if screen not in (5, 6, 7):
        raise ValueError("screen must be 5, 6 or 7")
    shutil.copytree(source / "src", destination / "src")
    main = destination / "src/main.c"
    contents = main.read_bytes()
    contents, count = re.subn(rb"(?m)^#define SCREEN_MODE\s+8\b", f"#define SCREEN_MODE         {screen}".encode(), contents)
    if count != 1:
        raise ValueError("expected one upstream SCREEN_MODE definition set to 8")
    main.write_bytes(contents)
    (destination / "out").mkdir()


def build(source, output, screen, sdcc_bin):
    env = os.environ.copy()
    if sdcc_bin:
        env["PATH"] = str(sdcc_bin.resolve()) + os.pathsep + env["PATH"]
    def tool(name):
        path = shutil.which(name, path=env["PATH"])
        if not path:
            raise FileNotFoundError(f"missing tool: {name}")
        return path
    with tempfile.TemporaryDirectory() as temporary:
        work = Path(temporary)
        prepare(source, work, screen)
        for name in ("dos_crt", "vdp", "bioshelper", "cycle-test.z80", "histogram", "iowait"):
            subprocess.run([tool("sdasz80"), "-o", "-s", "-p", "-g", "-w", f"out/{name}.rel", f"src/{name}.s"], cwd=work, env=env, check=True)
        subprocess.run([tool("sdcc"), "--code-loc", "0x0180", "--data-loc", "0", "-mz80", "--no-std-crt0", "--opt-code-speed",
                        *(f"out/{name}.rel" for name in ("dos_crt", "vdp", "bioshelper", "cycle-test.z80", "histogram", "iowait")),
                        "src/main.c", "-o", "out/cmdcycle.ihx"], cwd=work, env=env, check=True)
        subprocess.run([tool("makebin"), "-s", "65535", "-p", "-o", "0x100", "out/cmdcycle.ihx", "out/cmdcycle.com"], cwd=work, env=env, check=True)
        output.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(work / "out/cmdcycle.com", output / f"CYCLE{screen}.COM")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="upstream cmdcycles checkout")
    parser.add_argument("output", type=Path, help="directory for MSX-DOS executables")
    parser.add_argument("--sdcc-bin", type=Path, help="directory containing sdcc, sdasz80 and makebin")
    args = parser.parse_args()
    for screen in (5, 6, 7):
        build(args.source.resolve(), args.output.resolve(), screen, args.sdcc_bin)


if __name__ == "__main__":
    main()
