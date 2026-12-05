/* Silnik MOD (ProTracker 4 kanaly, 15/31 probek) dla PLAYER.EXE przez Sound Blaster 2.0.
 * Szybki mikser 8086 w _asm (vtab[65][256] w pamieci far, SS:BP -> accbuf, ES:SI -> probka, DS:BX -> vtab).
 * Pierscien NBLK = 8 blokow DMA (LEAD_BLKS = 6) bez played_abs() i bez kolejki zdarzen tev[128].
 * Obsluga DMA 0/1/3, IRQ 2..15 (oba PIC), tryb high-speed 90h powyzej 23 kHz, zapis WAV, lista probek.
 * Kompilator: Open Watcom 2 (wcl -0 -ms); budowanie: bash tools/adlibplayer/build.sh (WSL). */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <fcntl.h>
#include <io.h>
#include <conio.h>
#include <dos.h>
#include <i86.h>
#include <malloc.h>
#include <direct.h>
#include <bios.h>
#include "tui.h"
#include "tuifiles.h"
#include "mod.h"

#define NCH 4
#define ROWS 64
#define NSAMPLES 31
#define MAX_SMP_LEN 65520u       /* want + 15u <= 65535u: bez przepełnienia 16-bit */
#define NBLK 8u                  /* pierscien 8 blokow DMA (potega 2) */
#define LEAD_BLKS 6u             /* maksymalne wyprzedzenie w blokach */
#define MAX_BLK_SIZE 1024u       /* maksymalny rozmiar jednego bloku DMA */
#define MAX_DMA_BUF (NBLK * MAX_BLK_SIZE)   /* 8192 B */
#define FOOTER "Enter Graj|Spc Pau|</> Poz|+/- Vol|,. Hz|P|W WAV|L|F10 Setup|Esc Wyj"
#define PAL_CLOCK 7093789UL
#define MAX_RATE 22050u
#define NOLIMIT_RATE 44100u      /* zgodne z SoundBlaster.OutputSampleRate */
#define MIN_RATE 3906u           /* TC = 0: najnizsze tempo DSP 2.0 */

/* ---- tablice ---- */
static const unsigned period_tab[36] = {
    856, 808, 762, 720, 678, 640, 604, 570, 538, 508, 480, 453,
    428, 404, 381, 360, 339, 320, 302, 285, 269, 254, 240, 226,
    214, 202, 190, 180, 170, 160, 151, 143, 135, 127, 120, 113 };
static const unsigned long ft_mul[16] = {
    65536UL, 65065UL, 64596UL, 64132UL, 63670UL, 63212UL, 62757UL, 62306UL,
    69433UL, 68933UL, 68438UL, 67945UL, 67456UL, 66971UL, 66489UL, 66011UL };
static unsigned fine(unsigned per, unsigned char ft) { return (unsigned)(((unsigned long)per * ft_mul[ft & 15] + 32768UL) >> 16); }
static const char note_letters[12][3] = { "C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-" };
static const unsigned rate_list[4] = { 4000, 6000, 8000, 11025 };

/* Porty sterownika DMA 8237 (kanaly 0..3; kanal 2 to stacja dyskietek). */
static const unsigned dma_addr_port[4] = { 0x00, 0x02, 0x04, 0x06 };
static const unsigned dma_cnt_port[4]  = { 0x01, 0x03, 0x05, 0x07 };
static const unsigned dma_page_port[4] = { 0x87, 0x83, 0x81, 0x82 };

/* ---- zarzadzanie pamiecia far (segment z offsetem 0) ---- */
static void far *far_alloc_seg(unsigned size, void far **raw_out, unsigned *seg_out)
{
    void far *raw = _fmalloc(size + 15u);
    unsigned long phys;
    unsigned seg;
    if (!raw) { *raw_out = 0; *seg_out = 0; return 0; }
    phys = ((unsigned long)FP_SEG(raw) << 4) + FP_OFF(raw);
    seg = (unsigned)((phys + 15UL) >> 4);
    *raw_out = raw;
    *seg_out = seg;
    return MK_FP(seg, 0);
}

/* ---- stan karty (BLASTER) ---- */
static unsigned sb_base = 0x220, sb_irq = 7, sb_dma = 1;
static unsigned dsp_major, dsp_minor;
static volatile unsigned irqs;           /* liczba zakonczonych blokow DSP */
static void far *dma_raw;                /* wskaznik do _ffree w mod_stop */
static unsigned char far *dmabuf;        /* bufor DMA (MAX_DMA_BUF, bez przekroczenia 64 KB) */
static unsigned dma_page, dma_off;
static unsigned blk_size = 256u, dma_buf_size = NBLK * 256u;
static int nolimit;
#define MAXR (nolimit ? NOLIMIT_RATE : MAX_RATE)
static unsigned rate = 4000;
static unsigned long arate;
static unsigned long step_k;
static unsigned tc;
static int sb_running;
static int irq_installed;
static void (__interrupt __far *old_irq)(void);
static unsigned char old_pic1, old_pic2;
static unsigned irq_vec;

/* vtab[65][256] w pamieci far (16 640 B): probki MOD sa signed 8-bit (-128..+127). */
static void far *vtab_raw;
static unsigned vtab_seg;

static void init_vtab(void)
{
    unsigned v, b;
    for (v = 0; v <= 64u; v++) {
        signed char far *row_ptr = (signed char far *)MK_FP(vtab_seg, v * 256u);
        for (b = 0; b < 256u; b++)
            row_ptr[b] = (signed char)(((long)(signed char)b * (long)v) / 64L);
    }
}

/* ---- stan odtwarzania ---- */
typedef struct {
    unsigned long pos, step;             /* pozycja 16.16 i krok */
    unsigned sseg;                       /* segment probki (offset 0) */
    unsigned lend, llen, lstart, dlen;   /* granice petli i dlugosc */
    int v;                               /* glosnosc efektywna: 0..64 */
    unsigned char active, smp, base, dnote, fx, par, porta, vspd, vdep, vpos;
    unsigned period, eff, target;
    int vol, voff, toff;                 /* vol 0..64, voff/toff ciagle przesuniecia LFO */
    unsigned pend_per, step_eff;
    unsigned char pend_on, pend_smp;
    unsigned char sft, ft, off9;
    unsigned char gliss, vwave, twave;
    unsigned char tspd, tdep, tpos;
    unsigned char loop_row, loop_cnt;
    unsigned char trig;
} chan_t;

static chan_t chans[NCH];
static unsigned char far *pat[128];
static void far *pat_raw[128];
static unsigned pat_seg[128];
static void far *sraw[32];
static unsigned sseg[32];
static unsigned sdlen[32], slstart[32], sllen[32], slvol[32];
static unsigned char sdft[32];
static char sname[32][11];
static unsigned long sfull[32];
static int view_samples;
static unsigned char order[128];
static unsigned songlen, npat;
static char title[21];
static char status[64] = "";
static char playing_name[14] = "";
static int loaded;
static int playing, paused;
static unsigned speed, bpm, tick, row, pos;
static int jump_set, brk_set, loop_set;
static unsigned jump_to, brk_row, loop_pos, loop_target;
static unsigned char pat_delay, in_pat_delay;
static unsigned long tick_acc, ply;
static unsigned tick_left;
static int master = 64;
static int ui_dirty = 1;
static unsigned long und;
static unsigned filled;
static unsigned last_draw_irq;

typedef struct {
    unsigned pos, row, speed, bpm;
    unsigned long ply;
    int vol[NCH];
    unsigned char trig[NCH];
} snap_t;

static snap_t blk_snap[NBLK];
static snap_t disp;
static int lvl[NCH];
static unsigned char last_trig[NCH];

static unsigned char iobuf[1024];
static unsigned char hdr[1084];

/* ---- DSP ---- */
static int dsp_write(unsigned char v)
{
    unsigned long n = 0;
    while (inp(sb_base + 0xC) & 0x80) if (++n > 0xFFFFul) return 0;
    outp(sb_base + 0xC, v);
    return 1;
}

static int dsp_read(unsigned char *v)
{
    unsigned long n = 0;
    while (!(inp(sb_base + 0xE) & 0x80)) if (++n > 0xFFFFul) return 0;
    *v = (unsigned char)inp(sb_base + 0xA);
    return 1;
}

int mod_probe(unsigned base)
{
    unsigned n;
    outp(base + 0x6, 1);
    for (n = 0; n < 100; n++) inp(base + 0x6);
    outp(base + 0x6, 0);
    for (n = 0; n < 0x8000u; n++) if (inp(base + 0xA) == 0xAA) return 1;
    return 0;
}

static void dsp_version(void)
{
    unsigned char a = 0, b = 0;
    dsp_major = dsp_minor = 0;
    if (!dsp_write(0xE1)) return;
    if (dsp_read(&a) && dsp_read(&b)) { dsp_major = a; dsp_minor = b; }
}

static void sb_rate_set(unsigned hz)
{
    unsigned div;
    if (hz < MIN_RATE) hz = MIN_RATE;
    if (hz > NOLIMIT_RATE) hz = NOLIMIT_RATE;
    div = (unsigned)((1000000UL + hz / 2u) / hz);
    if (div < 1u) div = 1u;
    if (div > 256u) div = 256u;
    tc = 256u - div;
    arate = 1000000UL / div;
    step_k = ((PAL_CLOCK / 2UL) << 8) / arate;
}

static void __interrupt __far sb_isr(void)
{
    irqs++;
    inp(sb_base + 0xE);
    if (sb_irq >= 8) outp(0xA0, 0x20);
    outp(0x20, 0x20);
}

/* ---- miks i odtwarzanie ---- */
static void set_step(chan_t *k)
{
    unsigned e = k->eff < 1 ? 1 : k->eff;
    if (e == k->step_eff) return;
    k->step_eff = e;
    k->step = (step_k << 8) / e;
}

static void set_steps(void)
{
    unsigned c;
    for (c = 0; c < NCH; c++) { chans[c].step_eff = 0; set_step(&chans[c]); }
}

/* Wyszukiwanie binarne w period_tab[36] (malejacej: 856..113) - najwyzej 6 porownan zamiast 36. */
static unsigned note_index(unsigned per)
{
    unsigned lo = 0, hi = 35;
    while (lo <= hi) {
        unsigned mid = (lo + hi) >> 1;
        unsigned v = period_tab[mid];
        if (v == per) return mid;
        if (per > v) {
            if (mid == 0) break;
            hi = mid - 1;
        } else {
            lo = mid + 1;
        }
    }
    return 0xFF;
}

static unsigned char nearest_note(unsigned per, unsigned char ft)
{
    unsigned i, best = 0, bd = 0xFFFFu;
    for (i = 0; i < 36; i++) {
        unsigned p = fine(period_tab[i], ft);
        unsigned d = p > per ? p - per : per - p;
        if (d < bd) { bd = d; best = i; }
    }
    return (unsigned char)best;
}

static void apply_sample(chan_t *k, unsigned char smp)
{
    k->smp = smp;
    k->vol = (int)slvol[smp];
    k->sseg = sseg[smp];
    k->dlen = sdlen[smp];
    k->lstart = slstart[smp];
    k->llen = sllen[smp];
    k->lend = (sllen[smp] > 2) ? (unsigned)(slstart[smp] + sllen[smp]) : sdlen[smp];
    k->sft = sdft[smp];
}

static void trig(chan_t *k, unsigned per)
{
    k->period = fine(per, k->ft);
    k->eff = k->period;
    k->base = (unsigned char)note_index(per);
    k->dnote = k->base;
    k->pos = 0;
    k->vpos = 0;
    k->tpos = 0;
    k->voff = 0;
    k->toff = 0;
    k->trig++;
    k->active = (unsigned char)(k->sseg != 0 && k->dlen != 0);
    set_step(k);
}

static const unsigned char sine_tab[32] = {
    0, 24, 49, 74, 97, 120, 141, 161, 180, 197, 212, 224, 235, 244, 250, 253,
    255, 253, 250, 244, 235, 224, 212, 197, 180, 161, 141, 120, 97, 74, 49, 24
};

static int wave(unsigned char i, unsigned char type)
{
    int v;
    switch (type & 3) {
    case 1: v = (i & 31) * 8; break;
    case 2: v = 255; break;
    case 3: return rand() % 511 - 255;
    default: v = sine_tab[i & 31]; break;
    }
    return (i & 32) ? -v : v;
}

static unsigned snap_note(unsigned per, unsigned char ft)
{
    unsigned i, best = per, bd = 0xFFFF;
    for (i = 0; i < 36; i++) {
        unsigned p = fine(period_tab[i], ft), d = p > per ? p - per : per - p;
        if (d < bd) { bd = d; best = p; }
    }
    return best;
}

static void porta(chan_t *k)
{
    if (k->target == 0) return;
    if (k->period < k->target) {
        k->period += k->porta;
        if (k->period > k->target) k->period = k->target;
        k->base = 0xFF;
    } else if (k->period > k->target) {
        k->period -= k->porta;
        if (k->period < k->target) k->period = k->target;
        k->base = 0xFF;
    }
    if (k->gliss) k->eff = snap_note(k->period, k->ft);
}

static void volslide(chan_t *k, unsigned char par)
{
    unsigned char x = par >> 4, y = par & 0x0F;
    k->vol += x ? x : -(int)y;
    if (k->vol < 0) k->vol = 0;
    if (k->vol > 64) k->vol = 64;
}

static void vib(chan_t *k)
{
    k->vpos += k->vspd;
    k->voff = (wave(k->vpos, k->vwave) * (int)k->vdep) / 128;
    k->eff = (unsigned)((int)k->period + k->voff);
    if (k->eff < 54) k->eff = 54;
}

static void trem(chan_t *k)
{
    k->tpos += k->tspd;
    k->toff = (wave(k->tpos, k->twave) * (int)k->tdep) / 64;
}

static void apply_offset9(chan_t *k)
{
    unsigned off = (unsigned)k->off9 * 256u;
    if (off >= k->dlen) {
        if (k->llen > 2) k->pos = (unsigned long)k->lstart << 16;
        else k->active = 0;
    } else {
        k->pos = (unsigned long)off << 16;
    }
}

static void tick_fx(chan_t *k, unsigned t)
{
    unsigned char x = k->par >> 4, y = k->par & 0x0F;
    if (k->fx == 0xE) {
        if (x == 0x9 && y && t % y == 0) {
            k->pos = 0;
            k->active = (unsigned char)(k->sseg != 0 && k->dlen != 0);
        }
        if (x == 0xC && t == y) k->vol = 0;
        if (x == 0xD && k->pend_on && t == y) {
            k->pend_on = 0;
            if (k->pend_smp >= 1 && k->pend_smp <= 31) apply_sample(k, k->pend_smp);
            k->ft = k->sft;
            if (k->pend_per) trig(k, k->pend_per);
        }
    }
    if (t == 0) return;
    switch (k->fx) {
    case 0x0:
        if (k->par && k->period) {
            unsigned step_n = t % 3u;
            if (step_n == 0) k->eff = k->period;
            else {
                unsigned char b = k->base != 0xFF ? k->base : nearest_note(k->period, k->ft);
                unsigned idx = (unsigned)b + (step_n == 1 ? x : y);
                k->eff = idx < 36 ? fine(period_tab[idx], k->ft) : k->period;
            }
        }
        break;
    case 0x1:
        k->period = k->period > 113 + k->par ? k->period - k->par : 113;
        k->eff = k->period; k->base = 0xFF;
        break;
    case 0x2:
        k->period = k->period + k->par < 856 ? k->period + k->par : 856;
        k->eff = k->period; k->base = 0xFF;
        break;
    case 0x3: porta(k); if (!k->gliss) k->eff = k->period; break;
    case 0x4: vib(k); break;
    case 0x5: porta(k); if (!k->gliss) k->eff = k->period; volslide(k, k->par); break;
    case 0x6: vib(k); volslide(k, k->par); break;
    case 0x7: trem(k); break;
    case 0xA: volslide(k, k->par); break;
    default: break;
    }
}

static int rendering, song_end;

static void reset_pat_loops(void)
{
    unsigned c;
    for (c = 0; c < NCH; c++) { chans[c].loop_row = 0; chans[c].loop_cnt = 0; }
}

static void advance(void)
{
    if (loop_set) {
        pos = loop_pos;
        row = loop_target;
        loop_set = jump_set = brk_set = 0;
    } else if (jump_set || brk_set) {
        if (rendering && jump_set && jump_to <= pos) song_end = 1;
        pos = jump_set ? jump_to : pos + 1;
        row = brk_set ? brk_row : 0;
        jump_set = brk_set = 0;
        reset_pat_loops();
    } else if (++row >= ROWS) {
        row = 0;
        pos++;
        reset_pat_loops();
    }
    if (pos >= songlen) { pos = 0; song_end = 1; }
}

static void process_row(void)
{
    unsigned c;
    unsigned char far *rowp;
    if (pos >= songlen || !pat[order[pos]]) return;
    rowp = pat[order[pos]] + row * 16u;
    for (c = 0; c < NCH; c++) {
        chan_t *k = &chans[c];
        unsigned char far *p = rowp + c * 4u;
        unsigned char b0 = p[0], b1 = p[1], b2 = p[2], b3 = p[3];
        unsigned char smp = (unsigned char)((b0 & 0xF0) | (b2 >> 4));
        unsigned per = ((unsigned)(b0 & 0x0F) << 8) | b1;
        unsigned char fx = b2 & 0x0F, par = b3, x = par >> 4, y = par & 0x0F;
        k->fx = fx;
        k->par = par;
        if (fx == 0xE && x == 0xD && y != 0) {
            k->pend_on = (unsigned char)(per != 0 || smp != 0);
            k->pend_per = per;
            k->pend_smp = smp;
            k->ft = k->sft;
            continue;
        }
        if (smp >= 1 && smp <= 31) {
            if (fx == 0x3 || fx == 0x5) k->vol = (int)slvol[smp];
            else apply_sample(k, smp);
        }
        if (fx == 0xE && x == 0x5) k->sft = y;
        k->ft = k->sft;
        if (fx == 0x9 && par) k->off9 = par;
        if (fx == 0xE && x == 0x3) k->gliss = y & 1;
        if (fx == 0xE && x == 0x4) k->vwave = y & 3;
        if (fx == 0xE && x == 0x7) k->twave = y & 3;
        if (fx == 0xE && x == 0x6) {
            if (y == 0) k->loop_row = (unsigned char)row;
            else {
                if (k->loop_cnt == 0) k->loop_cnt = y; else k->loop_cnt--;
                if (k->loop_cnt) { loop_set = 1; loop_pos = pos; loop_target = k->loop_row; }
            }
        }
        if (fx == 0xE && x == 0xE && y) pat_delay = y;
        if (fx == 0x7) { if (x) k->tspd = x; if (y) k->tdep = y; }
        if (per) {
            if (fx == 0x3 || fx == 0x5) k->target = fine(per, k->ft);
            else {
                trig(k, per);
                if (fx == 0x9) apply_offset9(k);
            }
        }
        if (fx == 0x3 && par) k->porta = par;
        if (fx == 0x4 || fx == 0x6) { if (x) k->vspd = x; if (y) k->vdep = y; }
        if (fx == 0xC) k->vol = par > 64 ? 64 : par;
        if (fx == 0xE) {
            if (x == 0x1) { k->period = k->period > 113 + y ? k->period - y : 113; k->base = 0xFF; }
            else if (x == 0x2) { k->period = k->period + y < 856 ? k->period + y : 856; k->base = 0xFF; }
            else if (x == 0xA) { k->vol += y; if (k->vol > 64) k->vol = 64; }
            else if (x == 0xB) { k->vol -= y; if (k->vol < 0) k->vol = 0; }
        }
        if (fx == 0xB) { jump_set = 1; jump_to = par < songlen ? par : 0; }
        if (fx == 0xD) { brk_set = 1; brk_row = (unsigned)(x * 10 + y); if (brk_row >= ROWS) brk_row = 0; }
        if (fx == 0xF && par) { if (par < 32) speed = par; else bpm = par; }
    }
}

static void run_tick(void)
{
    unsigned c;
    if (tick == 0 && !in_pat_delay) process_row();
    for (c = 0; c < NCH; c++) {
        chan_t *k = &chans[c];
        if (k->fx != 0x4 && k->fx != 0x6) k->voff = 0;
        if (k->fx != 0x7) k->toff = 0;
        k->eff = (unsigned)((int)k->period + k->voff);
        if (k->period && k->eff < 54) k->eff = 54;
        tick_fx(k, tick);
        {
            int vv = k->vol + k->toff;
            k->v = (vv < 0 ? 0 : vv > 64 ? 64 : vv) * master / 64;
        }
        set_step(k);
    }
    if (++tick >= speed) {
        tick = 0;
        for (c = 0; c < NCH; c++) chans[c].pend_on = 0;
        if (pat_delay > 0) {
            pat_delay--;
            in_pat_delay = 1;
        } else {
            in_pat_delay = 0;
            advance();
        }
    }
}

static void next_tick_len(void)
{
    unsigned long d = 2UL * bpm;
    tick_acc += arate * 5UL;
    tick_left = (unsigned)(tick_acc / d);
    tick_acc %= d;
    if (tick_left == 0) tick_left = 1;
}

static int accbuf[MAX_BLK_SIZE];

/* Szybki mikser 8086:
 * ES = mk_sseg (offset 0), DS = mk_vseg (vtab[65][256]), SS = DGROUP (ss:[bp] -> accbuf)
 * SI = pos_hi, DX = pos_lo, DI = step_lo, BP = mk_acc, CX = mk_cnt, BH = mk_vol (0..64) */
static unsigned mk_sseg, mk_vseg, mk_pos_hi, mk_pos_lo, mk_step_lo, mk_step_hi, mk_acc, mk_cnt;
static unsigned char mk_vol;

static void mix_kernel(void)
{
    _asm {
        push si
        push di
        push bp
        push ds
        mov  cx, mk_cnt
        or   cx, cx
        jnz  kgo
        jmp  kzero
    kgo:
        mov  ax, mk_sseg
        mov  es, ax
        mov  si, mk_pos_hi
        mov  dx, mk_pos_lo
        mov  di, mk_step_lo
        mov  bp, mk_acc
        mov  bh, mk_vol
        mov  ax, mk_step_hi
        push ax
        mov  ax, mk_vseg
        mov  ds, ax
        pop  ax
        or   ax, ax
        jz   klp0
        cmp  ax, 1
        je   klp1
    klpn:
        mov  bl, es:[si]
        mov  al, ds:[bx]
        cbw
        add  ss:[bp], ax
        add  bp, 2
        add  dx, di
        adc  si, ss:mk_step_hi
        loop klpn
        jmp  kdone
    klp0:
        mov  bl, es:[si]
        mov  al, ds:[bx]
        cbw
        add  ss:[bp], ax
        add  bp, 2
        add  dx, di
        adc  si, 0
        loop klp0
        jmp  kdone
    klp1:
        mov  bl, es:[si]
        mov  al, ds:[bx]
        cbw
        add  ss:[bp], ax
        add  bp, 2
        add  dx, di
        adc  si, 1
        loop klp1
    kdone:
        pop  ds
        mov  mk_pos_hi, si
        mov  mk_pos_lo, dx
        jmp  kexit
    kzero:
        pop  ds
    kexit:
        pop  bp
        pop  di
        pop  si
    }
}

static void mix_channel(chan_t *k, unsigned n)
{
    unsigned long pos = k->pos, step = k->step;
    unsigned lend = k->lend, llen = k->llen, done = 0;
    if (step == 0) step = 1;
    if (k->v == 0) {
        while (done < n) {
            unsigned long end = (unsigned long)lend << 16;
            unsigned rem = n - done;
            unsigned cnt;
            if ((unsigned)(pos >> 16) >= lend) {
                if (llen <= 2) { k->active = 0; break; }
                while ((unsigned)(pos >> 16) >= lend) pos -= (unsigned long)llen << 16;
            }
            if (((end - pos) >> 10) >= step) {
                pos += step * (unsigned long)rem;
                break;
            }
            {
                unsigned long span = (end - pos - 1UL) / step + 1UL;
                cnt = span < rem ? (unsigned)span : rem;
            }
            pos += step * (unsigned long)cnt;
            done += cnt;
        }
        k->pos = pos;
        return;
    }
    mk_sseg = k->sseg;
    mk_vseg = vtab_seg;
    mk_vol = (unsigned char)k->v;
    mk_step_lo = (unsigned)(step & 0xFFFFul);
    mk_step_hi = (unsigned)(step >> 16);
    while (done < n) {
        unsigned long end = (unsigned long)lend << 16;
        unsigned rem = n - done;
        unsigned cnt;
        if ((unsigned)(pos >> 16) >= lend) {
            if (llen <= 2) { k->active = 0; break; }
            while ((unsigned)(pos >> 16) >= lend) pos -= (unsigned long)llen << 16;
        }
        if (((end - pos) >> 10) >= step) {
            cnt = rem;
        } else {
            unsigned long span = (end - pos - 1UL) / step + 1UL;
            cnt = span < rem ? (unsigned)span : rem;
        }
        if (cnt == 0) break;
        mk_cnt = cnt;
        mk_pos_hi = (unsigned)(pos >> 16);
        mk_pos_lo = (unsigned)(pos & 0xFFFFul);
        mk_acc = (unsigned)(accbuf + done);
        mix_kernel();
        pos = ((unsigned long)mk_pos_hi << 16) | mk_pos_lo;
        done += cnt;
    }
    k->pos = pos;
}

static unsigned mc_dseg, mc_doff, mc_cnt;

static void zero_acc(void)
{
    _asm {
        push di
        push ds
        pop  es
        cld
        mov  di, offset accbuf
        mov  cx, mc_cnt
        xor  ax, ax
        rep  stosw
        pop  di
    }
}

static void clip_out(void)
{
    _asm {
        push si
        push di
        cld
        mov  si, offset accbuf
        mov  ax, mc_dseg
        mov  es, ax
        mov  di, mc_doff
        mov  cx, mc_cnt
        or   cx, cx
        jz   cdone
    clp:
        lodsw
        sar  ax, 1
        add  ax, 128
        test ah, ah
        jz   cst
        js   cneg
        mov  al, 255
        jmp  cst
    cneg:
        xor  al, al
    cst:
        stosb
        loop clp
    cdone:
        pop  di
        pop  si
    }
}

static void mix_samples(unsigned char far *dst, unsigned n)
{
    chan_t *k;
    mc_cnt = n;
    zero_acc();
    for (k = chans; k < chans + NCH; k++) if (k->active) mix_channel(k, n);
    mc_dseg = FP_SEG(dst); mc_doff = FP_OFF(dst);
    clip_out();
}

static void take_snap(snap_t *s)
{
    unsigned c;
    s->pos = pos; s->row = row; s->speed = speed; s->bpm = bpm; s->ply = ply;
    for (c = 0; c < NCH; c++) {
        s->vol[c] = chans[c].active ? chans[c].vol : 0;
        s->trig[c] = chans[c].trig;
    }
}

static unsigned mix_driver(unsigned char far *dst, unsigned n)
{
    unsigned i = 0;
    while (i < n) {
        unsigned chunk;
        if (tick_left == 0) {
            if (rendering && song_end) return i;
            run_tick();
            next_tick_len();
        }
        chunk = n - i < tick_left ? n - i : tick_left;
        mix_samples(dst + i, chunk);
        tick_left -= chunk;
        i += chunk;
    }
    return n;
}

static void pump_blocks(void)
{
    unsigned cur_irqs = irqs;
    if (sb_running && (int)(filled - cur_irqs) <= 0) {
        unsigned i0 = cur_irqs & (NBLK - 1u);
        unsigned i1 = (cur_irqs + 1u) & (NBLK - 1u);
        und++;
        take_snap(&blk_snap[i0]);
        blk_snap[i1] = blk_snap[i0];
        filled = cur_irqs + 2u;                  /* nigdy nie nadpisuj aktywnego bloku DMA */
    }
    while ((unsigned)(filled - cur_irqs) < LEAD_BLKS) {
        unsigned idx = filled & (NBLK - 1u);
        unsigned char far *dst = dmabuf + idx * blk_size;
        if (playing && !paused) {
            mix_driver(dst, blk_size);
            ply += blk_size;
        } else {
            _fmemset(dst, 128, blk_size);
        }
        take_snap(&blk_snap[idx]);
        filled++;
    }
}

/* ---- DMA i start DSP ---- */
static void dma_setup(void)
{
    outp(0x0A, (unsigned char)(0x04 | sb_dma));
    outp(0x0C, 0);
    outp(0x0B, (unsigned char)(0x58 | sb_dma));
    outp(dma_addr_port[sb_dma], (unsigned char)(dma_off & 0xFF));
    outp(dma_addr_port[sb_dma], (unsigned char)(dma_off >> 8));
    outp(dma_page_port[sb_dma], (unsigned char)dma_page);
    outp(dma_cnt_port[sb_dma], (unsigned char)((dma_buf_size - 1u) & 0xFF));
    outp(dma_cnt_port[sb_dma], (unsigned char)((dma_buf_size - 1u) >> 8));
    outp(0x0A, (unsigned char)sb_dma);
}

static void sb_stop(void)
{
    mod_probe(sb_base);
    outp(0x0A, (unsigned char)(0x04 | sb_dma));
    sb_running = 0;
}

static int sb_start(void)
{
    blk_size = rate <= 6000u ? 256u : rate <= 12000u ? 512u : 1024u;
    dma_buf_size = NBLK * blk_size;
    irqs = 0;
    filled = 0;
    last_draw_irq = 0;
    pump_blocks();
    if (!mod_probe(sb_base)) return 0;
    dma_setup();
    dsp_write(0xD1);
    dsp_write(0x40); dsp_write((unsigned char)tc);
    dsp_write(0x48);
    dsp_write((unsigned char)((blk_size - 1u) & 0xFF));
    dsp_write((unsigned char)((blk_size - 1u) >> 8));
    dsp_write(arate > 23000UL ? 0x90 : 0x1C);
    sb_running = 1;
    return 1;
}

static int alloc_dma(void)
{
    unsigned long phys;
    if (dma_raw) return 1;
    /* W najgorszym razie wyrównanie do granicy 64 KB przeskakuje do MAX_DMA_BUF - 1 B. */
    dma_raw = _fmalloc(MAX_DMA_BUF * 2u + 16u);
    if (!dma_raw) return 0;
    phys = ((unsigned long)FP_SEG(dma_raw) << 4) + FP_OFF(dma_raw);
    phys = (phys + 15UL) & ~15UL;
    if ((phys & 0xFFFFUL) + MAX_DMA_BUF > 65536UL)
        phys = (phys + 0xFFFFUL) & ~0xFFFFUL;
    dmabuf = (unsigned char far *)MK_FP((unsigned)(phys >> 4), 0);
    dma_page = (unsigned)(phys >> 16);
    dma_off = (unsigned)(phys & 0xFFFFUL);
    return 1;
}

static void install_irq(void)
{
    if (irq_installed) return;
    if (sb_irq < 8) {
        irq_vec = 0x08u + sb_irq;
        old_irq = _dos_getvect(irq_vec);
        _dos_setvect(irq_vec, sb_isr);
        old_pic1 = (unsigned char)inp(0x21);
        outp(0x21, (unsigned char)(old_pic1 & ~(1u << sb_irq)));
    } else {
        irq_vec = 0x70u + (sb_irq - 8u);
        old_irq = _dos_getvect(irq_vec);
        _dos_setvect(irq_vec, sb_isr);
        old_pic1 = (unsigned char)inp(0x21);
        old_pic2 = (unsigned char)inp(0xA1);
        outp(0x21, (unsigned char)(old_pic1 & ~0x04));
        outp(0xA1, (unsigned char)(old_pic2 & ~(1u << (sb_irq - 8u))));
    }
    irq_installed = 1;
}

static void restore_irq(void)
{
    if (!irq_installed) return;
    outp(0x21, old_pic1);
    if (sb_irq >= 8) outp(0xA1, old_pic2);
    _dos_setvect(irq_vec, old_irq);
    irq_installed = 0;
}

/* ---- modul ---- */
static void free_module(void)
{
    unsigned i;
    for (i = 0; i < 128; i++) {
        if (pat_raw[i]) { _ffree(pat_raw[i]); pat_raw[i] = 0; }
        pat[i] = 0; pat_seg[i] = 0;
    }
    for (i = 0; i < 32; i++) {
        if (sraw[i]) { _ffree(sraw[i]); sraw[i] = 0; }
        sseg[i] = 0;
    }
    loaded = 0;
}

static unsigned be16(const unsigned char *p) { return ((unsigned)p[0] << 8) | p[1]; }

static unsigned long dos_filelen(int h)
{
    union REGS r;
    unsigned long sz;
    r.x.ax = 0x4202; r.x.bx = (unsigned)h; r.x.cx = 0; r.x.dx = 0;
    int86(0x21, &r, &r);
    if (r.x.cflag) return 0;
    sz = ((unsigned long)r.x.dx << 16) | r.x.ax;
    r.x.ax = 0x4200; r.x.bx = (unsigned)h; r.x.cx = 0; r.x.dx = 0;
    int86(0x21, &r, &r);
    return sz;
}

static void dos_seek_abs(int h, unsigned long off)
{
    union REGS r;
    r.x.ax = 0x4200;
    r.x.bx = (unsigned)h;
    r.x.cx = (unsigned)(off >> 16);
    r.x.dx = (unsigned)(off & 0xFFFFUL);
    int86(0x21, &r, &r);
}

static int is_mod_sig(const unsigned char *s)
{
    return !memcmp(s, "M.K.", 4) || !memcmp(s, "M!K!", 4) ||
           !memcmp(s, "4CHN", 4) || !memcmp(s, "FLT4", 4) ||
           !memcmp(s, "N.T.", 4) || !memcmp(s, "FEST", 4);
}

static int load_module(const char *name)
{
    int h;
    unsigned got = 0, i, p, nsmp, hdr_size, songlen_off, order_off;
    unsigned max_ord = 0, npat_file = 0;
    unsigned char used[128];
    unsigned long file_size, sum_samples = 0;
    free_module();
    if (_dos_open(name, O_RDONLY, &h)) { strcpy(status, "Blad otwarcia pliku"); return 0; }
    file_size = dos_filelen(h);
    if (file_size < 600UL) { _dos_close(h); strcpy(status, "Plik za krotki"); return 0; }
    if (_dos_read(h, hdr, file_size < 1084UL ? (unsigned)file_size : 1084u, &got) || got < 600u) {
        _dos_close(h); strcpy(status, "Blad odczytu naglowka"); return 0;
    }
    if (got == 1084u && is_mod_sig(hdr + 1080)) {
        nsmp = 31; hdr_size = 1084u; songlen_off = 950u; order_off = 952u;
    } else {
        unsigned sl15 = hdr[470];
        unsigned mo15 = 0;
        unsigned long rem;
        for (i = 1; i <= 15; i++) sum_samples += (unsigned long)be16(hdr + 20 + (i - 1) * 30 + 22) * 2UL;
        for (i = 0; i < sl15 && i < 128; i++) {
            if (hdr[472 + i] >= 128) { sl15 = 0; break; }
            if (hdr[472 + i] > mo15) mo15 = hdr[472 + i];
        }
        rem = file_size - 600UL;
        if (sl15 == 0 || sl15 > 128 || rem < sum_samples + 1024UL ||
            (rem - sum_samples) % 1024UL != 0 ||
            (rem - sum_samples) / 1024UL < (unsigned long)(mo15 + 1u) ||
            (rem - sum_samples) / 1024UL > 128UL) {
            _dos_close(h);
            strcpy(status, "Nie 4-kanalowy MOD (M.K.)");
            return 0;
        }
        nsmp = 15; hdr_size = 600u; songlen_off = 470u; order_off = 472u;
        dos_seek_abs(h, 600UL);
        sum_samples = 0;
    }
    for (i = 0; i < 20; i++) title[i] = (hdr[i] >= 32 && hdr[i] < 127) ? (char)hdr[i] : ' ';
    title[20] = 0;
    for (i = 1; i <= nsmp; i++) {
        const unsigned char *s = hdr + 20 + (i - 1) * 30;
        unsigned long full = (unsigned long)be16(s + 22) * 2UL;
        unsigned long ls = be16(s + 26) * 2UL, ll = be16(s + 28) * 2UL;
        sum_samples += full;
        slvol[i] = s[25] > 64 ? 64 : s[25];
        sdft[i] = s[24] & 0x0F;
        sfull[i] = full;
        for (p = 0; p < 10; p++) sname[i][p] = (s[p] >= 32 && s[p] < 127) ? (char)s[p] : ' ';
        sname[i][10] = 0;
        sdlen[i] = full > MAX_SMP_LEN ? MAX_SMP_LEN : (unsigned)full;
        slstart[i] = ls > MAX_SMP_LEN ? MAX_SMP_LEN : (unsigned)ls;
        sllen[i] = ll > 2 ? (ll > MAX_SMP_LEN ? MAX_SMP_LEN : (unsigned)ll) : 0;
    }
    for (; i <= 31; i++) {
        sdlen[i] = 0; slstart[i] = 0; sllen[i] = 0; slvol[i] = 0; sdft[i] = 0;
        sfull[i] = 0; sname[i][0] = 0;
    }
    songlen = hdr[songlen_off] > 128 ? 128 : hdr[songlen_off];
    if (songlen == 0) { _dos_close(h); strcpy(status, "Pusta lista pozycji"); return 0; }
    memset(used, 0, sizeof(used));
    for (i = 0; i < 128; i++) order[i] = hdr[order_off + i] & 0x7F;
    for (i = 0; i < songlen; i++) {
        used[order[i]] = 1;
        if (order[i] > max_ord) max_ord = order[i];
    }
    if (file_size >= (unsigned long)hdr_size + sum_samples)
        npat_file = (unsigned)((file_size - (unsigned long)hdr_size - sum_samples) / 1024UL);
    npat = (max_ord + 1u > npat_file) ? (max_ord + 1u) : npat_file;
    if (npat > 128u) npat = 128u;
    if (file_size >= (unsigned long)hdr_size) {
        unsigned long max_by_file = (file_size - (unsigned long)hdr_size) / 1024UL;
        if ((unsigned long)npat > max_by_file) npat = (unsigned)max_by_file;
    }
    if (npat <= max_ord) { _dos_close(h); strcpy(status, "Plik uszkodzony (wzorce)"); return 0; }
    for (p = 0; p < npat; p++) {
        if (_dos_read(h, iobuf, 1024u, &got) || got != 1024u) { _dos_close(h); free_module(); strcpy(status, "Plik uszkodzony (wzorce)"); return 0; }
        if (used[p]) {
            pat[p] = (unsigned char far *)far_alloc_seg(1024u, &pat_raw[p], &pat_seg[p]);
            if (!pat[p]) { _dos_close(h); free_module(); strcpy(status, "Brak pamieci (wzorce)"); return 0; }
            _fmemcpy(pat[p], iobuf, 1024u);
        }
    }
    for (i = 1; i <= nsmp; i++) {
        unsigned done = 0, want = sdlen[i];
        unsigned long total = sfull[i], skip;
        unsigned char far *dst = 0;
        if (!total) { sllen[i] = 0; continue; }
        if (want) {
            dst = (unsigned char far *)far_alloc_seg(want, &sraw[i], &sseg[i]);
            if (!dst) { strcpy(status, "Malo pamieci - czesc probek pominieta"); want = 0; sdlen[i] = 0; sllen[i] = 0; }
        }
        while (done < want) {
            unsigned chunk = want - done < sizeof(iobuf) ? want - done : sizeof(iobuf), g = 0;
            if (_dos_read(h, iobuf, chunk, &g) || g == 0) break;
            _fmemcpy(dst + done, iobuf, g);
            done += g;
        }
        skip = total - done;
        while (skip) {
            unsigned long s2 = skip > sizeof(iobuf) ? sizeof(iobuf) : skip;
            unsigned g = 0;
            if (_dos_read(h, iobuf, (unsigned)s2, &g) || g == 0) break;
            skip -= g;
        }
        if (sseg[i] && done < sdlen[i]) sdlen[i] = done;
        if (sseg[i] && sllen[i] && (unsigned long)slstart[i] + sllen[i] > sdlen[i])
            sllen[i] = sdlen[i] > slstart[i] ? sdlen[i] - slstart[i] : 0;
        if (sllen[i] <= 2) sllen[i] = 0;
    }
    _dos_close(h);
    loaded = 1;
    return 1;
}

/* ---- pliki (tuifiles.c) i listy (tui_list_t) ---- */
static tui_list_t samples;
static char sbuf[40];

static void put_digits(char *p, unsigned long v, int w)
{
    int i;
    for (i = w - 1; i >= 0; i--) { p[i] = (char)('0' + v % 10); v /= 10; }
}

static const char *sample_text(int i)
{
    unsigned n = (unsigned)i + 1;
    memset(sbuf, ' ', sizeof(sbuf) - 1);
    sbuf[sizeof(sbuf) - 1] = 0;
    put_digits(sbuf, n, 2);
    if (loaded) {
        memcpy(sbuf + 3, sname[n], 10);
        put_digits(sbuf + 14, sfull[n] > 99999UL ? 99999UL : sfull[n], 5);
        put_digits(sbuf + 20, slvol[n], 2);
    }
    return sbuf;
}

static const char *state_text(void)
{
    if (!playing) return "zatrzymany";
    return paused ? "pauza" : "gra";
}

static const char hex_dig[] = "0123456789ABCDEF";
static unsigned long prev_und = ~0UL;
static unsigned prev_pos = 0xFFFFu, prev_speed = 0xFFFFu, prev_bpm = 0xFFFFu;
static unsigned long prev_sec = ~0UL;
static int prev_vol[NCH] = { -1, -1, -1, -1 };
static int prev_lvl[NCH] = { -1, -1, -1, -1 };

static void draw_static(void)
{
    const char *cp = fb.cwd;
    int i;
    list.x = 2; list.y = 3; list.w = 28; list.h = 14;
    tui_frame("PLAYER - ProTracker MOD", loaded ? title : state_text(), FOOTER);
    tui_panel(1, 1, 30, 17, "Pliki");
    if (strlen(cp) > 26) cp += strlen(cp) - 26;
    tui_textn(3, 2, cp, 26, TUI_LABEL);
    if (fb.count == 0) tui_text(3, 3, "Brak plikow muzycznych", TUI_LABEL);
    list.mark = cur;
    tui_list_draw(&list);
    tui_panel(1, 18, 30, 6, "Kanaly");
    for (i = 0; i < NCH; i++) { tui_put(3, 19 + i, 'K', TUI_LABEL); tui_put(4, 19 + i, (unsigned char)('1' + i), TUI_LABEL); }
    tui_panel(32, 1, 48, 7, "Odtwarzanie");
    tui_label(34, 2, "Tytul:", "");
    tui_label(34, 3, "Plik:", "");
    tui_label(34, 4, "Stan:", "");
    tui_label(34, 5, "Tempo:", "");
    tui_label(34, 6, "Czas:", "");
    tui_text(55, 4, "UND:", TUI_LABEL);
    tui_text(55, 5, "Glos:", TUI_LABEL);
    tui_text(55, 6, "Rate:", TUI_LABEL);
    tui_text(62, 3, "Poz:", TUI_LABEL);
    if (view_samples) {
        tui_panel(32, 8, 48, 15, "Probki");
        tui_list_draw(&samples);
    } else tui_panel(32, 8, 48, 15, "Wzorzec");
    tui_textn(33, 23, status, 46, TUI_WARN);
}

static void draw_header(void)
{
    tui_status(loaded ? title : state_text());
    tui_fill(43, 2, 35, 1, ' ', TUI_TEXT); tui_text(43, 2, loaded ? title : "-", TUI_TEXT);
    tui_fill(43, 3, 13, 1, ' ', TUI_TEXT); tui_text(43, 3, playing_name[0] ? playing_name : "-", TUI_TEXT);
    tui_fill(43, 4, 10, 1, ' ', TUI_TEXT); tui_text(43, 4, state_text(), TUI_TEXT);
    tui_num(60, 4, und, 5, TUI_ERR);
    tui_numsp(61, 5, master, 2, TUI_TEXT);
    tui_numsp(61, 6, arate, 5, TUI_TEXT); tui_text(67, 6, "Hz", TUI_TEXT);
    tui_fill(70, 6, 9, 1, ' ', TUI_TEXT); if (nolimit) tui_text(70, 6, "bez lim.", TUI_WARN);
}

static void draw_dynamic(const snap_t *s, int full)
{
    int c;
    unsigned long sec = arate ? s->ply / arate : 0;
    if (full) {
        tui_put(45, 5, '/', TUI_TEXT);
        tui_put(73, 3, '/', TUI_TEXT);
        tui_num(74, 3, songlen, 2, TUI_TEXT);
    }
    if (s->speed != prev_speed) { prev_speed = s->speed; tui_num(43, 5, s->speed, 2, TUI_TEXT); }
    if (s->bpm != prev_bpm) { prev_bpm = s->bpm; tui_num(46, 5, s->bpm, 3, TUI_TEXT); }
    if (sec != prev_sec) { prev_sec = sec; tui_time(43, 6, sec, TUI_TEXT); }
    if (s->pos != prev_pos) { prev_pos = s->pos; tui_num(71, 3, s->pos, 2, TUI_TEXT); }
    for (c = 0; c < NCH; c++) {
        if (lvl[c] != prev_lvl[c]) {
            prev_lvl[c] = lvl[c];
            tui_vu(6, 19 + c, 20, (unsigned long)lvl[c], 64);
        }
        if (s->vol[c] != prev_vol[c]) {
            prev_vol[c] = s->vol[c];
            tui_numsp(27, 19 + c, s->vol[c], 2, TUI_TEXT);
        }
        lvl[c] -= 7;
        if (lvl[c] < 0) lvl[c] = 0;
    }
}

static void draw_pattern(const snap_t *s)
{
    const unsigned char far *base = pat[order[s->pos]];
    char line[47];
    int r, c;
    line[46] = 0;
    for (r = -6; r <= 6; r++) {
        int y = 15 + r, rr = (int)s->row + r;
        unsigned char at = r == 0 ? TUI_SEL : TUI_TEXT;
        const unsigned char far *rowp;
        char *o;
        if (rr < 0 || rr >= ROWS) {
            tui_fill(33, y, 46, 1, ' ', at);
            continue;
        }
        line[0] = (char)('0' + (unsigned)rr / 10u);
        line[1] = (char)('0' + (unsigned)rr % 10u);
        line[2] = ' ';
        rowp = base + (unsigned)rr * 16u;
        o = line + 3;
        for (c = 0; c < NCH; c++) {
            unsigned char b0 = rowp[0], b1 = rowp[1], b2 = rowp[2], b3 = rowp[3];
            unsigned per = ((unsigned)(b0 & 0x0F) << 8) | b1;
            unsigned char smp = (unsigned char)((b0 & 0xF0) | (b2 >> 4));
            unsigned char fx = b2 & 0x0F, par = b3;
            if (per) {
                unsigned idx = note_index(per);
                if (idx != 0xFF) {
                    const char *nl = note_letters[idx % 12u];
                    o[0] = nl[0];
                    o[1] = nl[1];
                    o[2] = (char)('1' + idx / 12u);
                } else {
                    o[0] = '?'; o[1] = '?'; o[2] = '?';
                }
            } else {
                o[0] = '-'; o[1] = '-'; o[2] = '-';
            }
            o[3] = ' ';
            if (smp) {
                o[4] = hex_dig[smp >> 4];
                o[5] = hex_dig[smp & 0x0F];
            } else {
                o[4] = '-'; o[5] = '-';
            }
            o[6] = ' ';
            if (fx || par) {
                o[7] = hex_dig[fx];
                o[8] = hex_dig[par >> 4];
                o[9] = hex_dig[par & 0x0F];
            } else {
                o[7] = '-'; o[8] = '-'; o[9] = '-';
            }
            if (c < NCH - 1) o[10] = ' ';
            o += 11;
            rowp += 4;
        }
        tui_text(33, y, line, at);
    }
}

static void draw(int full)
{
    snap_t *s = &disp;
    int c, patt = 0;
    static unsigned pat_pos = 0xFFFF, pat_row = 0xFFFF;
    if (!sb_running) {
        take_snap(&disp);
        for (c = 0; c < NCH; c++) lvl[c] = 0;
    }
    if (ui_dirty) { draw_static(); ui_dirty = 0; pat_pos = 0xFFFF; full = 1; }
    if (full) {
        draw_header();
        prev_und = und;
        prev_pos = 0xFFFFu;
        prev_speed = 0xFFFFu;
        prev_bpm = 0xFFFFu;
        prev_sec = ~0UL;
        for (c = 0; c < NCH; c++) { prev_vol[c] = -1; prev_lvl[c] = -1; }
    } else if (und != prev_und) {
        prev_und = und;
        tui_num(60, 4, und, 5, TUI_ERR);
    }
    draw_dynamic(s, full);
    if (!view_samples && loaded && s->pos < songlen && pat[order[s->pos]] && (pat_pos != s->pos || pat_row != s->row)) {
        patt = 1;
        pat_pos = s->pos; pat_row = s->row;
        draw_pattern(s);
    }
    if (full) tui_flush();
    else {
        tui_flush_rows(2, 7);
        tui_flush_rows(19, 23);
        if (patt) tui_flush_rows(9, 22);
    }
}

/* ---- sterowanie pozycja ---- */
static void seek(int dir)
{
    if (!loaded) return;
    if (dir > 0) pos = (pos + 1) % songlen;
    else pos = pos ? pos - 1 : songlen - 1;
    row = 0; tick = 0; tick_left = 0;
    jump_set = brk_set = loop_set = 0;
    pat_delay = in_pat_delay = 0;
    reset_pat_loops();
    chans[0].active = chans[1].active = chans[2].active = chans[3].active = 0;
    if (sb_running) { sb_stop(); sb_start(); }
}

static void reset_song(void)
{
    unsigned c;
    speed = 6; bpm = 125; tick = 0; row = 0; pos = 0;
    jump_set = brk_set = loop_set = 0;
    pat_delay = in_pat_delay = 0;
    tick_acc = 0; tick_left = 0; ply = 0;
    for (c = 0; c < NCH; c++) {
        chan_t *k = &chans[c];
        memset(k, 0, sizeof(*k));
        k->base = 0xFF; k->dnote = 0xFF;
    }
    memset(blk_snap, 0, sizeof(blk_snap));
    memset(&disp, 0, sizeof(disp));
    for (c = 0; c < NCH; c++) { lvl[c] = 0; last_trig[c] = 0; }
}

/* ---- zapis do pliku WAV (poza czasem rzeczywistym, bez UND) ---- */
static void wav_header(unsigned char *h, unsigned long data, unsigned long hz)
{
    unsigned i;
    unsigned long v[4];
    memset(h, 0, 44);
    memcpy(h, "RIFF", 4); memcpy(h + 8, "WAVEfmt ", 8); memcpy(h + 36, "data", 4);
    v[0] = data + 36; v[1] = hz; v[2] = hz; v[3] = data;
    for (i = 0; i < 4; i++) {
        h[4 + i] = (unsigned char)(v[0] >> (8 * i));
        h[24 + i] = (unsigned char)(v[1] >> (8 * i));
        h[28 + i] = (unsigned char)(v[2] >> (8 * i));
        h[40 + i] = (unsigned char)(v[3] >> (8 * i));
    }
    h[16] = 16; h[20] = 1; h[22] = 1; h[32] = 1; h[34] = 8;
}

static void render_wav(void)
{
    char wn[16];
    unsigned char h[44];
    unsigned i, w, n, k = 0;
    int fh;
    unsigned old_rate = rate;
    unsigned long total = 0, limit;
    if (!loaded) return;
    if (sb_running) sb_stop();
    for (i = 0; playing_name[i] && playing_name[i] != '.' && i < 8; i++) wn[i] = playing_name[i];
    strcpy(wn + i, ".WAV");
    if (_dos_creat(wn, _A_NORMAL, &fh)) { strcpy(status, "Blad zapisu pliku WAV"); playing = 0; return; }
    rate = MAX_RATE; sb_rate_set(rate);
    wav_header(h, 0, arate);
    _dos_write(fh, h, 44, &w);
    reset_song(); set_steps();
    rendering = 1; song_end = 0;
    limit = arate * 900UL;
    while (!song_end && total < limit) {
        n = mix_driver(dmabuf, MAX_BLK_SIZE);
        if (n && (_dos_write(fh, dmabuf, n, &w) || w != n)) { strcpy(status, "Blad zapisu (dysk pelny?)"); break; }
        total += n;
        if (n < MAX_BLK_SIZE) break;
        if ((++k & 7) == 0) {
            if (_bios_keybrd(_KEYBRD_READY)) { _bios_keybrd(_KEYBRD_READ); strcpy(status, "Zapis przerwany"); break; }
            strcpy(status, "Zapis WAV: ");
            put_digits(status + 11, total / arate, 4); status[15] = 's'; status[16] = 0;
            tui_fill(33, 23, 46, 1, ' ', TUI_TEXT); tui_textn(33, 23, status, 46, TUI_WARN); tui_flush_rows(23, 23);
        }
    }
    rendering = 0;
    wav_header(h, total, arate);
    lseek(fh, 0L, SEEK_SET);
    _dos_write(fh, h, 44, &w);
    _dos_close(fh);
    if (strncmp(status, "Zapis przerwany", 15) && strncmp(status, "Blad", 4)) {
        strcpy(status, "Zapisano ");
        strcat(status, wn);
    }
    rate = old_rate; sb_rate_set(rate);
    reset_song(); set_steps();
    playing = 0; paused = 0;
}

/* ---- interfejs modulu (PLAYER.EXE) ---- */
static int sb_ready;
static int need_frame = 1;
static int rate_set;

static int cpu_is_286(void);
#pragma aux cpu_is_286 = "push sp" "pop ax" "cmp ax, sp" "mov ax, 0" "jne done" "inc ax" "done:" value [ax] modify [ax];

static int mod_init(char *msg)
{
    if (sb_ready) return 1;
    if (!rate_set) { rate_set = 1; if (cpu_is_286()) rate = 11025; }
    if (!vtab_seg && !far_alloc_seg(65u * 256u, &vtab_raw, &vtab_seg)) {
        strcpy(msg, "Brak pamieci na tabele vtab");
        return 0;
    }
    if (!dmabuf && !alloc_dma()) {
        if (vtab_raw) { _ffree(vtab_raw); vtab_raw = 0; vtab_seg = 0; }
        strcpy(msg, "Brak pamieci na bufor DMA");
        return 0;
    }
    if (!mod_probe(sb_base)) {
        if (dma_raw) { _ffree(dma_raw); dma_raw = 0; dmabuf = 0; }
        if (vtab_raw) { _ffree(vtab_raw); vtab_raw = 0; vtab_seg = 0; }
        strcpy(msg, "Brak Sound Blastera na wybranym porcie (F10 Setup)");
        return 0;
    }
    dsp_version();
    init_vtab();
    sb_rate_set(rate);
    install_irq();
    samples.x = 33; samples.y = 9; samples.w = 46; samples.h = 13;
    samples.count = NSAMPLES; samples.sel = 0; samples.top = 0; samples.mark = -1; samples.item = sample_text;
    sb_ready = 1;
    return 1;
}

void mod_configure(unsigned base, unsigned irq, unsigned dma)
{
    if (sb_ready) return;
    sb_base = base; sb_irq = irq; sb_dma = dma;
}

int mod_start(int n, char *msg)
{
    if (!mod_init(msg)) return 0;
    if (sb_running) sb_stop();
    playing = 0; paused = 0;
    if (!load_module(fb.name[n])) {
        playing_name[0] = 0;
        strcpy(msg, status);
        mod_redraw();
        return 0;
    }
    reset_song();
    status[0] = 0;
    cur = n;
    strcpy(playing_name, fb.name[n]);
    playing = 1; paused = 0;
    set_steps();
    ui_dirty = 1;
    need_frame = 0;
    draw(1);                   /* narysuj pelny ekran przed startem DMA, zeby nie zjesc zapasu blokow */
    sb_start();
    return 1;
}

void mod_stop(void)
{
    if (sb_ready) {
        sb_stop();
        restore_irq();
        sb_ready = 0;
    }
    free_module();
    if (vtab_raw) { _ffree(vtab_raw); vtab_raw = 0; vtab_seg = 0; }
    if (dma_raw) { _ffree(dma_raw); dma_raw = 0; dmabuf = 0; }
    playing = 0; paused = 0; sb_running = 0;
}

int mod_in_samples(void) { return view_samples; }

void mod_message(const char *message)
{
    strcpy(status, message);
    mod_redraw();
}

void mod_redraw(void) { need_frame = 1; ui_dirty = 1; }

void mod_frame(void)
{
    pump_blocks();
    if (sb_running) {
        unsigned cur_irqs = irqs;
        if (need_frame || (cur_irqs != last_draw_irq &&
            (((unsigned)(filled - cur_irqs) >= 4u && (unsigned)(cur_irqs - last_draw_irq) >= (blk_size <= 256u ? 2u : 1u)) ||
             (unsigned)(cur_irqs - last_draw_irq) >= 6u))) {
            int full = need_frame;
            unsigned c;
            last_draw_irq = cur_irqs;
            need_frame = 0;
            disp = blk_snap[cur_irqs & (NBLK - 1u)];
            for (c = 0; c < NCH; c++) {
                if (disp.trig[c] != last_trig[c]) {
                    last_trig[c] = disp.trig[c];
                    lvl[c] = disp.vol[c];
                }
            }
            draw(full);
            pump_blocks();
        }
    } else if (need_frame) {
        need_frame = 0;
        draw(1);
    }
}

static void apply_rate(unsigned hz)
{
    rate = hz;
    sb_rate_set(rate);
    set_steps();
    if (sb_running) { sb_stop(); sb_start(); }
}

void mod_key(unsigned key)
{
    unsigned char ch = TUI_ASCII(key);
    tui_list_t *active = view_samples ? &samples : &list;
    if (view_samples && (ch == 13 || ch == 8)) return;
    if (ui_dirty ? tui_list_key(active, key) : tui_list_move(active, key)) return;
    if (ch == ' ') { if (!playing) return; paused = !paused; }
    else if (ch == 'w' || ch == 'W') render_wav();
    else if (ch == 'l' || ch == 'L') { nolimit = !nolimit; if (!nolimit && rate > MAX_RATE) apply_rate(MAX_RATE); }
    else if (ch == 'p' || ch == 'P') { view_samples = !view_samples; samples.top = 0; samples.sel = 0; }
    else if (ch == '+' || ch == '=') { if (master < 64) master += 4; if (master > 64) master = 64; }
    else if (ch == '-') { if (master > 0) master -= 4; if (master < 0) master = 0; }
    else if (ch == 'r' || ch == 'R') {
        unsigned nr = 0, k2;
        for (k2 = 0; k2 < 4; k2++) if (rate_list[k2] == rate) nr = (k2 + 1) % 4;
        apply_rate(rate_list[nr]);
    }
    else if (ch == ',' || ch == '<') apply_rate(rate > MIN_RATE + 500u ? rate - 500u : MIN_RATE);
    else if (ch == '.' || ch == '>') apply_rate(rate + 500u < MAXR ? rate + 500u : MAXR);
    else if (ch == '[') apply_rate(rate > MIN_RATE + 100u ? rate - 100u : MIN_RATE);
    else if (ch == ']') apply_rate(rate + 100u < MAXR ? rate + 100u : MAXR);
    else if (key == TUI_KEY_LEFT) seek(-1);
    else if (key == TUI_KEY_RIGHT) seek(1);
    else return;
    mod_redraw();
}
