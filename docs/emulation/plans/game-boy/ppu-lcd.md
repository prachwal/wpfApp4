# Game Boy DMG — PPU i LCD

## Cel i zakres

Projekt układu obrazu DMG, jego rejestrów i sygnałów przerwań. Wyjściem jest obraz 160×144; CGB i jego dodatkowe banki/palety nie należą do tego projektu.

## Stan

częściowo zaimplementowany. `GameBoyPpu` renderuje DMG background/window/sprites, rejestry, tryby, STAT/VBlank i blokady VRAM/OAM; testy: `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests/GameBoyPpuTests.cs`. Transfer ma stały baseline z karą SCX; brak kar FIFO dla window/obiektów i zewnętrznego dmg-acid2/Mooneye.

## Projekt

- Pracować na taktach PPU, zsynchronizowanych z osią czasu maszyny. Widoczna linia ma 456 dotów; model nie może zakładać stałego czasu transferu dla wszystkich linii, jeśli sprzętowe testy wykażą zmienność.
- Modelować fazy OAM scan, pixel transfer, HBlank i VBlank, przejścia LY/LYC, STAT i przerwania. Rozstrzygnąć precyzyjnie momenty dostępu do VRAM/OAM oraz blokady dla CPU i DMA.
- Renderować tile background/window z map i danych tile, wybór signed/unsigned adresowania, scroll, window line counter, sprites, priorytet, limit sprite’ów na linii i palety DMG. Aktualizować wynik deterministycznie bez alokacji per dot.
- Uwzględnić rejestry LCDC/STAT/SCY/SCX/LY/LYC/BGP/OBP0/OBP1/WY/WX, ich maski, odczyt/zapis i zachowanie przy wyłączaniu LCD.
- Stan snapshotu obejmuje bieżącą linię/dot, fazę, fetcher, shiftery, sprite’y linii, window counter, rejestry i ramkę niezbędną do wznowienia.

## Integracja i testy

PPU zgłasza żądania przerwań przez kontroler i dostęp do pamięci przez magistralę/arbiter. Testy jednostkowe obejmują rejestry, blokady, przejścia trybów, STAT/LYC, window, sprite priority i LCD off. Testy akceptacyjne: dmg-acid2 i ROM-y Mooneye PPU przechowywane lokalnie; porównywać piksele oraz moment przerwania.

## Źródła i powiązania

- [Pan Docs: rendering](https://gbdev.io/pandocs/Rendering.html)
- [Pan Docs: video display](https://gbdev.io/pandocs/Video_Display.html)
- [dmg-acid2](https://github.com/mattcurrie/dmg-acid2)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
