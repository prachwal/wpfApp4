# MCP runtime — audyt i plan poprawy pokrycia

Cel: agent samodzielnie steruje aplikacją, diagnozuje przyczyny błędów i weryfikuje poprawki. Stan początkowy: audyt statyczny 2026-12-21; dokumentacja może być nieaktualna. Nie traktować propozycji jako potwierdzonych braków.

## P0 — odkrywanie i bezpieczeństwo
- [x] MCP-01: Porównać rzeczywiste tools/list z dispatch tools/call; zweryfikować machine_configure, terminal_control, chip_demos oraz cpu_workbench. Uzupełnić brakujące rejestracje, jeżeli występują. *(2026-12-31: `tools/list` wystawia 9 narzędzi domenowych `app`, `ui`, `machines`, `emu`, `emu_debug`, `emu_media`, `media`, `music`, `tools`; `machine_configure` działa pod `machines`, a `terminal_control`/`chip_demos`/`cpu_workbench` pod `tools` + jako legacy aliasy w `McpServerHostedService.cs`.)*
- [x] MCP-02: Jedno źródło prawdy dla nazw, schematów i handlerów; test wykrywający brakujące i zduplikowane rejestracje. *(2026-12-31: `McpServerTests.ToolsList_ShouldExposeUniqueGroupedTools_AndHandleInvalidCalls` sprawdza brak duplikatów, obecność 9 narzędzi domenowych i istnienie handlera dla każdego narzędzia.)*
- [x] MCP-03: Sprawdzić, czy ui_interact, keyboard_send i commands_execute nie obchodzą zgód na sieć, shell i katalogi hosta. Zachować ręczną zgodę użytkownika; dodać testy negatywne. *(2026-12-31: `hostFolder.HostFolderConsent`, `net.Consent`, `serial.NetworkConsent` są tylko do odczytu w `McpServerHostedService.cs`; test negatywny `McpServerTests.ToolsList_ShouldNotExposeConsentMutationActions`.)*
- [x] MCP-04: Zweryfikować loopback, Origin, limity żądań, walidację parametrów, timeout i anulowanie. Ocenić migrację protokołu 2024-11-05 z zachowaniem kompatybilności klientów. *(2026-12-31: `NormalizeLoopbackHost` wymusza loopback; dodana walidacja nagłówka `Origin` HTTP `403` przed DNS-rebindingiem oraz limit rozmiaru body `MaxRequestBodyBytes = 4 MB` HTTP `413` w `McpServerHostedService.cs`; testy: `McpServerContractTests` 10/10 passed.)*

## P1 — pokrycie funkcjonalne i diagnostyka
- [ ] MCP-05: Sporządzić macierz per maszyna i instancja: funkcja domenowa/UI, kontrakt, akcja MCP, test jednostkowy, test live, status (implemented/partial/missing/n/a). Uwzględnić wszystkie moduły i istniejące narzędzia.
- [ ] MCP-06: Udostępnić dynamiczne capabilities per machineId: profile, urządzenia, nośniki, akcje, ograniczenia i wymagany firmware.
- [ ] MCP-07: Uzupełnić brakujące operacje UI przez kontrakty domenowe, bez duplikacji logiki; sprawdzić konfigurację kart, terminal, dema, nośniki, drukarki, wejście i firmware.
- [ ] MCP-08: Diagnostyka układów: katalog urządzeń, rejestry i stan wewnętrzny, odczyt bez skutków ubocznych; jawne oznaczenie nieobsługiwanych funkcji.
- [ ] MCP-09: Ograniczony bufor trace magistrali, IRQ/NMI/DMA, filtrowanie po urządzeniu/adresie/cyklu, eksport i informacja o utraconych zdarzeniach.
- [ ] MCP-10: Deterministyczne run-until (PC, breakpoint, cykle, warunek stanu), limit cykli/czasu, przyczyna zatrzymania; wykorzystać istniejący debugger.
- [ ] MCP-11: Ujednolicić diagnostykę firmware: rozmiar, hash, wariant, brakujące pliki i przyczyna nieudanego startu.
- [ ] MCP-12: Test izolacji instancji, współbieżności, usuwania maszyn oraz odczytów, które nie tworzą nowych instancji.

## P2 — efektywność i automatyczna weryfikacja
- [ ] MCP-13: Porównanie snapshotów i stanów (state_diff), maskowanie pól niedeterministycznych.
- [ ] MCP-14: Scenariusze diagnostyczne z automatycznym werdyktem, wykorzystać istniejące smoke.py i ROM-y testowe; brak ROM-u raportować jako skipped, nie pass.
- [ ] MCP-15: Telemetria wydajności i profilowanie z ograniczonym narzutem; mierzyć wpływ trace na emulację.
- [ ] MCP-16: Zmierzyć rozmiary schematów i odpowiedzi, wprowadzić summary/detail, filtrowanie, paginację i limity; duże binaria zwracać na żądanie.
- [ ] MCP-17: Ocenić podział emulator_control na mniejsze narzędzia; nie łamać istniejących klientów bez planu migracji.
- [ ] MCP-18: Ujednolicić strukturalne wyniki i błędy, schematy wyjściowe oraz adnotacje read-only/destructive zgodnie z obsługiwaną wersją MCP.

## Kryteria odbioru
- [x] MCP-19: Testy kontraktowe JSON-RPC initialize, tools/list, tools/call, błędne argumenty, nieznane narzędzia i anulowanie. *(2026-12-31: `McpServerContractTests` + `McpServerTests.ToolsList_ShouldExposeUniqueGroupedTools_AndHandleInvalidCalls` pokrywają `initialize`, `tools/list`, dispatch wszystkich 9 narzędzi, nieznane narzędzie i błąd parsowania `-32700`.)*
- [ ] MCP-20: Build i testy całej solucji; live smoke każdej dostępnej maszyny, porównanie baseline, raport pominiętych testów.
- [ ] MCP-21: Zaktualizować docs/mcp-coverage.md, MCP-TOOLS.md, checklistę maszyn i instrukcje agentów; powiązać dowody z identyfikatorami zadań.

Każdy checkbox odhaczać dopiero po zapisaniu dowodu (plik/test, commit, wynik live lub uzasadnione n/a). Najpierw inwentaryzacja istniejących funkcji, potem implementacja braków. Nie osłabiać testów ani zgód użytkownika. Nie dodawać ROM-ów do repozytorium.

Źródła: docs/mcp-coverage.md, src/WpfApp4/Services/Mcp/, .agents/skills/wpfapp4-runtime-mcp/MCP-TOOLS.md, https://modelcontextprotocol.io/specification/2025-11-25/server/tools
