# Lokalne materiały testowe Python

## Cel i zakres

Narzędzia tworzą manifesty pochodzenia i bezpieczne kopie materiałów do niezależnych testów emulatora. Nie pobierają plików ani nie potwierdzają praw do ich użycia.

## Stan

Obowiązuje. Wymagany jest Python 3.11 lub nowszy i biblioteka standardowa.

## Obsługa

`python scripts/material-manifest.py --help` pokazuje polecenia. Obszar roboczy musi znajdować się poza repozytorium. Przykładowa inicjalizacja w PowerShellu tworzy katalogi `original`, `reconstructed`, `synthetic`, `captures` i `reports`.

```powershell
python scripts/material-manifest.py init "$env:USERPROFILE\emulator-materials"
python scripts/material-manifest.py copy --help
python scripts/material-manifest.py verify --help
```

Polecenie `copy` przyjmuje obszar, lokalne źródło i nazwę nowego pliku. Wymaga rodzaju materiału, urządzenia, rozmiaru, CRC32 i SHA-1. Przykład użycia z lokalnym plikiem testowym wymaga podstawienia jego rzeczywistych sum.

```powershell
python scripts/material-manifest.py copy "$env:USERPROFILE\emulator-materials" input.bin sample.bin --kind original_dump --device "test device" --size 3 --crc32 352441C2 --sha1 A9993E364706816ABA3E25717850C26C9CD0D89D
python scripts/material-manifest.py verify "$env:USERPROFILE\emulator-materials\original\sample.bin.json"
```

Kopia i manifest są tworzone bez nadpisywania. Manifest zawiera wersję schematu i generatora, urządzenie, rewizję, źródło, sumy, parametry, ograniczenia i licencję. Nieznane wartości mają oznaczenie `unknown`. Kolejność pól i format zapisu są stałe. Moduł [material_manifest.py](../../../../scripts/material_manifest.py) udostępnia też `write_artifact` dla kolejnych generatorów.

## Ograniczenia

Sumy potwierdzają zgodność bajtów, a nie autentyczność źródła lub licencję. Weryfikacja obejmuje plik i manifest w tym samym katalogu. Kopia wymaga jawnie podanych oczekiwanych sum. Oryginały, przechwycenia i dane prywatne pozostają poza repozytorium.

Próby uruchomieniowe korzystają z istniejących skryptów MCP. Przed wywołaniem sprawdź `GET /health`, zainicjuj sesję i odczytaj `tools/list`. Dopasuj argumenty do schematu, zachowaj identyfikator instancji, cykle, stan i logi. Osobną instancję usuń w bloku `finally`, również po błędzie.

## Weryfikacja

`python -m unittest discover -s scripts -p test_material_manifest.py` sprawdza poprawne i uszkodzone dane, brak nadpisywania, ścieżki i deterministyczność. [Kontrola materiałów Sord/MTX](../../../../scripts/check-sord-mtx-materials.py) używa tej samej funkcji obliczania sum.
