# Pracownia CPU

## Cel i zakres

Samodzielna sesja procesora z pamięcią i portami udostępnia monitor rejestrów,
pamięci, instrukcji i punktów przerwania.

## Komponenty

`CpuWorkbenchSession` zapewnia izolowaną pamięć, porty, wybór rdzenia,
ładowanie i dostęp do stanu przez `IMachineDebugSession`. `CpuWorkbenchViewModel`
steruje wykonaniem w krótkich porcjach na wątku interfejsu. Ten sam obiekt
obsługuje GUI i MCP. Widok korzysta ze wspólnego `CpuMonitorPanel` i
`CpuMonitorViewModel` używanego także przez debugery maszyn.

Przy późniejszym ujednolicaniu debuggerów warto przenosić je pojedynczo na
wspólny monitor, zachowując harmonogram urządzeń i sposób bezpiecznego odczytu
magistrali danej maszyny. Widoki ekranów i obsługa urządzeń pozostają w modułach
maszyn. Przed usunięciem dotychczasowego kodu należy sprawdzić krok, reset,
breakpointy i odczyt pamięci w migrowanym module.

## Obsługa i ograniczenia

Wybierz procesor, podaj szesnastkowe adresy ładowania i wejścia, a następnie
otwórz plik binarny lub wprowadź bajty hex. Uruchomienie zatrzymuje się po
osiągnięciu punktu przerwania, zatrzymaniu CPU lub limitu 100 000 kroków.
Porty nie mają urządzeń. Dla procesorów bez podłączonego dekodera monitor
wyświetla bajty. Reset zachowuje pamięć. Sesja nie odtwarza sprzętu maszyn.
Procesory x86 rozpoczynają wykonanie w trybie rzeczywistym. Adres wejścia
dla 286–486 musi mieścić się w zakresie 0–10FFEF. Adres wejścia 68000 musi być parzysty.

## MCP

Narzędzie `cpu_workbench` udostępnia akcje `list`, `status`, `select`,
`load`, `reset`, `step`, `run`, `pause`, `breakpoint` i `memory`.
Akcja `load` przyjmuje bajty hex oraz liczbowe adresy `address` i `entry`.
Po `run` stan i powód zatrzymania są dostępne przez `status`.
