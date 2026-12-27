# Stan prac na przerwę — 2026-12-23

Prace wstrzymane na życzenie użytkownika. Dokument zapisuje stan trackera w chwili odczytu. Statusy pozostają bez zmian. Lista obejmuje wyłącznie pozycje końcowe zwrócone przez tracker.

## Podsumowanie

- done: 195
- review: 19
- in progress: 4
- none: 11
- cancelled: 1

## Ostatni etap 80286

[Raport AT/5170](../pc-at-5170-acceptance.md) zawiera wyniki i polecenia weryfikacji. Ostatnie zapisane zmiany obejmują korektę czasów adresowania [a28104be](https://github.com/prachwal/wpfApp4/commit/a28104be), kontynuację REP [ae27deb0](https://github.com/prachwal/wpfApp4/commit/ae27deb0), model transferów magistrali [a2dd4975](https://github.com/prachwal/wpfApp4/commit/a2dd4975) oraz warunkowe powtórzenia [501f75d5](https://github.com/prachwal/wpfApp4/commit/501f75d5).

Testy CPU i PC w Release oraz rozruch FreeDOS 1.4 przez MCP przeszły. Po ostatnim etapie Dhrystone exact osiągnął 947,9/s, Landmark 5,593 MHz. Porównanie 86Box 7.0 dało 1671,8/s i 6,083 MHz. Tolerancja Dhrystone 5% pozostaje niespełniona. Fazy BIU i odświeżanie są przybliżone. TOPBENCH uruchomiono przez MCP, uzyskując score 19. Zadania 5.12 i 5.9 pozostają w review. Nie uznano pełnej zgodności cyklowej 8088/8086.

## Pozostałe dowody

[#48](https://github.com/prachwal/wpfApp4/issues/48) — [raport odbioru](peripheral-gaps/sord-mtx-issue-48-final-review.md). Brakuje potwierdzenia rozruchu oryginalnego systemu dyskowego FD-5, ROM-u opcjonalnej płytki SI-5, pełnej netlisty PI-5, pomiaru mechanizmu i BUSY PT-5, analogowego czasu READY FDX oraz oryginalnego sterownika i geometrii HDX. Próby lokalne i syntetyczne nie zastępują pomiarów sprzętowych.

5.10 — audyt bez zmian kodu i bez nowych testów. Historyczny wynik a8cd2f0e obejmował 230+119+490 testów zaliczonych i 10 pominiętych. Do sprawdzenia pozostają rozbieżności wartości reset/FINIT 8087 (Intel podaje 03FFh, wspólny stan ma 037Fh) oraz bitu B 287 przy niezamaskowanym wyjątku. Rozróżnienie stanu FPU, zatrzasku płyty AT i PIC wymaga dalszej weryfikacji. Nie zamknięto zadania.

## Pozycje końcowe trackera

### done (195)

- 1.1 — AT00: Profil `ibm-pc-xt-ega` (szybka ścieżka)
- 1.2 — AT01: CPU 80286: instrukcje i tryb rzeczywisty
- 1.3 — AT02: Tryb chroniony i segmentacja
- 1.4 — AT03: Bramy, przerwania, ochrona, TSS
- 1.5 — AT04: Zgodność 80286 (SingleStepTests)
- 1.6 — AT05: Magistrala 24-bit, A20, kontroler 8042
- 1.7 — AT06: Drugi PIC, drugi DMA, rejestry stron
- 1.8 — AT07: CMOS i RTC (MC146818)
- 1.9 — AT08: Klawiatura AT (set 2 przez 8042)
- 1.10 — AT09: FDC 1,2 MB, szybkości transferu
- 1.11 — AT10: Dysk AT (WD1003)
- 1.12 — AT11: BIOS AT, `PcAtMachine`, profil 5170
- 1.13 — AT12: EGA + 5154, UI i API zdalne
- 1.14 — AT13: Programy testowe, dema układów, wydajność
- 1.15 — AT14: Odbiór planu
- 2.1 — P00: Audyt dawców (tylko odczyt)
- 2.2 — P01: Maszyna PET 2001/4032
- 2.3.1 — Klawiatura biznesowa 8032/8096 (tabela i klawisze specjalne)
- 2.3.2 — Ekranowa klawiatura PET w zakładce Emulatory
- 2.3.3 — Macierz klawiatury z EDIT ROM i wpisywanie (dostarczone)
- 2.4.1 — Zestaw znaków graficzny/biznesowy (przełączanie)
- 2.4.2 — Rejestry CRTC R1/R6/R12/R13 sterujące obrazem
- 2.4.3 — Klatka 40/80 kolumn z inwersją i kursorem (dostarczone)
- 2.5.1 — Handshake IEEE-488 zgodny z KERNAL 4 (NRFD/NDAC/DAV)
- 2.5.2 — Katalog z D64 na 4032: LOAD"$",8 + LIST
- 2.5.3 — Ładowanie i uruchomienie programu z D64: LOAD"*",8 + RUN
- 2.5.4 — SAVE/scratch/rename/validate na D64 (kanał 15)
- 2.5.5 — Magistrala IEEE-488 + napęd CBM DOS (dostarczone)
- 2.6 — P05: Kaseta, port użytkownika, głośnik
- 2.7.1 — Modele 8032/8096, capabilities i boot (dostarczone)
- 2.7.2 — Banki 96 KB w 8096 (rejestr FFF0h wg dokumentacji)
- 2.7.3 — Wybór modelu PET w UI + zapis ustawień + /emu/config
- 2.8.1 — Testy maszyny PET, IEEE-488 i CBM DOS (dostarczone)
- 2.8.2 — Testy opt-in na prawdziwych ROM-ach i obrazie D64 (dostarczone)
- 2.8.3 — Dema ChipDemos pet.keyboard-pia, pet.ieee488, pet.crtc80
- 2.8.4 — Scenariusze perf pet-idle i pet-run
- 2.8.5 — Stabilizacja: niestabilne timeouty pod obciążeniem (CP/M host, MachineRunner)
- 2.9.1 — P08 follow-up: poprawka SUBD na 6809
- 2.10 — P09: Sprzęt SuperPET (ACIA 6551, banki)
- 2.11 — P10: Oprogramowanie Waterloo
- 2.12 — P11: Integracja SuperPET
- 2.13 — P12: Odbiór planu
- 3.1 — F0-1: Zapis stanu wyjściowego
- 3.2 — F0-2: Zrzuty dowolnej zakładki
- 3.3 — F0-3: Zrzuty wyjściowe
- 3.4 — F1-1: `Tokens.xaml`
- 3.5 — F1-2: Kolory: brakujące nazwy i zamrożenie
- 3.6 — F1-3: Style tekstu
- 3.7 — F1-4: Karty
- 3.8 — F1-5: Przyciski
- 3.9 — F1-6: Pola, listy wyboru, suwak, przełącznik
- 3.10 — F1-7: Sekcja, rozdzielacz, lista, nagłówek zakładki, zaokrąglanie
- 3.11 — F1-8: `NullToVisConverter`
- 3.12 — F2-1: Plakietka sekcji bez `Tag`
- 3.13 — F2-2: `MessageBanner`
- 3.14 — F2-3: `ValueSlider`
- 3.15 — F2-4: `FormRow` i `StatusReadout`
- 3.16 — F3-1: Diagnostyka i Start
- 3.17 — F3-2: Dźwięk i pad
- 3.18 — F3-3: Dyski i taśmy
- 3.19 — F3-4: Muzyka
- 3.20 — F3-5: Tester AdLib
- 3.21 — F3-6: Framebuffer
- 3.22 — F3-7: Terminal
- 3.23 — F3-8: Monitor i geometria
- 3.24 — F3-9a: Demo układów: style i paski
- 3.25 — F3-9b: Demo układów: wiersz parametru
- 3.26 — F3-9c: Demo układów: podział pliku
- 3.27 — F3-10a: Emulatory: zasoby i pasek górny
- 3.28 — F3-10b: Emulatory: komunikaty, podpowiedzi, pola
- 3.29 — F3-10c: Emulatory: kafelki sprzętu
- 3.30 — F3-10d: Emulatory: sekcje jako osobne pliki (część 1)
- 3.31 — F3-10e: Emulatory: sekcje jako osobne pliki (część 2)
- 3.32 — F3-10f: Emulatory: kontrolki napędów
- 3.33 — F4-1: Margines zakładek w trybie pełnego ekranu
- 3.34 — F4-2: Klawiatura pianina
- 3.35 — F4-3: Pędzle w `MonitorView.xaml.cs`
- 3.36 — F5-1: Usunięcie aliasów
- 3.37 — F5-2: Bramka liczników
- 4.1 — Kontrakty i arbiter zasobów (WpfApp.Emu.Abstractions)
- 4.2 — Rekordy konfiguracji i schematy; PcHardware z Config?
- 4.3 — Urządzenia czytają konfigurację (port, IRQ, DMA)
- 4.4 — Tablica portów w PcBus zamiast literałów
- 4.5 — Kafelki w ViewModelu, DI i JSON z migracją
- 4.6 — Panel konfiguracji pod prawym klawiszem
- 4.7 — Zdalne sterowanie: /emu/config, MCP, /emu/state
- 4.8 — Dokumentacja mechanizmu konfiguracji kafelków
- 5.1 — T-01 Koprocesor 80287 (Fpu80287, IRQ13, F0/F1, CMOS)
- 5.2 — T-02 AT 5170 do C:\> (IRET w FreeDOS, 102 z ROM EGA, EGA w presecie, geometria dysku)
- 5.3 — T-03 Niezmiennik zegara: ticki BIOS, 8087 projektywna nieskończoność, pole cpu, typ CPU w Landmark
- 5.4 — T-04 Odświeżanie DRAM z PIT ch1, wait states CGA (lchar), dokładne taktowanie domyślnie, sekcja timing
- 5.5 — T-05 Uprząż SingleStepTests/8088 (rejestry, pamięć, cykle, ślad magistrali)
- 5.6 — T-10 Weryfikator profili (L0 niezmienniki, L2 Dhrystone/Landmark), suite.json, CLI verify, test Slow
- 5.7 — T-11 Katalog odniesień z cytatami (TOPBENCH, Landmark, Dhrystone 1.x/2.1, SST, MartyPC jako wyrocznia)
- 5.8 — T-12 Znaczek 'zweryfikowano' w konfiguratorze + narzędzie MCP profile_verify
- 5.14 — T-31 Audyt PIT/PIC/8042/RTC: tryby PIT 0-5, IRR/ISR/IMR, ICW1 czyści IRR, kaskada AT, 8042, CMOS/RTC
- 5.16 — T-33 Port gier (one-shot 558, zależny od czasu), klawiatura XT (PPI 8255), bramka determinizmu
- 5.18 — T-41 EGA: split screen, panning, tryby 0Dh/0Eh/0Fh/10h, zatrzaski, własny zestaw testów rejestrów
- 5.19 — T-42 VGA: tekst 9-punktowy z fontem z plane 2, split screen, pixel panning, tryby X, chain-4 logiczne, DAC maska/odczyt, 3B4/3B5 mono, GrayScale
- 5.20 — T-43 MCGA (osobny układ, nie podzbiór VGA): tryby 13h/11h, rejestry, generator znaków; płyty PS/2 25/30
- 5.21 — T-50 Głośnik PC: PWM i RealSound (61h, tryb 0 ch2), nie sama częstotliwość z PIT
- 5.22 — T-51 AdLib/OPL2: zgodność bit w bit z ymfm (YM3812) na zrzutach rejestrów, timery, detekcja AdLib
- 5.23 — T-52 Sound Blaster: komendy DSP (E1h, 40h, D3h, DAh, reset 2x6h→AAh, auto-init 1Ch dla DSP ≥2.0), DMA ch1, IRQ5/7
- 5.24 — T-53 Wspólny mikser dźwięku: latencja, brak dropoutów przy exact timing
- 5.29 — T-71 Bezgłowy runner gier: start, sekwencja klawiszy, zrzuty ekranu, RMS dźwięku, werdykt i baseline (warstwa L4)
- 5.32 — T-80 Regresja: zatwierdzone raporty machines/verification, test Slow porównuje z baseline, CI na żądanie; T-81 docs/emulation/compatibility.md z tabelą poziomów
- 6.1 — Rev3 rdzeń: board.parameters/romSets w profilu, BoardCatalog/RomSetCatalog, walidator parametrów i zestawów ROM, serializacja
- 6.2 — C64: dwie konfiguracje (zestaw ROM Commodore vs OpenROMs, PAL/NTSC, SID 6581/8580) ładujące WYBRANY zestaw ROM
- 6.3 — PET: płyty pet-2001/pet-4000/pet-8000 + presety pamięci (2001-8k/16k/32k, 4016/4032, 8032/8096); stare klucze znikają (bez aliasów)
- 6.4 — Pozostałe maszyny 8-bitowe jako płyta + parametry: VIC-20, Plus/4, SuperPET, Kaypro, TRS-80, Apple I, 6502, CP/M
- 6.5 — Rev3 UI: ComboBox 'Konfiguracja' dla wszystkich maszyn, panel Parametry i Zestawy ROM w konfiguratorze, widok tylko-do-odczytu w oknie głównym
- 6.6 — Rev4 sprzątanie zaplecza zgodności: PcHardwareSelection, LegacyHardware, PcHardwareTiles/PcTileIds, MachineConfigSelection/MachineConfig/MachineCapabilities, ConfigurationMigration, pole schema, opcje Emulation:*ImagePath, mosty API ramKb/clockHz/tiles/covox
- 6.8 — Konfiguratory rodzin Commodore/Retro/CPC: parametry płyty w jednym oknie
- 6.9 — Zakładki parametrów w oknie konfiguratora (grupy, pomoc, wartości z panelu, API zdalne)
- 7.1.1 — Inwentaryzacja dawców CPU/FPU/BIOS
- 7.1.2 — Korpusy testowe i źródła normatywne
- 7.1.3 — Ocena portu i granice architektury
- 7.1.4 — Decyzja wykonawcza i legalne wejścia
- 7.2.1 — Projekt rdzenia, stan i reset 386
- 7.2.2 — Prefiksy i dekoder adresów 16/32 bit
- 7.2.3 — Podstawowe instrukcje 32-bit i flagi
- 7.2.4 — Instrukcje rozszerzone 386
- 7.2.5 — Sterowanie, stos i restartowalne REP
- 7.2.6 — Rozkazy systemowe RM, #UD i cykle
- 7.2.7 — Snapshot i integracja CPU
- 7.2.8 — R386 i odbiór real mode
- 7.3.1 — Rejestry systemowe i przejścia PM
- 7.3.2 — Deskryptory i operacje tabel
- 7.3.3 — Segmentacja i przywileje
- 7.3.4 — Bramy, przerwania i IRET
- 7.3.5 — TSS32 i przełączanie zadań
- 7.3.6 — Wyjątki i uprawnienia I/O
- 7.3.7 — PM386 i odbiór PM32
- 7.4.1 — Translacja stron i #PF
- 7.4.2 — Ścieżka translacji, TLB i magistrala
- 7.4.3 — VM86 i instrukcje wrażliwe
- 7.4.4 — PAGING/V86 i odbiór rdzenia
- 7.5.1 — Runner i odtwarzalne wektory 386
- 7.5.2 — Usunięcie niezgodności rdzenia
- 7.5.3 — Raport pokrycia i ograniczeń
- 7.6.1 — Baseline i kontrakt CPU–bus
- 7.6.2 — Pamięć fizyczna 32-bit i leniwe strony
- 7.6.3 — A20, reset i alias BIOS
- 7.6.4 — Migawki dużej pamięci i regresja
- 7.6.5 — Odbiór wydajności magistrali
- 7.7.1 — Pozyskanie wybranego BIOS-u
- 7.7.2 — Pc386Machine i rejestracja
- 7.7.3 — Duża pamięć w CMOS i usługach BIOS
- 7.8.1 — Kontrakt ESC/FPU dla 32-bit
- 7.8.2 — Dekodowanie i numeryka instrukcji 387
- 7.8.3 — Środowisko i stan 387
- 7.8.4 — ESC/WAIT, #NM i tor błędu 387
- 7.8.5 — FPU387 i odbiór integracyjny
- 7.9.1 — Płyta i konfiguracja generic-pc-386
- 7.9.2 — Kafelki, podsumowania i API
- 7.9.3 — Odtwarzalny obraz DOS386
- 8.1 — Projekt Machines.Contracts i rejestr rodzin (IMachineFamily)
- 8.2 — Projekty Families.Pc/Commodore/Retro, koniec projektu Firmware
- 8.3 — Machines.Hosting bez zależności od rodzin
- 8.4 — Stabilizacja testów po refaktorze
- 8.5 — Diagnoza klawiatury Prince of Persia i emu_keys z trzymaniem klawiszy
- 9.1 — Pasek Emulatora: zawijanie, baner błędów, jeden Start/Stop, menu Stan i Konfiguracja
- 9.2 — Zapamiętywanie sekcji Pad/RS-232/Apple I/6502 oraz rozmiaru i pozycji okna
- 9.3 — Tokeny zamiast wartości na sztywno, ValueSlider w Terminalu, mniej zagnieżdżeń
- 9.4 — Skróty Ctrl+Shift+S/R/F5/F9
- 9.5 — Media: stan pusty, etykiety, link do mapowania pada
- 9.6 — Terminal jako pozycja listy Maszyna, F11 pełny ekran
- 10.1 — Krok 1: szkielet Machines.Cpc i model CPC 464/6128
- 10.2 — Kroki 2-3: InterruptAcknowledged w CpuZ80, odczyt CDT (TZX) w magnetofonie
- 10.3 — Kroki 4-6: klawiatura 10x8, pamięć 64/128 KB z bankami, PPI 8255
- 10.4 — Kroki 7-8: Gate Array + CRTC, magistrala, CpcMachine, boot 464 do Ready
- 10.5 — Kroki 9-11: definicje w Retro, UI zakładki Emulatory, kaseta WAV/CDT i dźwięk
- 10.6 — Kroki 12-13: µPD765 + DSK, CPC 6128 i DDI-1 (AMSDOS, CAT, |CPM, RUN)
- 10.7 — Krok 14: panel Dyski i taśmy (katalog AMSDOS, bloki CDT), migawki, dokumentacja
- 10.8 — Klawisze trzymane na CPC (kursory w grach, np. Arkanoid)
- 11.1 — Magnetofony VIC-20, Plus/4, C64, PET: SAVE, rewind, LOAD, LIST, RUN
- 11.2 — TRS-80: pusty ekran z Level II (status EI) i kaseta CSAVE/CLOAD (port FFh)
- 11.3 — Kaypro II: boot CP/M z ROM 81-149c (FDC SIDE) i ekran niszczony przez kompilator (bank VRAM)
- 11.4 — Apple I: glify 2513 nie odbite, etykieta zegara 1,023 MHz, Integer BASIC na żywo
- 11.5 — C64: monitor bierze normę i rewizję VIC z aktywnej konfiguracji; test NTSC/8580 na żywo
- 12.1 — Subagenci projektu (8 agentów w .claude/agents)
- 12.2 — Skille: drive-emulator-mcp, run-full-tests, execute-design-steps, find-emu-assets
- 12.3 — Komendy i hooki (full-tests, live-check, emu-cleanup, design-then-execute; guard-commit, build-advisory)
- 13.1 — Projekt Sol — obraz, audio, firmware i weryfikacja debuggera
- 13.2 — Projekt Terra — Disk II, nośniki i karty rozszerzeń
- 13.4.1 — 13.4.1 Wspólny bufor 280×192 i renderer tekstowy
- 13.4.2 — 13.4.2 Tryb lo-res dla obu stron
- 13.4.3 — 13.4.3 Tryb hi-res i przeplot adresów
- 13.4.4 — 13.4.4 Mixed mode i spójność soft-switchy
- 13.4.5 — 13.4.5 Kolor artefaktowy hi-res NTSC
- 13.5 — Dodać wyjście audio głośnika przez PCM i WinMM
- 13.6 — Dodać wybór firmware i Programmer’s Aid
- 13.7.1 — Disk II 16-sector controller, PROM and timing. Implement slot 6 card bus decoding, validate/load user P5/P6 ROM pair, motor and phase-driven head position, sequencer/nibble I/O, reset and save-state state. No ROM binaries in repo. Add deterministic controller/PROM tests and Release benchmark/allocation check for active bus path. Acceptance requires ROM bytes visible at C600-C6FF and tested soft-switch/data-latch timing.
- 13.7.2 — 16-sector media and drive integration. Add two independently selectable drives using .do and .po 140 KiB images with correct sector-order translation, IMediaHolder/MediaLocks claims, versioned conflict-safe writeback, insert/eject/protect/unsaved status and controller/drive save-state restore. Tests cover both orders, two drives, round-trip writes, conflict handling and restore.
- 13.7.3 — Apple II Disk II UI/MCP and end-to-end verification. Expose slot-6 card and two drives through localized UI and embedded MCP media operations/status. Verify 16-sector card in live Release app, mount a legal local DOS image if available, boot and exercise DOS SAVE/LOAD. Update docs/checklists/MCP contracts from verified behavior.

### review (19)

- 5.9 — T-20 Model BIU+EU 8088/8086 (połączone T-20/T-21) walidowany na SingleStepTests/8088
- 5.10 — T-22 FPU: czasy z podręcznika, wyjątki, NMI w XT (port A0h), 287 CLK/3 i IRQ13, FNCLEX czyści IRQ13
- 5.11 — T-23 286: tryb rzeczywisty (SST/80286) i tryb chroniony (testy programowe: CMOS 0Fh, reset 8042, INT 15h/87h, HIMEM, LOADALL, RTM, Windows 3.0 std)
- 5.12 — T-24 286: czas (tabele, kolejka), 1 wait state pamięci w 5170, port 61h bit 4, odświeżanie AT
- 5.13 — T-30 DMA, FDC i HDC: kradzież cykli DMA, opóźnienia napędów (opcja), zgodność z INT 13h
- 5.15 — T-32 AT dojrzały: rozruch DOS 3.3/FreeDOS/MS-DOS, HIMEM/A20, pamięć rozszerzona, CMOS zgodny z Setup
- 5.17 — T-40 CGA: wait states (lchar) zweryfikowane, retrace 59,92 Hz, rejestry CRTC, tryby 160x100/tweaki, bramka 8088 MPH i Area 5150
- 5.25 — T-61 Oryginalny BIOS 5150 i kaseta BASIC: test z prawdziwym ROM, weryfikacja SW1/SW2
- 5.26 — T-62 Nośniki: formaty stacji 160K-1,44M, obrazy startowe MS-DOS 3.3, FAT16, ostrzeżenie o rozmiarze, walidacja geometrii z MBR
- 5.27 — T-60 PS/2 Model 25 i modele 50/60 z MCA (odłożone: duży koszt, niewolny BIOS)
- 5.28 — T-70 Launchery .BAT i konfiguracje dla wszystkich gier na obrazach (CGA/EGA/VGA × głośnik/AdLib/SB)
- 5.30 — T-72 Pakiet testów DOS z C:\TOOLS (LAUTSPRE, JOYCHECK, TESTIT, GBENCH, JCBENCH4, 3DBENCH) i TOPBENCH w raporcie
- 5.31 — T-73 Dodatkowe gry od użytkownika (--extra): Indiana Jones, Test Drive III, Wing Commander, Wings of Fury itd.
- 6.7 — Konfigurator: weryfikacja ręczna drag&drop, Esc, dwuklik na żywym oknie (ekran niezablokowany); podsumowanie w głównym oknie z procesorem i sekcją 'Na płycie'
- 13.7.4 — Optional 13-sector DOS 3.2 Disk II support (.d13)
- 13.8.1 — 13.8.1 Apple Parallel Printer card in slot 1
- 13.8.2 — 13.8.2 Super Serial Card and 6551
- 13.8.3 — 13.8.3 Apple Silentype interface card in slot 1
- 13.8.4 — 13.8.4 Printer and serial UI/MCP verification

### in progress (4)

- 7.7.4 — Headless POST i rozruch DOS
- 7.9.4 — Weryfikacja profilu i dokumentacja
- 7.10.2 — HIMEM, EMM386, UMB/EMS i DOS4GW
- 13.3 — Zaktualizować inwentarz Apple II i zweryfikować debugger/CRT

### none (11)

- 5.33 — T-82 Kalibrator ProfileFitter (ODŁOŻONE: przy modelu cykl-dokładnym maskuje błędy modelu)
- 7.10.1 — Zbiorczy zestaw programów 386/387
- 7.10.3 — Audio i benchmark 286/386
- 7.10.4 — Dowody GUI/headless i roadmap
- 7.11.1 — Pełna walidacja końcowa
- 7.11.2 — Końcowy stan dokumentacji i licencji
- 7.11.3 — Audyt kryteriów i zamknięcie trackera
- 9.7 — Pozostałe z planu Opusa: kontrast plakietek, splitter i sekcje Terminala, lazy sekcje, wirtualizowany log Diagnostyki
- 10.9 — Otwarte CPC: joystick (wiersz 9), słyszalność AY, tryb 3 i rastry/split-screen, stany WAIT
- 10.10 — Otwarte CPC: zapis DSK na żywo, napęd B: i DDI-1 w 464, stan FDC w migawce, oś czasu CDT, więcej gier z dysku
- 11.6 — Znane wady z testów na żywo (do zbadania)

### cancelled (1)

- 3.38 — F5-3: (opcjonalne) `Themes/` w `WpfApp.Shell`


