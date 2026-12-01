# Drukarki: źródła i ustalenia

Uzupełnienie [printers.md](printers.md). Ustalenia pochodzą z rozpoznania w repozytorium `prachwal/c64print` (stan 2026-11-14), przeniesione tu razem z kodem. Dokument opisuje, **na czym oparto implementację i czego nie udało się sprawdzić**; sam niczego nie dowodzi o zgodności ze sprzętem.

## Dokumenty producentów

### Commodore MPS-803

- *MPS-803 Printer User's Guide*, archiwum Zimmers: <https://www.zimmers.net/anonftp/pub/cbm/manuals/printers/MPS-803_Printer_Users_Guide.pdf> (32 strony skanu). SHA-256 pobranego PDF: `b8f3f941ac390a34546d9de9fbe24637e165ffaa0ccab9ed1f2676035166b1b5`.
- Sekcje użyte: „Secondary Address”, „Line Feed/Carriage Return”, „Line Feed Spacing”, Appendix A „Printer Specifications”.
- Appendix A: 80 znaków, 480 kolumn grafiki, 7 igieł, krok poziomy 1/60 cala, pionowy 1/72 cala; tekst 6 lub 8 wierszy na cal zależnie od przełącznika; grafika 72/7 wiersza na cal.
- **Rozbieżność w instrukcji:** sekcja „Line Feed Spacing” podaje 9 LPI dla grafiki, co przeczy Appendix A. Przyjęto 7/72 cala z tabeli specyfikacji (zgodnie z komentarzem geometrycznym w sterowniku VICE). Rozstrzygnąć może tylko wydruk referencyjny.
- Potwierdzone: globalne tryby adresów wtórnych 0 i 7, lokalne przełączanie znaków kodami 17 i 145, a CR zeruje lokalne tryby cudzysłowu i odwrócenia.

### Star NL-10

- *Star Micronics NL-10 Users Manual*: <https://archive.org/details/smnl10um> ([PDF](https://archive.org/download/smnl10um/StarMicronicsNL-10UsersManual.pdf), [tekst OCR](https://archive.org/download/smnl10um/StarMicronicsNL-10UsersManual_djvu.txt), SHA-256 OCR: `bca501290ede683d4c30af59e5a3041b339fbba9a48da426e919fc1d2ef31b0e`).
- Instrukcja bazowa w części „Controls and indicators” odsyła po kody sterujące do instrukcji **kartridża interfejsu**. **Instrukcji kartridża Commodore nie odnaleziono ani nie sprawdzono.** Nie wolno jej zastępować instrukcją kartridża Apple IIc z tego samego archiwum: inne kartridże nie są równoważne.
- Dlatego profil `nl10` jest wyprowadzony z VICE i **niezweryfikowany**.

## Sterowniki VICE jako odniesienie do zachowania

Przypięty commit `fb8cfd7596cceea6aaea89d64bc6ae4e676791c6`:

| Plik | SHA-256 |
|---|---|
| `vice/src/printerdrv/drv-mps803.c` | `0b1aa41dc0c43e7a5fb9ba5b0c51505be0b085d7d4e48d7d144ba44b4cd5459a` |
| `vice/src/printerdrv/drv-nl10.c` | `89c27150c0c5497f3fc3149245ee0b629bc1e6e0602845ada0e7065790b8995d` |

Oba nagłówki deklarują **GPL-2.0-or-later**. Służą wyłącznie do analizy zachowania: żadna funkcja, tablica fontów, mapa znaków ani fragment ROM nie zostały skopiowane do tego projektu. Przechowujemy odnośniki i sumy kontrolne, nie kopie dokumentów ani firmware; ROM-ów drukarek i ich czcionek nie wolno dodawać bez sprawdzenia prawa do rozpowszechniania.

### Ustalenia o MPS

- `drv-mps803.c` to wspólny silnik wielu drukarek: nazwa pliku nie znaczy, że wszystkie adresy i kody należą do MPS-803. Sprawdzać inicjalizację konkretnego modelu i maski cech.
- MPS-803 ma matrycę 6×7 i tekst 10 CPI; grafika ma inne odstępy niż uproszczony MPS-801.
- Wspólne kody istotne dla rozpoznania: 8, 10, 13, 14, 15, 16, 17, 18, 26, 27, 34, 145, 146. Kod 141 zależy od flagi modelu, a adres 5 i znak programowalny pochodzą z innych modeli.
- VICE ma komentarze TODO (zerowanie trybu przy zmianie adresu, granice linii) i FIXME przy posuwie w `write_line`; komentarz ani gałąź FIXME nie są dowodem poprawnej emulacji.

### Ustalenia o NL-10

- Są oddzielne tryby CBM i ASCII: adres 7 wybiera tekst CBM, a ESC `]` przełącza tryby.
- Bajt 8: w ASCII backspace, w CBM wejście w 7-pinową grafikę pojedynczej gęstości. Bajt 9: w ASCII tabulator, w CBM grafika podwójnej gęstości.
- ESC `x` (NLQ), `h` (rozszerzone rozmiary), `~` (przekreślone zero), `r` (górny margines). Semantyki Epsona nie wolno przenosić przez podobieństwo nazw.
- ESC `a` (wyrównanie) VICE opisuje jako NOT IMPLEMENTED, więc nie jest wzorcem.
- Brak oryginalnego fontu trzeba raportować, a nie udawać zgodności. Dokładne ramki poleceń NL-10, zwłaszcza odmiany firmware, wymagają jeszcze macierzy komenda–parametr–tryb–źródło.

## Dane wzorcowe w testach

`tests/Emulation/WpfApp4.Emu.Devices.Printers.Tests/Examples/` zawiera autorskie strumienie bajtów z c64print (`mps801-text.prn`, `mps801-bit-image.prn`, `mps803-demo.prn`, `nl10-cbm-demo.prn`, `nl10-ascii-demo.prn`, `fx80-text.prn`, `fx80-graphics.prn`, `fx100-wide.prn`, `1520-plot.prn`, `1520-color.events.json`). Są **syntetyczne**: nie pochodzą z VICE ani z prawdziwej drukarki i ustalają tylko brak regresji (`ExampleStreamsTests`: każdy profil rysuje coś bez błędów). Pliki `.prn` są oznaczone jako binarne, bo bajty muszą zostać dokładne. `events-json` plotera jest formatem pomocniczym c64print, nie zapisem VICE.

## Co nadal brakuje

Nie uruchomiono VICE ani fizycznych drukarek i nie ma wydruków referencyjnych. Złotych wzorców (zrzutów z VICE lub ze sprzętu) potrzeba dla: odstępu pionowego w grafice MPS, geometrii znaków, kartridża NL-10 i wektorowych znaków plotera 1520.
