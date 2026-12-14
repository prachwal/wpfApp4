# Dokumentacja WpfApp4

Dokumentacja jest podzielona według celu: orientacja w projekcie, działające funkcje emulacji, śledzenie migracji oraz materiały rozwojowe.

## Mapa

| Obszar | Zawartość | Punkt wejścia |
|---|---|---|
| Architektura | Warstwy, projekty i zależności rozwiązania | [architecture.md](architecture.md) |
| Projekty źródłowe | Każdy produkcyjny projekt i jego nadrzędna dokumentacja domenowa | [project-index.md](project-index.md) |
| Emulacja | Maszyny, urządzenia, funkcje, plany i inwentarze | [emulation/README.md](emulation/README.md); [indeks 26 kart](emulation/machines/README.md) |
| Nintendo Entertainment System | Profile, kartridże, sterowanie, ograniczenia i testy ROM | [emulation/nes/README.md](emulation/nes/README.md) |
| Mechanizm Custom CPU | Baza `CpuBase` z tabelą opkodów i pilot 8080/8085 | [emulation/custom-cpu-framework.md](emulation/custom-cpu-framework.md) |
| Migracja | Audyty i zadania przenoszenia funkcji z poprzedniego repozytorium | [import/README.md](import/README.md) |
| Rozwój | Specyfikacje i plany implementacji międzyobszarowe | [development/README.md](development/README.md) |
| Wzorce dokumentów | Minimalny szablon i reguły utrzymania | [documentation-standard.md](documentation-standard.md) |
| Audyt dokumentacji | Ukończone porządki i nierozwiązane braki | [documentation-audit.md](documentation-audit.md) |
| MCP | Porównanie tematów dokumentacji z interfejsem runtime MCP | [mcp-coverage.md](mcp-coverage.md) |
| Subagenci i modele | Flota agentów Vibe, dobór modeli i optymalizacja kosztów | sekcja „Subagenci i dobór modeli" w [README.md](../README.md) |

## Zasada utrzymania

Przy dodawaniu dokumentu wybierz jeden obszar z mapy i zastosuj [standard dokumentacji](documentation-standard.md). Dokumentacja opisująca zachowanie produktu powinna wskazywać interfejs MCP, jeśli istnieje; braki i ograniczenia są rejestrowane w macierzy MCP.
