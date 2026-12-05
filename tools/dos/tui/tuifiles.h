/* Przegladarka plikow dla programow TUI (tuifiles.c): lista "..", katalogow i plikow wg masek, wejscie do katalogu, argument ze sciezka. */
#ifndef TUIFILES_H
#define TUIFILES_H

#define TUIFB_MAX 128
#define TUIFB_FILE 0
#define TUIFB_DIR  1
#define TUIFB_UP   2   /* ".." - zawsze pierwszy poza korzeniem dysku */

typedef struct tuifb {
    char name[TUIFB_MAX][14];
    unsigned char kind[TUIFB_MAX];
    int count;
    char cwd[80];
    char status[40];                   /* ostatni blad (pusty = brak) do pokazania w panelu */
} tuifb_t;

/* Czyta biezacy katalog: ".." (poza korzeniem), katalogi, potem pliki pasujace do masek ("*.IMF;*.WLF"), kazda grupa alfabetycznie. */
void tuifb_scan(tuifb_t *fb, const char *masks);
/* Tekst pozycji do listy: katalogi jako [NAZWA]; buf >= 16 B. */
const char *tuifb_label(const tuifb_t *fb, int index, char *buf);
/* Wchodzi do katalogu z pozycji (".." wychodzi wyzej); zwraca indeks do zaznaczenia (po ".." katalog, z ktorego wyszlismy) albo -1 przy bledzie. */
int  tuifb_enter(tuifb_t *fb, int index, const char *masks);
/* Argument wywolania ("C:\DIR\PLIK.EXT" albo "PLIK.EXT"): przechodzi do katalogu, skanuje i zwraca indeks pliku (dodaje go, gdy nie pasuje do masek). */
int  tuifb_open_arg(tuifb_t *fb, const char *arg, const char *masks);

#endif
