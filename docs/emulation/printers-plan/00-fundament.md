# Etap 0: wspólny fundament

Cel: zanim powstanie czwarta, piąta i szósta kopia tego samego kodu, wydzielić to, co powtarza się w C64, rodzinie Commodore (VIC-20, Plus/4) i Kaypro. Etap jest **refaktorem bez zmiany zachowania** plus kilka drobnych nowych elementów potrzebnych komputerom 1-7. Wykonać go w osobnym commicie (`refactor(printers): ...`) przed pierwszym komputerem.

## Co dziś jest powielone

| Element | C64 | VIC-20 / Plus/4 | Kaypro |
|---|---|---|---|
| Przechwytywanie bajtów, limit 4 MiB, flaga przepełnienia | `IecPrinter` | `IecPrinter` | `KayproParallelPrinter` |
| Sesja: status, ustawienie, renderowanie, zapis, czyszczenie | `C64EmulatorSession.Printer.cs` | `CbmEmulatorSession.Printer.cs` | `KayproEmulatorSession.Printer.cs` |
| Model widoku: tekst statusu, „Zapisz wydruk”, „Nowa kartka”, `RenderPrintout`, `RawPrintout`, `Printout` | `EmulatorViewModel` | `CbmViewModel` | `KayproViewModel` |
| Karta wyboru i licznika bajtów w XAML | `EmulatorView.xaml` | `CbmTemplates.xaml` (`CbmPrinterCard`) | `KayproView.xaml` |
| Pasek „Monitor / Wydruk” i podgląd w XAML | `EmulatorView.xaml`, `KayproView.xaml` ręcznie | `RasterMachineView.xaml` (wspólny) | |

## Zadania

### 0.1 Wspólny rdzeń przechwytywania

- [x] Test najpierw: `PrintCaptureTests` (dodawanie bajtów, limit, `Overflowed`, `Clear`, `ToArray`, bezpieczeństwo wątkowe, `RenderPages(profil)` zgodne z `IecPrinter`).
- [x] Klasa `PrintCapture` w `WpfApp4.Emu.Devices.Printers`: blokada, limit (domyślnie 4 MiB), `Count`, `Overflowed`, `Add`, `ToArray`, `Clear`.
- [x] `IecPrinter` używa `PrintCapture` do danych, ale nadal trzyma zdarzenia per adres wtórny (potrzebne plotterowi 1520). Wszystkie istniejące testy drukarek bez zmian.
- [x] `KayproParallelPrinter` używa `PrintCapture` zamiast własnej listy; zachowanie (`Capturing`, `CaptureLimit`, plik wyjściowy) bez zmian, testy Kaypro bez zmian.

### 0.2 Filtry wejściowe (nowe, potrzebne od komputera 2)

Interpretery drukarek dostają bajty tak, jak je wysłał program. Komputery różnią się końcami linii i zestawami znaków, więc przed interpreterem stoi filtr.

- [x] Interfejs `IPrintInputFilter` (jedna metoda: przetwarza strumień bajtów, może trzymać stan między wywołaniami) i filtry:
  - `LineEndingFilter` (CR → CR LF; LF po CR nie dubluje): TRS-80 i ZX Printer wysyłają sam CR.
  - `AtasciiFilter` (`$9B` → CR LF, `$7D` itd. wg tabeli ATASCII): Atari.
  - `IdentityFilter`: CP/M, CPC, MSX (wysyłają CR LF).
- [x] Testy każdego filtra (granica porcji strumienia: CR na końcu jednej porcji i LF na początku następnej).
- [x] `PrintCapture.RenderPages` przyjmuje filtr; surowe bajty (`RawData`) pozostają **przed** filtrem (eksport `.prn` oddaje to, co wysłał program).

### 0.3 Profile według rodzaju połączenia

- [x] `PrinterProfile` dostaje właściwość `Transports` (IEC, Centronics, SIO, IEEE-488, ZxPrinter) i fabrykę `PrinterProfiles.For(transport)`.
- [x] Test: IEC zwraca dokładnie dzisiejsze sześć profili; Centronics zwraca FX-80 i FX-100 (domyślny FX-80); IEEE-488 zwraca MPS-801 i MPS-803 (przybliżenie 4022/8023, patrz plik PET).
- [x] Identyfikatory `printer-<id>` zostają bez zmian (zgodność wstecz z zapisanymi kafelkami i MCP).

### 0.4 Wspólny host sesji

- [x] Klasa `PrinterHost` (w warstwie, którą widzą wszystkie sesje, np. `WpfApp4.Emu.Devices.Printers`): trzyma profil, rdzeń przechwytywania i filtr; metody `SetPrinter(id)`, `Status`, `RenderPrintout()`, `RawPrintout()`, `Clear()`; zdarzenie zmiany; zwalnianie zasobów. **Nie zna magistrali**: podłączenie do IEC, Centronics, SIO itd. robi sesja przez przekazany delegat `attach/detach`.
- [x] Testy hosta bez żadnej maszyny.
- [x] Sesje C64 i Commodore używają `PrinterHost`; `AttachPrinterUnsafe` i `DetachPrinterUnsafe` zostają w sesji (znają magistralę). Testy `C64PrinterTests`, `Vic20PrinterTests`, `Plus4PrinterTests` bez zmian, w tym mutacja „bez ponownego podłączenia po przebudowie” nadal wykrywana.
- [x] Sesja Kaypro używa `PrinterHost` dla statusu i renderowania (drukarka zostaje „zawsze podłączona”).

### 0.5 Wspólny panel w widoku

- [x] `PrinterPanelViewModel` w Abstractions: lista wyborów (`PrinterChoices`), `PrinterId`, tekst statusu, polecenia „Zapisz wydruk…” i „Nowa kartka”; testy bez okien (wybór, status, zapis do katalogu tymczasowego).
- [x] Kontrolka `PrinterCard` w Abstractions (XAML bez logiki), identyfikatory automatyzacji dla panelu.
- [x] Zastąpić trzy ręczne kopie (C64, `CbmPrinterCard`, Kaypro) jedną kontrolką; identyfikatory `EmulatorPrinterComboBox`, `CbmPrinterComboBox` zachowane jako identyfikatory automatyzacji ustawiane przez model panelu.
- [x] `RasterMachineViewModel`: opcjonalny `PrinterPanel` obok `Printout`; `RasterMachineView` wyświetla wspólną kartę w bocznym panelu, więc komputery na wspólnym widoku (CP/M, TRS-80) otrzymają ją po podłączeniu modelu panelu.

### 0.6 Rozszerzenia MCP

- [x] Wspólna funkcja budująca listę rozszerzeń `printer-*` dla modelu widoku (dziś trzy kopie w `Expansions`, `CopyExpansionIds`, `SetExpansionAttached`).
- [x] Zasada zapisu stanu: zapis stanu maszyny **nie obejmuje** drukarki ani wydruku (jak dziś); wczytanie stanu nie zmienia podłączonej drukarki. Testy C64 i VIC-20.
- [x] Opis narzędzia `emulator_control` w `McpServerHostedService` pobiera profile IEC i ich ID z `PrinterProfiles`; test schematu MCP sprawdza aktualny opis.

### 0.7 Odbiór fundamentu

- [x] Brak zmiany zachowania: pełne testy rozwiązania zielone; testy istniejących drukarek i MCP bez zmiany asercji.
- [x] Test w aplikacji na C64 przez MCP: przy `printer-mps801` polecenie `OPEN4,4:PRINT#4,"HI":CLOSE4` dało 3 bajty; eksport PNG 1241×1754 jest pikselowo identyczny z wydrukiem z wersji przed refaktorem (`2c4c9d6`). Powtórzono po starcie bez pliku `settings.json`: MCP zgłosił 3 bajty i poprawnie zapisał PNG. Tymczasowe kopie C64 usunięto.
- [x] Dokumentacja: `printers.md` opisuje architekturę (`PrintCapture`, filtry, `PrinterHost`, panel) w jednym miejscu.
- [x] Commits `refactor(printers): share capture, filters, and UI` and `refactor(printers): migrate Kaypro to shared hosting`.

## Ryzyka

- Refaktor sesji dotyka kodu, który odbudowuje maszynę (`SwapUnsafe`, `Reconfigure`, `EnsureInitializedUnsafe`): każde z tych miejsc ma wołać podłączenie drukarki. Mutacyjne testy z poprzednich etapów są po to, żeby to wychwycić.
- Zmiana identyfikatorów automatyzacji psuje skrypty MCP: nie zmieniać bez wyraźnej potrzeby.
