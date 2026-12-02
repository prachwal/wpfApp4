# T18 · Odtwarzacz muzyki: co zostało do rozstrzygnięcia

## T18.04 · Format SAP (zrobione)

**Decyzja (użytkownik):** POKEY wydzielony do wspólnej biblioteki `WpfApp4.Emu.Devices.Pokey` (jak `Devices.Ay`), bez duplikowania układu. Maszyna `Machines.Atari800` i format SAP referencują tę samą bibliotekę.

**Co zrobiono:**
- `src/Emulation/WpfApp4.Emu.Devices.Pokey`: przeniesiony `AtariPokey.cs` (z `AtariPokeyStateSnapshot`) przez `git mv`. Namespace `WpfApp4.Emu.Machines.Atari800.Chips` i nazwy publiczne bez zmian; zmieniła się tylko referencja projektu w `Machines.Atari800`. Zero zmian kodu POKEY.
- `src/Emulation/WpfApp4.Emu.Music.Sap`: `SapFormat` (typy B i C, podutwory, INIT/PLAYER, FASTPLAY) skopiowany z `wpf-app` z zmianą namespace `WpfApp.*` -> `WpfApp4.*`. Procesor 6502 z `WpfApp4.Emu.Cpu.Mos6502`, bez kopii. Stereo i COVOX są odrzucane czytelnym komunikatem.
- Rejestracja w `MusicModule` (`IMusicFormat`); filtr dialogu i lista formatów są z rejestru, więc `.sap` pojawia się sam.
- `tests/Emulation/WpfApp4.Emu.Music.Sap.Tests`: 15 testów na syntetycznych plikach (B i C, obcięcie w każdym miejscu, zły nagłówek, brak FF FF, ucięty blok, stereo, COVOX, zły typ, blok poza plikiem, end < start, init bez RTS, podutwory, determinizm po restarcie).

**Wynik:** build 0 ostrzeżeń / 0 błędów. Testy SAP: 15 zaliczonych.

**Nie zrobiono / ograniczenia:**
- Brak prawdziwego pliku `.sap` na dysku (przeszukano `c:\Users\przem\source` i `E:\emulators`); test na prawdziwym pliku nie został dodany.
- Brak testów samego POKEY (nie było ich w repo; maszyna Atari nie ma projektu testów chipa).
- `music_control` i pętla odtwarzania nie były zmieniane.
