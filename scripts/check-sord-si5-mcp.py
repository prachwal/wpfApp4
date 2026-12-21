"""Check Sord SI-5 through the built app's MCP using a diagnostic or local M5 Terminal cartridge."""

import hashlib
import argparse
import atexit
import base64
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
TERMINAL_SHA1 = '53c093d4c3c5ba990bf8673963f9ff529e99a252'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group()
    source.add_argument('--board-rom', action='store_true', help='Test the SI-5 ROM socket using a temporary diagnostic image')
    source.add_argument('--terminal-rom', type=pathlib.Path, help='Test a local copy of the M5 Terminal cartridge')
    parser.add_argument('--external-memory', action='store_true', help='Select EXM and launch the diagnostic from a cartridge')
    args = parser.parse_args()
    if args.external_memory and not args.board_rom:
        parser.error('--external-memory requires --board-rom')
    terminal_image = args.terminal_rom.read_bytes() if args.terminal_rom else None
    if terminal_image is not None and hashlib.sha1(terminal_image).hexdigest() != TERMINAL_SHA1:
        parser.error('--terminal-rom must match the M5 Terminal cartridge listed by MAME')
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
        if args.board_rom:
            cart = APP.parent / 'roms/sordm5/si5.rom'
        else:
            cart = pathlib.Path(directory) / ('m5-terminal.rom' if terminal_image is not None else 'diagnostic.rom')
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
            cart.write_bytes(image if terminal_image is None else terminal_image)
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
            app_state = call('app_get_state')
            if not any(module['id'] == 'sordm5' for module in app_state['modules']):
                raise RuntimeError('Sord M5 module is not loaded')
            instance = call('machines_control', action='add', type='sordm5')['instanceId']
            call('machines_control', action='open', instanceId=instance)

            def control(action, **arguments):
                result = call('emulator_control', machineId=instance, action=action, **arguments)
                if not result['success']:
                    raise RuntimeError(f'{action} failed: {result.get("reason")}')
                return result

            control('set_expansion', expansionId='si-5', attached=True)
            if args.external_memory:
                control('set_expansion', expansionId='si-5-exm', attached=True)
            control('serial_attach', peripheralId='terminal' if terminal_image is not None else 'loopback')
            if not args.board_rom or args.external_memory:
                call('emulator_media', machineId=instance, action='cartridge_insert', filePath=str(cart))
            control('set_speed', speed='unlimited')
            started = control('start')
            if (not args.board_rom or args.external_memory) and not started['cartridgeInserted']:
                raise AssertionError('Cartridge is not mounted')
            attached = {expansion['id'] for expansion in started['expansions'] if expansion['attached']}
            expected = {'si-5', 'si-5-exm'} if args.external_memory else {'si-5'}
            if not expected <= attached:
                raise AssertionError(f'Expected SI-5 expansion state {sorted(expected)}, got {sorted(attached)}')
            if terminal_image is not None:
                state_path = pathlib.Path(directory) / 'terminal.m5state'

                def read_terminal():
                    control('save_state', filePath=str(state_path))
                    state = json.loads(state_path.read_bytes())['Machine']
                    vdp = state['Vdp']
                    registers = base64.b64decode(vdp['Registers'])
                    vram = base64.b64decode(vdp['Vram'])
                    width = 40 if registers[1] & 16 else 32
                    start = (registers[2] & 15) * 1024
                    return vram[start:start + width * 24], width, state['Bus']['Si5']

                def press(key, hold_ms=70):
                    result = call('keyboard_send', keys=key, toElement=True, holdMs=hold_ms)
                    if not result['success']:
                        raise RuntimeError(result['message'])

                time.sleep(1)
                screen, _, _ = read_terminal()
                if b'M5 TERMINAL' not in screen:
                    raise AssertionError('M5 Terminal setup screen did not appear')
                focus = call('ui_interact', action='focus', automationId='MachineScreenBorder')
                if not focus['success']:
                    raise RuntimeError(focus['message'])
                for _ in range(6):
                    press('Space')
                    time.sleep(0.55)
                    screen, _, _ = read_terminal()
                    if b'SETUP OVER' in screen:
                        break
                else:
                    raise AssertionError('M5 Terminal setup did not reach the exit prompt')
                for _ in range(4):
                    press('E')
                    time.sleep(0.55)
                    screen, _, _ = read_terminal()
                    if b'M5TERMINAL' in screen:
                        break
                else:
                    raise AssertionError('M5 Terminal did not leave setup')
                control('set_speed', speed='realtime')
                _, _, serial_chip = read_terminal()
                if serial_chip['Command'] & 5 != 5:
                    raise AssertionError(f'M5 Terminal did not enable TX and RX: {serial_chip}')
                print(f'M5 Terminal: SI-5 attached, mode 0x{serial_chip["Mode"]:02X}, command 0x{serial_chip["Command"]:02X}')
                press('Shift+Q', 170)
                time.sleep(1)
                control('serial_clear')
                # The default WAIT mode reaches Ready after the cable supplies its first byte.
                control('serial_send', text='R')
                time.sleep(1)
                press('Q', 140)
                for _ in range(20):
                    if 'q' in control('serial_read')['serial']['output']:
                        print('M5 Terminal: TX q reached the MCP serial terminal')
                        break
                    time.sleep(0.2)
                else:
                    raise AssertionError('M5 Terminal did not transmit q')
                control('serial_send', text='K')
                for _ in range(20):
                    screen, width, serial_chip = read_terminal()
                    if b'K' in screen[width:22 * width]:
                        print('M5 Terminal: RX K displayed on the emulated screen')
                        break
                    time.sleep(0.2)
                else:
                    state = json.loads(state_path.read_bytes())['Machine']
                    print('CTC:', state['Bus']['Ctc'])
                    print('Vector table:', control('debug_read_memory', address='$7000', length=8)['memory']['hex'])
                    print('CPU:', [(r['name'], r['value']) for r in control('debug_inspect')['registers'] if r['name'] in ('I', 'IFF1', 'IM', 'PC')])
                    control('screenshot', filePath=str(ROOT / 'artifacts/sord-si5-screen-probe.png'))
                    raise AssertionError(f'RX K did not appear on the terminal screen (8251 receive={serial_chip["Receive"]}, status=0x{serial_chip["Status"]:02X})')
                control('serial_attach', peripheralId='loopback')
                press('Z', 140)
                for _ in range(20):
                    screen, width, _ = read_terminal()
                    output = control('serial_read')['serial']['output']
                    # The default half-duplex mode displays the locally typed z and the loopback z.
                    if output.count('z') == 1 and screen[width:22 * width].count(b'z') == 2:
                        print('M5 Terminal: TX z and RX z through the loopback')
                        control('screenshot', filePath=str(ROOT / 'artifacts/sord-si5-screen-probe.png'))
                        control('stop')
                        return
                    time.sleep(0.2)
                raise AssertionError('M5 Terminal loopback z did not produce both echoes')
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
