"""Exercise FD-5 sector I/O via MCP with a temporary diagnostic ROM."""

import argparse
import base64
import json
import pathlib
import socket
import subprocess
import tempfile
import time
import urllib.request

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--phase', choices=('read', 'write'), default='read')
parser.add_argument('--size-kib', choices=(160, 320), type=int, default=320)
parser.add_argument('--app', type=pathlib.Path, help='WpfApp4.exe in a separate build output')
args = parser.parse_args()
phase = args.phase
head = 1 if args.size_kib == 320 else 0

root = pathlib.Path(__file__).resolve().parents[1]
app = args.app.resolve() if args.app else root / 'src/WpfApp4/bin/Debug/net10.0-windows/WpfApp4.exe'
rom = app.parent / 'roms/sordm5/fd5.rom'
if rom.exists():
    raise SystemExit('FD-5 ROM already exists in the app output. Use check-local-peripheral-roms-mcp.py for the original firmware; the diagnostic test requires a separate app output.')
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


def call(name, **args):
    result = rpc('tools/call', {'name': name, 'arguments': args})
    if result.get('isError'):
        raise RuntimeError(result['content'][0]['text'])
    result = json.loads(result['content'][0]['text'])
    if result.get('success') is False:
        raise RuntimeError(result.get('reason') or result)
    return result


code = bytearray()


def out(port, value):
    code.extend([0x3e, value, 0xd3, port])


def transfer(read):
    code.extend([0x21, 0x00, 0x80, 0x06, 0x00, 0xdb, 0x00, 0xe6, 0xe0,
                 0xfe, 0xe0 if read else 0xa0, 0x20, 0xf8])
    code.extend([0xdb, 0x01, 0x77, 0x23] if read else [0x7e, 0xd3, 0x01, 0x23])
    code.extend([0x10, 0xf2])


# Wait for the host to send a byte on PI-5.
ready = len(code)
code.extend([0xdb, 0x30, 0xe6, 0x08, 0x20, 0])
code[-1] = (ready - len(code)) & 255
code.extend([0xdb, 0x10, 0xd3, 0x10])  # Acknowledge and echo the byte through PI-5.
ready = len(code)
out(0x40, 0)
out(1, 4)
out(1, head << 2)
code.extend([0xdb, 0x01, 0xe6, 0x20, 0x28, 0])
code[-1] = (ready - len(code)) & 255
# Copy sector 1 to sector 2 on the last head of cylinder 0.
for v in [0x46, head << 2, 0, head, 1, 1, 1, 0x1b, 0xff]:
    out(1, v)
transfer(True)
for _ in range(7):
    code.extend([0xdb, 0x01])
for v in [0x45, head << 2, 0, head, 2, 1, 2, 0x1b, 0xff]:
    out(1, v)
transfer(False)
code.append(0x76)
with tempfile.TemporaryDirectory(prefix='sord-fd5-') as directory:
    disk = pathlib.Path(directory) / 'diagnostic.fd5'
    data = bytearray(args.size_kib * 1024)
    sector_1 = head * 4096
    sector_2 = sector_1 + 256
    data[sector_1:sector_2] = bytes(range(256))
    disk.write_bytes(data)
    cart = pathlib.Path(directory) / 'host.rom'
    # The host delay stops it at a breakpoint while the board is reading or writing.
    delay = 300 if phase == 'read' else 1620
    host = (bytes.fromhex('f3 3ec0 d373 3e40 d371 3e55 d370 01')
            + delay.to_bytes(2, 'little') + bytes.fromhex('0b 78 b1 20fb'))
    breakpoint = 0x2005 + len(host)
    image = bytearray(7168)
    image[:5] = bytes.fromhex('002e00 0520')
    image[5:5 + len(host)] = host
    image[5 + len(host):8 + len(host)] = bytes([0xc3, breakpoint & 255, breakpoint >> 8])
    cart.write_bytes(image)
    state_file = pathlib.Path(directory) / 'state.bin'
    restored_file = pathlib.Path(directory) / 'restored.bin'
    # Never replace a user's ROM.
    with rom.open('xb') as f:
        # PI-5 can assert NMI when the host configures port B. The diagnostic
        # must return from that interrupt before continuing its polling loop.
        image = bytearray(0x4000)
        image[:6] = bytes.fromhex('310090 c30001')  # LD SP,9000h; JP 0100h
        image[0x66:0x68] = bytes.fromhex('ed45')  # RETN
        image[0x100:0x100 + len(code)] = code
        f.write(image)
    process = None
    instance = None
    try:
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        process = subprocess.Popen([str(app)], cwd=app.parent, startupinfo=startup)
        for _ in range(60):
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
                           'clientInfo': {'name': 'fd5-check', 'version': '1'}})
        rpc('notifications/initialized', notify=True)
        rpc('tools/list')
        call('app_get_state')
        instance = call('machines_control', action='add', type='sordm5')['instanceId']
        call('machines_control', action='open', instanceId=instance)
        def control(action, **args):
            return call('emulator_control', machineId=instance, action=action, **args)

        def media(action, **args):
            return call('emulator_media', machineId=instance, action=action, **args)

        control('power_on')
        control('stop')
        control('set_expansion', expansionId='fd-5', attached=True)
        media('cartridge_insert', filePath=str(cart))
        media('disk_insert', filePath=str(disk))
        control('stop')
        control('reset')
        control('debug_bp_toggle', address=breakpoint)
        control('start')
        for _ in range(120):
            status = control('status')
            if not status['status']['isRunning']:
                break
            time.sleep(0.25)
        else:
            raise AssertionError('Host breakpoint not reached')
        control('save_state', filePath=str(state_file))
        state = json.loads(state_file.read_bytes())
        host_cpu = json.loads(base64.b64decode(state['Machine']['Cpu']['State']))
        assert host_cpu['State']['PC'] == breakpoint, (host_cpu, breakpoint)
        drive = state['Machine']['Bus']['Fd5']
        ppi = drive['Ppi']
        assert not ppi['ObfA'] and ppi['IbfA'] and ppi['InputLatchA'] == 0x55, ppi
        pio = drive['Fdc']['Pio']
        print('Host cycles:', host_cpu['Cycles'], 'captured PIO:', pio['Phase'], pio['BufferIndex'],
              pio['BufferLength'], 'motor:', pio['Motor'],
              'command:', base64.b64decode(pio['Command'])[:pio['CommandLength']].hex(),
              'result:', base64.b64decode(pio['Result'])[:pio['ResultCount']].hex(), flush=True)
        assert pio['Phase'] == 2 and 0 < pio['BufferIndex'] < pio['BufferLength']
        assert base64.b64decode(pio['Command'])[0] == (0x46 if phase == 'read' else 0x45)
        control('debug_bp_clear')
        control('start')
        for _ in range(40):
            if control('status')['disks'][0]['unsavedChanges']:
                break
            time.sleep(0.25)
        else:
            raise AssertionError('Initial transfer did not finish')
        control('stop')
        control('load_state', filePath=str(state_file))
        control('save_state', filePath=str(restored_file))
        restored_drive = json.loads(restored_file.read_bytes())['Machine']['Bus']['Fd5']
        assert restored_drive['Ppi'] == ppi, 'Restoring the FD-5 changed the PI-5 state'
        restored = restored_drive['Fdc']['Pio']
        assert restored['BufferIndex'] == pio['BufferIndex']
        control('start')
        for _ in range(40):
            if control('status')['disks'][0]['unsavedChanges']:
                break
            time.sleep(0.25)
        else:
            raise AssertionError('Restored transfer did not finish')
        control('stop')
        media('disk_save')
        status = control('status')
        saved_path = pathlib.Path(status['disks'][0]['path'])
        print('Saved file:', saved_path.name, 'files:', [p.name for p in disk.parent.iterdir()], flush=True)
        data[sector_2:sector_2 + 256] = bytes(range(256))
        assert saved_path.read_bytes() == data, 'Saved image differs from the expected sector copy'
        media('disk_eject')
        media('disk_insert', filePath=str(saved_path))
        print(f'FD-5: {args.size_kib} KiB, restored during {phase}; head {head} sector written, saved and remounted through MCP')
    finally:
        try:
            if instance:
                try:
                    call('machines_control', action='remove', instanceId=instance, force=True)
                except (OSError, RuntimeError, ValueError, KeyError, IndexError):
                    pass
        finally:
            try:
                if process:
                    process.terminate()
                    try:
                        process.wait(timeout=10)
                    except subprocess.TimeoutExpired:
                        process.kill()
                        process.wait()
            finally:
                rom.unlink()
