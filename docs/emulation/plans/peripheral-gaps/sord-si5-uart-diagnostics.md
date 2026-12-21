# SI-5 i CoCo RS-232 — diagnostyka UART

## Wektory

`python scripts/test_sord_uart_vectors.py` sprawdza logiczne ramki UART, w tym 7E1, 8N1, parzystość, bity stopu i błędne ramki. `scripts/sord_uart_vectors.py` opisuje bity od startu, z najmłodszym bitem danych jako pierwszym. Wartości są poziomami logicznymi UART. Polaryzacja elektryczna RS-232 wymaga osobnego pomiaru.

`python scripts/check-sord-uart-vectors-csharp.py` porównuje 16 wektorów z bieżącym modelem SI-5. Wymaga zbudowanego projektu SordM5 i .NET 10. Sprawdza czas modelowanego transferu, TxRDY/TxEMPTY, RX, przerwanie CTC0, przepełnienie, reset i odtworzenie podczas nadawania. Model jest bajtowy i nie przyjmuje błędnych bitów parzystości ani stopu. Test dekodera błędnych ramek dotyczy wektorów Python, a nie wykrywania tych błędów przez SI-5. CTS/RTS i poziomy elektryczne wymagają pomiaru sprzętowego.

Źródło formatu rejestrów i sygnałów: [Intel 8251A](https://datasheet.octopart.com/P8251A-Intel-datasheet-37652287.pdf#page=15). [Schemat SI-5](https://dlabi.cz/data/imgs/schemata/PCB-schema-M5-SIO.png) nie dostarcza zawartości opcjonalnego EPROM-u. Potrzebne są dwa niezależne odczyty i fotografie płytki oraz zwór. Kartridż M5 Terminal ma 7168 B i nie jest zrzutem SI-5. Diagnostyczny ROM z `check-sord-si5-mcp.py --board-rom` jest syntetyczny.

## CoCo

`python scripts/check-local-peripheral-roms-mcp.py` potwierdził menu Deluxe RS-232 i wysłanie oraz wyświetlenie `Q` w pętli zwrotnej. Użyto profilu `coco`, rozszerzenia `deluxe-rs232`, ustawień 300 bodów, 8N1 i bez Multi-Pak. CoCo używa modelu 6551, którego rejestry i status różnią się od 8251.

Lokalne SHA-1 wynosiły `28B92BEBE35FA4F026A084416D6EA3B1552B63D3` dla `bas13.rom`, `AD927FB4F30746D820CB8B860EBB585E7F095DEA` dla `extbas11.rom` i `3FAD25F3462A0B581B9C182AC11AD90C8FA08CB6` dla `rs232.rom`. Skrypt porównuje SHA-1 ROM-u PAK z oczekiwaną wartością. Skróty BASIC-u zapisano jako lokalną identyfikację próby. Nie ustalono zgodności elektrycznej ani nie zarejestrowano fizycznego przebiegu TX/RX.
