"""Check a local DOS floppy on the current 5170 build via embedded MCP."""

import argparse
import hashlib
import json
import os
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
PC_DOS_330_SHA256 = '402efc0f1a4895215cdfdbf851ec678a539a6a929a9c729c43b433970536b432'
URL = 'http://127.0.0.1:51923'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--image', required=True, type=pathlib.Path,
                        help='local boot floppy for the selected system')
    parser.add_argument('--system', choices=('freedos-1.4', 'pc-dos-3.30'), default='freedos-1.4')
    parser.add_argument('--verify-write', action='store_true', help='write and read a file on the temporary copy, then remount')
    parser.add_argument('--app', type=pathlib.Path, default=APP, help='current WpfApp4.exe')
    args = parser.parse_args()
    if args.verify_write and args.system != 'pc-dos-3.30':
        parser.error('--verify-write currently requires pc-dos-3.30')
    image = args.image.resolve()
    size, expected_hash = (1228800, SHA256) if args.system == 'freedos-1.4' else (368640, PC_DOS_330_SHA256)
    if image.stat().st_size != size or hashlib.sha256(image.read_bytes()).hexdigest() != expected_hash:
        parser.error('Image size or SHA256 does not match the selected boot floppy')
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
        env = dict(os.environ, App__McpServer__Enabled='true')
        process = subprocess.Popen([str(app)], cwd=app.parent, startupinfo=startup, env=env)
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
            if args.verify_write:
                control('set_expansion', expansionId='drive-a-write', attached=True)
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
            if args.system == 'pc-dos-3.30':
                def wait_screen(marker, seconds=180):
                    deadline = time.monotonic() + seconds
                    while time.monotonic() < deadline:
                        screen = control('status')['status'].get('screenText') or ''
                        if marker in screen:
                            return screen
                        if 'Enter new date' in screen or 'Enter new time' in screen:
                            control('send_text', text='\r')
                            time.sleep(1)
                        time.sleep(0.1)
                    raise TimeoutError(f'No {marker!r}: {screen[-500:]!r}')

                def command(text, result=None):
                    control('send_text', text=text + '\r')
                    deadline = time.monotonic() + 180
                    while time.monotonic() < deadline:
                        screen = control('status')['status'].get('screenText') or ''
                        start = screen.rfind('A>' + text)
                        end = screen.rfind('A>')
                        if start >= 0 and end > start and (result is None or result in screen[start:end]):
                            return screen
                        time.sleep(0.1)
                    raise TimeoutError(f'Command {text!r}: {screen[-500:]!r}')

                wait_screen('A>')
                control('set_speed', speed='unlimited')
                command('VER', '3.30')
                print('PASS: 5170 / PC DOS 3.30 VER; SHA256', expected_hash)
                if args.verify_write:
                    command('ECHO AT32-PERSIST>A:AT32.TXT')
                    command('TYPE A:AT32.TXT', '\nAT32-PERSIST')
                    control('stop')
                    call('emulator_media', machineId=instance, action='disk_eject', driveIndex=0)
                    call('emulator_media', machineId=instance, action='disk_insert', driveIndex=0, filePath=str(copy))
                    control('reset')
                    control('start')
                    wait_screen('A>')
                    command('TYPE A:AT32.TXT', '\nAT32-PERSIST')
                    print('PASS: PC DOS write and remount')
                return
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
