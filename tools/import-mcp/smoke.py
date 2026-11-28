#!/usr/bin/env python3
"""Boots every emulated machine in the running app (in-app MCP) and saves one screenshot per machine.

Usage: python tools/import-mcp/smoke.py OUTPUT_DIR [seconds]
Machine ids come from docs/emulation/machine-capabilities-checklist.json. Exit code 1 if any machine fails
or shows a single-colour screen. The images are a regression reference: keep them outside the repository.
"""
import json
import sys
import time
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
URL = 'http://127.0.0.1:51923/mcp'


def control(**arguments):
    body = json.dumps({'jsonrpc': '2.0', 'id': 1, 'method': 'tools/call',
                       'params': {'name': 'emulator_control', 'arguments': arguments}}).encode()
    request = urllib.request.Request(URL, body, {'Content-Type': 'application/json'})
    with urllib.request.urlopen(request, timeout=60) as response:
        result = json.load(response)['result']
    payload = json.loads(result['content'][0]['text'])
    if result.get('isError') or payload.get('success') is False:
        raise RuntimeError(payload.get('error') or payload)
    return payload


def main():
    out = Path(sys.argv[1]).resolve()
    seconds = float(sys.argv[2]) if len(sys.argv) > 2 else 8
    if out.is_relative_to(ROOT):
        sys.exit('Katalog wyjściowy musi być poza repozytorium.')
    out.mkdir(parents=True, exist_ok=True)
    checklist = json.loads((ROOT / 'docs/emulation/machine-capabilities-checklist.json').read_text(encoding='utf-8-sig'))
    report, failed = [], False
    for machine in (m['machineId'] for m in checklist['machines']):
        try:
            control(machineId=machine, action='power_on')
            time.sleep(seconds)
            image = out / f'{machine}.png'
            state = control(machineId=machine, action='screenshot', filePath=str(image))
            control(machineId=machine, action='power_off')
            size = image.stat().st_size
            row = {'machine': machine, 'profile': state.get('selectedProfileId'), 'pngBytes': size}
        except (OSError, RuntimeError, KeyError, ValueError) as error:
            row, failed = {'machine': machine, 'error': str(error)}, True
        report.append(row)
        print(json.dumps(row, ensure_ascii=False))
    (out / 'report.json').write_text(json.dumps(report, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')
    sys.exit(1 if failed else 0)


if __name__ == '__main__':
    main()
