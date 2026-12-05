/* PLAYER.EXE - odtwarzacz muzyki AdLib (OPL2) na bibliotece TUI (tools/tui): pliki IMF (typ 0 i 1) i WLF.
 * Wyglad i zegar z tui.c / tuitimer.c, lista plikow z tuifiles.c. Tu zostaje tylko logika OPL2 i odtwarzanie.
 * Sterowanie: Gora/Dol wybor pliku, Enter odtwarzaj (na katalogu: wejdz; [..] i Backspace: katalog wyzej), Spacja pauza,
 * F5/F1 glosniej/ciszej,
 * +/- tempo, R przelaczanie 280/560/700 Hz, Esc wyjscie.
 * Wywolanie: PLAYER [plik.imf]  (z argumentem od razu gra). Muzyka gra z tui_tick_hook (tempo utworu, ISR zostaje krotki).
 * Kompilator: Open Watcom 2 (wcl, 8086, model small); budowanie: bash tools/adlibplayer/build.sh (WSL). */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <fcntl.h>
#include <conio.h>   /* inp/outp */
#include <dos.h>
#include <i86.h>
#include <malloc.h>
#include "tui.h"
#include "tuifiles.h"
#include "trk.h"
#include "mod.h"      /* silnik MOD (tools/modplayer/modplay.c), Sound Blaster */
#include "setup.h"

static unsigned opl_port;
static player_config_t config;
static char config_path[128];
#define OPL_ADDR opl_port
#define OPL_DATA (opl_port + 1)
#define MAX_SIZE 60000UL
#define MASKS "*.IMF;*.WLF;*.RAW;*.RAD;*.RAS;*.AMD;*.MOD"
#define TRK_RATE 280   /* zegar dla trackerow RAD/AMD: tik utworu liczony akumulatorem z trk_hz100 */
#define M_IMF 0
#define M_RAW 3
#define M_RAD 4
#define M_AMD 5
#define FOOTER "Enter Graj|Spc Pauza|Gora/Dol|BS Wyzej|+/- Hz|R|F10 Setup|Esc Wyjscie"

/* ---- stan odtwarzania (ruszany z przerwania) ---- */
static unsigned char far *tune;      /* zawartosc pliku */
static unsigned tune_len, tune_start, tune_end;
static volatile unsigned pos;        /* bajt biezacego zdarzenia */
static volatile unsigned delay_left;
static volatile unsigned long ticks; /* tiki od startu utworu */
static volatile unsigned char playing, paused;
static volatile unsigned char level[9];   /* 0..15: wskaznik kanalu (key-on = 15, potem opada) */
static volatile unsigned char keyon[9];
static unsigned char opl_regs[256];
static unsigned volume = 15;            /* 0..15; 15 = poziom zapisany w utworze */
static const unsigned char mod_offsets[9] = { 0, 1, 2, 8, 9, 10, 16, 17, 18 };
static const unsigned char car_offsets[9] = { 3, 4, 5, 11, 12, 13, 19, 20, 21 };
static unsigned decay_div = 12, decay_cnt;
static unsigned long total_ticks;
static unsigned rate = 560;
static volatile unsigned char playmode;   /* M_IMF / M_RAW / M_RAD / M_AMD */
static volatile unsigned pending_rate;    /* zmiana tempa zgloszona z przerwania (RAW), wykonywana w petli glownej */
static unsigned long trk_acc;

static void opl_write(unsigned char reg, unsigned char val)
{
    int i;
    outp(OPL_ADDR, reg);
    for (i = 0; i < 4; i++) inp(OPL_ADDR);
    outp(OPL_DATA, val);
    for (i = 0; i < 24; i++) inp(OPL_ADDR);
}

static unsigned char opl_level(unsigned char reg, unsigned char val)
{
    unsigned i;
    if (volume == 15 || reg < 0x40 || reg > 0x55) return val;
    if (volume == 0) return (unsigned char)(val | 0x3F);
    for (i = 0; i < 9; i++) if (reg == 0x40 + car_offsets[i]
        || (reg == 0x40 + mod_offsets[i] &&
            ((opl_regs[0xC0 + i] & 1) || (i >= 7 && (opl_regs[0xBD] & 0x20))))) {
        unsigned level = (val & 0x3F) + (15 - volume) * 2;
        if (level > 63) level = 63;
        return (unsigned char)((val & 0xC0) | level);
    }
    return val;
}

static void opl_update_modulator(unsigned channel)
{
    unsigned char reg = (unsigned char)(0x40 + mod_offsets[channel]);
    opl_write(reg, opl_level(reg, opl_regs[reg]));
}

void opl(unsigned char reg, unsigned char val)
{
    unsigned char changed = opl_regs[reg] ^ val;
    if (reg >= 0xB0 && reg <= 0xB8) { keyon[reg - 0xB0] = (val & 0x20) != 0; if (val & 0x20) level[reg - 0xB0] = 15; }
    opl_regs[reg] = val;
    if (volume == 0) {
        if (reg >= 0xB0 && reg <= 0xB8) val &= ~0x20;
        if (reg == 0xBD) val &= 0xE0;
        if (reg >= 0x80 && reg <= 0x95) val |= 0x0F;
    }
    opl_write(reg, opl_level(reg, val));
    if (volume != 15) {
        if (reg >= 0xC0 && reg <= 0xC8 && (changed & 1)) opl_update_modulator(reg - 0xC0);
        if (reg == 0xBD && (changed & 0x20)) {
            opl_update_modulator(7);
            opl_update_modulator(8);
        }
    }
}

static void opl_apply_volume(int silent)
{
    unsigned i;
    for (i = 0; i < 9; i++) {
        unsigned char reg = (unsigned char)(0x40 + car_offsets[i]);
        unsigned char val = opl_regs[reg];
        opl_write(reg, silent ? (unsigned char)((val & 0xC0) | 0x3F) : opl_level(reg, val));
        reg = (unsigned char)(0x40 + mod_offsets[i]);
        val = opl_regs[reg];
        opl_write(reg, silent ? (unsigned char)((val & 0xC0) | 0x3F) : opl_level(reg, val));
    }
}

static void opl_mute(void)
{
    unsigned i;
    for (i = 0; i < 9; i++) {
        unsigned char mod = (unsigned char)(0x80 + mod_offsets[i]);
        unsigned char car = (unsigned char)(0x80 + car_offsets[i]);
        opl_write(mod, (unsigned char)(opl_regs[mod] | 0x0F));
        opl_write(car, (unsigned char)(opl_regs[car] | 0x0F));
    }
    opl_write(0xBD, (unsigned char)(opl_regs[0xBD] & 0xE0));
    for (i = 0; i < 9; i++) opl_write((unsigned char)(0xB0 + i), (unsigned char)(opl_regs[0xB0 + i] & ~0x20));
    opl_apply_volume(1);
}

static void opl_unmute(void)
{
    unsigned i;
    opl_apply_volume(0);
    for (i = 0; i < 9; i++) {
        unsigned char mod = (unsigned char)(0x80 + mod_offsets[i]);
        unsigned char car = (unsigned char)(0x80 + car_offsets[i]);
        opl_write(mod, opl_regs[mod]);
        opl_write(car, opl_regs[car]);
    }
    for (i = 0; i < 9; i++) if (opl_regs[0xB0 + i] & 0x20) opl_write((unsigned char)(0xB0 + i), opl_regs[0xB0 + i]);
    opl_write(0xBD, opl_regs[0xBD]);
}

static void set_paused(int value)
{
    if (value && !paused) {
        paused = 1;
        if (volume) opl_mute();
    } else if (!value && paused) {
        if (volume) opl_unmute();
        paused = 0;
    }
}

static void change_volume(int louder)
{
    unsigned char was_paused = paused;
    unsigned old_volume = volume;
    if (louder ? volume == 15 : volume == 0) return;
    paused = 1;                         /* nie pozwol przerwaniu zmieniac tych samych rejestrow OPL */
    volume = louder ? volume + 1 : volume - 1;
    if (playing && !was_paused) {
        if (!volume) opl_mute();
        else if (!old_volume) opl_unmute();
        else opl_apply_volume(0);
    }
    paused = was_paused;
}

static void opl_reset(void)
{
    int i;
    for (i = 0x01; i <= 0xF5; i++) opl((unsigned char)i, 0);
    opl(0x01, 0x20);
    for (i = 0; i < 9; i++) { level[i] = 0; keyon[i] = 0; }
}

/* Wolane z przerwania zegara TUI co tik (rate Hz): zapisy do OPL2 i liczniki, bez DOS-a i ekranu. */
static void hook(void)
{
    if (playing && !paused) {
        ticks++;
        if (playmode >= M_RAD) {
            trk_acc += trk_hz100;
            while (trk_acc >= (unsigned long)rate * 100UL) { trk_acc -= (unsigned long)rate * 100UL; trk_tick(); }
        } else if (delay_left) delay_left--;
        if (playmode == M_RAW) {
            while (!delay_left) {
                unsigned char par, cmd;
                if (pos + 2 > tune_end) { pos = tune_start; ticks = 0; delay_left = 1; break; }   /* petla */
                par = tune[pos]; cmd = tune[pos + 1]; pos += 2;
                if (cmd == 0) delay_left = par ? par : 1;
                else if (cmd == 2) {
                    if (!par && pos + 2 <= tune_end) {      /* nowy zegar: 1 193 180 / clock tikow na sekunde */
                        unsigned clock = tune[pos] | ((unsigned)tune[pos + 1] << 8);
                        pos += 2;
                        pending_rate = (unsigned)(1193180UL / (clock ? clock : 0xFFFFu));
                    }                                        /* par != 0: wybor ukladu (OPL3) - pomijany */
                }
                else if (cmd == 0xFF) { if (par == 0xFF) { pos = tune_start; ticks = 0; delay_left = 1; } }
                else opl(cmd, par);
            }
        } else if (playmode == M_IMF) {
            while (!delay_left) {
                unsigned char reg, val;
                if (pos + 4 > tune_end) { pos = tune_start; ticks = 0; delay_left = 1; break; } /* petla */
                reg = tune[pos]; val = tune[pos + 1];
                delay_left = *(unsigned far *)(tune + pos + 2);
                pos += 4;
                opl(reg, val);
            }
        }
    }
    /* Opadanie slupkow liczone z tempa zegara, a nie z tikow BIOS (18,2 Hz): ~45 krokow na sekunde. */
    if (++decay_cnt >= decay_div) {
        int k;
        decay_cnt = 0;
        for (k = 0; k < 9; k++) if (level[k]) {
            if (!keyon[k]) level[k] = level[k] > 2 ? level[k] - 2 : 0;   /* zwolniony klawisz: szybki zanik */
            else if (level[k] > 6) level[k]--;                            /* trzymana nuta: opada do poziomu podtrzymania */
        }
    }
}

static void set_rate(unsigned hz)
{
    if (hz < 100) hz = 100;
    if (hz > 1400) hz = 1400;
    rate = hz;
    decay_div = hz / 45; if (decay_div < 1) decay_div = 1;
    tui_timer_set(hz);
}

/* ---- pliki i lista ---- */
tuifb_t fb;                     /* lista plikow wspolna z widokiem MOD (mod.h) */
tui_list_t list;
int cur = -1;                   /* indeks grajacego pliku w biezacym katalogu (-1: gra plik z innego) */
static int view_mod;            /* 1: aktywny widok MOD (Sound Blaster), 0: widok AdLib (OPL2) */
static char playing_name[14] = "";
static char msg[40] = "";      /* blad do pokazania w panelu Odtwarzanie */
static char labelbuf[16];

static const char *item_text(int i) { return tuifb_label(&fb, i, labelbuf); }

/* Wejscie do katalogu z pozycji listy (".." wychodzi wyzej); zaznacza katalog, z ktorego wyszlismy. */
static void enter_dir(int n)
{
    int s = tuifb_enter(&fb, n, MASKS);
    if (s < 0) { strcpy(msg, fb.status); return; }
    msg[0] = 0;
    cur = -1;
    list.count = fb.count;
    list.sel = s;
    list.top = 0;
}

static int has_ext(const char *name, const char *ext)
{
    size_t l = strlen(name);
    return l > 4 && !stricmp(name + l - 4, ext);
}

static int load(int n)
{
    int handle;
    unsigned got = 0;
    unsigned w;
    playing = 0;
    opl_reset();
    if (_dos_open(fb.name[n], O_RDONLY, &handle)) { strcpy(msg, "Blad otwarcia pliku"); return 0; }
    if (_dos_read(handle, tune, (unsigned)MAX_SIZE, &got)) got = 0;
    _dos_close(handle);
    if (got < 8) { strcpy(msg, "Plik za krotki"); return 0; }
    tune_len = got;
    total_ticks = 0;
    if (has_ext(fb.name[n], ".RAD") || has_ext(fb.name[n], ".RAS")) {   /* RAS = RAD v1.0 z opisem probek PCM (graja sama warstwa FM) */ playmode = M_RAD; return trk_load_rad(tune, got, msg); }
    if (has_ext(fb.name[n], ".AMD")) { playmode = M_AMD; return trk_load_amd(tune, got, msg); }
    if (has_ext(fb.name[n], ".RAW")) {
        unsigned p = 10, clock;
        if (got < 12 || _fmemcmp(tune, "RAWADATA", 8)) { strcpy(msg, "To nie jest plik RAW"); return 0; }
        playmode = M_RAW;
        clock = tune[8] | ((unsigned)tune[9] << 8);
        pending_rate = (unsigned)(1193180UL / (clock ? clock : 0xFFFFu));
        tune_start = 10; tune_end = got & ~1u;
        for (; p + 2 <= tune_end; p += 2) {
            if (tune[p + 1] == 0) total_ticks += tune[p] ? tune[p] : 1;
            else if (tune[p + 1] == 2 && tune[p] == 0) p += 2;
            else if (tune[p + 1] == 0xFF && tune[p] == 0xFF) break;
        }
        return 1;
    }
    playmode = M_IMF;
    w = *(unsigned far *)tune;
    if (w == 0) { tune_start = 0; tune_end = tune_len & ~3u; }                         /* typ 0 */
    else { tune_end = (w < tune_len - 2) ? 2 + w : tune_len; tune_start = 2; tune_end = tune_start + ((tune_end - tune_start) & ~3u); } /* typ 1 */
    {
        unsigned p;
        total_ticks = 0;
        for (p = tune_start; p + 4 <= tune_end; p += 4) total_ticks += *(unsigned far *)(tune + p + 2);
    }
    return 1;
}

static void start(int n)
{
    size_t len;
    if (has_ext(fb.name[n], ".MOD")) {
        char m[64];
        int was_mod = view_mod;
        if (config.mode == PLAYER_MODE_ADLIB) { strcpy(msg, "Tryb ADLIB nie odtwarza MOD"); return; }
        if (playing) { playing = 0; opl_reset(); }  /* MOD liczy tempo z DMA */
        if (!was_mod) tui_timer_stop();
        if (mod_start(n, m)) { view_mod = 1; msg[0] = 0; return; }
        if (was_mod) { cur = -1; playing_name[0] = 0; mod_redraw(); return; }
        mod_stop();
        tui_timer_start(rate);
        view_mod = 0;
        strncpy(msg, m, sizeof(msg) - 1);
        msg[sizeof(msg) - 1] = 0;
        return;
    }
    if (config.mode == PLAYER_MODE_SB) {
        strcpy(msg, "Tryb SB odtwarza tylko MOD");
        if (view_mod) mod_message(msg);
        return;
    }
    if (view_mod) { mod_stop(); view_mod = 0; tui_timer_start(rate); }
    playing = 0;
    if (!setup_detect_opl(opl_port)) {
        cur = -1; playing_name[0] = 0;
        strcpy(msg, "Brak OPL2 na wybranym porcie (F10)");
        return;
    }
    if (!load(n)) return;
    msg[0] = 0;
    cur = n;
    strcpy(playing_name, fb.name[n]);
    len = strlen(fb.name[n]);
    if (playmode >= M_RAD) set_rate(TRK_RATE);
    else if (playmode == M_RAW) set_rate(pending_rate);
    else if (len > 4 && !stricmp(fb.name[n] + len - 4, ".WLF")) set_rate(700);
    else if (rate == 700 || rate == TRK_RATE) set_rate(560);
    pending_rate = 0;
    trk_acc = 0;
    _disable(); pos = tune_start; delay_left = 0; ticks = 0; paused = 0; playing = 1; _enable();
}

/* Zmienna czesc ekranu, co klatke: zegar, pasek postepu i slupki kanalow. Pisze tylko do bufora TUI. */
static void dynamic(void)
{
    int i;
    unsigned long done, total = total_ticks;
    _disable(); done = ticks; _enable();
    tui_time(43, 6, done / rate, TUI_TEXT);
    if (total) { tui_time(50, 6, total / rate, TUI_TEXT); tui_gauge(34, 8, 43, done, total); }
    else tui_text(50, 6, "--:--", TUI_TEXT);   /* trackery: brak z gory znanej dlugosci */
    for (i = 0; i < 9; i++) tui_vbar(35 + i * 4, 15, 5, level[i], 15);
}

static void draw_controls(void)
{
    char st[24];
    const char *state = !playing ? "zatrzymany" : paused ? "pauza" : "gra";
    tui_fill(43, 4, 10, 1, ' ', TUI_TEXT);
    tui_text(43, 4, state, TUI_TEXT);
    tui_numsp(43, 5, rate, 4, TUI_TEXT);
    tui_numsp(46, 20, volume, 2, TUI_TEXT);
    sprintf(st, "%s %u Hz", state, rate);
    tui_status(st);
}

static void flush_controls(void)
{
    draw_controls();
    tui_flush_rows(0, 1);
    tui_flush_rows(4, 6);
    tui_flush_rows(20, 21);
}

/* Pelny ekran po starcie i po zmianie pliku lub katalogu. */
static void draw(void)
{
    int i;
    const char *c = fb.cwd;
    list.x = 2; list.y = 3; list.w = 28; list.h = 19;
    tui_frame("PLAYER - AdLib OPL2", "zatrzymany", FOOTER);
    tui_panel(1, 1, 30, 23, "Pliki");
    tui_panel(32, 1, 47, 23, "Odtwarzanie");
    tui_panel(33, 19, 45, 4, "Opcje dzwieku");
    if (strlen(c) > 27) c += strlen(c) - 27;
    tui_text(3, 2, c, TUI_LABEL);
    list.mark = cur;
    tui_list_draw(&list);
    if (fb.count == 0) tui_text(3, 3, "Brak plikow muzycznych", TUI_LABEL);
    tui_label(34, 3, "Plik:", playing_name[0] ? playing_name : "-");
    tui_label(34, 4, "Stan:", "");
    tui_label(34, 5, "Tempo:", "");
    tui_text(48, 5, "Hz", TUI_TEXT);
    tui_label(34, 6, "Czas:", "");
    tui_text(48, 6, "/", TUI_TEXT);
    tui_text(34, 10, "Kanaly FM:", TUI_LABEL);
    for (i = 0; i < 9; i++) tui_put(35 + i * 4, 16, (unsigned char)('1' + i), TUI_LABEL);
    tui_text(35, 20, "GLOSNOSC:", TUI_LABEL);
    tui_text(49, 20, "/15", TUI_TEXT);
    tui_text(35, 21, "F5 GLOSNIEJ", TUI_OK);
    tui_text(51, 21, "F1 CISZEJ", TUI_WARN);
    tui_textn(34, 18, msg, 42, TUI_WARN);
    draw_controls();
    dynamic();
    tui_flush();
}

static void setup_path(const char *argv0)
{
    char exe[sizeof(config_path)], *name;
    if (!_fullpath(exe, argv0 && *argv0 ? argv0 : "PLAYER.EXE", sizeof(exe))) return;
    name = strrchr(exe, '\\');
    if (!name || (size_t)(name - exe) + sizeof("PLAYER.CFG") >= sizeof(exe)) return;
    strcpy(name + 1, "PLAYER.CFG");
    strcpy(config_path, exe);
}

static void open_setup(void)
{
    if (view_mod) mod_stop();
    if (playing) { playing = 0; opl_reset(); }
    tui_timer_stop();
    view_mod = 0; cur = -1; playing_name[0] = 0; msg[0] = 0; pending_rate = 0;
    if (setup_run(&config, config_path)) {
        opl_port = config.opl_port;
        mod_configure(config.sb_base, config.sb_irq, config.sb_dma);
    }
    tui_timer_start(rate);
    draw();
}

int main(int argc, char **argv)
{
    int idx = 0;
    setup_path(argc > 0 ? argv[0] : "");
    setup_defaults(&config);
    if (config_path[0]) setup_load(config_path, &config);
    opl_port = config.opl_port;
    mod_configure(config.sb_base, config.sb_irq, config.sb_dma);
    tune = (unsigned char far *)_fmalloc(MAX_SIZE);
    if (!tune) { puts("Brak pamieci"); return 1; }
    if (argc > 1) idx = tuifb_open_arg(&fb, argv[1], MASKS);   /* sciezka: przechodzi do katalogu, zaznacza plik */
    else tuifb_scan(&fb, MASKS);
    tui_init();
    list.x = 2; list.y = 3; list.w = 28; list.h = 19; list.count = fb.count; list.sel = idx; list.top = 0; list.mark = -1; list.item = item_text;
    tui_tick_hook = hook;
    tui_fps = 15;
    tui_timer_start(rate);
    if (argc > 1 && fb.count && fb.kind[idx] == TUIFB_FILE) start(idx);
    if (!view_mod) draw();
    for (;;) {
        unsigned key = tui_getkey();
        if (view_mod) {
            if (!key) mod_frame();
        } else {
            if (pending_rate) { unsigned r = pending_rate; pending_rate = 0; set_rate(r); flush_controls(); }
            if (!key && tui_frame_due) {
                tui_frame_due = 0;
                if (playing) { dynamic(); tui_flush_rows(6, 16); }
            }
        }
        if (!key) continue;
        if (TUI_ASCII(key) == 27) break;
        else if (key == TUI_KEY_F10) { open_setup(); continue; }
        else if (view_mod && mod_in_samples()) { mod_key(key); mod_frame(); continue; }
        else if (TUI_ASCII(key) == 13) {
            if (fb.count) {
                if (fb.kind[list.sel] == TUIFB_FILE) { start(list.sel); if (!view_mod) draw(); }
                else { enter_dir(list.sel); if (view_mod) mod_redraw(); else draw(); }
            }
            continue;
        }
        else if (TUI_ASCII(key) == 8) {
            if (fb.count && fb.kind[0] == TUIFB_UP) {
                enter_dir(0);
                if (view_mod) mod_redraw(); else draw();
            }
            if (view_mod) mod_frame();
            continue;
        }
        else if (view_mod) { mod_key(key); mod_frame(); continue; }
        else if (TUI_ASCII(key) == ' ') { if (playing) set_paused(!paused); }
        else if (key == TUI_KEY_F5) change_volume(1);
        else if (key == TUI_KEY_F1) change_volume(0);
        else if (playmode >= M_RAD && (TUI_ASCII(key) == '+' || TUI_ASCII(key) == '=' || TUI_ASCII(key) == '-' || TUI_ASCII(key) == 'r' || TUI_ASCII(key) == 'R')) continue;   /* tracker: tempo z utworu */
        else if (TUI_ASCII(key) == '+' || TUI_ASCII(key) == '=') set_rate(rate + 10);
        else if (TUI_ASCII(key) == '-') set_rate(rate - 10);
        else if (TUI_ASCII(key) == 'r' || TUI_ASCII(key) == 'R') set_rate(rate == 280 ? 560 : rate == 560 ? 700 : 280);
        else { tui_list_move(&list, key); continue; }
        flush_controls();
    }
    if (playing) { playing = 0; opl_reset(); }
    mod_stop();
    tui_done();   /* zatrzymuje zegar, przywraca wektor INT 8, tryb tekstowy i kursor */
    return 0;
}
