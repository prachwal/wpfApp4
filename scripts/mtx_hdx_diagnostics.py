"""Safe archive, CP/M and local SASI diagnostics for MTX HDX."""

import hashlib
import math
from pathlib import PurePosixPath, PureWindowsPath
import stat
import struct
import zipfile

from material_manifest import fingerprint

BIOS_ROLES = ("boot", "wboot", "const", "conin", "conout", "list", "punch", "reader",
              "home", "seldsk", "settrk", "setsec", "setdma", "read", "write", "listst", "sectran")
DPB_KEYS = "SPT BSH BLM EXM DSM DRM AL0 AL1 CKS OFF".split()
DPB = struct.Struct("<HBBBHHBBHH")


def unsafe_part(part):
    stem = part.split(".")[0].upper()
    reserved = stem in ("CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$") or (
        len(stem) == 4 and stem[:3] in ("COM", "LPT") and stem[3] in "123456789¹²³")
    return (part in ("", ".", "..") or part.endswith((" ", ".")) or reserved
            or any(c in '<>:"|?*' or ord(c) < 32 for c in part))


def archive_members(archive):
    """Validate all paths and sizes before reading any member."""
    entries, seen, total = [], set(), 0
    with zipfile.ZipFile(archive) as source:
        for info in source.infolist():
            name = info.filename.replace("\\", "/")
            parts = name.rstrip("/").split("/")
            mode = info.external_attr >> 16
            if (not name or info.orig_filename != info.filename or name.startswith("/") or PureWindowsPath(name).drive
                    or any(unsafe_part(p) for p in parts)
                    or stat.S_IFMT(mode) not in (0, stat.S_IFREG, stat.S_IFDIR) or info.flag_bits & 1):
                raise ValueError(f"Unsafe archive member: {info.filename}")
            key = name.rstrip("/").casefold()
            if key in seen:
                raise ValueError(f"Duplicate archive member: {name}")
            seen.add(key)
            if info.is_dir():
                continue
            total += info.file_size
            if info.file_size > 64 * 1024**2 or total > 256 * 1024**2:
                raise ValueError("Archive exceeds diagnostic size limits")
            entries.append((name, info))
        return {name: source.read(info) for name, info in sorted(entries, key=lambda x: x[0].casefold())}


def intel_hex(data):
    """Read Intel HEX records with checksums, rejecting overlap and missing EOF."""
    memory, base, eof = {}, 0, False
    # CP/M files may end with Ctrl-Z padding after a zero-length legacy terminator.
    for line in data.rstrip(b"\x1a").decode("ascii").splitlines():
        if not line.strip():
            continue
        if eof or not line.startswith(":"):
            raise ValueError("Invalid Intel HEX record after EOF or missing colon")
        try:
            record = bytes.fromhex(line[1:])
        except ValueError as error:
            raise ValueError("Invalid Intel HEX digits") from error
        if len(record) < 5 or len(record) != record[0] + 5 or sum(record) & 255:
            raise ValueError("Invalid Intel HEX length or checksum")
        count, address, kind = record[0], int.from_bytes(record[1:3], "big"), record[3]
        payload = record[4:-1]
        if kind == 0 and count == 0 and address == 0:
            eof = True
        elif kind == 0:
            for offset, value in enumerate(payload, base + address):
                if offset in memory:
                    raise ValueError("Overlapping Intel HEX data")
                memory[offset] = value
        elif kind == 1 and count == 0 and address == 0:
            eof = True
        elif kind in (2, 4) and count == 2 and address == 0:
            base = int.from_bytes(payload, "big") << (4 if kind == 2 else 16)
        elif kind in (3, 5) and count == 4 and address == 0:
            pass  # Execution-start records do not load bytes.
        else:
            raise ValueError(f"Unsupported Intel HEX record type {kind}")
    if not eof or not memory or max(memory) > 0xffff:
        raise ValueError("Expected complete 16-bit Intel HEX")
    return memory


def memory_bytes(memory, address, size):
    try:
        return bytes(memory[address + i] for i in range(size))
    except KeyError as error:
        raise ValueError(f"Unmapped address {error.args[0]:04X}") from error


def bios_jumps(memory):
    tables = []
    for address in sorted(memory):
        try:
            data = memory_bytes(memory, address, len(BIOS_ROLES) * 3)
        except ValueError:
            continue
        if all(data[i] == 0xc3 for i in range(0, len(data), 3)):
            tables.append({"address": address, "entries": [
                {"role": role, "target": int.from_bytes(data[3*i+1:3*i+3], "little"),
                 "target_loaded": int.from_bytes(data[3*i+1:3*i+3], "little") in memory}
                for i, role in enumerate(BIOS_ROLES)]})
    return tables


def decode_dph(memory, address):
    words = struct.unpack("<8H", memory_bytes(memory, address, 16))
    return dict(zip(("XLT", "scratch1", "scratch2", "scratch3", "DIRBUF", "DPB", "CSV", "ALV"), words))


def decode_dpb(data, tracks=None):
    if len(data) != DPB.size:
        raise ValueError("CP/M 2.2 DPB must contain 15 bytes")
    d = dict(zip(DPB_KEYS, DPB.unpack(data)))
    errors = []
    if not d["SPT"]:
        errors.append("SPT must be positive")
    if not 3 <= d["BSH"] <= 7:
        errors.append("BSH outside CP/M 2.2 range 3..7")
    else:
        if d["BLM"] != (1 << d["BSH"]) - 1:
            errors.append("BLM does not match BSH")
        shift = d["BSH"] - (3 if d["DSM"] < 256 else 4)
        if shift < 0 or d["EXM"] != (1 << max(0, shift)) - 1:
            errors.append("EXM does not match BSH/DSM")
        block_bytes = 128 << d["BSH"]
        directory_blocks = math.ceil((d["DRM"] + 1) * 32 / block_bytes)
        reserved = (d["AL0"] << 8) | d["AL1"]
        if directory_blocks > 16 or reserved >> (16-directory_blocks) != (1 << directory_blocks) - 1:
            errors.append("Directory allocation bits are insufficient")
        if d["DSM"] + 1 < directory_blocks:
            errors.append("Directory exceeds allocation blocks")
        d["allocation_block_bytes"] = block_bytes
        d["directory_blocks_required"] = directory_blocks
        if d["SPT"]:
            minimum = d["OFF"] * d["SPT"] * 128 + (d["DSM"] + 1) * block_bytes
            d["minimum_logical_bytes"] = minimum
            d["minimum_logical_tracks"] = math.ceil(minimum / (d["SPT"] * 128))
            if tracks is not None and (tracks <= 0 or minimum > tracks * d["SPT"] * 128):
                errors.append("DPB exceeds supplied logical track capacity")
    return {"fields": d, "errors": errors, "physical_block_bytes": "unknown"}


def io_candidates(data, base=0):
    return [{"offset": i, "address": base+i, "opcode": f"{data[i]:02X}", "port": f"{data[i+1]:02X}",
             "context": data[max(0, i-8):i+10].hex()}
            for i in range(len(data)-1) if data[i] in (0xd3, 0xdb) and data[i+1] in (0x20, 0x22, 0x24)]


def flow(data, base, entries, decoded):
    """Follow direct Z80 branches from explicit entries; keep calls and fallthrough."""
    visited, branches, io, indirect, external = set(), [], [], [], set()
    pending = list(entries)
    while pending:
        address = pending.pop()
        offset = address - base
        if address in visited or not 0 <= offset < len(data) or decoded[offset] is None:
            continue
        visited.add(address)
        ins = decoded[offset]
        length, mnemonic = ins["length"], ins["mnemonic"]
        op = data[offset]
        following = (address + length) & 0xffff
        targets = []
        if op in (0xc3, 0xcd, 0xc2, 0xca, 0xd2, 0xda, 0xe2, 0xea, 0xf2, 0xfa,
                  0xc4, 0xcc, 0xd4, 0xdc, 0xe4, 0xec, 0xf4, 0xfc) and length == 3:
            targets.append(int.from_bytes(data[offset+1:offset+3], "little"))
            if op != 0xc3:
                targets.append(following)
        elif op in (0x18, 0x20, 0x28, 0x30, 0x38, 0x10) and length == 2:
            displacement = int.from_bytes(data[offset+1:offset+2], "little", signed=True)
            targets.append((following + displacement) & 0xffff)
            if op != 0x18:
                targets.append(following)
        elif op in (0xc9, 0x76) or (op == 0xed and length == 2 and data[offset+1] in (0x45, 0x4d)):
            pass
        elif op in (0xe9,) or (op in (0xdd, 0xfd) and length >= 2 and data[offset+1] == 0xe9):
            indirect.append(address)
        else:
            targets.append(following)
            if op & 0xc7 == 0xc7:
                targets.append(op & 0x38)
        if len(targets) > 1 or (targets and targets[0] != following):
            branches.append({"address": address, "mnemonic": mnemonic, "targets": targets})
        if op in (0xd3, 0xdb) and length == 2 and data[offset+1] in (0x20, 0x22, 0x24):
            io.append({"address": address, "mnemonic": mnemonic, "port": data[offset+1]})
        elif op == 0xed and length == 2 and data[offset+1] & 0xc7 in (0x40, 0x41):
            io.append({"address": address, "mnemonic": mnemonic, "port": "C (runtime)"})
        external.update(t for t in targets if not base <= t < base + len(data) or decoded[t-base] is None)
        pending.extend(targets)
    return {"entries": entries, "reachable_instructions": len(visited),
            "branches": sorted(branches, key=lambda b: b["address"]),
            "io": sorted(io, key=lambda b: b["address"]), "indirect_jumps": sorted(indirect),
            "external_targets": sorted(external)}


def fixture_block(lba, block_size, fill, seed):
    tag = struct.pack("<I", lba)
    digest = hashlib.sha256(struct.pack("<I", seed) + tag).digest()
    return tag + digest + bytes([fill]) * (block_size - len(tag) - len(digest))


def fixture_image(blocks, block_size, fill, seed):
    if (not 1 <= blocks <= 2**21 or block_size not in (128, 256, 512)
            or not 0 <= fill <= 255 or not 0 <= seed <= 0xffffffff or blocks * block_size > 64 * 1024**2):
        raise ValueError("Invalid or oversized diagnostic image")
    return b"".join(fixture_block(i, block_size, fill, seed) for i in range(blocks))


def cdb6(opcode, lba, count, lun=0):
    if opcode not in (0x08, 0x0a) or not 0 <= lba < 2**21 or not 1 <= count <= 256 or not 0 <= lun <= 7:
        raise ValueError("Invalid READ/WRITE(6) diagnostic vector")
    return bytes([opcode, (lun << 5) | (lba >> 16), (lba >> 8) & 255, lba & 255, count & 255, 0])
