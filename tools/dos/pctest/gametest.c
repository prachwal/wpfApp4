/* GAMETEST.EXE - port gier (201h) na bibliotece TUI: start monostabilnych timerow osi, pomiar czasu impulsow X1/Y1
 * (liczba odczytow portu do opadniecia osi) i odczyt przyciskow.
 * Wynik w panelu: GAME B=xx X=xxxx Y=xxxx (B: bity 4-7 = przyciski 1-4, 0 = wcisniety). Esc konczy program. */
#include <conio.h>
#include "tui.h"

#define GAME 0x201

int main(void)
{
    unsigned bx = 0, di = 0, n, v;
    unsigned btn;

    tui_init();
    tui_frame("GAMETEST - port gier", "201h osie i przyciski", "Esc Wyjscie");
    tui_panel(1, 1, 78, 21, "Wyniki");
    tui_flush();

    outp(GAME, 0);                    /* start monostabilnych timerow */
    n = 0;                            /* 65536 odczytow najwyzej */
    do {
        v = inp(GAME);
        if (v & 1) bx++;
        if (v & 2) di++;
        if (!(v & 3)) break;
    } while (--n);
    btn = inp(GAME);

    tui_text(3, 3, "GAME B=", TUI_TEXT);
    tui_hex(10, 3, btn, 2, TUI_TEXT);
    tui_text(12, 3, " X=", TUI_TEXT);
    tui_hex(15, 3, bx, 4, TUI_TEXT);
    tui_text(19, 3, " Y=", TUI_TEXT);
    tui_hex(22, 3, di, 4, TUI_TEXT);
    tui_text(3, 5, "B: bity 4-7 = przyciski 1-4, 0 = wcisniety; X/Y: odczyty do opadniecia osi", TUI_DIM);
    tui_flush();

    for (;;) {
        if (tui_getkey() == TUI_KEY_ESC) break;
    }
    tui_done();
    return 0;
}
