"""Generuje wlasne testowe pliki ProTracker (M.K., 4 kanaly): TEST.MOD i FINETUNE.MOD.

Nie uzywa cudzej muzyki. Probki: sinus (petla), pila (petla), prostokat (petla), szum LFSR (bez petli).
Wzorce testuja efekty: 0 arpeggio, 1/2 slide, 3 tone porta, 4 vibrato, 6 vibrato+volslide, 9 sample offset,
A volslide, B/D (koniec wzorca), C glosnosc, E1/E2/EA/EB fine, E9 retrigger, EC note cut, ED note delay, F (speed/BPM).
Tempo: speed 6, BPM 125 => tick 20 ms, wzorzec 64 wierszy = 7,68 s.

FINETUNE.MOD: jeden kanal, ta sama nuta C-2 dwa razy: probka z finetune 0, potem z finetune -8 (bajt 8 w naglowku).
Test w C# mierzy czestotliwosc PCM obu fragmentow (stosunek ~ 2^(-8/96)).

    python tools/modplayer/make-mod.py            # zapisuje TEST.MOD i FINETUNE.MOD obok skryptu
"""
import math
import pathlib
import struct

NOTES = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"]
# Okresy Amiga (ProTracker, finetune 0) dla C-1..B-3 (36 pozycji).
PERIODS = [856, 808, 762, 720, 678, 640, 604, 570, 538, 508, 480, 453,
           428, 404, 381, 360, 339, 320, 302, 285, 269, 254, 240, 226,
           214, 202, 190, 180, 170, 160, 151, 143, 135, 127, 120, 113]
SPEED, BPM = 6, 125
ROWS = 64


def note(name, octave):
    """Indeks nuty: C-1 = 0 (np. note('C-', 2) = 12)."""
    return NOTES.index(name) + (octave - 1) * 12


def cell(n=None, smp=0, fx=0, par=0):
    """n: indeks nuty (0 = C-1) albo None (brak nuty)."""
    period = PERIODS[n] if n is not None else 0
    return (smp, period, fx, par)


def empty():
    return [cell() for _ in range(4)]


def sine_sample():
    return bytes(int(round(127 * math.sin(2 * math.pi * i / 1024))) & 0xFF for i in range(1024))


def saw_sample():
    return bytes((i - 128) & 0xFF for i in range(256))


def square_sample():
    return bytes((100 if i < 64 else -100) & 0xFF for i in range(128))


def noise_sample():
    lfsr, out = 0xACE1, bytearray()
    for _ in range(512):
        bit = (lfsr ^ (lfsr >> 2) ^ (lfsr >> 3) ^ (lfsr >> 5)) & 1
        lfsr = (lfsr >> 1) | (bit << 15)
        out.append(((lfsr & 0xFF) - 128) & 0xFF)
    return bytes(out)


# indeks -> (nazwa, dane, glosnosc, petla: (start, dlugosc) w bajtach; dlugosc <= 2 => brak petli, finetune 0..15)
SAMPLES = {
    1: ("SINUS", sine_sample(), 48, (0, 1024), 0),
    2: ("PILA", saw_sample(), 40, (0, 256), 0),
    3: ("PROSTOKAT", square_sample(), 32, (0, 128), 0),
    4: ("SZUM", noise_sample(), 56, (0, 0), 0),
}

# FINETUNE.MOD: ten sam prostokat dwa razy; druga probka ma finetune -8 (nibble 8)
FINETUNE_SAMPLES = {
    1: ("FT0", square_sample(), 64, (0, 128), 0),
    2: ("FT-8", square_sample(), 64, (0, 128), 8),
}


def pattern_0():
    rows = [empty() for _ in range(ROWS)]
    rows[0][3] = cell(fx=0xF, par=SPEED)            # F06: speed 6 (bez zmiany tempa)
    rows[0][2] = cell(fx=0xF, par=BPM)             # F7D: 125 BPM
    melody = [0, 2, 4, 2, 0, 2, 4, 7, 5, 4, 2, 4, 0, 0, 2, 0]
    for i, n in enumerate(melody):                  # kanal 1: melodia co 4 wiersze
        rows[i * 4][0] = cell(12 + n, smp=1)        # indeks nuty 12 = C-2
    for r in range(0, ROWS, 8):                     # kanal 2: bas co 8 wierszy
        rows[r][1] = cell(note("C-", 1), smp=3)
    for r in range(0, ROWS, 16):                    # kanal 3: uderzenia szumu
        rows[r][2] = cell(note("C-", 3), smp=4)
    rows[32][3] = cell(note("C-", 2), smp=2, fx=0xC, par=0x30)  # C30: glosnosc 48
    return rows


def pattern_1():
    rows = [empty() for _ in range(ROWS)]
    rows[0][0] = cell(note("C-", 2), smp=1)
    rows[8][0] = cell(note("G-", 2), fx=0x3, par=0x04)          # tone porta do G-2
    rows[16][1] = cell(note("A-", 2), smp=2, fx=0x4, par=0x46)  # vibrato speed 4, depth 6
    rows[24][1] = cell(fx=0x4, par=0x00)                        # vibrato trwa (bez zmiany)
    rows[0][2] = cell(note("C-", 3), smp=3, fx=0x1, par=0x03)   # slide w gore
    rows[32][2] = cell(fx=0x2, par=0x02)                        # slide w dol
    rows[0][3] = cell(note("C-", 2), smp=2, fx=0xA, par=0x01)   # volslide w dol
    rows[32][3] = cell(fx=0x6, par=0x21)                        # vibrato + volslide
    rows[40][3] = cell(fx=0xF, par=SPEED)                       # F06 w srodku piosenki (bez zmiany)
    rows[4][0] = cell(fx=0xE, par=0x31)                         # E31: glissando wlaczone przed porta w wierszu 8
    rows[40][2] = cell(fx=0xE, par=0x41)                        # E41: vibrato z przebiegiem prostokatnym
    rows[44][2] = cell(fx=0x4, par=0x34)                        # 4 34: vibrato (predkosc 3, glebokosc 4)
    rows[44][3] = cell(fx=0xE, par=0x72)                        # E72: tremolo z przebiegiem prostokatnym
    rows[48][3] = cell(fx=0x7, par=0x46)                        # 7 46: tremolo (predkosc 4, glebokosc 6)
    return rows


def pattern_2():
    rows = [empty() for _ in range(ROWS)]
    rows[0][0] = cell(note("C-", 2), smp=1, fx=0x0, par=0x37)   # arpeggio +3 +7
    rows[16][1] = cell(note("C-", 2), smp=2, fx=0x9, par=0x01)  # sample offset 256
    rows[32][1] = cell(note("A-", 2), smp=2, fx=0xC, par=0x20)  # glosnosc 32
    rows[24][2] = cell(note("E-", 2), smp=3, fx=0xE, par=0x93) # retrigger co 3 ticki
    rows[40][2] = cell(note("G-", 2), smp=3, fx=0xE, par=0xC3) # ciecie nuty po 3 tickach
    rows[48][3] = cell(note("C-", 3), smp=4, fx=0xE, par=0xD3) # opoznienie nuty o 3 ticki
    rows[56][3] = cell(fx=0xE, par=0x60)                        # E60: poczatek petli wzorca (wiersz 56, kanal 4)
    rows[60][3] = cell(fx=0xE, par=0x62)                        # E62: powroc do wiersza 56 dwa razy (wiersze 56-60 graja 3 razy)
    return rows


def pattern_3():
    rows = [empty() for _ in range(ROWS)]
    rows[0][0] = cell(note("C-", 2), smp=1, fx=0xE, par=0x12)   # E1x: fine slide w gore
    rows[8][0] = cell(fx=0xE, par=0xA1)                         # EAx: fine volslide w gore
    rows[16][0] = cell(fx=0xE, par=0xB1)                        # EBx: fine volslide w dol
    rows[4][1] = cell(note("F-", 2), smp=2)
    rows[12][2] = cell(note("A-", 2), smp=3, fx=0xE, par=0x22)  # E2x: fine slide w dol
    rows[32][3] = cell(note("C-", 2), smp=4)
    rows[20][3] = cell(fx=0xE, par=0x01)                        # E01: filtr (ignorowany)
    rows[24][2] = cell(fx=0xE, par=0x80)                        # E80: pan (ignorowany w MOD, kod 8 nie jest w ProTrackerze)
    rows[63][3] = cell(fx=0xD, par=0x00)                        # D00: koniec wzorca (zawijanie)
    return rows


PATTERNS = [pattern_0(), pattern_1(), pattern_2(), pattern_3()]
ORDER = [0, 1, 2, 3]


def finetune_patterns():
    p0 = [empty() for _ in range(ROWS)]
    p1 = [empty() for _ in range(ROWS)]
    p0[0][0] = cell(note("C-", 2), smp=1)
    p1[0][0] = cell(note("C-", 2), smp=2)
    return [p0, p1]


def pattern_bytes(rows):
    out = bytearray()
    for row in rows:
        for smp, period, fx, par in row:
            out += bytes([(smp & 0xF0) | ((period >> 8) & 0x0F), period & 0xFF, ((smp & 0x0F) << 4) | (fx & 0x0F), par & 0xFF])
    return bytes(out)


def build(title, samples, patterns, order):
    """Zwraca bajty pliku .MOD: naglowek 1084 B, wzorce (1024 B kazdy), dane probek."""
    header = bytearray(title.encode("ascii").ljust(20, b"\0"))
    for i in range(1, 32):
        if i in samples:
            name, data, vol, (ls, ll), ft = samples[i]
            loop_words = ll // 2 if ll > 2 else 1
            header += name.encode("ascii").ljust(22, b"\0")
            header += struct.pack(">HBBHH", len(data) // 2, ft, vol, ls // 2 if ll > 2 else 0, loop_words)
        else:
            header += b"\0" * 22 + struct.pack(">HBBHH", 0, 0, 0, 0, 1)
    header += bytes([len(order), 0x7F])
    order_table = bytearray(128)
    order_table[:len(order)] = bytes(order)
    header += order_table + b"M.K."
    body = bytearray()
    for rows in patterns:
        body += pattern_bytes(rows)
    for i in range(1, 32):
        if i in samples:
            body += samples[i][1]
    return bytes(header + body)


def song_rows(order, patterns):
    """Liczba wierszy w jednej pelnej petli piosenki, symulacja jak w modplay.c: E6x zapetla od E60 tego kanalu
    (x powrotow), Dxx przerywa wzorzec. Pozostale efekty nie zmieniaja kolejnosci wierszy."""
    loop_row, loop_cnt = [0] * 4, [0] * 4
    pos, row, count = 0, 0, 0
    while True:
        count += 1
        brk = None
        nxt = None
        for c, (_smp, _period, fx, par) in enumerate(patterns[order[pos]][row]):
            x, y = par >> 4, par & 0x0F
            if fx == 0xD:
                brk = x * 10 + y
            if fx == 0xE and x == 6:
                if y == 0:
                    loop_row[c] = row
                else:
                    loop_cnt[c] = y if loop_cnt[c] == 0 else loop_cnt[c] - 1
                    if loop_cnt[c]:
                        nxt = (pos, loop_row[c])
        if nxt is None:
            nxt = (pos + 1, brk) if brk is not None else (pos, row + 1)
        if nxt[1] >= ROWS:
            nxt = (nxt[0] + 1, 0)
        pos, row = nxt[0] % len(order), nxt[1]
        if (pos, row) == (0, 0):
            return count


def loop_seconds(order, patterns):
    """Czas pelnej petli piosenki w sekundach (wiersz = SPEED * 2,5 / BPM s)."""
    return song_rows(order, patterns) * SPEED * 2.5 / BPM


if __name__ == "__main__":
    here = pathlib.Path(__file__).parent
    test = build("MODPLAY TEST", SAMPLES, PATTERNS, ORDER)
    (here / "TEST.MOD").write_bytes(test)
    print(f"TEST.MOD: {len(test)} B, {len(ORDER)} pozycji, {song_rows(ORDER, PATTERNS)} wierszy w petli, "
          f"oczekiwany czas petli {loop_seconds(ORDER, PATTERNS):.2f} s")
    fine = build("MODPLAY FINETUNE", FINETUNE_SAMPLES, finetune_patterns(), [0, 1])
    (here / "FINETUNE.MOD").write_bytes(fine)
    print(f"FINETUNE.MOD: {len(fine)} B, 2 pozycje, probka ft 0 i ft -8 (C-2)")
