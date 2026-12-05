/* TUI dla DOS/8086 (Open Watcom, -0 -ms, tryb tekstowy 80x25): jeden wspolny wyglad programow testowych i odtwarzaczy.
 *
 *   Wiersz 0        pasek tytulu   (czarny na cyjanie; tytul po lewej, status po prawej)
 *   Wiersze 1..23   tlo niebieskie, panele z podwojna ramka (jasny cyjan, tytul zolty), margines 1 kolumny
 *   Wiersz 24       stopka z klawiszami (czarny na szarym, klawisz na czerwono)
 *
 * Rysowanie idzie do bufora cienia (back[]); do VRAM trafiaja tylko zmienione komorki (tui_flush / tui_flush_rows), wiec ekran nie
 * migocze. Nie czyscimy i nie przemalowujemy VRAM w kazdej klatce. Szczegoly i przyklad: tools/tui/README.md, tools/tui/tuidemo.c.
 * Kolejnosc: tui_init -> tui_frame -> panele/widgety -> tui_flush -> petla (tui_getkey) -> tui_done. */
#ifndef TUI_H
#define TUI_H

#define TUI_COLS 80
#define TUI_ROWS 25
#define TUI_BODY_TOP 1       /* pierwszy wiersz obszaru roboczego */
#define TUI_BODY_BOTTOM 23   /* ostatni wiersz obszaru roboczego */

/* ---- paleta (atrybut = tlo << 4 | kolor tekstu) ---- */
#define TUI_BG        0x17   /* tlo okna: jasnoszary na niebieskim */
#define TUI_TEXT      0x1F   /* zwykly tekst, wartosci: bialy na niebieskim */
#define TUI_LABEL     0x1E   /* etykiety pol: zolty */
#define TUI_BORDER    0x1B   /* ramki paneli: jasny cyjan */
#define TUI_TITLE     0x30   /* pasek tytulu: czarny na cyjanie */
#define TUI_TITLE_HI  0x3F   /* tytul programu na pasku: bialy na cyjanie */
#define TUI_SEL       0x30   /* zaznaczenie na liscie: czarny na cyjanie */
#define TUI_FOOT      0x70   /* stopka: czarny na szarym */
#define TUI_FOOT_KEY  0x74   /* klawisz w stopce: czerwony na szarym */
#define TUI_OK        0x1A   /* jasnozielony: powodzenie, wypelnienie paska */
#define TUI_WARN      0x1E   /* zolty */
#define TUI_ERR       0x1C   /* jasnoczerwony: blad, szczyt miernika */
#define TUI_DIM       0x18   /* ciemnoszary: puste pole paska, tekst wyszarzony */
#define TUI_MARK      0x1D   /* jasna magenta: znacznik (np. aktualnie grany plik) */

/* ---- znaki rysowania (strona kodowa 437) ---- */
#define TUI_FULL  0xDB
#define TUI_SHADE 0xB0

/* ---- kody klawiszy: (scan << 8) | ascii, tak jak zwraca BIOS INT 16h ---- */
#define TUI_KEY_ESC   0x011B
#define TUI_KEY_ENTER 0x1C0D
#define TUI_KEY_BS    0x0E08
#define TUI_KEY_TAB   0x0F09
#define TUI_KEY_SPACE 0x3920
#define TUI_KEY_UP    0x4800
#define TUI_KEY_DOWN  0x5000
#define TUI_KEY_LEFT  0x4B00
#define TUI_KEY_RIGHT 0x4D00
#define TUI_KEY_HOME  0x4700
#define TUI_KEY_END   0x4F00
#define TUI_KEY_PGUP  0x4900
#define TUI_KEY_PGDN  0x5100
#define TUI_KEY_F1    0x3B00
#define TUI_KEY_F2    0x3C00
#define TUI_KEY_F5    0x3F00
#define TUI_KEY_F10   0x4400
#define TUI_ASCII(k)  ((unsigned char)((k) & 0xFF))

/* ---- start i koniec ---- */
void tui_init(void);                  /* tryb 80x25, ukryty kursor, pusty bufor; pierwszy tui_flush zapisze caly ekran */
void tui_done(void);                  /* zatrzymuje zegar, przywraca tryb tekstowy i kursor */

/* ---- bufor cienia ---- */
void tui_put(int x, int y, unsigned char ch, unsigned char at);       /* z kontrola zakresu */
void tui_text(int x, int y, const char *s, unsigned char at);
void tui_textn(int x, int y, const char *s, int max, unsigned char at); /* ucina do max znakow */
void tui_fill(int x, int y, int w, int h, unsigned char ch, unsigned char at);
void tui_num(int x, int y, unsigned long v, int width, unsigned char at); /* dziesietnie z zerami wiodacymi (spacje: tui_numsp) */
void tui_numsp(int x, int y, unsigned long v, int width, unsigned char at); /* dziesietnie dosuniete do prawej, spacje z lewej */
void tui_hex(int x, int y, unsigned long v, int digits, unsigned char at);
void tui_time(int x, int y, unsigned long seconds, unsigned char at); /* mm:ss */
void tui_flush(void);                 /* wysyla do VRAM zmienione komorki calego ekranu */
void tui_flush_rows(int y0, int y1);  /* tylko wiersze y0..y1-1 (klatka z samymi licznikami/miernikami) */

/* ---- szablon okna ---- */
void tui_frame(const char *title, const char *status, const char *footer);
/*  title  - nazwa programu (pasek tytulu, po lewej), status - krotki tekst po prawej (moze byc NULL)
 *  footer - "Enter Graj|Spacja Pauza|Esc Wyjscie": pozycje rozdzielone '|', pierwsze slowo to klawisz (czerwony), reszta opis. */
void tui_status(const char *status);  /* odswieza tekst statusu na pasku tytulu */
void tui_panel(int x, int y, int w, int h, const char *title);        /* ramka podwojna + tytul, wnetrze w kolorze TUI_TEXT */
void tui_label(int x, int y, const char *label, const char *value);   /* "Etykieta:" zolta, wartosc biala w kolumnie x + 9 */
void tui_result(int x, int y, int ok, const char *text);              /* "[ OK ]" zielone albo "[FAIL]" czerwone, potem tekst */

/* ---- miary ---- */
void tui_gauge(int x, int y, int w, unsigned long value, unsigned long max);  /* poziomy pasek postepu (zielony na szarym) */
void tui_vu(int x, int y, int w, unsigned long value, unsigned long max);     /* poziomy miernik: zielony, zolty (>60%), czerwony (>85%) */
void tui_vbar(int x, int ybottom, int h, unsigned long value, unsigned long max); /* pionowy slupek rosnacy w gore od ybottom */

/* ---- lista z zaznaczeniem i przewijaniem ---- */
typedef struct tui_list {
    int x, y, w, h;                   /* wnetrze listy (bez ramki) */
    int count, sel, top;
    int mark;                         /* indeks wyroznionego elementu (np. grany) albo -1 */
    const char *(*item)(int index);   /* tekst elementu; wskaznik wazny do nastepnego wywolania */
} tui_list_t;
void tui_list_draw(tui_list_t *list);
int  tui_list_key(tui_list_t *list, unsigned key); /* strzalki, PgUp/PgDn, Home/End; 1 gdy klawisz obsluzony */
int  tui_list_move(tui_list_t *list, unsigned key); /* obsluguje klawisz juz narysowanej listy i odswieza zmienione wiersze */

/* ---- dziennik wynikow (przewijany tekst w panelu, np. wyniki testow) ---- */
#define TUI_LOG_LINES 16
#define TUI_LOG_WIDTH 76
typedef struct tui_log {
    int x, y, w, h;                   /* wnetrze (h <= TUI_LOG_LINES) */
    int count;
    char text[TUI_LOG_LINES][TUI_LOG_WIDTH + 1];
    unsigned char attr[TUI_LOG_LINES];
} tui_log_t;
void tui_log_init(tui_log_t *log, int x, int y, int w, int h);
void tui_log_add(tui_log_t *log, const char *text, unsigned char at); /* nowa linia na dole, stare przesuwaja sie w gore */
void tui_log_draw(const tui_log_t *log);

/* ---- okno komunikatu (blokuje do klawisza) ---- */
void tui_message(const char *title, const char *text, unsigned char at);

/* ---- klawiatura ---- */
unsigned tui_getkey(void);            /* 0 gdy brak klawisza; inaczej kod (scan << 8) | ascii */

/* ---- zegar (tuitimer.c): INT 8 przeprogramowany na wlasna czestotliwosc, lancuchowany do BIOS-u z 18,2 Hz ---- */
extern volatile unsigned long tui_ticks;   /* tiki od tui_timer_start */
extern volatile unsigned char tui_frame_due; /* ustawiane ~tui_fps razy na sekunde; petla glowna zeruje i rysuje klatke */
extern unsigned tui_fps;                    /* domyslnie 30 */
extern void (*tui_tick_hook)(void);         /* wolane z przerwania co tik (krotko! bez printf, bez DOS-a); moze byc NULL */
void tui_timer_start(unsigned hz);          /* hz 100..1400 */
void tui_timer_set(unsigned hz);            /* zmiana czestotliwosci w locie */
void tui_timer_stop(void);                  /* przywraca zegar systemowy i wektor */
unsigned long tui_ticks_now(void);          /* atomowy odczyt tui_ticks */

#endif
