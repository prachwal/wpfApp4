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
| Dane drukarki: zapis `OUT` na port z A12 = 0; bity 0-6 to dane, bit 7 steruje `/STROBE` | ROM-y 464 i 6128: MC PRINT CHAR (`&BD2B`) zapisuje na `$EFxx`; lokalny kod: offsety obrazu ROM `$0808` i `$0847` |
| Gotowość: PPI port B bit 6 = 1 to zajęta; 0 to gotowa | MC BUSY PRINTER (`&BD2E`) czyta port B i przenosi bit 6 do carry; lokalny offset ROM `$081B` / `$0858` |
| Polaryzacja i kolejność strobu | ROM zapisuje dane z bitem 7=0, potem tę samą wartość z bitem 7=1; `/STROBE` jest odwrócone sprzętowo, więc przejście 0→1 wyzwala znak |
| BASIC i firmware | lokalny test ROM: `PRINT #8,"HI"` daje `H`, `I`, CR, LF. Po wyświetleniu `Ready` ROM gubi pierwsze naciśnięcie podczas odświeżenia ekranu; test najpierw wysyła Enter i czeka 20 ramek. Firmware nie mapuje znaków do tej emulacji |
| Port drukarki 464 i 6128 | obie lokalne implementacje używają tego samego portu i protokołu; CPCwiki opisuje BUSY na bicie 6 portu B, port drukarki A12=0 i D0-D6 (D7 zwarte do masy) |

**Zasada z Kaypro:** nie ustalać bitów z pamięci. Najpierw adres rutyny w ROM-ie i opis pętli, dopiero potem kod.

## Decyzje

| Decyzja | Rekomendacja |
|---|---|
| Opcjonalna czy zawsze | Opcjonalna (`printer-fx80`, `printer-fx100`); bez drukarki bit zajętości = 1 jak dziś |
| Gdzie żyje urządzenie | Nowa klasa `CpcPrinter` (bajt, strob, gotowość) w `WpfApp4.Emu.Machines.Cpc`, podłączana do `CpcBus` i `CpcPpi` (gotowość) |
| Domyślny profil | FX-80 (DMP-2000 był zgodny z Epsonem; potwierdzić w dokumentacji) |

## Checklista

### A. Weryfikacja sprzętu
- [x] Zdeasemblować „MC PRINT CHAR” i „MC BUSY PRINTER” w `cpc464.rom` i `cpc6128.rom`; spisać port, bit strobu, polaryzację, bit gotowości.
- [x] Sprawdzić, czy 6128 różni się od 464 (te same wektory firmware'u i protokół).

### B. Testy (czerwone)
- [x] `CpcPrinter`: gotowość, strob na zboczu, bajt tylko raz na strob, limit.
- [x] `CpcBus`: zapis na porcie drukarki oraz bit 6 PPI odzwierciedlający gotowość; reszta portu zachowana.
- [x] Test regresji: istniejące testy PPI i bus bez zmian.
- [x] Test na ROM-ie CPC: `PRINT #8,"HI"` daje `H`, `I`, CR, LF; pomijany, gdy brak ROM-u.

### C. Emulacja
- [x] `CpcPrinter` w warstwie maszyny; port drukarki w `CpcBus.Out`; bit 6 portu B w `CpcPpi` czyta gotowość.
- [x] Urządzenie w `Devices` pod kluczem `printer`; `Reset` zeruje strob.

### D. Sesja i widok
- [x] `CpcEmulatorSession`: `PrinterHost`, trwały port przy przebudowie maszyny; test mutacyjny.
- [x] `AmstradViewModel`: `IEmulatorPrinterController`, `Printout`, rozszerzenia `printer-*` w `Expansions` i `CopyExpansionIds`.
- [x] `AmstradView.xaml`: pasek „Monitor / Wydruk”, podgląd i `PrinterCard`; istniejące identyfikatory zachowane.
- [x] Testy modelu widoku.

### E. MCP i dokumentacja
- [x] Opis `emulator_control` i `McpServerTests`.
- [x] `printers.md`, `machines-roadmap.md`, `platformSpecificTodo` i `validate`.

### F. Test w aplikacji (MCP)
- [x] Tymczasowa kopia `amstrad`, `printer-fx80`, `PRINT #8,"CPC PRINTS"` (12 bajtów), stan w karcie drukarki, `printer_save` PNG; kopia i plik usunięte. Lista kafelków po próbie identyczna, ustawienia nie zawierają wpisu `amstrad`.

### G. Odbiór
- [x] Definicja ukończenia z [README](README.md): sprzęt, testy urządzenia/busu i lokalnego ROM-u, trwałość przy zmianie modelu, panel, MCP, dokumentacja, test aplikacji; build projektu 0 ostrzeżeń/błędów, 20 testów modułu oraz 65 testów MCP, `validate` OK.
- [x] Commit `feat(amstrad): print through the printer port`.

## Ryzyka i ograniczenia do opisania

- Znaki powyżej 127 i tablica tłumaczenia firmware'u: w pierwszej wersji nie mapowane.
- Przy zmianie bitu 6 portu B uważać na kod taśmy i vsync, który z niego korzysta.

## Źródła

- CPC Tech, port drukarki, `/STROBE`, D0-D6 i BUSY bit 6 portu B: <https://cpctech.cpcwiki.de/docs/connect.html>
- Firmware manual, wektory `MC PRINT CHAR` (`&BD2B`) i `MC BUSY PRINTER` (`&BD2E`): <https://www.cpcwiki.eu/imgs/0/02/CPC_firmware.pdf#page=72>
- Potwierdzenie lokalnych implementacji: `roms/amstrad-cpc/cpc464.rom` i `cpc6128.rom`, deasemblacja bloków wysyłania pod offsetami obrazu ROM `$0808`/`$0847`, odczyt BUSY `$081B`/`$0858`.
