# Silnik MOD dla PLAYER.EXE (Sound Blaster 2.0)

Modul DOS w C (`tools/modplayer/modplay.c`, kompilowany Open Watcom 2 `-0 -ms` z jadrem miksera w `_asm` jako czesc `PLAYER.EXE`)
gra pliki ProTracker/SoundTracker `.MOD` (`M.K.`, `M!K!`, `4CHN`, `FLT4`, `N.T.`, `FEST` — 31 probek; oraz 15-probkowe MOD-y
z naglowkiem 600 B) przez Sound Blaster 2.0 (`PcHardware.SoundBlaster`, klucz `soundblaster`): domyslnie port `0x220`, IRQ 7, DMA 1, DSP 2.01.

**Stan: 9 z 9 testow `ModPlayer*` przechodzi (w tym `ModPlayer_ShouldPlayTestModAt477MHzWithoutUnderruns` na domyslnym zegarze XT 4,77 MHz z `UND = 0` i `Sb.Underruns = 0`, oraz `ModPlayer_ShouldSwitchRatesAndExportWav` i `VolkovCommander_ShouldStartModPlayerOnEnter`). Na 8086/8088 domyslne tempo to 4000 Hz, na 286+ 11025 Hz (10989 Hz rzeczywiste, UND 0).**

![PLAYER.EXE w emulatorze (starsza sesja Release, zakladka Emulatory): TEST.MOD, 8 MHz, Sound Blaster, widok na biblioteke TUI; UND 00097 w chwili zrzutu (host obciazony na 100 % CPU, patrz Pomiary)](../../docs/emulation/players/modplayer.png)

## Budowanie

    bash tools/adlibplayer/build.sh     # w WSL (Ubuntu-26.04, Open Watcom w ~/watcom)

Skrypt buduje `tools/adlibplayer/PLAYER.EXE` (razem z `modplay.c`) oraz generuje `TEST.MOD` i `FINETUNE.MOD` (`make-mod.py`).

## Wgranie na obraz dysku

    python tools/hdd-add-tree.py images/ibm-pc-5150/freedos-hdd-10mb.img PLAYER.EXE=tools/adlibplayer/PLAYER.EXE DEMOS/AUDIO/PLAYER.EXE=tools/adlibplayer/PLAYER.EXE MODS/TEST.MOD=tools/modplayer/TEST.MOD MODS/FINETUNE.MOD=tools/modplayer/FINETUNE.MOD VC/VC.EXT=tools/adlibplayer/vc/VC.EXT VC/VCVIEW.EXT=tools/adlibplayer/vc/VCVIEW.EXT

Potem obraz kopiuje sie do `src/Hosts/WpfApp.Emulator/bin/<cfg>/net10.0-windows/images/` (albo przebudowa aplikacji).
Konfiguracja Volkov Commandera: `tools/adlibplayer/vc/VC.EXT` (Enter) i `VCVIEW.EXT` (F3) uruchamiaja `C:\PLAYER.EXE` dla `.MOD`, `.IMF`, `.WLF`, `.RAW`, `.RAD`, `.RAS`, `.AMD`.

## Uruchomienie

    PLAYER [plik.mod]            (np. PLAYER C:\MODS\TEST.MOD - przejscie do katalogu i odtworzenie)

Klawisze: Gora/Dol wybor pliku, Enter graj (na katalogu: wejdz), Backspace katalog wyzej, Spacja pauza,
Lewo/Prawo poprzednia/nastepna pozycja, `+`/`-` glosnosc glowna, `R` tempo probkowania (4000 / 6000 / 8000 / 11025 Hz),
`,` / `.` -/+500 Hz, `[` / `]` -/+100 Hz, `L` zdjecie limitu 22 kHz (do `NOLIMIT_RATE = 44100` Hz),
`W` zapis calego utworu (jedno przejscie, 22 kHz, 8 bit mono) do `NAZWA.WAV` w biezacym katalogu (poza czasem rzeczywistym, bez UND),
`P` przelacza widok: lista 31 probek (numer, nazwa, dlugosc w bajtach, glosnosc) zamiast wzorca,
Esc wyjscie (DSP reset, maska DMA, IRQ i maska PIC przywrocone, tryb tekstowy, kursor).

Zmienna `BLASTER` (np. `A220 I7 D1` lub `A220 I5 D1`) jest czytana: obslugiwane sa kanaly DMA `0, 1, 3` oraz IRQ `2..15` (oba kontrolery PIC `0x20`/`0xA0`).

## Silnik

- **Pamiec `far` i odchudzenie `DGROUP`**: tablica glosnosci `vtab[65][256]` (signed 8-bit, 16 640 B, pelne 65 poziomow),
  bufor DMA (`MAX_DMA_BUF = 8192 B`, bez przekraczania granicy 64 KB), wzorce `pat[128]` i probki `sseg[32]` (`MAX_SMP_LEN = 65520 B`)
  alokowane sa w pamieci `far` z wyrownaniem do paragrafu (`far_alloc_seg`, `FP_OFF == 0`). W `DGROUP` zostaje tylko `accbuf[1024]`.
- **Szybki mikser 8086 (`_asm`)**: `ES = sseg`, `DS = vtab_seg`, `SS = DGROUP` (`ss:[bp]` -> `accbuf`), `BH = vol`,
  `SI:DX` = pozycja 16.16, `DI` = `step_lo`, osobne petle dla `step_hi == 0`, `step_hi == 1` oraz `step_hi > 1`.
  Kanal wyciszony (`v == 0`) przesuwa jedynie pozycje bez wywolywania `mix_kernel`; przed 32-bitowym dzieleniem wykonywany jest
  szybki test `((end - pos) >> 10) >= step`. Wyjscie `clip_out`: `sar ax, 1` (`/2`), `+ 128`, nasycenie `0..255`.
  W `set_step()` wykonywane jest jedno dzielenie 32-bitowe `(step_k << 8) / e` (z cache `step_eff`).
- **Pierscien 8 blokow DMA (`NBLK = 8`, `LEAD_BLKS = 6`)**: rozmiar bloku dobierany do tempa (`256 B` dla `<= 6000 Hz`,
  `512 B` dla `<= 12000 Hz`, `1024 B` dla `> 12000 Hz`). Ekran synchronizowany jest przez `blk_snap[NBLK]` indeksowane
  przez `irqs & 7`, bez kosztownego odczytu licznika DMA (`played_abs()`) i bez kolejki zdarzen `tev[128]`.
  DSP w trybie auto-init: komenda `0x1C` dla `<= 23000 Hz` oraz high-speed `0x90` dla `> 23000 Hz` (do `NOLIMIT_RATE = 44100 Hz`).
- **Parser `.MOD` i efekty ProTracker**: 15/31 probek, wyliczanie `npat` z rozmiaru pliku i `order[0..songlen-1]`
  (ignorowanie smieci poza `songlen`), wyszukiwanie binarne w `period_tab[36]` przy rysowaniu wzorca. Efekty: `0` arpeggio
  (z wyszukiwaniem najblizszej nuty po slide'ach), `1`/`2` slide, `3` tone porta (z `smp` zmienia tylko domyslna glosnosc),
  `4` vibrato (ciagle przez granice wierszy, tablica `sine_tab[32]`), `5` porta+volslide, `6` vibrato+volslide, `7` tremolo (ciagle),
  `9` sample offset (pamiec parametru `off9`, zawiniecie do petli lub wyciszenie poza `dlen`), `A` volslide, `B` skok,
  `C` glosnosc, `D` przerwanie wzorca, `E1`/`E2` fine slide, `E3` glissando, `E4`/`E7` ksztalty LFO, `E5` finetune (zapamietywane do nowego `smp`),
  `E6` petla wzorca (reset `loop_row` przy zmianie wzorca, priorytet nad `B`/`D`), `E9` retrigger, `EA`/`EB` fine volslide,
  `EC` note cut, `ED` note delay (opoznia tez podmiane probki, czysci sie na koncu wiersza), `EE` pattern delay, `F` speed/BPM.
- **Ekran**: biblioteka TUI (`tools/tui`: `tui_frame`, `tui_panel`, `tui_label`, `tui_list_t`, `tui_vu`, bufor cienia z `tui_flush_rows`);
  szybkie formatowanie wiersza wzorca do bufora `line[47]`, lista plikow i katalogi z `tuifiles.c`. Zegar TUI (`tuitimer.c`) w trybie MOD jest zatrzymany (`tui_timer_stop()`).

## Zegar CPU i odswiezanie ekranu

- **8086/8088 (4,77 MHz)**: domyslne tempo to **`4000 Hz`** (`blk_size = 256 B`), rysowanie co 2. blok DMA przy `filled - irqs >= 4`
  (lub po 6 przerwaniach od ostatniego rysowania), szybkie formatowanie wiersza wzorca do bufora `line[47]` oraz pojedyncze dzielenie 32-bitowe w `set_step()`.
  Daje to **`UND = 0`** i **`Sb.Underruns = 0`** rowniez w testach headless na domyslnym zegarze XT **4,77 MHz**.
- **286+** (wykrywane przez `PUSH SP`): domyslne tempo to **`11025 Hz`** (`10989 Hz` rzeczywiste, `blk_size = 512 B`, rysowanie co 1 blok przy `filled - irqs >= 4`).
  Dla temp `> 12000 Hz` rozmiar bloku wynosi `1024 B` (do `22050 Hz`, a po nacisnieciu `L` do `NOLIMIT_RATE = 44100 Hz`).
- **Synchronizacja i odswiezanie**: pierscien **`NBLK = 8`** blokow DMA (`LEAD_BLKS = 6`), synchronizacja ekranu przez `blk_snap[NBLK]` indeksowane przez `irqs & 7`
  (bez `played_abs()` i `tev[128]`). Slupki VU podnosi zmiana `trig[c]` i opadaja co klatke; wzorzec rysuje sie tylko po zmianie `pos` lub `row`.
- Zegar **8 MHz** (`TurboClockHz` w testach tempa i finetune / opcja zegara CPU w GUI) zapewnia dodatkowy zapas przy wyzszych tempach probkowania.
- `make-mod.py`: efekty E9/EC/ED musza byc kodowane jako `fx=0xE, par=0x93/0xC3/0xD3`; wczesniej trafialy jako sample offset/glosnosc/przerwanie wzorca i skracaly wzorce.

## Pomiary

Po przepisaniu silnika (`NBLK = 8`, `LEAD_BLKS = 6`, szybki mikser `_asm`, `blk_snap[NBLK]`, bufor `line[47]`, pojedyncze dzielenie 32-bitowe w `set_step()`):

- **Headless, 4,77 MHz** (domyslny zegar XT, `ModPlayer_ShouldPlayTestModAt477MHzWithoutUnderruns`): `TEST.MOD` przy `4000 Hz` (`blk_size = 256 B`)
  przez ~10,5 s (`50 000 000` cykli): **`UND = 0`**, **`Sb.Underruns = 0`**.
- **Headless, 8 MHz**, pelna petla `TEST.MOD` (`ModPlayer_ShouldKeepTempoOfOneSongLoop`, 31,92 s z `E62`, tolerancja 1 %):
  **`UND = 0`**, **`Sb.Underruns = 0`**, czas zgodny z `31,92 s ±1 %`.
- **Headless, 8 MHz**, zmiana tempa i eksport WAV (`ModPlayer_ShouldSwitchRatesAndExportWav`): przelaczenie `4000 Hz -> 5988 Hz`
  klawiszem `R`, zapis `TEST.WAV` klawiszem `W` poza czasem rzeczywistym (bez `UND`).
- **Starszy zrzut GUI (`docs/emulation/players/modplayer.png`)**: pochodzi z wczesniejszej sesji Release (poprzedni uklad 2 x 2048 B, 8 MHz,
  host obciazony na 100 % CPU, gdzie w chwili zrzutu bylo `UND 00097`); wynik `UND = 0` pochodzi z aktualnych testow headless (zarowno 4,77 MHz, jak i 8 MHz).

## Ograniczenia (swiadome)

- **Tempo domyslne**: `4000 Hz` na 8086/8088 (4,77 MHz: `UND = 0`), **`11025 Hz`** (`10989 Hz` rzeczywiste) na 286+ (wykrywane przez `PUSH SP`).
  Na AT z SB na IRQ 5 wymagane jest `SET BLASTER=A220 I5 D1 T3` (jest w `AUTOEXEC.BAT` obrazu `generic-pc-286`); bez tego program czeka na IRQ 7,
  utwor stoi w pozycji 0 i zapetla pierwszy bufor DMA.
- **LFO**: bit 2 w `E4x`/`E7x` (brak retriggera fali przy nowej nucie) jest pominiety (ksztalt 0 uzywa juz tablicy `sine_tab[32]`).
- **Efekty**: brak filtra (`E0x`) i panningu (`E8x`) — sa ignorowane.
- **Dlugosc probek**: probki przycinane sa do `MAX_SMP_LEN = 65520 B`.
- **Limit tempa**: `NOLIMIT_RATE = 44100 Hz` (zgodne z `SoundBlaster.OutputSampleRate`); odblokowanie klawiszem `L` (powyzej `23000 Hz` tryb high-speed DSP `0x90`),
  jednak na wolnym CPU (4,77 MHz) wysokie tempa probkowania nie gwarantuja braku `UND`.
- **Widok probek (`P`)**: panel `Probki` ma 13 wierszy (31 pozycji); w tym widoku strzalki (Gora/Dol/PgUp/PgDn) przewijaja liste probek
  (Enter i Backspace sa zablokowane, a pliki wybiera sie po powrocie do widoku wzorca drugim `P`).
- **Zrzut `docs/emulation/players/modplayer.png`**: historyczne okno aplikacji Release (8 MHz, SB wlaczony, TEST.MOD, obciazony host i poprzedni mikser z `UND 00097`).

## Testy

- `make-mod.py` generuje wlasny `TEST.MOD` (bez cudzej muzyki): 4 wzorce, 4 pozycje, probki sinus/pila/prostokat/szum,
  zestaw efektow z tabeli w `make-mod.py`. Tempo: speed 6, BPM 125. Pelna petla = 266 wierszy = 31,92 s (64 x 4 wiersze
  plus 10 powtorek z E62 w pozycji 2; `make-mod.py` symuluje petle i wypisuje czas).
- `test/Emulation/WpfApp.Emu.Tests/Machines/ModPlayerTests.cs` (headless, FreeDOS z obrazu `images/ibm-pc-5150/freedos-hdd-10mb.img`, SB wlaczony):
  - `ModPlayer_ShouldPlayTestModWithSoundBlasterWithoutUnderruns` - przechodzi (8 MHz, gra, `UND = 0`, `Sb.Underruns = 0`, DSP `4000 Hz`).
  - `ModPlayer_ShouldPlayTestModAt477MHzWithoutUnderruns` - przechodzi (domyslny zegar XT 4,77 MHz, ~10,5 s, `UND = 0`, `Sb.Underruns = 0`).
  - `ModPlayer_ShouldKeepTempoOfOneSongLoop` - przechodzi: pelna petla (31,92 s z `E62`) mierzona w cyklach 8 MHz,
    tolerancja 1 %, `UND = 0`, `Sb.Underruns = 0`.
  - `ModPlayer_ShouldLowerPitchOfSampleWithNegativeFinetune` - `FINETUNE.MOD`: ta sama nuta `C-2` z finetune `0` i `-8`; stosunek
    czestotliwosci PCM (zero-crossing z `SoundBlaster.ReadSamples`) = `428/453` +-0,5 %, `UND = 0`, `Sb.Underruns = 0`.
  - `ModPlayer_ShouldListSamplesOnPAndReturnToPatternOnSecondP` - przechodzi: `P` pokazuje nazwy probek, drugie `P` wraca
    do ramki wzorca.
  - `ModPlayer_ShouldDrawTheStandardTemplate` - przechodzi: tytul (`0x3F`), tlo paska (`0x30`), klawisz stopki (`0x74`), opis (`0x70`),
    ramka (`0x1B`), zaznaczenie listy (`0x30`).
  - `ModPlayer_ShouldShutDownSoundBlasterAndRestoreTextOnEscape` - przechodzi (po `Esc` DSP `idle`, DMA wylaczone, prompt DOS `C:\MODS>`).
  - `ModPlayer_ShouldSwitchRatesAndExportWav` - przechodzi: klawisz `R` przelacza tempo z `4000 Hz` na `5988 Hz` (ekran i `Sb.Rate`),
    klawisz `W` zapisuje `TEST.WAV` na dysku DOS (`Zapisano TEST.WAV`, niezerowy rozmiar w `DIR TEST.WAV`), po `Esc` wraca do DOS.
  - `VolkovCommander_ShouldStartModPlayerOnEnter` - przechodzi (Enter na `.MOD` w Volkov Commanderze uruchamia `PLAYER.EXE`).