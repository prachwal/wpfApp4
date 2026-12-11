# Game Boy DMG — joypad

## Cel i zakres

Projekt wejścia joypada przez `P1/JOYP` (`FF00`) i jego powiązania z przerwaniem. Mapowanie fizycznych klawiszy/gamepada do kierunków i przycisków jest odpowiedzialnością modułu UI.

## Stan

zaimplementowany w `GameBoyJoypad`: macierz active-low, selekcja grupy, przerwanie krawędzi i snapshot; testy w `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests/JoypadSerialTests.cs`.

## Projekt

- Modelować dwa wybierane wiersze: kierunki i przyciski. Bity są aktywne niskim poziomem; jednoczesny wybór wierszy i zachowanie bitów górnych muszą odpowiadać DMG.
- Zmiana wejścia ustawia stan klawiszy emulowanych; odczyt P1 zwraca kombinację selektora i aktualnych klawiszy.
- Zbocze w dół na linii przycisku może zgłosić przerwanie joypada i obudzić STOP. Zmiana selektora P1 także może ujawnić aktywną linię; weryfikować warunek zbocza, nie każde naciśnięcie hosta.
- Wejście przechowywać jako deterministyczny stan maszyny, nie bezpośrednio pobierać z WPF podczas kroku CPU. Snapshot zachowuje stan przycisków i selektor.

## Integracja i testy

Testy odczytu obu grup, aktywnego niskiego poziomu, równoczesnego wyboru, przejścia przycisku w dół, selektora i wybudzania STOP. Moduł UI mapuje kontroler do abstrakcji wejściowej aplikacji i udostępnia stan przez istniejące narzędzia runtime.

## Źródła i powiązania

- [Pan Docs: joypad input](https://gbdev.io/pandocs/Joypad_Input.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
