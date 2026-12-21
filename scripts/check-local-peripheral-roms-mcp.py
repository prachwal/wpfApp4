"""Verify locally supplied FD-5 and Deluxe RS-232 firmware through the app MCP."""

import base64
import hashlib
import json
import pathlib
import socket
import subprocess
import tempfile
import time
import urllib.request

app = pathlib.Path(__file__).resolve().parents[1] / 'src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe'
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
    if isinstance(value, dict) and value.get('success') is False:
        raise RuntimeError(value.get('reason') or value)
    return value


for relative, sha in [('sordm5/fd5.rom', 'b729500d3d2b2e807d384d44b76ea5ad23996f4a'),
                      ('coco/rs232.rom', '3fad25f3462a0b581b9c182ac11ad90c8fa08cb6')]:
    assert hashlib.sha1((app.parent / 'roms' / relative).read_bytes()).hexdigest() == sha, relative
with socket.socket() as probe:
    probe.bind(('127.0.0.1', 51923))
startup = subprocess.STARTUPINFO()
startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
startup.wShowWindow = 0
process = subprocess.Popen([str(app)], cwd=app.parent, startupinfo=startup)
instances = []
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
        raise TimeoutError('MCP startup')
    rpc('initialize', {'protocolVersion': '2025-03-26', 'capabilities': {}, 'clientInfo': {'name': 'rom-check', 'version': '1'}})
    rpc('notifications/initialized', notify=True)
    rpc('tools/list')
    call('app_get_state')
    for machine, expansion in [('sordm5', 'fd-5'), ('coco', 'deluxe-rs232')]:
        instance = call('machines_control', action='add', type=machine)['instanceId']
        instances.append(instance)
        call('machines_control', action='open', instanceId=instance)
        def control(action, **args):
            return call('emulator_control', machineId=instance, action=action, **args)
        if machine == 'coco':
            control('select_profile', profileId='coco')
        result = control('set_expansion', expansionId=expansion, attached=True)
        print(machine, 'expansion', expansion, 'accepted', result.get('success'), flush=True)
        control('set_speed', speed='unlimited')
        control('start')
        if machine == 'coco':
            time.sleep(2)
            control('send_text', text='EXEC 49152\r')
            for _ in range(30):
                time.sleep(0.3)
                memory = control('debug_read_memory', address='$0400', length=512)['memory']['hex']
                data = bytes.fromhex(memory.replace(' ', ''))
                screen = ''.join(chr((b & 63) + 64 if (b & 63) < 32 else b & 63) for b in data)
                if 'BAUD RATE' in screen:
                    print('CoCo: original Deluxe RS-232 menu displayed', flush=True)
                    break
            else:
                raise AssertionError('Original menu not displayed: ' + screen[:160])
            control('serial_attach', peripheralId='loopback')
            control('serial_configure', baud=300, format='8N1')
            tree_result = rpc('tools/call', {'name': 'ui_inspect_tree', 'arguments': {'maxDepth': 32}})
            tree = json.loads(tree_result['content'][0]['text'])
            def screen_path(item):
                if isinstance(item, dict):
                    if item.get('automationId') == 'MachineScreenBorder':
                        return item.get('elementPath')
                    return next((p for v in item.values() if (p := screen_path(v))), None)
                if isinstance(item, list):
                    return next((p for v in item if (p := screen_path(v))), None)
                return None
            path = screen_path(tree)
            assert path, 'Emulator screen not found'
            call('ui_interact', action='focus', elementPath=path)
            call('keyboard_send', keys='Escape', toElement=True, holdMs=200)
            time.sleep(1)
            control('send_text', text='Q')
            for _ in range(20):
                time.sleep(0.3)
                serial = control('serial_read').get('serial', {})
                if 'Q' in serial.get('output', ''):
                    print('CoCo: original terminal transmitted Q', flush=True)
                    break
            else:
                memory = control('debug_read_memory', address='$0400', length=512)['memory']['hex']
                data = bytes.fromhex(memory.replace(' ', ''))
                screen = ''.join(chr((b & 63) + 64 if (b & 63) < 32 else b & 63) for b in data)
                raise AssertionError('No terminal transmission: ' + screen + ' ' + str(serial)[:500])
            for _ in range(20):
                time.sleep(0.3)
                memory = control('debug_read_memory', address='$0400', length=512)['memory']['hex']
                data = bytes.fromhex(memory.replace(' ', ''))
                screen = ''.join(chr((b & 63) + 64 if (b & 63) < 32 else b & 63) for b in data)
                if 'Q' in screen:
                    print('CoCo: loopback Q displayed by original terminal', flush=True)
                    break
            else:
                raise AssertionError('Loopback not displayed: ' + screen[:200])
        else:
            time.sleep(1)
            control('stop')
            with tempfile.TemporaryDirectory(prefix='sord-rom-check-') as directory:
                path = pathlib.Path(directory) / 'state.json'
                control('save_state', filePath=str(path))
                drive = json.loads(path.read_bytes())['Machine']['Bus']['Fd5']
                cpu = json.loads(base64.b64decode(drive['Cpu']['State']))
                assert cpu['Cycles'] > 1_000_000 and not cpu['Halted'], cpu
                print('Sord: original FD-5 firmware executed on drive CPU', flush=True)
        control('stop')
finally:
    for instance in instances:
        try:
            call('machines_control', action='remove', instanceId=instance, force=True)
        except (OSError, RuntimeError):
            pass
    process.terminate()
    process.wait(timeout=10)
