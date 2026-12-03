# T12 · PC XT: karty i porty

- Poziom: bardzo trudne
- Zależy od: T11
- Blokada: brak

Źródło: `Devices/Pc`, `Devices/Hdd`, `EgaAdapter.cs`. Każda karta to osobny commit i osobna weryfikacja.
Testy: `EgaAdapterTests.cs`, `PcXtEgaProfileTests.cs`, `PcSpeakerTests.cs`.

## Karty, po jednej

- [x] **T12.01** Hercules. — _dowód: Hercules: PcHardware/PcBus, profil i HerculesAdapterTests w Machines.Pc.Tests; rdzeń w commicie f727293. Nie oglądane w działającej aplikacji._
- [x] **T12.02** EGA z option ROM. — _dowód: EGA z option ROM (PcMachine.Create egaOptionRom, MapEgaOptionRom pod C0000h, sygnatura 55 AA) i EgaAdapterTests w Machines.Pc.Tests; zapis stanu odrzuca EGA. Nie oglądane w działającej aplikacji._
- [x] **T12.03** XT-IDE i obraz dysku twardego. — _dowód: XT-IDE i obraz dysku twardego: XtIdeControllerTests, rozszerzenie hdc, MCP emulator_media harddisk_insert/eject sprawdzone na żywo (start do BIOS-u XT-IDE, T11.13)._
- [x] **T12.04** Głośnik, AdLib, Sound Blaster 2.0, Covox. — _dowód: Głośnik, AdLib, Sound Blaster 2.0 i Covox: PcSoundCardsTests (commit e207759), rozszerzenia adlib/sb/parallel-covox z wzajemnym wykluczaniem AdLib/SB (41fb192); podłączanie sprawdzone na żywo przez MCP. Odtwarzania nie słuchałem._
- [x] **T12.05** COM1 z myszą Microsoft i LPT1 (dostęp do hosta tylko jawnie). — _dowód: COM1 (Uart8250, 3F8h) i mysz Microsoft (MicrosoftSerialMouse) jako rozszerzenia com1 i serial-mouse, LPT1 jako lpt1-printer; testy Uart8250Tests, MicrosoftSerialMouseTests, PcComLptCassetteTests (Devices.Pc 103, Machines.Pc 111, Modules.Pc 43); na żywo: attach wszystkich, serial_attach loopback, set_mouse success, Covox odrzucony z powodem (port 378h). Dostęp do hosta tylko przez istniejące urządzenia szeregowe z regułą zgody. Brak testu z prawdziwym programem na GLaBIOS._
- [x] **T12.06** Joystick i kaseta WAV. — _dowód: Joystick/port gier (game-joystick, PcSoundCardsTests) oraz kaseta WAV: rozszerzenie cassette na CassetteDeck (silnik PB3, dane PC4/PIT2), akcje emulator_media tape_* docierają do PC (tape_eject success na żywo); test z syntetycznym WAV. Nie testowane z prawdziwym programem kasetowym._

## Zamknięcie

- [x] **T12.07** Każda karta sterowalna i widoczna przez MCP aplikacji. — _dowód: Wszystkie karty PC (hdc, adlib, sb, parallel-covox, game-joystick, com1, serial-mouse, lpt1-printer, cassette) widoczne w status.expansions i podłączane przez MCP set_expansion na żywo; opis z katalogu, test katalogu ExpansionCatalogTests zielony. Hercules i EGA są częścią profilu (wybór przez select_profile)._
- [x] **T12.08** Checklista maszyn i roadmapa zaktualizowane. — _dowód: machine-capabilities-checklist.json i machines-roadmap.md zaktualizowane (wiersz pc, format .wav, todo), scripts/emulation-checklist.ps1 validate OK (14 maszyn, 20 zdolności); docs/import/T12-cards.md._
- [x] **T12.09** (bramka) `import_verify` zielone. — _dowód: import_verify zielone na końcowym stanie kodu T12: build 0/0, wszystkie projekty testów, checklista, ROM-y OK._
- [x] **T12.10** Regresja przez MCP wszystkich maszyn. — _dowód: smoke.py po zmianach T12: wszystkie 14 maszyn uruchomione i każda dała zrzut, kod 0; ustawienia użytkownika przywrócone (różnica 0). Zrzuty nie porównane wzorcem T00 ani oglądane._
