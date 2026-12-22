# Intel 8087 FPU

## Cel i zakres

Karta techniczna komponentu emulowanego w WpfApp4. Maszyny podano jako miejsca integracji, nie jako deklarację pełnej zgodności sprzętowej.

## Stan

🟠 Kod komponentu istnieje. Poziom pokrycia i znane braki: [checklista układów](../../checklist.md).

## Implementacja

- Kod: [Fpu8087.cs](../../../../../src/Emulation/WpfApp4.Emu.Cpu.I8086/Fpu/Fpu8087.cs).
- Użycie: Koprocesory 8087/80287/80387.


## Walidacja i referencje

Testy, ograniczenia i wybrane źródła porównawcze są wskazane w [checkliście](../../checklist.md) oraz [inwentarzu](../../inventory.md). Obecność implementacji nie potwierdza pełnej zgodności wszystkich rewizji układu.

## Wyjątki i czas

- 8087 FENI/FDISI zmieniają IEM (CW bit 7). Niezamaskowany wyjątek ustawia IR (SW bit 7). WAIT może zgłosić żądanie mimo IEM. FNCLEX kasuje flagi i IR. W IBM 5150 port A0h bit 7 otwiera bramkę NMI, po resecie zamkniętą.
- 80287 ignoruje FENI/FDISI. AT kieruje błąd na IRQ13; FNCLEX kasuje stan NPX, zapis zera do F0h kasuje zatrzask płyty i IRQ13, F1h resetuje koprocesor. Czasy NPX pochodzą z tabeli 2-14 Intela i są przeliczane na takty CPU w stosunku 3:2 dla zegarów AT (CPU CLK/2, NPX CLK/3), z zaokrągleniem w górę na instrukcję.
- Czas mnożenia zależy od rzeczywistych znaczących operandów. Model szacuje je według ustawienia precyzji. Zapisy i odtworzenia środowiska mają czas szacunkowy 200 taktów NPX, ponieważ pełny czas zależy od transferów magistrali.
- Model liczy wynik synchronicznie i używa typowych czasów instrukcji. Nie odtwarza faz zegara ani transferów. Flagi i maski obejmują invalid, zero divide, denormal dla operandów pamięciowych, overflow/underflow przy zapisie m32 oraz precision przy konwersji m32, FIST i FRNDINT. Niezamaskowany błąd zakresu zapisu m32 lub niepoprawnego FIST wstrzymuje zapis i pop. FLD ładuje denormal także przy niezamaskowanym DE. Reguły konwersji odnoszą się do tabeli 1-17 Intela 287.
- Arytmetyka używa `double`. Nie wykrywa wszystkich wyjątków wyników pośrednich, nie odtwarza precyzji 80-bitowej ani pełnego zaokrąglania arytmetyki i obsługi wyjątków. W szczególności nie modeluje skalowanych wyników wyjątków arytmetycznych. Podgląd Whetstone poniżej nie stanowi pomiaru sprzętowego.

Źródła sprzętowe [Intel 8087 Numeric Supplement](https://ethw-images.s3.us-east-va.perf.cloud.ovh.us/ieee/2/2f/Intel_8086_family_users_numeric_supp.pdf) (S-19, S-26), [Intel 80286/80287 Programmer’s Reference](https://bitsavers.trailing-edge.com/components/intel/80286/210498-005_80286_and_80287_Programmers_Reference_Manual_1987.pdf) (tab. 2-14, dodatek B), [Intel 80287 data sheet](https://bitsavers.trailing-edge.com/components/intel/_dataSheets/80287_Data_Sheet_Feb83.pdf), [IBM 5150 Technical Reference](https://www.ibm-pc.se/manuals/ibm/5150/IBM_5150_Technical_Reference_6322507_APR84.pdf) (mapa I/O i przerwania).

Zatrzask F0h opisuje [IBM PC AT Technical Reference](https://bitsavers.trailing-edge.com/pdf/ibm/pc/at/6139362_PC_AT_Technical_Reference_Sep85.pdf) w sekcji koprocesora. Testy sprawdzają, że FNCLEX sam nie kasuje żądania zatrzaśniętego przez płytę.

## Lokalny Whetstone

Próba PC/AT 5170 w trybie fast dała 200,0 KIPS dla 10 pętli. Wynik pochodzi z emulacji. Wykorzystano pole Landmark istniejącego weryfikatora do odczytu wiersza Whetstone. Licznik cykli obserwacji obejmuje uruchomienie programu i oczekiwanie na ekran. Czas samego testu nie jest zapisywany przez weryfikator.

Źródło [TI/Painter Whetstone](https://github.com/varigit/arm_benchmarks/blob/902b0b327dfe1c4fda0bf8e65784d8d944fafa71/whetstone/whetstone.c) zawiera licencję BSD-3-Clause TI i zgodę Painter Engineering z 1998 r. Zachowaj oba komentarze licencyjne. SHA256 źródła to `E6D5F83D33CC6F426DC4369A417109C6BB14AF033465DD4309A616E0FEF61A70`. Źródła i binariów nie trzeba dodawać do repozytorium.

Pobierz źródło do nowego katalogu roboczego poza śledzonymi plikami. Sprawdź SHA256 przez `Get-FileHash`. W środowisku Open Watcom dla DOS, z ustawionymi `WATCOM`, `PATH` i `INCLUDE`, zbuduj program poleceniem `wcl -zq -bt=dos -0 -ms -os -fpi87 -fe=Whet.exe whetstone.c`.

Weryfikator wymaga lokalnego bootowalnego obrazu FAT12 z DOS i programem DHRY2. Na nowej kopii obrazu dodaj `WHET.EXE` i plik `WTEST.BAT` zawierający dwie linie `@echo off` oraz `WHET 10`. Narzędzie [hdd_add_tree.py](../../../../../tools/dos/lib/hdd_add_tree.py) obsługuje obrazy z MBR. Aby użyć go dla dyskietki, poprzedź obraz tymczasowym sektorem MBR z partycją FAT12 zaczynającą się od sektora 1, wykonaj kopiowanie i usuń ten sektor z kopii. W próbie użyto lokalnego obrazu przygotowanego dla weryfikatora profili.

Poniższe polecenia przygotowują kopię po zbudowaniu `Whet.exe` w katalogu `$work`. Ustaw `$boot` na własny obraz 1,2 MB z DOS i DHRY2 w formacie wyniku weryfikatora.

```powershell
$work = (Resolve-Path artifacts/whetstone-local).Path
$boot = 'C:/local/dos-dhry2.img'
$data = [IO.File]::ReadAllBytes($boot)
$mbr = [byte[]]::new(512)
$mbr[450] = 1
[BitConverter]::GetBytes([uint32]1).CopyTo($mbr, 454)
$sectorCount = $data.Length / 512
[BitConverter]::GetBytes([uint32]$sectorCount).CopyTo($mbr, 458)
$mbr[510] = 85
$mbr[511] = 170
[IO.File]::WriteAllBytes("$work/wrapper.img", [byte[]]($mbr + $data))
Set-Content "$work/WTEST.BAT" '@echo off', 'WHET 10' -Encoding ascii
python tools/dos/lib/hdd_add_tree.py "$work/wrapper.img" "WHET.EXE=$work/Whet.exe" "WTEST.BAT=$work/WTEST.BAT"
$wrapped = [IO.File]::ReadAllBytes("$work/wrapper.img")
$image = [byte[]]::new($wrapped.Length - 512)
[Array]::Copy($wrapped, 512, $image, 0, $image.Length)
[IO.File]::WriteAllBytes("$work/whet-boot.img", $image)
```

Utwórz lokalny plik `assets.json` z poniższą zawartością, podając własne ścieżki do ROM-ów i kopii obrazu.

```json
{
  "ibm-pc-5170": {
    "bios": "C:/local/at.rom",
    "videoRom": "C:/local/ega.rom",
    "floppy": "C:/local/whet-boot.img",
    "landmarkCommand": "WTEST",
    "landmarkResult": "C Converted Double Precision Whetstones:\\s*(?<score>[0-9.]+) KIPS"
  }
}
```

Uruchom `dotnet run -c Release --project tools/profile-verify -- verify --profile ibm-pc-5170 --timing fast --assets C:/local/assets.json --output C:/local/results`. W raporcie pozycja `Landmark` zawiera w tym przypadku wynik Whetstone. Użyj programu i obrazu z wynikiem poniżej 1000 KIPS albo dostosuj wzorzec do jednostki MIPS.

## Powiązane materiały

[Indeks układów](../../README.md), [checklista](../../checklist.md).
