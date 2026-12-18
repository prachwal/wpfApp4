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

Uruchom każdy program pod DOS-em na fizycznym 486. Program tworzy w bieżącym katalogu `I486V1.DAT` i nadpisuje istniejący plik o tej nazwie. Po każdym uruchomieniu zachowaj wynik pod osobną nazwą. Zapisz model i oznaczenie procesora oraz wersję DOS-u. Skopiuj pliki do komputera z repozytorium i uruchom testy dla każdego z nich.

```powershell
$env:WPFAPP_I486_CAPTURE = 'C:\captures\I486V1.DAT'
dotnet test tests/Emulation/WpfApp4.Emu.Cpu.I80486.Tests --nologo -v minimal
```

Test `CaptureProgramRunsToDosWrite` może sprawdzić wygenerowany program w emulatorze po ustawieniu `WPFAPP_I486_PROGRAM` na ścieżkę `.COM`. Dla wariantu chronionego sprawdza też wejście do trybu i przywrócenie stanu. Taki wynik sprawdza generator i odtwarzanie. Pomiar sprzętowy wymaga pliku z fizycznego procesora. Zachowuj wyniki osobno dla każdego trybu i szerokości.

Test odtwarzania sprawdza również liczbę, kolejność i operandy wszystkich rekordów. Plik 32-bitowy musi zawierać 360 rekordów, a pliki 8- i 16-bitowe po 288. Uruchom test osobno dla każdego pliku pomiarowego.
