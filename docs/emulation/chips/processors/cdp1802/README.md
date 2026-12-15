# RCA CDP1802

## Cel i zakres

Rdzeń procesora CDP1802 oraz wariantów CDP1804AC, CDP1805AC i CDP1806AC, bez zależności od WPF.

## Stan

Obowiązuje. Import z lokalnego repozytorium Embersail, gałąź `docs/cdp1802-plan-update`, commit `81d14714c56d3e8fe0a2966cfb9e7a38e8f0c05b`. Licencja MIT znajduje się w [bibliotece Core](../../../../../src/Emulation/WpfApp4.Emu.Cdp1802.Core/LICENSE.txt).

## Zakres implementacji

- [CPU](../../../../../src/Emulation/WpfApp4.Emu.Cpu.Cdp1802/Cpu.cs) wykonuje cykle, obsługuje rejestry, ALU, skoki, I/O, Q/EF, DMA, przerwania i tryby CLEAR/WAIT.
- Warianty AC mają rozszerzony dekoder i licznik. Obsługa pamięci wewnętrznej zależy od modelu i konfiguracji obrazu ROM.
- [Core](../../../../../src/Emulation/WpfApp4.Emu.Cdp1802.Core/) udostępnia magistrale, mapowanie RAM/ROM, obraz i kontrakty stanów urządzeń.
- Snapshot CPU i systemu sprawdza zgodność konfiguracji przy odtwarzaniu. Ślady cykli można rejestrować przez obserwator.

## Weryfikacja i ograniczenia

[Testy CPU](../../../../../tests/Emulation/WpfApp4.Emu.Cpu.Cdp1802.Tests/) obejmują dekodowanie, semantykę, cykle, warianty, ręczne ślady wzorcowe i przepustowość. [Testy Core](../../../../../tests/Emulation/WpfApp4.Emu.Cdp1802.Core.Tests/) sprawdzają pamięć i obraz. Lokalny pomiar Release osiągnął 4,98 mln kroków/s (najlepszy z trzech przebiegów, 1 mln kroków, 0 B alokacji). Nie stanowi to pomiaru na fizycznym układzie.

Import nie obejmuje aplikacji Embersail, jej narzędzi, asemblera ani modułu maszyny WPF. Gałąź `bench/base` zawiera dodatkowy ogólny dzielnik cykli i definicje urządzeń poza zakresem tego rdzenia. Do uruchomienia maszyny w aplikacji potrzebna jest integracja sesji, urządzeń i interfejsu MCP.
