# Układy w emulatorach: spis i duplikaty

## Cel i zakres

Które układy są zaimplementowane, gdzie leży klasa i które maszyny z niej korzystają, oraz gdzie ten sam układ jest
napisany więcej niż raz. Spis nie ocenia wierności układów. Pominięte są klawiatury, nośniki, formaty plików i drukarki.

## Stan

obowiązuje. Aktualizacja: 2026-12-08. Przeszukane `src/Emulation` po nazwach klas, numerach układów w komentarzach i
miejscach tworzenia obiektów. Układ zaszyty w klasie magistrali bez numeru w komentarzu mógł zostać przeoczony.

## Duplikaty

| # | Układ | Implementacje | Różnica i zalecenie |
|---|---|---|---|
| 1 | **CIA 6526** | [Cia6526](../../src/Emulation/WpfApp4.Emu.Devices.C64/Cia6526/Cia6526.cs), [C64Cia](../../src/Emulation/WpfApp4.Emu.Devices.C64/Chips/Cia/C64Cia.cs) | `C64Cia` obsługuje C64 w aplikacji; `Cia6526` Amigę, odtwarzacz SID i Chip demos. Do scalenia po skończeniu układów Amigi. |

Poza duplikatami celowymi: [PsidVic](../../src/Emulation/WpfApp4.Emu.Music.Sid/PsidVic.cs) to sam licznik rastra dla
odtwarzacza SID, nie druga wersja grafiki.

## Plan porządków

Decyzja z 2026-12-08: usunąć wszystkie duplikaty, etapami; pozycje niedotykające Amigi wykonano 2026-12-08, scalenie CIA
czeka na skończenie układów Amigi. Każdy etap ma testy, w ścieżkach gorących pomiar przed i po, oraz osobny commit.

1. Częściowo zrobione: [Ppi8255](../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Ppi8255.cs) przeniesiony do `Emu.Abstractions`; układy wspólne z `Devices.C64` i projektów maszyn nadal do przeniesienia do neutralnego projektu układów.
2. Zrobione: jeden 8255 (PC, CPC, MSX), jeden 6850 ([Mc6850Acia](../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/Mc6850Acia.cs) w Atari ST), jeden UART po drugiej stronie kabla (VIC-20 i C64 na [SerialLineUart](../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLineUart.cs)) oraz jeden `Disassembler6502` ([Cpu.Mos6502](../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/Disassembler6502.cs)).
3. Zrobione: usunięty prosty `C64Machine`; testy przepisane na `C64CycleMachine`.
4. Zrobione: usunięty `VicII`; `VicIIDemos` i `VicIIPictureModes` przeniesione na `Chips/VicII` (`CycleVicIIHost`).
5. Oczekuje (dotyka Amigi): scalić CIA w jedną klasę (C64, Amiga, odtwarzacz SID, Chip demos); pomiar wydajności C64 i Amigi.
6. Zrobione: scalone `Fdc765` i `Upd765` w [Fdc765](../../src/Emulation/WpfApp4.Emu.Devices.C64/Fdc/Fdc765.cs) (`FdcTransferMode.Dma` / `FdcTransferMode.Pio`).

## Układy wspólne (jedna implementacja)

| Układ | Klasa | Kto używa |
|---|---|---|
| VIA 6522 | [Via6522](../../src/Emulation/WpfApp4.Emu.Devices.C64/Via6522/Via6522.cs) | VIC-20, PET, stacja 1541, Macintosh, Apple Lisa |
| PIA 6820/6821 | [Pia6820](../../src/Emulation/WpfApp4.Emu.Devices.C64/Pia/Pia6820.cs) | Apple I, PET, Atari 800 |
| 8255 PPI | [Ppi8255](../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Ppi8255.cs) | PC, Amstrad CPC, MSX, Chip demos |
| CRTC 6845/6545 | [Crtc6545](../../src/Emulation/WpfApp4.Emu.Devices.C64/Crtc/Crtc6545.cs) | Amstrad CPC, PET, PC (CGA, MDA, Hercules) |
| WD1793 (i rodzina) | [Wd1793](../../src/Emulation/WpfApp4.Emu.Devices.C64/Fdc/Wd1793.cs) | Atari ST (przez `AtariStDmaFdc`), Atari 800, Kaypro, MSX, TRS-80, ZX Spectrum (Beta Disk) |
| µPD765 (FDC) | [Fdc765](../../src/Emulation/WpfApp4.Emu.Devices.C64/Fdc/Fdc765.cs) | PC (DMA), Amstrad CPC (PIO), ZX Spectrum (PIO), Chip demos |
| AY-3-8910 / YM2149 | [Ay38910](../../src/Emulation/WpfApp4.Emu.Devices.Ay/Ay38910.cs) | CPC, MSX, ZX Spectrum, Atari ST, odtwarzacz AY |
| SID 6581 | [Mos6581Sid](../../src/Emulation/WpfApp4.Emu.Devices.C64/Sid/Mos6581Sid.cs) | C64, odtwarzacz SID |
| VIC-II | [Chips/VicII](../../src/Emulation/WpfApp4.Emu.Devices.C64/Chips/VicII/C64VicIIRegisters.cs) | C64, Chip demos |
| POKEY | [AtariPokey](../../src/Emulation/WpfApp4.Emu.Devices.Pokey/AtariPokey.cs) | Atari 800, odtwarzacz SAP |
| OPL2 | [AdLibOpl2](../../src/Emulation/WpfApp4.Emu.Music.AdLib/AdLibOpl2.cs) | PC (AdLib, Sound Blaster), odtwarzacz |
| ACIA 6551 | [Mos6551](../../src/Emulation/WpfApp4.Emu.Machines.C64/Serial/Mos6551.cs) | C64 (SwiftLink), Plus/4, SuperPET |
| UART (druga strona kabla) | [SerialLineUart](../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLineUart.cs) | C64, VIC-20 |

## Układy jednej maszyny

| Maszyna | Układy i klasy |
|---|---|
| Amiga 500 | [CIA 8520](../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaCia8520.cs) (nakładka na `Cia6526`), [Blitter](../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaBlitter.cs), [Copper](../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaCopper.cs), [Denise](../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaDenise.cs), [układy specjalne](../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaCustomChips.cs) |
| Atari 800 | [ANTIC](../../src/Emulation/WpfApp4.Emu.Machines.Atari800/Chips/AtariAntic.cs), [GTIA](../../src/Emulation/WpfApp4.Emu.Machines.Atari800/Chips/AtariGtia.cs) |
| Atari ST | [Shifter](../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/AtariStShifter.cs), [MFP 68901](../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Mfp68901.cs), [MC6850 ACIA](../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/Mc6850Acia.cs), [DMA dysku](../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/AtariStDmaFdc.cs) |
| VIC-20 | [VIC 6560](../../src/Emulation/WpfApp4.Emu.Machines.Vic20/Vic6560.cs) |
| Plus/4 | [TED 7360](../../src/Emulation/WpfApp4.Emu.Machines.Plus4/Ted7360.cs), [6529](../../src/Emulation/WpfApp4.Emu.Machines.Plus4/Plus4UserPort6529.cs) |
| SuperPET | [klucz 6702](../../src/Emulation/WpfApp4.Emu.Machines.Pet/SuperPetDongle6702.cs) |
| Amstrad CPC | [Gate Array](../../src/Emulation/WpfApp4.Emu.Machines.Cpc/CpcGateArray.cs) |
| ZX Spectrum | [ULA](../../src/Emulation/WpfApp4.Emu.Machines.ZxSpectrum/ZxUla.cs), [W5100](../../src/Emulation/WpfApp4.Emu.Machines.ZxSpectrum/ZxW5100.cs) |
| Sinclair QL | [ZX8301](../../src/Emulation/WpfApp4.Emu.Machines.SinclairQl/Zx8301Video.cs), [ZX8302](../../src/Emulation/WpfApp4.Emu.Machines.SinclairQl/Zx8302Peripheral.cs) |
| MSX | [TMS9918A](../../src/Emulation/WpfApp4.Emu.Machines.Msx/Tms9918/Tms9918a.cs) |
| Mega Drive | [VDP](../../src/Emulation/WpfApp4.Emu.Machines.MegaDrive/MegaDriveVdp.cs), [YM2612](../../src/Emulation/WpfApp4.Emu.Machines.MegaDrive/Ym2612.cs), [SN76489](../../src/Emulation/WpfApp4.Emu.Machines.MegaDrive/Sn76489Psg.cs) |
| Kaypro | [Z80 PIO](../../src/Emulation/WpfApp4.Emu.Machines.Kaypro/Devices/Z80Pio.cs), [Z80 SIO](../../src/Emulation/WpfApp4.Emu.Machines.Kaypro/Devices/Z80Sio.cs) |
| Apple Lisa | [MMU](../../src/Emulation/WpfApp4.Emu.Machines.AppleLisa/LisaMmu.cs) |
| PC | [8237](../../src/Emulation/WpfApp4.Emu.Devices.Pc/Dma8237.cs), [para 8237 (AT)](../../src/Emulation/WpfApp4.Emu.Devices.Pc/AtDmaController.cs), [8259](../../src/Emulation/WpfApp4.Emu.Devices.Pc/Pic8259.cs), [para 8259 (AT)](../../src/Emulation/WpfApp4.Emu.Devices.Pc/CascadedPic8259.cs), [8253/8254](../../src/Emulation/WpfApp4.Emu.Devices.Pc/Pit8253.cs), [8042](../../src/Emulation/WpfApp4.Emu.Devices.Pc/Kbc8042.cs), [MC146818](../../src/Emulation/WpfApp4.Emu.Devices.Pc/Cmos146818.cs), [8250](../../src/Emulation/WpfApp4.Emu.Devices.Pc/Uart8250.cs), [Sound Blaster](../../src/Emulation/WpfApp4.Emu.Devices.Pc/SoundBlaster.cs), [WD1003](../../src/Emulation/WpfApp4.Emu.Machines.Pc/Wd1003Controller.cs), [XT-IDE](../../src/Emulation/WpfApp4.Emu.Machines.Pc/XtIdeController.cs), [NE2000](../../src/Emulation/WpfApp4.Emu.Devices.Network/Ne2000.cs) |

## Procesory

Każdy rdzeń istnieje raz: [6502](../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/Cpu6502.cs),
[Z80](../../src/Emulation/WpfApp4.Emu.Cpu.Z80/CpuZ80.cs), [8080](../../src/Emulation/WpfApp4.Emu.Cpu.I8080/Cpu8080.cs),
[8086](../../src/Emulation/WpfApp4.Emu.Cpu.I8086/Cpu8086.cs), [80286](../../src/Emulation/WpfApp4.Emu.Cpu.I80286/Cpu80286.cs),
[80386](../../src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.cs), [68000](../../src/Emulation/WpfApp4.Emu.Cpu.M68000/Cpu68000.cs),
[6809](../../src/Emulation/WpfApp4.Emu.Cpu.M6809/Cpu6809.cs). Koprocesory 80287 i 80387 dziedziczą po
[8087](../../src/Emulation/WpfApp4.Emu.Cpu.I8086/Fpu/Fpu8087.cs).

## Ograniczenia: układy wspólne w nietypowych miejscach

To nie duplikaty, ale łatwo przez to napisać drugą wersję, bo układu nie widać:

- `WpfApp4.Emu.Devices.C64` zawiera układy ogólne (VIA, PIA, CRTC, kontrolery dysków).
- `Mos6551` leży w projekcie maszyny C64, a używają go też Plus/4 i PET.
- `Mfp68901` jest wspólny w `WpfApp4.Emu.Abstractions/Chips`; `Z80Pio`, `Z80Sio`, `Tms9918a` i `Sn76489Psg`
  nadal leżą przy pojedynczych maszynach. Przed dodaniem kolejnej maszyny z tymi układami trzeba przenieść wspólny kod,
  a nie przepisywać.
- `Scc8530` jest współdzielonym szkieletem Zilog 8530 w `WpfApp4.Emu.Abstractions/Chips`; obecnie nie jest jeszcze
  podłączony do magistral Macintosha, X68000 ani Apple Lisa.

## Powiązane materiały

[amiga-chip-status.md](amiga-chip-status.md), [../architecture.md](../architecture.md).
