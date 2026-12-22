# Karta VGA w IBM PC / AT (T14.21)

Profile: `pc5150-vga`, `pc5160-vga`, `pc5170-vga`. Karta jest w `PcVideoCard.Vga`, a w sprzęcie `PcHardware.VgaAdapter` / `PcAtHardware.VgaAdapter` (wymaga `EgaAdapter`, czyli zajmuje gniazdo EGA).

## Co jest

- `VgaAdapter` (`src/Emulation/WpfApp4.Emu.Machines.Pc/VgaAdapter.cs`) dziedziczy po `EgaAdapter`: sekwenser, CRTC, kontroler grafiki i atrybutów, pamięć planarna i status 3DAh są wspólne z EGA. Zakres zmian EGA opisuje [karta EGA](chips/machines/pc/ega/README.md).
- Porty DAC 3C6h–3C9h (maska PEL, indeks zapisu i odczytu, składowe R-G-B z auto-inkrementacją). Paleta po resecie: kolory 0–15 jak RGBI (kolor 6 brązowy), 16–231 sześcian, 232–255 szarości.
- Tryb 13h (320×200, 256 kolorów): chain-4, indeks piksela to wpis DAC. Tryb 12h (640×480, 16 kolorów): planarnie, kolor przez paletę atrybutów. Tryb 03h: tekst jak EGA.
- Wideo w sesji PC (`PcFrameRenderer`): grafika z palety DAC (`IPcDacDisplay`), tekst z `VGA9.F16` (lokalny plik, 8×16); bez pliku wbudowany font.
- Rozmiar obrazu (`IPcPictureGeometry`): szerokość 640, wysokość w grafice = linie wyświetlane CRTC (12h + przepełnienie, 200–600), w tekście 400. Tryb 12h daje obraz 640×480, 10h 640×350 (linie 1:1, żadna nie wypada ani się nie powtarza), 13h/0Dh/0Eh/04h–06h 640×400 (200 linii podwojonych, 320 punktów podwojonych). Szerokość, która nie dzieli 640 (Mode X 360), jest skalowana do 640. Proporcje 4:3 trzyma widok (DPI bitmapy liczone z wysokości), jak dla MCGA.
- Rysowanie poza blokadą emulacji: `PcEmulatorSession.TryRender` pod blokadą `_sync` tylko kopiuje stan karty (`PcFrameRenderer.Capture`: komórki tekstu, indeksy rastra, DAC, flagi trybu), a rysuje bez niej (`Draw`). Gdy klatka się właśnie emuluje, `TryRender` nie czeka: prosi `StepFrame` o kopię na końcu klatki i oddaje `false` (rysuje starszą pełną kopię, jeśli wywołujący jej nie widział). Dotyczy wszystkich kart PC. Pomiar: `PcVgaPerformanceBenchmarkTests` (b).
- BIOS VGA: `roms/ibm-vga/vgabios-lgpl-8086.bin`, ładowany pod C0000h jak option ROM EGA. Brak pliku: sesja nie uruchamia maszyny i pokazuje komunikat `Pc_RomMissing` z nazwą pliku (`LastError` = `Pc_Error_NoVgaBios`).

## Licencja i pliki

- VGABIOS to Bochs VGABIOS 0.8a (LGPL-2.1), zbudowany ze źródeł w wariancie 8086 (w wpf-app: `tools/vgabios`). Notatka licencyjna: `roms/ibm-vga/vgabios-lgpl.copyright.txt`.
- `*.bin`, `VGA9.F16` są tylko lokalne (ignorowane przez Git). Nie dodawać ich do repozytorium.

## Sprawdzone

- Testy bez ROM-ów (`VgaAdapterTests`): DAC (zapis, odczyt, rozwinięcie do 8 bitów), tryb 13h (chain-4, piksel → DAC, maska PEL), tryb 12h (640×480, planarnie), montaż karty w XT (EGA + VGA) i AT, odmowa VGA bez EGA.
- Testy z ROM-ami (`VgaBiosBootTests`, pomijane bez plików): AT i XT z VGABIOS wypisują banner `VGA/VBE Bios` i ustawiają wektor INT 10h na C000h.
- Ręczna sonda (nie w repozytorium): AT 5170 + VGABIOS + BIOS płyty. POST przechodzi do ROM BASIC przy ok. 180 M taktów. Nie stoi na 304/163. To samo w AT z kartą EGA.

Ekran po starcie AT z VGABIOS (tekst, po zakończeniu POST; banner znika przed BASIC):

```
The IBM Personal Computer Basic
Version C1.10 Copyright IBM Corp 1981
62940 Bytes free
Ok
```

Znak `ÿ` pojawia się na końcu niektórych linii także z kartą EGA, więc to wspólna ścieżka tekstu, a nie VGA. Przyczyna nieznana.

## Czego brak

- Zapis stanu: odmowa (`NotSupported`), jak dla EGA. AT także nie ma zapisu stanu.
- VESA/SVGA, banki pamięci powyżej 256 KiB, rejestry rozszerzone (Tseng, Trident, S3), 132 kolumny.
- Przerwanie pionowe (3C2h bit 7), overscan.
- Tekst 9×16 rysowany jest 8 punktami na znak (9. kolumna pominięta).
- Mode X, split screen, pixel panning, tryby 04h–06h i 480 linii są w kopii `VgaAdapter` z wpf-app, ale ich testów nie przeniesiono i nie są sprawdzone w wpfApp4.
- Porty monochromatyczne 3B4h/3BAh są dostępne po wybraniu ich bitem 0 rejestru Miscellaneous Output.
- Nie sprawdzone w działającej aplikacji przez MCP.

## Font tekstu (wszystkie profile PC)

`PcEmulatorSession.TextFont()` używa `VGA9.F16` (CP437, 4096 B, lokalne `roms/`) w każdym profilu PC, także CGA/MDA/EGA. Bez pliku: `Cp437RetroFont` (Spleen 8x16 przestawiony na kody CP437 przez tablicę Unicode zasobu; Spleen nie ma ramek podwójnych, więc `═║╔` rysują się jak `─│┌`, a brakujące znaki są puste). `BuiltInRetroFont` (układ Spleena) zostaje dla innych maszyn.
