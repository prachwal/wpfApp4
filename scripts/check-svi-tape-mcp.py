"""Load a named SVI program from PCM WAV through the running app's MCP."""

import array
import json
import pathlib
import socket
import subprocess
import tempfile
import time
import urllib.request
import wave

ROOT = pathlib.Path(__file__).resolve().parents[1]
APP = ROOT / 'src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe'


def write_wave(path):
    marker = bytes([0x55] * 16 + [0x7f])
    header = bytes([0xd3] * 10) + b'TEST  ' + bytes([0xff, 0])
    image = marker + header + marker + bytes([0, 10, 0]) + b'ZXQPAYLOAD' + bytes(8)
    samples = array.array('h')

    def pulse(kind):
        duration, high = {'short': (18, 9), 'long': (37, 18), 'start': (40, 21), 'gap': (24220, 24220)}[kind]
        samples.extend([16384] * high)
        samples.extend([-16384] * (duration - high))

    pos = 0
    while pos < len(image):
        if image[pos:pos + 17] == marker:
            if pos:
                pulse('gap')
            for i in range(1600):
                pulse('start' if i % 4 == 0 else 'long')
                pulse('short')
            for bit in range(7, -1, -1):
                pulse('short' if 0x7f & (1 << bit) else 'start')
            pos += 17
        else:
            pulse('start')
            for bit in range(7, -1, -1):
                pulse('short' if image[pos] & (1 << bit) else 'long')
            pos += 1
    import sys
    if sys.byteorder != 'little':
        samples.byteswap()
    with wave.open(str(path), 'wb') as output:
        output.setparams((1, 2, 44100, 0, 'NONE', 'not compressed'))
        output.writeframes(samples.tobytes())


def main():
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

    def call(name, **args):
        result = rpc('tools/call', {'name': name, 'arguments': args})
        if result.get('isError'):
            raise RuntimeError(result['content'][0]['text'])
        result = json.loads(result['content'][0]['text'])
        if result.get('success') is False:
            raise RuntimeError(result)
        return result

    with tempfile.TemporaryDirectory(prefix='svi-tape-') as directory:
        tape = pathlib.Path(directory) / 'test.wav'
        write_wave(tape)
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
                               'clientInfo': {'name': 'svi-tape-check', 'version': '1'}})
            rpc('notifications/initialized', notify=True)
            rpc('tools/list')
            call('app_get_state')
            instance = call('machines_control', action='add', type='svi')['instanceId']
            call('machines_control', action='open', instanceId=instance)
            call('emulator_media', machineId=instance, action='tape_load', filePath=str(tape))

            def control(action, **args):
                return call('emulator_control', machineId=instance, action=action, **args)

            control('set_speed', speed='unlimited')
            control('start')
            time.sleep(2)
            control('send_text', text='CLOAD\n')
            for _ in range(3):
                time.sleep(3)
                control('stop')
                ram = bytearray()
                for address in range(0x8000, 0x10000, 0x1000):
                    memory = control('debug_read_memory', address=f'${address:04X}', length=4096)
                    ram.extend(bytes.fromhex(memory['memory']['hex']))
                if b'ZXQPAYLOAD' in ram:
                    print('SVI: CLOAD read the named program from PCM WAV')
                    return
                control('start')
            raise AssertionError('SVI did not load the WAV payload')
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
