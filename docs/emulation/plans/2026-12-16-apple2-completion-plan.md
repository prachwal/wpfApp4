# Plan dokończenia Apple II

**Status:** 13.6 complete; live Release MCP verification passed on 2026-12-16.  
**Zakres bazowy:** Apple II 48K (`apple2-48k`), płyta Rev. 1 oryginalnego Apple II  
**Właściciel wdrożeń:** Luna, po zamkniętym przeglądzie projektowym Sol i Terra

## Cel

Doprowadzić istniejący Apple II 48K do użytecznego zestawu z epoki. Plan obejmuje pełną grafikę tekst/lo-res/hi-res, dźwięk głośnika, wybór i trwałość firmware, sprawdzenie już istniejącego debuggera/CRT, Disk II z dwoma napędami oraz wybrane opcjonalne karty. Nie zakłada dodania II Plus ani IIe.

## Stan wyjściowy

Rdzeń 6502, 48 KiB RAM, monitor/BASIC zależne od lokalnego ROM-u, kaseta WAV, Game I/O z paddle, szyna 8 slotów oraz opcjonalna Language Card są już zaimplementowane. Ekran emituje tekst. Głośnik jedynie przełącza stan. Bus kart istnieje, lecz nie ma jeszcze Disk II ani hostowego katalogu jego mediów. Stan opisuje [karta Apple II](../machines/apple2.md).

Audyt Sol/Terra wykrył rozbieżności checklisty. `cpuRamDebugger` było oznaczone jako brakujące, choć sesja udostępnia rejestry, kroki, breakpointy, disassembly, odczyt i zapis RAM. Panel debuggera oraz MCP `debug_inspect` i `debug_read_memory` zostały następnie sprawdzone w działającej aplikacji, więc status zmieniono na implemented. `crtScanlinesAndAspect4x3` pozostaje częściowe. MCP potwierdził ustawienie Fit 4:3 i scanlines, a zrzut pokazał linie, lecz dokładne proporcje obrazu wymagają dalszej oceny. `wavAudioRecording` oznacza nagrywanie wyjścia audio maszyny, a nie kasetę WAV, która już działa, więc ustawiono brak.

Weryfikacja 13.3 z 2026-12-23 potwierdziła panel CPU, odczyt RAM przez MCP,
zapis RAM w testach sesji i bezpieczny `Peek`. Zrzut MCP pokazał scanlines
oraz obraz Fit 929×697 DIP w obszarze z bocznymi marginesami. Ramka 280×192
otrzymuje nominalne 4:3 przy PAR 32:35. Brak sprzętowego modelu overscan.
Wyniki nagrywania PCM głośnika potwierdzają testy audio sesji i WAV.
Szczegóły znajdują się w [karcie Apple II](../machines/apple2.md).

## Wkład projektowy

- **Sol — zakończone.** Projekt grafiki/NTSC, PCM głośnika, wyboru ROM-u oraz audytu debugger/CRT. Punktem odniesienia obrazu i audio jest rewizja 1. Raport zaleca najpierw renderowanie tekstu i trybów, potem kolor artefaktowy hi-res. Audio ma być deterministyczne i niezależne od dostępności urządzenia WinMM.
- **Terra — zakończone.** Projekt Disk II, nośników, zapisu stanu i kart. Wykorzystać istniejący `IApple2ExpansionCard` i bus, dodać integrację katalogu kart, obsługę dwóch napędów i bezpieczny zapis przez blokady plików. Programmer's Aid to lokalny ROM płyty pod `$D000`, nie karta slotowa.

## Kolejność wdrożeń

Wszystkie pozycje niżej są przypisane Lunie w trackerze, po obu projektach.

1. **Zweryfikować checklistę, debugger i CRT** (`13.3`). Sprawdzić UI/MCP, brak skutków ubocznych `Peek`, zapis RAM, proporcje 4:3 i scanlines. Rozróżnić nagrywanie audio maszyny od zapisu kasety. Skorygować statusy wyłącznie po testach.
2. **Grafika** (`13.4`). UI, PNG i MCP już korzystają ze wspólnej ramki i trybu tekstowego. `13.4.1` uzupełnia ten tor o fallback 7×8, tak aby tekst zawsze mieścił się w stałej ramce 280×192 także bez lokalnego ROM-u znaków. `13.4.2` dodaje lo-res 40×48 na obu stronach. `13.4.3` dodaje hi-res 280×192 i przeplot adresów. `13.4.4` łączy tryby przez `$C050–$C057` i mixed mode z tekstem od linii 160. `13.4.5` dodaje uproszczone sześć kolorów artefaktowych hi-res Rev. 1 według fazy kolumny, D7 oraz sąsiednich pikseli. Cyklowy przebieg kompozytowy pozostaje poza zakresem. Każdy etap ma testy mapowania/wyjścia, a renderer jest mierzony w Release przed i po.
3. **Głośnik** (`13.5`, zaimplementowane). Przełącznik `$C030–$C03F` przekazuje cykl CPU do deterministycznego generatora 44,1 kHz mono PCM z buforem o stałym rozmiarze i filtrem wygaszającym klik. Sesja korzysta ze wspólnego WinMM i `IWavRecordingSession`; WAV działa bez urządzenia audio. Testy obejmują częstotliwość i czas tonu WAV, klik, wyciszenie wyjścia, czyszczenie kolejki audio przy pauzie/reset/restore i niezależność od kasety `$C020`.
4. **Firmware i Programmer's Aid** (`13.6`, zakończone). Zachować `apple2-48k`, wybór diagnostyki lub lokalnego ROM-u 8 KiB, wskazać aktywne firmware i zapisać ustawienia per kopia. Złożyć cztery strony `$E000/$E800/$F000/$F800`. Opcjonalny ROM Programmer's Aid 2 KiB mapować od `$D000` z priorytetem bankowanego RAM Language Card. Testy Release obejmują rozmiary, kolejność stron, odczyt mapy, Language Card i zachowanie po PowerCycle. Runtime MCP potwierdził narzędzie `machine_firmware`, import wszystkich stron i lokalnego Programmer's Aid, odczyt ROM-u pod `$D000` oraz wejście z `*` do promptu `>` przez `Ctrl+B` i Return. Zrzut UI potwierdził panel wyboru i polskie etykiety.
5. **Disk II** (`13.7.3`, bazowa ścieżka 16-sektorowa `.do`/`.po`). Slot 6 ma parę PROM P5/P6 z dokładną walidacją, cyklowy sekwencer, fazy/głowicę, silnik i dwa napędy. Nośniki `.do` DOS order i `.po` ProDOS order mają po 140 KiB, są kodowane/dekodowane jako 6-and-2, korzystają z `IMediaHolder`, `MediaLocks` i `MediaFileVersion`; stan obejmuje kartę, obrazy obu napędów i ochronę przed konfliktem pliku. Testy Release obejmują parę firmware, rotację/sekwencer, round-trip obu porządków i przywrócenie nośnika. Runtime MCP Debug potwierdził lokalne PROM-y 341-0027/0028 oraz wstawienie, status i wysunięcie testowego `.do` na kopii maszyny. Brak lokalnego obrazu DOS, więc boot oraz guest `SAVE`/`LOAD` pozostają niezweryfikowane.
6. **DOS 3.2 Disk II 13-sector** (`13.7.4`, opcjonalna zgodność historyczna). Ścisła para PROM 341-0009/0010 wybiera profil 13-sektorowy. Raw `.d13` ma dokładnie 35 × 13 × 256 = 116 480 B w kolejności DOS. Osobny kodek 5-and-3 zapisuje 13-sektorową geometrię i fizyczne IDs sektorów `0,A,7,4,1,B,8,5,2,C,9,6,3`; nie współdzieli kodeka 6-and-2. Testy Release wykorzystują syntetyczne obrazy i walidują round-trip oraz niezgodność profilu/nośnika. Bootstrap syntetycznego sektora przeszedł z lokalnymi PROM-ami 13- i 16-sektorowymi. Test zapisu `.d13` sprawdza odzyskanie zmienionego sektora z zakodowanej ścieżki oraz kopię `.bak`. MCP odmówiło połączenia, a uruchomienie aplikacji z powłoki nie było dozwolone. Boot DOS 3.2 i guest `SAVE`/`LOAD` nie zostały potwierdzone na zweryfikowanym obrazie. Nie deklarować `.nib` ani WOZ.
7. **Karty drukarki i RS-232** (`13.8`). `13.8.1` dodaje Apple Parallel Printer card do slotu 1, rejestry latch `$C090` i wymuszony STROBE `$C092`, hostowy profil FX-80 oraz MCP status/eksport. Testy bez ROM-u potwierdzają bajty, CR/LF i form feed. Brak lokalnego PROM-u 341-0019 oznacza, że firmware karty i `PR#1` pozostają niedostępne. `13.8.2` dodaje Super Serial Card do slotu 2, dekodowanie 6551 pod `$C0A8–$C0AB`, baud/framing, pętlę lokalną, IRQ procesora, wspólny ROM `$C800–$CFFF` z uwolnieniem przez `$CFFF` oraz hostowy port przez wspólne serial MCP. Opcjonalny ROM użytkownika musi mieć 2 KiB; brak 341-0065 oznacza, że `PR#2`/`IN#2` i firmware karty nie są zweryfikowane. Testy/build Release przechodzą, live runtime MCP pozostaje do sprawdzenia. `13.8.3` dodaje odrębną kartę Apple Silentype do slotu 1, wybór i trwałość lokalnego 2 KiB ROM-u 341-0039-00 oraz mapowanie `$C100` i C800 z współdzielonym wyborem właściciela i zwolnieniem przez `$CFFF`. Manual potwierdza slot 1, obecność ROM-u C800, konflikt z kartą C800 w niższym sąsiednim slocie oraz `PR#1`/`IN#1`. Bez sprawdzonej mapy sygnałów nie emulujemy interfejsu kabla, bufora ani mechanizmu i nie udajemy hostowego wydruku; guest `PR#1`/`IN#1` pozostaje niezweryfikowany. Testy Release weryfikują parowanie wyboru C800 z SSC w slocie 2 i odrzucanie złego rozmiaru ROM-u. ROM pozostaje poza repo. Status jest częściowy. `13.8.4` uzupełnia kontrakt MCP o `printer_raw` (Base64), statusy expansion/drukarki/serial, status ROM-ów SSC/Silentype oraz akcje `card_select_rom`/`card_clear_rom`; testy kontraktu sprawdzają narzędzia MCP oraz media Disk II. Etykiety statusu ROM są lokalizowane. Live UI/MCP, testy pętli terminalowej w aktualnym app i przepływ danych na uruchomionej maszynie pozostają do weryfikacji, bo wbudowany endpoint odmawia połączenia i WpfApp4 nie może być uruchomione z powłoki.

## ROM-y Disk II dostępne lokalnie

Użytkownik dostarczył cztery pliki i potwierdzono, że każdy ma 256 bajtów. Należy zachować je jako lokalne firmware użytkownika, poza śledzonymi plikami projektu:

| Wariant | PROM | Plik źródłowy |
|---|---|---|
| 13 sektorów | P5, `341-0009` | `Apple Disk II 13 Sector Interface Card ROM P5 - 341-0009.bin` |
| 13 sektorów | P6, `341-0010` | `Apple Disk II 13 Sector Interface Card ROM P6 - 341-0010.bin` |
| 16 sektorów | P5, `341-0027` | `Apple Disk II 16 Sector Interface Card ROM P5 - 341-0027.bin` |
| 16 sektorów | P6, `341-0028` | `Apple Disk II 16 Sector Interface Card ROM P6 - 341-0028.bin` |

Źródłem są pliki pod `C:\Users\przem\Downloads\`. Implementacja ma walidować parę i rozmiar oraz oznaczać brak firmware. Nie rozszerzać reklamowanej zgodności na `.nib`, WOZ, copy protection ani inną geometrię bez osobnego projektu i testów.

## Weryfikacja wspólna

- Dodać testy xUnit w projektach testowych Apple II dla busu, sesji i modułu zgodnie ze zmianą.
- Hot path CPU/bus/render/audio nie może alokować per cykl. Zmiany gorącej ścieżki mierzyć w Release przed i po według skill `emulation-performance`.
- Zaktualizować `machine-capabilities-checklist.json`, `machines-roadmap.md`, [kartę Apple II](../machines/apple2.md) i MCP coverage, jeśli zmieni się publiczne zachowanie.
- Zweryfikować zrzut UI i zachowanie MCP w działającej aplikacji. Test ROM/DOS wykonać tylko na lokalnym obrazie użytkownika.
- Zakres bazowy nie obejmuje ochrony przed kopiowaniem, WOZ/NIB, zaawansowanego oscyloskopowego modelu composite ani nieokreślonych kart zgodności.

## Źródła techniczne

- [Apple II Reference Manual](https://apple2history.org/dl/Apple_II_Redbook.pdf)
- [Zmiany rewizji Apple II](https://www.apple2history.org/history/ah04/)
- [Enhancing Your Apple II, Vol. 1](https://vintageapple.org/apple_ii/pdf/Enhancing_Your_Apple_II_Vol._1_1982.pdf)
- [MAME Apple II memory map](https://github.com/mamedev/mame/blob/master/src/mame/apple/apple2.cpp)
- [Apple II Level II Service Manual](https://www.digibarn.com/friends/curbow/Apple2Level2ServiceMan1981.pdf)
- [Disk System Internals](https://github-wiki-see.page/m/mikedaley/web-a2e/wiki/Disk-System-Internals)
- [Copy II Plus 5.0 — DOS 3.2 track order and format](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/applications/copy_ii_plus/Copy_II_Plus_5.0_Manual_alt.pdf#page=90)
- [Beneath Apple DOS — 5-and-3 encoding](https://mirrors.apple2.org.za/Apple%20II%20Documentation%20Project/Books/Beneath%20Apple%20DOS.pdf#page=27)
