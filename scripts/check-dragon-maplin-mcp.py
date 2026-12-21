"""Check the Dragon 32 Maplin serial adapter with the local BASIC ROM."""

import json
import pathlib
import socket
import subprocess
import time
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parents[1]
APP = ROOT / 'src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe'
URL = 'http://127.0.0.1:51923/mcp'


def main():
    with socket.socket() as probe:
        probe.bind(('127.0.0.1', 51923))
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
        with urllib.request.urlopen(urllib.request.Request(URL, json.dumps(body).encode(), headers), timeout=30) as response:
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
                           'clientInfo': {'name': 'dragon-maplin-check', 'version': '1'}})
        rpc('notifications/initialized', notification=True)
        rpc('tools/list')
        call('app_get_state')
        instance = call('machines_control', action='add', type='coco')['instanceId']
        call('machines_control', action='open', instanceId=instance)

        def control(action, **arguments):
            return call('emulator_control', machineId=instance, action=action, **arguments)

        control('select_profile', profileId='dragon32')
        control('set_expansion', expansionId='dragon-maplin-rs232', attached=True)
        control('serial_attach', peripheralId='terminal')
        control('serial_configure', baud=300, format='8N1')
        control('set_speed', speed='unlimited')
        control('start')
        time.sleep(2)
        control('send_text', text='POKE 49152,3:POKE 49152,21:POKE 24576,PEEK(49152) AND 2\n')
        for _ in range(40):
            memory = control('debug_read_memory', address='$6000', length=1)
            if memory.get('memory', {}).get('hex') == '02':
                break
            time.sleep(0.5)
        else:
            raise AssertionError('Dragon ACIA transmit register did not become ready')
        control('send_text', text='POKE 49153,90\n')
        for _ in range(40):
            if control('serial_read').get('serial', {}).get('output', '').endswith('Z'):
                break
            time.sleep(0.5)
        else:
            raise AssertionError('Dragon did not transmit Z')
        control('serial_send', text='A')
        time.sleep(1)
        control('send_text', text='POKE 24577,PEEK(49152) AND 1:POKE 24576,PEEK(49153)\n')
        for _ in range(40):
            memory = control('debug_read_memory', address='$6000', length=1)
            if memory.get('memory', {}).get('hex') == '41':
                status = control('debug_read_memory', address='$6001', length=1)
                if status.get('memory', {}).get('hex') != '01':
                    raise AssertionError('Dragon ACIA receive-ready flag was not set')
                print('Dragon Maplin: BASIC checked status, transmitted Z and received A')
                break
            time.sleep(0.5)
        else:
            raise AssertionError('Dragon did not receive A')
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
