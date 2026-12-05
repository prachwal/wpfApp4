#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include <ctype.h>
#include <conio.h>
#include <dos.h>
#include "tui.h"
#include "setup.h"

#include <errno.h>
#include "mod.h"

static int valid(const player_config_t *c)
{
    return c->mode <= PLAYER_MODE_SB &&
        c->opl_port >= 0x200 && c->opl_port <= 0x3F8 &&
        c->sb_base >= 0x200 && c->sb_base <= 0x3F0 &&
        c->sb_irq >= 2 && c->sb_irq <= 15 &&
        (c->sb_dma == 0 || c->sb_dma == 1 || c->sb_dma == 3);
}

void setup_defaults(player_config_t *c)
{
    const char *s = getenv("ADLIB");
    char *end;
    unsigned long value;
    c->mode = PLAYER_MODE_AUTO;
    c->opl_port = 0x388; c->sb_base = 0x220; c->sb_irq = 7; c->sb_dma = 1;
    if (s) {
        value = strtoul(s, &end, 16);
        if (end != s && value >= 0x200 && value <= 0x3F8) c->opl_port = (unsigned)value;
    }
    s = getenv("BLASTER");
    while (s && *s) {
        int field = toupper((unsigned char)*s++);
        if (field != 'A' && field != 'I' && field != 'D') continue;
        value = strtoul(s, &end, field == 'A' ? 16 : 10);
        if (end == s) continue;
        s = end;
        if (field == 'A' && value >= 0x200 && value <= 0x3F0) c->sb_base = (unsigned)value;
        if (field == 'I' && value >= 2 && value <= 15) c->sb_irq = (unsigned)value;
        if (field == 'D' && (value == 0 || value == 1 || value == 3)) c->sb_dma = (unsigned)value;
    }
}

static void sibling_path(char *target, const char *path, const char *ext)
{
    strcpy(target, path);
    strcpy(target + strlen(target) - 3, ext);
}

int setup_load(const char *path, player_config_t *c)
{
    player_config_t draft;
    unsigned values[5];
    const char *keys[] = { "mode", "opl_port", "sb_base", "sb_irq", "sb_dma" };
    char line[40];
    unsigned seen = 0;
    int complete;
    char *read;
    FILE *f = fopen(path, "rt");
    if (!f && errno == ENOENT) {
        char backup[128];
        sibling_path(backup, path, "BAK");
        f = fopen(backup, "rt");
    }
    if (!f) return 0;
    while ((read = fgets(line, sizeof(line), f)) != NULL) {
        char *value = strchr(line, '='), *end;
        unsigned i;
        int base;
        unsigned long number;
        if (!value || !strchr(value, '\n')) break;
        *value++ = 0;
        for (i = 0; i < 5 && stricmp(line, keys[i]); i++) { }
        if (i == 5 || (seen & (1u << i))) break;
        base = i == 1 || i == 2 ? 16 : 10;
        if (!(base == 16 ? isxdigit((unsigned char)*value) : isdigit((unsigned char)*value))) break;
        number = strtoul(value, &end, base);
        if (number > 0xFFFFUL || strcmp(end, "\n")) break;
        values[i] = (unsigned)number;
        seen |= 1u << i;
    }
    complete = !read && feof(f) && !ferror(f);
    fclose(f);
    if (!complete || seen != 31) return 0;
    draft.mode = values[0]; draft.opl_port = values[1]; draft.sb_base = values[2];
    draft.sb_irq = values[3]; draft.sb_dma = values[4];
    if (!valid(&draft)) return 0;
    *c = draft;
    return 1;
}

static int setup_save(const char *path, const player_config_t *c)
{
    FILE *f;
    char temp[128], backup[128];
    int written, had_config;
    sibling_path(temp, path, "TMP");
    sibling_path(backup, path, "BAK");
    f = fopen(temp, "wt");
    if (!f) return 0;
    written = fprintf(f, "mode=%u\nopl_port=%X\nsb_base=%X\nsb_irq=%u\nsb_dma=%u\n",
        c->mode, c->opl_port, c->sb_base, c->sb_irq, c->sb_dma);
    if (fclose(f) || written < 0) { remove(temp); return 0; }
    had_config = rename(path, backup) == 0;
    if ((!had_config && errno != ENOENT) || rename(temp, path)) {
        if (had_config) rename(backup, path);
        remove(temp);
        return 0;
    }
    remove(backup);
    return 1;
}

static void opl_probe_write(unsigned port, unsigned char reg, unsigned char val)
{
    int i;
    outp(port, reg);
    for (i = 0; i < 6; i++) inp(port);
    outp(port + 1, val);
    for (i = 0; i < 35; i++) inp(port);
}

int setup_detect_opl(unsigned port)
{
    unsigned char before, after;
    int i;
    opl_probe_write(port, 4, 0x60);
    opl_probe_write(port, 4, 0x80);
    before = inp(port) & 0xE0;
    opl_probe_write(port, 2, 0xFF);
    opl_probe_write(port, 4, 0x21);
    for (i = 2000; i; i--) inp(port);
    after = inp(port) & 0xE0;
    opl_probe_write(port, 4, 0x60);
    opl_probe_write(port, 4, 0x80);
    return before == 0 && after == 0xC0;
}

static void draw_setup(const player_config_t *c, int field, const char *status)
{
    const char *m = c->mode == PLAYER_MODE_AUTO ? "AUTO" : c->mode == PLAYER_MODE_ADLIB ? "ADLIB / OPL2" : "SOUND BLASTER PCM";
    tui_frame("PLAYER - SETUP", status, "Gora/Dol Pole|</> Zmien|F2 Detekcja|Enter Zastosuj|F10 Zapisz|Esc Anuluj");
    tui_panel(8, 3, 64, 17, "Konfiguracja urzadzen");
    tui_text(12, 5, "Tryb odtwarzania:", field == 0 ? TUI_OK : TUI_LABEL); tui_text(34, 5, m, field == 0 ? TUI_OK : TUI_TEXT);
    tui_text(12, 8, "Port OPL2 (hex):", field == 1 ? TUI_OK : TUI_LABEL); tui_hex(34, 8, c->opl_port, 3, field == 1 ? TUI_OK : TUI_TEXT);
    tui_text(12, 10, "SB base (hex):", field == 2 ? TUI_OK : TUI_LABEL); tui_hex(34, 10, c->sb_base, 3, field == 2 ? TUI_OK : TUI_TEXT);
    tui_text(12, 12, "SB IRQ:", field == 3 ? TUI_OK : TUI_LABEL); tui_num(34, 12, c->sb_irq, 2, field == 3 ? TUI_OK : TUI_TEXT);
    tui_text(12, 14, "SB DMA:", field == 4 ? TUI_OK : TUI_LABEL); tui_num(34, 14, c->sb_dma, 1, field == 4 ? TUI_OK : TUI_TEXT);
    tui_text(12, 17, "Detekcja SB nie ustawia IRQ/DMA.", TUI_DIM); tui_text(12, 18, "AUTO: FM na OPL2, MOD na SB PCM.", TUI_DIM);
    tui_textn(12, 16, status, 50, TUI_WARN);
    tui_flush();
}

static void detect(player_config_t *c, char *status)
{
    static const unsigned sb_ports[] = { 0x220, 0x240, 0x260, 0x280 };
    unsigned i;
    int sb = mod_probe(c->sb_base), opl = setup_detect_opl(c->opl_port);
    if (!sb) {
        for (i = 0; i < sizeof(sb_ports) / sizeof(sb_ports[0]); i++) {
            if (sb_ports[i] == c->sb_base || !mod_probe(sb_ports[i])) continue;
            c->sb_base = sb_ports[i];
            sb = 1;
            break;
        }
    }
    if (!opl && c->opl_port != 0x388 && setup_detect_opl(0x388)) {
        c->opl_port = 0x388;
        opl = 1;
    }
    sprintf(status, "OPL: %s  SB: %s", opl ? "ZNALEZIONY" : "BRAK", sb ? "ZNALEZIONY" : "BRAK");
}

static unsigned step(unsigned value, unsigned min, unsigned max, unsigned increment, int forward)
{
    if (forward) return value <= max - increment ? value + increment : min;
    return value >= min + increment ? value - increment : max;
}

int setup_run(player_config_t *cfg, const char *path)
{
    player_config_t draft = *cfg;
    unsigned field = 0;
    char status[48] = "Wybierz pole";
    for (;;) {
        unsigned key;
        int forward;
        draw_setup(&draft, field, status);
        do { key = tui_getkey(); } while (!key);
        if (key == TUI_KEY_ESC) return 0;
        if (key == TUI_KEY_UP || key == TUI_KEY_DOWN) {
            field = step(field, 0, 4, 1, key == TUI_KEY_DOWN);
        } else if (key == TUI_KEY_F2) {
            detect(&draft, status);
        } else if (key == TUI_KEY_F10 || TUI_ASCII(key) == 13) {
            if (key == TUI_KEY_F10 && (!*path || !setup_save(path, &draft))) {
                strcpy(status, "Blad zapisu PLAYER.CFG");
                continue;
            }
            *cfg = draft;
            return 1;
        } else if (key == TUI_KEY_LEFT || key == TUI_KEY_RIGHT) {
            forward = key == TUI_KEY_RIGHT;
            status[0] = 0;
            switch (field) {
            case 0: draft.mode = step(draft.mode, 0, 2, 1, forward); break;
            case 1: draft.opl_port = step(draft.opl_port, 0x200, 0x3F8, 8, forward); break;
            case 2: draft.sb_base = step(draft.sb_base, 0x200, 0x3F0, 16, forward); break;
            case 3: draft.sb_irq = step(draft.sb_irq, 2, 15, 1, forward); break;
            case 4:
                draft.sb_dma = (forward ? draft.sb_dma == 3 : draft.sb_dma == 1) ? 0 :
                    (forward ? draft.sb_dma == 0 : draft.sb_dma == 3) ? 1 : 3;
                break;
            }
        }
    }
}
