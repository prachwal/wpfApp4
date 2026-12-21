"""Check both Sord joystick directions through the built app's MCP."""

import hashlib
import json
import pathlib
import socket
import subprocess
import tempfile
import time
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parents[1]
APP = ROOT / 'src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe'
BIOS = APP.parent / 'roms/sordm5/bios.rom'
URL = 'http://127.0.0.1:51923/mcp'
BIOS_SHA1 = 'ac042c4ae8272ad6abe09ae83492ef9a0026d0b2'


def main():
    if hashlib.sha1(BIOS.read_bytes()).hexdigest() != BIOS_SHA1:
        raise RuntimeError('Expected the Sord M5 monitor listed by MAME')
    with socket.socket() as probe:
        probe.bind(('127.0.0.1', 51923))  # Do not disturb an existing app.

    session = None
    counter = 0

    def rpc(method, params=None, notification=False):
        nonlocal session, counter
        counter += 1
        body = {'jsonrpc': '2.0', 'method': method}
        if not notification:
            body['id'] = counter
        if params is not None:
            body['params'] = params
        headers = {'Content-Type': 'application/json', 'Accept': 'application/json, text/event-stream'}
        if session:
            headers['Mcp-Session-Id'] = session
        request = urllib.request.Request(URL, json.dumps(body).encode(), headers)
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
        if result.get('isError'):
            raise RuntimeError(result['content'][0]['text'])
        return json.loads(result['content'][0]['text'])

    with tempfile.TemporaryDirectory(prefix='sord-joystick-') as directory:
        cart = pathlib.Path(directory) / 'diagnostic.rom'
        # Header points to 2005h. Copy both joystick port aliases to RAM.
        program = bytes.fromhex('db37 320070 db3f 320170 18f4')
        image = bytearray(7168)
        image[:5] = bytes.fromhex('002e00 0520')
        image[5:5 + len(program)] = program
        cart.write_bytes(image)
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
                               'clientInfo': {'name': 'sord-check', 'version': '1'}})
            rpc('notifications/initialized', notification=True)
            rpc('tools/list')
            call('app_get_state')
            instance = call('machines_control', action='add', type='sordm5')['instanceId']
            call('machines_control', action='open', instanceId=instance)

            def control(action, **arguments):
                return call('emulator_control', machineId=instance, action=action, **arguments)

            control('set_joystick', port=1, buttons=['right', 'up'])
            control('set_joystick', port=2, buttons=['left', 'down'])
            call('emulator_media', machineId=instance, action='cartridge_insert', filePath=str(cart))
            control('set_speed', speed='unlimited')
            control('start')
            for _ in range(30):
                memory = control('debug_read_memory', address='$7000', length=2)
                if memory.get('memory', {}).get('hex', '').replace(' ', '') == 'C3C3':
                    print('Joystick: 37h and 3Fh read C3h')
                    break
                time.sleep(0.5)
            else:
                raise AssertionError('Joystick read did not complete')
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
