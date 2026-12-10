# Zadania wspólne

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md).

## S1. Debugger z adresami 24-bitowymi

**Po co:** podgląd kodu i rejestrów powyżej 64 KiB, m.in. ROM-u i układów Amigi oraz I/O Sinclaira QL.

**Zakres:** `IEmulatorDebuggerController`, `IMachineDebugSession`, sesje maszyn, wspólne panele debuggera i akcje MCP
`debug_*`. Limit adresu to `$FFFFFF` dla maszyn 68000, `$0FFFFF` dla QL i `$FFFF` dla dotychczasowych debuggerów
16-bitowych.

**Interfejs:** `ReadMemory(uint address, int length)`, `DisassembleAt(uint address, int instructionCount)`,
`ToggleBreakpoint(uint address)`, `IReadOnlyList<uint> GetBreakpoints()`.

- [x] Test w `tests/Modules/WpfApp4.Modules.Amiga.Tests`: odczyt ROM-u pod `$FC0000`, deasemblacja i zatrzymanie na
  punkcie przerwania w ROM-ie.
- [x] Kontrakty, panele i sesje przyjmują `uint`. Dotychczasowe debugery 16-bitowe maskują adres do `$FFFF`.
- [x] Test MCP: `debug_read_memory` przyjmuje `$FC0000`; adres poza przestrzenią maszyny zwraca błąd narzędzia.
- [x] Zaktualizowana checklista i opis MCP.

**Odbiór przez MCP (2026-12-09):** Amiga zwróciła `11114EF9` spod `$FC0000` (porównane z lokalnym Kickstartem) i
`FFFF2000` spod `$DFF000`. Narzędzie zgłosiło punkt przerwania pod `$FC0008` i odrzuciło adres `$1000000`.

## S2. Dźwięk stereo

**Po co:** Amiga i X68000 grają w stereo, a `WinMmPcmPlayer` przyjmuje tylko mono i powiela je na oba kanały.

**Pliki:** `src/WpfApp4.Abstractions/Services/WinMmPcmPlayer.cs`, `WavStreamRecorder` (ten sam katalog),
`src/Emulation/WpfApp4.Emu.Abstractions/IAudioStreamSource.cs`.

**Interfejs:**
```csharp
/// <summary>Próbki parami lewa, prawa; zwraca liczbę par.</summary>
public interface IStereoAudioStreamSource : IAudioStreamSource
{
    int ReadStereoSamples(Span<short> interleaved);
}
```
`WinMmPcmPlayer` dostaje konstruktor z `int sourceChannels = 1`; `WavStreamRecorder.Start(path, sampleRate, channels = 1)`.

- [x] Testy: WAV z `channels: 2` ma w nagłówku 2 kanały i `BlockAlign` 4; mono zostaje bajt w bajt bez zmian.
- [x] Test napełniania bufora: źródło stereo nie jest powielane; ustawienie „tylko lewy/prawy” nadal działa.

**Odbiór:** razem z A1.

## S3. SCC Zilog 8530 (Mac, X68000, Lisa)

**Pliki:** `src/Emulation/WpfApp4.Emu.Abstractions/Chips/Scc8530.cs`, testy
`tests/Emulation/WpfApp4.Emu.Abstractions.Tests/Scc8530Tests.cs`.

**Interfejs:** `public sealed class Scc8530 : IDevice` z `byte ReadControl(int channel)` (0 = A, 1 = B),
`void WriteControl(int channel, byte value)`, `byte ReadData(int channel)`, `void WriteData(int channel, byte value)`,
`void SetDcd(int channel, bool level)`, `void SetCts(int channel, bool level)`, `void Receive(int channel, byte value)`,
`event Action<int, byte>? Transmitted`, `bool Irq { get; }`, `Scc8530Snapshot Capture()`, `void Restore(Scc8530Snapshot)`.

**[ZE ŹRÓDŁA]** karta katalogowa Zilog Z8530. Zakres: tryb asynchroniczny i przerwania zewnętrzne; bez SDLC.

- [x] Wskaźnik rejestru: `WriteControl(0, 0x09); WriteControl(0, 0x08)` ustawia WR9 bit MIE; następny zapis trafia znów
  do WR0.
- [x] DCD: WR15 = bit 3, WR1 = bit 0, WR9 = bit 3; `SetDcd(0, true)` daje `Irq`, RR0 bit 3 i RR3 bit 3 w kanale A.
  Komenda `0x10` w WR0 gasi przerwanie.
- [x] Nadawanie: po WR5 bit 3 `WriteData` zgłasza `Transmitted`, RR0 bit 2 (bufor pusty) jest ustawiony.
- [x] Odbiór: po WR3 bit 0 `Receive(1, 0x41)` ustawia RR0 bit 0; `ReadData(1)` zwraca `0x41` i gasi bit.
- [x] Migawka przywraca wskaźnik rejestru, WR/RR i przerwania.
- [x] Magistrale Macintosha, Lisy i X68000 dekodują bazowe porty SCC; IRQ/autowektory i zapis układu są pokryte testami bez ROM-u.
- [ ] Podłączenie do wspólnego panelu portu szeregowego pozostaje otwarte dla Macintosha, Lisy i X68000; nie ma jeszcze taktowania TX/RX.

Zakres obecnej implementacji SCC to rejestry potrzebne do asynchronicznego TX/RX oraz przerwania DCD/CTS. RX ma
jednobajtowy bufor z bitem overrun; `Transmitted` zgłasza znak natychmiast po zapisie (bez czasu bitowego), a `Advance`
nie taktuje portu. Bazowe dekodowanie rejestrów i IRQ istnieje na magistralach Macintosha, X68000 i Lisy. Integracja
z panelem hosta, mysz oraz odbiór systemowy pozostają otwarte.

## S4. MFP 68901 jako układ wspólny

**Pliki:** przenieś `src/Emulation/WpfApp4.Emu.Machines.AtariSt/Mfp68901.cs` do
`src/Emulation/WpfApp4.Emu.Abstractions/Chips/`, popraw `using`, dodaj USART.

S4a obejmuje wyłącznie przeniesienie klasy bez zmiany zachowania. Najpierw znajdź jej rzeczywistą lokalizację,
implementacje, testy i format migawki; ścieżki w tym planie są wskazówką do sprawdzenia, nie założeniem nadrzędnym.

- [x] Testy Atari ST przechodzą po przeniesieniu i korekcie banków źródeł IRQ (34/34).
- [x] Migawki zapisane przed zmianą nadal się wczytują; format bazowy ma dokładnie 114 bajtów.

### S4b. USART MFP

Dodaj obsługę USART dopiero po zakończeniu i osobnym sprawdzeniu S4a. Rejestry (indeks): SCR 19, UCR 20, RSR 21,
TSR 22, UDR 23. Planowane wejścia/wyjścia układu: `Receive(byte value)` i `Transmitted`; szczegółowy kontrakt
nadawania, błędów, czasu znaku i przerwań potwierdź na podstawie karty Motorola MC68901 przed implementacją.
Źródła USART w IERA/IMRA (kanały 15..8; kanały 7..0 są w rejestrach B): bit 4 bufor odbiorczy pełny (źródło 12), bit 3 błąd odbioru (11), bit 2 bufor nadawczy pusty
(10), bit 1 błąd nadawania (9). Układ używa osobnych banków A (źródła 0–7) i B (8–15).

**[ZE ŹRÓDŁA]** [karta Motorola MC68901](https://bitsavers.trailing-edge.com/components/motorola/68000/MC68901_Multi-Function_Peripheral_Jan84.pdf): bity RSR/TSR i czas znaku z Timera D; [AN896A](https://www.bitsavers.org/components/motorola/_appNotes/AN-0896A_Serial_IO_Timer_and_Interface_capabilities_of_the_MC68901_%5BMotorola_1984_10p%5D.pdf) opisuje konfigurację zegara szeregowego.

- [x] `Receive(0x41)` przy włączonym odbiorniku ustawia RSR bit 7 i przerwanie; odczyt UDR gasi bit 7.
- [x] Zapis UDR kończy nadawanie po czasie znaku; status TSR i zgłoszenie bajtu do portu zewnętrznego odpowiadają
  potwierdzonej semantyce sprzętu.
- [x] Stan dodany przez USART nie psuje odczytu starszych migawek (114-bajtowy snapshot MFP przywraca poprzedni układ).
