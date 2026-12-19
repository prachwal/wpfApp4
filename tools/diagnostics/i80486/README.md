# Pomiar instrukcji 80486

Generator tworzy program DOS `.COM` zapisujący wyniki `BSWAP`, `XADD` i `CMPXCHG`. `XADD` i `CMPXCHG` obejmują operandy rejestrowe i pamięciowe o szerokości 8, 16 i 32 bitów. Program 32-bitowy zapisuje 360 przypadków, pozostałe po 288. Rejestruje EAX, EBX, ECX i flagi. Dla operandów pamięciowych pole ECX zawiera końcową wartość pamięci. Przypadki obejmują równe i różne operandy porównania.

```powershell
python tools/diagnostics/i80486/capture.py I486CAP.COM
python tools/diagnostics/i80486/capture.py I486W16.COM --width 16
python tools/diagnostics/i80486/capture.py I486W08.COM --width 8
```

Wariant trybu chronionego można wygenerować dla każdej szerokości.

```powershell
python tools/diagnostics/i80486/capture.py I486PM.COM --protected
python tools/diagnostics/i80486/capture.py I486PM16.COM --protected --width 16
python tools/diagnostics/i80486/capture.py I486PM08.COM --protected --width 8
python tools/diagnostics/i80486/capture.py I486PG.COM --paging
```

Uruchamiaj go w rzeczywistym trybie DOS, bez EMM386, menedżera DPMI i trybu V86. Program odmawia pracy, gdy bit PE jest już ustawiony. Na czas pomiaru wyłącza przerwania maskowalne, przechodzi do 32-bitowego segmentu kodu chronionego i wykonuje instrukcje z odpowiednimi rozmiarami operandów. Wraca przez segment kodu 16-bitowego i przywraca segmenty, GDTR oraz flagi przerwań. NMI podczas przejścia lub pomiaru nie jest obsługiwane. Samo `--protected` działa bez stronicowania.

Opcja `--paging` włącza tryb chroniony i stronicowanie z mapowaniem tożsamościowym pierwszych 4 MiB. Program tworzy tablice w swoim segmencie i po pomiarze przywraca CR3. Test emulatora sprawdza także bity dostępu i zapisu w tablicach.

Opcja `--page-fault` dodaje próbę zapisu do strony tylko do odczytu przy ustawionym CR0.WP. Program zapisuje kod błędu, CR2 i EIP, pomija niedozwolony zapis, a następnie sprawdza zapis po zmianie uprawnień strony. Przywraca CR0, CR3 i IDTR. Tablica przerwań obsługuje w tym czasie tylko błąd strony. Próba działa na poziomie uprzywilejowania 0.

```powershell
python tools/diagnostics/i80486/capture.py I486PF.COM --page-fault
```

Wariant tworzy również `I486PF.DAT`, nadpisując istniejący plik. Rekord zawiera sygnaturę `I486PF`, wersję 1 jako u16, cztery wartości u32 (kod błędu, CR2, EIP, liczba wyjątków) oraz bajty przed zapisem i po nim. Ustaw `WPFAPP_I486_PF_CAPTURE` na ścieżkę pliku ze sprzętu, aby uruchomić jego walidację w testach.

Opcja `--page-fault-read` obejmuje też próbę odczytu strony nieobecnej.
Tworzy dodatkowy plik `I486PN.DAT` w tym samym formacie, z kodem błędu 0.
Pola dwóch końcowych bajtów zachowują wynik poprzedniej próby zapisu.
Program przywraca obecność strony przed wykonaniem pozostałych pomiarów.

```powershell
python tools/diagnostics/i80486/capture.py I486PN.COM --page-fault-read
```

Ustaw `WPFAPP_I486_PN_CAPTURE` na ścieżkę sprzętowego `I486PN.DAT`,
aby sprawdzić strukturę i kod błędu w teście.

Uruchom każdy program pod DOS-em na fizycznym 486. Program tworzy w bieżącym katalogu `I486V1.DAT` i nadpisuje istniejący plik o tej nazwie. Po każdym uruchomieniu zachowaj wynik pod osobną nazwą. Zapisz model i oznaczenie procesora oraz wersję DOS-u. Skopiuj pliki do komputera z repozytorium i uruchom testy dla każdego z nich.

```powershell
$env:WPFAPP_I486_CAPTURE = 'C:\captures\I486V1.DAT'
dotnet test tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests --nologo -v minimal
```

Test `CaptureProgramRunsToDosWrite` może sprawdzić wygenerowany program w emulatorze po ustawieniu `WPFAPP_I486_PROGRAM` na ścieżkę `.COM`. Dla wariantu chronionego sprawdza też wejście do trybu i przywrócenie stanu. Taki wynik sprawdza generator i odtwarzanie. Pomiar sprzętowy wymaga pliku z fizycznego procesora. Zachowuj wyniki osobno dla każdego trybu i szerokości.

Test odtwarzania sprawdza również liczbę, kolejność i operandy wszystkich rekordów. Plik 32-bitowy musi zawierać 360 rekordów, a pliki 8- i 16-bitowe po 288. Uruchom test osobno dla każdego pliku pomiarowego.

Opcja `--aliases` mierzy także instrukcje ze wspólnymi rejestrami, w tym
`XADD AL,AH`, `XADD AH,AL` i `CMPXCHG` z akumulatorem jako operandem.
Wyniki używają tego samego formatu `I486V1.DAT`. Wariant 8-bitowy zawiera
432 rekordy, a warianty 16- i 32-bitowy po 360. Test rozpoznaje wariant
po kodach operacji. Po uruchomieniu na sprzęcie ustaw `WPFAPP_I486_CAPTURE`
jak w przykładzie powyżej.

```powershell
python tools/diagnostics/i80486/capture.py I486AL08.COM --aliases --width 8
python tools/diagnostics/i80486/capture.py I486AL16.COM --aliases --width 16 --protected
python tools/diagnostics/i80486/capture.py I486AL32.COM --aliases
```

Opcja `--identify` zapisuje dodatkowy plik `I486ID.DAT`, nadpisując istniejący
plik o tej nazwie. Program sprawdza możliwość zmiany EFLAGS.ID przed użyciem
CPUID. Rekord ma 32 bajty: `I486ID`, wersję u16, flagi u32 (bit 0 oznacza
dostępność CPUID), 12 bajtów producenta, sygnaturę CPU u32 i EDX z liścia 1
u32. Pola wielobajtowe mają kolejność little-endian. Bez CPUID pola pozostają
zerowe. Zapisz również oznaczenie z obudowy procesora i konfigurację komputera.

```powershell
python tools/diagnostics/i80486/capture.py I486ID.COM --identify --protected --width 32
```

Test `CaptureProgramRunsToDosWrite` sprawdza identyfikację na modelach DX i DX2,
łącznie ze ścieżką bez CPUID. Zachowanie na starszym fizycznym 486 pozostaje
do potwierdzenia.
