# PLAYER.EXE - odtwarzacz AdLib (OPL2) dla IBM PC

Program DOS w C (Open Watcom 2, `-0 -ms`) gra pliki `.IMF` (typ 0 i 1) i `.WLF` przez OPL2 emulowany w PC (port `0x388/0x389`).
Od wersji z trackerami gra tez `.RAW` (Rdos RAW OPL), `.RAD` (Reality ADlib Tracker v1.0 i v2.1) i `.AMD` (AMUSIC Adlib Tracker; niespakowany i spakowany).

Bez zapisanego `PLAYER.CFG` program używa zmiennych DOS `ADLIB` i `BLASTER` lub wartości domyślnych `388h` dla OPL2 oraz `A220 I7 D1` dla Sound Blastera.

**Trackery (trk.c):** RAD = port replayera RAD2 (public domain) na OPL2: efekty 1, 2, 3, 5, A, C, D, F; riffy i instrumenty 4-operatorowe v2.1 sa pomijane (graja 2 operatory). AMD = port CmodPlayer z AdPlug (LGPL): arpeggio, slide, tone porta, glosnosc, skok, przerwanie wzorca, speed/tempo, rozszerzone E0x/E1x/E4x-E8x. Tempo trackera pochodzi z utworu (klawisze `+`/`-`/`R` dzialaja tylko dla IMF/WLF); zegar programu stoi na 280 Hz, a tik utworu liczy akumulator. RAW: zegar z naglowka (`1193180 / clock`), zmiana zegara w trakcie utworu obslugiwana, wybor ukladu OPL3 pomijany.
Ekran, zegar i lista plikow to biblioteka **`tools/tui`** z jednym wspolnym wygladem; tu zostala tylko logika OPL2 i odtwarzanie.

## Wyglad (wspolny z TUIDEMO i MODPLAY)

- Wiersz 0: pasek tytulu `ADLIB PLAYER - OPL2` (czarny na cyjanie, tytul bialy), po prawej stan i tempo, np. `gra 560 Hz`.
- Wiersze 1-23: panele `Pliki` (katalog, lista `[..]`, `[KATALOG]`, pliki `*.IMF`/`*.WLF`) i `Odtwarzanie`
  (plik, stan, tempo, czas z paskiem postepu, 9 slupkow kanalow FM).
- Wiersz 24 zawiera skróty odtwarzania, nawigacji i dostępu do ustawień dźwięku (`F10 Setup`).

Kolory i ramki pochodza z `tools/tui/tui.h` (`TUI_*`). Test atrybutow: `AdLibPlayerFolderTests.Player_ShouldDrawTheStandardTemplate`.

## Budowanie

    bash tools/adlibplayer/build.sh        # w WSL (Ubuntu-26.04, Open Watcom w ~/watcom)

Skrypt buduje `PLAYER.EXE` z `player.c` i `tools/tui/{tui,tuitimer,tuifiles}.c` oraz generuje `TUNE.IMF` (`make-tune.py`).
Oba pliki sa commitowane.

## Wgranie na obraz dysku

    python tools/hdd-add-tree.py images/ibm-pc-5150/freedos-hdd-10mb.img PLAYER.EXE=tools/adlibplayer/PLAYER.EXE VC/VC.EXT=tools/adlibplayer/vc/VC.EXT VC/VCVIEW.EXT=tools/adlibplayer/vc/VCVIEW.EXT

Potem obraz kopiuje sie do `src/Hosts/WpfApp.Emulator/bin/<cfg>/net10.0-windows/images/` (albo przebudowa aplikacji).
Konfiguracja Volkov Commandera: `vc/README.md`.

## Uruchomienie

    PLAYER [plik.imf]           (np. PLAYER C:\MUSIC\WOLF3D\GETTHEM.WLF - przejscie do katalogu i odtworzenie)

Klawisze: Gora/Dol wybor pliku, Enter graj (na katalogu: wejdz), Backspace katalog wyzej, Spacja pauza,
F5 **Głośniej**, F1 **Ciszej** (poziom 0–15 pokazuje panel „Opcje dźwięku”), `+`/`-` tempo (co 10 Hz), `R` przełączanie 280 / 560 / 700 Hz, Esc wyjście (zegar i wektor INT 8, tryb tekstowy, kursor i OPL2 przywrócone).
Poziom 0 wycisza wyjście OPL2, a utwór gra dalej. Poziomy 1–15 zmieniają tłumienie co 1,5 dB. Pauza wycisza OPL2 i zatrzymuje pozycję odtwarzania. Wznowienie przywraca głosy i ustawienia instrumentów.
Plik `.WLF` przelacza tempo na 700 Hz; po `.IMF` tempo 700 wraca do 560 Hz (inne wartosci zostaja).

## Setup urządzeń

`F10` otwiera Setup z widoku AdLib lub MOD i zatrzymuje odtwarzanie. Strzałki góra/dół wybierają pole, a lewo/prawo zmieniają tryb, port OPL2, port bazowy Sound Blastera, IRQ lub DMA.

- `AUTO` kieruje pliki FM (IMF, WLF, RAW, RAD, RAS, AMD) do OPL2, a pliki MOD do Sound Blaster PCM.
- `ADLIB / OPL2` przyjmuje pliki FM. Ten tryb działa także z układem OPL2 na karcie Sound Blaster.
- `SOUND BLASTER PCM` przyjmuje pliki MOD.

`F2` sprawdza OPL2 i DSP Sound Blastera. Sprawdza najpierw bieżące porty, potem próbuje `388h` dla OPL2 i typowe porty `220h`, `240h`, `260h` oraz `280h` dla Sound Blastera. Wykryty port pojawia się w panelu. IRQ i DMA pochodzą z konfiguracji lub ustawień ręcznych.

`Enter` stosuje ustawienia na bieżącą sesję. `F10` stosuje je i zapisuje do `PLAYER.CFG` obok `PLAYER.EXE`. `Esc` zamyka panel i odrzuca zmiany. Przy błędzie zapisu panel pozostaje otwarty, a poprzednie ustawienia nadal obowiązują.

## Silnik

- Muzyka gra w `tui_tick_hook` (z przerwania zegara TUI, tempo utworu). Przerwanie robi tylko zapisy do OPL2 i liczniki.
- Slupki kanalow opadaja ~45 krokow na sekunde, a panel AdLib odswieza wskazniki ok. 15 razy na sekunde podczas odtwarzania (`tui_frame_due`).
- Zmiana tempa przeprogramowuje zegar (`tui_timer_set`); reszta zegara i wektor przywraca `tui_done`.
- Poruszanie sie po liscie odswieza dwa wiersze zaznaczenia, a po przewinieciu tylko liste. Odczyt klawiatury poprzedza odswiezanie wskaznikow.

## Pomiar (Release, IBM PC, FreeDOS, `PLAYER C:\MUSIC\KEEN\2FUTURE.IMF`, 20 s)

Zmiany VRAM/s z `/emu/state` (`displayFrameVersion`): przed refaktorem na TUI 140,6, po 160,4.
Niekompletne probki ekranu (naglowek i stopka na miejscu): 0 przed, 0 po.
