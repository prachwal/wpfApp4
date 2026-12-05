/* LPTTEST.EXE - LPT1 (378h) na bibliotece TUI: wysyla "LPT OK" impulsem STROBE; przed kazdym znakiem sprawdza BUSY (379h).
 * Wynik w panelu: LPT SENT (drukarka przyjela tekst) albo LPT BUSY. Tekst wydruku trafia do pliku/hosta drukarki. Esc konczy. */
#include <conio.h>
#include "tui.h"

#define DATA 0x378
#define STATUS 0x379
#define CTRL 0x37A

int main(void)
{
    static const char text[] = "LPT OK\r\n";
    int i, busy = 0;

    tui_init();
    tui_frame("LPTTEST - port rownolegly LPT1", "378h STROBE", "Esc Wyjscie");
    tui_panel(1, 1, 78, 21, "Wyniki");
    tui_flush();

    for (i = 0; ; i++) {
        if (!(inp(STATUS) & 0x80)) { busy = 1; break; }   /* BUSY# = 0: drukarka zajeta */
        if (!text[i]) break;
        outp(DATA, text[i]);
        outp(CTRL, 0x0D);                                 /* STROBE = 1 */
        outp(CTRL, 0x0C);                                 /* opadajace zbocze -> druk */
    }
    tui_result(3, 3, !busy, busy ? "LPT BUSY" : "LPT SENT");
    tui_flush();

    for (;;) {
        if (tui_getkey() == TUI_KEY_ESC) break;
    }
    outp(CTRL, 0x0C);
    tui_done();
    return 0;
}
