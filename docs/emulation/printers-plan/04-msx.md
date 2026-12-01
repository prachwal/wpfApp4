# 4. MSX1: port drukarki `90h`/`91h`

Zależy od: [etap 0](00-fundament.md). Rozmiar: średni (porty w jednym przełączniku, ale własny widok i sesja).

## Cel i zakres

`LPRINT` i `LLIST` w MSX BASIC-u oraz programy wołające BIOS (`LPTOUT`, `LPTSTT`) mają dostarczać bajty na emulowaną drukarkę. Zakres: port drukarki MSX z gotowością i strobem. Poza zakresem: drukarki graficzne MSX, translacja znaków (nagłówki znaków graficznych `01h` + kod).

## Stan w kodzie

- `MsxBus.In/Out` to przełączniki po **młodszym bajcie portu**: VDP `98h/99h`, AY `A0h-A2h`, PPI `A8h-ABh`; nieobsłużone `IN` zwraca `FFh`. **Portów `90h`/`91h` brak**, więc drukarka jest dziś „nieobecna” (`IN` = `FFh`).
- Moduł: `MsxEmulatorSession`, `MsxViewModel`, **własny** `MsxView.xaml` (pasek kart i podgląd dodać ręcznie), `MsxControllerViewModel`.
- Lokalne ROM-y: `roms/msx/` (C-BIOS `cbios_main_msx1_br.rom`, `cbios_msx1_br.rom`; oryginalne `cf-3300_basic-bios1.rom`, `vg8010_basic-bios1.rom`, `vg8020_basic-bios1.rom`). **BIOS-y mogą się różnić obsługą drukarki**; testować na tym, którego używa domyślny profil.
- Testy: `tests/Modules/WpfApp4.Modules.Msx.Tests`.

## Sprzęt i protokół (**[do weryfikacji]** w BIOS-ie)

| Fakt | Jak sprawdzić |
|---|---|
| Port `90h`: odczyt bit 1 = zajęta; zapis bit 0 = strob | rutyna `LPTOUT` (punkt wejścia `00A5h`) w BIOS-ie, oraz `LPTSTT` (`00A8h`) |
| Port `91h`: zapis danych (8 bitów) | j.w. |
| Polaryzacja strobu (zwykle aktywny niski) i kolejność: dane, strob, koniec strobu | deasemblacja `LPTOUT` |
| `LPRINT` wysyła CR LF; znaki spoza ASCII mają własne zachowanie | test na BASIC-u |
| Drukarka jest standardem we wszystkich MSX1 | dokumentacja standardu |

## Decyzje

| Decyzja | Rekomendacja |
|---|---|
| Opcjonalna czy zawsze | Opcjonalna; bez drukarki `IN 90h` zwraca „zajęta” (bit 1 = 1), a BIOS przerywa na `Ctrl+STOP` |
| Gdzie żyje urządzenie | `MsxPrinter` w `WpfApp4.Emu.Machines.Msx`, podłączane do `MsxBus` przez porty `90h`/`91h` |
| Zestawy BIOS | Najpierw domyślny profil; sprawdzić C-BIOS i jeden oryginalny, opisać różnice |

## Checklista

### A. Weryfikacja sprzętu
- [ ] Zdeasemblować `LPTOUT` i `LPTSTT` w BIOS-ach z `roms/msx/`; spisać polaryzację, bity i kolejność. Opisać różnice między C-BIOS a oryginałem.

### B. Testy (czerwone)
- [ ] `MsxPrinter`: gotowość, strob na zboczu, bajt tylko raz, limit.
- [ ] `MsxBus`: `OUT 91h` + strob na `90h` dostarcza bajt; `IN 90h` zwraca bit 1 zgodnie z gotowością; inne porty bez zmian (testy PPI, AY, VDP bez zmian).
- [ ] Test na BIOS-ie MSX (gdy lokalny): wpisać `LPRINT "HI"`, oczekiwać `H`, `I`, CR, LF; pomijany, gdy brak ROM-u.

### C. Emulacja
- [ ] `MsxPrinter` i porty `90h`/`91h` w `MsxBus.In/Out`; urządzenie w `Devices` (`printer`); `Reset` zeruje strob.

### D. Sesja i widok
- [ ] `MsxEmulatorSession`: `PrinterHost`, podłączanie przy każdym budowaniu maszyny (zmiana modelu, kartridż, reset); drukarka przeżywa przebudowę, test mutacyjny.
- [ ] `MsxViewModel`: `IEmulatorPrinterController`, `Printout`, rozszerzenia `printer-*`.
- [ ] `MsxView.xaml`: pasek „Monitor / Wydruk”, podgląd, `PrinterCard`.
- [ ] Testy modelu widoku.

### E. MCP i dokumentacja
- [ ] Opis `emulator_control`, `McpServerTests`; `printers.md`, `machines-roadmap.md`, `platformSpecificTodo` komputera `msx`, `validate`.

### F. Test w aplikacji (MCP)
- [ ] Tymczasowa kopia `msx`, `printer-fx80`, `LPRINT "MSX PRINTS"`, bajty, karta „Wydruk”, `printer_save`; posprzątać, porównać ustawienia.

### G. Odbiór
- [ ] Definicja ukończenia z [README](README.md); commit `feat(msx): print through the printer ports`.

## Ryzyka i ograniczenia do opisania

- Znaki graficzne MSX i nagłówek `01h` nie są mapowane; wydruk ich pokaże jako znaki zastępcze.
- Różnice między BIOS-ami: test na jednym nie dowodzi działania na drugim.
