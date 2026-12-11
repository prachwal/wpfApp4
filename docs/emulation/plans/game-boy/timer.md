# Game Boy DMG — timer i dzielnik

## Cel i zakres

Projekt DIV oraz timerów TIMA/TMA/TAC. Moduł ma odwzorować krawędzie sygnału timera, a nie tylko dodawać jeden do TIMA co zadany interwał.

## Stan

zaimplementowany w `GameBoyTimer` (DIV/TIMA, krawędź zegara, reset DIV i przepełnienie z opóźnionym przeładowaniem); testy w `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests/TimerTests.cs`. Zewnętrzny ROM testowy nie został uruchomiony.

## Projekt

- Zegar maszyny wywołuje timer w ustalonej kolejności względem CPU i pozostałych urządzeń; licznik DIV pochodzi z tego samego źródła taktów.
- `DIV` jest widokiem wybranych bitów dzielnika. Zapis do DIV zeruje dzielnik i może wywołać zbocze wejścia TIMA.
- `TAC` wybiera wejście dzielnika i włącza licznik. TIMA inkrementuje się na odpowiednim zboczu sygnału, nie według zaokrąglonego okresu.
- Przepełnienie TIMA ma jawny cykl opóźnienia, przeładowanie z TMA i zgłoszenie przerwania. Zapis CPU do TIMA/TMA w oknie przepełnienia musi mieć określone zachowanie testami.
- Snapshot zapisuje pełny dzielnik, rejestry oraz fazę/opóźnienie przepełnienia.

## Integracja i testy

Testy dla każdej częstotliwości TAC, resetu DIV, krawędzi przy zmianie TAC, overflow/reload i kolizji zapisów. Porównać z testami timer Mooneye i Blargg; ROM-y poza repozytorium.

## Źródła i powiązania

- [Pan Docs: timer and divider registers](https://gbdev.io/pandocs/Timer_and_Divider_Registers.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
