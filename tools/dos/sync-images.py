#!/usr/bin/env python3
"""Deploys staged DOS artifacts (artifacts/dos-tree/) onto FAT12/FAT16 HDD images.

Usage:
    python tools/dos/sync-images.py --images images ../wpf-app/images [--dry-run]
"""
import argparse
import hashlib
import importlib.util
import re
import struct
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
LIB_DIR = Path(__file__).resolve().parent / "lib"

IMGVIEW_REL_PATH = "WPFAPP/TOOLS/IMGVIEW.EXE"
IMGVIEW_DOS_PATH = r"C:\WPFAPP\TOOLS\IMGVIEW.EXE"

BOOT_MARKERS = ("KERNEL.SYS", "IBMBIO.COM", "IO.SYS")

STALE_PATH_DIRS = {
    r"C:\DEMOS\VIDEO",
    r"C:\DEMOS\AUDIO",
    r"C:\DEMOS\TEST",
    r"C:\BENCH",
    r"C:\TOOLS",
}

REQUIRED_PATH_DIRS = [
    r"C:\VC",
    r"C:\WPFAPP\TOOLS",
    r"C:\WPFAPP\BENCH",
    r"C:\WPFAPP\VIDEO",
    r"C:\WPFAPP\AUDIO",
    r"C:\WPFAPP\TEST",
]


def load_fat_module():
    spec = importlib.util.spec_from_file_location("hdd_add_tree", LIB_DIR / "hdd_add_tree.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def short_name(name: str) -> bytes:
    base, _, ext = name.upper().partition(".")
    if len(base) > 8 or len(ext) > 3:
        raise ValueError(f"Name does not fit 8.3: {name}")
    return base.ljust(8).encode("ascii") + ext.ljust(3).encode("ascii")


def find_existing_file(fat, rel_path: str):
    parts = rel_path.replace("\\", "/").split("/")
    directory = 0
    for part in parts[:-1]:
        off = fat.find(directory, short_name(part))
        if off is None or (fat.data[off + 11] & 0x10) == 0:
            return None
        directory = struct.unpack_from("<H", fat.data, off + 26)[0]
    off = fat.find(directory, short_name(parts[-1]))
    if off is None or (fat.data[off + 11] & 0x10) != 0:
        return None
    return directory, short_name(parts[-1])


def read_fat_file(fat, parent: int, name_bytes: bytes) -> bytes:
    off = fat.find(parent, name_bytes)
    if off is None:
        return b""
    first, length = struct.unpack_from("<HI", fat.data, off + 26)
    content = bytearray()
    for cluster in fat.chain(first):
        start = fat.data_off + (cluster - 2) * fat.cluster_bytes
        content.extend(fat.data[start:start + fat.cluster_bytes])
    return bytes(content[:length])


def ensure_parent_dir(fat, rel_path: str) -> int:
    parts = rel_path.replace("\\", "/").split("/")[:-1]
    directory = 0
    for part in parts:
        directory = fat.mkdir(directory, short_name(part))
    return directory


def is_bootable_dos(fat) -> bool:
    return any(find_existing_file(fat, marker) is not None for marker in BOOT_MARKERS)


def extract_dir_tree(fat, dir_cluster: int, prefix: str = "") -> list[tuple[str, bytes]]:
    files: list[tuple[str, bytes]] = []
    for off in fat.entry_offsets(dir_cluster):
        b = fat.data[off]
        if b == 0:
            break
        if b == 0xE5 or fat.data[off + 11] == 0x0F:
            continue
        raw = fat.data[off:off + 11]
        if raw[0] == 0x2E:
            continue
        attr = fat.data[off + 11]
        name = raw[:8].decode("ascii", errors="replace").strip()
        ext = raw[8:11].decode("ascii", errors="replace").strip()
        fn = f"{name}.{ext}" if ext else name
        rel = f"{prefix}/{fn}" if prefix else fn
        if attr & 0x10:
            sub = struct.unpack_from("<H", fat.data, off + 26)[0]
            files.extend(extract_dir_tree(fat, sub, rel))
        elif (attr & 0x08) == 0:
            files.append((rel, read_fat_file(fat, dir_cluster, raw)))
    return files


def find_vc_donor(mod, image_roots: list[Path]) -> tuple[list[tuple[str, bytes]], Path | None]:
    for img_root in image_roots:
        if not img_root.exists():
            continue
        for img in sorted(img_root.rglob("*.img")):
            if "floppy" in img.name.lower():
                continue
            try:
                fat = mod.Fat(img)
            except (Exception, SystemExit):
                continue
            vc_com = find_existing_file(fat, "VC/VC.COM")
            if vc_com is not None:
                vc_dir, _ = vc_com
                files = extract_dir_tree(fat, vc_dir)
                if files:
                    return files, img
    return [], None


def normalize_vc_paths(text: str) -> str:
    replacements = (
        (r"(?i)C:\\DEMOS\\AUDIO\\PLAYER\.EXE", r"C:\WPFAPP\AUDIO\PLAYER.EXE"),
        (r"(?i)C:\\PLAYER\.EXE", r"C:\WPFAPP\AUDIO\PLAYER.EXE"),
        (r"(?i)C:\\TOOLS\\IMGVIEW\.EXE", IMGVIEW_DOS_PATH),
        (r"(?i)C:\\DEMOS\\VIDEO\\VIDDEMO\.EXE", r"C:\WPFAPP\VIDEO\VIDDEMO.EXE"),
        (r"(?i)C:\\VIDDEMO\.EXE", r"C:\WPFAPP\VIDEO\VIDDEMO.EXE"),
    )
    for pattern, repl in replacements:
        text = re.sub(pattern, lambda _m, r=repl: r, text)
    return text


def associate_volkov_png(content: bytes) -> bytes:
    text = normalize_vc_paths(content.decode("ascii", errors="replace").replace("\r\n", "\n"))
    lines = [line for line in text.split("\n") if line]
    cleaned = []
    skip = False
    for line in lines:
        if line.upper().startswith("PNG:"):
            skip = True
            continue
        if skip:
            if line.startswith((" ", "\t")):
                continue
            skip = False
        cleaned.append(line)
    block = ["PNG:", f"\t{IMGVIEW_DOS_PATH} !.!"]
    return ("\r\n".join(block + cleaned) + "\r\n").encode("ascii")


def associate_windows_png(content: bytes) -> bytes:
    text = content.decode("ascii", errors="replace").replace("\r\n", "\n")
    if "[Extensions]" in text:
        body = re.sub(r"(?im)^png=.*\n?", "", text)
        body = body.replace("[Extensions]\n", f"[Extensions]\npng={IMGVIEW_DOS_PATH} ^.png\n", 1)
    else:
        body = text.rstrip("\n") + f"\n\n[Extensions]\npng={IMGVIEW_DOS_PATH} ^.png\n"
    return body.replace("\n", "\r\n").encode("ascii")


def update_imgview_associations(fat, dry_run: bool, simulated_vc: dict[str, bytes] | None = None) -> int:
    changed = 0
    commander = find_existing_file(fat, "VC/VC.COM")
    if commander is not None:
        vc_dir, _ = commander
        for filename in ("VC.EXT", "VCVIEW.EXT"):
            sname = short_name(filename)
            dirs = (vc_dir, 0) if find_existing_file(fat, filename) else (vc_dir,)
            for d in dirs:
                old = read_fat_file(fat, d, sname)
                new = associate_volkov_png(old)
                if old != new:
                    changed += 1
                    if not dry_run:
                        fat.put_file(d, sname, new)
    elif dry_run and simulated_vc:
        for filename in ("VC.EXT", "VCVIEW.EXT"):
            old = simulated_vc.get(filename, b"")
            new = associate_volkov_png(old)
            if old != new:
                changed += 1
    win_ini = find_existing_file(fat, "WINDOWS/WIN.INI")
    if win_ini is not None and find_existing_file(fat, "WINDOWS/WIN.COM"):
        old = read_fat_file(fat, *win_ini)
        new = associate_windows_png(old)
        if old != new:
            changed += 1
            if not dry_run:
                fat.put_file(*win_ini, new)
    return changed


def clean_tool_binaries(fat, dry_run: bool, will_have_vc: bool = False) -> int:
    """Removes obsolete DEMOS/BENCH/TOOLS trees, old .EXE/.COM/.BAT binaries in WPFAPP, and root strays."""
    removed = 0

    def delete_entry(off: int):
        nonlocal removed
        removed += 1
        if not dry_run:
            fat.free_file(off)
            fat.data[off] = 0xE5

    def clean_dir(cluster: int, delete_all: bool = False) -> bool:
        has_remaining = False
        for off in fat.entry_offsets(cluster):
            b = fat.data[off]
            if b == 0:
                break
            if b == 0xE5 or fat.data[off + 11] == 0x0F:
                continue
            raw = fat.data[off:off + 11]
            if raw[0] == 0x2E:
                continue
            attr = fat.data[off + 11]
            if attr & 0x10:
                sub = struct.unpack_from("<H", fat.data, off + 26)[0]
                is_empty = clean_dir(sub, delete_all=delete_all) if sub >= 2 else True
                if delete_all or is_empty:
                    delete_entry(off)
                else:
                    has_remaining = True
            elif (attr & 0x08) == 0:
                ext = raw[8:11].decode("ascii", errors="replace").strip().upper()
                if delete_all or ext in ("EXE", "COM", "BAT"):
                    delete_entry(off)
                else:
                    has_remaining = True
            else:
                if delete_all:
                    delete_entry(off)
                else:
                    has_remaining = True
        return not has_remaining

    for folder in ("DEMOS", "BENCH", "TOOLS"):
        off = fat.find(0, short_name(folder))
        if off is not None and (fat.data[off + 11] & 0x10) != 0:
            sub = struct.unpack_from("<H", fat.data, off + 26)[0]
            if sub >= 2:
                clean_dir(sub, delete_all=True)
            delete_entry(off)

    wpfapp_off = fat.find(0, short_name("WPFAPP"))
    if wpfapp_off is not None and (fat.data[wpfapp_off + 11] & 0x10) != 0:
        sub = struct.unpack_from("<H", fat.data, wpfapp_off + 26)[0]
        if sub >= 2:
            clean_dir(sub, delete_all=False)

    root_strays = ["PLAYER.EXE", "VIDDEMO.EXE"]
    if will_have_vc or find_existing_file(fat, "VC/VC.COM") is not None:
        root_strays.extend(["VC.EXT", "VCVIEW.EXT"])
    for root_file in root_strays:
        off = fat.find(0, short_name(root_file))
        if off is not None and (fat.data[off + 11] & 0x10) == 0:
            delete_entry(off)

    return removed


def _clean_path_segments(rhs: str, inject_required: bool) -> str:
    kept: list[str] = []
    seen: set[str] = set()
    for raw_seg in rhs.split(";"):
        seg = raw_seg.strip()
        if not seg:
            continue
        norm = seg.rstrip("\\").upper()
        if norm in STALE_PATH_DIRS:
            continue
        if norm == "%PATH%":
            kept.append(seg)
            continue
        if norm not in seen:
            seen.add(norm)
            kept.append(seg)
    if inject_required:
        for req in REQUIRED_PATH_DIRS:
            req_norm = req.upper()
            if req_norm not in seen:
                seen.add(req_norm)
                kept.append(req)
    return ";".join(kept)


def normalize_autoexec(content: bytes, is_386: bool, fat) -> bytes:
    text = content.decode("ascii", errors="replace").rstrip("\x1a")
    text = text.replace("\r\n", "\n").replace("\r", "\n")
    lines = text.split("\n")
    while lines and not lines[-1]:
        lines.pop()

    path_eq_re = re.compile(r"^(\s*(?:@\s*)?(?:SET\s+)?PATH\s*=\s*)(.*)$", re.IGNORECASE)
    path_sp_re = re.compile(r"^(\s*(?:@\s*)?PATH\s+)(.*)$", re.IGNORECASE)
    blaster_re = re.compile(r"^\s*(?:@\s*)?(?:SET\s+)?BLASTER\s*=", re.IGNORECASE)

    has_blaster = any(blaster_re.match(line) for line in lines)
    has_non_pct_path = any(
        (m := (path_eq_re.match(line) or path_sp_re.match(line))) and "%PATH%" not in m.group(2).upper()
        for line in lines
    )

    out_lines: list[str] = []
    injected_required = False
    path_line_idx: int | None = None

    for line in lines:
        m = path_eq_re.match(line) or path_sp_re.match(line)
        if m:
            prefix, rhs = m.group(1), m.group(2)
            should_inject = not injected_required and (not has_non_pct_path or "%PATH%" not in rhs.upper())
            if should_inject:
                injected_required = True
            new_rhs = _clean_path_segments(rhs, should_inject)
            out_lines.append(f"{prefix}{new_rhs}")
            if path_line_idx is None:
                path_line_idx = len(out_lines) - 1
        else:
            out_lines.append(line)

    if not injected_required:
        base_dirs: list[str] = []
        for candidate, dos_dir in (("DOS", r"C:\DOS"), ("FREEDOS/BIN", r"C:\FREEDOS\BIN"), ("GAMES", r"C:\GAMES"), ("WINDOWS", r"C:\WINDOWS")):
            parts = candidate.split("/")
            cur = 0
            ok = True
            for part in parts:
                off = fat.find(cur, short_name(part))
                if off is None or (fat.data[off + 11] & 0x10) == 0:
                    ok = False
                    break
                cur = struct.unpack_from("<H", fat.data, off + 26)[0]
            if ok:
                base_dirs.append(dos_dir)
        new_path_line = "SET PATH=" + _clean_path_segments(";".join(base_dirs), True)
        insert_at = 1 if out_lines and out_lines[0].strip().upper().startswith("@ECHO") else 0
        out_lines.insert(insert_at, new_path_line)
        path_line_idx = insert_at

    if is_386 and not has_blaster:
        insert_at = (path_line_idx + 1) if path_line_idx is not None else len(out_lines)
        out_lines.insert(insert_at, "SET BLASTER=A220 I5 D1 T3")

    if not out_lines:
        return b""
    return ("\r\n".join(out_lines) + "\r\n").encode("ascii")


def normalize_config_sys(content: bytes, is_xt_non_freedos: bool) -> bytes:
    text = content.decode("ascii", errors="replace").rstrip("\x1a")
    text = text.replace("\r\n", "\n").replace("\r", "\n")
    lines = text.split("\n")
    while lines and not lines[-1]:
        lines.pop()

    min_files = 20 if is_xt_non_freedos else 30
    min_buffers = 8

    files_re = re.compile(r"^(\s*(?:!|\d+\?)?\s*)(FILES(?:HIGH)?)\s*=\s*(\d+)(.*)$", re.IGNORECASE)
    buffers_re = re.compile(r"^(\s*(?:!|\d+\?)?\s*)(BUFFERS(?:HIGH)?)\s*=\s*(\d+)(.*)$", re.IGNORECASE)
    lastdrive_re = re.compile(r"^(\s*(?:!|\d+\?)?\s*)(LASTDRIVE(?:HIGH)?)\s*=\s*([A-Za-z])(.*)$", re.IGNORECASE)

    has_files = False
    has_buffers = False
    has_lastdrive = False
    out_lines: list[str] = []

    for line in lines:
        stripped = line.lstrip()
        if stripped.startswith(";") or stripped.upper().startswith("REM ") or stripped.upper() == "REM":
            out_lines.append(line)
            continue

        if m := files_re.match(line):
            has_files = True
            val = int(m.group(3))
            if val < min_files:
                out_lines.append(f"{m.group(1)}{m.group(2).upper()}=30{m.group(4)}")
            else:
                out_lines.append(line)
        elif m := buffers_re.match(line):
            has_buffers = True
            val = int(m.group(3))
            if val < min_buffers:
                out_lines.append(f"{m.group(1)}{m.group(2).upper()}=10{m.group(4)}")
            else:
                out_lines.append(line)
        elif m := lastdrive_re.match(line):
            has_lastdrive = True
            drv = m.group(3).upper()
            if drv < "E":
                out_lines.append(f"{m.group(1)}{m.group(2).upper()}=E{m.group(4)}")
            else:
                out_lines.append(line)
        else:
            out_lines.append(line)

    if not has_files:
        out_lines.append("FILES=30")
    if not has_buffers:
        out_lines.append("BUFFERS=10")
    if not has_lastdrive:
        out_lines.append("LASTDRIVE=E")

    if not out_lines:
        return b""
    return ("\r\n".join(out_lines) + "\r\n").encode("ascii")


def sync_one_image(
    mod,
    img_path: Path,
    tree_files: list[tuple[str, bytes, str]],
    vc_files: list[tuple[str, bytes]],
    dry_run: bool,
    clean: bool,
) -> tuple[int, int, int, int, str]:
    try:
        fat = mod.Fat(img_path)
    except (Exception, SystemExit) as ex:
        return 0, 0, 0, 0, f"SKIP ({ex})"

    bootable = is_bootable_dos(fat)
    will_have_vc = bool(bootable and vc_files)
    removed = clean_tool_binaries(fat, dry_run, will_have_vc=will_have_vc) if clean else 0
    added = updated = unchanged = 0

    simulated_vc: dict[str, bytes] | None = None
    if will_have_vc and find_existing_file(fat, "VC/VC.COM") is None:
        simulated_vc = {}
        for rel_vc, vc_data in vc_files:
            rel_dos = f"VC/{rel_vc}"
            simulated_vc[rel_vc] = vc_data
            found_vc = find_existing_file(fat, rel_dos)
            if found_vc is None:
                added += 1
                if not dry_run:
                    parent = ensure_parent_dir(fat, rel_dos)
                    fat.put_file(parent, short_name(rel_dos.split("/")[-1]), vc_data)
            else:
                existing = read_fat_file(fat, *found_vc)
                if existing == vc_data:
                    unchanged += 1
                else:
                    updated += 1
                    if not dry_run:
                        fat.put_file(found_vc[0], found_vc[1], vc_data)

    imgview_present = False
    for rel_dos, data, src_hash in tree_files:
        if rel_dos == IMGVIEW_REL_PATH:
            imgview_present = True
        found = find_existing_file(fat, rel_dos)
        if found is None:
            added += 1
            if not dry_run:
                parent = ensure_parent_dir(fat, rel_dos)
                fat.put_file(parent, short_name(rel_dos.split("/")[-1]), data)
        else:
            existing = read_fat_file(fat, *found)
            if hashlib.sha256(existing).hexdigest() == src_hash:
                unchanged += 1
            else:
                updated += 1
                if not dry_run:
                    fat.put_file(found[0], found[1], data)

    if imgview_present:
        updated += update_imgview_associations(fat, dry_run, simulated_vc=simulated_vc)

    if bootable:
        img_str = str(img_path).lower()
        is_386 = "386" in img_str
        is_freedos = find_existing_file(fat, "KERNEL.SYS") is not None or "freedos" in img_path.name.lower()
        is_xt = (
            any(tok in img_str for tok in ("8088", "8086", "5150", "xt"))
            and "286" not in img_str
            and "386" not in img_str
            and "5170" not in img_str
        )
        is_xt_non_freedos = is_xt and not is_freedos

        autoexec = find_existing_file(fat, "AUTOEXEC.BAT")
        if autoexec is not None:
            old_bat = read_fat_file(fat, *autoexec)
            new_bat = normalize_autoexec(old_bat, is_386, fat)
            if old_bat != new_bat:
                updated += 1
                if not dry_run:
                    fat.put_file(*autoexec, new_bat)

        config_sys = find_existing_file(fat, "CONFIG.SYS")
        if config_sys is not None:
            old_cfg = read_fat_file(fat, *config_sys)
            new_cfg = normalize_config_sys(old_cfg, is_xt_non_freedos)
            if old_cfg != new_cfg:
                updated += 1
                if not dry_run:
                    fat.put_file(*config_sys, new_cfg)

    if not dry_run and (removed > 0 or added > 0 or updated > 0):
        fat.save()

    return removed, added, updated, unchanged, "OK"


def main():
    parser = argparse.ArgumentParser(description="Deploy staged DOS artifacts to PC FAT HDD images.")
    parser.add_argument("--tree", type=Path, default=ROOT / "artifacts" / "dos-tree")
    parser.add_argument("--images", type=Path, nargs="+", default=[ROOT / "images"])
    parser.add_argument("--clean", action="store_true", help="Remove obsolete DEMOS/BENCH/TOOLS folders, old .EXE/.COM/.BAT binaries in WPFAPP, and root strays before syncing.")
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()

    if not args.tree.is_dir():
        sys.exit(f"Missing artifact tree: {args.tree}. Run tools/dos/build-all.sh in WSL first.")

    mod = load_fat_module()
    tree_files = []
    for p in sorted(args.tree.rglob("*")):
        if p.is_file():
            rel_dos = p.relative_to(args.tree).as_posix().upper()
            data = p.read_bytes()
            tree_files.append((rel_dos, data, hashlib.sha256(data).hexdigest()))

    vc_files, vc_donor = find_vc_donor(mod, args.images)
    if vc_donor is not None:
        print(f"Loaded {len(vc_files)} VC/ files from donor {vc_donor}")
    else:
        print("WARN: no donor image with VC/VC.COM found; VC/ sync skipped")

    print(f"Loaded {len(tree_files)} artifacts from {args.tree} (clean={args.clean}, dry_run={args.dry_run})")

    total_imgs = 0
    for img_root in args.images:
        if not img_root.exists():
            print(f"WARN: images root not found: {img_root}")
            continue
        for img in sorted(img_root.rglob("*.img")):
            if "floppy" in img.name.lower():
                print(f"  {img}: SKIP (floppy)")
                continue
            total_imgs += 1
            removed, added, updated, unchanged, status = sync_one_image(mod, img, tree_files, vc_files, args.dry_run, args.clean)
            print(f"  {img}: {status} | removed={removed} added={added} updated={updated} unchanged={unchanged}")

    print(f"Processed {total_imgs} HDD images.")


if __name__ == "__main__":
    main()
