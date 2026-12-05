/* Odtwarzacze trackerow AdLib (RAD v1.0/v2.1 i AMD) dla PLAYER.EXE: tick liczony z przerwania zegara, zapisy do OPL2 przez opl(). */
#ifndef TRK_H
#define TRK_H

void opl(unsigned char reg, unsigned char val);   /* player.c: zapis rejestru OPL2 (z opoznieniami) */

extern unsigned long trk_hz100;                    /* czestotliwosc odswiezania utworu * 100 (np. 5000 = 50 Hz) */

/* Ladowanie: 1 = ok, 0 = zly plik (msg dostaje powod). d = caly plik w pamieci far. */
int trk_load_rad(unsigned char far *d, unsigned len, char *msg);
int trk_load_amd(unsigned char far *d, unsigned len, char *msg);

void trk_tick(void);                               /* jeden tik utworu (z przerwania) */

#endif
