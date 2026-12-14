# Apple Macintosh Classic

**ID:** macintosh  
**Moduł:** WpfApp4.Modules.Macintosh  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Motorola 68000 7.8336 MHz |
| Wideo | 512x342 monochrome framebuffer |
| Audio | RAM samples, PB7 mute; no host playback |
| Modele / profile | mac-128k, mac-512k, mac-plus |
| Formaty nośników | .dsk, .img, .dc42 |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Motorola 68000 7.8336 MHz
- [x] Wideo: 512x342 monochrome framebuffer
- [x] Audio: RAM samples, PB7 mute; no host playback
- [x] Modele/profile wymienione w inwentarzu: mac-128k, mac-512k, mac-plus
- [x] Nośniki wymienione w inwentarzu: .dsk, .img, .dc42

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- VIA keyboard HLE supports host keydown/keyup mapping for M0110/M0110A and ASCII send_text; physical keycodes follow Apple keyboard drawing 062-0161-B, Appendix 5.1.2 ([reference](https://mirrors.apple2.org.za/www.bitsavers.org/pdf/apple/mac/prototypes/1983_Twiggy/Macintosh_Keyboard_Specification_Nov83.pdf#page=12)). CB1 pulse widths/setup-hold, raw SR byte orientation and guest ROM/System acceptance remain unverified. SCC channel A (modem) has host byte transport and panel; the SCC models the WR0 commands, a 3-deep receive FIFO with interrupt modes, a BRG-timed transmitter, local loopback and auto echo, but not sync/SDLC, CRC, break, parity/framing errors or auto enables, and host-to-guest receive is not baud-paced. SCC channel B (printer) is not connected to a host device. Joystick is absent. Mouse HLE drives SCC DCD_A/B and VIA PB4/PB5 with active-low PB3 via host pointer input; one DCD edge moves the pointer one pixel and the real System 4.1 follows it (clicks, double-click, menus); the host can also read and move the Mac pointer through MCP (get_pointer/move_pointer, mapped to the Windows cursor), and the host mouse over the screen steers the guest pointer to the host position with a closed loop (no drift; needs a valid System Mouse variable, counts only before that). The IWM read and write paths (asynchronous mode) and an internal and an external Sony drive (driveIndex 0/1, own write claims; a file of only zero bytes is a blank unformatted disk; sync-mode IWM is not modelled) handle 400K/800K .dsk/.img/.dc42 images: a writable file is claimed for writing, the ROM's writes stay in memory until emulator_media disk_save, eject or close, a file changed outside is not overwritten (.conflict-* copy), a read-only file gives a write-protected disk; writing was tested with a test program driving the IWM and by the System itself (it wrote to the disk while booting). The three local ROMs boot a floppy boot block, and System Tools 2.0 (System 4.1, Finder 5.5, 800K) boots on the Plus to the Finder desktop and opens a window by double-click; System 6/7 and the 128K/512K profiles with a real System are untested. SCSI is absent. VIA RTC/PRAM protocol is implemented (20 bytes for 128K/512K, 256 bytes for Plus; data sampled on the rising clock edge, both seconds register sets; the WPF session fits a battery with the host clock, PRAM is not kept between runs) and checked with the local Plus ROM. CA2 1-sec interrupt pulse shape is approximated. Audio is connected to WinMM and WAV at 22 254 Hz; PA0–PA2 use a linear approximation of eight hardware levels, the Plus ROM chime plays once and PB7 is pulled up after reset (checked with the local ROM); the 370 samples per host frame differ about 0.25% from the real 60.15 Hz. No overscan timing. Mac Plus is limited to 1 MiB RAM.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe
- [x] Skanlines i proporcje obrazu — gotowe (wspólny widok ma przełącznik skanlinii i dopasowuje obraz Maca do 4:3)
- [x] Klawiatura i pasek poleceń — gotowe (mapowanie klawiszy hosta M0110/M0110A i TypeText)
- [x] Gamepad/joystick — nie dotyczy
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
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe (rejestry 68000, deasemblacja, pamięć i breakpointy przez wspólny debugger)

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [macintosh-classic](../macintosh-classic.md)
