#include <conio.h>
#include <io.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <png.h>
#include "dos-video.h"

static struct {
    unsigned source_x[MAX_WIDTH];
    unsigned long pixels[MAX_WIDTH];
    Byte valid[MAX_WIDTH];
} far scanline;
static char png_message[100];
static Byte *row_buffer;

static void fit(const VideoMode *mode, unsigned source_width, unsigned source_height,
    unsigned *width, unsigned *height)
{
    unsigned long horizontal, vertical;
    /* Standardowe tryby PC zakladaja ekran 4:3, tryby VESA piksele kwadratowe. */
    if (strcmp(mode->adapter, "VESA") == 0) {
        horizontal = (unsigned long)source_width * mode->height;
        vertical = (unsigned long)source_height * mode->width;
    } else {
        horizontal = source_width * 3UL;
        vertical = source_height * 4UL;
    }
    *width = mode->width;
    *height = mode->height;
    if (horizontal > vertical)
        *height = (unsigned)(mode->height * vertical / horizontal);
    else
        *width = (unsigned)(mode->width * horizontal / vertical);
    if (!*width) *width = 1;
    if (!*height) *height = 1;
}

static int render(png_structp png, png_infop info, const VideoMode *mode)
{
    png_uint_32 source_width, source_height;
    int depth, color, pass, passes;
    unsigned width, height, left, top, x, y, row;

    png_set_user_limits(png, 8192, 8192);
    png_read_info(png, info);
    png_get_IHDR(png, info, &source_width, &source_height, &depth, &color, NULL, NULL, NULL);
    png_set_expand(png);
    if (depth == 16) png_set_strip_16(png);
    if (!(color & PNG_COLOR_MASK_COLOR)) png_set_gray_to_rgb(png);
    if (!(color & PNG_COLOR_MASK_ALPHA) && !png_get_valid(png, info, PNG_INFO_tRNS))
        png_set_filler(png, 255, PNG_FILLER_AFTER);
    passes = png_set_interlace_handling(png);
    png_read_update_info(png, info);
    row_buffer = png_malloc(png, png_get_rowbytes(png, info));

    if (!set_mode(mode)) return -1;
    fit(mode, (unsigned)source_width, (unsigned)source_height, &width, &height);
    left = (mode->width - width) / 2;
    top = (mode->height - height) / 2;
    for (x = 0; x < width; x++)
        scanline.source_x[x] = (unsigned)((2UL * x + 1) * source_width / (2 * width));

    for (pass = 0; pass < passes; pass++) {
        for (x = 0; x < width; x++)
            scanline.valid[x] = passes == 1 || PNG_COL_IN_INTERLACE_PASS(scanline.source_x[x], pass);
        y = 0;
        for (row = 0; row < source_height; row++) {
            unsigned first = y;
            png_read_row(png, row_buffer, NULL);
            while (y < height && (2UL * y + 1) * source_height / (2 * height) == row) y++;
            if (first == y || (passes > 1 && !PNG_ROW_IN_INTERLACE_PASS(row, pass))) continue;
            for (x = 0; x < width; x++)
                if (scanline.valid[x])
                    scanline.pixels[x] = pixel_color(mode, row_buffer + 4u * scanline.source_x[x]);
            if (!write_rows(mode, top + first, top + y, left, width, scanline.pixels,
                passes == 1 ? NULL : scanline.valid)) return -1;
        }
    }
    png_read_end(png, NULL);
    return 1;
}

static void png_failed(png_structp png, png_const_charp message)
{
    strncpy(png_message, message, sizeof png_message - 1);
    png_longjmp(png, 1);
}

static int show(const char *filename, const VideoMode *mode)
{
    FILE *file = fopen(filename, "rb");
    png_structp png;
    png_infop info;
    volatile int result = 0;
    strcpy(png_message, "Brak pamieci.");
    if (!file) {
        strcpy(png_message, "Nie mozna otworzyc pliku.");
        return 0;
    }
    png = png_create_read_struct(PNG_LIBPNG_VER_STRING, NULL, png_failed, NULL);
    info = png ? png_create_info_struct(png) : NULL;
    if (info && !setjmp(png_jmpbuf(png))) {
        png_init_io(png, file);
        result = render(png, info, mode);
    }
    if (row_buffer) png_free(png, row_buffer);
    row_buffer = NULL;
    png_destroy_read_struct(&png, &info, NULL);
    fclose(file);
    return result;
}

static void list_modes(unsigned count)
{
    unsigned i;
    for (i = 0; i < count; i++) {
        const VideoMode *mode = &modes[i];
        if (count > 20 && i != 0 && i % 20 == 0 && isatty(fileno(stdout))) {
            fputs("Enter - dalej, Esc - koniec\n", stdout);
            if (getch() == 27) break;
        }
        printf("%04X  %-8s %4u x %-4u  %2u bpp\n",
            mode->id, mode->adapter, mode->width, mode->height, mode->bits);
    }
}

int main(int argc, char **argv)
{
    unsigned count, active = 0, i;
    unsigned long best = 0;
    int step = 1, forced = 0;

    if (argc < 2 || argc > 3 || !stricmp(argv[1], "/?")) {
        puts("IMGVIEW plik.png [/M=tryb]  |  IMGVIEW /LIST");
        puts("Tryb szesnastkowy z /LIST. +/- lub PgUp/PgDn: zmiana, Esc: wyjscie.");
        return argc == 2 ? 0 : 2;
    }
    count = detect_modes();
    if (!count) {
        fputs("Brak obslugiwanego trybu graficznego.\n", stderr);
        return 1;
    }
    if (argc == 2 && !stricmp(argv[1], "/LIST")) {
        list_modes(count);
        return 0;
    }
    if (argc == 3) {
        char *end;
        unsigned long id;
        if (strnicmp(argv[2], "/M=", 3)) return 2;
        id = strtoul(argv[2] + 3, &end, 16);
        for (active = 0; active < count && modes[active].id != id; active++) { }
        if (end == argv[2] + 3 || *end || active == count) {
            fputs("Tryb niedostepny. Sprawdz IMGVIEW /LIST.\n", stderr);
            return 2;
        }
        forced = 1;
    } else {
        for (i = 0; i < count; i++) {
            unsigned bits = modes[i].bits > 24 ? 24 : modes[i].bits;
            unsigned long score = ((unsigned long)bits << 24) +
                (unsigned long)modes[i].width * modes[i].height;
            if (score > best) { best = score; active = i; }
        }
    }

    i = 0;
    for (;;) {
        int key, result = show(argv[1], &modes[active]);
        if (result == 0) {
            restore_mode();
            fprintf(stderr, "%s: %s\n", argv[1], png_message);
            return 1;
        }
        if (result < 0) {
            if (forced || ++i == count) break;
        } else {
            forced = 0;
            i = 0;
            do {
                key = getch();
                if (key == 0) key = 0x100 | getch();
            } while (key != 27 && key != '+' && key != '-' && key != 0x149 && key != 0x151);
            if (key == 27) {
                restore_mode();
                return 0;
            }
            step = key == '-' || key == 0x149 ? -1 : 1;
        }
        active = (active + count + step) % count;
    }
    restore_mode();
    fputs("Nie mozna ustawic trybu graficznego lub zapisac obrazu.\n", stderr);
    return 1;
}
