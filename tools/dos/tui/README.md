# TUI dla DOS/8086 (Open Watcom)

Mala biblioteka trybu tekstowego 80x25 dla programow testowych i odtwarzaczy uruchamianych w emulatorze IBM PC.
**Jeden wspolny wyglad** (szablon ponizej), ekran bez migotania (bufor cienia, do VRAM trafiaja tylko zmienione komorki)
i gotowe elementy: panele, lista, miary, dziennik wynikow, komunikat, zegar z przerwania i przegladarka plikow.
Wzorzec uzycia: `tuidemo.c` (`bash tools/tui/build.sh` w WSL, `TUIDEMO.EXE`).
Biblioteka wybiera tryb 3 i pamięć `B800:` dla CGA albo tryb 7 i `B000:` dla MDA/Hercules na podstawie słowa wyposażenia BIOS-u.

## Szablon wygladu

```
 TUIDEMO - wzor wygladu                                           80x25 tekst   <- wiersz 0: pasek tytulu (czarny na cyjanie)
 ╔═ Lista ════════════╗ ╔═ Informacje ═════════════════════════╗                 <- wiersze 1..23: tlo niebieskie, panele
 ║ ALPHA.DAT          ║ ║ Plik:    ALPHA.DAT                   ║                    z podwojna ramka (jasny cyjan),
 ║ BRAVO.DAT          ║ ║ Czas:    00:07                       ║                    tytul panelu zolty, margines 1 kolumny
 ╚════════════════════╝ ╚══════════════════════════════════════╝
 Gora/Dol Wybor  Spacja Pauza  Esc Wyjscie                                       <- wiersz 24: stopka (czarny na szarym, klawisz czerwony)
```

| Element | Atrybut | Makro |
|---|---|---|
| tlo okna | jasnoszary na niebieskim `0x17` | `TUI_BG` |
| tekst i wartosci | bialy na niebieskim `0x1F` | `TUI_TEXT` |
| etykiety pol, tytuly paneli | zolty `0x1E` | `TUI_LABEL` |
| ramki | jasny cyjan `0x1B` | `TUI_BORDER` |
| pasek tytulu / zaznaczenie na liscie | czarny na cyjanie `0x30` (tytul programu `0x3F`) | `TUI_TITLE`, `TUI_SEL` |
| stopka / klawisz w stopce | czarny na szarym `0x70` / czerwony `0x74` | `TUI_FOOT`, `TUI_FOOT_KEY` |
| powodzenie, wypelnienie paska | jasnozielony `0x1A` | `TUI_OK` |
| ostrzezenie, srodek miernika | zolty `0x1E` | `TUI_WARN` |
| blad, szczyt miernika | jasnoczerwony `0x1C` | `TUI_ERR` |
| puste pole paska, tekst wyszarzony | ciemnoszary `0x18` | `TUI_DIM` |

Zasady ukladu: tytul programu = nazwa narzedzia, status po prawej (np. rate, stan); jedna pozycja stopki = `Klawisz Opis`,
pozycje rozdzielone `|`; Esc zawsze konczy program; wyniki testow w panelu `Dziennik`/`Wyniki` jako `[ OK ]`/`[FAIL]`;
teksty ASCII bez polskich znakow (czcionka 437). **Nie definiuj wlasnych kolorow ani ramek w programach** - uzyj `TUI_*`.

## Uzycie

```c
#include "tui.h"
tui_init();
tui_frame("MOJ PROGRAM", "status", "Enter Start|Esc Wyjscie");   /* szablon: tytul, tlo, stopka */
tui_panel(1, 1, 30, 10, "Lista");                                /* panel z ramka */
tui_label(3, 3, "Plik:", "A.DAT");                               /* etykieta + wartosc */
tui_flush();                                                     /* pierwszy pelny ekran */
for (;;) {
    unsigned key = tui_getkey();                                 /* 0 = brak klawisza */
    if (key == TUI_KEY_ESC) break;
    /* ... zmiana stanu, rysowanie do bufora, tui_flush() albo tui_flush_rows(y0, y1) */
}
tui_done();                                                      /* tryb tekstowy, kursor, zegar */
```

Budowanie (w `build.sh` programu, katalog programu obok `tools/tui`):
`wcl -zq -bt=dos -0 -ms -os -s -I../tui -fe=PROG.EXE prog.c ../tui/tui.c [../tui/tuitimer.c] [../tui/tuifiles.c]`

| Modul | Zawartosc |
|---|---|
| `tui.c` / `tui.h` | bufor, `tui_frame`, `tui_panel`, `tui_label`, `tui_result`, miary (`tui_gauge`, `tui_vu`, `tui_vbar`), lista (`tui_list_*`), dziennik (`tui_log_*`), `tui_message`, `tui_getkey`, liczby (`tui_num`, `tui_numsp`, `tui_hex`, `tui_time`) |
| `tuitimer.c` | `tui_timer_start(hz)`, `tui_ticks`, `tui_frame_due` (~30/s), `tui_tick_hook` (z przerwania, krotko!), `tui_timer_stop` |
| `tuifiles.c` / `tuifiles.h` | `tuifb_scan/enter/open_arg/label`: lista katalogow i plikow wg masek, argument ze sciezka |

## Zasady rysowania (z doswiadczen tego repo)

- Rysuj do bufora; `tui_flush_rows(y0, y1)` w klatce z samymi licznikami i miernikami; pelny `tui_flush()` tylko po zdarzeniu
  (klawisz, zmiana pliku). Nie przemalowuj calego ekranu co klatke.
- Animacje licz z `tui_ticks`/`tui_frame_due` (przeprogramowany PIT), nie z tiku BIOS (18,2 Hz).
- W `tui_tick_hook` tylko liczniki i zapisy do ukladow; zadnego `printf`, DOS-u ani rysowania.
- Na 8088 `sprintf`, dzielenie 32-bitowe i petle po 2000 komorek kosztuja milisekundy: uzywaj `tui_num*`, flush wierszy.
- Pamiec: model small ma 64 KB danych; bufor TUI zajmuje 8 KB, przegladarka plikow ok. 2 KB.

## Test

`TuiDemoTests` (`test/Emulation/WpfApp.Emu.Tests/Machines`): kolory szablonu (tytul, stopka, ramka, zaznaczenie), nawigacja, animacja, pauza,
komunikat, Esc. Wgraj program: `python tools/hdd-add-tree.py images/ibm-pc-5150/freedos-hdd-10mb.img TUIDEMO.EXE=tools/tui/TUIDEMO.EXE`.
Po zmianie `tui.c` przebuduj `TUIDEMO.EXE` (`bash tools/tui/build.sh`) oraz programy DOS linkujące tę bibliotekę.
