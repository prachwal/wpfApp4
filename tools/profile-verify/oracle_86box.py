"""Drive a dedicated, held 86Box VM through its optional automation socket."""

import argparse
import hashlib
import json
from pathlib import Path
import re
import socket
import sys

from compare_references import indexed, positive, read_json

SCAN = dict(zip("abcdefghijklmnopqrstuvwxyz", (
    0x1e, 0x30, 0x2e, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32,
    0x31, 0x18, 0x19, 0x10, 0x13, 0x1f, 0x14, 0x16, 0x2f, 0x11, 0x2d, 0x15, 0x2c)))
SCAN.update(zip("1234567890", range(2, 12)))
SCAN.update({" ": 0x39, "/": 0x35, "\r": 0x1c})


class Client:
    def __init__(self, stream, token):
        self.stream = stream
        self.command("auth " + token)

    def command(self, command):
        self.stream.write((command + "\n").encode("ascii"))
        self.stream.flush()
        line = self.stream.readline()
        if not line:
            raise ValueError("86Box closed the automation connection.")
        reply = json.loads(line)
        if not reply.get("ok"):
            raise ValueError("86Box: " + str(reply.get("error", "command failed")))
        return reply

    def type_command(self, command):
        if not re.fullmatch(r"[A-Za-z0-9_]{1,8}(?: /[A-Za-z0-9]{1,8})*", command) or "_" in command:
            raise ValueError("Unsupported DOS command.")
        for char in command.lower() + "\r":
            code = SCAN[char]
            self.command(f"key down {code}")
            self.command(f"key up {code}")

    def screen(self):
        try:
            reply = self.command("text")
        except ValueError as error:
            if "not a text mode" in str(error):
                return ""
            raise
        return "\n".join(bytes.fromhex(row).decode("cp437") for row in reply["chars"])


def wait_screen(client, predicate, budget_ms=180000):
    for _ in range(budget_ms // 1000):
        screen = client.screen()
        if predicate(screen):
            return screen
        client.command("step 1000")
    raise ValueError("86Box guest did not reach the expected screen within the emulated time budget.")


def prompt(screen):
    return max(screen.rfind("A:\\>"), screen.rfind("C:\\>"))


def run_benchmarks(client, dhrystone, landmark_command, landmark_result, landmark_completion=None):
    accepted = set()

    def booted(screen):
        for request in ("Enter new date", "Enter new time"):
            if request.lower() in screen.lower() and request not in accepted:
                client.command("key down 28")
                client.command("key up 28")
                accepted.add(request)
        return prompt(screen) >= 0

    wait_screen(client, booted)
    client.type_command(dhrystone)
    pattern = re.compile(r"RESULT DHRY runs=(\d+) ticks=(\d+) dps=([\d.]+)")
    screen = wait_screen(client, lambda s: (m := pattern.search(s)) is not None and prompt(s) > m.end())
    match = pattern.search(screen)
    score = positive(float(match[3]))
    if int(match[2]) <= 0:
        raise ValueError("Dhrystone reported zero ticks.")
    results = [{"Name": "Dhrystone", "Result": match[0], "Score": score}]
    pattern = re.compile(landmark_result.replace("(?<score>", "(?P<score>"))
    if "score" not in pattern.groupindex:
        raise ValueError("Landmark result requires a named score group.")
    if pattern.search(screen.replace("\n", " ")):
        raise ValueError("Landmark result already on screen.")
    client.type_command(landmark_command)
    completion = re.compile(landmark_completion) if landmark_completion else None

    def complete(screen):
        match = pattern.search(screen.replace("\n", " "))
        if not match:
            return False
        if completion:
            done = completion.search(screen.replace("\n", " "))
            return done is not None and done.start() > match.end()
        return prompt(screen) > match.end()

    screen = wait_screen(client, complete).replace("\n", " ")
    match = pattern.search(screen)
    results.append({"Name": "Landmark", "Result": match[0], "Score": positive(float(match["score"]))})
    return results


def contains_path(value, path):
    if isinstance(value, dict):
        return any(contains_path(v, path) for v in value.values())
    if isinstance(value, list):
        return any(contains_path(v, path) for v in value)
    return isinstance(value, str) and Path(value).is_absolute() and Path(value).resolve() == path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, required=True, help="Local 86Box automation TCP port")
    parser.add_argument("--token-file", required=True)
    parser.add_argument("--profile", required=True)
    parser.add_argument("--report", required=True, help="Local verifier report list")
    parser.add_argument("--assets", required=True, help="Same assets JSON used by the local verifier")
    parser.add_argument("--expected-info", required=True, help="JSON object of expected 86Box info fields, including machine and cpu")
    args = parser.parse_args()
    try:
        report = indexed(read_json(args.report), "Id")[args.profile]
        assets_path = Path(args.assets).resolve()
        assets = read_json(assets_path)[args.profile]
        expected = read_json(args.expected_info)
        if not all(expected.get(key) for key in ("machine", "cpu")):
            raise ValueError("Expected info must identify machine and cpu.")
        if report["L2"] != "pass":
            raise ValueError("Local L2 must pass first.")
        bios = (assets_path.parent / assets["bios"]).resolve().read_bytes()
        video = (assets_path.parent / assets["videoRom"]).resolve().read_bytes() if assets.get("videoRom") else b""
        floppy = (assets_path.parent / assets["floppy"]).resolve()
        hashes = {"biosSha256": hashlib.sha256(bios).hexdigest().upper(),
                  "videoSha256": hashlib.sha256(video).hexdigest().upper(),
                  "floppySha256": hashlib.sha256(floppy.read_bytes()).hexdigest().upper()}
        if hashes != report["Inputs"] or not assets.get("landmarkCommand"):
            raise ValueError("Assets must match the local report and include Landmark.")
        token = Path(args.token_file).read_text(encoding="ascii").strip()
        if not re.fullmatch(r"[0-9a-fA-F]{64}", token):
            raise ValueError("Invalid 86Box automation token.")
        with socket.create_connection(("127.0.0.1", args.port), timeout=120) as sock, sock.makefile("rwb") as stream:
            client = Client(stream, token)
            if not client.command("status").get("held"):
                raise ValueError("Start a dedicated 86Box instance with --automation-hold.")
            info = client.command("info")
            if any(info.get(key) != value for key, value in expected.items()) or not contains_path(info, floppy):
                raise ValueError("86Box machine or mounted floppy does not match the declared configuration.")
            for address, data in ((0x100000 - len(bios), bios), (0xc0000, video)):
                if data:
                    if bytes.fromhex(client.command(f"memr {address} {len(data)}")["data"]) != data:
                        raise ValueError("86Box ROM bytes differ from the local verifier.")
            dhry = "DHRY2" if args.profile == "ibm-pc-5170" else "DHRY8"
            benchmarks = run_benchmarks(client, dhry, assets["landmarkCommand"],
                                        assets["landmarkResult"], assets.get("landmarkCompletion"))
            output = {key: report[key] for key in ("Id", "Board", "Cpu", "BusBits", "ClockHz", "RamKb", "Timing", "Inputs")}
            output.update(L2="pass", Benchmarks=benchmarks)
            print(json.dumps({"oracle": "86Box", "version": str(info.get("version", "unknown")),
                              "reports": [output]}, indent=2))
        return 0
    except (OSError, ValueError, KeyError, TypeError, re.error) as error:
        print(f"86Box oracle failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
