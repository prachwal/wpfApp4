# Amiga 500: stan implementacji układów

## Cel i zakres

Ile z każdego układu Amigi 500 (PAL OCS) działa w emulatorze i czego brakuje. Opis zachowania jest w [amiga.md](amiga.md).

## Stan

obowiązuje. Aktualizacja: 2026-12-08.

## Układy

| Układ | Ile | Działa | Brakuje |
|---|---|---|---|
| **68000** (procesor) | **99,6%** (zmierzone) | instrukcje, flagi, liczba cykli | spowalniania przez układy graficzne; `STOP` odbiega w testach |
| **CIA 8520** ×2 | **100%** funkcji | porty, timery z wyjściami PB6/PB7, przerwania, TOD, port szeregowy, wejście FLAG, pełny zapis stanu | dokładności co do cyklu; na FLAG nic jeszcze nie jest podłączone (brak stacji), a wyjście /PC nie jest wyprowadzone (brak portu równoległego) |
| **Gary** (dekodowanie adresów) | **100%** dekodowania A500 | RAM z odbiciami, ROM i jego nakładka po starcie, CIA w całym bloku, układy specjalne widoczne pod `$C00000`, instrukcja `RESET`, reset z klawiatury | logiki silnika stacji (dojdzie razem ze stacją) |
| **Kontroler klawiatury** | **100%** protokołu A500 | kody klawiszy, potwierdzanie, Caps Lock, sekwencja startowa, odzyskiwanie synchronizacji, przepełnienie bufora, Ctrl+Amiga+Amiga | bufor ma 256 kodów zamiast 10, żeby mieściło się wklejanie tekstu |
| **Agnus** (DMA, Copper) | ~35% | Copper, pozycja promienia, pobieranie obrazu | **Blittera**, DMA sprite'ów, dysku i dźwięku |
| **Paula** (dźwięk, dysk) | ~25% | przerwania, prawy przycisk myszy | **dźwięku**, **stacji dyskietek**, portu szeregowego |
| **Denise** (obraz) | ~20% | paleta, tryby 320 i 640 | **sprite'ów**, przewijania, okna obrazu, HAM i EHB, dwóch warstw, przeplotu |

Autokonfiguracja rozszerzeń nie należy do Gary'ego: robią ją same karty, a pusta szyna odpowiada poprawnie (DiagROM widzi 0 kart).

W ogóle nie ma stacji dyskietek, joysticka, portu równoległego ani zegara czasu rzeczywistego.

## Skąd te liczby

- **68000:** 157 974 z 158 606 wektorów `SingleStep68000Tests` bez bitu trace (pomiar z chwilową zmianą testu, 2026-12-08). Wektory z bitem trace nie były oceniane, bo emulator obsługuje wyjątek śledzenia w tym samym kroku.
- **CIA, Gary, klawiatura:** „100%” znaczy wszystkie funkcje z powyższej listy, pokryte testami `AmigaCiaAndBusTests` i `AmigaInputTests`. DiagROM 2.0 przechodzi swoje sześć testów CIA, dekoduje klawisze i poprawnie wykrywa pamięć w obu profilach.
- **Agnus, Paula, Denise:** szacunek z listy funkcji układu, nie pomiar.
- Restartowanie licznika bitów portu szeregowego 8520 przy zmianie kierunku jest odtworzone z pamięci o zachowaniu układu, bez sprawdzenia w nocie katalogowej.

## Następne kroki

Do uruchomienia Workbencha potrzeba przede wszystkim Blittera i stacji dyskietek, a także prawdziwego Kickstartu (lokalny `kick204.rom` to DiagROM).
