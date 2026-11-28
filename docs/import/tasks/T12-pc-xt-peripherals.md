# T12 · PC XT: karty i porty

- Poziom: bardzo trudne
- Zależy od: T11
- Blokada: brak

Źródło: `Devices/Pc`, `Devices/Hdd`, `EgaAdapter.cs`. Każda karta to osobny commit i osobna weryfikacja.
Testy: `EgaAdapterTests.cs`, `PcXtEgaProfileTests.cs`, `PcSpeakerTests.cs`.

## Karty, po jednej

- [ ] **T12.01** Hercules.
- [ ] **T12.02** EGA z option ROM.
- [ ] **T12.03** XT-IDE i obraz dysku twardego.
- [ ] **T12.04** Głośnik, AdLib, Sound Blaster 2.0, Covox.
- [ ] **T12.05** COM1 z myszą Microsoft i LPT1 (dostęp do hosta tylko jawnie).
- [ ] **T12.06** Joystick i kaseta WAV.

## Zamknięcie

- [ ] **T12.07** Każda karta sterowalna i widoczna przez MCP aplikacji.
- [ ] **T12.08** Checklista maszyn i roadmapa zaktualizowane.
- [ ] **T12.09** (bramka) `import_verify` zielone.
- [ ] **T12.10** Regresja przez MCP wszystkich maszyn.
