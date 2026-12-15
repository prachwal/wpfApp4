# IBM PC 5150 / XT 5160

**ID:** pc  
**Moduł:** WpfApp4.Modules.Pc  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Intel 8088 (4,77 MHz); 80386DX (20 MHz, Generic PC 386); 80486DX/SX/DX2 (Generic PC 486, default 33 MHz) |
| Wideo | CGA, MDA, Hercules, EGA, VGA (wybór w profilu) |
| Audio | głośnik PC (PIT 8253 + PPI), AdLib (OPL2), Sound Blaster 2.0, Covox na LPT1 |
| Modele / profile | pc5150-cga, pc5150-mda, pc5150-hercules, pc5150-ega, pc5150-vga, pc5160-cga, pc5160-mda, pc5160-hercules, pc5160-ega, pc5160-vga, pc5170-ega, pc5170-vga, pc386-vga, pc486sx-vga, pc486dx-vga, pc486dx2-vga |
| Formaty nośników | .img, .ima, .dsk, .raw, .iso, .bin, .wav |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Start zależy od BIOS-u i profilu. GLaBIOS dochodzi do komunikatu braku dysku; test MS-DOS z BIOS-em Bochs jest warunkowy. Boot gościa na 386/486 wymaga weryfikacji.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Intel 8088 (4,77 MHz); 80386DX (20 MHz, Generic PC 386); 80486DX/SX/DX2 (Generic PC 486, default 33 MHz)
- [x] Wideo: CGA, MDA, Hercules, EGA, VGA (wybór w profilu)
- [x] Audio: głośnik PC (PIT 8253 + PPI), AdLib (OPL2), Sound Blaster 2.0, Covox na LPT1
- [x] Modele/profile wymienione w inwentarzu: pc5150-cga, pc5150-mda, pc5150-hercules, pc5150-ega, pc5150-vga, pc5160-cga, pc5160-mda, pc5160-hercules, pc5160-ega, pc5160-vga, pc5170-ega, pc5170-vga, pc386-vga, pc486sx-vga, pc486dx-vga, pc486dx2-vga
- [x] Nośniki wymienione w inwentarzu: .img, .ima, .dsk, .raw, .iso, .bin, .wav

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Zapis stanu obejmuje RAM, PIC, PIT, PPI, DMA, FDC, CGA/MDA/Hercules, XT EGA, XT-IDE, port gier, MCGA, Covox w konfiguracji XT i rejestry CPU; dla XT-IDE wymagany jest ten sam obraz dysku przy odtwarzaniu.
- Pad fizyczny z hosta nie jest podpięty do portu gier w widoku PC; joystick steruje się przez MCP (set_joystick, expansionId game-joystick).
- COM1 z myszą Microsoft, drukarka LPT1 i magnetofon WAV są tylko przez MCP i rozszerzenia (com1, serial-mouse, lpt1-printer, cassette; tape_load/tape_play, printer_save, set_mouse); brak panelu w widoku PC i brak sprawdzenia w działającej aplikacji. Covox i drukarka LPT1 wykluczają się.
- Klawiatura: znaki ASCII wpisywane tekstową ścieżką, F1–F10 i strzałki jako kody set 1 (make/break); lewy Ctrl/Alt współpracują ze skrótami literowymi, a AltGr nadal wpisuje tekst.
- Debuger: odczyt pamięci fizycznej obejmuje zakres adresowy CPU bez zawijania (XT 20-bit, 286 24-bit, 386/486 32-bit). Breakpointy są po IP. Listing 8088/286 zachowuje pełny adres fizyczny; cel skoku względnego jest liniowy, ponieważ sam adres nie określa bazy CS. Listing dekoduje instrukcje 8088, w tym rejestry, ModR/M, adresowanie, immediates i cele skoków. Dla 80286 obejmuje PUSHA/POPA, BOUND/ARPL, PUSH/IMUL immediate, INS/OUTS, przesunięcia immediate, ENTER/LEAVE oraz grupy 0F 00/01/02/03/06 i LOADALL. Dla 386/486 dekoduje popularne instrukcje całkowitoliczbowe, prefiksy 16/32-bitowe, ModRM/SIB oraz m.in. skoki, MOV, ALU, CPUID i instrukcje deskryptorów. Dekoder rozpoznaje obsługiwane instrukcje x87 D8–DF, w tym warianty 387. Rozróżnia instrukcje systemowe 386/486 i CPUID w DX2. Uzupełniono też skoki dalekie, stos, porty, przesunięcia, łańcuchy i grupy ALU. Dla bieżącego PC bez stronicowania używa rozmiaru z CS; dla pozostałych adresów przyjmuje tryb 16-bitowy. Listing 8088/286 zachowuje pełny adres fizyczny; cel skoku względnego jest liniowy bez znanej bazy CS. Dekoduje też skoki dalekie, stos, porty, przesunięcia, łańcuchy i grupy ALU. Pozostają luki w dekodowaniu oraz dokładne adresy uwzględniające segmentację.
- Profile: 5150 i XT 5160 (ten sam rdzeń i BIOS GLaBIOS 8 KB; brak lokalnego XT BIOS). EGA bez option ROM-u: BIOS nie wykrywa karty EGA.
- Reset jest zimnym startem: RAM czyszczony, POST od nowa (brak ciepłego resetu).
- Zapis i wczytanie stanu (F5/F9) działa dla domyślnego zestawu, XT EGA/VGA, XT-IDE, portu gier, MCGA, Covoxa, samodzielnego AdLib YM3812, Sound Blastera 2.0, 8087 i podglądu drukarki LPT bez pliku wyjściowego w konfiguracji XT z zegarem 4,772727 MHz. Test sesji PC weryfikuje zapis i odtworzenie XT EGA; test migawki VGA odtwarza tryb 13h. Migawka XT-IDE zachowuje rejestry i bieżący transfer, ale nie zawartość obrazu dysku; do odtworzenia wymagany jest ten sam plik obrazu. Migawka portu gier zachowuje osie, przyciski i stan timera RC; odtworzenie wymaga zgodnej konfiguracji portu. EGA zachowuje rejestry, pamięć planarną i zegar. VGA dodatkowo zachowuje DAC i niedokończony cykl koloru; odtwarza renderowanie przez unieważnienie cache wiązki. MCGA zachowuje VRAM, rejestry/DAC, IRQ i resztę skali zegara 8 MHz. Covox zapisuje stan DAC i filtr; bufor próbek audio jest czyszczony po odtworzeniu. AdLib zachowuje stan YM3812 i resamplera. Sound Blaster zachowuje DSP, DMA i OPL2; kolejki próbek wyjściowych są czyszczone po odtworzeniu. Zapis SB jest niedostępny podczas nagrywania ADC lub przy oczekujących próbkach wejściowych. Drukarka zachowuje bufor podglądu; przypięty plik wyjściowy blokuje migawkę, by restore nie modyfikował pliku hosta. Migawka 8087 zachowuje stos, CW/SW i oczekujące cykle busy. Obie karty dźwiękowe wymagają bazowego zegara XT. Stałe profile AT pc5170-ega i pc5170-vga (2 MiB, 6 MHz, z opcjonalnym 80287, AdLib lub Sound Blasterem) zapisują CPU, RAM, EGA/VGA, 80287 (jeśli obecny), DMA, PIC, KBC, kolejki wejścia, CMOS/RTC, WD1003 i pozostałe układy magistrali. Format 5170 ma wersję 2, 386/486 wersję 3, a XT wersję 1. Odtworzenie wymaga identycznego BIOS-u i, jeśli jest zamontowany, ROM-u wideo. ATAPI sprawdza SHA-256 zamontowanej płyty i zachowuje fazę PIO. WD1003 wiąże stan z tym samym plikiem raw i sprawdza ścieżkę, geometrię, tryb zapisu, rozmiar i czas modyfikacji; zawartość obrazu pozostaje osobno. Bazowe profile pc386-vga, pc486sx-vga, pc486dx-vga i pc486dx2-vga zapisują stan wersji 3 przy RAM do 64 MiB i zegarach bazowych, wraz z ATAPI, AdLib/Sound Blaster i 80387, jeśli są obecne. ATAPI sprawdza SHA-256 zamontowanej płyty. Migawka obejmuje przydzielone strony RAM powyżej 16 MiB. AdLib i Sound Blaster zachowują stan syntezy i DMA; aktywne nagrywanie ADC lub oczekujące próbki wejściowe blokują zapis. Karty sieciowe z połączeniem zewnętrznym nie są zapisywane. Migawki XT i AT obejmują także COM1/COM2, mysz szeregową i stan myszy PS/2, jeśli jest podłączona. Migawki obejmują też LPT1 z rejestrami i konfiguracją IRQ, mysz absolutną oraz NE2000 z backendem net-none. Zewnętrzny backend sieciowy blokuje zapis. Zewnętrzne połączenie szeregowe blokuje zapis. Zapis i odczyt 486DX2 sprawdzono przez MCP. Dyskietki i dyski twarde zostają w napędach (zapis idzie do plików od razu). Zapis czeka najwyżej sekundę emulowanego czasu, aż FDC skończy polecenie.
- IBM PC/AT 5170 (pc5170-ega): 80286 przy 6 MHz, 2 MiB RAM, EGA na plycie, BIOS 64 KiB tylko lokalnie w roms/ibm-pc-at-5170/. Stacje 1,2 MB i 1,44 MB oraz dysk C: na WD1003 wbudowanym w plyte (insert/eject). Klawiatura przez 8042 (F1-F10 jako kody set 2). Zapis stanu działa dla bazowych pc5170-ega i pc5170-vga z opcjonalnym 80287, AdLib lub Sound Blasterem. COM1, LPT1, port gier i magnetofon niedostepne (odmowa set_expansion). Bez MDA i Hercules dla AT; VGA tylko w profilu pc5170-vga. Breakpointy 386/486 zachowują pełny offset EIP; dla 8086/286 używają IP. Debugger dekoduje wybrane instrukcje systemowe i x87; pozostaje niepełny. Zapis i odczyt stanu EGA sprawdzono w aplikacji przez MCP; VGA sprawdzono testami.
- VGA (pc5150-vga, pc5160-vga, pc5170-vga; T14.21): tryby 13h i 12h przez DAC, tekst z VGA9.F16 (8 punktów z 9); brak VESA, 132 kolumn, przerwania pionowego i overscanu; VGABIOS 0.8a LGPL tylko lokalnie w roms/ibm-vga; bez sprawdzenia w działającej aplikacji przez MCP. Zob. docs/emulation/pc-vga.md.
- PS/2 (T15): presety konfiguracji ibm-ps2-25 i ibm-ps2-30 (8086, 8 MHz, MCGA, dyskietka 720 KB), ibm-ps2-30-286, ibm-ps2-50 i ibm-ps2-60 (80286, 10 MHz, VGA planarne, 1,44 MB) stosują się przez konfigurator i MCP (machine_configure load presetId); nie są profilami, więc nie ma ich w models. Własnych BIOS-ów PS/2 nie ma lokalnie: 25 i 30 startują na GLaBIOS XT, 286/50/60 na BIOS-ie AT 5170, czyli bez bajtu modelu i podmodelu (FA/FC) i bez INT 15h AH=C0h. Opcjonalny roms/ibm-ps2-XX/ibm-ps2-XX-bios.rom jest brany, gdy istnieje (sprawdzone tylko na pliku zastępczym z testu).
- MCGA (PS/2 25 i 30, docs/emulation/pc-mcga.md): McgaAdapter z rejestrów Model 25 TR. Na żywo przez MCP sprawdzony tekst z DAC i boot GLaBIOS do "Disk Boot Fail"; tryby graficzne 11h i 13h tylko testami. Option ROM MCGA (tools/mcgabios, GNU as, napisany od nowa, 2 KB: INT 10h AX=0011h i 0013h, AH=0Fh, AH=0Ch/0Dh, reszta do poprzedniego INT 10h) jest tylko lokalny (roms/ibm-mcga/mcgabios-8086.bin, budowany wsl -e sh tools/mcgabios/build.sh); sprawdzony testami sesji (PcMcgaPictureTests) i nie na żywo w aplikacji; brak AH=01h-0Bh i 0Eh w grafice, stron, XOR pikseli, AH=10h i 1Ah, 256-kolorowej palety domyślnej (TR podaje tylko adresy 0-15, rys. 1-51). Czas i geometria z rejestrów 00h-07h (449/525 linii, 400/480 linii obrazu), tabele BIOS rys. 1-49/1-50, IRQ2 pionowego powrotu i obraz 640x480 w trybie 11h są w kodzie (testy); nadal otwarte wobec TR: układ czcionki w bloku i ładowanie czcionki, zegar kropki, monitor monochromatyczny (docs/emulation/pc-mcga.md). MCGA nie ma podglądu w ChipDemos (McgaPictureModes).
- Zegar CPU z konfiguracji: 8 MHz (PS/2 25 i 30, rdzeń XT) i 10 MHz (30-286, 50, 60, rdzeń AT) przy zegarach PIT, UART i FDC liczonych od bazy 4,77 MHz (testy PcClockTests, PcEightMegahertzBootTests, PcAtClockAndSystemPortTests). Planarny kontroler dyskietek AT (rejestr szybkości) daje 720 KB na 25 i 30. 8087 na rdzeniu XT: ESC wykonuje procesor, wyjście INT/NMI koprocesora nie jest podłączone (odmaskowany błąd nie przerywa programu); 80287 na AT ma IRQ13 i porty F0h/F1h.
- PS/2: MCGA na Model 25/30 można zapisać z resztą skalowanego zegara 8 MHz, jeśli nie ma innego nieobsługiwanego urządzenia. Port 92h (System Control Port A, Model 50 TR rys. 3-25) jest tylko na płytach PS/2 AT (PcAtHardware.SystemControlPortA): A20 i impuls resetu, zatrzask resetu zostaje 1; bit 3 (blokada) kasuje Reset(), bo emulator nie rozróżnia zasilania od przycisku. Brak portów 94h/96h i POS (100h-107h), brak kart MCA (płyty 50 i 60 mają tylko gniazda planarne, zob. docs/emulation/pc-ps2-mca.md).
- Generic PC 386 (T16 etap 2) i 486 (pc486-vga, płyta generic-pc-486): warianty 80486DX/SX/DX2 rozszerzają rdzeń Cpu80386 na AtBus; domyślnie 33 MHz, DX/DX2 mają FPU zintegrowane, SX bez FPU. 386 zachowuje 20 MHz i dotychczasowe zachowanie. Korpus wektorów 386 niedostępny w tym środowisku (WPFAPP_SST386 nieustawione); zgodność 486 z korpusem wektorowym nie została zweryfikowana i pozostaje wymagana przed deklaracją zgodności. Boot systemu gościa 486 niezweryfikowany.
- ATAPI CD-ROM (T16 etap 3, docs/emulation/atapi-cdrom.md): napęd na drugim kanale IDE (170h, 376h, IRQ 15) tylko na Generic PC 386 i tylko gdy konfiguracja ma cdrom-image na cd0 (profil pc386-vga go nie ma: machine_configure attach cd0 cdrom-image i apply; preset generic-pc-386 ma). Obraz .iso albo surowy .bin MODE1/2352 lub MODE2 forma 1, tylko do odczytu, wymiana przez emulator_media cdrom_insert/cdrom_eject i przycisk w panelu; ten sam plik może być w kilku maszynach (MediaLocks, slot cd0, bez zapisu). Sprawdzone na prawdziwym BIOS-ie Bochs: wykrycie napędu, rozruch El Torito z msdos622.iso do menu MS-DOS 6.22 (test lokalny, pomijany bez ROM-u i obrazu). Brak: DMA (PACKET z bitem DMA kończy się ABRT), audio CD, READ CD, GET CONFIGURATION, wiele sesji i ścieżek, czas operacji. Nie sprawdzone w działającej aplikacji przez MCP, jeśli nie opisano inaczej w docs/import/t16-pc386.md.
- NE2000 (T16 etap 4, docs/emulation/ne2000.md): karta DP8390 na AtBus tylko w Generic PC 386 i tylko gdy konfiguracja ma kartę ne2000 (port 300h-360h i IRQ 3/9/10/11/12 ze zworek, MAC z załącznika lan; preset generic-pc-386 ma ją, profil pc386-vga nie). Backendy (etap 5): net-none (ramki gościa odrzucane), net-hub (wirtualny przełącznik L2 w pamięci między kopiami) i net-slirp (własny SLIRP 10.0.2.0/24, TCP/UDP/ICMP echo na hosta przez HostNetworkGate); hub i SLIRP są kablem donikąd, dopóki użytkownik nie zaznaczy w panelu pola Allow network connections (per kopia, po każdym starcie/resecie wyłączone, MCP tylko czyta consent). Loopback i sieci prywatne zablokowane, odblokowanie tylko ustawieniami Network:AllowLocalTargets/AllowPrivateTargets. Stan tylko do odczytu w polu network odpowiedzi emulator_control (backend, requestedBackend, consent, allowLocalTargets, allowPrivateTargets, host z licznikami i odmowami, port, IRQ, MAC, liczniki ramek). Sprawdzone testami: rejestry, PROM, zdalne DMA bajtami i słowami, pierścień odbiorczy i przepełnienie, filtr adresów, pętla wewnętrzna, IRQ przez kaskadę PIC, REP INSW z 386. Brak: sprawdzenie huba i SLIRP w działającej aplikacji przez MCP i prawdziwym programem gościa (testy: ramki budowane w teście, serwer na pętli), IPv6 i przekierowanie portów (świadomie pominięte), czas operacji, błędy CRC i kolizje, test ze sterownikiem DOS (packet driver) i sprawdzenie w działającej aplikacji przez MCP; zgodność z arkuszem DP8390D sprawdzona z opisu rejestrów, nie z dokumentem. Preset generic-pc-386 startuje w całości: zworki Sound Blastera (port 220h/240h, IRQ 2/3/5/7, DMA 0/1/3) mapują się na AtBus (płyty AT i 386; IRQ 2 = IRQ 9), na płycie XT zostają luką jumpers.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe (16 profili w selektorze; ROM-y pozostają lokalnymi plikami)
- [x] Skanlines i proporcje obrazu — gotowe (wspólny widok stosuje przełącznik skanlinii i DPI bitmapy dla obrazu 4:3)
- [ ] Klawiatura i pasek poleceń — częściowe
- [x] Gamepad/joystick — gotowe
- [x] Audio WinMM i ustawienia — gotowe
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — gotowe
- [x] Regulacja kolorów CRT — gotowe
- [ ] Save states F5/F9 — częściowe
- [ ] Debugger CPU/RAM — częściowe

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [pc-default-media](../pc-default-media.md)
- [pc-mcga](../pc-mcga.md)
- [pc-ps2-mca](../pc-ps2-mca.md)
- [pc-vga](../pc-vga.md)
- [atapi-cdrom](../atapi-cdrom.md)

