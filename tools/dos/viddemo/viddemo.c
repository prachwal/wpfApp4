/* VIDDEMO.EXE - dema kart graficznych IBM PC: CGA, MDA, Hercules, EGA i VGA.
 * DOS 8086, Open Watcom -0 -ms.
 *
 * Uzycie: VIDDEMO [KARTA | SEKCJA ...] [/T=sekundy] [/K]
 *   bez argumentow   wszystkie wykryte karty (EGA, VGA, CGA, MDA, Hercules)
 *   KARTA            wszystkie sekcje karty: CGA, MDA, Hercules, EGA, VGA
 *   SEKCJA           jedna sekcja KARTA.EKRAN (bez rozroznienia wielkosci liter):
 *     CGA.TEXT  tekst 80x25 i 40x25: atrybuty, miganie, przewijanie, wygaszenie
 *     CGA.G320  grafika 320x200: cztery pasy, palety, tryb 5
 *     CGA.G640  grafika 640x200: siatka, szachownica, kolor pierwszego planu
 *     MDA.TEXT  tekst 80x25: atrybuty, podkreslenie, miganie, przewijanie, wygaszenie
 *     HERCULES.TEXT tekst 80x25 na karcie Hercules
 *     HERCULES.G348 grafika 720x348, ramka i banki VRAM
 *     EGA.TEXT  tekst 80x25: atrybuty, miganie przez BIOS, paleta z 64 kolorow
 *     EGA.G320  grafika 320x200, 16 kolorow (tryb 0Dh)
 *     EGA.G640  grafika 640x200, 16 kolorow (tryb 0Eh)
 *     EGA.G350  grafika 640x350, 16 kolorow (tryb 10h): zapis, XOR, maska, odczyt, paleta
 *     VGA.TEXT  tekst 80x25 (9x16): atrybuty, miganie, DAC
 *     VGA.G12   grafika 640x480, 16 kolorow (tryb 12h): zapis, odczyt, DAC
 *     VGA.G13   grafika 320x200, 256 kolorow (tryb 13h): paleta BIOS, gradient DAC
 *     VGA.MODEX Mode X 320x240: nielancuchowy zapis przez maske plaszczyzn
 *   Argumenty wykonuja sie po kolei: VIDDEMO EGA.G350 CGA.G640 EGA.TEXT to sekwencja.
 *   Sama nazwa karty rozwija sie do jej sekcji; mieszanie jest dozwolone.
 *   VIDDEMO LIST     wypisuje sekcje z opisem i konczy bez zmiany trybu wideo.
 *   VIDDEMO VER      (albo /V, -V) wypisuje wersje i date kompilacji.
 *   /T=sekundy       czas kazdego ekranu, 1..60 (domyslnie 2).
 *   /K               kazdy ekran czeka na klawisz (do ogladania); kroki animacji (przewijanie) zostaja czasowe.
 * Dowolny klawisz przechodzi dalej, Esc konczy. Wszystkie argumenty sa sprawdzane przed zmiana trybu:
 * zly argument albo opcja -> komunikat i uzycie, kod 2; karta nie wykryta -> komunikat, kod 1.
 * Sekcja z samotestami konczy sie linia "ID OK" albo "ID FAIL", cala karta dodatkowo "KARTA OK" / "KARTA FAIL".
 * Kod wyjscia: 0 gdy wszystkie samotesty przeszly, 1 gdy ktorykolwiek nie przeszedl.
 * Tryby ustawia BIOS (INT 10h); rejestry kart (3D8h/3D9h, 3B8h, CRTC R12/R13, kontroler grafiki EGA 3CEh) i VRAM sa pisane wprost.
 * Program graficzny pelnoekranowy, wiec nie uzywa biblioteki TUI (ta zaklada 80x25 pod B800h). */
#include <conio.h>
#include <dos.h>
#include <i86.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef unsigned char u8;

/* Wersja: podbijaj przy kazdej zmianie dema. Test VidDemoTests czyta ja z tego pliku i sprawdza, czy obraz dysku ma swiezy plik. */
#define VIDDEMO_VERSION "1.4"
static const char build_stamp[] = __DATE__ " " __TIME__;

#define TICKS (*(volatile unsigned far *)MK_FP(0x40, 0x6C)) /* licznik tikow BIOS, 18,2 Hz */
#define EQUIP (*(u8 far *)MK_FP(0x40, 0x10))                /* bity 4-5: 11 = karta mono, 10 = kolor 80x25 */
#define SCREEN_TICKS 36                                     /* 2 s: domyslny czas ekranu (/T) */
#define MAX_LOG 128
#define MAX_ITEMS 256

enum { CARD_CGA, CARD_MDA, CARD_HERCULES, CARD_EGA, CARD_VGA, CARD_COUNT };
static const char *const card_names[CARD_COUNT] = { "CGA", "MDA", "HERCULES", "EGA", "VGA" };

static u8 far *vram;
static int cols = 80;
static u8 orig_mode, orig_equip;
static unsigned screen_ticks = SCREEN_TICKS;
static int keep_open;
static int cga_ok, mda_ok, hercules_ok, ega_ok, vga_ok;
static const char *mono_label = "MDA";
static int fails;
static char log_lines[MAX_LOG][64];
static int log_count, log_dropped;
static const char hex[] = "0123456789ABCDEF";

/* ---- wspolne ---- */

static void bios_mode(u8 mode) { union REGS r; r.h.ah = 0; r.h.al = mode; int86(0x10, &r, &r); }

static void setmode(u8 mode)
{
    union REGS r;
    bios_mode(mode);
    r.h.ah = 1; r.x.cx = 0x2000; int86(0x10, &r, &r); /* ukryj kursor */
    cols = 80;
}

static void restore(void) { EQUIP = orig_equip; bios_mode(orig_mode); }

static void abort_run(void) { restore(); puts("Przerwano."); exit(0); }

/* Odczyt klawisza. Klawisz rozszerzony ma dwa kody (0 albo E0h, potem kod skanowania): drugi zjadamy, wynik 0. */
static int read_key(void)
{
    int k = getch();
    if (k == 0 || k == 0xE0) { getch(); return 0; }
    return k;
}

/* Czeka podana liczbe tikow; klawisz skraca czekanie, Esc sprzata i konczy program. */
static void hold(unsigned ticks)
{
    unsigned start = TICKS;
    while ((unsigned)(TICKS - start) < ticks) {
        if (!kbhit()) continue;
        if (read_key() == 27) abort_run();
        return;
    }
}

/* Czekanie na klawisz (tryb /K). */
static void wait_key(void)
{
    while (!kbhit()) { }
    if (read_key() == 27) abort_run();
}

/* Pauza miedzy ekranami i etapami: czasowa (ticks) albo, z /K, do klawisza. Kroki animacji uzywaja hold() wprost. */
static void beat(unsigned ticks) { if (keep_open) wait_key(); else hold(ticks); }

static void put(int x, int y, u8 attr, const char *s)
{
    u8 far *p = vram + (unsigned)(y * cols + x) * 2;
    while (*s) { *p++ = (u8)*s++; *p++ = attr; }
}

static void fill(u8 ch, u8 attr, unsigned cells)
{
    u8 far *p = vram;
    while (cells--) { *p++ = ch; *p++ = attr; }
}

/* Log wyswietlany na koncu. Przy przepelnieniu liczy pominiete wiersze (kod wyjscia liczy sie osobno). */
static void log_add(const char *text)
{
    if (log_count >= MAX_LOG) { log_dropped++; return; }
    strncpy(log_lines[log_count], text, sizeof log_lines[0] - 1);
    log_lines[log_count][sizeof log_lines[0] - 1] = 0;
    log_count++;
}

static void result(const char *card, int ok, const char *text)
{
    char line[64];
    if (!ok) fails++;
    sprintf(line, "%s %s: %.48s", ok ? "[ OK ]" : "[FAIL]", card, text);
    log_add(line);
}

static void done_line(const char *name, int ok)
{
    char line[64];
    sprintf(line, "%s %s", name, ok ? "OK" : "FAIL");
    log_add(line);
}

/* Rejestr kursora R15 ukladu 6845 da sie zapisac i odczytac: tak wykrywa sie karte pod 3B4h (mono) albo 3D4h (kolor). */
static int crtc_present(unsigned port)
{
    u8 old, value;
    outp(port, 0x0F); old = (u8)inp(port + 1);
    outp(port + 1, 0x5A); value = (u8)inp(port + 1);
    outp(port + 1, old);
    return value == 0x5A;
}

static int ega_present(void)
{
    union REGS r;
    r.h.ah = 0x12; r.h.bl = 0x10; int86(0x10, &r, &r);
    return r.h.bl != 0x10;
}

static int bit_toggles(unsigned port, u8 mask)
{
    unsigned i; int seen = 0;
    for (i = 0; i < 60000u && seen != 3; i++) seen |= (inp(port) & mask) ? 1 : 2;
    return seen == 3;
}

static void crtc_start(unsigned port, unsigned cell)
{
    outp(port, 12); outp(port + 1, cell >> 8);
    outp(port, 13); outp(port + 1, cell & 0xFF);
}

/* Tabela 16 kolorow tekstu x 16 wartosci starszego nibble atrybutu (tlo; bit 7 = miganie albo jasne tlo). */
static void attr_table(const char *title)
{
    int f, b; char cell[5];
    fill(' ', 0x07, 2000);
    put(0, 0, 0x0F, title);
    put(8, 2, 0x07, "kolor tekstu 0-F w prawo, starszy nibble atrybutu 0-F w dol");
    cell[0] = ' '; cell[3] = ' '; cell[4] = 0;
    for (b = 0; b < 16; b++)
        for (f = 0; f < 16; f++) {
            cell[1] = hex[b]; cell[2] = hex[f];
            put(8 + f * 4, 4 + b, (u8)((b << 4) | f), cell);
        }
}

/* Przewijanie sprzetowe: adres startu CRTC (R12/R13) przesuwa okno po pamieci bez kopiowania. */
static void scroll_demo(unsigned port, int rows, int steps, int mono)
{
    int y, s; char line[64];
    fill(' ', 0x07, (unsigned)rows * 80);
    for (y = 0; y < rows; y++) {
        sprintf(line, "wiersz %02d  przewijanie sprzetowe: adres startu R12/R13", y);
        put(4, y, (u8)(mono ? ((y & 1) ? 0x0F : 0x07) : 1 + y % 15), line);
    }
    beat(18);
    for (s = 1; s <= steps; s++) { crtc_start(port, (unsigned)s * 80); hold(2); }
    beat(18);
    crtc_start(port, 0);
}

/* ---- CGA ---- */

static void cga_plot320(int x, int y, u8 color)
{
    u8 far *p = vram + ((y & 1) ? 0x2000 : 0) + (unsigned)(y >> 1) * 80 + (x >> 2);
    int shift = (3 - (x & 3)) * 2;
    *p = (u8)((*p & ~(3 << shift)) | (color << shift));
}

static void cga_plot640(int x, int y) { vram[((y & 1) ? 0x2000 : 0) + (unsigned)(y >> 1) * 80 + (x >> 3)] |= (u8)(0x80 >> (x & 7)); }

/* Ramka 1 px wokol calego rastra 320x200 (0..319, 0..199); wywolywac jako ostatnie rysowanie ekranu. */
static void cga_border320(u8 color)
{
    int i;
    for (i = 0; i < 320; i++) { cga_plot320(i, 0, color); cga_plot320(i, 199, color); }
    for (i = 0; i < 200; i++) { cga_plot320(0, i, color); cga_plot320(319, i, color); }
}

/* Ramka 1 px wokol calego rastra 640x200 kolorem pierwszego planu (3D9h); bity sie tylko ustawiaja. */
static void cga_border640(void)
{
    int i;
    for (i = 0; i < 640; i++) { cga_plot640(i, 0); cga_plot640(i, 199); }
    for (i = 0; i < 200; i++) { cga_plot640(0, i); cga_plot640(639, i); }
}

/* Wspolny start sekcji CGA: bity wyposazenia BIOS na 80x25 kolor i segment VRAM. */
static void cga_enter(void)
{
    EQUIP = (u8)((orig_equip & 0xCF) | 0x20);
    vram = (u8 far *)MK_FP(0xB800, 0);
}

static void cga_text(void)
{
    int x, c; char line[24];

    cga_enter();
    result("CGA", crtc_present(0x3D4), "rejestr CRTC R15 zapis/odczyt");
    result("CGA", bit_toggles(0x3DA, 0x08), "3DAh: bit powrotu pionowego zmienia sie");

    /* tekst 80x25: atrybuty, miganie albo jasne tlo */
    setmode(3);
    attr_table("CGA tekst 80x25: bit 7 atrybutu = miganie (3D8h = 29h)");
    beat(screen_ticks);
    outp(0x3D8, 0x09);
    put(0, 0, 0x0F, "CGA tekst 80x25: bit 7 atrybutu = jasne tlo (3D8h = 09h)");
    beat(screen_ticks);
    outp(0x3D8, 0x29);

    /* tekst 40x25 */
    setmode(1); cols = 40;
    put(0, 0, 0x0F, "CGA tekst 40x25 (tryb 1)");
    for (c = 0; c < 16; c++) {
        sprintf(line, " kolor %c ", hex[c]);
        put(2, 4 + c, (u8)(c ? c : 0x70), line);
        for (x = 12; x < 38; x++) { vram[((4 + c) * 40 + x) * 2] = 0xDB; vram[((4 + c) * 40 + x) * 2 + 1] = (u8)c; }
    }
    beat(screen_ticks);

    /* przewijanie sprzetowe i wygaszenie obrazu */
    setmode(3);
    scroll_demo(0x3D4, 50, 25, 0);
    fill(' ', 0x07, 2000);
    put(4, 12, 0x0E, "wygaszenie obrazu na 1 s (3D8h bit 3 = 0), potem powrot");
    beat(18);
    outp(0x3D8, 0x21);
    beat(18);
    outp(0x3D8, 0x29);
    beat(18);
}

static void cga_g320(void)
{
    int y; u8 far *row;

    cga_enter();
    setmode(4);
    outp(0x3D9, 0x20);                                   /* paleta 1: cyjan, magenta, bialy */
    for (y = 0; y < 200; y++) {
        row = vram + ((y & 1) ? 0x2000 : 0) + (unsigned)(y >> 1) * 80;
        _fmemset(row, 0x00, 20); _fmemset(row + 20, 0x55, 20); _fmemset(row + 40, 0xAA, 20); _fmemset(row + 60, 0xFF, 20);
    }
    result("CGA", vram[30] == 0x55 && vram[0x2000 + 70] == 0xFF, "VRAM 320x200 zapis/odczyt, oba banki");
    for (y = 0; y < 200; y++) cga_plot320(y + (y >> 1), y, 2);
    cga_border320(3);
    beat(screen_ticks);
    outp(0x3D9, 0x11); beat(screen_ticks);               /* paleta 0 + intensywnosc + niebieskie tlo */
    outp(0x3D9, 0x30); beat(screen_ticks);               /* paleta 1 + intensywnosc */
    outp(0x3D9, 0x00); outp(0x3D8, 0x0E);                /* tryb 5: cyjan, czerwony, bialy */
    beat(screen_ticks);
}

static void cga_g640(void)
{
    static const u8 foregrounds[] = { 0x0F, 0x0A, 0x0E, 0x0C };
    int x, y, c;

    cga_enter();
    setmode(6);
    for (x = 0; x < 640; x++) for (y = 50; y < 200; y += 50) cga_plot640(x, y);
    for (y = 0; y < 200; y++) {
        for (x = 160; x < 640; x += 160) cga_plot640(x, y);
        cga_plot640(y * 3, y);
    }
    for (y = 10; y < 40; y++) for (x = 20 + (y & 1); x < 140; x += 2) cga_plot640(x, y);
    cga_border640();
    /* ramka: piksel (0,0) w banku 0 i (639,1) w banku 1 (nieparzysty wiersz) */
    result("CGA", (vram[0] & 0x80) != 0 && (vram[0x2000 + 79] & 0x01) != 0, "VRAM 640x200: piksele ramki w obu bankach");
    for (c = 0; c < 4; c++) { outp(0x3D9, foregrounds[c]); beat(18); }
}

/* ---- MDA ---- */

static void mda_text(void)
{
    static const struct { u8 attr; const char *name; } samples[] = {
        { 0x07, "07 normalny" }, { 0x0F, "0F jasny" }, { 0x01, "01 podkreslony" }, { 0x09, "09 jasny podkreslony" },
        { 0x70, "70 odwrocony" }, { 0x87, "87 migajacy" }, { 0x8F, "8F jasny migajacy" }, { 0xF0, "F0 odwrocony + bit 7" },
        { 0x00, "00 ukryty" }
    };
    int i, x;

    EQUIP = (u8)(orig_equip | 0x30);
    vram = (u8 far *)MK_FP(0xB000, 0);
    result(mono_label, crtc_present(0x3B4), "rejestr CRTC R15 zapis/odczyt");
    result(mono_label, bit_toggles(0x3BA, 0x01), "3BAh: bit synchronizacji poziomej zmienia sie");

    setmode(7);
    fill(' ', 0x07, 2000);
    put(0, 0, 0x0F, mono_label);
    put(0, 1, 0x0F, "tekst 80x25: atrybuty, podkreslenie, miganie, przewijanie");
    for (i = 0; i < (int)(sizeof samples / sizeof samples[0]); i++) {
        put(4, 3 + i * 2, 0x07, samples[i].name);
        put(30, 3 + i * 2, samples[i].attr, " Przykladowy tekst mono 0123456789 ");
    }
    /* znaki ramek C0h-DFh: dziewiata kolumna komorki powiela osma, wiec linie sa ciagle */
    for (x = 4; x < 76; x++) { vram[(22 * 80 + x) * 2] = 0xCD; vram[(23 * 80 + x) * 2] = 0xDB; }
    vram[(21 * 80 + 4) * 2] = 'Z'; vram[(21 * 80 + 4) * 2 + 1] = 0x07;
    result(mono_label, vram[(21 * 80 + 4) * 2] == 'Z' && vram[(22 * 80 + 4) * 2] == 0xCD, "VRAM B000h zapis/odczyt");
    beat(screen_ticks);
    outp(0x3B8, 0x09);
    put(0, 0, 0x0F, "tryb tekstowy: bit 7 jako jasne tlo");
    beat(screen_ticks);
    outp(0x3B8, 0x29);

    scroll_demo(0x3B4, 25, 10, 1);                       /* 4 KiB = 2048 komorek: okno zawija sie na poczatek pamieci */
    fill(' ', 0x07, 2000);
    put(4, 12, 0x0F, "wygaszenie obrazu na 1 s (3B8h bit 3 = 0), potem powrot");
    beat(18);
    outp(0x3B8, 0x21);
    beat(18);
    outp(0x3B8, 0x29);
    beat(18);
    EQUIP = orig_equip;
}

static void hercules_text(void)
{
    mono_label = "HERCULES";
    mda_text();
    mono_label = "MDA";
}

static void hercules_plot(unsigned x, unsigned y, u8 on)
{
    unsigned offset = (y & 3) * 0x2000u + (y >> 2) * 90u + (x >> 3);
    u8 mask = (u8)(0x80u >> (x & 7));
    if (on) vram[offset] |= mask;
    else vram[offset] &= (u8)~mask;
}

static void hercules_graphics(void)
{
    unsigned x, y;
    unsigned i;
    u8 far *memory = (u8 far *)MK_FP(0xB000, 0);
    union REGS r;

    EQUIP = (u8)(orig_equip | 0x30);
    setmode(7);
    vram = memory;
    outp(0x3BF, 0x01);                 /* odblokuj strone 0 */
    for (i = 0; i < 16; i++) { outp(0x3B4, (u8)i); outp(0x3B5, (u8)(i == 1 ? 0x5A : 0)); }
    outp(0x3B4, 0); outp(0x3B5, 0x61); /* 90 znakow + wygaszenie */
    outp(0x3B4, 1); outp(0x3B5, 0x5A);
    outp(0x3B4, 4); outp(0x3B5, 0x19);
    outp(0x3B4, 6); outp(0x3B5, 0x19);
    outp(0x3B4, 7); outp(0x3B5, 0x19);
    outp(0x3B4, 9); outp(0x3B5, 0x0D);
    outp(0x3B4, 12); outp(0x3B5, 0);
    outp(0x3B4, 13); outp(0x3B5, 0);
    outp(0x3B8, 0x0B);                 /* grafika + ekran wlaczony */
    for (i = 0; i < 32768u; i++) memory[i] = 0;
    for (y = 0; y < 348; y++) {
        for (x = 0; x < 720; x++) {
            if (x == 0 || x == 719 || y == 0 || y == 347 || ((x + y) % 64u < 4u)) hercules_plot(x, y, 1);
        }
    }
    for (x = 20; x < 700; x += 20) for (y = 20; y < 328; y++) hercules_plot(x, y, 1);
    for (y = 24; y < 328; y += 24) for (x = 20; x < 700; x++) hercules_plot(x, y, 1);
    result("HERCULES", crtc_present(0x3B4), "rejestr CRTC R15 zapis/odczyt");
    result("HERCULES", bit_toggles(0x3BA, 0x80), "3BAh bit 7: zmiana poza synchronizacja pionowa");
    result("HERCULES", (memory[0] & 0x80) != 0 && (memory[0x2000] & 0x80) != 0 && (memory[0x7E95] & 0x01) != 0,
           "VRAM 32 KiB, pierwszy piksel i ostatni bank");
    beat(screen_ticks);
    r.h.ah = 0; r.h.al = 7; int86(0x10, &r, &r);
    outp(0x3B8, 0x29);
    outp(0x3BF, 0x00);
    vram = memory;
    fill(' ', 0x07, 2000);
    EQUIP = orig_equip;
}

/* ---- EGA ---- */

/* Rampy czerwieni, zieleni, niebieskiego i szarosci z 64 kolorow monitora 5154 (bity rgbRGB). */
static const u8 ramp[16] = { 0x00, 0x20, 0x04, 0x24, 0x00, 0x10, 0x02, 0x12, 0x00, 0x08, 0x01, 0x09, 0x00, 0x38, 0x07, 0x3F };

static void gc(u8 index, u8 value) { outp(0x3CE, index); outp(0x3CF, value); }

static void ega_palette(u8 reg, u8 value) { union REGS r; r.x.ax = 0x1000; r.h.bl = reg; r.h.bh = value; int86(0x10, &r, &r); }

static void ega_blink(u8 on) { union REGS r; r.x.ax = 0x1003; r.h.bl = on; int86(0x10, &r, &r); }

/* Napis w trybie graficznym przez BIOS (INT 10h AH=0Eh). */
static void gtext(u8 row, const char *s)
{
    union REGS r;
    r.h.ah = 2; r.h.bh = 0; r.h.dh = row; r.h.dl = 0; int86(0x10, &r, &r);
    while (*s) { r.h.ah = 0x0E; r.h.al = (u8)*s++; r.h.bh = 0; r.h.bl = 0x0F; int86(0x10, &r, &r); }
}

/* 16 pionowych pasow przez set/reset (tryb zapisu 0): kolor idzie z rejestru 0, dane CPU sa pomijane. */
static void ega_bars(int bytes_per_row, int rows)
{
    int c, y, x0, x1;
    gc(1, 0x0F);
    for (c = 0; c < 16; c++) {
        x0 = c * bytes_per_row / 16; x1 = (c + 1) * bytes_per_row / 16;
        gc(0, (u8)c);
        for (y = 0; y < rows; y++) _fmemset(vram + (unsigned)y * bytes_per_row + x0, 0xFF, x1 - x0);
    }
    gc(1, 0);
}

/* Ramka 1 px (kolor 15) wokol calego rastra: pierwszy/ostatni wiersz i pierwsza/ostatnia kolumna bitow.
 * Zapis zastepujacy z set/reset, wiec wielokrotne wywolanie daje ten sam wynik. Rejestry wracaja do domyslnych. */
static volatile u8 latch_sink;
static void ega_border(int bytes_per_row, int rows)
{
    int y;
    gc(0, 0x0F); gc(1, 0x0F); gc(3, 0); gc(5, 0);
    gc(8, 0xFF);
    _fmemset(vram, 0xFF, bytes_per_row);
    _fmemset(vram + (unsigned)(rows - 1) * bytes_per_row, 0xFF, bytes_per_row);
    /* kolumny skrajne: maska bitow zostawia reszte bajtu z zatrzaskow, wiec najpierw odczyt (laduje zatrzaski), potem zapis */
    gc(8, 0x80);
    for (y = 0; y < rows; y++) { u8 far *q = vram + (unsigned)y * bytes_per_row; latch_sink = *q; *q = 0xFF; }
    gc(8, 0x01);
    for (y = 0; y < rows; y++) { u8 far *q = vram + (unsigned)y * bytes_per_row + bytes_per_row - 1; latch_sink = *q; *q = 0xFF; }
    gc(8, 0xFF); gc(1, 0); gc(0, 0);
}

static u8 ega_read_color(unsigned offset)
{
    u8 plane, color = 0;
    for (plane = 0; plane < 4; plane++) { gc(4, plane); if (vram[offset] & 0x80) color |= (u8)(1 << plane); }
    return color;
}

static void ega_text(void)
{
    int c;

    vram = (u8 far *)MK_FP(0xB800, 0);
    setmode(3);
    attr_table("EGA tekst 80x25: bit 7 atrybutu = miganie (INT 10h AX=1003h BL=1)");
    result("EGA", vram[(4 * 80 + 9) * 2] == '0' && vram[(4 * 80 + 9) * 2 + 1] == 0x00, "VRAM tekstu: znak i atrybut na plaszczyznach 0/1");
    beat(screen_ticks);
    ega_blink(0);
    put(0, 0, 0x0F, "EGA tekst 80x25: bit 7 atrybutu = jasne tlo (INT 10h AX=1003h BL=0)");
    beat(screen_ticks);
    ega_blink(1);
    put(0, 0, 0x0F, "EGA tekst 80x25: paleta przemapowana na rampy z 64 kolorow          ");
    for (c = 1; c < 16; c++) ega_palette((u8)c, ramp[c]);
    beat(screen_ticks);
}

static void ega_g320(void)
{
    vram = (u8 far *)MK_FP(0xA000, 0);
    setmode(0x0D);
    ega_bars(40, 184);
    result("EGA", ega_read_color(10 * 40 + 20) == 8, "tryb 0Dh: pas 8 ma kolor 8 (zapis set/reset, odczyt)");
    gtext(24, "EGA 320x200, 16 kolorow (0Dh)");
    ega_border(40, 200);
    beat(screen_ticks);
}

static void ega_g640(void)
{
    vram = (u8 far *)MK_FP(0xA000, 0);
    setmode(0x0E);
    ega_bars(80, 184);
    result("EGA", ega_read_color(10 * 80 + 60) == 12, "tryb 0Eh: pas 12 ma kolor 12 (zapis set/reset, odczyt)");
    gtext(24, "EGA 640x200, 16 kolorow (tryb 0Eh)");
    ega_border(80, 200);
    beat(screen_ticks);
}

static void ega_g350(void)
{
    volatile u8 far *p;
    volatile u8 latch;
    int c, i, y, x;

    vram = (u8 far *)MK_FP(0xA000, 0);
    setmode(0x10);
    ega_bars(80, 200);
    gtext(24, "EGA 640x350 (10h): set/reset, XOR, tryb zapisu 2, maska bitow");

    gc(3, 0x18); gc(0, 0x0F); gc(1, 0x0F);              /* XOR z bialym: pas w poprzek odwraca kolory */
    for (y = 80; y < 120; y++)
        for (x = 10; x < 70; x++) { p = vram + (unsigned)y * 80 + x; latch = *p; *p = 0xFF; }
    gc(3, 0); gc(1, 0);

    gc(5, 2);                                           /* tryb zapisu 2: bajt CPU = kolor osmiu pikseli */
    for (c = 0; c < 16; c++)
        for (y = 215; y < 250; y++) _fmemset(vram + (unsigned)y * 80 + c * 5, c, 5);
    for (c = 1; c < 16; c++)                            /* maska bitow: pojedyncze piksele, reszta bajtu z zatrzaskow */
        for (i = 0; i < 60; i++) {
            x = c * 40 + i;
            gc(8, (u8)(0x80 >> (x & 7)));
            p = vram + (unsigned)(260 + i) * 80 + (x >> 3); latch = *p; *p = (u8)c;
        }
    gc(8, 0xFF); gc(5, 0);

    result("EGA", ega_read_color(10 * 80 + 27) == 5, "tryb odczytu 0: pas 5 ma kolor 5");
    result("EGA", ega_read_color(100 * 80 + 27) == 10, "XOR z 0Fh: kolor 5 -> 0Ah");
    result("EGA", ega_read_color(220 * 80 + 62) == 12, "tryb zapisu 2: blok 12 ma kolor 12");
    gc(5, 0x08); gc(2, 5); gc(7, 0x0F);                 /* tryb odczytu 1: bit = 1 tam, gdzie piksel ma kolor 5 */
    result("EGA", vram[10 * 80 + 27] == 0xFF && vram[10 * 80 + 32] == 0x00, "tryb odczytu 1: porownanie koloru");
    gc(5, 0); gc(4, 0);
    ega_border(80, 350);
    beat(screen_ticks);

    gtext(24, "EGA 640x350 (10h): paleta przemapowana na rampy z 64 kolorow ");
    ega_border(80, 350);
    for (c = 1; c < 16; c++) ega_palette((u8)c, ramp[c]);
    beat(screen_ticks);
}


/* ---- VGA: DAC (3C7h-3C9h), tryb 12h 640x480x16, tryb 13h 320x200x256, Mode X 320x240 (nielancuchowy) ---- */

static int vga_present(void)
{
    union REGS r;
    r.x.ax = 0x1A00; int86(0x10, &r, &r);          /* kod kombinacji wyswietlacza: 7/8 = VGA mono/kolor */
    return r.h.al == 0x1A && (r.h.bl == 7 || r.h.bl == 8);
}

static void dac_set(u8 index, u8 r, u8 g, u8 b) { outp(0x3C8, index); outp(0x3C9, r); outp(0x3C9, g); outp(0x3C9, b); }

static void dac_get(u8 index, u8 *rgb) { outp(0x3C7, index); rgb[0] = (u8)(inp(0x3C9) & 0x3F); rgb[1] = (u8)(inp(0x3C9) & 0x3F); rgb[2] = (u8)(inp(0x3C9) & 0x3F); }

/* Zapis i odczyt wpisu DAC (6 bitow na skladowa); wpis 200 nie jest uzywany przez tryby 12h i tekst. */
static int dac_selftest(void)
{
    u8 saved[3], got[3];
    int ok;
    dac_get(200, saved);
    dac_set(200, 63, 0, 21);
    dac_get(200, got);
    ok = got[0] == 63 && got[1] == 0 && got[2] == 21;
    dac_set(200, saved[0], saved[1], saved[2]);
    return ok;
}

/* Rejestry palety atrybutow trybow 16-kolorowych VGA wskazuja wpisy DAC 0,1,2,3,4,5,14h,7,38h-3Fh (BIOS). */
static const u8 vga_attr_to_dac[16] = { 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x14, 0x07, 0x38, 0x39, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F };

static void vga_ramp(void)
{
    int c;
    for (c = 1; c < 16; c++) dac_set(vga_attr_to_dac[c], (u8)(c * 4), (u8)(63 - c * 4), 32);
}

static void vga_text(void)
{
    u8 got[3];
    vram = (u8 far *)MK_FP(0xB800, 0);
    setmode(3);
    attr_table("VGA tekst 80x25 (znaki 9x16): bit 7 atrybutu = miganie");
    result("VGA", vram[(4 * 80 + 9) * 2] == '0' && vram[(4 * 80 + 9) * 2 + 1] == 0x00, "VRAM tekstu: znak i atrybut");
    result("VGA", dac_selftest(), "DAC: zapis i odczyt wpisu 6-bitowego");
    beat(screen_ticks);
    ega_blink(0);
    put(0, 0, 0x0F, "VGA tekst 80x25: bit 7 atrybutu = jasne tlo (INT 10h AX=1003h BL=0)");
    beat(screen_ticks);
    ega_blink(1);
    put(0, 0, 0x0F, "VGA tekst 80x25: kolory 1-15 przemapowane w DAC na rampe          ");
    vga_ramp();
    dac_get(vga_attr_to_dac[8], got);
    result("VGA", got[0] == 32 && got[1] == 31 && got[2] == 32, "DAC: rampa kolorow tekstu odczytana z powrotem");
    beat(screen_ticks);
}

static void vga_g12(void)
{
    u8 got[3];
    vram = (u8 far *)MK_FP(0xA000, 0);
    setmode(0x12);
    ega_bars(80, 464);
    result("VGA", ega_read_color(10 * 80 + 60) == 12, "tryb 12h: pas 12 ma kolor 12 (set/reset, odczyt)");
    gtext(29, "VGA 640x480, 16 kolorow (tryb 12h)");
    ega_border(80, 480);
    result("VGA", ega_read_color(479 * 80 + 40) == 15, "tryb 12h: ostatnia linia (480) dostepna");
    beat(screen_ticks);

    gtext(29, "VGA 640x480 (12h): paleta w DAC przemapowana na rampe");
    vga_ramp();
    dac_get(vga_attr_to_dac[8], got);
    result("VGA", got[0] == 32 && got[1] == 31, "tryb 12h: DAC po przemapowaniu palety");
    ega_border(80, 480);
    beat(screen_ticks);
}

static void vga_g13(void)
{
    int x, y, c;
    u8 far *p;
    u8 got[3];
    vram = (u8 far *)MK_FP(0xA000, 0);
    setmode(0x13);
    for (y = 0; y < 192; y++)                         /* 16 x 16 pol po 20 x 12 px: kolory 0..255 z palety BIOS */
        for (x = 0; x < 320; x++) vram[y * 320 + x] = (u8)((y / 12) * 16 + x / 20);
    result("VGA", vram[5 * 320 + 25] == 1 && vram[100 * 320 + 100] == 133, "tryb 13h: piksele 8-bitowe zapis/odczyt");
    gtext(24, "VGA 13h 320x200x256: paleta BIOS");   /* do 40 znakow: dluzszy napis zawija sie i przewija ekran */
    beat(screen_ticks);

    for (c = 0; c < 256; c++) dac_set((u8)c, (u8)(c >> 2), (u8)(63 - (c >> 2)), (u8)(((c * 3) >> 3) & 0x3F));
    p = vram;
    for (y = 0; y < 192; y++)
        for (x = 0; x < 320; x++) *p++ = (u8)(x * 256 / 320);
    gtext(24, "VGA 13h: gradient 256 kolorow z DAC");
    dac_get(100, got);
    result("VGA", got[0] == 25 && got[1] == 38, "tryb 13h: DAC - gradient zapisany i odczytany");
    beat(screen_ticks);
}

/* Mode X 320x240: tryb 13h + wylaczony chain-4 i odd/even (sekwenser 3C4h/04h = 06h), nowy CRTC dla 240 linii, zapis przez maske plaszczyzn. */
static void modex_enter(void)
{
    static const u8 crtc[24] = {
        0x5F, 0x4F, 0x50, 0x82, 0x54, 0x80, 0x0D, 0x3E, 0x00, 0x41, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xEA, 0xAC, 0xDF, 0x28, 0x00, 0xE7, 0x06, 0xE3
    };
    int i;
    bios_mode(0x13);
    outpw(0x3C4, 0x0604);                             /* chain-4 wylaczony, odd/even wylaczony */
    outpw(0x3C4, 0x0100);                             /* reset synchroniczny */
    outp(0x3C2, 0xE3);                                /* zegar 25 MHz, 480 linii */
    outpw(0x3C4, 0x0300);                             /* wznowienie sekwensera */
    outp(0x3D4, 0x11); outp(0x3D5, (u8)(inp(0x3D5) & 0x7F)); /* odblokuj rejestry 0-7 */
    for (i = 0; i < 24; i++) { outp(0x3D4, (u8)i); outp(0x3D5, crtc[i]); }
    outpw(0x3C4, 0x0F02);                             /* wszystkie plaszczyzny do zapisu: czysc 64 KB */
    _fmemset(vram, 0, 0x8000); _fmemset(vram + 0x8000, 0, 0x8000);
}

static void modex_pixel(int x, int y, u8 color)
{
    outp(0x3C4, 2); outp(0x3C5, (u8)(1 << (x & 3)));
    vram[(unsigned)y * 80 + (x >> 2)] = color;
}

static u8 modex_read(int x, int y)
{
    outp(0x3CE, 4); outp(0x3CF, (u8)(x & 3));
    return vram[(unsigned)y * 80 + (x >> 2)];
}

static void vga_modex(void)
{
    int x, y;
    vram = (u8 far *)MK_FP(0xA000, 0);
    modex_enter();
    for (y = 0; y < 240; y++)
        for (x = 0; x < 320; x++) modex_pixel(x, y, (u8)((x * 16 / 320) + (y * 16 / 240) * 16));
    for (x = 0; x < 320; x++) { modex_pixel(x, 0, 15); modex_pixel(x, 239, 15); }
    for (y = 0; y < 240; y++) { modex_pixel(0, y, 15); modex_pixel(319, y, 15); }
    result("VGA", modex_read(5, 100) == (u8)(0 + (100 * 16 / 240) * 16), "Mode X: piksel w plaszczyznie 1");
    result("VGA", modex_read(7, 100) == (u8)((7 * 16 / 320) + (100 * 16 / 240) * 16), "Mode X: odczyt piksela z plaszczyzny 3");
    result("VGA", modex_read(319, 239) == 15 && modex_read(0, 0) == 15, "Mode X: 240 linii, ramka 320x240");
    beat(screen_ticks);
}
/* ---- sekcje, argumenty, lista ---- */

typedef struct { const char *id; int card; const char *text; void (*run)(void); } Section;

static const Section sections[] = {
    { "CGA.TEXT", CARD_CGA, "tekst 80x25 i 40x25: atrybuty, miganie, przewijanie, wygaszenie", cga_text },
    { "CGA.G320", CARD_CGA, "grafika 320x200: cztery pasy, palety, tryb 5", cga_g320 },
    { "CGA.G640", CARD_CGA, "grafika 640x200: siatka, szachownica, kolor pierwszego planu", cga_g640 },
    { "MDA.TEXT", CARD_MDA, "tekst 80x25: atrybuty, podkreslenie, miganie, przewijanie", mda_text },
    { "HERCULES.TEXT", CARD_HERCULES, "tekst 80x25 na monitorze monochromatycznym", hercules_text },
    { "HERCULES.G348", CARD_HERCULES, "grafika 720x348: ramka, wzor, 4 banki VRAM", hercules_graphics },
    { "EGA.TEXT", CARD_EGA, "tekst 80x25: atrybuty, miganie przez BIOS, paleta z 64 kolorow", ega_text },
    { "EGA.G320", CARD_EGA, "grafika 320x200, 16 kolorow (tryb 0Dh)", ega_g320 },
    { "EGA.G640", CARD_EGA, "grafika 640x200, 16 kolorow (tryb 0Eh)", ega_g640 },
    { "EGA.G350", CARD_EGA, "grafika 640x350, 16 kolorow (tryb 10h): zapis, XOR, maska, paleta", ega_g350 },
    { "VGA.TEXT", CARD_VGA, "tekst 80x25 (9x16): atrybuty, miganie, DAC", vga_text },
    { "VGA.G12", CARD_VGA, "grafika 640x480, 16 kolorow (tryb 12h): zapis, odczyt, DAC", vga_g12 },
    { "VGA.G13", CARD_VGA, "grafika 320x200, 256 kolorow (tryb 13h): paleta BIOS, gradient DAC", vga_g13 },
    { "VGA.MODEX", CARD_VGA, "Mode X 320x240: nielancuchowy zapis przez maske plaszczyzn", vga_modex },
};
#define SECTION_COUNT ((int)(sizeof sections / sizeof sections[0]))

/* Pozycja do wykonania. card_start/card_end: granice rozwiniecia nazwy karty (linia "KARTA OK/FAIL"). */
typedef struct { int sec; int card_start, card_end; } Item;
static Item items[MAX_ITEMS];
static int item_count;

static int add_item(int sec, int start, int end)
{
    if (item_count >= MAX_ITEMS) return 0;
    items[item_count].sec = sec;
    items[item_count].card_start = start;
    items[item_count].card_end = end;
    item_count++;
    return 1;
}

static int add_card(int card)
{
    int i, first = item_count;
    for (i = 0; i < SECTION_COUNT; i++)
        if (sections[i].card == card && !add_item(i, 0, 0)) return 0;
    if (item_count > first) { items[first].card_start = 1; items[item_count - 1].card_end = 1; }
    return 1;
}

/* Argument-identyfikator: pelna nazwa sekcji albo sama karta. 0 = nieznany. */
static int add_argument(const char *arg)
{
    int i, card;
    for (i = 0; i < SECTION_COUNT; i++)
        if (!stricmp(arg, sections[i].id)) return add_item(i, 0, 0);
    for (card = 0; card < CARD_COUNT; card++)
        if (!stricmp(arg, card_names[card])) return add_card(card);
    return 0;
}

/* Sekundy 1..60 (wartosci spoza zakresu sa przycinane). */
static int parse_seconds(const char *s, unsigned *out)
{
    unsigned long n = 0;
    if (!*s) return 0;
    for (; *s; s++) {
        if (*s < '0' || *s > '9') return 0;
        if (n < 100000ul) n = n * 10 + (unsigned long)(*s - '0');
    }
    if (n < 1) n = 1;
    if (n > 60) n = 60;
    *out = (unsigned)n;
    return 1;
}

static int card_present(int card) { return card == CARD_CGA ? cga_ok : card == CARD_MDA ? mda_ok : card == CARD_HERCULES ? hercules_ok : card == CARD_VGA ? vga_ok : ega_ok; }

static void usage(void)
{
    puts("Uzycie: VIDDEMO [KARTA | SEKCJA ...] [/T=sekundy] [/K]");
    puts("  KARTA: CGA, MDA, HERCULES, EGA, VGA (wszystkie sekcje); SEKCJA: np. VGA.G13 (lista: VIDDEMO LIST)");
    puts("  VIDDEMO bez argumentow: wszystkie wykryte karty; VIDDEMO VER: wersja");
    puts("  /T=sekundy: czas ekranu 1..60 (domyslnie 2); /K: ekrany czekaja na klawisz; Esc: przerwanie");
}

static void list_sections(void)
{
    int i;
    puts("Sekcje VIDDEMO (KARTA.EKRAN):");
    for (i = 0; i < SECTION_COUNT; i++) printf("  %-9s %s\n", sections[i].id, sections[i].text);
    puts("Sama nazwa karty (CGA, MDA, HERCULES, EGA, VGA) uruchamia wszystkie jej sekcje.");
}

int main(int argc, char **argv)
{
    union REGS r;
    int a, i, card_before = 0;
    unsigned secs;

    for (a = 1; a < argc; a++) {
        if (!stricmp(argv[a], "VER") || !stricmp(argv[a], "/V") || !stricmp(argv[a], "-V")) {
            printf("VIDDEMO %s (build %s)\n", VIDDEMO_VERSION, build_stamp);
            return 0;
        }
    }
    for (a = 1; a < argc; a++) {
        if (!stricmp(argv[a], "LIST")) { list_sections(); return 0; }
    }

    /* Wszystkie argumenty sprawdzane przed jakakolwiek zmiana trybu wideo. */
    for (a = 1; a < argc; a++) {
        const char *s = argv[a];
        if (!strnicmp(s, "/T=", 3)) {
            if (!parse_seconds(s + 3, &secs)) {
                printf("Zla wartosc opcji %s (podaj sekundy 1..60).\n", s);
                usage();
                return 2;
            }
            screen_ticks = secs * 18;
        } else if (!stricmp(s, "/K")) {
            keep_open = 1;
        } else if (!add_argument(s)) {
            printf("Nieznany argument: %s\n", s);
            usage();
            return 2;
        }
    }

    vga_ok = vga_present();
    ega_ok = ega_present();
    cga_ok = !ega_ok && crtc_present(0x3D4);
    mda_ok = crtc_present(0x3B4);
    hercules_ok = mda_ok && bit_toggles(0x3BA, 0x80);
    if (item_count == 0) {
        if (ega_ok) add_card(CARD_EGA);
        if (vga_ok) add_card(CARD_VGA);
        if (cga_ok) add_card(CARD_CGA);
        if (mda_ok && !hercules_ok) add_card(CARD_MDA);
        if (hercules_ok) add_card(CARD_HERCULES);
        if (item_count == 0) { puts("Nie wykryto karty CGA, MDA, EGA ani VGA."); return 1; }
    }
    for (i = 0; i < item_count; i++) {
        int card = sections[items[i].sec].card;
        if (!card_present(card)) {
            printf("Karta %s nie zostala wykryta na tej maszynie: sekcja %s pominieta, nic nie uruchomiono.\n",
                   card_names[card], sections[items[i].sec].id);
            return 1;
        }
    }

    r.h.ah = 0x0F; int86(0x10, &r, &r);
    orig_mode = r.h.al; orig_equip = EQUIP;

    for (i = 0; i < item_count; i++) {
        const Section *sec = &sections[items[i].sec];
        int before = fails;
        if (items[i].card_start) card_before = fails;
        sec->run();
        done_line(sec->id, fails == before);
        if (items[i].card_end) done_line(card_names[sec->card], fails == card_before);
    }

    restore();
    printf("VIDDEMO %s (build %s)\n", VIDDEMO_VERSION, build_stamp);
    for (i = 0; i < log_count; i++) puts(log_lines[i]);
    if (log_dropped) printf("... pominieto %d wierszy logu (przepelnienie)\n", log_dropped);
    return fails ? 1 : 0;
}
