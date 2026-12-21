"""Compare BASIC-F printer output through the Sord Centronics port."""

import argparse
import base64
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import socket
import struct
import subprocess
import tempfile
import time
import urllib.request
import zlib


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--basic', type=Path, required=True, help='local BASIC-F cartridge')
    parser.add_argument('--app', type=Path, default=Path('src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe'))
    args = parser.parse_args()
    with socket.socket() as probe:
        probe.bind(('127.0.0.1', 51923))
    session = None
    counter = 0

    def rpc(method, params=None, notify=False):
        nonlocal session, counter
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

    app = args.app.resolve()
    with tempfile.TemporaryDirectory(prefix='sord-pt5-') as directory:
        state_file = Path(directory) / 'state.bin'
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
            rpc('initialize', {'protocolVersion': '2025-03-26', 'capabilities': {},
                               'clientInfo': {'name': 'sord-pt5-check', 'version': '1'}})
            rpc('notifications/initialized', notify=True)
            rpc('tools/list')
            call('app_get_state')
            instance = call('machines_control', action='add', type='sordm5')['instanceId']
            call('machines_control', action='open', instanceId=instance)

            def control(action, **kwargs):
                return call('emulator_control', machineId=instance, action=action, **kwargs)

            def screen():
                control('save_state', filePath=str(state_file))
                vdp = json.loads(state_file.read_bytes())['Machine']['Vdp']
                return base64.b64decode(vdp['Vram'])

            def type_line(line):
                for char in line:
                    key = {' ': 'Space', '"': 'D2', ':': 'OemQuotes'}.get(char, char)
                    if char.isalpha() or char == '"':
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

            control('power_on')
            control('stop')
            call('emulator_media', machineId=instance, action='cartridge_insert', filePath=str(args.basic.resolve()))
            call('ui_interact', action='select_item', automationId='SordM5PrinterComboBox', value='Sord PT-5 (BASIC-F preview)')
            control('set_speed', speed='unlimited')
            control('start')
            for _ in range(60):
                if b'Ready' in screen():
                    break
                time.sleep(0.5)
            else:
                raise AssertionError('No BASIC-F Ready prompt')
            control('set_speed', speed='realtime')
            call('ui_interact', action='focus', automationId='MachineScreenBorder')
            type_line('10 REM PT5')
            outputs = []
            for mode in ('PRT', 'PRI'):
                control('printer_clear')
                type_line(f'LIST "{mode}:"')
                output = base64.b64decode(control('printer_raw')['printerRaw'])
                outputs.append(output)
                print(f'{mode}: {len(output)} bytes, {output.hex(" ")}', flush=True)
            assert outputs[0] == b'10 rem PT5\r\n'
            graphics = outputs[1]
            assert len(graphics) == 122 and graphics[-2:] == b'\r\n'
            assert all(graphics[i:i + 4] == bytes.fromhex('1b4b0800') for i in range(0, 120, 12))
            assert graphics[4:12] == bytes.fromhex('000042fe02000000')
            preview = control('printer_save', filePath=str(Path(directory) / 'pt5.png'))
            files = list(Path(directory).glob('pt5*.png'))
            assert files and all(path.stat().st_size > 100 for path in files), preview
            png = files[0].read_bytes()
            assert png.startswith(bytes.fromhex('89504e470d0a1a0a'))
            chunks, pos = [], 8
            while pos < len(png):
                length = struct.unpack_from('>I', png, pos)[0]
                if png[pos + 4:pos + 8] == b'IDAT':
                    chunks.append(png[pos + 8:pos + 8 + length])
                pos += 12 + length
            assert any(zlib.decompress(b''.join(chunks))), 'Blank PT-5 preview'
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


if __name__ == '__main__':
    main()
