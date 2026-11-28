#!/usr/bin/env python3
"""Refreshes roms/manifest.json (names, sizes, checksums, sources; never contents) from the local roms/ folder.

Usage: python scripts/rom-inventory.py [other-manifest.json ...]
Existing entries are kept (a file may be missing on this machine). A "source" is taken from the current
manifest, then from any manifest passed as an argument whose SHA-256 matches; otherwise it stays empty.
"""
import hashlib
import json
import sys
import zlib
from pathlib import Path

ROMS = Path(__file__).resolve().parents[1] / 'roms'
MANIFEST = ROMS / 'manifest.json'
NOT_BINARY = {'.json', '.md', '.txt'}


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig')) if path.exists() else []


entries = {e['file']: e for e in read(MANIFEST)}
sources = {e['sha256'].upper(): e['source']
           for other in sys.argv[1:] for e in read(Path(other)) if e.get('sha256') and e.get('source')}
changed = []
for path in sorted(ROMS.rglob('*')):
    if not path.is_file() or path.suffix.lower() in NOT_BINARY or 'LICENSE' in path.name.upper():
        continue
    data = path.read_bytes()
    file = path.relative_to(ROMS).as_posix()
    digest = hashlib.sha256(data).hexdigest().upper()
    old = entries.get(file)
    if old and old['sha256'].upper() != digest:
        changed.append(file)
    keep_source = old.get('source', '') if old and old['sha256'].upper() == digest else ''
    entries[file] = {
        'name': old['name'] if old else path.stem,
        'file': file,
        'size': len(data),
        'sha256': digest,
        'crc32': f'{zlib.crc32(data):08X}',
        'source': keep_source or sources.get(digest, ''),
    }

ordered = [entries[key] for key in sorted(entries)]
MANIFEST.write_text(json.dumps(ordered, indent=2, ensure_ascii=False) + '\n', encoding='utf-8', newline='\n')
print(f'{len(ordered)} entries, {sum(1 for e in ordered if not e["source"])} without a source')
for file in changed:
    print(f'CHECKSUM CHANGED: {file}')
