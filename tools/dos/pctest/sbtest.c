/* SBTEST.EXE - Sound Blaster 2.0 (DSP 220h, DMA 1, IRQ 7) na bibliotece TUI: reset, wersja 2.01, auto-init 8-bit z buforem
 * 4096 B (sinus), tempo 22 222 Hz, czeka na dwa IRQ 7 (kazdy blok) i sprząta (DSP reset, maska DMA, wektor i maska PIC).
 * Wyniki w panelu: SB OK / SB NOT FOUND / SB NO IRQ / SB NO MEMORY. Termin czekania liczony petla, nie tikami BIOS.
 * Bufor DMA nie moze przekroczyc granicy 64 KiB: przesuwamy go na granice, jesli trzeba. Esc konczy program. */
#include <conio.h>
#include <dos.h>
#include <i86.h>
#include "tui.h"

#define DSP_RESET  0x226
#define DSP_READ   0x22A
#define DSP_WRITE  0x22C
#define DSP_STATUS 0x22E
#define DMA_ADDR1  0x02
#define DMA_COUNT1 0x03
#define DMA_FLIP   0x0C
#define DMA_MASK   0x0A
#define DMA_MODE   0x0B
#define DMA_PAGE1  0x83
#define PIC_MASK   0x21
#define PIC_EOI    0x20

#define BUF_LEN 4096

static volatile unsigned irqs;

/* jedna tablica sinusa (256 probek, 8-bit bez znaku), powtarzana 16 razy w buforze */
static const unsigned char sine[256] = {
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

static void __interrupt __far isr(void)
{
    irqs++;
    inp(DSP_STATUS);            /* kwitowanie IRQ w DSP */
    outp(PIC_EOI, 0x20);
}

/* zapis do DSP; czeka na wolny bit 7 w 22Ch z limitem, wiec bez karty nie zawiesza sie */
static void dsp_write(unsigned char v)
{
    unsigned n = 0x4000;
    while ((inp(DSP_WRITE) & 0x80) && --n) {}
    outp(DSP_WRITE, v);
}

/* bajt z DSP (czeka na 22Eh bit 7, z limitem); -1 gdy brak odpowiedzi. Odczyt 22Eh kwituje IRQ, wiec tylko przed startem DMA */
static int dsp_read(void)
{
    unsigned n = 0x4000;
    while (!(inp(DSP_STATUS) & 0x80)) {
        if (!--n) return -1;
    }
    return inp(DSP_READ);
}

static void dsp_halt(void)
{
    unsigned n;
    outp(DSP_RESET, 1);
    for (n = 16; n; n--) inp(DSP_STATUS);   /* opoznienie */
    outp(DSP_RESET, 0);
}

/* 1 gdy DSP odpowiedzial AAh po resecie */
static int dsp_reset(void)
{
    unsigned n;
    dsp_halt();
    for (n = 1000; n; n--) {
        if (inp(DSP_READ) == 0xAA) return 1;
    }
    return 0;
}

/* 0 = OK, 1 = brak karty, 2 = brak IRQ 7, 3 = brak pamieci na bufor */
static int sb_test(void)
{
    unsigned seg, n, outer, old_mask, addr, i;
    unsigned long lin;
    unsigned char page;
    unsigned char __far *buf;
    void (__interrupt __far *old_vec)(void);
    int got = 0;

    if (!dsp_reset()) return 1;
    dsp_write(0xE1);                              /* wersja DSP: 2.01 */
    if (dsp_read() != 2) return 1;
    if (dsp_read() != 1) return 1;

    /* bufor: 8 KiB przydzialu, z tego 4 KiB od adresu bez przekroczenia granicy 64 KiB (przesuniecie <= 4 KiB) */
    if (_dos_allocmem(512, &seg)) return 3;
    lin = (unsigned long)seg << 4;
    if ((lin & 0xFFFFUL) > 0xF000UL) lin = (lin + 0xFFFFUL) & ~0xFFFFUL;
    buf = MK_FP((unsigned)(lin >> 4), 0);
    page = (unsigned char)(lin >> 16);
    addr = (unsigned)(lin & 0xFFFFUL);
    for (i = 0; i < BUF_LEN; i++) buf[i] = sine[i & 255];

    old_vec = _dos_getvect(0x0F);                 /* IRQ 7 = INT 0Fh */
    _dos_setvect(0x0F, isr);
    old_mask = inp(PIC_MASK);
    outp(PIC_MASK, old_mask & 0x7F);              /* odmaskuj IRQ 7 */

    outp(DMA_MASK, 0x05);                         /* maska kanalu 1 */
    outp(DMA_FLIP, 0);
    outp(DMA_ADDR1, addr & 0xFF);
    outp(DMA_ADDR1, addr >> 8);
    outp(DMA_PAGE1, page);
    outp(DMA_FLIP, 0);
    outp(DMA_COUNT1, 0xFF);                       /* licznik N-1 = 0FFFh: 4096 B */
    outp(DMA_COUNT1, 0x0F);
    outp(DMA_MODE, 0x59);                         /* single, auto-init, odczyt z pamieci */
    outp(DMA_MASK, 0x01);                         /* odmaskuj kanal 1 */

    dsp_write(0x40);                              /* tempo: 22 222 Hz (stala 211) */
    dsp_write(0xD3);
    dsp_write(0x48);                              /* blok 4096 probek */
    dsp_write(0xFF);
    dsp_write(0x0F);
    dsp_write(0x1C);                              /* start 8-bit auto-init */

    /* czekaj na dwa IRQ; termin w obiegach petli (64 x 65536), nie tikami BIOS */
    for (outer = 0x40; outer && !got; outer--) {
        n = 0;
        do {
            if (irqs >= 2) { got = 1; break; }
        } while (--n);
    }

    /* sprzatanie: DSP reset (zatrzymuje DMA), maska kanalu 1, przywroc PIC i wektor IRQ 7 */
    dsp_halt();
    outp(DMA_MASK, 0x05);
    outp(PIC_MASK, old_mask);
    _dos_setvect(0x0F, old_vec);
    _dos_freemem(seg);
    return got ? 0 : 2;
}

int main(void)
{
    int code;

    tui_init();
    tui_frame("SBTEST - Sound Blaster 2.0", "220h IRQ7 DMA1", "Esc Wyjscie");
    tui_panel(1, 1, 78, 21, "Wyniki");
    tui_flush();

    code = sb_test();
    switch (code) {
    case 0: tui_result(3, 3, 1, "SB OK"); break;
    case 1: tui_result(3, 3, 0, "SB NOT FOUND"); break;
    case 2: tui_result(3, 3, 0, "SB NO IRQ"); break;
    default: tui_result(3, 3, 0, "SB NO MEMORY"); break;
    }
    tui_text(3, 5, "Blok 4096 B, tempo 22 222 Hz, sinus; dwa IRQ 7 = dwa bloki", TUI_DIM);
    tui_flush();

    for (;;) {
        if (tui_getkey() == TUI_KEY_ESC) break;
    }
    tui_done();
    return 0;
}
