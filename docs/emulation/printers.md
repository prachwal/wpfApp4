# Drukarki Commodore i Epson — renderowanie wydruków

Status: **biblioteka `WpfApp4.Emu.Devices.Printers` przeniesiona z c64print; drukarki podłączone do C64 jako urządzenia IEC** (sprawdzone testami i na prawdziwym KERNAL-u). Zgodności ze sprzętem nie sprawdzono (patrz „Czego nie wiemy”).

## Skąd pochodzi kod

Parsery pochodzą z repozytorium `prachwal/c64print` (licencja MIT, ten sam autor; commit `3907c8e`, 2026-12-01). Przeniesione zostały:

| Z c64print | Tutaj |
|---|---|
| `Mps801` (w `Interpreter.cs`), `Mps803Parser`, `Nl10Parser`, `Fx80Parser` (FX-80 i FX-100), `Plotter1520` | `src/Emulation/WpfApp4.Emu.Devices.Printers` |
| `PrinterSession` (wydruk w kawałkach) | bez zmian |
| testy parserów i sesji | `tests/Emulation/WpfApp4.Emu.Devices.Printers.Tests` oraz przykładowe strumienie bajtów w `Examples/` |

Zmiana: **SkiaSharp zastąpiony własnym rastrem** `PageBitmap` (paleta 8-bitowa: papier, tusz i pisaki plotera) z zapisem PNG. Parsery potrzebowały tylko wypełniania prostokątów, grubych linii przerywanych i pliku PNG, więc aplikacja nie zyskała nowej zależności ani natywnych bibliotek. Plotter nie jest już antyaliasowany, więc jego PNG różni się od oryginału na krawędziach linii.

Nie przeniesiono: wiersza poleceń, eksportu PDF i SVG, formatów wejściowych VICE (`vice-centronics`, `vice-rs232`, `events-json` plotera działa przez `Plotter1520.RenderJson` i `RenderEvents`), serwera modemu (aplikacja ma własny `ModemPeripheral`) i profili pamięci masowej VICE (REU, EasyFlash, IDE64).

## Co jest renderowane

Wydruk powstaje po zakończeniu zadania: `PrinterSession` zbiera bajty, a `Complete()` zwraca strony jako PNG oraz listę diagnostyk (z przesunięciem bajtu). To nie jest podgląd na żywo.

| Profil | Zakres | Uwagi |
|---|---|---|
| MPS-801 | adres wtórny 0 i 7, tryb tekstowy i biznesowy, grafika bitowa `CHR$(8)` z powtórzeniami `CHR$(26)`, pozycjonowanie `CHR$(16)` i `ESC CHR$(16)`, odwrócenie, cudzysłów | kroje znaków to własne przybliżenia 5×7, nie ROM drukarki |
| MPS-803 | podzbiór z instrukcji: 80 kolumn tekstu (6 lub 8 LPI), 480 kolumn grafiki, tryby lokalne | instrukcja jest niespójna co do odstępu w grafice (9 LPI w tekście, 7/72 cala w dodatku A); przyjęto dodatek A |
| Star NL-10 z kartridżem Commodore | podzbiór wyprowadzony z VICE: grafika 7-pinowa, `ESC K/L/Y/Z`, tryby CBM i ASCII | **niezweryfikowany**: instrukcji kartridża nie ma; nie wnioskuj z niego o ogólnej zgodności ESC/P |
| Epson FX-80 i FX-100 | znaki sterujące, rozmiary i style znaków, tabulatory, margines, długość formularza, grafika `ESC K/L/Y/Z/*/^`, własne znaki w RAM, zestawy krajowe | brak ROM-u znaków: `ESC :` kopiuje przybliżenie |
| Commodore 1520 | adresy wtórne 0–7: tekst, ruch i rysowanie, cztery pisaki, rotacja, kreskowanie, reset | czcionka z kresek to przybliżenie; papier obcięty do 96 mm |

Nieznana sekwencja `ESC` o nieznanej długości kończy parsowanie z błędem, bo nie da się bezpiecznie odzyskać synchronizacji. Tryb `Strict` przerywa już na pierwszym błędzie.

## Drukarka na magistrali IEC (C64, VIC-20, Plus/4)

`IecPrinter` jest urządzeniem `ICbmIecDevice` obok stacji 1541 (urządzenie 8). Jest podłączona w C64, VIC-20 i wszystkich modelach Plus/4, C16 i C116. VIC-20 i Plus/4 używają wspólnej sesji `CbmEmulatorSession` (jeden kod: `CbmEmulatorSession.Printer.cs`), C64 ma własną sesję. Słucha tylko: zapamiętuje bajty każdego kanału (nazwa wysłana przez `OPEN` nie jest wydrukiem), a `Render()` składa z nich strony. Zadanie jest renderowane od nowa przy każdym zapisie, więc parsery zostają bez zmian, a w czasie drukowania nic nie kosztuje.

| Profil | Numer urządzenia | Papier |
|---|---|---|
| `mps801`, `mps803`, `nl10`, `fx80` | 4 | A4 |
| `fx100` | 4 | szeroki fan-fold (381 mm) |
| `1520` (ploter) | 6 | A4, pas 96 mm |

Użycie w BASIC-u: `OPEN4,4` (adres wtórny 7 = tryb biznesowy: `OPEN4,4,7`), `PRINT#4,"TEKST"`, `CLOSE4`. Ploter: `OPEN6,6,1`, `PRINT#6,"D40,-40"`.

- **Interfejs:** panel „Drukarka (IEC)” w widoku C64, VIC-20 i Plus/4: wybór drukarki, licznik bajtów, „Zapisz wydruk…” (strony PNG `nazwa-0001.png`…) i „Nowa kartka”.
- **MCP:** rozszerzenia `printer-mps801`, `printer-mps803`, `printer-nl10`, `printer-fx80`, `printer-fx100`, `printer-1520` w `set_expansion` (po jednym naraz, bez resetu maszyny); stan w polu `printer`; akcje `printer_save` (`filePath` to nazwa bazowa) i `printer_clear`. Drukarka jest zapamiętywana razem z kafelkiem maszyny (`IEmulatorCopyExpansions`) i podłączana ponownie po przebudowie maszyny.
- **Limit zadania:** 4 MiB; reszta jest odrzucana, a status ma `overflowed`.

Ograniczenia:

- Tryb **Exact 1541** prowadzi magistralę linia po linii i nie ma urządzeń bajtowych, więc drukarka jest w nim niedostępna (rozszerzenie ma `available: false`, a `Reconfigure` do tego trybu z drukarką jest odrzucane).
- **PET** nie ma drukarki: jego napęd jest na magistrali IEEE-488, nie na IEC. Rozszerzenia `printer-*` nie ma w jego liście.
- VIC-20 i Plus/4 nie mają trybu Exact 1541, więc ograniczenie z poprzedniego punktu dotyczy tylko C64.
- VIC-20 i Plus/4 sprawdzono testami na prawdziwych KERNAL-ach (`OPEN4,4:PRINT#4,"HI":CLOSE4` daje 3 bajty; testy zależą od lokalnych ROM-ów) oraz w działającej aplikacji (strony PNG z MPS-801 na VIC-20 i z FX-80 na Plus/4).
- Zapis stanu maszyny nie obejmuje drukarki ani wydruku.
- Drukarka nie odpowiada na kanał stanu (nie ma `TryRead`): programy, które czytają jej status, nie dostaną odpowiedzi.
- Epson FX-80/FX-100 podłączony do IEC działa tu jak drukarka z interfejsem Commodore, który przekazuje bajty bez zmian; to uproszczenie, a nie model interfejsu.

## Drukarka w Kaypro

Kaypro II i 4 mają port równoległy Centronics: bajt trafia na port 08h, strob to impuls bitu 4 portu systemowego 1Ch, a gotowość drukarki odczytuje się z bitu 3 tego portu (tak robią rutyny LIST oryginalnego ROM-u 81-149C: `BIT 3,A` w `$05EC`, `SET 4,A` i `RES 4,A` w `$05FC`–`$0602`). Drukarka jest w sesji zawsze „podłączona”: `KayproParallelPrinter.Capturing` trzyma bajty w pamięci (limit 4 MiB, powyżej status ma `overflowed`), więc program CP/M, który drukuje (na przykład z włączonym `Ctrl+P`), nie czeka na zajętą drukarkę. Wcześniej bez ścieżki pliku drukarka była stale zajęta, a jedyny sposób odbioru bajtów (`SetOutputPath`) nie był nigdzie udostępniony.

- **Interfejs:** w widoku Kaypro licznik bajtów, „Zapisz wydruk…” (strony PNG) i „Nowa kartka”.
- **MCP:** `printer_save` i `printer_clear`, stan w polu `printer` (`deviceNumber` jest `null`: port równoległy nie ma adresu).
- **Profil:** zawsze Epson FX-80, bo z nim sprzedawano Kaypro; to założenie, nie pomiar. Kody innych drukarek (na przykład IBM lub Diablo) wydrukują się jako zwykły tekst z błędami nieznanych sekwencji `ESC`.
- **Poprawka magistrali:** przed tą zmianą emulator brał za strob bit 3, za gotowość bit 6, a za silnik napędu bit 4. ROM używa bitu 5 jako silnika (niski = włączony), bitu 6 jako dzwonka, bitu 3 jako gotowości drukarki i bitu 4 jako strobu, więc program drukujący (PIP, Ctrl+P) nigdy nie dostawał gotowej drukarki. Odczyt bitu 6 zwraca teraz stan dzwonka, a nie flagę drukarki.
- **Ograniczenia:** zapis stanu maszyny nie obejmuje wydruku; zmiana modelu (profilu) rozpoczyna nową kartkę. Strob liczy się na zboczu narastającym, po ustawieniu danych na porcie 08h.

## Podgląd wydruku

Gdy do komputera jest podłączona drukarka, obok monitora pojawia się karta **Wydruk** (pasek „Monitor | Wydruk” nad ekranem). W Kaypro jest ona zawsze, bo jego drukarka jest zawsze podłączona; w PET-ie i maszynach bez drukarki nie ma jej wcale. Karta jest w widokach C64, VIC-20, Plus/4 i Kaypro.

- **Strony:** podgląd pokazuje jedną stronę na raz, z przyciskami ◀ ▶ i napisem „Strona n z m”. Strony są rysowane od nowa tylko wtedy, gdy karta jest otwarta i zadanie się zmieniło (liczba bajtów lub drukarka), w tle, więc emulacja nie zwalnia.
- **Powiększenie:** „Cała strona”, „Szerokość strony”, 100% oraz − i + (25%, 50%, 75%, 100%, 125%, 150%, 200%, 300%, 400%); większą stronę przewija się suwakami. 100% to jeden piksel strony na jeden piksel ekranu.
- **Pełny ekran:** przycisk „Pełny ekran” otwiera okno bez ramki na cały ekran z tym samym podglądem; zamyka je Esc, F11 lub „Zamknij (Esc)”. Okno dzieli stan (stronę, powiększenie) z kartą.
- **Eksport:** „Eksportuj…” zapisuje całe zadanie: strony PNG (`nazwa-0001.png`…), jeden PDF (strona o rozmiarze papieru) albo surowe bajty, które wysłał program (`.prn`); format wybiera rozszerzenie. PDF osadza skompresowane piksele PNG bez zmian w przestrzeni indeksowanej, więc jest mniej więcej tak duży jak PNG. Sprawdzony w czytniku PDF Windows (`Windows.Data.Pdf`) i testem struktury (tablica `xref`).
- **Automatyzacja:** identyfikatory `MachineMonitorTab`, `MachinePrintoutTab`, `PrintoutPageImage`, `PrintoutPageText`, `PrintoutZoomText`, `PrintoutExportButton`, `PrintoutFullScreenButton`, `PrintoutStatusText`; stan zadania i zapis stron jest też w MCP (`printer`, `printer_save`).

Ograniczenia: podgląd jest migawką całego zadania (nie przewija się razem z drukowaniem), pokazuje papier jako białą kartkę bez perforacji i marginesów fizycznych, a eksport PDF nie ma tekstu do zaznaczania (strona jest obrazem). Tryb pełnoekranowy to okno maksymalizowane bez ramki, nie wyłączny tryb ekranu, więc pasek zadań może zostać widoczny.

## Czego nie wiemy

- Żaden parser nie był porównany z prawdziwą drukarką ani z wydrukiem referencyjnym z VICE. Testy są autorskie i ustalają tylko brak regresji.
- Znaki to przybliżenia; nie ma w repozytorium ROM-ów drukarek ani ich czcionek i nie wolno ich dodawać bez sprawdzenia prawa do rozpowszechniania.
- Surowy zapis nie zachowuje zmian adresu wtórnego IEC. Przy podłączeniu do maszyny adres wtórny jest znany, więc ten problem dotyczy tylko plików.

## Źródła

Szczegóły (sumy kontrolne dokumentów, przypięty commit VICE, rozbieżności w instrukcjach, dane wzorcowe testów) są w [printers-evidence.md](printers-evidence.md).

Instrukcje i dokumentacja, które posłużyły do implementacji (nie kopiujemy ich treści):

1. Commodore MPS-801 Printer User's Manual — <https://project64.c64.org/Hardware/Peripherals/mps801.txt>
2. Epson FX-80 User's Manual — <https://files.support.epson.com/pdf/fx80__/fx80__u1.pdf>
3. Commodore MPS-803 Printer User's Guide — <https://www.zimmers.net/anonftp/pub/cbm/manuals/printers/MPS-803_Printer_Users_Guide.pdf>
4. Commodore 1520 Printer/Plotter User's Manual — <https://www.zimmers.net/anonftp/pub/cbm/manuals/printers/CBM-1520-PrinterPlotter-Manual.pdf>
5. Star NL-10 Users Manual — <https://archive.org/details/smnl10um>
6. Sterowniki drukarek VICE (`drv-mps803.c`, `drv-nl10.c`, `drv-1520.c`) — tylko jako odniesienie do zachowania; VICE jest na licencji GPL-2.0-or-later, **żaden kod, ROM ani czcionka nie zostały skopiowane**.
