/* Zegar TUI: INT 8 przeprogramowany na wlasna czestotliwosc (np. 560 Hz dla muzyki IMF), z lancuchowaniem do BIOS-u z 18,2 Hz,
 * zeby DOS dostawal swoje tiki. Nie opieraj animacji na tiku BIOS (0040:006C, 18,2 Hz): slupki zmienialy sie kilka razy na sekunde. */
#include <dos.h>
#include <conio.h>
#include "tui.h"

#define PIT_HZ 1193182UL

volatile unsigned long tui_ticks;
volatile unsigned char tui_frame_due;
unsigned tui_fps = 30;
void (*tui_tick_hook)(void);

static volatile unsigned frame_cnt;
static unsigned frame_div = 20;
static unsigned long chain_acc;
static unsigned divisor;
static int installed;
static void (__interrupt __far *old_int8)(void);

static void __interrupt __far isr(void)
{
    tui_ticks++;
    if (tui_tick_hook) tui_tick_hook();
    if (++frame_cnt >= frame_div) { frame_cnt = 0; tui_frame_due = 1; }
    chain_acc += divisor;
    if (chain_acc >= 65536UL) { chain_acc -= 65536UL; _chain_intr(old_int8); }   /* BIOS dostaje 18,2 Hz */
    else outp(0x20, 0x20);
}

void tui_timer_set(unsigned hz)
{
    if (hz < 100) hz = 100;
    if (hz > 1400) hz = 1400;
    frame_div = hz / (tui_fps ? tui_fps : 30);
    if (frame_div < 1) frame_div = 1;
    _disable();
    divisor = (unsigned)(PIT_HZ / hz);
    outp(0x43, 0x36); outp(0x40, divisor & 0xFF); outp(0x40, divisor >> 8);
    _enable();
}

void tui_timer_start(unsigned hz)
{
    if (!installed) {
        old_int8 = _dos_getvect(8);
        tui_ticks = 0; frame_cnt = 0; chain_acc = 0;
        _dos_setvect(8, isr);
        installed = 1;
    }
    tui_timer_set(hz);
}

void tui_timer_stop(void)
{
    if (!installed) return;
    _disable();
    outp(0x43, 0x36); outp(0x40, 0); outp(0x40, 0);
    _dos_setvect(8, old_int8);
    installed = 0;
    _enable();
}

unsigned long tui_ticks_now(void)
{
    unsigned long t;
    _disable(); t = tui_ticks; _enable();
    return t;
}
