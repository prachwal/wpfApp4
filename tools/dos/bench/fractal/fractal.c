#include "tui.h"
#include "fractal.h"

#define SOFTWARE 0
#define X87 1
#define TIMER_HZ 1000

static const char *const names[FRACTAL_COUNT] = { "Mandelbrot", "Julia", "Burning Ship" };
static unsigned char pixels[FRACTAL_WIDTH * FRACTAL_HEIGHT];
static unsigned long elapsed[FRACTAL_COUNT][2];
static unsigned char measured[FRACTAL_COUNT][2];
static fractal_t kind;
static int engine, have_x87, have_preview;

static unsigned bios_equipment(void);
#pragma aux bios_equipment = "int 11h" value [ax] modify [ax];

static void draw_result(int row, int method)
{
    if (method == X87 && !have_x87) tui_text(64, row, "Niedostepny", TUI_WARN);
    else if (!measured[kind][method]) tui_text(64, row, "-", TUI_DIM);
    else if (!elapsed[kind][method]) tui_text(64, row, "< 1 ms", TUI_OK);
    else {
        tui_numsp(64, row, elapsed[kind][method], 9, TUI_OK);
        tui_text(74, row, "ms", TUI_LABEL);
    }
}

static void draw(const char *status)
{
    static const unsigned char shades[] = { ' ', '.', ':', 0xB0, 0xB1, 0xB2, 0xDB };
    static const unsigned char colors[] = { TUI_TEXT, 0x19, 0x1B, 0x1A, 0x1E, 0x1C, TUI_TEXT };
    int x, y;

    tui_frame("FRACTAL - benchmark", status,
        "Gora/Dol Fraktal|</> Silnik|Enter Pomiar|F2 Porownaj|Esc Wyjscie");
    tui_panel(1, 1, 60, 23, names[kind]);
    tui_panel(62, 1, 17, 23, "Pomiar");
    tui_text(64, 3, "Silnik", TUI_LABEL);
    tui_text(64, 4, engine == X87 ? "x87" : "Programowy", TUI_SEL);
    tui_text(64, 6, have_x87 ? "x87 wykryty" : "Brak x87", have_x87 ? TUI_OK : TUI_WARN);
    tui_text(64, 8, "58 x 19 pol", TUI_TEXT);
    tui_text(64, 9, "32 iter./pole", TUI_TEXT);
    tui_text(64, 12, "Programowy", TUI_LABEL);
    draw_result(13, SOFTWARE);
    tui_text(64, 16, "x87", TUI_LABEL);
    draw_result(17, X87);

    if (have_preview) {
        for (y = 0; y < FRACTAL_HEIGHT; y++) {
            for (x = 0; x < FRACTAL_WIDTH; x++) {
                unsigned iterations = pixels[y * FRACTAL_WIDTH + x];
                unsigned shade = iterations == FRACTAL_ITERATIONS ? 6 : (iterations < 12 ? iterations / 2 : 5);
                tui_put(2 + x, 3 + y, shades[shade], colors[shade]);
            }
        }
    } else tui_text(3, 3, "Enter uruchamia pomiar i wyswietla fraktal.", TUI_LABEL);
    tui_flush();
}

static void measure(int method)
{
    unsigned long start;
    tui_status(method == X87 ? "Pomiar x87..." : "Pomiar programowy...");
    tui_flush_rows(0, 1);
    start = tui_ticks_now();
    if (method == X87) render_x87(kind, pixels);
    else render_soft(kind, pixels);
    elapsed[kind][method] = tui_ticks_now() - start;
    measured[kind][method] = 1;
    have_preview = 1;
}

int main(void)
{
    have_x87 = (bios_equipment() & 2) != 0;
    tui_init();
    tui_timer_start(TIMER_HZ);
    draw(0);

    for (;;) {
        unsigned key = tui_getkey();
        if (key == TUI_KEY_ESC) break;
        if (key == TUI_KEY_UP || key == TUI_KEY_DOWN) {
            kind = (kind + (key == TUI_KEY_DOWN ? 1 : FRACTAL_COUNT - 1)) % FRACTAL_COUNT;
            have_preview = 0;
            draw(0);
        } else if (key == TUI_KEY_LEFT || key == TUI_KEY_RIGHT) {
            engine = key == TUI_KEY_RIGHT && have_x87 ? X87 : SOFTWARE;
            draw(key == TUI_KEY_RIGHT && !have_x87 ? "Brak koprocesora" : 0);
        } else if (TUI_ASCII(key) == 13 || key == TUI_KEY_F2) {
            if (key == TUI_KEY_F2) {
                measure(SOFTWARE);
                if (have_x87) measure(X87);
            } else measure(engine);
            draw("Gotowe");
        }
    }

    tui_done();
    return 0;
}
