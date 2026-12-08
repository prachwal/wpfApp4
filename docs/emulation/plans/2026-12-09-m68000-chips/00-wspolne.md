# Zadania wspólne

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md).

## S1. Debugger z adresami 24-bitowymi

**Po co:** wszystkie maszyny 68000 mają ROM i I/O powyżej 64 KiB, a debugger widzi tylko dolne 64 KiB. Bez tego nie da
się diagnozować startu ROM-u.

**Pliki:** `src/WpfApp4.Abstractions/Services/EmulatorExtensionContracts.cs` (`IEmulatorDebuggerController`), wszystkie
jego implementacje i użycia (około 9 plików, w tym obsługa MCP `debug_*` i jej schemat z `maximum: 65535`), testy.

**Interfejs:** `ReadMemory(uint address, int length)`, `DisassembleAt(uint address, int instructionCount)`,
`ToggleBreakpoint(uint address)`, `IReadOnlyList<uint> GetBreakpoints()`.

- [ ] Test w `tests/Modules/WpfApp4.Modules.Amiga.Tests`: `ReadMemory(0xFC0000, 4)` zwraca pierwsze cztery bajty ROM-u.
- [ ] Zmień kontrakt; kompilator wskaże wszystkie miejsca. Maszyny 8-bitowe maskują adres do `0xFFFF`.
- [ ] Test MCP: `debug_read_memory` przyjmuje `$FC0000`; adres poza przestrzenią maszyny daje błąd, nie wyjątek.
- [ ] Usuń z checklisty zdania o limicie 16 bitów dla maszyn 68000.

**Odbiór:** na Amidze przez MCP odczytaj `$FC0000` i `$DFF000`.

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

- [ ] Testy: WAV z `channels: 2` ma w nagłówku 2 kanały i `BlockAlign` 4; mono zostaje bajt w bajt bez zmian.
- [ ] Test napełniania bufora: źródło stereo nie jest powielane; ustawienie „tylko lewy/prawy” nadal działa.

**Odbiór:** razem z A1.

## S3. SCC Zilog 8530 (Mac, X68000, Lisa)

**Pliki:** `src/Emulation/WpfApp4.Emu.Abstractions/Chips/Scc8530.cs`, testy
`tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/Scc8530Tests.cs`.

**Interfejs:** `public sealed class Scc8530 : IDevice` z `byte ReadControl(int channel)` (0 = A, 1 = B),
`void WriteControl(int channel, byte value)`, `byte ReadData(int channel)`, `void WriteData(int channel, byte value)`,
`void SetDcd(int channel, bool level)`, `void SetCts(int channel, bool level)`, `void Receive(int channel, byte value)`,
`event Action<int, byte>? Transmitted`, `bool Irq { get; }`, `Scc8530Snapshot Capture()`, `void Restore(Scc8530Snapshot)`.

**[ZE ŹRÓDŁA]** karta katalogowa Zilog Z8530. Zakres: tryb asynchroniczny i przerwania zewnętrzne; bez SDLC.

- [ ] Wskaźnik rejestru: `WriteControl(0, 0x09); WriteControl(0, 0x08)` ustawia WR9 bit MIE; następny zapis trafia znów
  do WR0.
- [ ] DCD: WR15 = bit 3, WR1 = bit 0, WR9 = bit 3; `SetDcd(0, true)` daje `Irq`, RR0 bit 3 i RR3 bit 3 w kanale A.
  Komenda `0x10` w WR0 gasi przerwanie.
- [ ] Nadawanie: po WR5 bit 3 `WriteData` zgłasza `Transmitted`, RR0 bit 2 (bufor pusty) jest ustawiony.
- [ ] Odbiór: po WR3 bit 0 `Receive(1, 0x41)` ustawia RR0 bit 0; `ReadData(1)` zwraca `0x41` i gasi bit.
- [ ] Migawka przywraca wskaźnik rejestru, WR/RR i przerwania.

## S4. MFP 68901 jako układ wspólny, z portem szeregowym

**Pliki:** przenieś `src/Emulation/WpfApp4.Emu.Machines.AtariSt/Mfp68901.cs` do
`src/Emulation/WpfApp4.Emu.Abstractions/Chips/`, popraw `using`, dodaj USART.

**Interfejs (nowe):** `void Receive(byte value)`, `event Action<byte>? Transmitted`. Rejestry (indeks): SCR 19, UCR 20,
RSR 21, TSR 22, UDR 23. Przerwania w IERA: bit 4 bufor odbiorczy pełny, bit 3 błąd odbioru, bit 2 bufor nadawczy
pusty, bit 1 błąd nadawania.

**[ZE ŹRÓDŁA]** karta Motorola MC68901: bity RSR/TSR i czas znaku z Timera D.

- [ ] Samo przeniesienie: testy Atari ST przechodzą bez zmian; commit osobno.
- [ ] `Receive(0x41)` przy włączonym odbiorniku ustawia RSR bit 7 i przerwanie; odczyt UDR gasi bit 7.
- [ ] Zapis UDR zgłasza `Transmitted` po czasie znaku, potem TSR bit 7.
- [ ] Stara migawka MFP (krótsza tablica) nadal się wczytuje.
