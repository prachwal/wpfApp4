# Opcjonalna magistrala 1 MHz BBC

## Cel i zakres

BbcMicroBus dekoduje SHEILA FE00–FEFF. Brak podłączanych urządzeń magistrali 1 MHz.

## Stan

Opcjonalna ekspansja `jim-ram` udostępnia 16 MB stronicowanej pamięci JIM przez FRED/JIM. Można ją włączyć w panelu BBC lub przez `set_expansion`. Zapis stanu obejmuje pamięć i adres strony. Dostępy 1 MHz dodają jeden lub dwa takty CPU zależnie od fazy zegara.

## Ustalenia techniczne

Mapowanie porównano z b-em `src/mem.c` i `src/6502.c`. FRED FCFF wybiera młodszy bajt strony, FCFE i FCFD rozszerzają adres. FCCB zwraca rozmiar w jednostkach 16 MB. FD00–FDFF udostępnia dane. Bez rozszerzenia odczyt zwraca FF.

## Zadania

Implementacja obejmuje urządzenie JIM RAM według mapowania b-em, bez pozostałych kart FRED/JIM. Cykle oczekiwania są rozliczane po instrukcji CPU. Urządzenia są nadal taktowane na granicy instrukcji.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Program 6502 odczytuje i zapisuje rejestry karty, sprawdza izolację adresów i czas dostępu.

Test xUnit wykonuje program 6502 wybierający strony i zapisujący dane, sprawdza izolację stron, brak urządzenia i odtworzenie stanu. W działającej aplikacji sprawdzono włączenie JIM przez MCP i panel.

Testy CPU sprawdzają oba ustawienia fazy dla odczytu, zapisu i operacji odczyt–modyfikacja–zapis. Obejmują też adresy urządzeń pracujących z częstotliwością 2 MHz.

## Źródła

- [Dokumentacja i kod referencyjny](https://www.retroisle.com/others/acornbbc/techdetail.php)
- [b-em](https://github.com/stardot/b-em/tree/master/src)
- [Mapowanie JIM w b-em](https://github.com/stardot/b-em/blob/master/src/mem.c)
- [Instrukcja sprzętowa BBC, magistrala 1 MHz](https://ftp.nvg.ntnu.no/pub/bbc/doc/A%20Hardware%20Guide%20for%20the%20BBC%20Microcomputer/bbc_hw_03.htm)


