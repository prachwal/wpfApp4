/* MOUSETEST.EXE - mysz szeregowa Microsoft na COM1 (UART 8250, 3F8h) na bibliotece TUI: 1200 baud 7N1, DTR/RTS -> bajt
 * identyfikacji "M", potem do 3 pakietow ruchu po 3 bajty. Wyniki w panelu: MOUSE ID=4D, MOUSE PKT xx xx xx (kazdy pakiet),
 * MOUSE NONE gdy brak myszy, MOUSE TIMEOUT gdy brak ruchu. Esc konczy program. */
#include <conio.h>
#include "tui.h"

#define THR 0x3F8   /* RBR/THR (przy DLAB=1: DLL) */
#define IER 0x3F9
#define LCR 0x3FB
#define MCR 0x3FC
#define LSR 0x3FD

static int row = 3;

/* 1 gdy przyszedl bajt; kazdy obieg to 65536 odczytow LSR (jak rxwait w asm, bez zegara BIOS) */
static int rxwait(unsigned rounds)
{
    unsigned n;
    while (rounds--) {
        n = 0;
        do {
            if (inp(LSR) & 1) return 1;
        } while (--n);
    }
    return 0;
}

int main(void)
{
    unsigned char id, b[3];
    unsigned i, k, p;
    int ok = 1;

    tui_init();
    tui_frame("MOUSETEST - mysz szeregowa COM1", "3F8h 1200 7N1", "Esc Wyjscie");
    tui_panel(1, 1, 78, 21, "Wyniki");
    tui_flush();

    outp(LCR, 0x82);             /* DLAB=1, 7 bitow */
    outp(THR, 96);               /* 1200 baud */
    outp(IER, 0);
    outp(LCR, 0x02);             /* 7N1 */
    outp(MCR, 0);                /* zasilanie wylaczone */
    for (i = 5000; i; i--) inp(LSR);
    inp(THR);                    /* oproznij RBR */
    outp(MCR, 0x03);             /* DTR+RTS -> mysz wysyla "M" */

    if (!rxwait(4)) {
        tui_result(3, row, 0, "MOUSE NONE");
        ok = 0;
    } else {
        id = inp(THR);
        tui_result(3, row, 1, "MOUSE ID=");
        tui_hex(19, row, id, 2, TUI_TEXT);
        row++;
        for (p = 0; p < 3 && ok; p++) {
            for (k = 0; k < 3; k++) {
                if (!rxwait(40)) { ok = 0; break; }    /* ok. kilku sekund na ruch myszy */
                b[k] = inp(THR);
            }
            if (ok) {
                tui_result(3, row, 1, "MOUSE PKT ");
                tui_hex(20, row, b[0], 2, TUI_TEXT);
                tui_hex(23, row, b[1], 2, TUI_TEXT);
                tui_hex(26, row, b[2], 2, TUI_TEXT);
                row++;
            }
        }
        if (!ok) tui_result(3, row, 0, "MOUSE TIMEOUT");
    }
    tui_flush();

    for (;;) {
        if (tui_getkey() == TUI_KEY_ESC) break;
    }
    outp(MCR, 0);
    tui_done();
    return 0;
}
