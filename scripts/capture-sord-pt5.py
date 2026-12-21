"""Capture raw BASIC-F PRT/PRI streams from an isolated current-workspace WpfApp4."""

import argparse
import base64
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import socket
import subprocess
import tempfile
import time
import urllib.request

from material_manifest import artifact_path, fingerprint, valid_name, write_artifact


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--basic", type=Path, required=True, help="Local authorized BASIC-F cartridge")
    parser.add_argument("--workspace", type=Path, required=True, help="Initialized external materials workspace")
    parser.add_argument("--name", required=True, help="New capture filename prefix")
    parser.add_argument("--controls", nargs="?", const="all", choices=("all", "output"), help="Capture controlled BASIC-F probes")
    parser.add_argument("--app", type=Path, default=Path("src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe"))
    args = parser.parse_args()
    app = args.app.resolve()
    basic = args.basic.resolve()
    try:
        if not valid_name(args.name):
            raise ValueError("Invalid capture filename prefix")
        artifact_path(args.workspace, "synthetic_fixture", args.name + "-base.bas")
        artifact_path(args.workspace, "emulator_capture", args.name + "-base-prt.bin")
        rom_hash = fingerprint(basic.read_bytes())["sha256"]
        app_hash = fingerprint(app.with_suffix(".dll").read_bytes())["sha256"]
    except (OSError, ValueError) as error:
        parser.error(str(error))
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 51923))
    session = None
    counter = 0

    def rpc(method, params=None, notify=False):
        nonlocal session, counter
        counter += 1
        body = {"jsonrpc": "2.0", "method": method}
        if not notify:
            body["id"] = counter
        if params is not None:
            body["params"] = params
        headers = {"Content-Type": "application/json", "Accept": "application/json, text/event-stream"}
        if session:
            headers["Mcp-Session-Id"] = session
        request = urllib.request.Request("http://127.0.0.1:51923/mcp", json.dumps(body).encode(), headers)
        with urllib.request.urlopen(request, timeout=30) as response:
            session = response.headers.get("Mcp-Session-Id", session)
            raw = response.read().decode()
        if not raw:
            return None
        if raw.startswith(("event:", "data:")):
            raw = next(line[5:].strip() for line in raw.splitlines() if line.startswith("data:"))
        result = json.loads(raw)
        if "error" in result:
            raise RuntimeError(result["error"])
        return result.get("result")

    def call(name, **kwargs):
        result = rpc("tools/call", {"name": name, "arguments": kwargs})
        if result.get("isError"):
            raise RuntimeError(result["content"][0]["text"])
        value = json.loads(result["content"][0]["text"])
        if value.get("success") is False:
            raise RuntimeError(value.get("reason") or value)
        return value

    with tempfile.TemporaryDirectory(prefix="sord-pt5-capture-") as directory:
        state_file = Path(directory) / "state.bin"
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        process = subprocess.Popen([str(app)], cwd=app.parent, startupinfo=startup)
        instance = None
        try:
            for _ in range(90):
                try:
                    urllib.request.urlopen("http://127.0.0.1:51923/health", timeout=1).close()
                    break
                except OSError:
                    if process.poll() is not None:
                        raise RuntimeError("App exited")
                    time.sleep(1)
            else:
                raise TimeoutError("MCP startup")
            rpc("initialize", {"protocolVersion": "2025-03-26", "capabilities": {},
                               "clientInfo": {"name": "sord-pt5-capture", "version": "1"}})
            rpc("notifications/initialized", notify=True)
            rpc("tools/list")
            state = call("app_get_state")
            instance = call("machines_control", action="add", type="sordm5")["instanceId"]
            call("machines_control", action="open", instanceId=instance)

            def control(action, **kwargs):
                return call("emulator_control", machineId=instance, action=action, **kwargs)

            def screen():
                control("save_state", filePath=str(state_file))
                vdp = json.loads(state_file.read_bytes())["Machine"]["Vdp"]
                return base64.b64decode(vdp["Vram"])

            def type_line(line):
                shifted = {'"': 'D2', '#': 'D3', '$': 'D4', '(': 'D8', ')': 'D9', '=': 'OemMinus'}
                plain = {' ': 'Space', ':': 'OemQuotes', ',': 'OemComma',
                         ';': 'OemSemicolon'}
                for char in line:
                    key = shifted.get(char, plain.get(char, char))
                    if char.isalpha() or char in shifted:
                        with ThreadPoolExecutor(max_workers=1) as pool:
                            shift = pool.submit(call, "keyboard_send", keys="LeftShift", toElement=True, holdMs=400)
                            time.sleep(0.10)
                            call("keyboard_send", keys=key, toElement=True, holdMs=100)
                            shift.result()
                    else:
                        call("keyboard_send", keys=key, toElement=True, holdMs=100)
                        time.sleep(0.15)
                call("keyboard_send", keys="Enter", toElement=True, holdMs=100)
                time.sleep(1)

            control("power_on")
            control("stop")
            call("emulator_media", machineId=instance, action="cartridge_insert", filePath=str(basic))
            call("ui_interact", action="select_item", automationId="SordM5PrinterComboBox",
                 value="Sord PT-5 (BASIC-F preview)")
            control("set_speed", speed="unlimited")
            control("start")
            for _ in range(60):
                if b"Ready" in screen():
                    break
                time.sleep(0.5)
            else:
                raise AssertionError("No BASIC-F Ready prompt")
            control("set_speed", speed="realtime")
            call("ui_interact", action="focus", automationId="MachineScreenBorder")
            if args.controls:
                from sord_pt5_cases import capture_controls
                capture_controls(args.workspace, args.name, rom_hash, app_hash, str(state.get("version", "unknown")), type_line, control, screen, listings=args.controls == "all")
                return
            # Change one source parameter at a time from the first sample.
            for case, source in (("base", "10 REM PT5"), ("char", "10 REM PT6"),
                                 ("line", "20 REM PT5")):
                type_line("NEW")
                type_line(source)
                source_bytes = (source + "\r\n").encode("ascii")
                source_hash = fingerprint(source_bytes)["sha256"]
                common = dict(device="Sord M5 PT-5", revision="unknown",
                              source_sha256=source_hash, generator_version="sord-pt5-capture/1")
                prefix = args.name + "-" + case
                write_artifact(args.workspace, prefix + ".bas", source_bytes, kind="synthetic_fixture",
                               parameters={"source": source}, **common)
                for mode in ("PRT", "PRI"):
                    control("printer_clear")
                    type_line(f'LIST "{mode}:"')
                    raw = base64.b64decode(control("printer_raw")["printerRaw"], validate=True)
                    if not raw:
                        raise AssertionError(f"Empty {mode} capture for {case}")
                    if case == "base" and mode == "PRT" and raw.lower() != b"10 rem pt5\r\n":
                        raise AssertionError("Unexpected baseline PRT listing")
                    if mode == "PRI" and not raw.startswith(b"\x1bK"):
                        raise AssertionError("Expected ESC K candidate")
                    sidecar = write_artifact(args.workspace, prefix + "-" + mode.lower() + ".bin", raw,
                                             kind="emulator_capture",
                                             parameters={"source": source, "command": f'LIST "{mode}:"',
                                                         "basic_sha256": rom_hash, "app_dll_sha256": app_hash,
                                                         "profile": "Sord PT-5 (BASIC-F preview)",
                                                         "machine": "sordm5", "app_version": str(state.get("version", "unknown"))},
                                             limitations=["Emulator stream only; physical PT-5 timing and geometry unknown."],
                                             **common)
                    print(f"{mode} {case}: {len(raw)} bytes, {sidecar}", flush=True)
        finally:
            try:
                if instance:
                    try:
                        call("machines_control", action="remove", instanceId=instance, force=True)
                    except (OSError, RuntimeError, ValueError, KeyError, IndexError):
                        pass
            finally:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()


if __name__ == "__main__":
    main()
