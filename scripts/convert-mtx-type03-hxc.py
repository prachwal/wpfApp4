"""Convert the Primrosebank Type 03 boot HxC archive to a local IMD fixture."""

import argparse
import binascii
import hashlib
from pathlib import Path
import struct
import zipfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('archive', type=Path)
parser.add_argument('output', type=Path)
args = parser.parse_args()
if hashlib.sha256(args.archive.read_bytes()).hexdigest() != '2d802da92e7b62ed8b625edd56822466db9d73c07718c8bbb5ea688523723900':
    parser.error('Expected the verified SDHxCFE_Memotech_Type03_Boot.zip archive')
with zipfile.ZipFile(args.archive) as archive:
    hfe = archive.read('Empty_Disk_000.hfe')
if hfe[:8] != b'HXCPICFE' or hfe[9:11] != bytes([40, 2]):
    raise ValueError('Unexpected HFE geometry')

tracks = {}
sync = f'{0x4489:016b}' * 3
blank = bytes([0xe5]) * 256
for position in range(40):
    offset, length = struct.unpack_from('<HH', hfe, 512 + position * 4)
    raw = hfe[offset * 512:offset * 512 + length]
    for side in range(2):
        data = b''.join(raw[p + side * 256:p + side * 256 + 256] for p in range(0, len(raw), 512))
        bits = ''.join(f'{v:08b}'[::-1] for v in data)

        def decode(pos, count):
            return bytes(int(bits[p + 1:p + 16:2], 2) for p in range(pos, pos + count * 16, 16))

        sectors = {}
        p = 0
        while (p := bits.find(sync, p)) >= 0:
            if decode(p + 48, 1) == b'\xfe':
                header = decode(p + 48, 7)
                if binascii.crc_hqx(b'\xa1\xa1\xa1' + header, 0xffff):
                    raise ValueError('Invalid sector header CRC')
                cylinder, head, sector, size = header[1:5]
                if head != side or cylinder >= 40 or size != 1:
                    raise ValueError('Unexpected sector geometry')
                q = bits.find(sync, p + 48)
                if q < 0 or decode(q + 48, 1) != b'\xfb':
                    raise ValueError('Missing sector data')
                payload = decode(q + 64, 256)
                if binascii.crc_hqx(b'\xa1\xa1\xa1\xfb' + payload + decode(q + 64 + 256 * 16, 2), 0xffff):
                    raise ValueError('Invalid sector data CRC')
                if sector in sectors or (sectors and cylinder != track_cylinder):
                    raise ValueError('Inconsistent sector headers')
                track_cylinder = cylinder
                sectors[sector] = payload
            p += 48
        if sorted(sectors) != list(range(1, 17)):
            raise ValueError('Incomplete track')
        # Full tracks in this archive occur at even HFE positions. The
        # remaining half-step positions contain only blank sectors.
        if position == 2 * track_cylinder:
            tracks[track_cylinder, side] = sectors
        elif any(payload != blank for payload in sectors.values()):
            raise ValueError('Unexpected data on a half-step track')

imd = bytearray(b'IMD 1.18: converted HFE for local test\r\n\x1a')
for cylinder in range(40):
    for side in range(2):
        sectors = tracks.get((cylinder, side))
        if sectors is None:
            if cylinder < 20:
                raise ValueError('Missing full track')
            sectors = dict.fromkeys(range(1, 17), blank)
        imd.extend(bytes([3, cylinder, side, 16, 1]) + bytes(sectors))
        for payload in sectors.values():
            imd.extend(b'\x01' + payload)
with args.output.open('xb') as output:
    output.write(imd)
