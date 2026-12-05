#include <conio.h>
#include <i86.h>
#include <string.h>
#include "dos-video.h"

enum { CGA, HERCULES, PLANAR, VGA, VBE };
enum { MAX_MODES = 128, HERCULES_ID = 0xFFFF };
VideoMode modes[MAX_MODES];
static unsigned count, original_mode, original_page;
static int original_vbe, hercules_active, mode_changed, monochrome_output;
static unsigned long bank_start;
static Byte palette[256];
static Byte far row_data[MAX_WIDTH * 4], row_mask[MAX_WIDTH / 4];

static unsigned word_at(const Byte *data, unsigned offset)
{
    return data[offset] | ((unsigned)data[offset + 1] << 8);
}

static int vbe_info(unsigned function, unsigned mode, void *buffer)
{
    union REGS r = { 0 };
    struct SREGS s;
    segread(&s);
    r.x.ax = function;
    r.x.cx = mode;
    r.x.di = FP_OFF(buffer);
    s.es = FP_SEG(buffer);
    int86x(0x10, &r, &r, &s);
    return r.x.ax == 0x004F;
}

static void legacy(unsigned kind, unsigned id, unsigned width, unsigned height,
    unsigned bits, const char *adapter)
{
    VideoMode *mode = &modes[count++];
    mode->id = id;
    mode->width = width;
    mode->height = height;
    mode->kind = kind;
    mode->bits = bits;
    mode->adapter = adapter;
}

static void detect_vbe(void)
{
    Byte controller[512] = "VBE2";
    Byte info[256];
    const unsigned far *list;
    union REGS r = { 0 };
    unsigned i;

    if (!vbe_info(0x4F00, 0, controller) || memcmp(controller, "VESA", 4) ||
        word_at(controller, 4) < 0x0102) return;
    list = MK_FP(word_at(controller, 16), word_at(controller, 14));
    if (!list) return;

    r.x.ax = 0x4F03;
    int86(0x10, &r, &r);
    if (r.x.ax == 0x004F && (r.x.bx & 0x1FF) >= 0x100) {
        original_vbe = 1;
        original_mode = r.x.bx;
    }

    for (i = 0; i < 512 && list[i] != 0xFFFF && count < MAX_MODES; i++) {
        unsigned id = list[i], width, height, bits, window, bytes, channel;
        unsigned granularity, window_size, pitch;
        VideoMode *mode = &modes[count];
        memset(info, 0, sizeof info);
        if (id < 0x100 || !vbe_info(0x4F01, id, info) ||
            (word_at(info, 0) & 0x51) != 0x11 || info[24] != 1) continue;
        for (window = 0; window < 2; window++)
            if ((info[2 + window] & 5) == 5 && word_at(info, 8 + 2 * window)) break;
        if (window == 2) continue;
        width = word_at(info, 18);
        height = word_at(info, 20);
        pitch = word_at(info, 16);
        granularity = word_at(info, 4);
        window_size = word_at(info, 6);
        bits = info[25];
        bytes = (bits + 7) / 8;
        if (!width || width > MAX_WIDTH || !height || height > 4096 ||
            !granularity || granularity > window_size || window_size > 64 ||
            pitch < width * bytes ||
            ((unsigned long)pitch * height - 1) / (1024UL * granularity) > 0xFFFFUL) continue;
        if (info[27] == 6 && (bits == 15 || bits == 16 || bits == 24 || bits == 32)) {
            for (channel = 0; channel < 3; channel++) {
                mode->size[channel] = info[31 + 2 * channel];
                mode->shift[channel] = info[32 + 2 * channel];
                if (!mode->size[channel] || mode->size[channel] > 8 ||
                    mode->size[channel] + mode->shift[channel] > bits) break;
            }
            if (channel != 3) continue;
        } else if (info[27] != 4 || bits != 8 || (controller[10] & 2)) continue;

        legacy(VBE, id, width, height, bits, "VESA");
        mode->pitch = pitch;
        mode->window = window;
        mode->segment = word_at(info, 8 + 2 * window);
        mode->granularity = granularity;
        mode->window_size = window_size;
    }
}

static int hercules_present(void)
{
    unsigned i;
    int seen = 0;
    for (i = 0; i < 60000u && seen != 3; i++)
        seen |= (inp(0x3BA) & 0x80) ? 1 : 2;
    return seen == 3;
}

unsigned detect_modes(void)
{
    union REGS r = { 0 };
    unsigned display, ega_memory, ega_switch;

    r.h.ah = 0x0F;
    int86(0x10, &r, &r);
    original_mode = r.h.al & 0x7F;
    original_page = r.h.bh;

    r.x.ax = 0x1A00;
    int86(0x10, &r, &r);
    display = r.h.al == 0x1A ? r.h.bl : 0;
    monochrome_output = display == 7 || display == 0x0B;
    r.x.ax = 0x1200;
    r.x.bx = 0x0010;
    int86(0x10, &r, &r);
    ega_memory = r.h.bl;
    ega_switch = r.h.cl & 0x0F;

    if (display == 7 || display == 8) {
        legacy(VGA, 0x13, 320, 200, 8, "VGA");
        legacy(PLANAR, 0x12, 640, 480, 4, "VGA");
        legacy(PLANAR, 0x11, 640, 480, 1, "VGA");
    } else if (display >= 0x0A && display <= 0x0C) {
        legacy(VGA, 0x13, 320, 200, 8, "MCGA");
        legacy(PLANAR, 0x11, 640, 480, 1, "MCGA");
    }
    if (display == 7 || display == 8 || display == 4 || display == 5 ||
        (!display && ega_memory <= 3)) {
        if (display == 5 || (!display && r.h.bh == 1))
            legacy(PLANAR, 0x0F, 640, 350, 1, "EGA");
        else {
            if (display == 7 || display == 8 ||
                (ega_memory && ega_memory <= 3 && (ega_switch == 2 || ega_switch == 3 ||
                ega_switch == 8 || ega_switch == 9)))
                legacy(PLANAR, 0x10, 640, 350, 4, "EGA");
            legacy(PLANAR, 0x0E, 640, 200, 4, "EGA");
            legacy(PLANAR, 0x0D, 320, 200, 4, "EGA");
        }
    }
    if (display == 2 || display == 4 || display == 8 || display == 0x0A ||
        display == 0x0C || (!display && ega_memory > 3 && original_mode != 7)) {
        legacy(CGA, 0x04, 320, 200, 2, "CGA");
        legacy(CGA, 0x06, 640, 200, 1, "CGA");
    }
    if ((display == 1 || (!display && ega_memory > 3 && original_mode == 7)) &&
        hercules_present()) legacy(HERCULES, HERCULES_ID, 720, 348, 1, "Hercules");
    detect_vbe();
    return count;
}

static unsigned bios_mode(unsigned ax, unsigned bx)
{
    union REGS r = { 0 };
    r.x.ax = ax;
    r.x.bx = bx;
    int86(0x10, &r, &r);
    return r.x.ax;
}

static void indexed_out(unsigned port, unsigned index, unsigned value)
{
    outp(port, index);
    outp(port + 1, value);
}

static void set_palette(const VideoMode *mode)
{
    static const Byte ega[16][3] = {
        {0,0,0}, {0,0,42}, {0,42,0}, {0,42,42}, {42,0,0}, {42,0,42}, {42,21,0}, {42,42,42},
        {21,21,21}, {21,21,63}, {21,63,21}, {21,63,63}, {63,21,21}, {63,21,63}, {63,63,21}, {63,63,63}
    };
    static const Byte cga[4] = { 0, 11, 13, 15 };
    unsigned i, j, colors = 1u << mode->bits;

    if (mode->bits == 8) outp(0x3C8, 0);
    for (i = 0; i < 256; i++) {
        int red = (i >> 5) * 9, green = ((i >> 2) & 7) * 9, blue = (i & 3) * 21;
        unsigned best = 0xFFFFu;
        if (mode->bits == 8) {
            if (monochrome_output) red = green = blue = i >> 2;
            outp(0x3C9, red); outp(0x3C9, green); outp(0x3C9, blue);
            continue;
        }
        for (j = 0; j < colors; j++) {
            const Byte *rgb = ega[mode->kind == CGA ? cga[j] : j];
            int dr = red - rgb[0], dg = green - rgb[1], db = blue - rgb[2];
            unsigned distance = dr * dr + dg * dg + db * db;
            if (distance < best) { best = distance; palette[i] = (Byte)j; }
        }
    }
}

int set_mode(const VideoMode *mode)
{
    mode_changed = 1;
    if (mode->kind == HERCULES) {
        static const Byte crtc[] = {
            0x35, 0x2D, 0x2E, 0x07, 0x5B, 0x02, 0x57, 0x57, 0x02, 0x03, 0, 0, 0, 0
        };
        unsigned i;
        outp(0x3BF, 1);
        outp(0x3B8, 2);
        for (i = 0; i < sizeof crtc; i++) indexed_out(0x3B4, i, crtc[i]);
        _fmemset(MK_FP(0xB000, 0), 0, 32768u);
        outp(0x3B8, 0x0B);
        hercules_active = 1;
    } else if (mode->kind == VBE) {
        if (bios_mode(0x4F02, mode->id) != 0x004F) return 0;
        bank_start = ~0UL;
    } else {
        bios_mode(mode->id, 0);
        if ((bios_mode(0x0F00, 0) & 0x7F) != mode->id) return 0;
        if (mode->id == 4) outp(0x3D9, 0x30);
    }
    if (mode->bits > 1 && mode->bits <= 8) set_palette(mode);
    return 1;
}

void restore_mode(void)
{
    if (!mode_changed) return;
    if (original_vbe && bios_mode(0x4F02, original_mode) == 0x004F) return;
    if (hercules_active) outp(0x3B8, 0x20);
    bios_mode(original_vbe ? 3 : original_mode, 0);
    bios_mode(0x0500 | original_page, 0);
    if (hercules_active) {
        outp(0x3B8, 0x29);
        outp(0x3BF, 0);
        hercules_active = 0;
    }
}

unsigned long pixel_color(const VideoMode *mode, const Byte *rgba)
{
    unsigned red = rgba[0], green = rgba[1], blue = rgba[2], alpha = rgba[3];
    unsigned index;
    if (alpha != 255) {
        red = (red * alpha + 127) / 255;
        green = (green * alpha + 127) / 255;
        blue = (blue * alpha + 127) / 255;
    }
    if (mode->bits == 1) return red * 30u + green * 59u + blue * 11u >= 12800u;
    if (mode->bits > 8) {
        if (monochrome_output) red = green = blue = (red * 30u + green * 59u + blue * 11u) / 100;
        return ((unsigned long)(red >> (8 - mode->size[0])) << mode->shift[0]) |
            ((unsigned long)(green >> (8 - mode->size[1])) << mode->shift[1]) |
            ((unsigned long)(blue >> (8 - mode->size[2])) << mode->shift[2]);
    }
    if (mode->bits == 8 && monochrome_output)
        return (red * 30u + green * 59u + blue * 11u) / 100;
    index = (red & 0xE0) | ((green & 0xE0) >> 3) | (blue >> 6);
    return mode->bits == 8 ? index : palette[index];
}

static int write_vbe(const VideoMode *mode, unsigned long offset, const Byte *data, unsigned length)
{
    unsigned long granularity = mode->granularity * 1024UL;
    unsigned long window_size = mode->window_size * 1024UL;
    while (length) {
        unsigned long available;
        unsigned chunk;
        if (offset < bank_start || offset - bank_start >= window_size) {
            union REGS r = { 0 };
            unsigned bank = (unsigned)(offset / granularity);
            r.x.ax = 0x4F05;
            r.x.bx = mode->window;
            r.x.dx = bank;
            int86(0x10, &r, &r);
            if (r.x.ax != 0x004F) return 0;
            bank_start = bank * granularity;
        }
        available = window_size - (offset - bank_start);
        chunk = available < length ? (unsigned)available : length;
        _fmemcpy(MK_FP(mode->segment, (unsigned)(offset - bank_start)), data, chunk);
        data += chunk;
        offset += chunk;
        length -= chunk;
    }
    return 1;
}

int write_rows(const VideoMode *mode, unsigned first, unsigned end, unsigned left, unsigned width,
    const unsigned long *pixels, const Byte *valid)
{
    unsigned x, y, plane, start, cells, pitch;
    unsigned planes = mode->kind == PLANAR && mode->bits == 4 ? 4 : 1;
    unsigned group_shift = mode->bits == 2 ? 2 : 3;
    unsigned group = 1u << group_shift;
    unsigned pixel_bits = 8u >> group_shift;
    unsigned bits = (1u << pixel_bits) - 1;
    if (mode->kind == VBE || mode->kind == VGA) {
        unsigned bytes = (mode->bits + 7) / 8;
        for (x = 0; x < width; x++) {
            unsigned long value = pixels[x];
            unsigned b;
            for (b = 0; b < bytes; b++, value >>= 8)
                row_data[x * bytes + b] = (Byte)value;
        }
        x = 0;
        while (x < width) {
            unsigned run, length;
            while (valid && x < width && !valid[x]) x++;
            if (x == width) break;
            run = x;
            if (!valid) x = width;
            else while (x < width && valid[x]) x++;
            length = (x - run) * bytes;
            for (y = first; y < end; y++) {
                if (mode->kind == VGA)
                    _fmemcpy(MK_FP(0xA000, y * 320u + left + run), row_data + run, length);
                else if (!write_vbe(mode, (unsigned long)y * mode->pitch + (left + run) * bytes,
                    row_data + run * bytes, length)) return 0;
            }
        }
        return 1;
    }
    pitch = mode->width >> group_shift;
    start = left >> group_shift;
    cells = ((left + width - 1) >> group_shift) - start + 1;
    for (plane = 0; plane < planes; plane++) {
        unsigned cell;
        if (planes == 4) {
            indexed_out(0x3C4, 2, 1u << plane);
            indexed_out(0x3CE, 4, plane);
        }
        /* Pozycje przed lewą krawędzią zawijają się poza szerokość obrazu. */
        x = (start << group_shift) - left;
        for (cell = 0; cell < cells; cell++) {
            unsigned p, mask = 0, value = 0;
            for (p = 0; p < group; p++, x++) {
                mask <<= pixel_bits;
                value <<= pixel_bits;
                if (x >= width || (valid && !valid[x])) continue;
                mask |= bits;
                value |= ((unsigned)pixels[x] >> plane) & bits;
            }
            row_mask[cell] = (Byte)mask;
            row_data[cell] = (Byte)value;
        }
        for (y = first; y < end; y++) {
            volatile Byte far *memory;
            if (mode->kind == HERCULES)
                memory = MK_FP(0xB000, (y & 3) * 0x2000u + (y >> 2) * pitch + start);
            else if (mode->kind == CGA)
                memory = MK_FP(0xB800, (y & 1) * 0x2000u + (y >> 1) * pitch + start);
            else memory = MK_FP(0xA000, y * pitch + start);

            if (!valid) _fmemcpy((void far *)memory, row_data, cells);
            else for (cell = 0; cell < cells; cell++) {
                Byte mask = row_mask[cell];
                if (mask == 255) memory[cell] = row_data[cell];
                else if (mask) memory[cell] = (Byte)((memory[cell] & ~mask) | row_data[cell]);
            }
        }
    }
    return 1;
}
