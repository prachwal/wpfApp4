/* TUIDEMO.EXE - wzorcowy program na bibliotece TUI: ten sam uklad ma miec kazdy odtwarzacz i program testowy.
 * Pokazuje szablon (pasek tytulu, panele, stopka), liste z zaznaczeniem, etykiety, miary, slupki, dziennik i komunikat.
 * Sterowanie: Gora/Dol lista, Spacja pauza animacji, M komunikat, L dopisz do dziennika, Esc wyjscie. */
#include <stdlib.h>
#include <dos.h>
#include <string.h>
#include "tui.h"

static const char *items[] = { "ALPHA.DAT", "BRAVO.DAT", "CHARLIE.DAT", "DELTA.DAT", "ECHO.DAT", "FOXTROT.DAT", "GOLF.DAT", "HOTEL.DAT" };
#define NITEMS (int)(sizeof(items) / sizeof(items[0]))

static volatile unsigned phase;
static volatile unsigned char paused;

static const char *item_text(int i) { return items[i]; }

static void hook(void) { if (!paused) phase++; }   /* z przerwania: tylko licznik */

static unsigned level(int ch, unsigned ph)
{
    unsigned v = (ph / (3 + ch)) & 63;
    return v < 32 ? v : 63 - v;       /* trojkat 0..31 */
}

static void dynamic(void)
{
    int i;
    unsigned ph;
    _disable(); ph = phase; _enable();
    tui_time(41, 4, ph / 560, TUI_TEXT);
    tui_gauge(34, 6, 43, ph % 5600, 5600);
    tui_vu(34, 7, 43, level(0, ph), 31);
    for (i = 0; i < 8; i++) tui_vbar(35 + i * 5, 16, 4, level(i, ph), 31);
}

int main(void)
{
    tui_list_t list;
    tui_log_t log;
    int running = 1;
    tui_init();
    tui_frame("TUIDEMO - wzor wygladu", "80x25 tekst", "Gora/Dol Wybor|Spacja Pauza|M Komunikat|L Log|Esc Wyjscie");
    tui_panel(1, 1, 30, 10, "Lista");
    list.x = 2; list.y = 2; list.w = 28; list.h = 8; list.count = NITEMS; list.sel = 0; list.top = 0; list.mark = 1; list.item = item_text;
    tui_panel(32, 1, 47, 9, "Informacje");
    tui_label(34, 3, "Plik:", "-");
    tui_label(34, 4, "Czas:", "");
    tui_text(34, 5, "Postep / poziom:", TUI_LABEL);
    tui_panel(32, 10, 47, 8, "Kanaly");
    tui_text(34, 11, "Slupki pionowe: tui_vbar", TUI_DIM);
    tui_panel(1, 18, 78, 6, "Dziennik");
    tui_log_init(&log, 3, 19, 74, 4);
    tui_log_add(&log, "Start programu", TUI_TEXT);
    tui_log_add(&log, "Wygladem rzadzi tui.h: paleta TUI_*, tui_frame, tui_panel", TUI_DIM);
    tui_tick_hook = hook;
    tui_timer_start(560);
    tui_list_draw(&list);
    tui_log_draw(&log);
    dynamic();
    tui_flush();                             /* pierwszy pelny ekran; potem tylko zmienione wiersze */
    while (running) {
        unsigned key;
        if (tui_frame_due) {
            tui_frame_due = 0;
            dynamic();
            tui_flush_rows(4, 24);            /* klatka: tylko wiersze z licznikami i miernikami */
        }
        key = tui_getkey();
        if (!key) continue;
        if (key == TUI_KEY_ESC) running = 0;
        else if (tui_list_key(&list, key)) { tui_label(34, 3, "Plik:", "           "); tui_label(34, 3, "Plik:", items[list.sel]); }
        else if (TUI_ASCII(key) == ' ') { paused = !paused; tui_status(paused ? "pauza" : "gra"); }
        else if (TUI_ASCII(key) == 'l' || TUI_ASCII(key) == 'L') tui_log_add(&log, "Dopisano linie do dziennika", TUI_OK);
        else if (TUI_ASCII(key) == 'm' || TUI_ASCII(key) == 'M') tui_message("Komunikat", "To jest okno tui_message", TUI_WARN);
        tui_list_draw(&list);
        tui_log_draw(&log);
        tui_flush();
    }
    tui_done();
    return 0;
}
