"""Check Sord SI-5 through the built app's MCP using a diagnostic cartridge."""

import hashlib
import argparse
import atexit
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
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--board-rom', action='store_true', help='Test the SI-5 ROM socket using a temporary diagnostic image')
    parser.add_argument('--external-memory', action='store_true', help='Select EXM and launch the diagnostic from a cartridge')
    args = parser.parse_args()
    if args.external_memory and not args.board_rom:
        parser.error('--external-memory requires --board-rom')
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

    with tempfile.TemporaryDirectory(prefix='sord-si5-') as directory:
        cart = APP.parent / 'roms/sordm5/si5.rom' if args.board_rom else pathlib.Path(directory) / 'diagnostic.rom'
        # Header points to 2005h. Configure CTC and 8251, send Z, wait for RX,
        # store the echoed byte at 7000h, then disable interrupts and loop.
        program = bytes.fromhex('3e47 d302 3e02 d302 3e4d d361 3e05 d361 3e5a d360 db61 e602 28fa db60 320070 f3 18fe')
        image = bytearray(8192 if args.board_rom else 7168)
        image[:5] = bytes.fromhex('002e00 0520')
        image[5:5 + len(program)] = program
        if args.board_rom:
            with cart.open('xb') as rom_file:
                rom_file.write(image)
            atexit.register(cart.unlink)
        else:
            cart.write_bytes(image)
        if args.external_memory:
            cart = pathlib.Path(directory) / 'launcher.rom'
            launcher = bytearray(8192)
            launcher[:8] = bytes.fromhex('002e00 0520 c30560')
            cart.write_bytes(launcher)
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

            control('set_expansion', expansionId='si-5', attached=True)
            if args.external_memory:
                control('set_expansion', expansionId='si-5-exm', attached=True)
            control('serial_attach', peripheralId='loopback')
            if not args.board_rom or args.external_memory:
                call('emulator_media', machineId=instance, action='cartridge_insert', filePath=str(cart))
            control('set_speed', speed='unlimited')
            control('start')
            for _ in range(30):
                memory = control('debug_read_memory', address='$7000', length=1)
                serial = control('serial_read')
                if memory.get('memory', {}).get('hex') == '5A' and serial.get('serial', {}).get('output') == 'Z':
                    print('SI-5: TX Z, RX Z, RAM 7000h = 5A')
                    break
                time.sleep(0.5)
            else:
                raise AssertionError('SI-5 loopback did not complete')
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
