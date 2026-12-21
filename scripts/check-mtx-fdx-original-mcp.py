"""Verify an original FDX ROM boot and CP/M disk persistence."""

import argparse
import pathlib
import runpy
import socket
import subprocess
import tempfile
import time
import urllib.request
import zipfile

root = pathlib.Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--rom', type=pathlib.Path, default=root / 'roms/mtx/fdx-e435.rom')
parser.add_argument('--disk', type=pathlib.Path, required=True, help='Local .imd or ZIP containing one .imd')
parser.add_argument('--eight-inch', action='store_true', help='Use the diagnostic 8-inch READY line')
parser.add_argument('--single-track', action='store_true', help='Disable double-track stepping')
parser.add_argument('--double-track-at-pause', action='store_true',
                    help='Switch drive stepping before WBOOT for diagnosis')
parser.add_argument('--monitor-type', choices=['07'], help='Select the disk type in the ROM monitor at power on')
parser.add_argument('--check-persistence', action='store_true', help='Copy CPMGEN.SUB and verify it after remount')
args = parser.parse_args()
rom_data = args.rom.read_bytes()
if len(rom_data) != 8192:
    parser.error('FDX ROM must be 8192 bytes')
if args.disk.suffix.lower() == '.zip':
    with zipfile.ZipFile(args.disk) as archive:
        names = [name for name in archive.namelist() if name.lower().endswith('.imd')]
        if len(names) != 1:
            parser.error('ZIP must contain exactly one .imd file')
        disk_data = archive.read(names[0])
else:
    disk_data = args.disk.read_bytes()
helpers = runpy.run_path(str(root / 'scripts/check-mtx-fdx-mcp.py'))
rpc, call = helpers['rpc'], helpers['call']
app = helpers['APP']
rom = app.parent / 'roms/mtx/fdx.rom'
with socket.socket() as probe:
    probe.bind(('127.0.0.1', 51923))
original = rom.read_bytes() if rom.exists() else None
process = instance = None
try:
    rom.parent.mkdir(parents=True, exist_ok=True)
    rom.write_bytes(rom_data)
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
                raise RuntimeError('Application exited')
            time.sleep(1)
    else:
        raise TimeoutError('MCP startup')
    rpc('initialize', {'protocolVersion': '2025-03-26', 'capabilities': {}, 'clientInfo': {'name': 'fdx-original-check', 'version': '1'}})
    rpc('notifications/initialized', notify=True)
    rpc('tools/list')
    call('app_get_state')
    instance = call('machines_control', action='add', type='mtx')['instanceId']
    call('machines_control', action='open', instanceId=instance)
    def control(action, **args):
        return call('emulator_control', machineId=instance, action=action, **args)
    def media(action, **args):
        return call('emulator_media', machineId=instance, action=action, **args)
    with tempfile.TemporaryDirectory() as tmp:
        disk = pathlib.Path(tmp) / 'test.imd'
        disk.write_bytes(disk_data)
        control('set_expansion', expansionId='fdx', attached=True)
        config = {'eightInch': args.eight_inch, 'doubleSided': True,
                  'doubleTrack': not args.single_track, 'stepRate': 0}
        result = media('disk_configure', driveIndex=0, driveConfiguration=config)
        assert result['driveConfigurations'][0]['eightInch'] == args.eight_inch
        media('disk_insert', driveIndex=0, filePath=str(disk))
        control('set_speed', speed='unlimited')
        def boot():
            for attempt in range(5 if args.monitor_type else 1):
                control('reset')
                if args.monitor_type:
                    result = control('send_text', text=chr(13) * 100 + 'BB' + args.monitor_type + chr(13))
                    assert result['success'], result
                control('start')
                pause_sent = booted = False
                for _ in range(60):
                    status = control('status')['status']
                    screen = status.get('screenText') or ''
                    if 'Bdos Err' in screen and args.monitor_type:
                        break
                    if not pause_sent and 'Type CR when ready for warm boot' in screen:
                        if args.double_track_at_pause:
                            media('disk_configure', driveIndex=0, driveConfiguration={**config, 'doubleTrack': True})
                        control('send_text', text=chr(13))
                        pause_sent = True
                    if any(line.strip() == 'A>' for line in screen.splitlines()) and (
                            not args.monitor_type or 'type 07' in screen):
                        booted = True
                        break
                    time.sleep(0.5)
                if booted:
                    break
                control('stop')
            if not booted:
                raise AssertionError(str(status))

        boot()
        control('send_text', text='DIR\r')
        for _ in range(30):
            status = control('status')['status']
            screen = status.get('screenText') or ''
            if 'COM' in screen.upper() and 'DIR' in screen.upper() and any(
                    line.strip() == 'A>' for line in screen.splitlines()):
                break
            time.sleep(0.5)
        else:
            raise AssertionError(str(status))
        print('Original FDX ROM reached CP/M and completed DIR with a new prompt', flush=True)
        print(screen, flush=True)
        control('send_text', text='STAT\r')
        for _ in range(30):
            status = control('status')['status']
            screen = status.get('screenText') or ''
            lines = [line.strip() for line in screen.splitlines() if line.strip()]
            if lines and lines[-1] == 'A>' and 'A>STAT' in screen.upper() and 'R/W, SPACE:' in screen.upper():
                break
            time.sleep(0.5)
        else:
            raise AssertionError(str(status))
        print('STAT returned to CP/M prompt', flush=True)
        print(screen, flush=True)

        def wait_for_screen(predicate):
            for _ in range(60):
                screen = control('status')['status'].get('screenText') or ''
                lines = [line.strip() for line in screen.splitlines() if line.strip()]
                if lines and predicate(lines):
                    return lines
                time.sleep(0.25)
            raise AssertionError(screen)

        if args.check_persistence:
            control('set_speed', speed='realtime')
            call('ui_interact', action='focus', automationId='MachineScreenBorder')

            def key(chord):
                call('keyboard_send', keys=chord, toElement=True, holdMs=70)

            control('send_text', text='PIP FDXCHECK')
            wait_for_screen(lambda lines: lines[-1].upper() == 'A>PIP FDXCHECK')
            key('OemPlus')
            control('send_text', text='CPMGEN')
            wait_for_screen(lambda lines: lines[-1].upper() == 'A>PIP FDXCHECK=CPMGEN')
            key('OemPeriod')
            control('send_text', text='SUB\r')
            wait_for_screen(lambda lines: lines[-1] == 'A>' and 'A>PIP FDXCHECK=CPMGEN.SUB' in
                            [line.upper() for line in lines])
            control('stop')
            media('disk_save', driveIndex=0)
            assert disk.read_bytes() != disk_data, 'disk_save left the image unchanged'
            media('disk_eject', driveIndex=0)
            media('disk_insert', driveIndex=0, filePath=str(disk))
            control('set_speed', speed='unlimited')
            boot()
            control('send_text', text='TYPE FDXCHECK\r')
            lines = wait_for_screen(lambda lines: lines[-1] == 'A>' and 'A>TYPE FDXCHECK' in
                                    [line.upper() for line in lines])
            command = [line.upper() for line in lines].index('A>TYPE FDXCHECK')
            expected = [
                r'ENTER 100AFSYSIZE\5C2DI$1\-LT\E',
                'ED CBIOS.ASM',
                'ERA *.BAK',
                'ASM CBIOS',
                'ERA CBIOS.PRN',
                'WRTBIOS $2',
                'ERA CBIOS.HEX',
                'MOVCPM $1 *',
                'WRTCPM $2',
            ]
            assert lines[command + 1:-1] == expected, lines
            print('PIP file contents matched after saving, reopening the IMD, and rebooting', flush=True)
        control('stop')
        media('disk_eject', driveIndex=0)
finally:
    if instance:
        try:
            call('machines_control', action='remove', instanceId=instance, force=True)
        except Exception:
            pass
    if process:
        process.terminate()
        process.wait(timeout=15)
    if original is None:
        rom.unlink(missing_ok=True)
    else:
        rom.write_bytes(original)
