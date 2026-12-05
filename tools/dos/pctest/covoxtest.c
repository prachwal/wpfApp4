/* COVOXTEST.EXE - test Covox Speech Thing (8-bitowy DAC na danych LPT1, 378h) na bibliotece TUI.
 * Przebiegi (sinus 440 Hz, trojkat, prostokat, szum, rampa 0-255) sa gotowymi tablicami 256 probek. Procedura obslugi INT 8
 * (covisr.asm) tylko czyta tablice, dodaje faze i wypisuje bajt na 378h. PIT przeprogramowany na czestotliwosc probkowania.
 * Nie tui_timer_start: tuitimer.c ogranicza zegar do 100..1400 Hz, a Covox potrzebuje kHz. Procedura jest w asemblerze, bo
 * w C prolog Watcoma zjadal na 8088 ok. 1000 taktow na probke (przy 7 kHz CPU nie nadazal). Lancuchowanie do BIOS-u z 18,2 Hz
 * jak w tuitimer.c, zeby DOS dostawal swoje tiki.
 * Zapis idzie tylko na dane 378h; 379h i 37Ah (sterowanie drukarki) nie sa dotykane.
 * Szum: tablica 256 pseudolosowych bajtow z krokiem 1 probki (cykl 256 probek, ok. 43 Hz przy 11 kHz).
 * Sterowanie: Gora/Dol wybor przebiegu, Lewo/Prawo probkowanie, Spacja gra/cisza, Esc wyjscie.
 * Argument /T: tryb test bez klawiatury. Gra 5 przebiegow po 0,5 s (kolejno jak w tabeli), po N = 5 * (probkowanie / 2) zapisach
 * wypisuje "COVOX TEST OK" i przechodzi w cisze (0 V). Esc nadal konczy. */
#include <conio.h>
#include <dos.h>
#include <stdio.h>
#include "tui.h"

#define LPT1_DATA 0x378
#define PIT_HZ    1193182UL
#define TONE_HZ   440UL
#define SILENCE   0x80            /* 0 V: srodek skali DAC */

enum { W_SINE, W_TRI, W_SQUARE, W_NOISE, W_RAMP, NWAVES };
#define NRATES 5
#define START_RATE 0             /* indeks w rates[]: 7000 Hz (dolna granica zakresu Covoxa) */
static const unsigned rates[NRATES] = { 7000, 8000, 11025, 16000, 22050 };
static const char *wave_names[NWAVES] = { "Sinus 440 Hz", "Trojkat 440 Hz", "Prostokat 440 Hz", "Szum", "Rampa 0-255" };
static const char *wave_item(int i) { return wave_names[i]; }

/* sinus 256 probek, 128 +- 127 (ta sama tablica co w SBTEST) */
static const unsigned char sine_tab[256] = {
    128, 131, 134, 137, 140, 144, 147, 150, 153, 156, 159, 162, 165, 168, 171, 174,
    177, 179, 182, 185, 188, 191, 193, 196, 199, 201, 204, 206, 209, 211, 213, 216,
    218, 220, 222, 224, 226, 228, 230, 232, 234, 235, 237, 239, 240, 241, 243, 244,
    245, 246, 248, 249, 250, 250, 251, 252, 253, 253, 254, 254, 254, 255, 255, 255,
    255, 255, 255, 255, 254, 254, 254, 253, 253, 252, 251, 250, 250, 249, 248, 246,
    245, 244, 243, 241, 240, 239, 237, 235, 234, 232, 230, 228, 226, 224, 222, 220,
    218, 216, 213, 211, 209, 206, 204, 201, 199, 196, 193, 191, 188, 185, 182, 179,
    177, 174, 171, 168, 165, 162, 159, 156, 153, 150, 147, 144, 140, 137, 134, 131,
    128, 125, 122, 119, 116, 112, 109, 106, 103, 100, 97, 94, 91, 88, 85, 82,
    79, 77, 74, 71, 68, 65, 63, 60, 57, 55, 52, 50, 47, 45, 43, 40,
    38, 36, 34, 32, 30, 28, 26, 24, 22, 21, 19, 17, 16, 15, 13, 12,
    11, 10, 8, 7, 6, 6, 5, 4, 3, 3, 2, 2, 2, 1, 1, 1,
    1, 1, 1, 1, 2, 2, 2, 3, 3, 4, 5, 6, 6, 7, 8, 10,
    11, 12, 13, 15, 16, 17, 19, 21, 22, 24, 26, 28, 30, 32, 34, 36,
    38, 40, 43, 45, 47, 50, 52, 55, 57, 60, 63, 65, 68, 71, 74, 77,
    79, 82, 85, 88, 91, 94, 97, 100, 103, 106, 109, 112, 116, 119, 122, 125
};
static unsigned char tab_tri[256], tab_square[256], tab_noise[256], tab_ramp[256], tab_silence[256];
static const unsigned char *tabs[NWAVES];

/* procedura obslugi INT 8 (covisr.asm) i dane, ktore ona czyta i zmienia: nazwy zgodne z covisr.asm, bez static */
extern void __far covox_isr(void);
volatile const unsigned char *covox_cur = tab_silence;   /* offset tablicy przebiegu w DGROUP */
volatile unsigned int covox_phase;                      /* faza 16-bit: indeks = phase >> 8 */
volatile unsigned int covox_step;                       /* przyrost fazy na probke (szum: 256 = jeden wpis tablicy) */
volatile unsigned int covox_divisor;                    /* dzielnik PIT: 1193182 / probkowanie */
volatile unsigned int covox_acc;                        /* akumulator lancuchowania do BIOS-u */
volatile unsigned long covox_writes;                    /* liczba zapisow na 378h od startu */
volatile unsigned char covox_last = SILENCE;            /* ostatni bajt na DAC */
void (__interrupt __far *covox_old_int8)(void);         /* stary wektor 8 (BIOS) */

static unsigned int pitch_step;   /* przyrost dla tonu 440 Hz przy biezacym probkowaniu (tylko w C) */

/* probkowanie: dzielnik PIT = 1193182 / rate; krok fazy liczony z rzeczywistej czestotliwosci zegara (nie nominalnej) */
static void set_rate(int index)
{
    unsigned long d = PIT_HZ / rates[index];
    unsigned long actual = PIT_HZ / d;
    _disable();
    covox_divisor = (unsigned)d;
    pitch_step = (unsigned)(TONE_HZ * 65536UL / actual);
    outp(0x43, 0x36);
    outp(0x40, (unsigned)(d & 0xFF));
    outp(0x40, (unsigned)(d >> 8));
    _enable();
}

/* przebieg i stan gry (play = 0: cisza); wolane z petli glownej */
static void apply(int wave_index, int playing)
{
    _disable();
    covox_cur = playing ? tabs[wave_index] : tab_silence;
    covox_step = wave_index == W_NOISE ? 256u : pitch_step;
    _enable();
}

static void start_dac(void)
{
    covox_old_int8 = _dos_getvect(8);
    _disable();
    covox_writes = 0;
    covox_acc = 0;
    _enable();
    _dos_setvect(8, covox_isr);
}

/* PIT wraca do 65536 (18,2 Hz), wektor INT 8 przywrocony, DAC na 0 V */
static void stop_dac(void)
{
    _disable();
    outp(0x43, 0x36);
    outp(0x40, 0);
    outp(0x40, 0);
    _dos_setvect(8, covox_old_int8);
    _enable();
    outp(LPT1_DATA, SILENCE);
}

static void put_value(int x, int y, const char *s)
{
    tui_fill(x, y, 36, 1, ' ', TUI_TEXT);
    tui_text(x, y, s, TUI_TEXT);
}

static void show_settings(int rate_index, int sel, int playing, int test)
{
    char text[40];
    unsigned long actual = PIT_HZ / (PIT_HZ / rates[rate_index]);
    put_value(40, 3, wave_names[sel]);
    sprintf(text, "%u Hz (PIT %lu Hz)", rates[rate_index], actual);
    put_value(40, 5, text);
    put_value(40, 4, "440 Hz");
    put_value(40, 6, test ? "TEST" : (playing ? "gra" : "cisza"));
    tui_status(test ? "tryb TEST" : (playing ? "gra" : "cisza"));
}

static void show_output(void)
{
    unsigned long w;
    unsigned char v;
    _disable();
    w = covox_writes;
    v = covox_last;
    _enable();
    tui_num(12, 11, w, 10, TUI_TEXT);
    tui_hex(12, 12, v, 2, TUI_TEXT);
    tui_numsp(16, 12, v, 3, TUI_TEXT);
    tui_vu(12, 13, 60, v, 255);
    tui_flush_rows(10, 15);
}

static void make_tables(void)
{
    unsigned i;
    unsigned int lfsr = 0xACE1u;
    for (i = 0; i < 256; i++) {
        tab_tri[i] = (unsigned char)(i < 128 ? i * 2 : (255 - i) * 2);
        tab_square[i] = i < 128 ? 0xFF : 0x00;
        tab_ramp[i] = (unsigned char)i;
        tab_silence[i] = SILENCE;
        lfsr = (lfsr >> 1) ^ ((0u - (lfsr & 1u)) & 0xB400u);   /* LFSR 16-bit (maksymalny okres) */
        tab_noise[i] = (unsigned char)lfsr;
    }
    tabs[W_SINE] = sine_tab;
    tabs[W_TRI] = tab_tri;
    tabs[W_SQUARE] = tab_square;
    tabs[W_NOISE] = tab_noise;
    tabs[W_RAMP] = tab_ramp;
}

int main(int argc, char **argv)
{
    tui_list_t list;
    tui_log_t log;
    int test = 0, rate = START_RATE, sel = W_SINE, playing = 1, running = 1, test_done = 0;
    unsigned long seg_len, test_total, refresh_at = 0;

    if (argc > 1 && (argv[1][0] == '/' || argv[1][0] == '-') && (argv[1][1] == 'T' || argv[1][1] == 't') && argv[1][2] == 0)
        test = 1;

    make_tables();
    tui_init();
    tui_frame("COVOXTEST - Covox DAC na LPT1", test ? "tryb TEST" : "gra", "Gora/Dol Fala|Lewo/Prawo Probkowanie|Spacja Gra/Cisza|Esc Wyjscie");
    tui_panel(1, 1, 26, 8, "Przebiegi");
    tui_panel(29, 1, 50, 8, "Ustawienia");
    tui_panel(1, 10, 78, 6, "Wynik");
    tui_panel(1, 17, 78, 6, "Dziennik");
    tui_label(31, 3, "Fala:", "");
    tui_label(31, 4, "Ton:", "");
    tui_label(31, 5, "Probk.:", "");
    tui_label(31, 6, "Stan:", "");
    tui_label(3, 11, "Zapisy:", "");
    tui_label(3, 12, "Wart.:", "");
    tui_text(3, 13, "Poziom:", TUI_LABEL);
    list.x = 2; list.y = 2; list.w = 24; list.h = 6;
    list.count = NWAVES; list.sel = sel; list.top = 0; list.mark = -1; list.item = wave_item;
    tui_log_init(&log, 3, 18, 74, 4);

    /* test: 5 przebiegow po seg_len zapisow (0,5 s), pozniej cisza */
    seg_len = rates[rate] / 2;
    test_total = NWAVES * seg_len;
    if (test) tui_log_add(&log, "Tryb TEST: 5 przebiegow po 0,5 s, bez klawiatury", TUI_DIM);
    else tui_log_add(&log, "Spacja uruchamia DAC, Lewo/Prawo zmienia probkowanie", TUI_DIM);

    start_dac();                             /* najpierw wektor, potem PIT: BIOS-owy INT 8 przy kHz zjadalby caly procesor */
    set_rate(rate);
    apply(sel, playing);
    show_settings(rate, sel, playing, test);
    tui_list_draw(&list);
    tui_log_draw(&log);
    show_output();
    tui_flush();

    while (running) {
        unsigned key = tui_getkey();
        unsigned long w;

        if (key == TUI_KEY_ESC) break;

        _disable();
        w = covox_writes;
        _enable();

        if (test) {
            if (!test_done) {
                if (w >= test_total) {
                    test_done = 1;
                    playing = 0;
                    apply(sel, playing);
                    tui_log_add(&log, "COVOX TEST OK", TUI_OK);
                    show_settings(rate, sel, playing, test);
                    tui_log_draw(&log);
                    tui_flush();
                } else if ((int)(w / seg_len) != sel) {
                    sel = (int)(w / seg_len);
                    list.sel = sel;
                    apply(sel, playing);
                    show_settings(rate, sel, playing, test);
                    tui_list_draw(&list);
                    tui_flush_rows(1, 9);
                }
            }
        } else if (key) {
            if (tui_list_key(&list, key)) {
                sel = list.sel;
                apply(sel, playing);
            } else if (key == TUI_KEY_LEFT && rate > 0) {
                set_rate(--rate);
                apply(sel, playing);
            } else if (key == TUI_KEY_RIGHT && rate < NRATES - 1) {
                set_rate(++rate);
                apply(sel, playing);
            } else if (TUI_ASCII(key) == ' ') {
                playing = !playing;
                apply(sel, playing);
            } else {
                key = 0;
            }
            if (key) {
                show_settings(rate, sel, playing, test);
                tui_list_draw(&list);
                tui_flush();
            }
        }

        if (w >= refresh_at) {        /* ~ co 512 zapisow (ok. 15-70 ms): liczniki i miernik */
            refresh_at = w + 512;
            show_output();
        }
    }

    stop_dac();
    tui_done();
    return 0;
}
