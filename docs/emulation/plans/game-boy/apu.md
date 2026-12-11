# Game Boy DMG — APU

## Cel i zakres

Projekt generatora dźwięku DMG, rejestrów `FF10–FF3F`, miksowania i wyjścia audio. Rozszerzenia dźwiękowe kartridży i CGB są poza pierwszą wersją.

## Stan

częściowo zaimplementowany w `GameBoyApu`: cztery kanały DMG, routing stereo, próbkowanie i snapshot; testy `GameBoyApuTests.cs` i `GameBoyApuStateTests.cs` w `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests`. Szczegóły timingowe/rejestrów wymagają ROM-ów referencyjnych; kolejka host audio jest celowo poza snapshotem.

## Projekt

- Kanał 1: pulse z sweepem; kanał 2: pulse; kanał 3: wave RAM; kanał 4: noise/LFSR. Każdy ma długość, obwiednię i wyzwalanie zgodne z rejestrami.
- Frame sequencer taktuje długość, sweep i envelope. CPU writes muszą trafić w prawidłowe fazy; reguły „zombie mode”, długości i triggerów potwierdzić testami.
- `NR52` steruje zasilaniem APU i pokazuje aktywne kanały; reset/power-off rejestrów nie może być utożsamiony z wyciszeniem hosta.
- Miksowanie lewe/prawe, routing i poziomy `NR50/NR51` przeliczać do strumienia audio aplikacji. Resampling oddzielić od zegara emulacji, bez dryfu i alokacji na próbkę.
- Snapshot zachowuje fazy oscylatorów, liczniki, LFSR, wave RAM, sequencer i stan filtra/miksera.

## Integracja i testy

Testy każdego kanału, trigger/retrigger, frame sequencer, odczyt/zapis wave RAM, power cycling i miksowania. Porównać z ROM-ami testowymi Blargg/Mooneye oraz próbkami referencyjnymi; ROM-y poza repozytorium. Zmierzyć obciążenie i alokacje w Release.

## Źródła i powiązania

- [Pan Docs: sound controller](https://gbdev.io/pandocs/Audio.html)
- [Pan Docs: sound registers](https://gbdev.io/pandocs/Audio_Registers.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
