"""Check FreeDOS 1.4 120m boot on the current 5170 build via embedded MCP."""

import argparse
import hashlib
import json
import pathlib
import shutil
import socket
import subprocess
import tempfile
import time
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parents[1]
APP = ROOT / 'src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe'
SHA256 = '03df6088be016e57a6c44275f5bb9ab0244db71de1360957fd76ba83243b6a77'
URL = 'http://127.0.0.1:51923'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--image', required=True, type=pathlib.Path,
                        help='official FreeDOS 1.4 120m/x86BOOT.img')
    parser.add_argument('--app', type=pathlib.Path, default=APP, help='current WpfApp4.exe')
    args = parser.parse_args()
    image = args.image.resolve()
    if image.stat().st_size != 1228800 or hashlib.sha256(image.read_bytes()).hexdigest() != SHA256:
        parser.error('Image does not match the official FreeDOS 1.4 120m boot image SHA256')
    app = args.app.resolve()
    if not app.is_file():
        parser.error('Build WpfApp4 first')
    with socket.socket() as probe:
        probe.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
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
        request = urllib.request.Request(URL + '/mcp', json.dumps(body).encode(), headers)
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

    def call(name, **arguments):
        result = rpc('tools/call', {'name': name, 'arguments': arguments})
        value = json.loads(result['content'][0]['text'])
        if result.get('isError') or isinstance(value, dict) and value.get('success') is False:
            raise RuntimeError(value)
        return value

    with tempfile.TemporaryDirectory(prefix='pc-at-5170-') as directory:
        copy = pathlib.Path(directory) / 'boot.img'
        shutil.copyfile(image, copy)
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        process = subprocess.Popen([str(app)], cwd=app.parent, startupinfo=startup)
        instance = None
        try:
            for _ in range(60):
                try:
                    urllib.request.urlopen(URL + '/health', timeout=1).close()
                    break
                except OSError:
                    if process.poll() is not None:
                        raise RuntimeError('WpfApp4 exited during startup')
                    time.sleep(1)
            else:
                raise TimeoutError('MCP startup')
            rpc('initialize', {'protocolVersion': '2025-03-26', 'capabilities': {},
                               'clientInfo': {'name': 'pc-at-floppy-check', 'version': '1'}})
            rpc('notifications/initialized', notify=True)
            rpc('tools/list')
            assert any(m['id'] == 'pc' for m in call('app_get_state')['modules'])
            instance = call('machines_control', action='add', type='pc')['instanceId']
            call('machines_control', action='open', instanceId=instance)

            def control(action, **arguments):
                return call('emulator_control', machineId=instance, action=action, **arguments)

            control('select_profile', profileId='pc5170-ega')
            control('stop')
            call('emulator_media', machineId=instance, action='harddisk_eject')
            if control('status')['status'].get('mountedDiskPath'):
                call('emulator_media', machineId=instance, action='disk_eject', driveIndex=0)
            call('emulator_media', machineId=instance, action='disk_insert', driveIndex=0, filePath=str(copy))
            details = control('debug_inspect', count=1)
            assert details['cpuArchitecture'] == 'Intel 80286'
            assert '5170' in details['status']['machineName']
            # The boot banner is cleared by FDCONFIG's menu. Poll at guest speed
            # so the kernel banner cannot disappear between two MCP requests.
            control('set_speed', speed='realtime')
            control('start')
            kernel = freecom = False
            deadline = time.monotonic() + 180
            last_resume = 0
            while time.monotonic() < deadline:
                screen = control('status')['status'].get('screenText') or ''
                kernel |= 'FreeDOS kernel 2043' in screen
                freecom |= 'FreeCom version 0.86' in screen
                if kernel and freecom:
                    print('PASS: 5170 / FreeDOS 1.4 1.2 MB kernel and FreeCOM; SHA256', SHA256)
                    break
                if ('RESUME' in screen.upper() or 'RREESSUUMMEE' in screen) and time.monotonic() - last_resume > 5:
                    call('ui_interact', action='focus', automationId='MachineScreenBorder')
                    call('keyboard_send', keys='F1', toElement=True, holdMs=150)
                    last_resume = time.monotonic()
                time.sleep(0.1)
            else:
                raise AssertionError(f'Boot incomplete: kernel={kernel}, FreeCOM={freecom}')
        finally:
            if instance:
                try:
                    call('machines_control', action='remove', instanceId=instance, force=True)
                except (OSError, RuntimeError) as error:
                    print('Machine cleanup:', error)
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()


if __name__ == '__main__':
    main()
