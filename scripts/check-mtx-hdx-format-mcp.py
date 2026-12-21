"""Capture FORMAT screen results on isolated local MTX copies; never modify source media."""

import argparse
from pathlib import Path
import runpy
import shutil
import socket
import subprocess
import tempfile
import time
import urllib.request

from material_manifest import fingerprint
from mtx_hdx_cpm import imd_raw
from mtx_hdx_diagnostics import archive_members, fixture_image

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--app", type=Path, default=ROOT / "src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe")
    parser.add_argument("--rom", type=Path, required=True, help="Authorized local FDX ROM")
    parser.add_argument("--disk", type=Path, required=True, help="Local Type 07 IMD or ZIP containing one IMD")
    parser.add_argument("--output", type=Path, required=True, help="New JSON screen report")
    parser.add_argument("--command", choices=("FORMAT", "FORMAT C:", "FORMAT D:"), default="FORMAT C:")
    args = parser.parse_args()
    import json

    rom = args.rom.read_bytes()
    if len(rom) != 8192:
        parser.error("FDX ROM must be 8192 bytes")
    source = args.disk.read_bytes()
    if args.disk.suffix.lower() == ".zip":
        images = [data for name, data in archive_members(args.disk).items() if name.lower().endswith(".imd")]
        if len(images) != 1:
            parser.error("Expected one IMD in ZIP")
        disk = images[0]
    else:
        disk = source
    imd_raw(disk, "memotech-type07")  # Reject incompatible images before launching.
    helpers = runpy.run_path(str(ROOT / "scripts/check-mtx-fdx-mcp.py"))
    rpc, call = helpers["rpc"], helpers["call"]
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 51923))  # Never take over an existing session.
    with tempfile.TemporaryDirectory(prefix="mtx-hdx-mcp-") as temp:
        temp = Path(temp)
        app = temp / "app"
        shutil.copytree(args.app.parent, app, ignore=shutil.ignore_patterns("roms", "publish"))
        roms = app / "roms/mtx"
        roms.mkdir(parents=True)
        for name in ("os.rom", "paged.rom"):
            shutil.copyfile(args.app.parent / "roms/mtx" / name, roms / name)
        (roms / "fdx.rom").write_bytes(rom)
        floppy = temp / "test.imd"
        floppy.write_bytes(disk)
        hard = temp / "synthetic.hdd"
        hard.write_bytes(fixture_image(4096, 256, 0xe5, 17))
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        process = subprocess.Popen([str(app / args.app.name)], cwd=app, startupinfo=startup)
        instance = None
        try:
            for _ in range(60):
                try:
                    urllib.request.urlopen("http://127.0.0.1:51923/health", timeout=1).close()
                    break
                except OSError:
                    if process.poll() is not None:
                        raise RuntimeError("Application exited")
                    time.sleep(1)
            else:
                raise TimeoutError("MCP startup")
            rpc("initialize", {"protocolVersion": "2025-03-26", "capabilities": {},
                               "clientInfo": {"name": "hdx-format-diagnostic", "version": "1"}})
            rpc("notifications/initialized", notify=True)
            rpc("tools/list")
            call("app_get_state")
            instance = call("machines_control", action="add", type="mtx")["instanceId"]
            call("machines_control", action="open", instanceId=instance)

            def control(action, **kw):
                return call("emulator_control", machineId=instance, action=action, **kw)

            def media(action, **kw):
                return call("emulator_media", machineId=instance, action=action, **kw)

            def screen():
                return control("status")["status"].get("screenText") or ""

            control("set_expansion", expansionId="fdx", attached=True)
            media("disk_configure", driveIndex=0, driveConfiguration={"eightInch": False,
                  "doubleSided": True, "doubleTrack": True, "stepRate": 0})
            media("disk_insert", driveIndex=0, filePath=str(floppy))
            media("harddisk_insert", filePath=str(hard), writeProtected=False)
            control("set_speed", speed="unlimited")
            for attempt in range(5):
                control("reset")
                control("send_text", text=chr(13) * 100 + "BB07" + chr(13))
                control("start")
                pause = booted = False
                for _ in range(60):
                    current = screen()
                    if "Bdos Err" in current:
                        break
                    if "Type CR when ready for warm boot" in current and not pause:
                        control("send_text", text="\r")
                        pause = True
                    if "type 07" in current.lower() and any(line.strip() == "A>" for line in current.splitlines()):
                        booted = True
                        break
                    time.sleep(0.5)
                if booted:
                    break
                control("stop")
            if not booted:
                raise TimeoutError("CP/M type 07 boot: " + current)
            boot_screen = current
            entered = True
            if args.command.endswith(":"):
                control("send_text", text=args.command[:-1])
                for _ in range(40):
                    current = screen()
                    if any(line.strip().upper() == "A>" + args.command[:-1] for line in current.splitlines()):
                        break
                    time.sleep(0.25)
                else:
                    raise TimeoutError("Command entry: " + current)
                control("set_speed", speed="realtime")
                call("ui_interact", action="focus", automationId="MachineScreenBorder")
                call("keyboard_send", keys="Shift+OemSemicolon", toElement=True, holdMs=70)
                time.sleep(0.5)
                current = screen()
                entered = any(line.strip().upper() == "A>" + args.command for line in current.splitlines())
                if entered:
                    control("send_text", text="\r")
                control("set_speed", speed="unlimited")
            else:
                control("send_text", text=args.command + "\r")
            if entered:
                for _ in range(40):
                    current = screen()
                    if "FORMAT" in current.upper() and current != boot_screen:
                        time.sleep(1)
                        current = screen()
                        break
                    time.sleep(0.5)
            report = {"scope": "MCP screen only; no bus-level trace or physical HDX verification",
                      "rom": fingerprint(rom), "disk": fingerprint(source),
                      "hard_disk": "synthetic 4096 x 256 bytes", "command": args.command, "submitted": entered,
                      "boot_screen": boot_screen, "format_screen": current}
            with args.output.open("x", encoding="utf-8") as output:
                json.dump(report, output, indent=2, sort_keys=True)
                output.write("\n")
            print(args.output)
            print(current)
            if not entered:
                raise RuntimeError("The requested command was not entered; see the screen report")
        finally:
            try:
                if instance:
                    try:
                        call("machines_control", action="remove", instanceId=instance, force=True)
                    except (RuntimeError, OSError, ValueError, KeyError, IndexError):
                        pass
            finally:
                process.terminate()
                try:
                    process.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()


if __name__ == "__main__":
    main()
