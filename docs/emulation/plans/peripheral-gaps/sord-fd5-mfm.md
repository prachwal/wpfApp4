# Sord FD-5 — dekodowanie MFM i eksport sektorów

## Stan

Częściowe. Adapter i eksport sprawdzono na syntetycznych ramkach. Obraz CF-5/G nie jest dostępny lokalnie, więc konwersja tego obrazu i próba BASIC-F przez MCP pozostają otwarte. Obraz nie stanowi zrzutu fizycznego nośnika.

## Format

[Nagłówek HxC](https://github.com/jfdelnero/HxCFloppyEmulator/blob/main/libhxcfe/sources/loaders/mfm_loader/mfm_format.h) opisuje pakowany kontener `HXCMFM\0` z 19-bajtowym nagłówkiem i 11-bajtowymi deskryptorami ścieżek. Wielobajtowe pola nagłówka i deskryptorów są little-endian. Deskryptor wskazuje cylinder, stronę, rozmiar i bezwzględny offset danych. Bity ścieżki są przesyłane od bitu 7. [Loader HxC](https://github.com/jfdelnero/HxCFloppyEmulator/blob/main/libhxcfe/sources/loaders/mfm_loader/mfm_loader.c) potwierdza użycie tabeli.

Rozmiar podany w #48, 500459 B, odpowiada 19 B nagłówka, 40 deskryptorom i 40 ścieżkom po 12500 B. To zgodność rozmiaru z hipotezą jednej strony, bez odczytu pliku nie potwierdza zawartości. `--check-cf5g` wymaga również CRC32 `766FF4BB` i SHA-1 `46CD603ED9F65D979F30ABC61B8772F94A7C095A`.

Adapter rozpoznaje trzy znaczniki synchronizacji A1 z brakującym zegarem, sprawdza kodowanie MFM i odczytuje IDAM oraz DAM/DDAM. CRC-16/CCITT obejmuje trzy bajty A1, znacznik i pole. Każdy rekord JSONL zawiera CHRN, dane, wyniki CRC obu pól, znacznik usuniętych danych, fizyczną ścieżkę i stronę oraz offset i bit w pliku. Błędne CRC blokuje zapis przez CLI. Eksporter wymaga 40 cylindrów, 1 lub 2 stron, sektorów 1–16 po 256 B i zgodności CH z fizycznym położeniem. Kolejność obrazu to cylinder, głowica, sektor zgodnie z [MAME](https://github.com/mamedev/mame/blob/master/src/lib/formats/upd765_dsk.cpp).

## Obsługa

Narzędzie zapisuje wyłącznie nowe pliki w [lokalnym obszarze materiałów](python-materials.md). Źródło jest otwierane wyłącznie do odczytu. Przykład wymaga legalnie dostępnego lokalnego pliku.

```powershell
python scripts/material-manifest.py init "$env:USERPROFILE\emulator-materials"
python scripts/convert-sord-fd5-mfm.py decode fd5_gen.mfm "$env:USERPROFILE\emulator-materials" cf5g.jsonl --kind documented_reconstruction --check-cf5g
python scripts/convert-sord-fd5-mfm.py export "$env:USERPROFILE\emulator-materials\reconstructed\cf5g.jsonl.json" "$env:USERPROFILE\emulator-materials" cf5g.fd5 --heads 1
```

Wyniki mają manifesty SHA-256. `--kind synthetic_fixture` oznacza syntetyczne dane testowe. Sumy nie potwierdzają licencji. Adapter obsługuje kontener HXCMFM z sektorami MFM IBM, bez odzyskiwania uszkodzonych pól, pomiaru czasu impulsów i obsługi FM. Eksport geometrii nie sprawdza systemu plików ani rozruchu.

## Weryfikacja

`python -m unittest discover -s scripts -p test_sord_fd5_mfm.py` sprawdza syntetyczne ramki, niezależne obliczenie CRC, błędy zegara i CRC, zawijanie indeksu, duplikaty, braki, strony oraz obrazy 160 i 320 KiB. Dodatkowo porównano 32 syntetyczne sektory z [dekoderem Greaseweazle](https://github.com/keirf/greaseweazle/blob/master/src/greaseweazle/codec/ibm/ibm.py). Porównanie na rzeczywistym pliku i próba MCP pozostają do wykonania po uzyskaniu źródła.
