"""Controlled BASIC-F probes. Widths are output character counts, not raster widths."""

import base64
import re
import time

from material_manifest import fingerprint, write_artifact


LIST_CASES = (
    ("char-a", "10 REM A"), ("char-b", "10 REM B"),
    ("length-7", "1 REM A"), ("length-8", "1 REM AA"), ("length-9", "1 REM AAA"),
    ("length-31", "1 REM " + "A" * 25), ("length-32", "1 REM " + "A" * 26),
)
OUTPUT_CASES = (
    ("code-a", 1, 65), ("code-b", 1, 66), ("cr", 1, 13), ("lf", 1, 10), ("ff", 1, 12),
    *((f"repeat-{n}", n, 65) for n in (1, 7, 8, 9, 255, 256)),
)


def capture_controls(workspace, name, basic_hash, app_hash, version, type_line, control, screen, listings=True):
    def save(case, mode, source, command, output_probe=False):
        if output_probe:
            for attempt in range(4):
                control("printer_clear")
                type_line("CLS")
                if b"DONE" in screen():
                    continue
                type_line(command)
                control("set_speed", speed="unlimited")
                try:
                    for _ in range(80):
                        view = screen()
                        if b"DONE" in view:
                            break
                        if re.search(rb"Err [0-9]+", view):
                            break
                        time.sleep(0.25)
                    else:
                        continue
                finally:
                    control("set_speed", speed="realtime")
                if b"DONE" in view:
                    break
            else:
                text = b" ".join(re.findall(rb"[ -~]{4,}", screen()))[-400:].decode("ascii")
                raise AssertionError(f"BASIC-F did not finish {case}; screen: {text}")
        else:
            control("printer_clear")
            type_line(command)
        for _ in range(40):
            raw = base64.b64decode(control("printer_raw")["printerRaw"], validate=True)
            if raw:
                break
            time.sleep(0.25)
        if not raw:
            text = b" ".join(re.findall(rb"[ -~]{4,}", screen()))[-400:].decode("ascii")
            raise AssertionError(f"Empty {mode} capture for {case}; screen: {text}")
        if not output_probe:
            time.sleep(1)
        raw = base64.b64decode(control("printer_raw")["printerRaw"], validate=True)
        source_bytes = source.encode("ascii")
        common = dict(device="Sord M5 PT-5", revision="unknown",
                      source_sha256=fingerprint(source_bytes)["sha256"],
                      generator_version="sord-pt5-controls/1")
        prefix = f"{name}-{case}-{mode.lower()}"
        write_artifact(workspace, prefix + ".bas", source_bytes, kind="synthetic_fixture",
                       parameters={"command": command}, **common)
        sidecar = write_artifact(
            workspace, prefix + ".bin", raw, kind="emulator_capture",
            parameters={"source": source, "command": command, "mode": mode,
                        "basic_sha256": basic_hash, "app_dll_sha256": app_hash,
                        "app_version": version, "machine": "sordm5",
                        "profile": "Sord PT-5 (BASIC-F preview)"},
            limitations=["Emulator stream; physical PT-5 protocol and timing unverified."], **common)
        print(f"{mode} {case}: {len(raw)} bytes, {sidecar}", flush=True)

    # LIST emits the firmware's own graphics representation of source characters.
    for case, source in LIST_CASES if listings else ():
        type_line("NEW")
        type_line(source)
        for mode in ("PRT", "PRI"):
            save(case, mode, source + "\r\n", f'LIST "{mode}:"')

    # PRINT# sends explicit character codes. These are not requests for raster columns.
    for mode in ("PRT", "PRI"):
        type_line("NEW")
        lines = (f'10 OPEN "{mode}:" FOR OUTPUT AS#1',
                 "20 FOR I=1 TO N:PRINT#1 CHR$(A);:NEXT I",
                 "30 CLOSE#1", '40 PRINT "DONE"', "50 END")
        for line in lines:
            type_line(line)
        source = "\r\n".join(lines) + "\r\n"
        for case, count, code in OUTPUT_CASES:
            save(case, mode, source, f"N={count}:A={code}:GOTO 10", output_probe=True)
