/* Trackery AdLib dla PLAYER.EXE (Open Watcom, 8086, model small).
 *
 * RAD (Reality ADlib Tracker v1.0 i v2.1): port publicznego (public domain) replayera RAD2 Shayde/Reality w wersji OPL2 -
 * pierwsze dwa operatory instrumentu, efekty 1,2,3,5,A,C,D,F; riffy i 4-operatorowe instrumenty v2.1 sa pomijane.
 * AMD (AMUSIC Adlib Tracker): wzorzec CmodPlayer z AdPlug (LGPL), podzbior efektow osiagalny z formatu AMD.
 * Dane utworu zostaja w pamieci pliku (far); wzorce AMD sa dekodowane w locie. */
#include <string.h>
#include "trk.h"

typedef unsigned char u8;
typedef unsigned short u16;
typedef u8 far *fp;

unsigned long trk_hz100 = 5000;
static int mode;                       /* 0 brak, 1 RAD, 2 AMD */
static u8 far *base;
static unsigned flen;

static const u16 op_ofs[9][2] = { {3, 0}, {4, 1}, {5, 2}, {0xB, 8}, {0xC, 9}, {0xD, 0xA}, {0x13, 0x10}, {0x14, 0x11}, {0x15, 0x12} };
static const u16 op_ofs_one[9] = { 0, 1, 2, 8, 9, 0xA, 0x10, 0x11, 0x12 };   /* modulator (AMD) */

static u8 regs[0xF6];

static void put(u16 reg, u8 val)
{
    if (reg >= 0xF6) return;
    if (regs[reg] == val) return;      /* sprzet zawsze zgodny z cieniem (wszystkie zapisy ida tedy) */
    regs[reg] = val;
    opl((u8)reg, val);
}

static u8 get(u16 reg) { return reg < 0xF6 ? regs[reg] : 0; }

/* ===================================================== RAD ===================================================== */
#define NTRACKS 100
#define KEYON 1
#define KEYOFF 2
#define KEYEDON 4

typedef struct { u8 fb, alg, detune, vol; u8 op[2][5]; } rinst_t;
typedef struct { signed char port, volslide; u16 tfreq; u8 toct, tspeed; signed char tdir; } rfx_t;
typedef struct { u8 lastinst; int inst; u8 vol, detA, detB, keyflags; u16 freq; u8 oct; rfx_t fx; } rch_t;

static rinst_t rins[127];
static rch_t rch[9];
static int rver;
static u8 rspeed, rspcnt, rmaster, rline;
static int rlinejump;
static unsigned rorder, rolen;
static fp rolist;
static fp rtracks[NTRACKS];
static fp rtrack;
static fp up;                          /* wskaznik rozpakowywania nuty */
static int nnote, noct, ninst, neffect, nparam;

static const u16 note_freq[12] = { 0x16b, 0x181, 0x198, 0x1b0, 0x1ca, 0x1e5, 0x202, 0x220, 0x241, 0x263, 0x287, 0x2ae };
static const u8 carrier2[7][2] = { {1, 0}, {1, 1}, {1, 0}, {1, 0}, {1, 0}, {1, 0}, {1, 1} };

static void r_reset_fx(rfx_t *fx) { fx->port = 0; fx->volslide = 0; fx->tdir = 0; }

static int r_unpack(u8 *last)
{
    u8 chanid = *up++, n;
    int note = 0;
    ninst = 0; neffect = 0; nparam = 0;
    if (rver >= 2) {
        if (chanid & 0x40) { n = *up++; note = n & 0x7F; if (n & 0x80) ninst = *last; }
        if (chanid & 0x20) { ninst = *up++; *last = (u8)ninst; }
        if (chanid & 0x10) { neffect = *up++; nparam = *up++; }
    } else {
        n = *up++;
        note = n & 0x7F;
        if (n & 0x80) ninst = 16;
        n = *up++;
        ninst |= n >> 4;
        if (ninst) *last = (u8)ninst;
        neffect = n & 0xF;
        if (neffect) nparam = *up++;
    }
    nnote = note & 15;
    noct = note >> 4;
    return (chanid & 0x80) != 0;
}

static fp r_gettrack(void)
{
    u8 t;
    if (rorder >= rolen) rorder = 0;
    t = rolist[rorder];
    if (t & 0x80) { rorder = t & 0x7F; if (rorder >= rolen) rorder = 0; t = rolist[rorder] & 0x7F; }
    if (t >= NTRACKS) return 0;
    return rtracks[t];
}

static fp r_skip_to_line(fp trk, u8 linenum)
{
    for (;;) {
        u8 lineid = *trk, chanid;
        if ((lineid & 0x7F) >= linenum) return trk;
        if (lineid & 0x80) break;
        trk++;
        do {
            chanid = *trk++;
            if (rver >= 2) {
                static const signed char ns[8] = { 0, 2, 1, 3, 1, 3, 2, 4 };
                trk += ns[(chanid >> 4) & 7];
            } else if (trk[1] & 0xF) trk += 3;
            else trk += 2;
        } while (!(chanid & 0x80));
    }
    return 0;
}

static void r_load_inst(int ch)
{
    rch_t *c = &rch[ch];
    rinst_t *in;
    int i;
    if (c->inst < 0) return;
    in = &rins[c->inst];
    c->vol = in->vol;
    c->detA = (u8)((in->detune + 1) >> 1);
    c->detB = (u8)(in->detune >> 1);
    put(0xC0 + ch, (u8)((in->fb << 1) | (in->alg == 1 ? 1 : 0)));
    for (i = 0; i < 2; i++) {
        const u8 *op = in->op[i];
        u16 reg = op_ofs[ch][i];
        u16 vol = (u16)(~op[1] & 0x3F);
        if (carrier2[in->alg][i]) { vol = vol * in->vol / 64; vol = vol * rmaster / 64; }
        put(reg + 0x20, op[0]);
        put(reg + 0x40, (u8)((op[1] & 0xC0) | ((vol ^ 0x3F) & 0x3F)));
        put(reg + 0x60, op[2]);
        put(reg + 0x80, op[3]);
        put(reg + 0xE0, op[4]);
    }
}

static void r_play_note_opl(int ch, int oct, int note)
{
    rch_t *c = &rch[ch];
    u16 freq;
    if (c->keyflags & KEYOFF) {
        c->keyflags &= (u8)~(KEYOFF | KEYEDON);
        put(0xB0 + ch, (u8)(get(0xB0 + ch) & ~0x20));
    }
    if (note > 12) return;
    freq = note_freq[note - 1];
    c->freq = freq;
    c->oct = (u8)oct;
    freq += c->detA;
    put(0xA0 + ch, (u8)(freq & 0xFF));
    if (c->keyflags & KEYON) c->keyflags = (u8)((c->keyflags & ~KEYON) | KEYEDON);
    put(0xB0 + ch, (u8)((freq >> 8) | (oct << 2) | ((c->keyflags & KEYEDON) ? 0x20 : 0)));
}

static void r_set_volume(int ch, u8 vol)
{
    rch_t *c = &rch[ch];
    rinst_t *in;
    int i;
    if (vol > 64) vol = 64;
    c->vol = vol;
    vol = (u8)(vol * rmaster / 64);
    if (c->inst < 0) return;
    in = &rins[c->inst];
    for (i = 0; i < 2; i++) {
        u16 opvol;
        if (!carrier2[in->alg][i]) continue;
        opvol = (u16)(((in->op[i][1] & 63) ^ 63) * vol / 64);
        put(0x40 + op_ofs[ch][i], (u8)((get(0x40 + op_ofs[ch][i]) & 0xC0) | (opvol ^ 0x3F)));
    }
}

static void r_portamento(int ch, rfx_t *fx, int amount, int tone)
{
    rch_t *c = &rch[ch];
    int freq = c->freq, oct = c->oct;
    freq += amount;
    if (freq < 0x156) { if (oct > 0) { oct--; freq += 0x2AE - 0x156; } else freq = 0x156; }
    else if (freq > 0x2AE) { if (oct < 7) { oct++; freq -= 0x2AE - 0x156; } else freq = 0x2AE; }
    if (tone) {
        if (amount >= 0) { if (oct > fx->toct || (oct == fx->toct && freq >= (int)fx->tfreq)) { freq = fx->tfreq; oct = fx->toct; } }
        else if (oct < fx->toct || (oct == fx->toct && freq <= (int)fx->tfreq)) { freq = fx->tfreq; oct = fx->toct; }
    }
    c->freq = (u16)freq;
    c->oct = (u8)oct;
    freq += c->detA;
    put(0xA0 + ch, (u8)(freq & 0xFF));
    put(0xB0 + ch, (u8)(((freq >> 8) & 3) | (oct << 2) | (get(0xB0 + ch) & 0xE0)));
}

static void r_slide_dir(int ch, rfx_t *fx)
{
    rch_t *c = &rch[ch];
    int speed = (signed char)fx->tspeed;
    if (speed > 0) {
        if (c->oct > fx->toct) speed = -speed;
        else if (c->oct == fx->toct) {
            if (c->freq > fx->tfreq) speed = -speed;
            else if (c->freq == fx->tfreq) speed = 0;
        }
    }
    fx->tdir = (signed char)speed;
}

static void r_play_note(int ch, int note, int oct, int inst, int cmd, int param)
{
    rch_t *c = &rch[ch];
    rfx_t *fx = &c->fx;
    if (cmd == 3) {
        if (note > 0 && note <= 12) { fx->toct = (u8)oct; fx->tfreq = note_freq[note - 1]; }
        goto toneslide;
    }
    if (inst > 0 && inst <= 127) {
        rinst_t *in = &rins[inst - 1];
        if (in->alg < 7) {
            c->inst = inst - 1;
            r_load_inst(ch);
            c->keyflags |= KEYOFF | KEYON;
        } else c->inst = -1;
    }
    if (note > 0) {
        if (note == 15) c->keyflags |= KEYOFF;
        r_play_note_opl(ch, oct, note);
    }
    switch (cmd) {
    case 0xC: r_set_volume(ch, (u8)param); break;
    case 0xF: rspeed = (u8)param; rspcnt = (u8)param; break;
    case 1: fx->port = (signed char)param; break;
    case 2: fx->port = (signed char)-param; break;
    case 5:
    case 0xA: {
        int v = param;
        if (v >= 50) v = -(v - 50);
        fx->volslide = (signed char)v;
        if (cmd != 5) break;
    }
    /* przejscie do toneslide (jak w oryginale) */
    toneslide:
        if (param) fx->tspeed = (u8)param;
        r_slide_dir(ch, fx);
        break;
    case 0xD: if (param < 64) rlinejump = param; break;
    }
}

static void r_play_line(void)
{
    int i;
    if (rspcnt > 0) rspcnt--;
    if (rspcnt > 0) return;
    rspcnt = rspeed;
    for (i = 0; i < 9; i++) r_reset_fx(&rch[i].fx);
    rlinejump = -1;
    if (rtrack && (*rtrack & 0x7F) <= rline) {
        u8 lineid = *rtrack;
        int last;
        up = rtrack + 1;
        do {
            int ch = *up & 15;
            if (ch > 8) ch = 8;
            last = r_unpack(&rch[ch].lastinst);
            r_play_note(ch, nnote, noct, ninst, neffect, nparam);
        } while (!last);
        rtrack = (lineid & 0x80) ? 0 : up;
    }
    rline++;
    if (rline >= 64 || rlinejump >= 0) {
        rline = (u8)(rlinejump >= 0 ? rlinejump : 0);
        rorder++;
        rtrack = r_gettrack();
        if (rline > 0 && rtrack) rtrack = r_skip_to_line(rtrack, rline);
    }
}

static void r_tick(void)
{
    int i;
    r_play_line();
    for (i = 0; i < 9; i++) {
        rch_t *c = &rch[i];
        if (c->fx.port) r_portamento(i, &c->fx, c->fx.port, 0);
        if (c->fx.volslide) {
            int v = (int)c->vol - c->fx.volslide;
            if (v < 0) v = 0;
            r_set_volume(i, (u8)v);
        }
        if (c->fx.tdir) r_portamento(i, &c->fx, c->fx.tdir, 1);
    }
}

static void r_stop(void)
{
    unsigned reg;
    int i;
    memset(regs, 0, sizeof(regs)); regs[1] = 0x20;      /* tak zostawia sprzet opl_reset() z player.c */
    for (reg = 0x60; reg < 0xA0; reg++) put(reg, 0xFF);   /* obwiednie dochodza do konca */
    rspcnt = 1; rorder = 0; rline = 0; rmaster = 64;
    rtrack = r_gettrack();
    for (i = 0; i < 9; i++) { memset(&rch[i], 0, sizeof(rch[i])); rch[i].inst = -1; }
}

int trk_load_rad(u8 far *d, unsigned len, char *msg)
{
    unsigned p = 0x11;
    u8 flags;
    static const char id[16] = "RAD by REALITY!!";
    unsigned i;
    mode = 0;
    base = d; flen = len;
    if (len < 0x20) { strcpy(msg, "RAD: plik za krotki"); return 0; }
    for (i = 0; i < 16; i++) if ((d[i] | 0x20) != ((u8)id[i] | 0x20)) {   /* "REALiTY" i "REALITY" w roznych plikach */ strcpy(msg, "To nie jest plik RAD"); return 0; }
    if (d[0x10] != 0x10 && d[0x10] != 0x21) { strcpy(msg, "RAD: tylko wersje 1.0 i 2.1"); return 0; }
    rver = d[0x10] >> 4;
    flags = d[p++];
    rspeed = flags & 0x1F;
    trk_hz100 = 5000;
    if (rver >= 2 && (flags & 0x20)) { trk_hz100 = (unsigned long)(d[p] | (d[p + 1] << 8)) * 40UL; p += 2; }
    if (flags & 0x40) trk_hz100 = 1820;
    if (rver >= 2 || (flags & 0x80)) { while (p < len && d[p]) p++; p++; }
    memset(rins, 0, sizeof(rins));
    for (;;) {
        u8 in;
        rinst_t *r;
        if (p >= len) { strcpy(msg, "RAD: uciety plik"); return 0; }
        in = d[p++];
        if (in == 0) break;
        if (in > 127) { strcpy(msg, "RAD: zly instrument"); return 0; }
        r = &rins[in - 1];
        if (rver >= 2) {
            u8 alg, b;
            p += 1 + d[p];                                   /* nazwa */
            alg = d[p++];
            r->alg = alg & 7;
            if (r->alg < 7) {
                int k;
                b = d[p++]; r->fb = b & 7;
                b = d[p++]; r->detune = b >> 4;
                r->vol = d[p++];
                for (k = 0; k < 4; k++, p += 5)
                    if (k < 2) { int j; for (j = 0; j < 5; j++) r->op[k][j] = d[p + j]; }
            } else p += 6;
            if (alg & 0x80) p += 2 + (d[p] | (d[p + 1] << 8));  /* riff instrumentu: pominiety */
        } else {
            r->alg = d[p + 8] & 1;
            r->fb = (d[p + 8] >> 1) & 7;
            r->detune = 0;
            r->vol = 64;
            r->op[0][0] = d[p]; r->op[1][0] = d[p + 1];
            r->op[0][1] = d[p + 2]; r->op[1][1] = d[p + 3];
            r->op[0][2] = d[p + 4]; r->op[1][2] = d[p + 5];
            r->op[0][3] = d[p + 6]; r->op[1][3] = d[p + 7];
            r->op[0][4] = d[p + 9]; r->op[1][4] = d[p + 10];
            p += 11;
        }
    }
    if (p >= len) { strcpy(msg, "RAD: uciety plik"); return 0; }
    rolen = d[p++];
    rolist = d + p;
    p += rolen;
    memset(rtracks, 0, sizeof(rtracks));
    if (rver >= 2) {
        for (;;) {
            u8 t;
            unsigned sz;
            if (p + 3 > len) break;
            t = d[p++];
            if (t >= NTRACKS) break;
            sz = d[p] | (d[p + 1] << 8);
            p += 2;
            rtracks[t] = d + p;
            p += sz;
        }
    } else {
        for (i = 0; i < 32; i++) {
            unsigned pos;
            if (p + 2 > len) break;
            pos = d[p] | (d[p + 1] << 8);
            p += 2;
            if (pos && pos < len) rtracks[i] = d + pos;
        }
    }
    if (rolen == 0) { strcpy(msg, "RAD: pusta lista pozycji"); return 0; }
    r_stop();
    mode = 1;
    return 1;
}

/* ===================================================== AMD ===================================================== */
typedef struct { u16 freq, nextfreq; u8 oct, vol1, vol2, inst, fx, info1, info2, key, nextoct, note, portainfo, vibinfo1, vibinfo2; signed char trigger; } mch_t;

static u8 ainst[26][11];
static mch_t ach[9];
static u8 aorder[128];
static unsigned alen, atracks[576], atrackord[64][9];
static int apacked;
static u8 aspeed, adel, asongend, aregbd;
static unsigned atempo, aord, arow;

static const u16 sa2_notes[12] = { 340, 363, 385, 408, 432, 458, 485, 514, 544, 577, 611, 647 };
static const u8 convfx[10] = { 0, 1, 2, 9, 17, 11, 13, 18, 3, 14 };
static const u8 convvol[64] = {
    0x00, 0x00, 0x00, 0x01, 0x01, 0x02, 0x02, 0x03, 0x03, 0x04, 0x04, 0x05, 0x05, 0x06, 0x06, 0x07,
    0x07, 0x08, 0x09, 0x09, 0x0a, 0x0a, 0x0b, 0x0c, 0x0c, 0x0d, 0x0e, 0x0e, 0x0f, 0x10, 0x10, 0x11,
    0x12, 0x13, 0x14, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1b, 0x1c, 0x1d, 0x1e, 0x1f, 0x21,
    0x22, 0x23, 0x25, 0x26, 0x28, 0x29, 0x2b, 0x2d, 0x2e, 0x30, 0x32, 0x35, 0x37, 0x3a, 0x3c, 0x3f
};

typedef struct { u8 note, cmd, inst, p1, p2; } aev_t;

/* Zdarzenie wiersza row toru track (juz po konwersji efektow AMD -> ProTracker). */
static void a_event(unsigned track, unsigned row, aev_t *e)
{
    unsigned o;
    u8 b, b1, b2;
    memset(e, 0, sizeof(*e));
    if (track == 0 || track > 576) return;
    track--;
    if (!apacked) {
        o = 1072 + (track / 9) * (64u * 9u * 3u) + (row * 9u + (track % 9)) * 3u;
        /* niespakowane: tor = wzorzec*9 + kanal, ale wiersze sa przeplatane kanalami (jak w pliku) */
        if (o + 3 > flen) return;
        b = base[o]; b1 = base[o + 1]; b2 = base[o + 2];
    } else {
        unsigned j = 0;
        o = atracks[track];
        if (!o) return;
        for (;;) {
            if (o >= flen || j > row) return;
            b = base[o];
            if (b & 0x80) {
                unsigned len = b & 0x7F;
                if (len > 64 - j) len = 64 - j;
                if (len == 0) return;
                if (row < j + len) return;
                j += len; o++;
                continue;
            }
            if (j == row) break;
            j++; o += 3;
        }
        if (o + 3 > flen) return;
        b1 = base[o + 1]; b2 = base[o + 2];
    }
    b &= 0x7F;
    e->p1 = (u8)(b / 10); e->p2 = (u8)(b % 10);
    e->cmd = b1 & 0xF;
    e->inst = (u8)((b1 >> 4) + ((b2 & 1) << 4));
    e->note = (b2 >> 4) ? (u8)(((b2 & 0x0E) >> 1) * 12 + (b2 >> 4)) : 0;
    e->cmd = e->cmd < 10 ? convfx[e->cmd] : 0;
    if (e->cmd == 14) {
        if (e->p1 == 2) { e->cmd = 10; e->p1 = e->p2; e->p2 = 0; }
        if (e->p1 == 3) { e->cmd = 10; e->p1 = 0; }
    }
    if (e->cmd == 17) {
        unsigned vol = e->p1 * 10u + e->p2;
        vol = vol < 64 ? convvol[vol] : 63;
        e->p1 = (u8)(vol / 10); e->p2 = (u8)(vol % 10);
    }
}

static void a_setvolume(int ch)
{
    mch_t *c = &ach[ch];
    u8 *in = ainst[c->inst];
    put(0x40 + op_ofs_one[ch], (u8)(63 - c->vol2 + (in[9] & 192)));
    put(0x43 + op_ofs_one[ch], (u8)(63 - c->vol1 + (in[10] & 192)));
}

static void a_setfreq(int ch)
{
    mch_t *c = &ach[ch];
    put(0xA0 + ch, (u8)(c->freq & 255));
    put(0xB0 + ch, (u8)(((c->freq & 768) >> 8) + (c->oct << 2) + (c->key ? 32 : 0)));
}

static void a_playnote(int ch)
{
    mch_t *c = &ach[ch];
    u8 *in = ainst[c->inst];
    unsigned op = op_ofs_one[ch];
    put(0xB0 + ch, 0);
    put(0x20 + op, in[1]); put(0x23 + op, in[2]);
    put(0x60 + op, in[3]); put(0x63 + op, in[4]);
    put(0x80 + op, in[5]); put(0x83 + op, in[6]);
    put(0xE0 + op, in[7]); put(0xE3 + op, in[8]);
    put(0xC0 + ch, in[0]);
    put(0xBD, 0);
    c->key = 1;
    a_setfreq(ch);
    a_setvolume(ch);
}

static void a_setnote(int ch, int note)
{
    mch_t *c = &ach[ch];
    if (note == 127) { c->key = 0; a_setfreq(ch); return; }
    if (note > 96) note = 96; else if (note < 1) note = 1;
    c->freq = sa2_notes[(note - 1) % 12];
    c->oct = (u8)((note - 1) / 12);
}

static void a_slide_down(int ch, int amount)
{
    mch_t *c = &ach[ch];
    c->freq -= amount;
    if ((int)c->freq <= 342) { if (c->oct) { c->oct--; c->freq <<= 1; } else c->freq = 342; }
}

static void a_slide_up(int ch, int amount)
{
    mch_t *c = &ach[ch];
    c->freq += amount;
    if (c->freq >= 686) { if (c->oct < 7) { c->oct++; c->freq >>= 1; } else c->freq = 686; }
}

static void a_toneporta(int ch, u8 info)
{
    mch_t *c = &ach[ch];
    unsigned long cur = c->freq + ((unsigned long)c->oct << 10), nxt = c->nextfreq + ((unsigned long)c->nextoct << 10);
    if (cur < nxt) {
        a_slide_up(ch, info);
        if ((unsigned long)c->freq + ((unsigned long)c->oct << 10) > nxt) { c->freq = c->nextfreq; c->oct = c->nextoct; }
    }
    cur = c->freq + ((unsigned long)c->oct << 10);
    if (cur > nxt) {
        a_slide_down(ch, info);
        if ((unsigned long)c->freq + ((unsigned long)c->oct << 10) < nxt) { c->freq = c->nextfreq; c->oct = c->nextoct; }
    }
    a_setfreq(ch);
}

static void a_vol_up(int ch, int amount)
{
    mch_t *c = &ach[ch];
    c->vol1 = (u8)(c->vol1 + amount < 63 ? c->vol1 + amount : 63);
    c->vol2 = (u8)(c->vol2 + amount < 63 ? c->vol2 + amount : 63);
}

static void a_vol_down(int ch, int amount)
{
    mch_t *c = &ach[ch];
    c->vol1 = (u8)(c->vol1 - amount > 0 ? c->vol1 - amount : 0);
    c->vol2 = (u8)(c->vol2 - amount > 0 ? c->vol2 - amount : 0);
}

static void a_vol_up_alt(int ch, int amount)
{
    mch_t *c = &ach[ch];
    c->vol1 = (u8)(c->vol1 + amount < 63 ? c->vol1 + amount : 63);
    if (ainst[c->inst][0] & 1) c->vol2 = (u8)(c->vol2 + amount < 63 ? c->vol2 + amount : 63);
}

static void a_vol_down_alt(int ch, int amount)
{
    mch_t *c = &ach[ch];
    c->vol1 = (u8)(c->vol1 - amount > 0 ? c->vol1 - amount : 0);
    if (ainst[c->inst][0] & 1) c->vol2 = (u8)(c->vol2 - amount > 0 ? c->vol2 - amount : 0);
}

static int a_resolve_order(void)
{
    if (aord < alen) {
        while (aorder[aord] >= 0x80) {
            unsigned neword = aorder[aord] - 0x80u;
            if (neword <= aord) asongend = 1;
            if (neword == aord) return 0;
            aord = neword;
            if (aord >= alen) break;
        }
        if (aord >= alen) { asongend = 1; aord = 0; }
    } else { asongend = 1; aord = 0; }
    return 1;
}

static void a_rewind(void)
{
    unsigned reg;
    int i;
    asongend = adel = 0; aord = arow = 0; aregbd = 0;
    atempo = 50; aspeed = 6;
    memset(ach, 0, sizeof(ach));
    memset(regs, 0, sizeof(regs)); regs[1] = 0x20;
    for (reg = 0x60; reg < 0xA0; reg++) put(reg, 0xFF);
    for (i = 0; i < 9; i++) ach[i].vol1 = ach[i].vol2 = 0;
    trk_hz100 = atempo ? atempo * 100UL : 1820UL;
}

static void a_tick(void)
{
    u8 pattbreak = 0, donote, pattnr, chan, info1, info2, info, pattern_delay;
    aev_t ev;
    for (chan = 0; chan < 9; chan++) {
        mch_t *c = &ach[chan];
        info1 = c->info1; info2 = c->info2;
        info = (u8)(info1 * 10 + info2);
        switch (c->fx) {
        case 0:
            if (info) {
                if (c->trigger < 2) c->trigger++; else c->trigger = 0;
                switch (c->trigger) {
                case 0: a_setnote(chan, c->note); break;
                case 1: a_setnote(chan, c->note + info1); break;
                case 2: a_setnote(chan, c->note + info2);
                }
                a_setfreq(chan);
            }
            break;
        case 1: a_slide_up(chan, info); a_setfreq(chan); break;
        case 2: a_slide_down(chan, info); a_setfreq(chan); break;
        case 3: a_toneporta(chan, c->portainfo); break;
        case 10:
            if (adel % 4) break;
            if (info1) a_vol_up(chan, info1); else a_vol_down(chan, info2);
            a_setvolume(chan);
            break;
        }
    }
    if (adel) { adel--; return; }
    if (!a_resolve_order()) return;
    pattnr = aorder[aord] & 0x7F;
    pattern_delay = 0;
    for (chan = 0; chan < 9; chan++) {
        mch_t *c = &ach[chan];
        unsigned track = apacked ? atrackord[pattnr][chan] : (unsigned)pattnr * 9u + chan + 1u;
        if (!track) continue;
        a_event(track, arow, &ev);
        donote = 0;
        if (ev.inst) {
            c->inst = (u8)(ev.inst - 1);
            if (c->inst > 25) c->inst = 25;
            c->vol1 = (u8)(63 - (ainst[c->inst][10] & 63));
            c->vol2 = (u8)(63 - (ainst[c->inst][9] & 63));
            a_setvolume(chan);
        }
        if (ev.note && ev.cmd != 3) {
            c->note = ev.note;
            a_setnote(chan, ev.note);
            c->nextfreq = c->freq;
            c->nextoct = c->oct;
            if (ev.note != 127) donote = 1;
        }
        c->fx = ev.cmd; c->info1 = ev.p1; c->info2 = ev.p2;
        if (donote) a_playnote(chan);
        info1 = c->info1; info2 = c->info2;
        info = (u8)(info1 * 10 + info2);
        switch (c->fx) {
        case 3:
            if (ev.note) {
                if (ev.note < 13) c->nextfreq = sa2_notes[ev.note - 1];
                else if (ev.note % 12 > 0) c->nextfreq = sa2_notes[(ev.note % 12) - 1];
                else c->nextfreq = sa2_notes[11];
                c->nextoct = (u8)((ev.note - 1) / 12);
                if (ev.note == 127) { c->nextfreq = c->freq; c->nextoct = c->oct; }
            }
            if (info) c->portainfo = info;
            break;
        case 9:
            if (info1) c->vol1 = (u8)(info1 * 7); else c->vol2 = (u8)(info2 * 7);
            a_setvolume(chan);
            break;
        case 11:
            pattbreak = 1; arow = 0;
            if (info <= aord) asongend = 1;
            aord = info;
            break;
        case 13:
            if (!pattbreak) { pattbreak = 1; arow = info < 64 ? info : 0; aord++; }
            break;
        case 14:
            switch (info1) {
            case 0: if (info2) aregbd |= 128; else aregbd &= 127; put(0xBD, aregbd); break;
            case 1: if (info2) aregbd |= 64; else aregbd &= 191; put(0xBD, aregbd); break;
            case 4: a_vol_up_alt(chan, info2); a_setvolume(chan); break;
            case 5: a_vol_down_alt(chan, info2); a_setvolume(chan); break;
            case 6: a_slide_up(chan, info2); a_setfreq(chan); break;
            case 7: a_slide_down(chan, info2); a_setfreq(chan); break;
            case 8: pattern_delay = (u8)(info2 * aspeed); break;
            }
            break;
        case 17:
            c->vol1 = (u8)(info > 63 ? 63 : info);
            if (ainst[c->inst][0] & 1) c->vol2 = (u8)(info > 63 ? 63 : info);
            a_setvolume(chan);
            break;
        case 18:
            if (info <= 31 && info > 0) aspeed = info;
            if (info > 31 || !info) { atempo = info; trk_hz100 = atempo ? atempo * 100UL : 1820UL; }
            break;
        }
    }
    adel = (u8)(aspeed - 1 + pattern_delay);
    if (!pattbreak) { arow++; if (arow >= 64) { arow = 0; aord++; } }
    a_resolve_order();
}

int trk_load_amd(u8 far *d, unsigned len, char *msg)
{
    static const u8 id1[9] = { '<', 'o', 0xEF, 'Q', 'U', 0xEE, 'R', 'o', 'R' };
    static const u8 id2[9] = { 'M', 'a', 'D', 'o', 'K', 'a', 'N', '9', '6' };
    unsigned i, p, nop, version;
    int ok1 = 1, ok2 = 1;
    mode = 0;
    base = d; flen = len;
    if (len < 1073) { strcpy(msg, "AMD: plik za krotki"); return 0; }
    for (i = 0; i < 9; i++) { if (d[1062 + i] != id1[i]) ok1 = 0; if (d[1062 + i] != id2[i]) ok2 = 0; }
    if (!ok1 && !ok2) { strcpy(msg, "To nie jest plik AMD"); return 0; }
    version = d[1071];
    for (i = 0; i < 26; i++) {
        const u8 far *s = d + 48 + i * 34 + 23;
        u8 *w = ainst[i];
        w[1] = s[0]; w[9] = s[1]; w[3] = s[2]; w[5] = s[3]; w[7] = s[4]; w[2] = s[5];
        w[10] = s[6]; w[4] = s[7]; w[6] = s[8]; w[8] = s[9]; w[0] = s[10];
    }
    alen = d[932];
    nop = d[933] + 1u;
    if (alen == 0 || alen > 128 || nop > 64) { strcpy(msg, "AMD: zly naglowek"); return 0; }
    for (i = 0; i < 128; i++) aorder[i] = d[934 + i];
    for (i = 0; i < alen; i++) if ((aorder[i] & 0x7F) >= 64) { strcpy(msg, "AMD: zla lista pozycji"); return 0; }
    p = 1072;
    memset(atracks, 0, sizeof(atracks));
    apacked = version != 0x10;
    if (apacked) {
        unsigned numtrax, k, j;
        if (p + nop * 18 + 2 > len) { strcpy(msg, "AMD: uciety plik"); return 0; }
        for (i = 0; i < nop; i++)
            for (j = 0; j < 9; j++) {
                unsigned v = (d[p] | (d[p + 1] << 8)) + 1u;
                p += 2;
                atrackord[i][j] = v > 576 ? 0 : v;
            }
        numtrax = d[p] | (d[p + 1] << 8);
        p += 2;
        for (k = 0; k < numtrax; k++) {
            unsigned idx, rows = 0;
            if (p + 2 > len) break;
            idx = d[p] | (d[p + 1] << 8);
            p += 2;
            if (idx > 575) idx = 575;
            atracks[idx] = p;
            while (rows < 64 && p < len) {
                u8 b = d[p];
                if (b & 0x80) { unsigned n = b & 0x7F; if (n > 64 - rows) n = 64 - rows; if (!n) n = 1; rows += n; p++; }
                else { rows++; p += 3; }
            }
        }
    }
    a_rewind();
    mode = 2;
    return 1;
}

void trk_tick(void)
{
    if (mode == 1) r_tick();
    else if (mode == 2) a_tick();
}
