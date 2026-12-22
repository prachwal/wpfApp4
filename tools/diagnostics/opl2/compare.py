"""Compare native-rate YM3812 samples and timer status with an external ymfm adapter."""
import argparse
import hashlib
import random
import struct
import subprocess


def write(register, value):
    return f"w {register} {value}"


def tone(wave=0, feedback=0, connection=0):
    return [write(reg, value) for reg, value in (
        (0x01, 0x20), (0x20, 0x21), (0x23, 0x21), (0x40, 0x10), (0x43, 0),
        (0x60, 0xF2), (0x63, 0xF2), (0x80, 0x45), (0x83, 0x45),
        (0xE0, wave), (0xE3, wave), (0xC0, feedback * 2 + connection),
        (0xA0, 0x44), (0xB0, 0x32))]


def traces():
    for wave in range(4):
        yield f"wave-{wave}", tone(wave, 3) + ["s 4096", write(0xB0, 0x12), "s 1024"]
    yield "additive", tone(connection=1) + ["s 4096"]
    yield "rhythm", [write(0x20 + offset, 0x21) for offset in (16, 17, 18, 19, 20, 21)] + [
        write(0x60 + offset, 0xF4) for offset in (16, 17, 18, 19, 20, 21)] + [
        write(0xA6, 0x80), write(0xA7, 0xA0), write(0xA8, 0xC0),
        write(0xB6, 0x11), write(0xB7, 0x11), write(0xB8, 0x11), write(0xBD, 0x3F), "s 4096"]
    yield "timers", ["r", write(2, 255), write(3, 255), write(4, 3), "t 287", "r",
                     "t 1", "r", "t 863", "r", "t 1", "r", write(4, 128), "r",
                     write(4, 0x63), "t 1152", "r", write(4, 0), "r"]
    rng = random.Random(3812)
    offsets = (0, 1, 2, 3, 4, 5, 8, 9, 10, 11, 12, 13, 16, 17, 18, 19, 20, 21)
    commands = [write(1, 0x20)]
    for offset in offsets:
        for base in (0x20, 0x40, 0x60, 0x80, 0xE0):
            commands.append(write(base + offset, rng.randrange(256)))
    for channel in range(9):
        commands.extend((write(0xA0 + channel, rng.randrange(256)),
                         write(0xC0 + channel, rng.randrange(16)),
                         write(0xB0 + channel, 0x20 | rng.randrange(32))))
    commands.append("s 16000")
    for _ in range(24):
        commands.extend((write(rng.choice((1, 8, 0xBD)), rng.randrange(128)),
                         write(rng.choice(range(0xB0, 0xB9)), rng.randrange(64)),
                         write(rng.choice(offsets) + rng.choice((0x20, 0x40, 0x60, 0x80, 0xE0)),
                               rng.randrange(256)), "s 256"))
    yield "register-changes", commands
    yield "timer-reload", ["t 720", write(2, 254), write(3, 255), write(4, 3), "t 575", "r",
                           write(2, 255), write(4, 3), "t 1", "r", write(4, 0x43), "r",
                           "t 288", "r", write(4, 3), "r", "t 1152", "r", write(4, 0), "r"]
    yield "timer-b-phase", ["s 10", write(3, 255), write(4, 2), "t 431", "r", "t 1", "r"]
    yield "csm", tone()[:-1] + [write(0xB0, 0x12), write(8, 0x80), write(2, 255),
                                write(4, 1), "t 288", "s 256", write(4, 0), "s 256"]


def run(command, trace):
    result = subprocess.run(command, input="\n".join(trace) + "\n", text=True,
                            capture_output=True, check=True)
    return [(kind, int(value)) for kind, value in (line.split() for line in result.stdout.splitlines())]


def digest(values):
    return hashlib.sha256(b"".join(struct.pack("<i", value) for _, value in values)).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--reference", required=True, help="ymfm adapter executable")
    parser.add_argument("--reference-arg", action="append", default=[], help="argument to reference executable")
    parser.add_argument("--managed", required=True, help="Opl2Probe.dll built in Release")
    parser.add_argument("--strict", action="store_true", help="exit nonzero on any mismatch")
    args = parser.parse_args()
    failed = False
    for name, trace in traces():
        reference = run([args.reference, *args.reference_arg], trace)
        managed = run(["dotnet", args.managed], trace)
        if len(reference) != len(managed):
            raise RuntimeError(f"{name}: output lengths differ")
        differences = [(i, a, b) for i, (a, b) in enumerate(zip(reference, managed)) if a != b]
        failed |= bool(differences)
        print(f"{name}: {len(differences)}/{len(reference)} differ; "
              f"ymfm={digest(reference)} managed={digest(managed)}")
        if differences:
            print(f"  first: {differences[0]}")
    if args.strict and failed:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
