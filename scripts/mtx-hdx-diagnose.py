"""Inspect local MTX HDX materials and create explicitly synthetic SASI fixtures."""

import argparse
import json
from pathlib import Path, PurePosixPath
import re
import sys
import zipfile

from material_manifest import artifact_path, fingerprint, valid_name, workspace_path, write_artifact
from mtx_hdx_diagnostics import (archive_members, bios_jumps, decode_dpb, decode_dph, fixture_image,
                                 flow, intel_hex, io_candidates, memory_bytes)
from mtx_hdx_vectors import local_vectors
from mtx_hdx_cpm import DISKDEFS, LOGICAL_TRACK, cpm_files, imd_raw


def json_bytes(value):
    return (json.dumps(value, indent=2, sort_keys=True) + "\n").encode()


def report_file(workspace, name, data):
    root = workspace_path(workspace)
    directory = root / "reports"
    if not valid_name(name) or not directory.is_dir() or directory.resolve() != directory:
        raise ValueError("Initialize a regular reports directory and use a single filename")
    path = directory / name
    with path.open("xb") as output:
        output.write(data)
    return path


def extract(members, archive, workspace):
    root = workspace_path(workspace)
    names = [PurePosixPath(name).name for name in members]
    if len({name.casefold() for name in names}) != len(names):
        raise ValueError("Archive members have colliding basenames")
    for name in names:
        path = artifact_path(root, "original_dump", name)
        if path.exists() or path.with_name(name + ".json").exists():
            raise ValueError(f"Destination already exists: {name}")
    digest = fingerprint(archive.read_bytes())["sha256"]
    for (member, data), name in zip(members.items(), names):
        write_artifact(root, name, data, kind="original_dump", device="MTX FDX/HDX archive member",
                       source_sha256=digest, parameters={"archive_member": member},
                       generator_version="mtx-hdx-extract/1",
                       limitations=["Unmodified archive member; rights and historical identity not independently verified."])


def inspect(members, archive, args):
    result = {"generator": "mtx-hdx-diagnostics/1", "archive": fingerprint(archive.read_bytes()),
              "members": {name: fingerprint(data) for name, data in members.items()},
              "limitations": ["COM load address 0100h is a CP/M convention; BIOS addresses come from HEX.",
                              "DPB logical records do not establish physical SASI block size.",
                              "Byte-pattern I/O matches may be data or operands; indirect I/O needs runtime tracing."]}
    com_names = args.com_member or [name for name in ("FORMAT.COM", "FDXB.COM") if name in members]
    result["com_files"] = {}
    for name in com_names:
        if name not in members:
            raise ValueError(f"Requested COM member is missing: {name}")
        result["com_files"][name] = {"assumed_load": 0x100, "byte_candidates": io_candidates(members[name], 0x100)}
    for name in ("BIOS.ASM", "CBIOS.ASM"):
        if name in members:
            lines = members[name].decode("latin1").splitlines()
            pattern = re.compile(r"\b(SYSIZE|BIAS|CCP|BDOS|BIOS|DRVRQ|READ|WRITE|CNFG|DPBASE|ORG|SELDSK|SETTRK|SETSEC|SETDMA)\b", re.I)
            result[name] = [{"line": i, "text": line.strip()} for i, line in enumerate(lines, 1)
                            if pattern.search(line) and not line.lstrip().startswith(";")][:80]
    if args.hex_member not in members:
        if args.dpb_address is not None or args.dph_address is not None:
            raise ValueError("Requested HEX member is missing")
        return result
    memory = intel_hex(members[args.hex_member])
    tables = bios_jumps(memory)
    result["bios_hex"] = {"member": args.hex_member, "first": min(memory), "last": max(memory),
                          "loaded_bytes": len(memory), "jump_table_candidates": tables}
    if args.dph_address is not None:
        dph = decode_dph(memory, args.dph_address)
        result["dph"] = {"address": args.dph_address, "fields": dph}
        if dph["DPB"]:
            result["dph"]["dpb"] = decode_dpb(memory_bytes(memory, dph["DPB"], 15), args.tracks)
        else:
            result["dph"]["note"] = "DPB pointer is zero; runtime initialization may be required."
    if args.dpb_address is not None:
        result["dpb"] = {"address": args.dpb_address,
                         **decode_dpb(memory_bytes(memory, args.dpb_address, 15), args.tracks)}
    if args.disassemble:
        from mtx_hdx_z80 import decode_z80
        for name in com_names:
            data = members[name]
            decoded = decode_z80(data, 0x100, args.z80_dll)
            result["com_files"][name]["flow"] = flow(data, 0x100, [0x100], decoded)
        base, end = min(memory), max(memory) + 1
        data = bytes(memory.get(a, 0) for a in range(base, end))
        decoded = decode_z80(data, base, args.z80_dll)
        for i, instruction in enumerate(decoded):
            if instruction and any(base+i+j not in memory for j in range(instruction["length"])):
                decoded[i] = None
        entries = [e["target"] for table in tables for e in table["entries"] if e["target_loaded"]]
        result["bios_hex"]["flow"] = flow(data, base, entries, decoded)
    return result


def vectors():
    return {"scope": "Current local 256-byte transport convention; not verified HDX commands.",
            "cases": local_vectors()}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    scan = commands.add_parser("inspect", help="Inspect a ZIP without extracting it")
    scan.add_argument("archive", type=Path)
    scan.add_argument("workspace", type=Path)
    scan.add_argument("name")
    scan.add_argument("--hex-member", default="CBIOS.HEX")
    scan.add_argument("--com-member", action="append", help="COM member to inspect; repeat to select multiple files")
    scan.add_argument("--dpb-address", type=lambda x: int(x, 0))
    scan.add_argument("--dph-address", type=lambda x: int(x, 0))
    scan.add_argument("--tracks", type=int, help="Optional logical track capacity for DPB validation")
    scan.add_argument("--disassemble", action="store_true", help="Follow direct Z80 control flow")
    from mtx_hdx_z80 import DEFAULT_DLL
    scan.add_argument("--z80-dll", type=Path, default=DEFAULT_DLL)
    unpack = commands.add_parser("extract", help="Copy validated archive members without overwriting")
    unpack.add_argument("archive", type=Path)
    unpack.add_argument("workspace", type=Path)
    disk = commands.add_parser("extract-disk", help="Extract CP/M files and boot region from a strict IMD")
    disk.add_argument("source", type=Path, help="Local IMD or ZIP containing one IMD")
    disk.add_argument("workspace", type=Path)
    disk.add_argument("name")
    disk.add_argument("--diskdef", choices=DISKDEFS, required=True)
    fixture = commands.add_parser("fixture", help="Create a synthetic block image")
    fixture.add_argument("workspace", type=Path)
    fixture.add_argument("name")
    fixture.add_argument("--blocks", type=int, required=True)
    fixture.add_argument("--block-size", type=int, choices=(128, 256, 512), required=True)
    fixture.add_argument("--fill", type=lambda x: int(x, 0), default=0xe5)
    fixture.add_argument("--seed", type=lambda x: int(x, 0), default=0)
    vector = commands.add_parser("vectors", help="Write local-convention SASI CDB vectors")
    vector.add_argument("workspace", type=Path)
    vector.add_argument("name")
    args = parser.parse_args()
    try:
        if args.command in ("inspect", "extract"):
            members = archive_members(args.archive)
            if args.command == "extract":
                extract(members, args.archive, args.workspace)
                print(f"Extracted {len(members)} verified members")
            else:
                report = inspect(members, args.archive, args)
                if not valid_name(args.name):
                    raise ValueError("Invalid report name")
                print(report_file(args.workspace, args.name + ".json", json_bytes(report)))
        elif args.command == "extract-disk":
            if not valid_name(args.name):
                raise ValueError("Invalid output prefix")
            source = args.source.read_bytes()
            member = "uncompressed IMD"
            if args.source.suffix.lower() == ".zip":
                images = {name: data for name, data in archive_members(args.source).items()
                          if name.lower().endswith(".imd")}
                if len(images) != 1:
                    raise ValueError("Expected exactly one IMD in ZIP")
                member, image = next(iter(images.items()))
            else:
                image = source
            boot, files = cpm_files(imd_raw(image, args.diskdef), args.diskdef)
            outputs = {"boot-region.bin": boot, "boot-logical-track-00.bin": boot[:LOGICAL_TRACK],
                       "boot-logical-track-01.bin": boot[LOGICAL_TRACK:], **files}
            for name in outputs:
                path = artifact_path(args.workspace, "original_dump", args.name + "-" + name)
                if path.exists() or path.with_name(path.name + ".json").exists():
                    raise ValueError(f"Destination already exists: {path.name}")
            for name, data in outputs.items():
                write_artifact(args.workspace, args.name + "-" + name, data, kind="original_dump",
                               device="MTX CP/M disk", source_sha256=fingerprint(source)["sha256"],
                               parameters={"diskdef": args.diskdef, "member": member, "output": name},
                               generator_version="mtx-hdx-cpm/1",
                               limitations=["CP/M records retain padding; boot tracks are logical diskdef tracks."])
            print(f"Extracted {len(files)} CP/M files and boot region")
        else:
            if args.command == "fixture":
                data = fixture_image(args.blocks, args.block_size, args.fill, args.seed)
                name = args.name
                parameters = {"blocks": args.blocks, "block_size": args.block_size, "fill": args.fill, "seed": args.seed}
            else:
                data, name, parameters = json_bytes(vectors()), args.name, {"transport": "local convention"}
            print(write_artifact(args.workspace, name, data, kind="synthetic_fixture", device="MTX HDX",
                                 parameters=parameters, generator_version="mtx-hdx-fixture/1",
                                 limitations=["Synthetic diagnostic data; physical HDX geometry remains unknown."]))
    except (OSError, ValueError, KeyError, zipfile.BadZipFile) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
