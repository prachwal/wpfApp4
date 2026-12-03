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
- [ ] **T12.05** COM1 z myszą Microsoft i LPT1 (dostęp do hosta tylko jawnie).
- [ ] **T12.06** Joystick i kaseta WAV.

## Zamknięcie

- [ ] **T12.07** Każda karta sterowalna i widoczna przez MCP aplikacji.
- [ ] **T12.08** Checklista maszyn i roadmapa zaktualizowane.
- [ ] **T12.09** (bramka) `import_verify` zielone.
- [ ] **T12.10** Regresja przez MCP wszystkich maszyn.
