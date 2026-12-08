# Amiga 500: stan implementacji układów

## Cel i zakres

Ile z każdego układu Amigi 500 (PAL OCS) działa w emulatorze i czego brakuje. Opis zachowania jest w [amiga.md](amiga.md).

## Stan

obowiązuje. Aktualizacja: 2026-12-08.

## Układy

| Układ | Ile | Działa | Brakuje |
|---|---|---|---|
| **68000** (procesor) | **99,6%** (zmierzone) | instrukcje, flagi, liczba cykli | spowalniania przez układy graficzne; `STOP` odbiega w testach |
| **CIA 8520** ×2 | **100%** funkcji | porty, timery z wyjściami PB6/PB7, przerwania, TOD, port szeregowy, wejście FLAG (impuls indeksu stacji), pełny zapis stanu | dokładności co do cyklu; wyjście /PC nie jest wyprowadzone (brak portu równoległego) |
| **Gary** (dekodowanie adresów) | **100%** dekodowania A500 | RAM z odbiciami, ROM i jego nakładka po starcie, CIA w całym bloku, układy specjalne widoczne pod `$C00000`, instrukcja `RESET`, reset z klawiatury | nic w tym układzie; logika napędów jest w rdzeniu stacji, zob. wiersz Paula |
| **Kontroler klawiatury** | **100%** protokołu A500 | kody klawiszy, potwierdzanie, Caps Lock, sekwencja startowa, odzyskiwanie synchronizacji, przepełnienie bufora, Ctrl+Amiga+Amiga | bufor ma 256 kodów zamiast 10, żeby mieściło się wklejanie tekstu |
| **Agnus** (DMA, Copper, Blitter) | ~45% | Copper; Blitter (kopiowanie z przesunięciem i maskami, minterm, wypełnianie, tryb liniowy, BZERO, BBUSY i przerwanie BLIT); pozycja promienia; pobieranie obrazu | DMA sprite'ów i dźwięku; arbitraż slotów DMA dla Blittera i dysku (czas Blittera jest szacowany) |
| **Paula** (dźwięk, dysk) | ~35% | przerwania, prawy przycisk myszy; stacje DF0 i DF1 w rdzeniu (linie sterowania CIA-B, statusy CIA-A, obrót ścieżki MFM, DMA dysku: odczyt z synchronizacją i zapis z dekodowaniem do obrazu ADF) | **dźwięku**, portu szeregowego |
| **Denise** (obraz) | ~55% | paleta, tryby LoRes i HiRes, okna obrazu i pobieranie (DIWSTRT/DIWSTOP, DDFSTRT/DDFSTOP), przewijanie (BPLCON1, krok 2 punkty HiRes; w HiRes działają tylko trzy niższe bity każdego półbajtu), podwójna warstwa z PF2PRI, HAM, EHB, przeplot (LACE, LOF w VPOSR), obraz 640×512 | **sprite'ów** i ich priorytetów (PF1P/PF2P w BPLCON2) |

Autokonfiguracja rozszerzeń nie należy do Gary'ego: robią ją same karty, a pusta szyna odpowiada poprawnie (DiagROM widzi 0 kart).

Stacje DF0 i DF1 działają w module: wkładanie, wyjmowanie i zapis plików `.adf` (także przez MCP), z ochroną przed zapisem z atrybutu pliku. Zapis nigdy nie nadpisuje pliku zmienionego na zewnątrz. Nie ma joysticka, portu równoległego ani zegara czasu rzeczywistego.

## Skąd te liczby

- **68000:** 157 974 z 158 606 wektorów `SingleStep68000Tests` bez bitu trace (pomiar z chwilową zmianą testu, 2026-12-08). Wektory z bitem trace nie były oceniane, bo emulator obsługuje wyjątek śledzenia w tym samym kroku.
- **CIA, Gary, klawiatura:** „100%” znaczy wszystkie funkcje z powyższej listy, pokryte testami `AmigaCiaAndBusTests` i `AmigaInputTests`. DiagROM 2.0 przechodzi swoje sześć testów CIA, dekoduje klawisze i poprawnie wykrywa pamięć w obu profilach.
- **Agnus, Paula, Denise:** szacunek z listy funkcji układu, nie pomiar.
- **Blitter:** pokryty testami `AmigaBlitterTests` (kopiowanie z przesunięciem i maskami, minterm, zejście w dół, wypełnianie włączające i wyłączające, BZERO, linie we wszystkich ośmiu oktantach, SING, czas BBUSY i przerwanie, oczekiwanie Coppera na Blitter, zapis stanu). Czas trwania to szacunek w cyklach procesora, nie pomiar z układu.
- **Stacja dyskietek:** pokryta testami `AmigaFloppyTests` (kodowanie MFM i sumy kontrolne z ręcznie policzonymi bitami, odczyt przez rejestry jak w trackdisk, zapis z powrotem do obrazu, kroki, TK0, CHNG, WPRO, RDY, indeks na FLAG, podwójny zapis DSKLEN, zapis stanu). Moduł jest pokryty testami `AmigaModuleTests`: wkładanie i wyjmowanie, zapis tylko przy zapisie lub wysunięciu, plik zmieniony na zewnątrz daje plik `.conflict-*` i nigdy nie jest nadpisywany, dwie maszyny nie piszą do jednego pliku, zły rozmiar i rozszerzenie, ochrona z atrybutu, dyski po resecie, zmianie profilu i wczytaniu stanu, nieudane wczytanie stanu bez zmian, zamknięcie przy błędzie zapisu. Model ma jedną pozycję obrotu i jeden bufor ścieżki dla wybranego napędu; ścieżka zapisana jest dekodowana do obrazu dopiero po zakończeniu zapisu.
- **Denise:** pokryte testami `AmigaDeniseTests` i `AmigaDenisePlayfieldTests` (okna pionowe i poziome, pobieranie i liczba słów, przesunięcie (BPLCON1), podwójna warstwa z PF2PRI, HAM, EHB, przeplot z LOF, zapis i wczytanie stanu sprzed zmiany). Ręcznie niesprawdzone na prawdziwym sprzęcie ani w obrazie Kickstarta.
- Restartowanie licznika bitów portu szeregowego 8520 przy zmianie kierunku jest odtworzone z pamięci o zachowaniu układu, bez sprawdzenia w nocie katalogowej.

## Następne kroki

Workbench 1.3 bootuje z pliku ADF w działającej aplikacji (sprawdzone ręcznie, z lokalnym `kick13.rom`). Lokalny `kick204.rom` to DiagROM, więc sprawdzenie Kickstarta 2.04 wymaga prawdziwego pliku. Blitter działa, ale bez arbitrażu slotów DMA, więc wpływa to tylko na czas, nie na wynik.
