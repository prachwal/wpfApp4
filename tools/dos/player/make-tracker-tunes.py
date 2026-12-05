"""Generuje wlasne pliki testowe dla PLAYER.EXE: TUNE.RAW (z TUNE.IMF), TUNE.RAD (v1.0) i TUNE.AMD (niespakowany, 0x10).
Ta sama melodia co TUNE.IMF; kazdy format ma wlasny instrument (ten sam patch FM)."""
import pathlib
import struct

here = pathlib.Path(__file__).parent
CLOCK = 1_193_180 // 560   # RAW: 560 tikow na sekunde, jak TUNE.IMF

# ---------- RAW z IMF ----------
imf = (here / "TUNE.IMF").read_bytes()
size = struct.unpack_from("<H", imf, 0)[0]
raw = bytearray(b"RAWADATA" + struct.pack("<H", CLOCK))
for off in range(2, 2 + size, 4):
    reg, val, delay = struct.unpack_from("<BBH", imf, off)
    raw += bytes([val, reg])
    while delay > 0:
        part = min(delay, 255)
        raw += bytes([part, 0])
        delay -= part
raw += b"\xff\xff"
(here / "TUNE.RAW").write_bytes(bytes(raw))
print(f"TUNE.RAW: {len(raw)} B")

# ---------- melodia ----------
SCALE = [261.63, 293.66, 329.63, 349.23, 392.00, 440.00, 493.88, 523.25]
MELODY = [0, 2, 4, 2, 0, 2, 4, 7, 5, 4, 2, 4, 0, 0, 2, 0]
BASS = {0: SCALE[0] / 2, 16: SCALE[3] / 2, 32: SCALE[4] / 2, 48: SCALE[0] / 2}
ROWS_PER_NOTE = 4


def best(table, freq):
    """(indeks, blok) tabeli fnum najblizej zadanej czestotliwosci (OPL2: f = fnum * 49716 / 2^(20 - blok))."""
    cand = [(abs(fn * 49716 / (1 << (20 - b)) - freq), i, b) for i, fn in enumerate(table) for b in range(8)]
    _, i, b = min(cand)
    return i, b


RAD_FREQ = [0x16b, 0x181, 0x198, 0x1b0, 0x1ca, 0x1e5, 0x202, 0x220, 0x241, 0x263, 0x287, 0x2ae]
AMD_FREQ = [340, 363, 385, 408, 432, 458, 485, 514, 544, 577, 611, 647]

# ---------- RAD v1.0 ----------
rad = bytearray(b"RAD by REALiTY!!")
rad += bytes([0x10, 6])                                    # wersja 1.0, speed 6, 50 Hz
inst = [0x01, 0x01, 0x00, 0x14, 0xF4, 0xF4, 0x47, 0x77, 0x00, 0x00, 0x00]   # op0=nosna, op1=modulator; [8]=feedback/polaczenie
rad += bytes([1]) + bytes(inst) + bytes([0])               # instrument 1, koniec listy
rad += bytes([1, 0])                                       # dlugosc listy pozycji = 1, wzorzec 0
table_at = len(rad)
rad += bytes(64)                                           # 32 offsety wzorcow
pat_at = len(rad)
lines = {}
for i, n in enumerate(MELODY):
    lines.setdefault(i * ROWS_PER_NOTE, []).append((0, SCALE[n]))
for row, f in BASS.items():
    lines.setdefault(row, []).append((1, f))
lines[63] = [(0, None)]                                    # ostatnia linia: key off
body = bytearray()
last_line = max(lines)
for row in sorted(lines):
    body.append(row | (0x80 if row == last_line else 0))
    notes = lines[row]
    for k, (ch, f) in enumerate(notes):
        body.append(ch | (0x80 if k == len(notes) - 1 else 0))
        if f is None:
            body += bytes([0x0F, 0x00])                    # key off, bez instrumentu
        else:
            idx, blk = best(RAD_FREQ, f)
            body += bytes([(blk << 4) | (idx + 1), 0x10])  # instrument 1, bez efektu
rad[table_at:table_at + 2] = struct.pack("<H", pat_at)
rad += body
(here / "TUNE.RAD").write_bytes(bytes(rad))
print(f"TUNE.RAD: {len(rad)} B")

# ---------- RAS: RAD v1.0 z opisem probek PCM (flaga 0x80 + tekst), jak w plikach Reality "...PCM.RAS" ----------
ras = bytearray(rad[:17]) + bytes([rad[17] | 0x80]) + b"\x01PCM/drum.wav\x1f\x18\x01PCM/snare.wav\x00" + bytes(rad[18:])
# offset wzorca w tabeli (32 x u16) przesuwa sie o dlugosc opisu
shift = len(ras) - len(rad)
tab = table_at + shift
ras[tab:tab + 2] = struct.pack("<H", pat_at + shift)
(here / "TUNE.RAS").write_bytes(bytes(ras))
print(f"TUNE.RAS: {len(ras)} B")

# ---------- AMD (niespakowany, wersja 0x10) ----------
amd = bytearray()
amd += b"ADLIB PLAYER TEST".ljust(24, b"\0") + b"WpfApp".ljust(24, b"\0")
f_order = [0x01, 0x14, 0x00, 0xF4, 0xF4, 0x01, 0x00, 0x47, 0x77, 0x00, 0x00]   # kolejnosc pol pliku (patrz trk.c: data[1],[9],[3],[5],[7],[2],[10],[4],[6],[8],[0])
data = [0] * 11
data[0] = 0x00      # C0
data[1] = 0x01      # mod 20
data[2] = 0x01      # car 23
data[3] = 0xF4      # mod 60
data[4] = 0xF4      # car 63
data[5] = 0x77      # mod 80
data[6] = 0x47      # car 83
data[7] = 0x00      # mod E0
data[8] = 0x00      # car E3
data[9] = 0x14      # mod 40
data[10] = 0x00     # car 43
f_order = [data[1], data[9], data[3], data[5], data[7], data[2], data[10], data[4], data[6], data[8], data[0]]
amd += b"TEST".ljust(23, b"\0") + bytes(f_order)
for _ in range(25):
    amd += bytes(23 + 11)
amd += bytes([1, 0])                                       # dlugosc listy 1, liczba wzorcow - 1 = 0
order = bytearray(128)
amd += order
amd += b"<o\xefQU\xeeRoR" + bytes([0x10])                  # sygnatura i wersja (niespakowany)
assert len(amd) == 1072, len(amd)
cells = [[(0, 0, 0)] * 9 for _ in range(64)]               # (nuta, inst, ...)
events = {}
for i, n in enumerate(MELODY):
    events[(i * ROWS_PER_NOTE, 0)] = SCALE[n]
for row, f in BASS.items():
    events[(row, 1)] = f
pat = bytearray()
for row in range(64):
    for ch in range(9):
        f = events.get((row, ch))
        if f is None:
            pat += b"\0\0\0"
        else:
            idx, blk = best(AMD_FREQ, f)
            pat += bytes([0, 0x10 | 0, ((idx + 1) << 4) | (blk << 1)])   # bez efektu, instrument 1
amd += pat
(here / "TUNE.AMD").write_bytes(bytes(amd))
print(f"TUNE.AMD: {len(amd)} B")
