# Amiga 500 (`amiga`)

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md). Stan układów: [amiga-chip-status.md](../../chips/amiga-500/README.md).

Projekt: `src/Emulation/WpfApp4.Emu.Machines.Amiga`, moduł `src/Modules/WpfApp4.Modules.Amiga`. Sprite'y są w `main` od
commita `34e4387`. Obraz bez sprite'ów ma testy z sumami kontrolnymi
(`AmigaDenisePinnedOutputTests`); muszą przechodzić bez zmian. Źródło: Amiga Hardware Reference Manual (HRM).

## A1. Dźwięk Pauli (wymaga S2)

**Pliki:** nowy `AmigaPaulaAudio.cs`, `AmigaCustomChips.cs`, `AmigaMachine.cs`, sesja i view model modułu, testy
`AmigaPaulaAudioTests.cs`.

**Rejestry:** kanał x pod `$0A0 + x*$10`: LCH +0, LCL +2, LEN +4 (słowa, 0 = 65536), PER +6 (takty zegara kolorów
3546895 Hz, 0 = 65536), VOL +8 (0..64), DAT +$A. DMACON bity 0–3 i DMAEN. INTREQ bity 7–10.

**Zachowanie:**
- Start DMA: zatrzaśnij LC i LEN, zgłoś AUDx (program wpisuje wtedy następne LC/LEN). Co okres jeden bajt ze znakiem,
  najpierw starszy. Po LEN słowach ponownie wczytaj LC/LEN i zgłoś AUDx.
- DMA wyłączone: zapis CPU do AUDxDAT gra dwa bajty i zgłasza AUDx; powtarza, dopóki przerwanie jest obsługiwane,
  staje, gdy AUDx w INTREQ nadal jest ustawione na końcu słowa.
- Przy DMA okres poniżej 113 działa jak 113 (`ponytail:`).
- ADKCON bity 0–3: słowa kanału x modulują głośność kanału x+1, a x milczy; bity 4–7: okres; oba naraz: słowa na
  zmianę głośność i okres. Kanał 3 niczego nie moduluje.
- Miks: lewy = kanały 0 i 3, prawy = 1 i 2, próbka razy głośność. Filtr diody: niski stan CIA-A PA1 włącza filtr
  dolnoprzepustowy jednobiegunowy około 3,2 kHz (`ponytail:`).

- [x] Testy: kolejność bajtów i okres; ponowne wczytanie i przerwanie; tryb CPU; obcięcie głośności do 64; modulacja
  głośności i okresu; lewy/prawy; migawka w środku próbki.
- [x] Wszystkie kanały bez pracy: cisza nadal powstaje.
- [x] Moduł: `IWavRecordingSession`, ustawienia dźwięku użytkownika, stereo PCM i nagrywanie MCP WAV.

**Odbiór:** DiagROM (`kick204.rom`) test dźwięku; nagraj WAV przez MCP i sprawdź, że kanały 0/3 są z lewej.

**Weryfikacja źródła:** rejestry AUDx i cztery 8-bitowe kanały są zgodne z *Amiga Hardware Reference Manual*, rozdział
Audio (wyd. 3, s. 278–280): [PDF HRM](https://www.ikod.se/wp-content/uploads/2020/08/Amiga_Hardware_Reference_Manual_3rd_Edition.pdf).
Implementacja A1 i testy jednostkowe są gotowe. Moduł Amigi: 48/48 testów; build rozwiązania: 0 ostrzeżeń i błędów.
Odbiór runtime w bieżącym wydaniu Release przez wbudowany MCP potwierdził start A500 PAL OCS 512 KiB z `kick13.rom`
i dojście do ekranu wkładania dysku Workbench. Zrzut kontrolny: `roms/amiga/archive-v39/runtime-boot.png` (plik ignorowany).
To nie potwierdza testu dźwięku DiagROM ani kanałów stereo w WAV; do odbioru A1 nadal potrzebny jest DiagROM i nagranie.

## A2. Port szeregowy Pauli

**Pliki:** nowy `AmigaPaulaSerial.cs`, `AmigaCustomChips.cs`, CIA-B w maszynie, sesja i panel modułu, `AGENTS.md`
(lista maszyn z portem szeregowym).

**Rejestry:** SERDAT `$030` (dane i bit stopu), SERPER `$032` (bit 15 = 9 bitów danych, 14–0 dzielnik,
baud = 3546895/(n+1)), SERDATR `$018` (15 OVRUN, 14 RBF, 13 TBE, 12 TSRE, 11 poziom RXD, 9–8 stop/dane9, 7–0 dane).
INTREQ bit 0 TBE (bufor przeszedł do rejestru przesuwnego), bit 11 RBF. RBF w SERDATR odbija RBF w INTREQ; skasowanie
RBF kasuje OVRUN. ADKCON bit 11 (UARTBRK) trzyma TXD nisko. CIA-B PRA: 7 /DTR, 6 /RTS (wyjścia), 5 /CD, 4 /CTS, 3 /DSR
(wejścia, aktywne zero); bity 2–0 należą do portu równoległego i zostają wysoko.

**Połączenie:** jak w module Kaypro lub VIC-20: `IEmulatorSerialController`, panel, MCP `serial_attach`, `serial_send`,
`serial_read`, `serial_clear`, `serial_configure`. Reguły zgody na sieć bez zmian.

- [x] Testy: pętla zwrotna, oba przerwania, przepełnienie, 9 bitów, czas znaku z SERPER, migawka.
- [x] Nic nie podłączone i nic do wysłania: 0 B alokacji, sparowany pomiar Release poniżej 1% narzutu względem konfiguracji bez urządzenia.

Testy rejestrów i transport bajtowy działają; wspólny panel/MCP podłącza urządzenia do Pauli. Sparowany pomiar Release:
490,690 ms z portem bezczynnym wobec 486,024 ms bez urządzenia na 500 klatkach (0,96% narzutu, 0 B).
Odbiór `SER:` w Workbenchu pozostaje
otwarty. Obecny kontrakt wspólnego kabla przenosi bajty 8-bitowe; tryb
9-bitowy jest pokryty w rejestrach i emulatorowym interfejsie ramki, ale nie jest zachowany przez panelowe urządzenia.
Odbiór systemowy wymaga jeszcze bootowalnego obrazu Workbencha; Kickstarty nie są śledzone w repozytorium.

**Odbiór:** po udostępnieniu obrazu Workbencha: `serial_attach loopback`, potem terminal; w Workbenchu `SER:` odbiera echo.

## A3. Joystick

**Pliki:** `AmigaCustomChips.cs` (JOY1DAT), CIA-A, sesja i view model modułu (`set_joystick`).

**Rejestry:** JOY0DAT `$00A` (port 1, tam siedzi mysz), JOY1DAT `$00C` (port 2). Joystick cyfrowy: prawo = bit 1,
lewo = bit 9, dół = bit 0 XOR bit 1, góra = bit 8 XOR bit 9. Ogień: CIA-A PRA bit 7 (port 2), bit 6 (port 1), aktywne
zero.

- [x] Test na każdy kierunek i skos (odczytaj bity tak, jak robi to gra) oraz ogień.
- [x] Checklista `gamepadJoystickMapping`; MCP `set_joystick` trzyma stan do `buttons: []`.

Porty 1/2 wystawiają kierunki w JOY0DAT/JOY1DAT i aktywne-niskim poziomie ogień na CIA-A PA6/PA7. MCP zachowuje
przyciski do jawnego wyczyszczenia; testy jednostkowe sprawdzają wszystkie kombinacje kierunków, skosy, ogień oraz
powrót portu 1 do licznika myszy po zwolnieniu kierunków. Odbiór DiagROM pozostaje otwarty.

**Odbiór:** DiagROM, test joysticka.

## A4. Drobne braki z recenzji

Każdy punkt ma własny test i osobny commit.

- [x] Kolizje w HiRes próbkują oba piksele HiRes pod pikselem sprite'a (`AmigaDenise.Sprites.cs`).
- Test `HiresSpriteCollisionSamplesBothDotsUnderTheSpritePixel` przeszedł. Release: 3,934 ms (kolizje wyłączone) i 4,759 ms (kolizje włączone), 8 sprite'ów / 3 klatki, 0 B; wcześniejszy pomiar bazowy wynosił ok. 3,9 ms.
- [x] Kolizje są obcięte do poziomego okna obrazu.
- Test `SpriteAndPlayfieldCollisionsAreClippedToTheHorizontalWindow` sprawdza CLXDAT bit 0, kolizję sprite–playfield i sprite–sprite poza oknem oraz po jego rozszerzeniu. Release: 3,934 → 4,130 ms (CLXCON 0), 4,759 → 4,785 ms (wszystkie plany), 8 sprite'ów / 3 klatki, 0 B.
- [x] OCS pokazuje sprite'y w linii dopiero po zapisie BPL1DAT: ograniczenie opisane w `amiga.md`; emulacja nie modeluje jeszcze tego warunku. **[ZE ŹRÓDEŁ]**
- [x] Wskaźniki bitplanów i modula z nieparzystym bitem są maskowane.
- [x] HAM uwzględnia piksele pobrane przed x=0, które ustawiają kolor trzymany dla pierwszego widocznego piksela.
- Test `HamCarriesHeldColourFromFetchedPixelsLeftOfFrame` przechodzi; Release DDFSTRT $18, best-of-5: 0,860 → 0,831 ms / 3 klatki (w granicach szumu), 0 B.
- [x] Bez DMA bitplanów w wygaszaniu pionowym; pionowe okno działa jak przerzutnik (start/stop), nie porównanie
  zakresu. **[ZE ŹRÓDŁA]**
- Testy latcha, VBLANK, overscanu i odtworzenia migawki przechodzą (227/227 testów Amigi). Release, best-of-5, ms / 3 klatki: LoRes 1 plane 0,488 → 0,488; LoRes 5 planes 0,662 → 0,664; HiRes 4 planes 1,060 → 1,047; 0 B.
- [x] Testy: bramka DMAEN+SPREN (także wyłączenie w środku sprite'a), zapis rejestrów sprite'a przez układy,
  priorytet w podwójnej warstwie.
- AmigaSpriteDmaIntegrationTests sprawdza DMACON, rejestry SPR0PT przez magistralę i zatrzymanie pobierania w środku sprite'a; DualPlayfieldPf1IsInFrontUnlessPf2PriorityIsSet sprawdza PF2PRI. Cały pakiet Amigi: 231/231.
- [x] Teksty: `Amiga_Limitations` mówi, że kolizje są „wykrywane”, nie „rysowane”; po polsku „sprite'y”; dokumenty nie
  nazywają początku sprite'a (HSTART − $80) wątpliwym.
- Amiga_Limitations w obu językach opisuje audio, joysticki, sprite'y i kolizje zgodnie z obecnym modelem; XML weryfikuje się poprawnie.
- [x] Szybki ruch myszy: ponad 127 jednostek w jednej klatce zawija 8-bitowe liczniki i wskaźnik cofa się. Kolejkuj
  ruch w sesji i oddawaj go po porcji na klatkę.
- `LargeHostMouseMotionIsDrainedInSignedSevenBitChunksPerFrame` sprawdza ruch ±300 pikseli i porcje nieprzekraczające 127.
- Oczekujący ruch jest częścią stanu sesji; `QueuedHostMouseMotionSurvivesSaveAndLoad` sprawdza, że zapis i odczyt nie
  zgubią pozostałych porcji ruchu.

## A5. Arbitraż slotów DMA (opcjonalne, na końcu)

Czas magistrali zabierany procesorowi przez bitplany, sprite'y, dźwięk, dysk, Copper i Blitter. Duża zmiana w gorącej
pętli. **Nie zaczynaj bez zgody użytkownika.** Najpierw krótki projekt (tabela slotów z HRM, sposób pomiaru).

Poza zakresem: ECS i AGA, port równoległy, zegar z A501.
