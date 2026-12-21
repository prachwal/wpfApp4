"""Verify BASIC-F file writes and persistence using a temporary FD-5 image."""

import argparse
import base64
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--basic', type=Path, required=True, help='local BASIC-F cartridge')
parser.add_argument('--app', type=Path, default=Path('src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe'))
args = parser.parse_args()
app = args.app.resolve()
basic = args.basic.resolve()
if not basic.is_file():
    raise SystemExit('BASIC-F cartridge not found')
with socket.socket() as probe:
    probe.bind(('127.0.0.1', 51923))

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
    request = urllib.request.Request('http://127.0.0.1:51923/mcp', json.dumps(body).encode(), headers)
    with urllib.request.urlopen(request, timeout=30) as response:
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


def call(name, **kwargs):
    result = rpc('tools/call', {'name': name, 'arguments': kwargs})
    if result.get('isError'):
        raise RuntimeError(result['content'][0]['text'])
    result = json.loads(result['content'][0]['text'])
    if result.get('success') is False:
        raise RuntimeError(result.get('reason') or result)
    return result


with tempfile.TemporaryDirectory(prefix='sord-fd5-files-') as directory:
    disk = Path(directory) / 'test.fd5'
    state_file = Path(directory) / 'state.bin'
    subprocess.run([sys.executable, 'scripts/create-sord-fd5.py', str(disk)], check=True)
    original = disk.read_bytes()
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = 0
    process = subprocess.Popen([str(app)], cwd=app.parent, startupinfo=startup)
    instance = None
    try:
        for _ in range(90):
            try:
                urllib.request.urlopen('http://127.0.0.1:51923/health', timeout=1).close()
                break
            except OSError:
                if process.poll() is not None:
                    raise RuntimeError('App exited')
                time.sleep(1)
        else:
            raise TimeoutError('MCP startup')
        rpc('initialize', {'protocolVersion': '2025-03-26', 'capabilities': {}, 'clientInfo': {'name': 'fd5-files', 'version': '1'}})
        rpc('notifications/initialized', notify=True)
        rpc('tools/list')
        call('app_get_state')
        instance = call('machines_control', action='add', type='sordm5')['instanceId']
        call('machines_control', action='open', instanceId=instance)

        def control(action, **kwargs):
            return call('emulator_control', machineId=instance, action=action, **kwargs)

        def media(action, **kwargs):
            return call('emulator_media', machineId=instance, action=action, **kwargs)

        def screen():
            control('save_state', filePath=str(state_file))
            vdp = json.loads(state_file.read_bytes())['Machine']['Vdp']
            regs = base64.b64decode(vdp['Registers'])
            vram = base64.b64decode(vdp['Vram'])
            width = 40 if regs[1] & 16 else 32
            start = (regs[2] & 15) * 1024
            return vram[start:start + width * 24]

        def type_line(line):
            for char in line:
                key = {' ': 'Space', '"': 'D2', ':': 'OemQuotes', '#': 'D3',
                       '$': 'D4', ',': 'OemComma'}.get(char, char if char.isalpha() else 'D' + char)
                if char.isalpha() or char in '"#$':
                    with ThreadPoolExecutor(max_workers=1) as pool:
                        shift = pool.submit(call, 'keyboard_send', keys='LeftShift', toElement=True, holdMs=400)
                        time.sleep(0.10)
                        call('keyboard_send', keys=key, toElement=True, holdMs=100)
                        shift.result()
                else:
                    call('keyboard_send', keys=key, toElement=True, holdMs=100)
                time.sleep(0.15)
            call('keyboard_send', keys='Enter', toElement=True, holdMs=100)
            time.sleep(1)
            result = screen()
            rows = [row for row in result.split(bytes([0])) if row]
            print(line, [row.decode('ascii', errors='replace') for row in rows[-8:]], flush=True)
            if any(row.startswith(b'Err ') for row in rows[-3:]):
                raise AssertionError(f'{line}: {rows[-3:]!r}')
            return result

        def ready():
            for _ in range(60):
                if b'Ready' in screen():
                    return
                time.sleep(0.5)
            raise AssertionError('No BASIC-F Ready prompt')

        control('power_on')
        control('stop')
        control('set_expansion', expansionId='fd-5', attached=True)
        media('cartridge_insert', filePath=str(basic))
        media('disk_insert', filePath=str(disk))
        control('set_speed', speed='unlimited')
        control('start')
        ready()
        control('set_speed', speed='realtime')
        focus = call('ui_interact', action='focus', automationId='MachineScreenBorder')
        if not focus['success']:
            raise RuntimeError(focus)
        type_line('OPEN "FX:CHANGE" FOR OUTPUT AS#1')
        type_line('PRINT#1,"FIRST"')
        type_line('CLOSE#1')
        type_line('OPEN "FX:CHANGE" FOR APPEND AS#1')
        type_line('PRINT#1,"SECOND"')
        type_line('CLOSE#1')
        media('disk_save')
        saved = Path(control('status')['disks'][0]['path'])
        assert saved.read_bytes() != original, 'Disk was not modified'
        media('disk_eject')
        control('reset')
        media('disk_insert', filePath=str(saved))
        control('set_speed', speed='unlimited')
        control('start')
        ready()
        control('set_speed', speed='realtime')
        call('ui_interact', action='focus', automationId='MachineScreenBorder')
        type_line('OPEN "FX:CHANGE" FOR INPUT AS#1')
        type_line('INPUT#1,A$')
        type_line('INPUT#1,B$')
        assert b'SECOND' in type_line('PRINT B$'), 'Persisted file did not contain SECOND'
        type_line('CLOSE#1')
        print('FD-5: changed file saved, remounted and read as SECOND', flush=True)
        try:
            control('set_expansion', expansionId='pi-5', attached=False)
        except RuntimeError:
            pass  # FD-5 requires its parallel interface.
        else:
            raise AssertionError('PI-5 detached while FD-5 was attached')
        media('disk_eject')
        control('set_expansion', expansionId='fd-5', attached=False)
        assert any(e['id'] == 'pi-5' and e['attached'] for e in control('status')['expansions'])
        control('set_expansion', expansionId='pi-5', attached=False)
        print('PI-5: FD-5 dependency protected; interface survived drive removal', flush=True)
    finally:
        try:
            if instance:
                try:
                    call('machines_control', action='remove', instanceId=instance, force=True)
                except (OSError, RuntimeError, ValueError, KeyError, IndexError):
                    pass
        finally:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
