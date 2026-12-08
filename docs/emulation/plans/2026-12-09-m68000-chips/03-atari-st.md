# Atari ST (`atarist`)

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md). Opis: [atari-st.md](../../atari-st.md).

Projekt: `src/Emulation/WpfApp4.Emu.Machines.AtariSt`. EmuTOS `roms/atarist/etos192k.img` dochodzi do pulpitu GEM.
Bezpieczeństwo plików dyskietek przy wczytywaniu stanu naprawia Claude; nie ruszaj. Klasa 6850 mogła zostać scalona
(`Mc6850Acia.cs`) — buduj na tym, co jest w kodzie.

## T1. Pełna klawiatura i komendy IKBD

**Pliki:** `AtariStIkbd.cs`, view model modułu, testy `AtariStIkbdTests.cs`.

**Kody (naciśnięcie; puszczenie = kod + `$80`):** Esc `$01`, 1–0 `$02–$0B`, Backspace `$0E`, Tab `$0F`, QWERTY od
`$10`, Return `$1C`, Ctrl `$1D`, lewy Shift `$2A`, prawy `$36`, Alt `$38`, spacja `$39`, Caps `$3A`, F1–F10 `$3B–$44`,
Clr/Home `$47`, góra `$48`, lewo `$4B`, prawo `$4D`, dół `$50`, Insert `$52`, Delete `$53`, Undo `$61`, Help `$62`.
**[ZE ŹRÓDŁA]** znaki przestankowe i blok numeryczny (opis protokołu IKBD Atari).

**Komendy:** `$07` akcja przycisków, `$08` mysz względna, `$09` mysz bezwzględna, `$0D` odczyt pozycji, `$12` mysz
wyłączona, `$14` joystick zdarzeniowy, `$15` na żądanie, `$16` odczyt joysticków, `$1A` joysticki wyłączone,
`$1B` ustaw zegar (6 bajtów BCD), `$1C` odczyt zegara (odpowiedź `$FC` i 6 bajtów BCD), `$80 $01` reset.

- [ ] Test na każdy klawisz hosta i każdą komendę (w tym liczba bajtów parametrów, żeby strumień się nie rozjechał).
- [ ] Nieznana komenda nie psuje następnej. Zegar idzie z cyklami maszyny, nie z zegarem Windows po starcie.

**Odbiór:** w EmuTOS wpisz znaki przestankowe i użyj kursorów; zrzut ekranu.

## T2. RS-232 przez USART MFP (wymaga S4)

**Pliki:** `AtariStBus.cs`, sesja i panel modułu, `AGENTS.md` (lista maszyn z portem szeregowym).

Prędkość z Timera D. Linie: DCD = GPIP1, CTS = GPIP2, RI = GPIP6 (wejścia); RTS i DTR to port A układu YM2149, bity 3
i 4. **[ZE ŹRÓDŁA]** biegunowość.

- [ ] Testy: pętla zwrotna, przerwania, linie, migawka. **Odbiór:** terminal VT52 z EmuTOS i urządzenie `terminal`.

## T3. Port drukarki

Dane to port B układu YM2149, strobe = port A bit 5, zajętość = GPIP0. Podłącz przez wspólne drukarki
([printers.md](../../printers.md)). Wyłączona drukarka nic nie kosztuje.

- [ ] Testy: bajt przechodzi na zboczu strobe; zajętość blokuje. **Odbiór:** wydruk z pulpitu widoczny w podglądzie.

## T4. Dysk twardy ACSI

**[ZE ŹRÓDŁA]** protokół ACSI (6-bajtowe polecenia przez DMA pod `$FF8604/6`, IRQ na GPIP5). Obraz `.img`/`.hd` przez
`IMediaHolder`, polecenia: test gotowości, inquiry, read(6), write(6), read capacity.

- [ ] Testy: odczyt i zapis sektora przez DMA; brak dysku daje timeout, który TOS rozpoznaje; ochrona pliku.
- [ ] **Odbiór:** EmuTOS widzi partycję C:.

## T5. Do osobnej zgody użytkownika

Blitter (profile Mega ST/STE), dźwięk DMA STE, MIDI na porty hosta (wymaga zgody w panelu), dokładność Shiftera i MFP
co do cyklu.
