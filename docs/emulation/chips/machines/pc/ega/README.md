# IBM EGA

## Cel i zakres

Opis pamięci, rejestrów i rastra EGA w profilach PC/XT/AT. Implementacja znajduje się w [EgaAdapter](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Pc/EgaAdapter.cs). VGA rozszerza ten model w [VgaAdapter](../../../../../../src/Emulation/WpfApp4.Emu.Machines.Pc/VgaAdapter.cs).

## Stan

Obowiązuje. Tryby 0Dh, 0Eh, 0Fh i 10h sprawdzono sondami rejestrowymi oraz porównaniem rastra z 86Box. Pełna zgodność sprzętowa pozostaje częściowa.

## Zachowanie

- CRTC 0Ch/0Dh zatrzaskuje adres startowy przy pionowym powrocie. CRTC 18h i bit 4 rejestru 07h wyznaczają linię podziału, po której adres wraca do zera. EGA stosuje panning AC 13h w obu obszarach. Znaczenie bitu 5 AC 10h dla wyzerowania panningu należy do VGA.
- CRTC 08h/09h sterują początkiem i liczbą skanów w wierszu, 13h odstępem, a 17h adresowaniem bajtowym, słowowym i podstawianiem bitów skanu. Sekwenser 01h bit 2 przełącza ładowanie par płaszczyzn.
- Odczyt pamięci ładuje cztery zatrzaski. Tryb zapisu 1 kopiuje je do wybranych płaszczyzn. AC 12h maskuje płaszczyzny obrazu, a paleta AC 00h–0Fh przekazuje sześciobitowe kody koloru. Tryby 200-liniowe są wyświetlane z kolorami RGBI.
- Bit 0 wyjścia 3C2h wybiera porty CRTC 3B4h/3B5h/3BAh albo 3D4h/3D5h/3DAh.

## Walidacja

Testy `EgaRegisterTests` obejmują podział i panning, zatrzaśnięcie adresu na granicy retrace wraz z odtworzeniem migawki, adresowanie słowowe, skany, zatrzaski i mapę płaszczyzn. `PcEgaPaletteTests` sprawdza sześciobitowe kolory w warstwie obrazu. `EgaPerformanceTests` mierzy pamięć i raster w Release.

Sondy uruchomiono w aplikacji przez `emulator_control` z profilem `pc5150-ega`, obrazami testowymi w pamięci roboczej i akcją `screenshot`. Te same obrazy uruchomiono w 86Box 7.0 z rewizji [b3c6cbd2](https://github.com/86Box/86Box/tree/b3c6cbd257d996c703d42771e6b968595536e399), na maszynie IBM AT z EGA. Po sprowadzeniu wysokości zrzutów do rastera 86Box zgodność wyniosła 256000/256000 pikseli dla 0Dh i 0Eh oraz 224000/224000 dla 0Fh i 10h. Sonda 0Fh używa palety kolorowej, więc nie sprawdza fizycznego monitora monochromatycznego.

Wektory sond używają CRTC 18h=64h, AC 13h=03h, AC 12h=0Fh (05h dla 0Fh), GC 05h=00h, 06h=05h, 08h=FFh i sekwensera 04h=06h. Wzorce słów w płaszczyznach 0–3 to AA55h, F00Fh, 33CCh, 0FF0h. W 0Fh/10h sekwenser 01h=05h i CRTC 17h=8Bh sprawdzają ładowanie par i adresowanie słowowe. Test jednostkowy sprawdza osobno niezerowy adres startowy i podział.

Źródła odniesienia to [IBM EGA Technical Reference](https://www.minuszerodegrees.net/oa/OA%20-%20IBM%20Enhanced%20Graphics%20Adapter.pdf), [86Box EGA](https://github.com/86Box/86Box/blob/b3c6cbd257d996c703d42771e6b968595536e399/src/video/vid_ega.c) i [86Box EGA render](https://github.com/86Box/86Box/blob/b3c6cbd257d996c703d42771e6b968595536e399/src/video/vid_ega_render.c). Porównano zachowanie i rejestry, bez kopiowania kodu 86Box.

Pomiar Release, po rozgrzaniu, najlepszy z pięciu przebiegów, bez tieringu. Raster 100 klatek zajmował 12,89 ms dla 320×200, 25,80 ms dla 640×200 i 44,69 ms dla 640×350, bez alokacji. Odczyt i zapis pamięci 1 mln razy zajmował 17,26 ms w tekście i 31,58 ms w grafice, 0 B. Poprzedni model uzyskał odpowiednio 10,46 i 29,13 ms, bez ładowania wszystkich zatrzasków w tekście.

Pomiar pełnego renderera dla tych samych trzech rastrów dał 72,85 → 52,75 ms, 85,77 → 65,55 ms i 105,04 → 85,14 ms na 100 klatek. Obie wersje alokowały 0 B w mierzonym przebiegu.

## Ograniczenia

Raster jest składany z bieżących rejestrów. Zmiany palety w trakcie pojedynczej linii, overscan, migotanie i model analogowego monitora nie są odtwarzane. Tekst korzysta ze stałej siatki 80×25. Tryby zgodności CGA w EGA i rozmiary fizycznych wersji pamięci EGA wymagają dalszej weryfikacji.

## Powiązane materiały

[Karta PC](../../../../machines/pc.md), [checklista układów](../../../checklist.md).
