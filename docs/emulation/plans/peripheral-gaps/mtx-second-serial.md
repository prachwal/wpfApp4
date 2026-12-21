# MTX — drugi port RS-232

## Stan

Kanały A i B mają niezależne panele i połączenia MCP. Akcje serial_* przyjmują serialPort a lub b. Test magistrali sprawdza izolację kanałów.

## Zakres

Communications Board ma dwa niezależne RS-232. Obecny panel jest połączony z kanałem A DART na 0x0C–0x0F.

## Pliki i implementacja

Obszar zmian: MtxBus.cs; Modules.Mtx.

`MtxBus.In/Out` przekazuje 0x0C–0x0F do `Z80Sio.In/Out`. Kanał B ma osobne `ReceiveSerialB` i `SerialTransmittedB`. Manual MTX opisuje dwa niezależne porty Communications Board.

- [x] MEMU dekoduje bit 0 jako kanał A/B, bit 1 jako sterowanie/dane. `dart_baud` pobiera zegar CTC z kanału 1 dla A i 2 dla B. Model MTX przesyła bajty bez modelowania czasu bitów i linii handshake.
- [x] Udostępnić osobne RX/TX i podłączyć oba urządzenia w module oraz MCP.
- [x] Test izolacji IRQ A/B i odtworzenia oczekujących danych odbioru w `MtxSerialInterruptTests`.

## Odbiór

- [x] Test magistrali sprawdza niezależność bajtów A/B. MCP potwierdził podłączenie dwóch urządzeń.
- [x] Sprawdzono izolację IRQ i odtworzenie danych w teście magistrali. Odtworzenie aktywnej transmisji przez MCP pozostaje do sprawdzenia.

## Źródła

- [Kod emulatora](https://github.com/Memotech-Bill/MEMU)
- [DART w MEMU](https://github.com/Memotech-Bill/MEMU/blob/main/src/memu/dart.c)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf)

