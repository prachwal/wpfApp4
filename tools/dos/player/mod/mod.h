/* Silnik MOD (ProTracker, Sound Blaster) jako modul PLAYER.EXE. Lista plikow (fb/list/cur) nalezy do powloki (player.c). */
#ifndef MOD_H
#define MOD_H
#include "tuifiles.h"
#include "tui.h"

extern tuifb_t fb;
extern tui_list_t list;
extern int cur;

int mod_start(int n, char *msg);     /* laduje fb.name[n] i gra; 1 = ok, 0 = blad (msg); leniwa inicjalizacja karty SB */
void mod_frame(void);                /* mikser + klatka ekranu; wolac w petli glownej, gdy aktywny jest widok MOD */
void mod_redraw(void);               /* wymusza pelne przerysowanie (zmiana widoku, klawisz) */
void mod_key(unsigned key);          /* klawisze widoku MOD (pauza, glosnosc, tempo, pozycja, lista probek, lista plikow) */
void mod_stop(void);                 /* zatrzymuje SB, przywraca IRQ, zwalnia modul */
void mod_configure(unsigned base, unsigned irq, unsigned dma);
int mod_probe(unsigned base);
void mod_message(const char *message);
int  mod_in_samples(void);           /* 1 gdy aktywny panel listy probek (P) */
#endif
