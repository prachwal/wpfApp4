/* ADLIBTEST.EXE - AdLib (OPL2, 388h/389h) na bibliotece TUI: detekcja przez timer 1, potem nuta A4 (440 Hz) na kanale 0 przez ok. 3 s.
 * Wynik w panelu: ADLIB OK / ADLIB NOT FOUND. Po nucie key-off i reset rejestrow 01h..F5h. Esc konczy program. */
#include <conio.h>
#include <bios.h>
#include "tui.h"

#define OPL_ADDR 0x388
#define OPL_DATA 0x389

/* zapis rejestru z opoznieniami wg dokumentacji OPL2 (~3,3 us po adresie, ~23 us po danych); czytanie 388h to opoznienie */
static void opl(unsigned reg, unsigned val)
{
    unsigned i;
    outp(OPL_ADDR, reg);
    for (i = 0; i < 6; i++) inp(OPL_ADDR);
    outp(OPL_DATA, val);
    for (i = 0; i < 35; i++) inp(OPL_ADDR);
}

/* pary: rejestr, wartosc (FM, modulator 00h, nosna 03h) */
static const unsigned char patch[] = {
    0x20, 0x01, 0x23, 0x01,   /* mnoznik 1 */
    0x40, 0x10, 0x43, 0x00,   /* poziom: modulator cichszy, nosna pelna */
    0x60, 0xF0, 0x63, 0xF0,   /* attack szybki */
    0x80, 0x77, 0x83, 0x07,   /* sustain/release */
    0xC0, 0x00,               /* FM, bez feedbacku */
    0xA0, 0x41,               /* F-num 0x241 (440 Hz, blok 4) */
    0xB0, 0x32                /* key on, blok 4, F-num high 2 */
};

int main(void)
{
    unsigned char bl, bh;
    unsigned i, reg;
    long t0, t;
    int found;

    tui_init();
    tui_frame("ADLIBTEST - AdLib OPL2", "388h nuta A4", "Esc Wyjscie");
    tui_panel(1, 1, 78, 21, "Wyniki");
    tui_flush();

    /* detekcja: po resecie status = 00, po starcie timera 1 status = C0 */
    opl(0x04, 0x60);
    opl(0x04, 0x80);
    bl = inp(OPL_ADDR) & 0xE0;
    opl(0x02, 0xFF);
    opl(0x04, 0x21);
    for (i = 2000; i; i--) inp(OPL_ADDR);
    bh = inp(OPL_ADDR) & 0xE0;
    opl(0x04, 0x60);
    opl(0x04, 0x80);
    found = bl == 0 && bh == 0xC0;

    if (found) {
        for (i = 0; i < sizeof(patch); i += 2) opl(patch[i], patch[i + 1]);
        tui_result(3, 3, 1, "ADLIB OK");
        tui_flush();
        _bios_timeofday(_TIME_GETCLOCK, &t0);       /* nuta trwa ok. 3 s (55 tikow BIOS) */
        do {
            _bios_timeofday(_TIME_GETCLOCK, &t);
        } while (t - t0 < 55);
        opl(0xB0, 0x00);                            /* key off */
    } else {
        tui_result(3, 3, 0, "ADLIB NOT FOUND");
    }
    tui_flush();

    for (reg = 0x01; reg <= 0xF5; reg++) opl(reg, 0);   /* sprzatanie: wyzeruj rejestry */

    for (;;) {
        if (tui_getkey() == TUI_KEY_ESC) break;
    }
    tui_done();
    return 0;
}
