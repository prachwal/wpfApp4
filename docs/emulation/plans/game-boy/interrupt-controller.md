# Game Boy DMG — kontroler przerwań

## Cel i zakres

Projekt rejestrów IF/IE, priorytetu i propagacji pięciu źródeł przerwań. CPU wykonuje sekwencję przyjęcia przerwania; kontroler przechowuje żądania i maski.

## Stan

zaimplementowany w `GameBoyInterruptController` z IE/IF, maskami i snapshotem; testy w `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests/InterruptCartridgeTests.cs` oraz CPU tests.

## Projekt

- Źródła: VBlank, STAT, timer, serial i joypad. Urządzenia zgłaszają/odwołują żądania przez jawny interfejs lub linie; nie modyfikują prywatnego stanu CPU.
- IF (`FF0F`) zatrzaskuje żądania, IE (`FFFF`) maskuje ich dostarczenie. Odczyty uwzględniają bity stałe zgodnie z wariantem sprzętu.
- CPU widzi przerwanie jako `IF & IE`; przyjęcie kasuje właściwy bit, odkłada PC, ustawia IME i skacze do wektora według priorytetu sprzętowego.
- Model musi zachować moment próbkowania, opóźnienie `EI`, działanie `RETI`, przerwanie podczas HALT i HALT bug. Dokładne fazy należą do wspólnego kontraktu CPU/maszyny.
- Snapshot zachowuje IF, IE i wszelkie opóźnione zdarzenia; po restore urządzenia ponownie widzą spójny stan linii.

## Integracja i testy

Testować kolejność priorytetu, maskowanie, kasowanie IF, ponowne zgłoszenie podczas obsługi, EI/DI/RETI, HALT i równoczesne żądania. Użyć odpowiednich ROM-ów Mooneye; każda różnica rewizji ma osobny test/źródło.

## Źródła i powiązania

- [Pan Docs: interrupts](https://gbdev.io/pandocs/Interrupts.html)
- [Pan Docs: CPU instruction set](https://gbdev.io/pandocs/CPU_Instruction_Set.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
