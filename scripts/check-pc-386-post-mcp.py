"""Verify FreeDOS POST, MEM and BIOS services on a disposable PC 386 image copy."""

import argparse
import hashlib
import json
import os
import pathlib
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request

root = pathlib.Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--image', type=pathlib.Path, required=True,
                    help='local bootable FreeDOS FAT12/16 HDD with FREEDOS/BIN/MEM.EXE and HIMEMX.EXE')
parser.add_argument('--app', type=pathlib.Path, default=root / 'src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe')
args = parser.parse_args()
image = args.image.resolve(strict=True)
app = args.app.resolve(strict=True)
print('Input SHA256:', hashlib.sha256(image.read_bytes()).hexdigest(), flush=True)
sys.path.insert(0, str(root / 'tools/dos/lib'))
from hdd_add_tree import Fat

url = 'http://127.0.0.1:51923'
session = None
counter = 0

def rpc(method, params=None, notify=False):
    global session, counter
    counter += 1
    body = {'jsonrpc': '2.0', 'method': method}
    if not notify:
        body['id'] = counter
    if params is not None:
        body['params'] = params
    headers = {'Content-Type': 'application/json', 'Accept': 'application/json, text/event-stream'}
    if session:
        headers['Mcp-Session-Id'] = session
    with urllib.request.urlopen(urllib.request.Request(url + '/mcp', json.dumps(body).encode(), headers), timeout=30) as response:
        session = response.headers.get('Mcp-Session-Id', session)
        raw = response.read().decode()
    if not raw:
        return None
    if raw.startswith(('event:', 'data:')):
        raw = next(line[5:].strip() for line in raw.splitlines() if line.startswith('data:'))
    result = json.loads(raw)
    if 'error' in result:
        raise RuntimeError(result['error'])
    return result.get('result')

def call(name, **args):
    result = rpc('tools/call', {'name': name, 'arguments': args})
    value = json.loads(result['content'][0]['text'])
    if result.get('isError') or isinstance(value, dict) and value.get('success') is False:
        raise RuntimeError(value)
    return value

with socket.socket() as probe:
    probe.bind(('127.0.0.1', 51923))
with tempfile.TemporaryDirectory(prefix='wpf-386-pause-') as tmp:
    disk = pathlib.Path(tmp) / 'boot.img'
    shutil.copyfile(image, disk)
    fat = Fat(disk)
    nl = bytes([13, 10])
    fat.put_file(0, b'CONFIG  SYS', nl.join([b'FILES=30', b'BUFFERS=10',
        b'DEVICE=C:\\FREEDOS\\BIN\\HIMEMX.EXE',
        b'SHELL=C:\\FREEDOS\\BIN\\COMMAND.COM C:\\FREEDOS\\BIN /E:512 /P=C:\\AUTOEXEC.BAT', b'']))
    fat.put_file(0, b'AUTOEXECBAT', nl.join([b'@ECHO OFF', b'SET PATH=C:\\FREEDOS\\BIN', b'PROMPT $P$G', b'']))
    # DOS COM diagnostic for BIOS video mode, fixed-disk geometry and keyboard status.
    code = bytearray.fromhex('B4 0F CD 10 3C 03 75 00 B8 00 08 B2 80 CD 13 72 00 80 E1 3F 74 00 B4 02 CD 16')
    branches = [7, 16, 21]
    code.extend(bytes.fromhex('B4 09 BA 00 00 CD 21 B8 00 4C CD 21'))
    ok_address = len(code) - 12 + 3
    fail = len(code)
    code.extend(bytes.fromhex('B4 09 BA 00 00 CD 21 B8 01 4C CD 21'))
    fail_address = len(code) - 12 + 3
    ok_message = len(code)
    code.extend(b'BIOS 10/13/16 OK$')
    fail_message = len(code)
    code.extend(b'BIOS FAIL$')
    for pos in branches:
        code[pos] = fail - pos - 1
    for pos, address in [(ok_address, ok_message), (fail_address, fail_message)]:
        code[pos:pos+2] = (address + 0x100).to_bytes(2, 'little')
    fat.put_file(0, b'CHECK   COM', code)
    fat.save()
    del fat
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = 0
    process = subprocess.Popen([str(app)], cwd=app.parent, startupinfo=startup,
                               env=dict(os.environ, App__McpServer__Enabled='true'))
    instance = None
    try:
        for _ in range(60):
            try:
                urllib.request.urlopen(url + '/health', timeout=1).close()
                break
            except OSError:
                if process.poll() is not None:
                    raise RuntimeError('Host exited')
                time.sleep(1)
        else:
            raise TimeoutError('MCP startup')
        rpc('initialize', {'protocolVersion': '2025-03-26', 'capabilities': {},
                           'clientInfo': {'name': '386-pause-check', 'version': '1'}})
        rpc('notifications/initialized', notify=True)
        rpc('tools/list')
        assert any(m['id'] == 'pc' for m in call('app_get_state')['modules'])
        instance = call('machines_control', action='add', type='pc')['instanceId']
        call('machines_control', action='open', instanceId=instance)
        def control(action, **args):
            return call('emulator_control', machineId=instance, action=action, **args)
        def media(action, **args):
            return call('emulator_media', machineId=instance, action=action, **args)
        control('select_profile', profileId='pc386-vga')
        control('stop')
        media('harddisk_eject')
        media('harddisk_insert', filePath=str(disk), writeProtected=False)
        control('set_speed', speed='unlimited')
        control('start')
        def wait_for(predicate, seconds=180):
            deadline = time.monotonic() + seconds
            screen = ''
            while time.monotonic() < deadline:
                screen = control('status')['status'].get('screenText') or ''
                if predicate(screen):
                    return screen
                time.sleep(0.25)
            raise TimeoutError(screen[-1800:])
        screen = wait_for(lambda s: 'C:\\>' in s)
        print('BOOT:', screen[-1300:], flush=True)
        control('send_text', text='MEM > C:\\MEMTEST.TXT\r')
        wait_for(lambda s: 'MEM > C:\\MEMTEST.TXT' in s and s.rfind('C:\\>') > s.rfind('MEM > C:\\MEMTEST.TXT'))
        control('send_text', text='CHECK > C:\\BIOSTEST.TXT\r')
        wait_for(lambda s: 'CHECK > C:\\BIOSTEST.TXT' in s and s.rfind('C:\\>') > s.rfind('CHECK > C:\\BIOSTEST.TXT'))
        control('stop')
        media('harddisk_eject')
        fat = Fat(disk)
        off = fat.find(0, b'MEMTEST TXT')
        assert off is not None, 'MEM output file missing'
        cluster = int.from_bytes(fat.data[off+26:off+28], 'little')
        size = int.from_bytes(fat.data[off+28:off+32], 'little')
        result = b''.join(bytes(fat.data[fat.data_off+(c-2)*fat.cluster_bytes:fat.data_off+(c-1)*fat.cluster_bytes])
                          for c in fat.chain(cluster))[:size].decode('cp437', 'replace')
        print('MEM:', result, flush=True)
        extended = re.search(r'Extended\s*\(XMS\)\s+([\d,]+)K', result, re.I)
        assert extended and int(extended.group(1).replace(',', '')) > 0, 'No positive numeric extended/XMS value'
        off = fat.find(0, b'BIOSTESTTXT')
        assert off is not None, 'BIOS output file missing'
        cluster = int.from_bytes(fat.data[off+26:off+28], 'little')
        size = int.from_bytes(fat.data[off+28:off+32], 'little')
        result = b''.join(bytes(fat.data[fat.data_off+(c-2)*fat.cluster_bytes:fat.data_off+(c-1)*fat.cluster_bytes])
                          for c in fat.chain(cluster))[:size].decode('cp437', 'replace')
        print('BIOS:', result, flush=True)
        assert result == 'BIOS 10/13/16 OK', 'BIOS service check failed'
    finally:
        if instance:
            try:
                call('machines_control', action='remove', instanceId=instance, force=True)
            except Exception as error:
                print('Cleanup:', error, flush=True)
        process.terminate()
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
