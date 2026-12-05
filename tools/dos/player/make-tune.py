"""Generuje TUNE.IMF (typ 1, 560 Hz): prosta melodia FM na kanalach 1-2 do testow PLAYER.EXE."""
import pathlib, struct

ev = []  # (reg, val, delay w tikach po zdarzeniu)
def w(reg, val, delay=0): ev.append((reg, val, delay))

w(0x01, 0x20)
for op_mod, op_car, ch in ((0x00, 0x03, 0), (0x01, 0x04, 1)):   # kanaly 0 i 1: operatory 00/03 i 01/04
    w(0x20 + op_mod, 0x01); w(0x20 + op_car, 0x01)
    w(0x40 + op_mod, 0x14); w(0x40 + op_car, 0x00)
    w(0x60 + op_mod, 0xF4); w(0x60 + op_car, 0xF4)
    w(0x80 + op_mod, 0x77); w(0x80 + op_car, 0x47)
    w(0xC0 + ch, 0x00)

def fnum(freq, block): return round(freq * (1 << (20 - block)) / 49716)
def note(ch, freq, ticks, block=4):
    f = fnum(freq, block)
    w(0xA0 + ch, f & 0xFF)
    w(0xB0 + ch, 0x20 | (block << 2) | (f >> 8), ticks)
    w(0xB0 + ch, (block << 2) | (f >> 8), 0)

scale = [261.63, 293.66, 329.63, 349.23, 392.00, 440.00, 493.88, 523.25]
melody = [0, 2, 4, 2, 0, 2, 4, 7, 5, 4, 2, 4, 0, 0, 2, 0]
for i, n in enumerate(melody):
    if i % 4 == 0:
        note(1, scale[(0, 3, 4, 0)[i // 4]] / 2, 1, 3)  # bas: krotki impuls co 4 nuty
    note(0, scale[n], 140)
data = b"".join(struct.pack("<BBH", r, v, d) for r, v, d in ev)
pathlib.Path(__file__).with_name("TUNE.IMF").write_bytes(struct.pack("<H", len(data)) + data + b"ADLIB PLAYER TEST\x00")
print(f"TUNE.IMF: {len(data) // 4} zdarzen")
