"""Verify FDX programmed reads and writes with a temporary ROM and disk."""

import contextlib
import json
import pathlib
import socket
import subprocess
import tempfile
import time
import urllib.request

APP = pathlib.Path(__file__).resolve().parents[1] / 'src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe'
ROM = APP.parent / 'roms/mtx/fdx.rom'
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


def call(name, **args):
    result = rpc('tools/call', {'name': name, 'arguments': args})
    if result.get('isError'):
        raise RuntimeError(result['content'][0]['text'])
    value = json.loads(result['content'][0]['text'])
    if value.get('success') is False:
        raise RuntimeError(value.get('reason') or value)
    return value


@contextlib.contextmanager
def diagnostic_rom():
    # Read sector 1 into RAM, then write it to sector 2 through DRQ.
    code = bytes.fromhex(
        '3e1c d344 3e01 d342 3e80 d340 2100c0 0600 db44 e620 28fa db43 77 23 10f4 '
        'db40 e601 20fa 3e02 d342 3ea0 d340 2100c0 0600 db44 e620 28fa 7e d343 23 10f4 '
        'db40 e601 20fa 76')
    with ROM.open('xb') as file:
        file.write(code.ljust(8192, b'\x00'))
    try:
        yield
    finally:
        ROM.unlink()


def main():
    with socket.socket() as probe:
        probe.bind(('127.0.0.1', 51923))
    with tempfile.TemporaryDirectory(prefix='mtx-fdx-') as directory, diagnostic_rom():
        disk = pathlib.Path(directory) / 'diagnostic.dsk'
        data = bytearray(163840)
        data[:256] = bytes(range(256))
        disk.write_bytes(data)
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        process = subprocess.Popen([str(APP)], cwd=APP.parent, startupinfo=startup)
        instance = None
        try:
            for _ in range(60):
                try:
                    urllib.request.urlopen('http://127.0.0.1:51923/health', timeout=1).close()
                    break
                except OSError:
                    if process.poll() is not None:
                        raise RuntimeError('Application exited')
                    time.sleep(1)
            else:
                raise TimeoutError('MCP did not start')
            rpc('initialize', {'protocolVersion': '2025-03-26', 'capabilities': {},
                               'clientInfo': {'name': 'mtx-fdx-check', 'version': '1'}})
            rpc('notifications/initialized', notify=True)
            rpc('tools/list')
            call('app_get_state')
            instance = call('machines_control', action='add', type='mtx')['instanceId']
            call('machines_control', action='open', instanceId=instance)

            def control(action, **args):
                return call('emulator_control', machineId=instance, action=action, **args)

            call('emulator_media', machineId=instance, action='disk_insert', filePath=str(disk), driveIndex=0)
            control('set_expansion', expansionId='fdx', attached=True)
            control('set_speed', speed='unlimited')
            control('start')
            for attempt in range(20):
                memory = control('debug_read_memory', address='$C000', length=256)
                if (memory.get('memory', {}).get('hex', '').replace(' ', '').upper() == bytes(range(256)).hex().upper()
                        and control('status')['disks'][0]['unsavedChanges']):
                    call('emulator_media', machineId=instance, action='disk_save', driveIndex=0)
                    saved_path = pathlib.Path(control('status')['disks'][0]['path'])
                    saved = saved_path.read_bytes()
                    assert saved[256:512] == bytes(range(256)), 'Wrong target sector'
                    assert saved[:256] == bytes(range(256)), 'Source sector changed'
                    print('FDX: Z80 read and wrote sectors through DRQ; saved bytes verified', flush=True)
                    break
                time.sleep(0.5)
            else:
                print('Memory:', str(memory)[:600], flush=True)
                state_path = pathlib.Path(directory) / 'state.json'
                control('save_state', filePath=str(state_path))
                state = json.loads(state_path.read_bytes())
                print('State keys:', list(state), flush=True)
                machine = state.get('Machine', {})
                print('Machine keys:', list(machine), 'CPU:', str(machine.get('Cpu'))[:500], flush=True)
                print('Bus FDX:', str(machine.get('Bus', {}).get('Fdx'))[:600], flush=True)
                raise AssertionError('FDX programmed read did not complete')
            control('stop')
        finally:
            if instance:
                try:
                    call('machines_control', action='remove', instanceId=instance, force=True)
                except (OSError, RuntimeError):
                    pass
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()


if __name__ == '__main__':
    main()
