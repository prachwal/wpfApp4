# Apple Lisa

**ID:** applelisa  
**Moduł:** WpfApp4.Modules.AppleLisa  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Motorola 68000 at 5.09376 MHz; Lisa MMU with FC-aware segment translation; instruction-level timing |
| Wideo | 720x364 monochrome framebuffer from physical RAM; 60 Hz frame clock and enabled $F800 VBL bit 2 for 458 CPU cycles; raster phase approximate |
| Audio | VIA1 shift register CB2 + 3-bit Port B volume, 44.1 kHz PCM through WinMM and WAV |
| Modele / profile | lisa2-5, lisa2-10 |
| Formaty nośników | .dc42, .img |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Test końcowy Lisa OS czeka na obraz ProFile; nie ma w repo obrazu systemu do pełnej akceptacji.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Motorola 68000 at 5.09376 MHz; Lisa MMU with FC-aware segment translation; instruction-level timing
- [x] Wideo: 720x364 monochrome framebuffer from physical RAM; 60 Hz frame clock and enabled $F800 VBL bit 2 for 458 CPU cycles; raster phase approximate
- [x] Audio: VIA1 shift register CB2 + 3-bit Port B volume, 44.1 kHz PCM through WinMM and WAV
- [x] Modele/profile wymienione w inwentarzu: lisa2-5, lisa2-10
- [x] Nośniki wymienione w inwentarzu: .dc42, .img

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Serial port A (SCC channel A) reaches the shared host serial panel with bytes only (no modem lines, no transmit timing); port B is mapped on the bus ($00D241/$00D245) without a host serial socket. Keyboard/mouse COPS HLE models command handshake, mouse packets, clock ($02), $80+$2F identification, and US key matrix with Shift/key-up; $00/$50/$60 remain unmapped. 400K Sony controller models command-block read/write/verify/unclamp/format/format-track/go-away on .dc42/.img. ProFile (5 MB/10 MB) and Lisa 2/10 Widget (10 MB) parallel hard drives are modelled on VIA2 (OCD, BSY/CMD handshake, 532-byte blocks) and exposed through IEmulatorHardDiskController; runtime acceptance with a Lisa OS ProFile image is pending user media.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe (start, pauza z zachowaniem stanu, wznowienie i wyłączenie/włączenie sprawdzone testem modułu)
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe (profile Lisa 2/5 i 2/10 można wybrać w widoku; wybór zweryfikowany testem modułu; firmware ROM pozostaje lokalnym plikiem)
- [x] Skanlines i proporcje obrazu — gotowe (wspólny widok ma przełącznik skanlinii i dopasowuje obraz do 4:3)
- [x] Klawiatura i pasek poleceń — gotowe (fizyczne hostowe keydown/keyup przez COPS oraz TypeText)
- [x] Gamepad/joystick — nie dotyczy
- [x] Audio WinMM i ustawienia — gotowe
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — gotowe (wspólny filtr oferuje tryby zielony, bursztynowy i monochromatyczny)
- [x] Regulacja kolorów CRT — gotowe (siła, bleed, nasycenie, krzywizna i poświata we wspólnym widoku)
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe (rejestry 68000, pamięć logiczna 24-bit przez MMU, disassembler, krok i breakpointy; test modułu sprawdza odczyty i breakpoint)

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [apple-lisa](../apple-lisa.md)

