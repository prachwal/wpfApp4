# 3. Amstrad CPC: port drukarki

Zależy od: [etap 0](00-fundament.md). Rozmiar: średni (nowy kod tylko w warstwie portów, ale własny widok i sesja).

## Cel i zakres

`PRINT #8`, `LIST #8`, `LPRINT`-odpowiedniki BASIC-a Locomotive i programy używające firmware'u drukarki (`MC PRINT CHAR`) mają dostarczać bajty na emulowaną drukarkę. Zakres: równoległy port drukarki CPC (464, 664, 6128) z gotowością i strobem. Poza zakresem: drukarka DMP-2000 jako osobny profil (używamy FX-80), tłumaczenie znaków z tabeli firmware'u (odnotować).

## Stan w kodzie

- `CpcBus` dekoduje porty po bitach adresu: gate array `(port & 0xC000) == 0x4000`, CRTC `(port & 0x4000) == 0`, ROM górny `(port & 0x2000) == 0`, PPI `(port & 0x0800) == 0`, kontroler dysków. **Drukarka (A12 = 0) nie jest obsługiwana.**
- `CpcPpi.ReadPortB`: stała `PortBBase = 0x7E` z komentarzem „drukarka zajęta = 1 (bit 6)”. **Drukarka jest dziś zawsze zajęta**, więc firmware, który czeka na gotowość, wisi (jak Kaypro przed poprawką).
- Moduł: `CpcEmulatorSession`, `AmstradViewModel`, **własny** `AmstradView.xaml` (pasek kart i podgląd dodać ręcznie, tak jak w C64 i Kaypro), `AmstradControllerViewModel`.
- Lokalne ROM-y: `roms/amstrad-cpc/` (`cpc464.rom`, `cpc6128.rom`, `amsdos.rom`). Testy: `tests/Modules/WpfApp4.Modules.Amstrad.Tests`.

## Sprzęt i protokół (**[do weryfikacji]** w firmware'ie)

| Fakt | Jak sprawdzić |
|---|---|
| Dane drukarki: zapis `OUT` na port z A12 = 0 (zwykle `$EFxx`); bity 0-6 to dane, bit 7 to strob | rutyna „MC PRINT CHAR” (wektor `&BD2B`) w `cpc464.rom` |
| Gotowość: PPI port B bit 6 = 1 to zajęta; 0 to gotowa | `CpcPpi.PortBBase` i rutyna czekająca w firmware'ie |
| Polaryzacja i kolejność strobu (dane, strob niski, strob wysoki) | j.w., deasemblacja pętli wysyłającej znak |
| BASIC wysyła CR LF na koniec wiersza; firmware ma tablicę tłumaczenia znaków dla drukarki | test na prawdziwym BASIC-u |
| Port drukarki jest we wszystkich modelach CPC (464, 664, 6128) | dokumentacja Amstrada |

**Zasada z Kaypro:** nie ustalać bitów z pamięci. Najpierw adres rutyny w ROM-ie i opis pętli, dopiero potem kod.

## Decyzje

| Decyzja | Rekomendacja |
|---|---|
| Opcjonalna czy zawsze | Opcjonalna (`printer-fx80`, `printer-fx100`); bez drukarki bit zajętości = 1 jak dziś |
| Gdzie żyje urządzenie | Nowa klasa `CpcPrinter` (bajt, strob, gotowość) w `WpfApp4.Emu.Machines.Cpc`, podłączana do `CpcBus` i `CpcPpi` (gotowość) |
| Domyślny profil | FX-80 (DMP-2000 był zgodny z Epsonem; potwierdzić w dokumentacji) |

## Checklista

### A. Weryfikacja sprzętu
- [ ] Zdeasemblować „MC PRINT CHAR” i „MC BUSY PRINTER” w `cpc464.rom` i `cpc6128.rom`; spisać port, bit strobu, polaryzację, bit gotowości.
- [ ] Sprawdzić, czy 6128 różni się od 464 (inny wektor, ten sam port).

### B. Testy (czerwone)
- [ ] `CpcPrinter`: gotowość, strob na zboczu, bajt tylko raz na strob, limit.
- [ ] `CpcBus`: `OUT` na `$EFxx` z danymi i strobem dostarcza bajt; `IN` z PPI port B bit 6 zależy od `CpcPrinter` (bez drukarki 1, z drukarką 0), pozostałe bity portu B bez zmian (vsync, taśma).
- [ ] Test regresji: istniejące testy PPI i bus bez zmian.
- [ ] Test na ROM-ie CPC (gdy lokalny): wpisać `PRINT #8,"HI"`, oczekiwać `H`, `I`, CR, LF na liście; pomijany, gdy brak ROM-u.

### C. Emulacja
- [ ] `CpcPrinter` w warstwie maszyny; port `$EFxx` w `CpcBus.Out`; bit 6 portu B w `CpcPpi` czyta gotowość z drukarki (wstrzyknąć delegat, nie referencję do bus).
- [ ] Urządzenie w `Devices` pod kluczem `printer`; `Reset` zeruje strob.

### D. Sesja i widok
- [ ] `CpcEmulatorSession`: `PrinterHost`, podłączanie przy każdym budowaniu maszyny (zmiana modelu 464/664/6128, reset); drukarka przeżywa przebudowę, test mutacyjny.
- [ ] `AmstradViewModel`: `IEmulatorPrinterController`, `Printout`, rozszerzenia `printer-*` w `Expansions` i `CopyExpansionIds`.
- [ ] `AmstradView.xaml`: pasek „Monitor / Wydruk”, podgląd w lewej kolumnie (tak jak w `EmulatorView.xaml`), `PrinterCard` w panelu bocznym; nie zmienić nazw istniejących identyfikatorów.
- [ ] Testy modelu widoku.

### E. MCP i dokumentacja
- [ ] Opis `emulator_control`, `McpServerTests`; `printers.md`, `machines-roadmap.md`, `platformSpecificTodo` komputera `amstrad`, `validate`.

### F. Test w aplikacji (MCP)
- [ ] Tymczasowa kopia `amstrad`, `printer-fx80`, `PRINT #8,"CPC PRINTS"`, bajty, karta „Wydruk”, `printer_save`; posprzątać, porównać ustawienia.

### G. Odbiór
- [ ] Definicja ukończenia z [README](README.md); commit `feat(amstrad): print through the printer port`.

## Ryzyka i ograniczenia do opisania

- Znaki powyżej 127 i tablica tłumaczenia firmware'u: w pierwszej wersji nie mapowane.
- Przy zmianie bitu 6 portu B uważać na kod taśmy i vsync, który z niego korzysta.
