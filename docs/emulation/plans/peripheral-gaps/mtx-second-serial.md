# MTX — drugi port RS-232

## Stan

Kanały A i B mają niezależne panele i połączenia MCP. Akcje serial_* przyjmują serialPort a lub b. Test magistrali sprawdza izolację kanałów.

## Zakres

Communications Board ma dwa niezależne RS-232. Obecny panel jest połączony z kanałem A DART na 0x0C–0x0F.

## Pliki i implementacja

Obszar zmian: MtxBus.cs; Modules.Mtx.

`MtxBus.In/Out` przekazuje 0x0C–0x0F do `Z80Sio.In/Out`. Kanał B ma osobne `ReceiveSerialB` i `SerialTransmittedB`. Manual MTX opisuje dwa niezależne porty Communications Board.

- [ ] Sprawdzić dekodowanie A/B i zegary CTC w MEMU oraz schemacie. Potwierdzić przypisanie rejestrów i handshake przed zmianą panelu.
- [x] Udostępnić osobne RX/TX i podłączyć oba urządzenia w module oraz MCP.
- [ ] Test równoczesnej pętli A/B, izolacji IRQ i restore podczas transmisji.

## Odbiór

- [x] Test magistrali sprawdza niezależność bajtów A/B. MCP potwierdził podłączenie dwóch urządzeń.
- [ ] Sprawdzić izolację IRQ i odtworzenie aktywnej transmisji przez MCP.

## Źródła

- [Kod emulatora](https://github.com/Memotech-Bill/MEMU)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf)

