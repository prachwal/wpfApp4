# 4. MSX1: port drukarki `90h`/`91h`

Zależy od: [etap 0](00-fundament.md). Rozmiar: średni (porty w jednym przełączniku, ale własny widok i sesja).

## Cel i zakres

`LPRINT` i `LLIST` w MSX BASIC-u oraz programy wołające BIOS (`LPTOUT`, `LPTSTT`) mają dostarczać bajty na emulowaną drukarkę. Zakres: port drukarki MSX z gotowością i strobem. Poza zakresem: drukarki graficzne MSX, translacja znaków (nagłówki znaków graficznych `01h` + kod).

## Stan w kodzie

- `MsxBus.In/Out` to przełączniki po **młodszym bajcie portu**: VDP `98h/99h`, AY `A0h-A2h`, PPI `A8h-ABh`; nieobsłużone `IN` zwraca `FFh`. **Portów `90h`/`91h` brak**, więc drukarka jest dziś „nieobecna” (`IN` = `FFh`).
- Moduł: `MsxEmulatorSession`, `MsxViewModel`, **własny** `MsxView.xaml` (pasek kart i podgląd dodać ręcznie), `MsxControllerViewModel`.
- Lokalne ROM-y: `roms/msx/` (C-BIOS `cbios_main_msx1_br.rom`, `cbios_msx1_br.rom`; oryginalne `cf-3300_basic-bios1.rom`, `vg8010_basic-bios1.rom`, `vg8020_basic-bios1.rom`). **BIOS-y mogą się różnić obsługą drukarki**; testować na tym, którego używa domyślny profil.
- Testy: `tests/Modules/WpfApp4.Modules.Msx.Tests`.

## Sprzęt i protokół (sprawdzone w lokalnych BIOS-ach)

| Fakt | Jak sprawdzić |
|---|---|
| Port `90h`: odczyt bit 1 = zajęta; zapis bit 0 = `/STROBE` | `LPTSTT` (`00A8h`) w C-BIOS i VG-8020 BIOS odczytuje port `90h` i testuje bit 1 |
| Port `91h`: zapis danych (8 bitów) | lokalny `LPTOUT` (`00A5h`) zapisuje znak do portu `91h` |
| Polaryzacja i kolejność strobu | `LPTOUT` zapisuje dane, potem 0 na `90h`, potem `FFh`; niski impuls (zbocze 1→0) wyzwala znak |
| `LPRINT` wysyła CR LF | lokalny test na VG-8020 BASIC: `LPRINT "HI"` daje `H`, `I`, CR, LF |
| Standard i różnice BIOS-ów | C-BIOS i BIOS VG-8020 mają ten sam protokół portów; C-BIOS w lokalnej konfiguracji jest tylko startowym BIOS-em kartridży, więc nie nadaje się do testu BASIC-a |

## Decyzje

| Decyzja | Rekomendacja |
|---|---|
| Opcjonalna czy zawsze | Opcjonalna; bez drukarki `IN 90h` zwraca „zajęta” (bit 1 = 1), a BIOS przerywa na `Ctrl+STOP` |
| Gdzie żyje urządzenie | `MsxPrinter` w `WpfApp4.Emu.Machines.Msx`, podłączane do `MsxBus` przez porty `90h`/`91h` |
| Zestawy BIOS | Najpierw domyślny profil; sprawdzić C-BIOS i jeden oryginalny, opisać różnice |

## Checklista

### A. Weryfikacja sprzętu
- [x] Zdeasemblować `LPTOUT` i `LPTSTT` w C-BIOS, CF-3300 i VG-8020 BIOS; spisać polaryzację, bity i kolejność. Opisać różnicę w zachowaniu C-BIOS (bez BASIC-a w tej konfiguracji).

### B. Testy (czerwone)
- [x] `MsxPrinter`: gotowość, strob na zboczu opadającym, bajt tylko raz, limit.
- [x] `MsxBus`: `OUT 91h` + strob na `90h` dostarcza bajt; `IN 90h` odzwierciedla bit 1 busy; inne porty bez zmian.
- [x] Test na lokalnym BIOS-ie VG-8020 BASIC: `LPRINT "HI"` daje `H`, `I`, CR, LF; pomijany, gdy brak ROM-u.

### C. Emulacja
- [x] `MsxPrinter` i porty `90h`/`91h` w `MsxBus.In/Out`; urządzenie w `Devices` (`printer`); `Reset` ustawia strob w stan spoczynku.

### D. Sesja i widok
- [x] `MsxEmulatorSession`: `PrinterHost`, drukarka podłączana przy przebudowie BIOS-u, test trwałości.
- [x] `MsxViewModel`: `IEmulatorPrinterController`, `Printout`, rozszerzenia `printer-*`.
- [x] `MsxView.xaml`: pasek „Monitor / Wydruk”, podgląd, `PrinterCard`.
- [x] Testy modelu widoku.

### E. MCP i dokumentacja
- [x] Opis `emulator_control`, `McpServerTests`; `printers.md`, `machines-roadmap.md`, `platformSpecificTodo` komputera `msx`, `validate`.

### F. Test w aplikacji (MCP)
- [x] Tymczasowa kopia `msx-2`, BIOS `vg8020`, `printer-fx80`, `LPRINT "MSX PRINTS"` dał 12 bajtów; karta drukarki pokazała stan, `printer_save` zapisał PNG. Kopia/PNG usunięte, kafelek `msx` wrócił do `cbios`.

### G. Odbiór
- [x] Definicja ukończenia z [README](README.md): sprzęt, testy urządzenia/busu i lokalnego BIOS-u, trwałość przy zmianie BIOS-u, panel, MCP, dokumentacja, test aplikacji; build modułu 0 ostrzeżeń/błędów, 24 testy modułu i 65 testów MCP, `validate` OK.
- [x] Commit `feat(msx): print through the printer ports`.

## Ryzyka i ograniczenia do opisania

- Znaki graficzne MSX i nagłówek `01h` nie są mapowane; wydruk ich pokaże jako znaki zastępcze.
- Różnice między BIOS-ami: test na jednym nie dowodzi działania na drugim.

## Źródła

- MSX2 Technical Handbook, „Access to the Printer” — porty i standardowe BIOS API: <https://konamiman.github.io/MSX2-Technical-Handbook/md/Chapter5a.html>
- MSX Wiki, Printer programming — port `90h` bit 1 BUSY, `91h` data i niski impuls strobe: <https://direct.msx.org/wiki/Printer_programming>
- Lokalna deasemblacja: `cbios_main_msx1_br.rom` (`LPTOUT 14D9h`, `LPTSTT 1503h`), `cf-3300_basic-bios1.rom` i `vg8020_basic-bios1.rom` (`LPTOUT 085Dh`, `LPTSTT 0884h`).
