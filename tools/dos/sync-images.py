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


def associate_volkov_png(content: bytes) -> bytes:
    text = content.decode("ascii", errors="replace").replace("\r\n", "\n")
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
    block = ["PNG:", "\tC:\\TOOLS\\IMGVIEW.EXE !.!"]
    return ("\r\n".join(block + cleaned) + "\r\n").encode("ascii")


def associate_windows_png(content: bytes) -> bytes:
    text = content.decode("ascii", errors="replace").replace("\r\n", "\n")
    if "[Extensions]" in text:
        body = re.sub(r"(?im)^png=.*\n?", "", text)
        body = body.replace("[Extensions]\n", "[Extensions]\npng=C:\\TOOLS\\IMGVIEW.EXE ^.png\n", 1)
    else:
        body = text.rstrip("\n") + "\n\n[Extensions]\npng=C:\\TOOLS\\IMGVIEW.EXE ^.png\n"
    return body.replace("\n", "\r\n").encode("ascii")


def update_imgview_associations(fat, dry_run: bool) -> int:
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
    win_ini = find_existing_file(fat, "WINDOWS/WIN.INI")
    if win_ini is not None and find_existing_file(fat, "WINDOWS/WIN.COM"):
        old = read_fat_file(fat, *win_ini)
        new = associate_windows_png(old)
        if old != new:
            changed += 1
            if not dry_run:
                fat.put_file(*win_ini, new)
    return changed


def clean_tool_binaries(fat, dry_run: bool) -> int:
    """Removes old .EXE/.COM binaries in DEMOS/, BENCH/, TOOLS/ and root PLAYER.EXE / VIDDEMO.EXE."""
    removed = 0

    def delete_entry(off: int):
        nonlocal removed
        removed += 1
        if not dry_run:
            fat.free_file(off)
            fat.data[off] = 0xE5

    def clean_dir(cluster: int):
        for off in fat.entry_offsets(cluster):
            raw = fat.data[off:off + 11]
            if raw[0] in (0x00, 0xE5, 0x2E) or fat.data[off + 11] == 0x0F:
                continue
            attr = fat.data[off + 11]
            if attr & 0x10:
                sub = struct.unpack_from("<H", fat.data, off + 26)[0]
                clean_dir(sub)
            elif attr & 0x08 == 0:
                ext = raw[8:11].decode("ascii", errors="replace").strip().upper()
                if ext in ("EXE", "COM"):
                    delete_entry(off)

    for folder in ("DEMOS", "BENCH", "TOOLS"):
        off = fat.find(0, short_name(folder))
        if off is not None and (fat.data[off + 11] & 0x10) != 0:
            sub = struct.unpack_from("<H", fat.data, off + 26)[0]
            clean_dir(sub)

    for root_exe in ("PLAYER.EXE", "VIDDEMO.EXE"):
        off = fat.find(0, short_name(root_exe))
        if off is not None and (fat.data[off + 11] & 0x10) == 0:
            delete_entry(off)

    return removed


def sync_one_image(mod, img_path: Path, tree_files: list[tuple[str, bytes, str]], dry_run: bool, clean: bool) -> tuple[int, int, int, int, str]:
    try:
        fat = mod.Fat(img_path)
    except (Exception, SystemExit) as ex:
        return 0, 0, 0, 0, f"SKIP ({ex})"

    removed = clean_tool_binaries(fat, dry_run) if clean else 0
    added = updated = unchanged = 0
    imgview_present = False
    for rel_dos, data, src_hash in tree_files:
        if rel_dos == "TOOLS/IMGVIEW.EXE":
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
        updated += update_imgview_associations(fat, dry_run)

    if not dry_run and (removed > 0 or added > 0 or updated > 0):
        fat.save()

    return removed, added, updated, unchanged, "OK"


def main():
    parser = argparse.ArgumentParser(description="Deploy staged DOS artifacts to PC FAT HDD images.")
    parser.add_argument("--tree", type=Path, default=ROOT / "artifacts" / "dos-tree")
    parser.add_argument("--images", type=Path, nargs="+", default=[ROOT / "images"])
    parser.add_argument("--clean", action="store_true", help="Remove old tool .EXE/.COM binaries in DEMOS, BENCH, TOOLS before syncing.")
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
            removed, added, updated, unchanged, status = sync_one_image(mod, img, tree_files, args.dry_run, args.clean)
            print(f"  {img}: {status} | removed={removed} added={added} updated={updated} unchanged={unchanged}")

    print(f"Processed {total_imgs} HDD images.")


if __name__ == "__main__":
    main()
