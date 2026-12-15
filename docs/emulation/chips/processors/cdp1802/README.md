# RCA CDP1802

## Cel i zakres

Rdzeń procesora CDP1802 oraz wariantów CDP1804AC, CDP1805AC i CDP1806AC, bez zależności od WPF.

## Stan

Obowiązuje. Import z lokalnego repozytorium Embersail, gałąź `docs/cdp1802-plan-update`, commit `81d14714c56d3e8fe0a2966cfb9e7a38e8f0c05b`. Licencja MIT znajduje się w [projekcie CPU](../../../../../src/Emulation/WpfApp4.Emu.Cpu.Cdp1802/LICENSE.txt).

## Zakres implementacji

- [CPU](../../../../../src/Emulation/WpfApp4.Emu.Cpu.Cdp1802/Cpu.cs) wykonuje cykle, obsługuje rejestry, ALU, skoki, I/O, Q/EF, DMA, przerwania i tryby CLEAR/WAIT.
- Warianty AC mają rozszerzony dekoder i licznik. Obsługa pamięci wewnętrznej zależy od modelu i konfiguracji obrazu ROM.
- CPU korzysta ze wspólnych kontraktów [IBus i IPortBus](../../../../../src/Emulation/WpfApp4.Emu.Abstractions/EmulationContracts.cs), [IDmaBus](../../../../../src/Emulation/WpfApp4.Emu.Abstractions/IDmaBus.cs) oraz [CompiledMemoryMap](../../../../../src/Emulation/WpfApp4.Emu.Runtime/Memory/MemoryMapBuilder.cs), a pamięć zewnętrzną host dostarcza przez magistralę.
- CPU implementuje wspólne kontrakty `IDebuggableCpu` i `ICpuInstructionSlice`. Snapshot w formacie `ICpuCore` zapisuje stan procesora i pamięć wewnętrzną oraz sprawdza zgodność konfiguracji przy odtwarzaniu.
- `Machine` synchronizuje wejścia procesora przed sprawdzeniem stanu zatrzymania. Przy `continueWhenHalted` czas podtrzymania WAIT lub CLEAR jest naliczany porcjami zwykłego cyklu, co pozwala aktualizować urządzenia.
- Wspólny debugger maszyny może zbierać ślady kroków. Osobny obserwator zachowuje szczegóły cykli i transferów DMA oraz I/O, których nie zawiera wspólny ślad kroku.
- Pamięć wewnętrzna wariantów AC używa nakładki na wspólną magistralę. Dostęp zależy od trybu procesora i sygnału ME, a wspólna mapa pamięci ma statyczne regiony bez nakładania.

## Weryfikacja i ograniczenia

[Testy CPU](../../../../../tests/Emulation/WpfApp4.Emu.Cpu.Cdp1802.Tests/) obejmują dekodowanie, semantykę, cykle, warianty, ręczne ślady wzorcowe i przepustowość. Przejście z własnej prostej pamięci źródła na wspólny CompiledMemoryMap zmieniło pomiar Release z 4,98 do 3,69–4,04 mln kroków/s (najlepszy z trzech przebiegów, 1 mln kroków, 0 B alokacji). Pomiar nie pochodzi z fizycznego układu.

Import nie obejmuje aplikacji Embersail, jej narzędzi, asemblera ani modułu maszyny WPF. Gałąź `bench/base` zawiera dodatkowy ogólny dzielnik cykli i definicje urządzeń poza zakresem tego rdzenia. Do uruchomienia maszyny w aplikacji potrzebna jest integracja sesji, urządzeń i interfejsu MCP; projekt debuggera opisuje [osobna specyfikacja](../../../specs/2026-12-15-cdp1802-debugger-design.md).
