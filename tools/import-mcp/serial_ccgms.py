#!/usr/bin/env python3
"""Runs CCGMS Future over three C64 serial interfaces in the running app (in-app MCP), with the local terminal.

Usage: python tools/import-mcp/serial_ccgms.py CCGMS_PRG OUTPUT_DIR

For userport, up9600 and swiftlink-de: selects the interface, boots the program from disk, sets the modem and the
baud rate in the F7 menu, attaches the local "terminal" peripheral, waits until CCGMS echoes a probe (so it listens),
then checks text both ways and saves screenshots. Prints OK/FAIL per check and n/m at the end. Exit code 1 on any FAIL.
The program is untrusted: it runs only inside the emulator. Output (screenshots, screen dumps) goes to OUTPUT_DIR,
which must be outside the repository.
"""
import json
import re
import sys
import time
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
URL = 'http://127.0.0.1:51923/mcp'
MACHINE = 'c64'
PNG_SIGNATURE = b'\x89PNG\r\n\x1a\n'
PROBE_ATTEMPTS = 40
PROBE_SECONDS = 3
BOOT_LOAD_SECONDS = 60
TEXT_SECONDS = 60
MENU_KEY_SECONDS = 2.5

# interface, M presses (modem type cycle from USER PORT), B presses (baud cycle from 2400), label in the F7 menu,
# baud, RTS/CTS. Same key counts as CcgmsTests.Interfaces.
INTERFACES = [
    ('userport', 0, 0, 'USER PORT', 2400, False),
    ('up9600', 1, 2, 'UP9600', 9600, True),
    ('swiftlink-de', 2, 4, 'SWIFT / TURBO DE', 38400, True),
]


class Failure(Exception):
    pass


def call(tool, arguments):
    body = json.dumps({'jsonrpc': '2.0', 'id': 1, 'method': 'tools/call',
                       'params': {'name': tool, 'arguments': arguments}}).encode()
    request = urllib.request.Request(URL, body, {'Content-Type': 'application/json'})
    with urllib.request.urlopen(request, timeout=120) as response:
        reply = json.load(response)
    if 'error' in reply:
        raise Failure(str(reply['error'])[:300])
    result = reply['result']
    text = result['content'][0]['text']
    if result.get('isError'):
        raise Failure(text[:300])  # an error reply is not always JSON
    payload = json.loads(text)
    if payload.get('success') is False:
        raise Failure(str(payload.get('error') or payload)[:300])
    return payload


def control(**arguments):
    return call('emulator_control', {'machineId': MACHINE, **arguments})


def decode_screen(raw):
    """Same decoding as CcgmsRig.ScreenRows in CcgmsTests: screen codes to letters, menu hotkeys keep their letter."""
    rows = []
    for row in range(25):
        chars = []
        for col in range(40):
            code = raw[row * 40 + col] & 0x7F
            if 1 <= code <= 26:
                chars.append(chr(ord('A') + code - 1))
            elif 0x41 <= code <= 0x5A or 32 <= code < 64:
                chars.append(chr(code))
            else:
                chars.append(' ')
        rows.append(''.join(chars).rstrip())
    return rows


def screen_text():
    memory = control(action='debug_read_memory', address=0x0400, length=1000)['memory']
    return '\n'.join(decode_screen(bytes.fromhex(memory['hex'])))


def transcript():
    return control(action='serial_read')['serial']['output']


def wait_for(condition, seconds):
    deadline = time.monotonic() + seconds
    while True:
        if condition():
            return True
        if time.monotonic() >= deadline:
            return False
        time.sleep(0.5)


def ensure_running():
    if not control(action='status')['status']['isPoweredOn']:
        control(action='power_on')
    if not control(action='status')['status']['isRunning']:
        control(action='start')


def press_on_screen(key):
    """A host key for the emulated machine: focus the emulator screen, then send the key to it (F7 has no text form)."""
    call('ui_interact', {'action': 'focus', 'automationId': 'EmulatorScreenBorder'})
    message = call('keyboard_send', {'keys': key, 'toElement': True})['message']
    if 'to Border; handled=True' not in message:
        raise Failure(f'{key} did not reach the emulator screen: {message}')


def check_png(path):
    data = path.read_bytes()
    if not data.startswith(PNG_SIGNATURE):
        raise Failure(f'{path.name} is not a PNG')
    return f'{path.name}, {len(data)} bytes'


def run_interface(interface, modem_presses, baud_presses, modem_label, baud, rts_cts, prg, out):
    state = {}

    def select():
        call('commands_execute', {'commandId': 'nav.emulator'})
        serial = control(action='serial_interface', interfaceId=interface)['serial']
        if serial['interface'] != interface:
            raise Failure(f"interface is {serial['interface']}")
        return interface

    def boot():
        call('emulator_media', {'machineId': MACHINE, 'action': 'disk_insert', 'filePath': str(prg)})
        ensure_running()
        control(action='reset')  # selecting the interface already in use keeps the machine and its old screen
        ensure_running()
        time.sleep(4)
        if 'MODE READY' in screen_text():
            raise Failure('"MODE READY" on screen before loading')
        control(action='send_text', text='LOAD"*",8,1\r')
        time.sleep(BOOT_LOAD_SECONDS)
        control(action='send_text', text='RUN\r')
        if not wait_for(lambda: 'MODE READY' in screen_text(), 150):
            raise Failure('no "MODE READY" on screen')
        return 'MODE READY on screen'

    def menu():
        if 'DIALER/PARAMETERS' in screen_text():
            raise Failure('menu already open before F7')
        press_on_screen('F7')
        if not wait_for(lambda: 'TO ABORT' in screen_text(), 30):  # the menu's last line: it is fully drawn
            raise Failure(f'F7 menu did not open:\n{screen_text()}')
        for _ in range(modem_presses):
            control(action='send_text', text='M')
            time.sleep(MENU_KEY_SECONDS)
        for _ in range(baud_presses):
            control(action='send_text', text='B')
            time.sleep(MENU_KEY_SECONDS)
        text = screen_text()
        if not (re.search(rf'ODEM TYPE +- {re.escape(modem_label)}', text)
                and re.search(rf'AUD RATE +- {baud}$', text, re.MULTILINE)):
            raise Failure(f'menu does not show {modem_label} and {baud}:\n{text}')
        control(action='send_text', text='\r')
        # The start screen comes back, and its help lists "F7 DIALER/PARAMS": look for the menu's last line instead.
        if not wait_for(lambda: 'TO ABORT' not in (text := screen_text()) and 'MODE READY' in text, 30):
            raise Failure('menu did not close:' + chr(10) + screen_text())
        return f'menu shows {modem_label}, {baud} baud'

    def attach():
        if control(action='serial_attach', peripheralId='terminal')['serial']['attached'] != 'terminal':
            raise Failure('terminal not attached')
        flow = 'rtscts' if rts_cts else 'none'
        settings = control(action='serial_configure', baud=baud, format='8N1', flow=flow)['serial']['settings']
        if settings['baud'] != baud or settings['flow'] != flow:
            raise Failure(f'cable settings are {settings}')
        control(action='serial_clear')
        return f'terminal, {baud} 8N1 {flow}'

    def listen():
        # CCGMS enables its receive interrupt late; repeat the probe until the program echoes it.
        if 'PROBE' in screen_text():
            raise Failure('PROBE already on screen before sending')
        for _ in range(PROBE_ATTEMPTS):
            control(action='serial_send', text='PROBE\r')
            if wait_for(lambda: 'PROBE' in screen_text(), PROBE_SECONDS):
                time.sleep(PROBE_SECONDS)
                control(action='serial_clear')
                return 'probe echoed on screen'
        raise Failure('CCGMS did not echo the probe')

    def received():
        control(action='send_text', text='HELLO')
        if not wait_for(lambda: 'HELLO' in transcript().upper(), TEXT_SECONDS):
            raise Failure(f'transcript={transcript()!r}')
        return 'HELLO typed on C64 is in the transcript'

    def sent():
        if 'WORLD' in screen_text():
            raise Failure('WORLD already on screen before sending')
        control(action='serial_send', text='WORLD')
        if not wait_for(lambda: 'WORLD' in screen_text(), TEXT_SECONDS):
            raise Failure('WORLD not on screen')
        return 'WORLD from terminal on screen'

    def screenshots():
        time.sleep(1)  # screen memory is ahead of the picture until the next frame is drawn
        emulator = out / f'{interface}-emulator.png'
        control(action='screenshot', filePath=str(emulator))
        app = out / f'{interface}-app.png'
        call('screen_screenshot', {'mode': 'window', 'outputPath': str(app)})
        (out / f'{interface}-screen.txt').write_text(screen_text() + '\n', encoding='utf-8')
        return f'{check_png(emulator)}; {check_png(app)}'

    steps = [
        ('select interface', select),
        ('boot CCGMS from disk', boot),
        ('F7 menu: modem and baud', menu),
        ('attach terminal, set cable', attach),
        ('CCGMS listens (probe echo)', listen),
        ('C64 text reaches terminal', received),
        ('terminal text reaches C64 screen', sent),
        ('screenshots saved', screenshots),
    ]
    results = []
    failed = False
    for name, step in steps:
        if failed:
            results.append((False, f'{interface}: {name}', 'not reached'))
            continue
        try:
            detail = step()
            results.append((True, f'{interface}: {name}', detail))
        except (OSError, Failure, KeyError, ValueError) as error:
            failed = True
            results.append((False, f'{interface}: {name}', str(error)))
    return results


def restore_defaults():
    """Leaves the app as found: terminal unplugged, C64 back on the user port. Failures are printed, not raised."""
    for action, arguments in (('serial_attach', {'peripheralId': ''}), ('serial_interface', {'interfaceId': 'userport'})):
        try:
            control(action=action, **arguments)
        except (OSError, Failure, KeyError, ValueError) as error:
            print(f'FAIL restore {action}: {error}')


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    prg = Path(sys.argv[1]).resolve()
    out = Path(sys.argv[2]).resolve()
    if not prg.is_file():
        sys.exit(f'Brak pliku programu: {prg}')
    if out.is_relative_to(ROOT):
        sys.exit('Katalog wyjściowy musi być poza repozytorium.')
    out.mkdir(parents=True, exist_ok=True)
    results = []
    try:
        for spec in INTERFACES:
            results += run_interface(*spec, prg, out)
    finally:
        restore_defaults()
    for ok, name, detail in results:
        print(f"{'OK  ' if ok else 'FAIL'} {name}: {detail}")
    passed = sum(1 for ok, _, _ in results if ok)
    print(f'{passed}/{len(results)}')
    sys.exit(0 if passed == len(results) else 1)


if __name__ == '__main__':
    main()
