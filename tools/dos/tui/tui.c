/* TUI dla DOS/8086: bufor cienia, szablon okna, panele, miary, lista, dziennik. Patrz tui.h. Open Watcom, -0 -ms. */
#include <string.h>
#include <dos.h>
#include <i86.h>
#include <bios.h>
#include "tui.h"

static unsigned far *vram;
static unsigned video_mode, video_segment;
static unsigned back[TUI_COLS * TUI_ROWS], front[TUI_COLS * TUI_ROWS];
static char title_text[40];

/* ---- start i koniec ---- */
void tui_init(void)
{
    union REGS r;
    int i;
    r.x.ax = 0x1100; int86(0x11, &r, &r);                     /* wyposazenie BIOS-u: bity 4-5 wybieraja monitor */
    video_mode = (r.x.ax & 0x30) == 0x30 ? 7 : 3;
    video_segment = video_mode == 7 ? 0xB000 : 0xB800;
    vram = (unsigned far *)MK_FP(video_segment, 0);
    r.x.ax = video_mode; int86(0x10, &r, &r);                 /* tekst 80x25: MDA/Hercules albo CGA */
    r.x.ax = 0x0100; r.x.cx = 0x2000; int86(0x10, &r, &r);    /* ukryj kursor */
    for (i = 0; i < TUI_COLS * TUI_ROWS; i++) { back[i] = ((unsigned)TUI_BG << 8) | ' '; front[i] = 0xFFFF; } /* 0xFFFF: pierwszy flush zapisze wszystko */
}

void tui_done(void)
{
    union REGS r;
    tui_timer_stop();
    r.x.ax = video_mode; int86(0x10, &r, &r);
    r.x.ax = 0x0100; r.x.cx = 0x0607; int86(0x10, &r, &r);    /* kursor z powrotem */
}

/* ---- bufor cienia ---- */
void tui_put(int x, int y, unsigned char ch, unsigned char at)
{
    if (x >= 0 && x < TUI_COLS && y >= 0 && y < TUI_ROWS) back[y * TUI_COLS + x] = ((unsigned)at << 8) | ch;
}

void tui_text(int x, int y, const char *s, unsigned char at)
{
    while (*s) tui_put(x++, y, (unsigned char)*s++, at);
}

void tui_textn(int x, int y, const char *s, int max, unsigned char at)
{
    while (*s && max-- > 0) tui_put(x++, y, (unsigned char)*s++, at);
}

void tui_fill(int x, int y, int w, int h, unsigned char ch, unsigned char at)
{
    int right = x + w, bottom = y + h;
    unsigned cell = ((unsigned)at << 8) | ch;
    if (x < 0) x = 0;
    if (y < 0) y = 0;
    if (right > TUI_COLS) right = TUI_COLS;
    if (bottom > TUI_ROWS) bottom = TUI_ROWS;
    if (x >= right || y >= bottom) return;
    while (y < bottom) {
        unsigned *dst = back + y++ * TUI_COLS + x;
        int n = right - x;
        while (n--) *dst++ = cell;
    }
}

void tui_num(int x, int y, unsigned long v, int width, unsigned char at)
{
    int i;
    for (i = width - 1; i >= 0; i--) { tui_put(x + i, y, (unsigned char)('0' + v % 10), at); v /= 10; }
}

void tui_numsp(int x, int y, unsigned long v, int width, unsigned char at)
{
    int i;
    for (i = width - 1; i >= 0; i--) {
        tui_put(x + i, y, (unsigned char)((v || i == width - 1) ? '0' + v % 10 : ' '), at);
        v /= 10;
    }
}

void tui_hex(int x, int y, unsigned long v, int digits, unsigned char at)
{
    static const char hx[] = "0123456789ABCDEF";
    int i;
    for (i = digits - 1; i >= 0; i--) { tui_put(x + i, y, (unsigned char)hx[v & 15], at); v >>= 4; }
}

void tui_time(int x, int y, unsigned long seconds, unsigned char at)
{
    tui_num(x, y, (seconds / 60) % 100, 2, at);
    tui_put(x + 2, y, ':', at);
    tui_num(x + 3, y, seconds % 60, 2, at);
}

/* Wskazniki zamiast indeksow: na 8088 ok. 2x szybciej. */
void tui_flush_rows(int y0, int y1)
{
    unsigned n, o;
    unsigned *b, *f;
    unsigned far *v;
    if (y0 < 0) y0 = 0;
    if (y1 > TUI_ROWS) y1 = TUI_ROWS;
    if (y1 <= y0) return;
    o = (unsigned)y0 * TUI_COLS;
    n = (unsigned)(y1 - y0) * TUI_COLS;
    b = back + o; f = front + o; v = vram + o;
    while (n--) { if (*b != *f) { *f = *b; *v = *b; } b++; f++; v++; }
}

void tui_flush(void) { tui_flush_rows(0, TUI_ROWS); }

/* ---- szablon okna ---- */
static void draw_title_bar(const char *status)
{
    int len;
    tui_fill(0, 0, TUI_COLS, 1, ' ', TUI_TITLE);
    tui_text(2, 0, title_text, TUI_TITLE_HI);
    if (status) {
        len = (int)strlen(status);
        tui_text(TUI_COLS - 2 - len, 0, status, TUI_TITLE);
    }
}

void tui_frame(const char *title, const char *status, const char *footer)
{
    int x = 1;
    tui_fill(0, 0, TUI_COLS, TUI_ROWS, ' ', TUI_BG);
    strncpy(title_text, title ? title : "", sizeof(title_text) - 1);
    title_text[sizeof(title_text) - 1] = 0;
    draw_title_bar(status);
    tui_fill(0, TUI_ROWS - 1, TUI_COLS, 1, ' ', TUI_FOOT);
    while (footer && *footer) {
        /* pozycja: "Klawisz Opis" do '|' */
        int key = 1;
        for (; *footer && *footer != '|'; footer++) {
            if (key && *footer == ' ') { key = 0; x++; continue; }
            tui_put(x++, TUI_ROWS - 1, (unsigned char)*footer, key ? TUI_FOOT_KEY : TUI_FOOT);
        }
        if (*footer == '|') { footer++; x += 2; }
    }
}

void tui_status(const char *status)
{
    draw_title_bar(status);
}

void tui_panel(int x, int y, int w, int h, const char *title)
{
    int i;
    tui_fill(x, y, w, h, ' ', TUI_TEXT);
    for (i = 1; i < w - 1; i++) { tui_put(x + i, y, 0xCD, TUI_BORDER); tui_put(x + i, y + h - 1, 0xCD, TUI_BORDER); }
    for (i = 1; i < h - 1; i++) { tui_put(x, y + i, 0xBA, TUI_BORDER); tui_put(x + w - 1, y + i, 0xBA, TUI_BORDER); }
    tui_put(x, y, 0xC9, TUI_BORDER); tui_put(x + w - 1, y, 0xBB, TUI_BORDER);
    tui_put(x, y + h - 1, 0xC8, TUI_BORDER); tui_put(x + w - 1, y + h - 1, 0xBC, TUI_BORDER);
    if (title && *title) {
        tui_put(x + 2, y, ' ', TUI_LABEL);
        tui_text(x + 3, y, title, TUI_LABEL);
        tui_put(x + 3 + (int)strlen(title), y, ' ', TUI_LABEL);
    }
}

void tui_label(int x, int y, const char *label, const char *value)
{
    tui_text(x, y, label, TUI_LABEL);
    tui_text(x + 9, y, value, TUI_TEXT);
}

void tui_result(int x, int y, int ok, const char *text)
{
    tui_text(x, y, ok ? "[ OK ]" : "[FAIL]", ok ? TUI_OK : TUI_ERR);
    tui_text(x + 7, y, text, TUI_TEXT);
}

/* ---- miary ---- */
void tui_gauge(int x, int y, int w, unsigned long value, unsigned long max)
{
    int i, n = 0;
    if (max) n = (int)((value > max ? max : value) * (unsigned long)w / max);
    for (i = 0; i < w; i++) tui_put(x + i, y, i < n ? TUI_FULL : TUI_SHADE, i < n ? TUI_OK : TUI_DIM);
}

void tui_vu(int x, int y, int w, unsigned long value, unsigned long max)
{
    int i, n = 0;
    if (max) n = (int)((value > max ? max : value) * (unsigned long)w / max);
    for (i = 0; i < w; i++) {
        unsigned char at = i * 100 / w > 85 ? TUI_ERR : i * 100 / w > 60 ? TUI_WARN : TUI_OK;
        tui_put(x + i, y, i < n ? TUI_FULL : TUI_SHADE, i < n ? at : TUI_DIM);
    }
}

void tui_vbar(int x, int ybottom, int h, unsigned long value, unsigned long max)
{
    int b, n = 0;
    if (max) n = (int)((value > max ? max : value) * (unsigned long)h / max);
    for (b = 0; b < h; b++) {
        unsigned char at = b * 100 / h > 80 ? TUI_ERR : b * 100 / h > 55 ? TUI_WARN : TUI_OK;
        tui_put(x, ybottom - b, b < n ? TUI_FULL : TUI_SHADE, b < n ? at : TUI_DIM);
    }
}

/* ---- lista ---- */
static void draw_list_row(const tui_list_t *l, int i)
{
    int n = l->top + i;
    unsigned char at = n == l->sel ? TUI_SEL : TUI_TEXT;
    tui_fill(l->x, l->y + i, l->w, 1, ' ', at);
    if (n < l->count) {
        tui_textn(l->x + 1, l->y + i, l->item(n), l->w - 2, at);
        if (n == l->mark) tui_put(l->x, l->y + i, 0x10, n == l->sel ? at : TUI_MARK);
    }
}

void tui_list_draw(tui_list_t *l)
{
    int i;
    if (l->sel >= l->count) l->sel = l->count - 1;
    if (l->sel < 0) l->sel = 0;
    if (l->sel < l->top) l->top = l->sel;
    if (l->sel >= l->top + l->h) l->top = l->sel - l->h + 1;
    if (l->top < 0) l->top = 0;
    for (i = 0; i < l->h; i++) draw_list_row(l, i);
}

int tui_list_key(tui_list_t *l, unsigned key)
{
    switch (key) {
    case TUI_KEY_UP:   if (l->sel > 0) l->sel--; return 1;
    case TUI_KEY_DOWN: if (l->sel + 1 < l->count) l->sel++; return 1;
    case TUI_KEY_PGUP: l->sel -= l->h; if (l->sel < 0) l->sel = 0; return 1;
    case TUI_KEY_PGDN: l->sel += l->h; if (l->sel >= l->count) l->sel = l->count > 0 ? l->count - 1 : 0; return 1;
    case TUI_KEY_HOME: l->sel = 0; return 1;
    case TUI_KEY_END:  l->sel = l->count > 0 ? l->count - 1 : 0; return 1;
    }
    return 0;
}

int tui_list_move(tui_list_t *l, unsigned key)
{
    int old = l->sel;
    if (!tui_list_key(l, key)) return 0;
    if (old == l->sel) return 1;
    if (l->sel < l->top || l->sel >= l->top + l->h) {
        tui_list_draw(l);
        tui_flush_rows(l->y, l->y + l->h);
    } else {
        int old_y = l->y + old - l->top, new_y = l->y + l->sel - l->top;
        draw_list_row(l, old - l->top);
        draw_list_row(l, l->sel - l->top);
        tui_flush_rows(old_y, old_y + 1);
        tui_flush_rows(new_y, new_y + 1);
    }
    return 1;
}

/* ---- dziennik ---- */
void tui_log_init(tui_log_t *log, int x, int y, int w, int h)
{
    log->x = x; log->y = y; log->w = w; log->h = h > TUI_LOG_LINES ? TUI_LOG_LINES : h;
    log->count = 0;
}

void tui_log_add(tui_log_t *log, const char *text, unsigned char at)
{
    int i;
    if (log->count >= log->h) {
        for (i = 1; i < log->count; i++) { strcpy(log->text[i - 1], log->text[i]); log->attr[i - 1] = log->attr[i]; }
        log->count = log->h - 1;
    }
    strncpy(log->text[log->count], text, TUI_LOG_WIDTH);
    log->text[log->count][TUI_LOG_WIDTH] = 0;
    log->attr[log->count] = at;
    log->count++;
}

void tui_log_draw(const tui_log_t *log)
{
    int i;
    tui_fill(log->x, log->y, log->w, log->h, ' ', TUI_TEXT);
    for (i = 0; i < log->count; i++) tui_textn(log->x, log->y + i, log->text[i], log->w, log->attr[i]);
}

/* ---- komunikat ---- */
unsigned tui_getkey(void)
{
    return _bios_keybrd(_KEYBRD_READY) ? _bios_keybrd(_KEYBRD_READ) : 0;
}

void tui_message(const char *title, const char *text, unsigned char at)
{
    static unsigned saved[(TUI_COLS - 4) * 5];       /* tlo pod oknem: przywracamy je po zamknieciu */
    int w = (int)strlen(text) + 6, x, y = 10, j;
    if (w < 30) w = 30;
    if (w > TUI_COLS - 4) w = TUI_COLS - 4;
    x = (TUI_COLS - w) / 2;
    for (j = 0; j < 5; j++) memcpy(saved + j * w, back + (y + j) * TUI_COLS + x, (unsigned)w * sizeof(unsigned));
    tui_panel(x, y, w, 5, title);
    tui_textn(x + 3, y + 2, text, w - 6, at);
    tui_text(x + (w - 20) / 2, y + 3, "[ nacisnij klawisz ]", TUI_DIM);
    tui_flush();
    while (!_bios_keybrd(_KEYBRD_READY)) { }
    _bios_keybrd(_KEYBRD_READ);
    for (j = 0; j < 5; j++) memcpy(back + (y + j) * TUI_COLS + x, saved + j * w, (unsigned)w * sizeof(unsigned));
    tui_flush();
}
