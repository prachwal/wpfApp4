# Game Boy DMG — CPU Sharp LR35902

## Cel i zakres

Projekt rdzenia CPU używanego przez DMG. CPU jest osobnym komponentem emulacji; nie jest wariantem istniejącego Z80 ani 8080. Ten dokument opisuje wyłącznie zachowanie procesora i jego kontrakt cyklowy z maszyną.

## Stan

częściowo zaimplementowany. `WpfApp4.Emu.Cpu.Lr35902` realizuje legalne opcode'y bazowe i CB, debugger, przerwania, `EI` delay, HALT bug, STOP i snapshot. Nielegalne opcode'y są obecnie traktowane jak 4-cyklowe NOP-y, więc ich zachowanie wymaga dopracowania. Testy: `tests/Emulation/WpfApp4.Emu.Cpu.Lr35902.Tests`, w tym benchmark Release 5 mln `JP` (best-of-3). Magistrala otrzymuje takty przy dostępie i cykle wewnętrzne, ale efekty rejestrów są atomowe na instrukcję; brak zewnętrznych ROM-ów zgodności i wcześniejszej wersji do porównania wydajności przed/po.

## Projekt

- Rejestry: `A`, `F`, `B`, `C`, `D`, `E`, `H`, `L`, pary `AF/BC/DE/HL`, `SP`, `PC`; dolne cztery bity `F` zawsze zerowe.
- Zaimplementować pełny zestaw legalnych instrukcji LR35902, prefiks `CB`, flagi `Z/N/H/C`, skoki warunkowe, stos, `DAA`, `HALT`, `STOP`, `DI/EI`, `RETI` i zachowanie HALT bug.
- CPU wykonuje mikrooperacje na granicach T-cycle/M-cycle i przez kontrakt magistrali zgłasza każdy odczyt/zapis. Instrukcja nie może wykonać wielu dostępów w jednym atomowym kroku.
- Przerwania przyjmować przez kontroler przerwań: odczyt `IE/IF`, opóźnienie po `EI`, priorytet, wektor i cykle wejścia. `HALT` budzi się również przy oczekującym przerwaniu zamaskowanym; `STOP` ma osobny warunek wybudzenia.
- Nielegalne opcode’y mają jawne, testowane zachowanie zgodne z przyjętym źródłem/referencją; nie wolno po cichu traktować wszystkich jako NOP.
- Debugger odczytuje i zapisuje nazwane rejestry przez istniejący kontrakt CPU. Snapshot zawiera stan mikrooperacji, aby zapis w środku instrukcji można było wznowić deterministycznie.

## Integracja i testy

Zegar dostarcza maszyna; CPU nie tworzy własnego zegara ściennego. Testy obejmują każdą grupę opcode’ów, flagi, czasy warunkowe, granice stron, przerwania, `HALT`/`STOP`, HALT bug i round-trip snapshotu. Uruchomić Mooneye CPU oraz Blargg CPU ROM-y lokalnie; brak ROM-u pomija tylko ten test. Gorąca pętla bez alokacji, z pomiarem Release przed i po optymalizacji.

## Źródła i powiązania

- [Pan Docs: CPU instruction set](https://gbdev.io/pandocs/CPU_Instruction_Set.html)
- [Pan Docs: CPU registers and flags](https://gbdev.io/pandocs/CPU_Registers_and_Flags.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
