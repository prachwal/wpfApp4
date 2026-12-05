/* COMTEST.EXE - COM1 (UART 8250, 3F8h) na bibliotece TUI: petla zwrotna (MCR bit 4), potem wysylka tekstu do hosta.
 * Wyniki w panelu: COM LOOP OK / COM LOOP BAD / COM LOOP TIMEOUT, po wyslaniu "HELLO FROM PC" do hosta: COM TX OK.
 * Ustawienia jak w sercu testu: 1200 baud, 8N1. Esc konczy program. */
#include <conio.h>
#include "tui.h"

#define THR 0x3F8   /* RBR/THR (przy DLAB=1: DLL) */
#define IER 0x3F9   /* przy DLAB=1: DLM */
#define LCR 0x3FB
#define MCR 0x3FC
#define LSR 0x3FD

static int row = 3;

static void result(int ok, const char *text)
{
    tui_result(3, row, ok, text);
    row++;
    tui_flush();
}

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
    const char *text;
    unsigned got;

    tui_init();
    tui_frame("COMTEST - port szeregowy COM1", "3F8h 1200 8N1", "Esc Wyjscie");
    tui_panel(1, 1, 78, 21, "Wyniki");
    tui_flush();

    outp(LCR, 0x80);             /* DLAB=1 */
    outp(THR, 96);               /* 1200 baud */
    outp(IER, 0);
    outp(LCR, 0x03);             /* 8N1 */

    outp(MCR, 0x10);             /* petla zwrotna */
    outp(THR, 0xA5);
    if (rxwait(4)) {
        got = inp(THR);
        result(got == 0xA5, got == 0xA5 ? "COM LOOP OK" : "COM LOOP BAD");
    } else {
        result(0, "COM LOOP TIMEOUT");
    }

    outp(MCR, 0x03);             /* DTR+RTS, bez petli: wysylka do hosta */
    for (text = "HELLO FROM PC\r\n"; *text; text++) {
        while (!(inp(LSR) & 0x20)) {}   /* THRE */
        outp(THR, *text);
    }
    result(1, "COM TX OK");

    for (;;) {
        if (tui_getkey() == TUI_KEY_ESC) break;
    }
    outp(MCR, 0);
    tui_done();
    return 0;
}
