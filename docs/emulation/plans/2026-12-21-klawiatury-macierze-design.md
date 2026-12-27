# Klawiatura matrycowa — mapa klawiszy PC na maszyny emulowane

## Cel i zakres

Dokument projektowy (nie implementacja). Definiuje docelowe mapy klawiszy PC (`PcKey` → komórka macierzy `(linia, bit)`) dla wszystkich emulowanych komputerów, które posiadają rzeczywistą macierz klawiatury, oraz cytuje źródła (głównie MAME), aby mapowanie można było zweryfikować.

Zakres:
- maszyny ze zdefiniowaną macierzą klawiatury w MAME otrzymują abstrakcję macierzy (`MatrixKeyboardMap` dla ścieżki klawiszy fizycznych PC, `MatrixKeyLayout` dla wpisywania tekstu — ścieżki tekst/paste i fizycznego klawisza rozdzielone),
- maszyny oparte na kodzie skanu/scancode (Atari 800), szesnastkowym kláwiaturze, ASCII szeregowym lub wyłącznie kontrolerze pozostają poza macierzą (nie-macierzowe),
- SC-3000 pozostaje bez macierzy do momentu potwierdzenia wiringu PPI i układu klawiatury ze źródeł sprzętowych/ROM,
- dokumentacja tylko — żadnej zmiany kodu bez potwierdzenia przez użytkownika.

Współrzędne logiczne macierzy to `(linia, bit)`, gdzie `linia` to MAME `PORT_START` (np. `Y0`, `ROW0`, `COL0`, `LINE0`, `KEY0`, `PA0.1`, `K0`, `keyboard.0`), a `bit` to zwracany bit danych. Tabele przedstawione są jako port MAME × bit, co pozwala na bezpośrednią weryfikację. Aktywne nisko (`IP_ACTIVE_LOW`) oznacza bit wciśnięcia = 0; surowe `0x00` (TRS-80 `trs80`) oraz `IP_ACTIVE_HIGH` oznaczają bit wciśnięcia = 1.

## Stan

`Plan. Aktualizacja: 2026-12-21.`

## Opis — zasady i décisions projektowe

Wspólny kierunek:
- `MatrixKeyboardMap(rows, columns, onCellChanged)` mapuje `PcKey` (+ opcjonalnie jeden modyfikator na akord) na komórkę macierzy; waliduje dodatnie wiersze/kolumny; `SetPcKey`, `Map`, `MapChord`, `IsPressed`, `SetKeyByName`, `ReleaseAll`.
- `MatrixKeyLayout` / `MatrixKeyboard` zakładają 8 kolumn i stałe nazwy klawiszy (SHIFT, ESC, UP, DOWN, LEFT, RIGHT); maszyny z opcjonalnymi kolumnami (BBC 16×8, MTX 8×10, SVI 11×8, PET 10×8, CreatiVision 32×8, C128 K0–K2) nie mogą używać `MatrixKeyLayout` bezpośrednio — pozostawia się `MatrixKeyboardMap` plus logika klawiszy dodatkowych specyficzna dla maszyny.
- Kommodory: układy muszą być wywodzone z rozpoznawanego modelu/ROM-u (KERNAL/ROM tables: `PetKeyboard` `PetKeyboardLayout` Commodore/Waterloo/WaterlooApl, `Vic20Keyboard` `_plain`/`_shifted`, `Plus4Keyboard`, `C64Keyboard` współdzielona przez C128), a nie z jednej stałej tabeli US.
- `PORT_CODE` w MAME to domyślne wiązanie hosta, nie zawsze docelowy `PcKey`; w dokumencie podaje się jawne nazwy `PcKey` (np. `PcKey.NumPad7`, `PcKey.OemPlus`, `PcKey.LeftShift`). `UCHAR_MAMEKEY(...)` to wpisy emulacji klawisza hosta `PORT_CHAR`.
- Regula deduplikacji etykiet: pominąć kod/uchar/char hint, gdy jego znormalizowana forma alfanumeryczna jest podciągiem znormalizowanej etykiety bazowej (`_in(base, x)`).

Tabele generowane skryptem `gen_tables.py` parsującym surowe źródła MAME w `kbd-research\mame\` i renderującymi siatkę Markdown `Port | bit 7 … bit 0`; komórki to `PORT_NAME`/`PORT_CODE`/`PORT_CHAR`/`UCHAR_MAMEKEY` z podpowiedziami w `⟨…⟩`; `—` = bit niezdefiniowany. Poniższe markery `<!-- TABLE:klucz -->` zostają zastąpione wygenerowanymi tabelami ze skryptu `all_tables.py`.

### Atom (Acorn)

Źródło: `src/mame/acorn/atom.cpp`, blok `atom` (`Y0..Y11` + `BRK`). Aktywne nisko.
- Macierz docelowa: `MatrixKeyboardMap(10, 6)`, `col = _ppiPortA & 0x0F` (0..9), PB bity aktywne nisko; tylko bity 0–5 na Y0–Y9 używane.
- Potwierdzone błędy w aktualnej mapie: `PcKey.Escape` jest `(5,0)` powinno być `(0,5)`; `PcKey.OemPeriod` jest `(7,3)` (Y7 bit3 = `@`) powinno być `(9,3)` (Y9 bit3 = `.`).
- `Y10` bit6 = CTRL (`LCONTROL`), bit7 = SHIFT (`LSHIFT`); `Y11` bit6 = REPT (`RCONTROL`); `BRK` bit0 = BREAK (`F12`).

<!-- TABLE:atom -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `Y0` | — | — | ESC | Q | G | -/= ⟨MINUS⟩ | 3/# | — |
| `Y1` | — | — | Z | P | F | ,/< ⟨COMMA⟩ | 2/" | — |
| `Y2` | — | — | Y | O | E | ;/+ ⟨COLON⟩ | 1/! | ↕ ⟨UP, ↑, ↓⟩ |
| `Y3` | — | — | X | N | D | :/* ⟨EQUALS⟩ | 0 | ↔ ⟨RIGHT, →, ←⟩ |
| `Y4` | — | — | W | M | C | 9/) | DELETE | LOCK ⟨CAPSLOCK⟩ |
| `Y5` | — | — | V | L | B | 8/( | COPY ⟨TAB⟩ | ↑ ⟨BACKSPACE, ^⟩ |
| `Y6` | — | — | U | K | A | 7/' | RETURN ⟨ENTER⟩ | ] ⟨BACKSLASH⟩ |
| `Y7` | — | — | T | J | @ ⟨OPENBRACE⟩ | 6/& | — | \ ⟨CLOSEBRACE⟩ |
| `Y8` | — | — | S | I | //? ⟨SLASH⟩ | 5/% | — | [ ⟨QUOTE⟩ |
| `Y9` | — | — | R | H | ./> ⟨STOP⟩ | 4/$ | — | SPACE |
| `Y10` | SHIFT ⟨LSHIFT⟩ | CTRL ⟨LCONTROL⟩ | — | — | — | — | — | — |
| `Y11` | — | REPT ⟨RCONTROL⟩ | — | — | — | — | — | — |
| `BRK` | — | — | — | — | — | — | — | BREAK ⟨F12⟩ |


### BBC Micro

Źródło: `src/mame/acorn/bbc_kbd.cpp`, blok `bbc_keyboard` (`COL0..COL15`). Ad-hoc `bool[8,16]` indeksowane `[row,col]`, `col = paOut & 0x0F`, `row = (paOut >> 4) & 0x07` (transponowane względem MAME 16×8, aktywne nisko). `BREAK` bit0 = F12. Warianty: `bbc_keypad`, `bbc_kbd_no`, `ht280_kbd`, `torchb_kbd` i inne — `TryMapKeyName`/`TryMapChar` powinny zmigrować do wspólnej mapy.

<!-- TABLE:bbc -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `COL0` | ESCAPE | TAB | SHIFTLOCK ⟨LALT⟩ | CAPSLOCK | 1/! | F0 ⟨F1⟩ | q/Q | SHIFT ⟨RSHIFT⟩ |
| `COL1` | F1 ⟨F2⟩ | z/Z | s/S | a/A | 2/" | w/W | 3/# | CTRL ⟨LCONTROL⟩ |
| `COL2` | F2 ⟨F3⟩ | SPACE | c/C | x/X | d/D | e/E | 4/$ | — |
| `COL3` | F3 ⟨F4⟩ | v/V | g/G | f/F | r/R | t/T | 5/% | — |
| `COL4` | F5 ⟨F6⟩ | b/B | h/H | y/Y | 6/& | 7/' | F4 ⟨F5⟩ | — |
| `COL5` | F6 ⟨F7⟩ | m/M | n/N | j/J | u/U | i/I | 8/( | — |
| `COL6` | F8 ⟨F9⟩ | ,/< ⟨COMMA⟩ | l/L | k/K | o/O | 9/) | F7 ⟨F8⟩ | — |
| `COL7` | F9 ⟨F10⟩ | ./> ⟨STOP⟩ | ;/+ ⟨COLON⟩ | @ ⟨BACKSLASH⟩ | p/P | 0 | -/= ⟨MINUS⟩ | — |
| `COL8` | \/\| ⟨BACKSLASH2⟩ | //? ⟨SLASH⟩ | ]/} ⟨CLOSEBRACE⟩ | :/* ⟨QUOTE⟩ | [/{ ⟨OPENBRACE⟩ | _ ⟨TILDE⟩ | ^/~ ⟨EQUALS⟩ | — |
| `COL9` | → ⟨RIGHT, →⟩ | COPY ⟨END⟩ | DELETE | RETURN ⟨ENTER⟩ | ↑ ⟨UP, ↑⟩ | ↓ ⟨DOWN, ↓⟩ | ← ⟨LEFT, ←⟩ | — |
| `BREAK` | — | — | — | — | — | — | — | BREAK ⟨F12⟩ |


### Amstrad CPC

Źródło: `src/mame/amstrad/amstrad.cpp`, blok `amstrad_keyboard` (`kbrow.0..9`). Wspólny `MatrixKeyboard` + `CpcKeyboard` (`NamedKeys` 10×8, wiersze joysticka 6/9). Pozostaje jako odniesienie; per-wpisowa polarność (mieszane `IP_ACTIVE_HIGH`/`IP_ACTIVE_LOW`).

<!-- TABLE:cpc -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `kbrow.0` | Keypad . ⟨DEL_PAD⟩ | Keypad Enter ⟨ENTER_PAD⟩ | Keypad 3 ⟨3_PAD⟩ | Keypad 6 ⟨6_PAD⟩ | Keypad 9 ⟨9_PAD⟩ | ↓ ⟨DOWN, ↓⟩ | → ⟨RIGHT, →⟩ | ↑ ⟨UP, ↑⟩ |
| `kbrow.1` | Keypad 0 ⟨0_PAD⟩ | Keypad 2 ⟨2_PAD⟩ | Keypad 1 ⟨1_PAD⟩ | Keypad 5 ⟨5_PAD⟩ | Keypad 8 ⟨8_PAD⟩ | Keypad 7 ⟨7_PAD⟩ | Copy ⟨END⟩ | ← ⟨LEFT, ←⟩ |
| `kbrow.2` | Ctrl ⟨RALT⟩ | \ ⟨RCONTROL, \, `⟩ | Shift ⟨LSHIFT⟩ | Keypad 4 ⟨4_PAD⟩ | ] ⟨BACKSLASH, ], }⟩ | Enter | [ ⟨CLOSEBRACE, [, {⟩ | Clr ⟨BACKSPACE, HOME⟩ |
| `kbrow.3` | ./> ⟨STOP⟩ | //? ⟨SLASH⟩ | :/* ⟨COLON⟩ | ;/+ ⟨QUOTE⟩ | p/P | @/¦ ⟨OPENBRACE⟩ | -/= ⟨MINUS⟩ | ↑ £ ⟨EQUALS, ^, £⟩ |
| `kbrow.4` | ,/< ⟨COMMA⟩ | m/M | k/K | l/L | i/I | o/O | 9/) | 0/_ |
| `kbrow.5` | Space | n/N | j/J | h/H | y/Y | u/U | 7/' | 8/( |
| `kbrow.6` | v/V | b/B | f/F | g/G | t/T | r/R | 5/% | 6/& |
| `kbrow.7` | x/X | c/C | d/D | s/S | w/W | e/E | 3/# | 4/$ |
| `kbrow.8` | z/Z | Caps Lock | a/A | Tab | q/Q | Esc ⟨TILDE⟩ | 2/"/~ | 1/! |
| `kbrow.9` | Del ⟨INSERT⟩ | — | — | — | — | — | — | — |


### Atari 800

Źródło: `src/mame/atari/atari400.cpp`, blok `atari_keyboard` (`keyboard.0..7`, aktywne wysoko) + port `fake` (System Reset, Ctrl, Shift). **Nie jest macierzą** — POKEY keycode/scancode przez `AtariPokey`, `TryMapAscii`. Pozostaje keycode-based; tabela MAME wyłącznie do odniesienia. Warianty `a800xl`, `a1200xl`, `a5200` (tylko keypad).

<!-- TABLE:atari800 -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `keyboard.0` | */^ ⟨BACKSLASH, →⟩ | +/\ ⟨QUOTE, ←⟩ | k/K | — | Break ⟨BACKSPACE, F1⟩ | ;/: ⟨COLON⟩ | j/J | l/L |
| `keyboard.1` | =/\| ⟨CLOSEBRACE, ↓⟩ | -/_ ⟨OPENBRACE, ↑⟩ | i/I | Return ⟨ENTER⟩ | u/U | p/P | — | o/O |
| `keyboard.2` | z/Z | x/X | b/B | — | — | c/C | — | v/V |
| `keyboard.3` | 1/! | 2/" | 5/% | Escape | 6/& | 3/# | — | 4/$ |
| `keyboard.4` | Atari ⟨RCONTROL, F3⟩ | //? ⟨SLASH⟩ | m/M | — | n/N | ./] ⟨STOP⟩ | SPACE | ,/[ ⟨COMMA⟩ |
| `keyboard.5` | q/Q | w/W | t/T | Tab | y/Y | e/E | — | r/R |
| `keyboard.6` | >  Insert ⟨EQUALS, >⟩ | <  Clear ⟨MINUS, F2, <⟩ | 8/@ | BackS  Delete ⟨BACKSLASH2⟩ | 7/' | 0/) | — | 9/( |
| `keyboard.7` | a/A | s/S | g/G | Lowr  Caps ⟨CAPSLOCK⟩ | — | d/D | h/H | f/F |


### Commodore 64

Źródło: `src/mame/commodore/c64.cpp`, blok `c64` (`ROW0..ROW7` + `RESTORE` + `LOCK`), aktywne nisko. `C64Keyboard` (`bool[8,8]`) z tabele znaków współdzieloną przez C128.
- `ROW0`: bit7 CRSR ↑↓, bit6 F5/F6, bit5 F3/F4, bit4 F1/F2, bit3 F7/F8, bit2 CRSR ←→, bit1 Return, bit0 INST DEL.
- `ROW7`: bit7 RUN STOP, bit6 Q, bit5 CBM (LALT), bit4 SPACE, bit3 2, bit2 CTRL (LCONTROL), bit1 ← (TILDE), bit0 1.
- `RESTORE` bit0 (PORT_CODE TAB), `LOCK` bit7 SHIFT LOCK (CAPSLOCK).

<!-- TABLE:c64 -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `ROW0` | CRSR ↑ ↓ ⟨DOWN, ↓, ↑⟩ | F5,F6 ⟨F3⟩ | F3,F4 ⟨F2⟩ | F1,F2 | F7,F8 ⟨F4⟩ | CRSR ← → ⟨RIGHT, →, ←⟩ | Return ⟨ENTER⟩ | INST DEL ⟨BACKSPACE, INSERT⟩ |
| `ROW1` | Shift (Left) ⟨LSHIFT⟩ | E | S | Z | 4/$ | A | W | 3/# |
| `ROW2` | X | T | F | C | 6/& | D | R | 5/% |
| `ROW3` | V | U | H | B | 8/( | G | Y | 7/' |
| `ROW4` | N | O | K | M | 0 | J | I | 9/) |
| `ROW5` | ,/< ⟨COMMA⟩ | @ ⟨OPENBRACE⟩ | :/[ ⟨COLON⟩ | ./> ⟨STOP⟩ | - ⟨EQUALS⟩ | L | P | + ⟨MINUS⟩ |
| `ROW6` | //? ⟨SLASH⟩ | ↑ π ⟨END⟩ | = ⟨BACKSLASH⟩ | Shift (Right) ⟨RSHIFT⟩ | CLR HOME | ;/] ⟨QUOTE⟩ | * ⟨CLOSEBRACE⟩ | PGDN |
| `ROW7` | RUN STOP ⟨ESC⟩ | Q | CBM ⟨LALT⟩ | SPACE | 2/" | CTRL ⟨LCONTROL⟩ | ← ⟨TILDE⟩ | 1/! |
| `RESTORE` | — | — | — | — | — | — | — | RESTORE ⟨TAB⟩ |
| `LOCK` | SHIFT LOCK ⟨CAPSLOCK⟩ | — | — | — | — | — | — | — |


### Commodore 128

Źródło: `src/mame/commodore/c128.cpp`, blok `c128` (`ROW0..ROW7` + `K0`/`K1`/`K2` + `RESTORE`/`LOCK`/`CAPS`/`40_80`), aktywne nisko. `C128ExtendedKey` (24 klawisze K0–K2×8 + wiersz CIA) istnieje, ale nieużywany przez skan — migracja do wspólnej `MatrixKeyboardMap` z klawiszami dodatkowymi specyficznymi dla C128; logika układu C64/C128 pozostaje w `C64Keyboard`/urządzeniu konsoli. Nakładki regionalne: `c128_de/fr/it/se/no/dk/es/ch`.
- `K0`: bit7 1_PAD, bit6 7_PAD, bit5 4_PAD, bit4 2_PAD, bit3 TAB (F6), bit2 5_PAD, bit1 8_PAD, bit0 HELP (F9/PGUP).
- `K1`: bit7 3_PAD, bit6 9_PAD, bit5 6_PAD, bit4 ENTER_PAD, bit3 LINE FEED (F10/PGDN), bit2 MINUS_PAD (PLUS_PAD), bit1 PLUS_PAD (MINUS_PAD), bit0 ESC (F5).
- `K2`: bit7 NO SCROLL (F12), bit6 →, bit5 ←, bit4 ↓, bit3 ↑, bit2 DEL_PAD, bit1 0_PAD, bit0 ALT (F7/LALT).
- `RESTORE` bit0 (PRTSCR), `LOCK` bit7 SHIFT LOCK (CAPSLOCK), `CAPS` bit0 CAPS LOCK (F8), `40_80` bit0 40/80 DISPLAY (F11).

<!-- TABLE:c128 -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `ROW0` | Crsr Down Up ⟨RALT, ↓, ↑⟩ | F5,F6 ⟨F3⟩ | F3,F4 ⟨F2⟩ | F1,F2 | F7,F8 ⟨F4⟩ | Crsr Right Left ⟨RCONTROL, →, ←⟩ | Return ⟨ENTER⟩ | INST DEL ⟨BACKSPACE, INSERT⟩ |
| `ROW1` | Shift (Left) ⟨LSHIFT⟩ | E | S | Z | 4/$ | A | W | 3/# |
| `ROW2` | X | T | F | C | 6/& | D | R | 5/% |
| `ROW3` | V | U | H | B | 8/( | G | Y | 7/' |
| `ROW4` | N | O | K | M | 0 | J | I | 9/) |
| `ROW5` | ,/< ⟨COMMA⟩ | @ ⟨OPENBRACE⟩ | :/[ ⟨COLON⟩ | ./> ⟨STOP⟩ | - ⟨EQUALS⟩ | L | P | + ⟨MINUS⟩ |
| `ROW6` | //? ⟨SLASH⟩ | π ⟨DEL⟩ | = ⟨BACKSLASH⟩ | Shift (Right) ⟨RSHIFT⟩ | CLR HOME ⟨INSERT⟩ | ;/] ⟨QUOTE⟩ | * ⟨CLOSEBRACE⟩ | £ ⟨BACKSLASH2⟩ |
| `ROW7` | RUN STOP ⟨HOME⟩ | Q | CBM ⟨LALT⟩ | SPACE | 2/" | TAB | TILDE | 1/! |
| `K0` | 1_PAD | 7_PAD | 4_PAD | 2_PAD | TAB ⟨F6⟩ | 5_PAD | 8_PAD | HELP ⟨F9, PGUP⟩ |
| `K1` | 3_PAD | 9_PAD | 6_PAD | ENTER_PAD | LINE FEED ⟨F10, PGDN⟩ | MINUS_PAD ⟨PLUS_PAD⟩ | PLUS_PAD ⟨MINUS_PAD⟩ | ESC ⟨F5⟩ |
| `K2` | NO SCROLL ⟨F12⟩ | → ⟨RIGHT, →⟩ | ← ⟨LEFT, ←⟩ | ↓ ⟨DOWN, ↓⟩ | ↑ ⟨UP, ↑⟩ | DEL_PAD | 0_PAD | ALT ⟨F7, LALT⟩ |
| `RESTORE` | — | — | — | — | — | — | — | RESTORE ⟨PRTSCR⟩ |
| `LOCK` | SHIFT LOCK ⟨CAPSLOCK⟩ | — | — | — | — | — | — | — |
| `CAPS` | — | — | — | — | — | — | — | CAPS LOCK ⟨F8⟩ |
| `40_80` | — | — | — | — | — | — | — | 40/80 DISPLAY ⟨F11⟩ |


### Commodore PET

Źródło: `src/mame/commodore/pet.cpp`, bloki `pet` i `petb` (`ROW0..ROW9` + `LOCK`), aktywne nisko. `PetKeyboard` wywodzi pozycje z tabeli KERNAL/EDIT ROM (80 bajtów kodów PETSCII), nie z ręcznie przepisanej macierzy; układ zależny od `PetKeyboardLayout` (Commodore/Waterloo/WaterlooApl). `petb` = układ biznesowy z innymi pozycjami; nakładki `petb_de/fr/se`; `cbm8296d` pełny 10×8 zlokalizowany.
- `LOCK` bit0 SHIFT LOCK (CAPSLOCK).

<!-- TABLE:pet -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `ROW0` | Crsr Right Left ⟨PGDN, →, ←⟩ | Home  Clr Screen | ← ⟨MINUS⟩ | ( ⟨9⟩ | & ⟨7⟩ | % ⟨5⟩ | # ⟨3⟩ | ! ⟨1⟩ |
| `ROW1` | Del  Inst ⟨BACKSPACE, INSERT⟩ | Crsr Down Up ⟨PGUP, ↓, ↑⟩ | — | ) ⟨0⟩ | \ ⟨8⟩ | ' ⟨6⟩ | $ ⟨4⟩ | " ⟨2⟩ |
| `ROW2` | 9 ⟨9_PAD⟩ | 7 ⟨7_PAD⟩ | ↑ Pi ⟨OPENBRACE, ^⟩ | O | U | T | E | Q |
| `ROW3` | / ⟨SLASH_PAD⟩ | 8 ⟨8_PAD⟩ | — | P | I | Y | R | W |
| `ROW4` | 6 ⟨6_PAD⟩ | 4 ⟨4_PAD⟩ | — | L | J | G | D | A |
| `ROW5` | * ⟨ASTERISK⟩ | 5 ⟨5_PAD⟩ | — | : ⟨COLON⟩ | K | H | F | S |
| `ROW6` | 3 ⟨3_PAD⟩ | 1 ⟨1_PAD⟩ | Return ⟨ENTER⟩ | ; ⟨STOP⟩ | M | B | C | Z |
| `ROW7` | + ⟨PLUS_PAD⟩ | 2 ⟨2_PAD⟩ | — | ? ⟨SLASH⟩ | , ⟨COMMA⟩ | N | V | X |
| `ROW8` | - ⟨MINUS_PAD⟩ | 0 ⟨0_PAD⟩ | Shift (Right) ⟨RSHIFT⟩ | > ⟨BACKSLASH⟩ | — | ] ⟨DEL⟩ | @ ⟨TILDE⟩ | Shift (Left) ⟨LSHIFT⟩ |
| `ROW9` | Keypad = ⟨ENTER_PAD, =⟩ | . ⟨DEL_PAD⟩ | — | Stop Run ⟨QUOTE⟩ | < ⟨CLOSEBRACE⟩ | SPACE | [ ⟨EQUALS⟩ | Rvs Off ⟨TAB⟩ |
| `LOCK` | — | — | — | — | — | — | — | SHIFT LOCK ⟨CAPSLOCK⟩ |

<!-- TABLE:petb -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `ROW0` | — | — | Crsr Right Left ⟨PGDN, →, ←⟩ | 8_PAD | -/= ⟨EQUALS⟩ | 8/( | 5/% | 2/" |
| `ROW1` | 9_PAD | — | ↑ ⟨DEL, ^⟩ | 7_PAD | 0_PAD | 7/' | 4/$ | 1/! |
| `ROW2` | 5_PAD | ;/+ ⟨COLON⟩ | k/K | ] ⟨BACKSLASH⟩ | h/H | f/F | s/S | ESC |
| `ROW3` | 6_PAD | @ ⟨QUOTE⟩ | l/L | Return ⟨ENTER⟩ | j/J | g/G | d/D | a/A |
| `ROW4` | Del  Inst ⟨BACKSPACE, INSERT⟩ | p/P | i/I | \ ⟨CLOSEBRACE⟩ | y/Y | r/R | w/W | \t ⟨TAB⟩ |
| `ROW5` | 4_PAD | [ ⟨OPENBRACE⟩ | o/O | Crsr Down Up ⟨PGUP, ↓, ↑⟩ | u/U | t/T | e/E | q/Q |
| `ROW6` | 3_PAD | Shift (Right) ⟨RSHIFT⟩ | — | DEL_PAD | ./> ⟨STOP⟩ | b/B | c/C | Shift (Left) ⟨LSHIFT⟩ |
| `ROW7` | 2_PAD | Repeat ⟨LALT⟩ | — | 0 | ,/< ⟨COMMA⟩ | n/N | v/V | z/Z |
| `ROW8` | 1_PAD | //? ⟨SLASH⟩ | — | Home  Clr Screen | m/M | SPACE | x/X | Rvs Off ⟨LCONTROL⟩ |
| `ROW9` | — | — | :/* ⟨MINUS⟩ | Stop Run ⟨END⟩ | 9/) | 6/& | 3/# | ← ⟨TILDE⟩ |
| `LOCK` | — | — | — | — | — | — | — | SHIFT LOCK ⟨CAPSLOCK⟩ |


### Commodore Plus/4

Źródło: `src/mame/commodore/plus4.cpp`, blok `plus4` (`ROW0..ROW7` + `LOCK`), aktywne nisko. `Plus4Keyboard` wywodzi się z tabel KERNAL. Nakładka `c16` remapuje niektóre klawisze.
- `LOCK` bit7 SHIFT LOCK (CAPSLOCK).

<!-- TABLE:plus4 -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `ROW0` | @ ⟨OPENBRACE, @⟩ | F3,F6 | F2,F5 | F1,F4 | HELP F7 ⟨F4, F8⟩ | CLOSEBRACE | Return ⟨ENTER⟩ | INST DEL ⟨BACKSPACE, INSERT⟩ |
| `ROW1` | Shift (Left & Right) ⟨LSHIFT⟩ | E | S | Z | 4/$ | A | W | 3/# |
| `ROW2` | X | T | F | C | 6/& | D | R | 5/% |
| `ROW3` | V | U | H | B | 8/( | G | Y | 7/' |
| `ROW4` | N | O | K | M | 0  ↑ ⟨^⟩ | J | I | 9/) |
| `ROW5` | ,/< ⟨COMMA⟩ | - ⟨EQUALS⟩ | :/[ ⟨COLON⟩ | ./> ⟨STOP⟩ | ↑ ⟨UP, ↑⟩ | L | P | ↓ ⟨DOWN, ↓⟩ |
| `ROW6` | //? ⟨SLASH⟩ | + ⟨MINUS⟩ | =  Pi  ← ⟨BACKSLASH, =⟩ | ESC | → ⟨RIGHT, →⟩ | ;/] ⟨QUOTE⟩ | * ⟨INSERT⟩ | ← ⟨LEFT, ←⟩ |
| `ROW7` | RUN STOP ⟨HOME⟩ | Q | CBM ⟨LALT⟩ | SPACE | 2/" | Control ⟨TAB⟩ | Home Clear ⟨DEL⟩ | 1/! |
| `LOCK` | SHIFT LOCK ⟨CAPSLOCK⟩ | — | — | — | — | — | — | — |


### Commodore VIC-20

Źródło: `src/mame/commodore/vic20.cpp`, blok `vic20` (`COL0..COL7` + `RESTORE` + `LOCK`), aktywne nisko. `Vic20Keyboard` wywodzi się z KERNAL `_plain`/`_shifted` (8×8); `SetModifier` przez `CbmModifier`; `_held` per (Group, Bit). Nakładki `vic1001`, `vic20s`.
- `LOCK` bit7 SHIFT LOCK (CAPSLOCK).

<!-- TABLE:vic20 -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `COL0` | Del  Inst ⟨BACKSPACE, INSERT⟩ | BACKSLASH2 | + ⟨MINUS⟩ | 9/) | 7/' | 5/% | 3/# | 1/! |
| `COL1` | Return ⟨ENTER⟩ | * ⟨CLOSEBRACE⟩ | P | I | Y | R | W | ← ⟨TILDE⟩ |
| `COL2` | Crsr Right Left ⟨RCONTROL, →, ←⟩ | ;/] ⟨QUOTE⟩ | L | J | G | D | A | TAB |
| `COL3` | Crsr Down Up ⟨RALT, ↓, ↑⟩ | //? ⟨SLASH⟩ | ,/< ⟨COMMA⟩ | N | V | X | Shift (Left) ⟨LSHIFT⟩ | Stop Run ⟨HOME⟩ |
| `COL4` | F1,F2 | Shift (Right) ⟨RSHIFT⟩ | ./> ⟨STOP⟩ | M | B | C | Z | SPACE |
| `COL5` | F3,F4 ⟨F2⟩ | = ⟨BACKSLASH⟩ | :/[ ⟨COLON⟩ | K | H | F | S | CBM ⟨LCONTROL⟩ |
| `COL6` | F5,F6 ⟨F3⟩ | ↑  Pi ⟨DEL⟩ | @ ⟨OPENBRACE⟩ | O | U | T | E | Q |
| `COL7` | F7,F8 ⟨F4⟩ | Home  Clr ⟨INSERT⟩ | - ⟨EQUALS⟩ | 0 | 8/( | 6/& | 4/$ | 2/" |
| `RESTORE` | — | — | — | — | — | — | — | RESTORE ⟨PRTSCR⟩ |
| `LOCK` | SHIFT LOCK ⟨CAPSLOCK⟩ | — | — | — | — | — | — | — |


### Memotech MTX

Źródło: `src/mame/memotech/mtx.cpp`, blok `mtx512` (`ROW0..ROW7` + `RESET`), aktywne nisko. `MtxBus.cs` już `MatrixKeyboardMap(8, 10)`; wybór wiersza port `0x05`, kolumny 0–7 na `0x05`, 8–9 na `0x06`.
- Potrzebna weryfikacja: mapa F-tek na kolumnie 9 (kolumna 9 to dodatki keypad!), CapsLock/keypad, krzyż akceleratorów.
- `RESET`: bit1 RALT „Reset”, bit0 LALT „Reset”.

<!-- TABLE:mtx -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `ROW0` | Keypad 7 PAGE ⟨7_PAD, PGDN⟩ | \/\| ⟨TILDE⟩ | -/= ⟨MINUS⟩ | 9/) | 7/' | 5/% | 3/# | 1/! |
| `ROW1` | Keypad 8 EOL ⟨8_PAD, END⟩ | ^/~ ⟨EQUALS⟩ | 0 | 8/( | 6/& | 4/$ | 2/" | ESC |
| `ROW2` | Keypad 5 ⟨5_PAD, ↑⟩ | [/{ ⟨CLOSEBRACE⟩ | p/P | i/I | y/Y | r/R | w/W | LCONTROL |
| `ROW3` | Keypad 1 ⟨1_PAD, ←⟩ | Line Feed ⟨PRTSCR⟩ | @/` ⟨OPENBRACE⟩ | o/O | u/U | t/T | e/E | q/Q |
| `ROW4` | Keypad 3 ⟨3_PAD, →⟩ | ]/} ⟨BACKSLASH2⟩ | ;/+ ⟨COLON⟩ | k/K | h/H | f/F | s/S | Alpha Lock ⟨CAPSLOCK⟩ |
| `ROW5` | Keypad 2 HOME ⟨2_PAD⟩ | ENTER | :/* ⟨QUOTE⟩ | l/L | j/J | g/G | d/D | a/A |
| `ROW6` | Keypad . ⟨DEL_PAD, ↓⟩ | RSHIFT | //? ⟨SLASH⟩ | ,/< ⟨COMMA⟩ | n/N | v/V | x/X | LSHIFT |
| `ROW7` | Keypad ENT CLS ⟨ENTER_PAD⟩ | Keypad 0 INS ⟨0_PAD, INSERT⟩ | _ ⟨EQUALS⟩ | ./> ⟨STOP⟩ | m/M | b/B | c/C | z/Z |
| `RESET` | — | — | — | — | — | — | Reset ⟨RALT⟩ | Reset ⟨LALT⟩ |

### MSX

Źródło: `src/mame/msx/msx_keyboard.cpp`, blok `msx` (`KEY0..KEY8` używane), aktywne nisko. Wspólny `MsxKeyboard(MatrixKeyLayout)` 11×8. Nakładki regionalne `msxde/fr/jp/kr/ru/sp/uk`, keypady `bruc100/cf3000/expert10/11/fs4000/hotbit/mlfx1/msx2_keypad`. Pozostaje jako odniesienie. Źródło wiki: https://www.msx.org/wiki/Keyboard (HTTP 200).

<!-- TABLE:msx -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `KEY0` | 7/& | 6/^ | 5/% | 4/$ | 3/# | 2/@ | 1/! | 0/) |
| `KEY1` | ;/: ⟨COLON⟩ | ]/} ⟨CLOSEBRACE⟩ | [/{ ⟨OPENBRACE⟩ | \/\| ⟨BACKSLASH2⟩ | =/+ ⟨EQUALS⟩ | -/_ ⟨MINUS⟩ | 9/( | 8/* |
| `KEY2` | b/B | a/A | Dead Key ⟨TILDE⟩ | //? ⟨SLASH⟩ | ./> ⟨STOP⟩ | ,/< ⟨COMMA⟩ | `/~ ⟨BACKSLASH⟩ | '/" ⟨QUOTE⟩ |
| `KEY3` | j/J | i/I | h/H | g/G | f/F | e/E | d/D | c/C |
| `KEY4` | r/R | q/Q | p/P | o/O | n/N | m/M | l/L | k/K |
| `KEY5` | z/Z | y/Y | x/X | w/W | v/V | u/U | t/T | s/S |
| `KEY6` | F3  F8 | F2  F7 | F1  F6 | CODE ⟨PGDN, F7⟩ | CAPS ⟨CAPSLOCK⟩ | GRAPH ⟨PGUP, F6⟩ | LCONTROL | LSHIFT |
| `KEY7` | ENTER | SELECT ⟨END, F9⟩ | BACKSPACE | STOP ⟨RCONTROL, F8⟩ | \t ⟨TAB⟩ | ESC | F5  F10 | F4  F9 |
| `KEY8` | → ⟨RIGHT, →⟩ | ↓ ⟨DOWN, ↓⟩ | ↑ ⟨UP, ↑⟩ | ← ⟨LEFT, ←⟩ | DEL | INSERT | HOME | SPACE |


### Sega SC-3000

Źródło: `src/mame/sega/sg1000.cpp`, blok `sc3000` (tylko `NMI` bit0 Reset F10). **Zablokowane** — brak potwierdzonego wiringu PPI i układu klawiatury ze źródeł sprzętowych/ROM; nie ma macierzy do zaprojektowania.

<!-- TABLE:sc3000 -->

| Port (MAME) | bit 0 |
|---|---|
| `NMI` | Reset ⟨F10⟩ |


### Sinclair QL

Źródło: `src/mame/sinclair/ql.cpp`, blok `ql` (`Y0..Y7`), **wszystkie klucze `IP_ACTIVE_HIGH`** (potwierdzone). `QlKeyboardMap.cs` 8×8, tabele shiftu US/UK, duplikat `OemComma`/`Oem102 => (7, 0x80)` (MAME Y7 bit7 COMMA ,/<). Nakładki regionalne `ql_es/de/it` (oraz `ql_fr/se/dk` puste w kompaktowym wyjściu).
- Migracja do wspólnej mapy z nakładkami regionalnymi.

<!-- TABLE:ql -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `Y0` | 7/& | 4/$ | F5 | F3 | F2 | 5/% | F1 | F4 |
| `Y1` | ↓ ⟨DOWN, ↓⟩ | SPACE | \/\| ⟨BACKSLASH⟩ | → ⟨RIGHT, →⟩ | ESC  @ ⟨@⟩ | ↑ ⟨UP, ↑⟩ | ← ⟨LEFT, ←⟩ | ENTER |
| `Y2` | '/" ⟨QUOTE⟩ | m/M | £/~ ⟨TILDE⟩ | b/B | c/C | ./> ⟨STOP⟩ | z/Z | ]/} ⟨CLOSEBRACE⟩ |
| `Y3` | ;/: ⟨COLON⟩ | g/G | =/+ ⟨EQUALS⟩ | f/F | s/S | k/K | CAPS LOCK | [/{ ⟨OPENBRACE⟩ |
| `Y4` | j/J | d/D | p/P | a/A | 1/! | h/H | 3/# | l/L |
| `Y5` | o/O | y/Y | -/_ ⟨MINUS⟩ | r/R | TABULATE | i/I | w/W | 9/( |
| `Y6` | u/U | t/T | 0/) | e/E | q/Q | 6/^ | 2/@ | 8/* |
| `Y7` | ,/< ⟨COMMA⟩ | n/N | //? ⟨SLASH⟩ | v/V | x/X | ALT ⟨LALT⟩ | CTRL ⟨LCONTROL⟩ | SHIFT ⟨LSHIFT⟩ |


### ZX Spectrum

Źródło: `src/mame/sinclair/spectrum.cpp`, blok `spectrum` (`LINE0..LINE7` + `NMI`), aktywne nisko. `ZxKeyboard.cs` 8×8, `CapsShiftRow=0/CapsShiftCol=0`, `SymbolShiftRow=7/SymbolShiftCol=1`, hold/release 142_000/355_000 T-states. `NMI` bit0 = F12. Powinno używać wspólnej mapy z tabelami per-model.

<!-- TABLE:spectrum -->

| Port (MAME) | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|
| `LINE0` | v    V    /      LLIST    FLASH  CLS ⟨/⟩ | c    C    ?      LPRINT   PAPER  CONT ⟨?⟩ | x    X    £      EXP      INK    CLEAR ⟨£⟩ | z    Z    :      LN       BEEP   COPY ⟨:⟩ | CAPS SHIFT ⟨LSHIFT⟩ |
| `LINE1` | g    G    THEN   ABS       }     GOTO ⟨}⟩ | f    F    TO     SGN       {     FOR ⟨{⟩ | d    D    STEP   DATA      \     DIM ⟨\⟩ | s    S    NOT    RESTORE   \|     SAVE ⟨\|⟩ | a    A    STOP   READ      ~     NEW ⟨~⟩ |
| `LINE2` | t    T    >      RND      MERGE    RAND ⟨>⟩ | r    R    <      INT      VERIFY   RUN ⟨<⟩ | e    E    >=     TAN      ATN      REM | w    W    <>     COS      ACS      DRAW | q    Q    <=     SIN      ASN      PLOT |
| `LINE3` | 5   Left       %    CYAN     CLOSE# ⟨←, %⟩ | 4   INV VID    $    GREEN    OPEN# ⟨$⟩ | 3   TRUE VID   #    MAGENTA  LINE ⟨#⟩ | 2   CAPS LOCK  @    RED      FN ⟨@⟩ | 1   EDIT       !    BLUE     DEF FN ⟨!⟩ |
| `LINE4` | 6   Down       &    YELLOW   MOVE ⟨↓, &⟩ | 7   Up         '    WHITE    ERASE ⟨↑, '⟩ | 8   Right      (             CAT ⟨→, (⟩ | 9   GRAPH      )             POINT ⟨)⟩ | 0   DEL        _    BLACK    FORMAT ⟨_⟩ |
| `LINE5` | y    Y    AND    STR$     [      RETURN ⟨[⟩ | u    U    OR     CHR$     ]      IF ⟨]⟩ | i    I    AT     CODE     IN     INPUT | o    O    ;      PEEK     OUT    POKE ⟨;⟩ | p    P    "      TAB      (c)    PRINT ⟨"⟩ |
| `LINE6` | h    H    ^      SQR      CIRCLE   GOSUB ⟨^⟩ | j    J    -      VAL      VAL$     LOAD ⟨-⟩ | k    K    +      LEN      SCREEN$  LIST ⟨+⟩ | l    L    =      USR      ATTR     LET ⟨=⟩ | ENTER |
| `LINE7` | b    B    *      BIN      BRIGHT   BORDER ⟨*⟩ | n    N    ,      INKEY$   OVER     NEXT ⟨,⟩ | m    M    .      PI       INVERSE  PAUSE ⟨.⟩ | SYMBOL SHIFT ⟨RSHIFT⟩ | SPACE |
| `NMI` | — | — | — | — | NMI ⟨F12⟩ |


### ZX80 / ZX81

Źródło: `src/mame/sinclair/zx.cpp`, bloki `zx80` i `zx81` (`ROW0..7`, bity 0–4 używane, górne nieużywane), aktywne nisko. `Zx80KeyboardMap.cs`/`Zx81KeyboardMap.cs` 8×8 z osobnymi klasami `Zx80Keyboard`/`Zx81Keyboard`; warianty `pc8300`, `pow3000`; ZX81 ma rozszerzone shifted/keyword legends.

<!-- TABLE:zx80 -->

| Port (MAME) | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|
| `ROW0` | V  /  GOSUB ⟨/⟩ | C  ?  CLS ⟨?⟩ | X  ;  CLEAR ⟨;⟩ | Z  : ⟨:⟩ | SHIFT ⟨LSHIFT⟩ |
| `ROW1` | G  🮎   GOTO | F  ▗   FOR | D  ▖   DIM | S  ▞   STOP | A  ▒   LIST |
| `ROW2` | T  🮏   CONT | R  ▝   RUN | E  ▘   SAVE | W  ▄   LOAD | Q  ▌   NEW |
| `ROW3` | 5 Left ⟨←⟩ | 4 TO | 3 THEN | 2 AND | 1 NOT |
| `ROW4` | 6 Down ⟨↓⟩ | 7 Up ⟨↑⟩ | 8 Right ⟨→⟩ | 9 HOME | 0 RUBOUT |
| `ROW5` | Y  "  REM ⟨"⟩ | U  $  IF ⟨$⟩ | I  (  INPUT ⟨(⟩ | O  )  PRINT ⟨)⟩ | P * ⟨*⟩ |
| `ROW6` | H  ** POKE | J  -  RAND ⟨-⟩ | K  +  LET ⟨+⟩ | L = ⟨=⟩ | NEWLINE EDIT ⟨ENTER⟩ |
| `ROW7` | B  OR RET | N  <  NEXT ⟨<⟩ | M  > ⟨>⟩ | .  , ⟨STOP, ., ,⟩ | SPACE  £  BREAK ⟨£⟩ |

<!-- TABLE:zx81 -->

| Port (MAME) | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|
| `ROW0` | V  /  CLS ⟨/⟩ | C  ?  CONT   AT ⟨?⟩ | X  ;  CLEAR  EXP ⟨;⟩ | Z  :  COPY   LN ⟨:⟩ | Shift ⟨LSHIFT⟩ |
| `ROW1` | G  LLIST   GOTO  ABS | F  FAST    FOR   SGN | D  SLOW    DIM   ARCTAN | S  LPRINT  SAVE  ARCCOS | A  STOP    NEW   ARCSIN |
| `ROW2` | T  <>     RAND    RND | R  <=     RUN     INT | E  STEP   REM     TAN | W  OR     UNPLOT  COS | Q  ""   PLOT    SIN |
| `ROW3` | 5  Left ⟨←⟩ | 4  TO | 3  THEN | 2  AND | 1  Edit |
| `ROW4` | 6  Down ⟨↓⟩ | 7  Up ⟨↑⟩ | 8  Right ⟨→⟩ | 9  Graphics | 0  Rubout |
| `ROW5` | Y  >=   RETURN  STR$ | U  $    IF      CHR$ ⟨$⟩ | I  (    INPUT   CODE ⟨(⟩ | O  )    POKE    PEEK ⟨)⟩ | P  "   PRINT   TAB ⟨"⟩ |
| `ROW6` | H  **   GOSUB  SQR | J  -    LOAD   VAL ⟨-⟩ | K  +    LIST   LEN ⟨+⟩ | L  =    LET    USR ⟨=⟩ | New Line  Function ⟨ENTER⟩ |
| `ROW7` | B  *  SCROLL  INKEY$ ⟨*⟩ | N  <  NEXT    NOT ⟨<⟩ | M  >  PAUSE   π ⟨>⟩ | .  , ⟨STOP, ., ,⟩ | Space  £ ⟨£⟩ |


### Sord M5

Źródło: `src/mame/sord/m5.cpp`, blok `m5` (`Y0..Y6` + `RESET`), **aktywne wysoko**. `SordM5Bus.cs` już `MatrixKeyboardMap(7, 8)`; wymaga weryfikacji aktualnej mapy/metody budowy (np. LAlt i F1 ambas `(0,1)`).
- `RESET` bit7 = ESC „Reset”.

<!-- TABLE:m5 -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `Y0` | ENTER | SPACE | — | — | RSHIFT | LSHIFT | Func ⟨TAB, F1⟩ | Ctrl ⟨LCONTROL⟩ |
| `Y1` | 8/( | 7/' | 6/& | 5/% | 4/$ | 3/# | 2/" | 1/! |
| `Y2` | i/I | u/U | y/Y | t/T | r/R | e/E | w/W | q/Q |
| `Y3` | k/K | j/J | h/H | g/G | f/F | d/D | s/S | a/A |
| `Y4` | ,/< ⟨COMMA⟩ | m/M | n/N | b/B | v/V | c/C | x/X | z/Z |
| `Y5` | \/\| ⟨BACKSPACE⟩ | _  Triangle ⟨TILDE, _⟩ | //? ⟨SLASH, ↓⟩ | ./> ⟨STOP⟩ | ^/~ ⟨EQUALS⟩ | -/= ⟨MINUS⟩ | 0 | 9/) |
| `Y6` | ]/} ⟨BACKSLASH⟩ | :/* ⟨QUOTE, →⟩ | ;/+ ⟨COLON, ←⟩ | l/L | [/{ ⟨CLOSEBRACE⟩ | @/` ⟨OPENBRACE, ↑⟩ | p/P | o/O |
| `RESET` | Reset ⟨ESC⟩ | — | — | — | — | — | — | — |


### Spectravideo SVI-318/328

Źródło: `src/mame/svi/svi318.cpp`, blok `svi318` (`KEY.0..KEY.8`, 11 wierszy; KEY9–15 nieużywane/0xff), aktywne nisko. `SviBus.cs` już `MatrixKeyboardMap(11, 8)` + `SetKey(string, bool)`/`TypeText`. Wariant keypad `svi328` nierozwiązane (`?` wpisy); nakładki `svi728_keypad/728/728sp/738dk/738sw`. Aktualna mapa wymaga cross-checku (np. `Map(PcKey.Space, 8, 0)`, shifts na `(6,0)`).

<!-- TABLE:svi -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `KEY.0` | 7/& | 6/^ | 5/% | 4/$ | 3/# | 2/@ | 1/! | 0/) |
| `KEY.1` | //? ⟨SLASH⟩ | ./> ⟨STOP⟩ | =/+ ⟨EQUALS⟩ | ,/< ⟨COMMA⟩ | '/" ⟨QUOTE⟩ | :/; ⟨COLON⟩ | 9/( | 8/* |
| `KEY.2` | g/G | f/F | e/E | d/D | c/C | b/B | a/A | -/_ ⟨MINUS⟩ |
| `KEY.3` | o/O | n/N | m/M | l/L | k/K | j/J | i/I | h/H |
| `KEY.4` | w/W | v/V | u/U | t/T | s/S | r/R | q/Q | p/P |
| `KEY.5` | ↑ ⟨UP, ↑⟩ | BACKSPACE | ]/} ⟨CLOSEBRACE⟩ | \/~ ⟨BACKSLASH⟩ | [/{ ⟨OPENBRACE⟩ | z/Z | y/Y | x/X |
| `KEY.6` | ← ⟨LEFT, ←⟩ | ENTER | Stop ⟨END⟩ | ESC | Right Grph ⟨RALT, PGDN⟩ | Left Grph ⟨LALT, PGUP⟩ | Ctrl ⟨LCONTROL⟩ | LSHIFT |
| `KEY.7` | ↓ ⟨DOWN, ↓⟩ | Ins  Paste ⟨INSERT⟩ | CLS/HM  Copy ⟨HOME⟩ | F5,F10 | F4,F9 | F3,F8 | F2,F7 | F1,F6 |
| `KEY.8` | → ⟨RIGHT, →⟩ | — | Print ⟨PRTSCR⟩ | Select ⟨PAUSE, F11⟩ | Caps Lock | Del  Cut | \t ⟨TAB⟩ | SPACE |

### Oric-1/Atmos

Źródło: `src/mame/tangerine/oric.cpp`, blok `oric` (`ROW0..ROW7` + `NMI`), aktywne nisko. Ad-hoc `bool[8,8] _keyMatrix[row,col]`, `TryMapKeyName`/`TryMapChar`; `row = Via.PortBOutput & 0x07` (tylko 3 bity wybierają wiersz) — orientację należy zweryfikować/przetransponować. Wariant `orica` dodaje 0x10 LALT „Funct”; `prav8d` zlokalizowany (CAPSLOCK/BACKSPACE remapy). `NMI` bit0 = F2 (aktywne wysoko).
- Migracja do wspólnej mapy.

<!-- TABLE:oric -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `ROW0` | 3/# | x/X | 1/! | — | v/V | 5/% | n/N | 7/& |
| `ROW1` | d/D | q/Q | TAB | — | f/F | r/R | t/T | j/J |
| `ROW2` | c/C | 2/@ | z/Z | LCONTROL | 4/$ | b/B | 6/^ | m/M |
| `ROW3` | '/" ⟨QUOTE⟩ | \/\| ⟨BACKSLASH⟩ | — | — | - ⟨MINUS⟩ | ;/: ⟨COLON⟩ | 9/( | k/K |
| `ROW4` | → ⟨RIGHT, →⟩ | ↓ ⟨DOWN, ↓⟩ | ← ⟨LEFT, ←⟩ | LSHIFT | ↑ ⟨UP, ↑⟩ | ./> ⟨STOP⟩ | ,/< ⟨COMMA⟩ | SPACE |
| `ROW5` | [/{ ⟨OPENBRACE⟩ | ]/} ⟨CLOSEBRACE⟩ | Del ⟨BACKSPACE⟩ | — | p/P | o/O | i/I | u/U |
| `ROW6` | w/W | s/S | a/A | — | e/E | g/G | h/H | y/Y |
| `ROW7` | =/+ ⟨EQUALS⟩ | — | Return ⟨ENTER⟩ | RSHIFT | //? ⟨SLASH⟩ | 0/) | l/L | 8/* |
| `NMI` | — | — | — | — | — | — | — | NMI ⟨F2⟩ |


### Tatung Einstein

Źródło: `src/mame/tatung/einstein.cpp`, bloki `keyboard` (`LINE0..LINE7`) + `EXTRA`, aktywne nisko (mieszane). `EXTRA` bit5 GRPH (F8), bit6 CONTROL (LCONTROL), bit7 SHIFT (LSHIFT); `0x1f` nieużywane. `einst256` dodaje 0x10 CAPSLOCK „ALPHA LOCK”. Ad-hoc `_keyMatrix[8,8]` + `_keyboardModifiers`; komentarz w kodzie mówi, że MAME LINE0–LINE7 zwraca bit = wiersz, wybrana linia = kolumna (`_keyMatrix[bit, line]` — transponowane względem konwencji dokumentu; zweryfikować).

<!-- TABLE:einstein -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `LINE0` | ESC | SPACE | ENTER | CAPS LOCK | F7 ⟨F8⟩ | F0 ⟨F1⟩ | — | BREAK ⟨LALT⟩ |
| `LINE1` | 0/@ | BACKSLASH | DOWN ⟨↓⟩ | - ⟨MINUS⟩ | LEFT ⟨←⟩ | P | O | I |
| `LINE2` | F5 ⟨F6⟩ | 9/) | TAB | RIGHT ⟨→⟩ | :/* ⟨QUOTE⟩ | ;/+ ⟨COLON⟩ | L | K |
| `LINE3` | F4 ⟨F5⟩ | UP ⟨↑⟩ | =/- ⟨EQUALS⟩ | DELETE ⟨BACKSPACE⟩ | 8/( | //? ⟨SLASH⟩ | ./> ⟨STOP⟩ | ,/< ⟨COMMA⟩ |
| `LINE4` | F3 ⟨F4⟩ | 1/! | 2/" | 3/# | 4/$ | 5/% | 6/& | 7/' |
| `LINE5` | F2 ⟨F3⟩ | Q | W | E | R | T | Y | U |
| `LINE6` | F1 ⟨F2⟩ | A | S | D | F | G | H | J |
| `LINE7` | F6 ⟨F7⟩ | Z | X | C | V | B | N | M |
| `EXTRA` | SHIFT ⟨LSHIFT⟩ | CONTROL ⟨LCONTROL⟩ | GRPH ⟨F8⟩ | — | — | — | — | — |


### TRS-80 Color Computer / Dragon 32

Źródło: `src/mame/trs/coco12.cpp`, blok `coco_keyboard` (wiersze 0–6, bity 0–7, aktywne nisko); `src/mame/trs/dragon.cpp`, blok `dragon_keyboard` (wiersze 0–6). `CoCoKeyboardMapper.cs` już używa `MatrixKeyboardMap(7, 8)` z `MapDirect`/`MapChord*` helpers.
- Wiersz 6: bit0 ENTER, bit1 HOME/CLEAR, bit2 END/BREAK, bit7 LSHIFT.
- Warianty `deluxecoco` (row6 remapy LALT/LCONTROL/F1/F2), `cp400c2_keyboard` (row6 bity 3–7 LCONTROL/LALT/RALT/BACKSLASH/LSHIFT).
- Weryfikacja aktualnej mapy `CoCoKeyboardMapper` względem tabeli MAME.

<!-- TABLE:coco -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `row0` | g/G | f/F | e/E | d/D | c/C | b/B | a/A | @ ⟨OPENBRACE⟩ |
| `row1` | o/O | n/N | m/M | l/L | k/K | j/J | i/I | h/H |
| `row2` | w/W | v/V | u/U | t/T | s/S | r/R | q/Q | p/P |
| `row3` | SPACE | RIGHT ⟨→⟩ | LEFT ⟨←⟩ | DOWN ⟨↓⟩ | UP ⟨↑⟩ | z/Z | y/Y | x/X |
| `row4` | 7/'/^ | 6/& | 5/% | 4/$ | 3/#/~ | 2/" | 1/!/\| | 0 |
| `row5` | //?/\ ⟨SLASH⟩ | ./>/} ⟨STOP⟩ | -/=/_ ⟨EQUALS⟩ | ,/</{ ⟨COMMA⟩ | ;/+ ⟨COLON⟩ | :/* ⟨MINUS⟩ | 9/)/] | 8/(/[ |
| `row6` | SHIFT ⟨LSHIFT⟩ | — | — | — | — | BREAK ⟨END⟩ | CLEAR ⟨HOME⟩ | ENTER |

<!-- TABLE:dragon -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `row0` | 7/' | 6/& | 5/% | 4/$ | 3/# | 2/" | 1/! | 0 |
| `row1` | //? ⟨SLASH⟩ | ./> ⟨STOP⟩ | -/= ⟨EQUALS⟩ | ,/< ⟨COMMA⟩ | ;/+ ⟨COLON⟩ | :/* ⟨MINUS⟩ | 9/) | 8/( |
| `row2` | G | F | E | D | C | B | A | @ ⟨OPENBRACE⟩ |
| `row3` | O | N | M | L | K | J | I | H |
| `row4` | W | V | U | T | S | R | Q | P |
| `row5` | SPACE | → ⟨RIGHT, →, ]⟩ | ← ⟨LEFT, ←⟩ | ↓ ⟨DOWN, ↓, [⟩ | ↑ ⟨UP, ↑⟩ | Z | Y | X |
| `row6` | SHIFT ⟨LSHIFT⟩ | — | — | — | — | BREAK ⟨END⟩ | CLEAR ⟨HOME⟩ | ENTER |


### TRS-80 Model I/III/4

Źródło: `src/mame/trs/trs80.cpp`, blok `trs80` (`LINE0..LINE7`), **surowe `0x00`** → wciśnięty bit = 1 (aktywne wysoko w interpretacji projektu: `Trs80Keyboard.SetKey` ustawia bit 1 przy wciśnięciu). Pamięciowo mapowane `$3800–$3BFF`, 8×8 macierz `_rows[8]`, `ShiftRow = 7`; `RESET` bit0 = DEL „Reset” (nie w `_rows`). Brak obecnie `MatrixKeyboardMap` opartym na PC-key → dodać.

<!-- TABLE:trs80 -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `LINE0` | G | F | E | D | C | B | A | @ ⟨OPENBRACE, @⟩ |
| `LINE1` | O | N | M | L | K | J | I | H |
| `LINE2` | W | V | U | T | S | R | Q | P |
| `LINE3` | _ ⟨F5, _⟩ | → ⟨F4⟩ | ← ⟨F3⟩ | ↓ ⟨F2⟩ | ↑ ⟨F1⟩ | Z | Y | X |
| `LINE4` | 7 ⟨'⟩ | 6 ⟨&⟩ | 5 ⟨%⟩ | 4 ⟨$⟩ | 3 ⟨#⟩ | 2 ⟨"⟩ | 1 ⟨!⟩ | 0 |
| `LINE5` | / ? ⟨SLASH, /, ?⟩ | . > ⟨STOP, ., >⟩ | - = ⟨EQUALS, -, =⟩ | , < ⟨COMMA, ,, <⟩ | ; + ⟨COLON, ;, +⟩ | : * ⟨MINUS, :, *⟩ | 9 ⟨)⟩ | 8 ⟨(⟩ |
| `LINE6` | Space | Right ⟨→⟩ | Left ⟨←⟩ | Down ⟨↓⟩ | ↑ ⟨UP, ↑⟩ | Break ⟨END, F9⟩ | Clear ⟨HOME, F8⟩ | Enter |
| `LINE7` | — | — | — | — | — | — | — | Left Shift ⟨LSHIFT⟩ |


### CreatiVision / Laser Video / Salora Manager

Źródło: `src/mame/vtech/crvision.cpp`, blok `crvision` (`PA0.0..PA3.7`, aktywne nisko; klawisze na PA1.x i PA3.x + PA0/PA2 kontroler/keypad) + blok `manager` (`Y.0..Y.7`, 8×8, inny układ m.in. umlauty Ä/Ö/Å) + `JOY.0..3` + `NMI` bit0 Reset F10. `CreatiVisionBus.cs` już `MatrixKeyboardMap(32, 8)` z PA0–PA3, bez wariantu `manager`. Powiązany plan: `docs/emulation/plans/peripheral-gaps/creativision-klawiatura.md` (wybór banków PA0–PA3, wariant manager, otwarte punkty).

<!-- TABLE:crvision -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 |
|---|---|---|---|---|---|---|---|
| `PA0.2` | — | — | — | — | 1 | — | — |
| `PA0.7` | P1 Button 2 / CNT'L ⟨LCONTROL⟩ | — | — | — | — | — | — |
| `PA1.0` | — | D | S | A | ← ⟨BACKSPACE⟩ | G | F |
| `PA1.1` | — | V | C | X | Z | B | — |
| `PA1.2` | — | T | R | E | W | — | — |
| `PA1.3` | — | 5/% | 4/$ | Q | — | — | — |
| `PA1.4` | — | 6/& | 2/" | — | — | — | — |
| `PA1.5` | — | 3/# | — | — | — | — | — |
| `PA1.7` | P1 Button 1 / SHIFT ⟨LSHIFT⟩ | — | — | — | — | — | — |
| `PA2.2` | — | — | — | — | SPACE | — | — |
| `PA2.7` | P2 Button 2 / → ⟨TAB⟩ | — | — | — | — | — | — |
| `PA3.0` | — | I | O | P | RET'N ⟨ENTER⟩ | Y | U |
| `PA3.1` | — | 8/( | 9/) | 0/@ | :/* ⟨OPENBRACE⟩ | 7/' | — |
| `PA3.2` | — | H | J | K | L | — | — |
| `PA3.3` | — | M | ,/< ⟨COMMA⟩ | ;/+ ⟨CLOSEBRACE⟩ | — | — | — |
| `PA3.4` | — | N | //? ⟨SLASH⟩ | — | — | — | — |
| `PA3.5` | — | ./> ⟨STOP⟩ | — | — | — | — | — |
| `PA3.7` | P2 Button 1 / - = ⟨MINUS, -, =⟩ | — | — | — | — | — | — |

<!-- TABLE:crvision_manager -->

| Port (MAME) | bit 7 | bit 6 | bit 5 | bit 4 | bit 3 | bit 2 | bit 1 | bit 0 |
|---|---|---|---|---|---|---|---|---|
| `Y.0` | X/x | S/s | E/e | 3/-/# | RETURN ⟨ENTER⟩ | ./> ⟨STOP⟩ | — | — |
| `Y.1` | Z/z | A/a | W/w | 2/"/@ | ;/+ ⟨EQUALS⟩ | Ä  ä ⟨QUOTE, ←, Ä, ä⟩ | — | — |
| `Y.2` | SHIFT ⟨LSHIFT⟩ | CTRL ⟨LCONTROL⟩ | Q/q | 1/! | Å  å ⟨BACKSLASH, →, Å, å⟩ | //? ⟨SLASH⟩ | — | — |
| `Y.3` | C/c | D/d | R/r | 4/$ | :/* ⟨MINUS⟩ | Ö  ö ⟨COLON, ↓, Ö, ö⟩ | — | — |
| `Y.4` | V/v | F/f | T/t | 5/% | P/p | ,/< ⟨COMMA⟩ | — | — |
| `Y.5` | B/b | G/g | Y/y | 6/& | 0/= | L/l ⟨↑⟩ | — | — |
| `Y.6` | N/n | H/h | U/u | 7/' | 9/) | K/k | S/s | — |
| `Y.7` | M/m | J/j | I/i | 8/( | O/o | SPACE | — | X/x |

## Zasady mapowania klawiszy PC (celowe)

Dla każdej maszyny z macierzą należy ustalić jawne mapowania `PcKey` (nie polegając wyłącznie na `PORT_CODE` MAME):
- litery A–Z, cyfry 0–9 — bezpośrednio z tabeli MAME (`PORT_CODE` odpowiadającego klawisza),
- modyfikatory: `LeftShift`/`RightShift`, `LeftCtrl`/`RightCtrl`, `LeftAlt`/`RightAlt`, `LeftMeta` (C= / Amiga),
- Enter, Escape, Tab, Backspace, Delete, Insert, Home, End, PageUp, PageDown, strzałki, Spacja,
- OEM: `OemMinus/OemPlus`, `OemOpenBrackets/OemCloseBrackets/OemPipe`, `OemSemicolon/OemQuotes`, `OemComma/OemPeriod/OemQuestion`, `OemTilde`,
- NumPad: `NumPad0..NumPad9`, `Enter_Pad`, `Plus_PAD/Minus_PAD`, `Del_PAD`, `Decimal_PAD` (C128),
- funkcje F1–F12, CapsLock, Pause/Break, NMI/Reset (F10/F12),
- klawisze specjalne Commodore: CBM (LALT), RUN STOP (ESC), RESTORE, LOCK/CAPS, 40/80,
- akordy z jednym modyfikatorem przez `MatrixKeyChord.Primary` + opcjonalny `Modifier`; wielo-modyfikatorowe akordy wymagają osobnych map/ścieżek.

## Ograniczenia

- `MatrixKeyboardMap` obsługuje tylko jeden opcjonalny komórkę modyfikatora na akord (`MatrixKeyChord`); akordy wielo-modyfikatorowe wymagają osobnych map/ścieżek.
- `MatrixKeyLayout`/`MatrixKeyboard` zakłada 8 kolumn i stałe nazwy klawiszy; maszyny z opcjonalnymi kolumnami nie mogą ich używać bezpośrednio.
- SC-3000 zablokowane do czasu potwierdzenia wiringu PPI/układu klawiatury.
- Dokumentacja wyłącznie — żadnej implementacji kodu bez potwierdzenia użytkownika; nie dotykać niepowiązanych plików brudnego drzewa roboczego.
- Tabele wygenerowane mogą zawierać szumne surowe napisy `PORT_NAME` MAME (np. `↕`, `↑`, glyfy ZX80, `ESC  @` w QL); akceptowalne jako odniesienie MAME, ale prose dokumentu tłumaczy konwencję i szum.
- Nie pisać sekretów do plików konfiguracyjnych; zachować niepowiązane ustawienia.

## MCP

Brak — dokument jest czysto projektowy i nie sterowany ani obserwowalny przez MCP; nazwa narzędzia i akcje nie są wymagane. Weryfikacja linków lokalna: `pwsh -NoProfile -File scripts/validate-docs.ps1`.

## Powiązane materiały

- [Standard dokumentacji](../../documentation-standard.md)
- [Indeks planów emulacji](./README.md) (sekcja „Plany maszyn” — ten dokument do dopisania)
- [Macierz sprzedaży i odbioru peryferiów](./2026-12-20-new-machines-peripherals-matrix.md)
- [Plan wdrożenia peryferiów nowych maszyn](./2026-12-20-new-machines-peripherals-design.md)
- [Plan wdrożenia peryferiów — implementation](./2026-12-20-new-machines-peripherals-implementation-plan.md)
- [Brakujące peryferia — osobne plany](./peripheral-gaps/README.md), w tym [CreatiVision — klawiatura BASIC](./peripheral-gaps/creativision-klawiatura.md)
- Kontrakty klawiatury: `src/Emulation/WpfApp4.Emu.Abstractions/Keyboard/PcKeyboardContracts.cs`, `MatrixKeyboardMap.cs`
- MAME źródła (patrz sekcja Źródła)

## Źródła

Wszystkie linki do `github.com/mamedev/mame/blob/master/src/mame/<path>` (weryfikowane; nie cytować niepotwierdzonych/403/404 URL):

- Acorn Atom: https://github.com/mamedev/mame/blob/master/src/mame/acorn/atom.cpp
- Acorn BBC: https://github.com/mamedev/mame/blob/master/src/mame/acorn/bbc_kbd.cpp
- Amstrad CPC: https://github.com/mamedev/mame/blob/master/src/mame/amstrad/amstrad.cpp
- Atari 800: https://github.com/mamedev/mame/blob/master/src/mame/atari/atari400.cpp
- Commodore C64: https://github.com/mamedev/mame/blob/master/src/mame/commodore/c64.cpp
- Commodore C128: https://github.com/mamedev/mame/blob/master/src/mame/commodore/c128.cpp
- Commodore PET: https://github.com/mamedev/mame/blob/master/src/mame/commodore/pet.cpp
- Commodore Plus/4: https://github.com/mamedev/mame/blob/master/src/mame/commodore/plus4.cpp
- Commodore VIC-20: https://github.com/mamedev/mame/blob/master/src/mame/commodore/vic20.cpp
- Memotech MTX: https://github.com/mamedev/mame/blob/master/src/mame/memotech/mtx.cpp
- MSX: https://github.com/mamedev/mame/blob/master/src/mame/msx/msx_keyboard.cpp (oraz https://www.msx.org/wiki/Keyboard — HTTP 200)
- Sega SG-1000/SC-3000: https://github.com/mamedev/mame/blob/master/src/mame/sega/sg1000.cpp
- Sinclair QL: https://github.com/mamedev/mame/blob/master/src/mame/sinclair/ql.cpp
- Sinclair ZX Spectrum: https://github.com/mamedev/mame/blob/master/src/mame/sinclair/spectrum.cpp
- Sinclair ZX80/ZX81: https://github.com/mamedev/mame/blob/master/src/mame/sinclair/zx.cpp
- Sord M5: https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp
- Spectravideo SVI-318: https://github.com/mamedev/mame/blob/master/src/mame/svi/svi318.cpp
- Tangerine Oric: https://github.com/mamedev/mame/blob/master/src/mame/tangerine/oric.cpp
- Tatung Einstein: https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp
- TRS-80 CoCo/Dragon: https://github.com/mamedev/mame/blob/master/src/mame/trs/coco12.cpp i https://github.com/mamedev/mame/blob/master/src/mame/trs/dragon.cpp
- TRS-80: https://github.com/mamedev/mame/blob/master/src/mame/trs/trs80.cpp (oraz https://www.trs-80.com/main-internal-keyboard-map.htm — odniesione w `Trs80Keyboard.cs`)
- Vtech CreatiVision: https://github.com/mamedev/mame/blob/master/src/mame/vtech/crvision.cpp
- Commodore C64 klawiatura (wiki, HTTP 200): https://www.c64-wiki.com/wiki/Keyboard

Tabele źródłowe są generowane ze skryptu `all_tables.py`, który parsuje surowe źródła MAME z `kbd-research\mame\`, i zostały podstawione w miejscu markerów `<!-- TABLE:klucz -->` powyżej (klucze: `atom`, `bbc`, `cpc`, `atari800`, `c64`, `c128`, `pet`, `petb`, `plus4`, `vic20`, `mtx`, `mtx_reset`, `msx`, `sc3000`, `ql`, `spectrum`, `zx80`, `zx81`, `m5`, `svi`, `svi_rest`, `oric`, `einstein`, `coco`, `dragon`, `trs80`, `crvision`, `crvision_manager`).
