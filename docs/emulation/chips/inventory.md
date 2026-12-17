# Układy w emulatorach: spis i duplikaty

## Cel i zakres

Które układy są zaimplementowane, gdzie leży klasa i które maszyny z niej korzystają, oraz gdzie ten sam układ jest
napisany więcej niż raz. Spis nie ocenia wierności układów. Pominięte są klawiatury, nośniki, formaty plików i drukarki.

## Stan

obowiązuje. Aktualizacja: 2026-12-11. Przeszukane `src/Emulation` po nazwach klas, numerach układów w komentarzach i
miejscach tworzenia obiektów. Układ zaszyty w klasie magistrali bez numeru w komentarzu mógł zostać przeoczony.

## Duplikaty

Brak. Ostatni, CIA 6526, scalono 2026-12-10 w [Cia6526](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Cia/Cia6526.cs).

Poza duplikatami celowymi: [PsidVic](../../../src/Emulation/WpfApp4.Emu.Music.Sid/PsidVic.cs) to sam licznik rastra dla
odtwarzacza SID, nie druga wersja grafiki.

## Plan porządków

Decyzja z 2026-12-08: usunąć wszystkie duplikaty, etapami; wszystkie etapy wykonane. Każdy etap ma testy, w ścieżkach gorących pomiar przed i po, oraz osobny commit.

1. Zrobione: modele układów przeniesiono do projektów producentów: MOS Technology (6522, 6526, 6545, SID), Motorola (6820), NEC (uPD765) i Western Digital (WD1793). Obrazy i napędy dyskietek są w `Devices.Floppy`; integracje C64 pozostają w `Devices.Commodore`.
2. Zrobione: jeden 8255 (PC, CPC, MSX), jeden 6850 ([Mc6850Acia](../../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/Mc6850Acia.cs) w Atari ST), jeden UART po drugiej stronie kabla (VIC-20 i C64 na [SerialLineUart](../../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLineUart.cs)) oraz jeden `Disassembler6502` ([Cpu.Mos6502](../../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/Disassembler6502.cs)).
3. Zrobione: usunięty prosty `C64Machine`; testy przepisane na `C64CycleMachine`.
4. Zrobione: usunięty `VicII`; `VicIIDemos` i `VicIIPictureModes` przeniesione na `Chips/VicII` (`CycleVicIIHost`).
5. Zrobione 2026-12-10: jedna klasa CIA, `Cia6526` (C64, Amiga 8520 przez `Is8520`, odtwarzacz SID, Chip demos); usunięty `Cia6526` oraz nieużywany stary bus `C64Banking` z `C64IecBinding` i `C64LegacyUserPortAdapter`. Pomiar C64 (250 klatek PAL, Release, najlepszy z 5): 5,48 ms/klatkę przed, 5,45 po, alokacje bez zmian. Zmiana zachowania: zegar TOD C64 liczył dziesiąte sekundy 2× za wolno (10 impulsów zamiast 5/6), teraz liczy jak 6526; test `C64_ShouldDriveTodClockFromMachineCycles` poprawiony. Ten sam dzień, potok timera: start po 2 taktach, force-load po 2, kaskada A→B po 1, bit 7 ICR zależy od maski, wyjścia PB6/PB7 w `PortBPins` i w zdarzeniu `PortBPinsChanged`, zapis godziny 12 odwraca AM/PM (błąd 6526). Model sprawdzony 17 z 17 programów CIA Lorenza (12 przed poprawkami przerwań w CPU i zatrzaskiem przerwania w CIA) (zob. `machines-roadmap.md`), bez pomiaru na układzie. Pomiar po zmianie, ten sam sposób na HEAD i na zmianach (Release, najlepszy z 6 i z 3): 5,52 ms/klatkę przed, 5,64 po, alokacje bez zmian (72,2 B/klatkę); różnica mieści się w rozrzucie pomiarów.
6. Zrobione: scalone `Fdc765` i `Upd765` in [Fdc765](../../../src/Emulation/WpfApp4.Emu.Devices.Nec/Fdc/Fdc765.cs) (`FdcTransferMode.Dma` / `FdcTransferMode.Pio`).

## Układy wspólne (jedna implementacja)

| Układ | Klasa | Kto używa | Dema / testy |
|---|---|---|---|
| VIA 6522 | [Via6522](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Via6522/Via6522.cs) | VIC-20, PET, stacja 1541, Macintosh, Apple Lisa | [Via6522TimersDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Via6522TimersDemo.cs), [Via6522ShiftHandshakeDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Via6522ShiftHandshakeDemo.cs) |
| PIA 6820/6821 | [Pia6820](../../../src/Emulation/WpfApp4.Emu.Devices.Motorola/Pia/Pia6820.cs) | Apple I, PET, Atari 800 | [Pia6820ControlLinesDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Pia6820ControlLinesDemo.cs), [Pia6820LinkDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Pia6820LinkDemo.cs) |
| 8255 PPI | [Ppi8255](../../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Ppi8255.cs) | PC, Amstrad CPC, MSX, X68000, Chip demos | [Ppi8255PortsDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Ppi8255PortsDemo.cs) |
| CRTC 6845/6545 | [Crtc6545](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Crtc/Crtc6545.cs) | Amstrad CPC, PET, PC (CGA, MDA, Hercules) | [Crtc6545Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Crtc6545Demo.cs), [PetCrtc80Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/PetCrtc80Demo.cs) |
| WD1793 (i rodzina) | [Wd1793](../../../src/Emulation/WpfApp4.Emu.Devices.WesternDigital/Fdc/Wd1793.cs) | Atari ST (przez `AtariStDmaFdc`), Atari 800, Kaypro, MSX, TRS-80, ZX Spectrum (Beta Disk) | [Wd1793Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Wd1793Demo.cs) |
| µPD765 (FDC) | [Fdc765](../../../src/Emulation/WpfApp4.Emu.Devices.Nec/Fdc/Fdc765.cs) | PC (DMA), Amstrad CPC (PIO), ZX Spectrum (PIO), Chip demos | [Fdc765Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Fdc765Demo.cs) |
| AY-3-8910 / YM2149 | [Ay38910](../../../src/Emulation/WpfApp4.Emu.Devices.Ay/Ay38910.cs) | CPC, MSX, ZX Spectrum, Atari ST, odtwarzacz AY | [AyDemos](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AyDemos.cs) |
| SID 6581 | [Mos6581Sid](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Sid/Mos6581Sid.cs); przebiegi łączone: [SidCombinedWaveforms](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Sid/SidCombinedWaveforms.cs) (model rezystorowy dopasowany do próbek układów, bez zapisu piły ani szumu do akumulatora i LFSR) | C64, odtwarzacz SID | [SidVoicesDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/SidVoicesDemo.cs), [SidAdvancedDemos](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/SidAdvancedDemos.cs) |
| VIC-II | [Chips/VicII](../../../src/Emulation/WpfApp4.Emu.Devices.Commodore/Chips/VicII/C64VicIIRegisters.cs) | C64, Chip demos | [VicIIDemos](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/VicIIDemos.cs), [VicIIPictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/VicIIPictureModes.cs) |
| Paula (audio) | [AmigaPaulaAudio](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaPaulaAudio.cs) | Amiga 500, odtwarzacz Paula (MOD/8SVX), Chip demos | [AmigaPaulaDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AmigaPaulaDemo.cs) |
| Paula (UART) | [AmigaPaulaSerial](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaPaulaSerial.cs) | Amiga 500, Chip demos | [AmigaPaulaSerialDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AmigaPaulaSerialDemo.cs) |
| Denise | [AmigaDenise](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaDenise.cs) | Amiga 500, Chip demos | [AmigaDeniseDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AmigaDeniseDemo.cs), [AmigaPictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/AmigaPictureModes.cs) |
| POKEY | [AtariPokey](../../../src/Emulation/WpfApp4.Emu.Devices.Pokey/AtariPokey.cs) | Atari 800, odtwarzacz SAP | [AtariPokeyAudioDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AtariPokeyAudioDemo.cs), [AtariPokeyTimersDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AtariPokeyTimersDemo.cs) |
| OPL2 | [AdLibOpl2](../../../src/Emulation/WpfApp4.Emu.Music.AdLib/AdLibOpl2.cs) | PC (AdLib, Sound Blaster), odtwarzacz | [AdLibOpl2Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AdLibOpl2Demo.cs) |
| CIA 6526 / 8520 | [Cia6526](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Cia/Cia6526.cs) (`Is8520` dla Amigi) | C64, Amiga 500, odtwarzacz SID, Chip demos | [Cia6526TimersDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Cia6526Demos.cs), `Cia6526TodDemo`, `Cia6526SerialDemo`, `Cia6526JoystickDemo` |
| ACIA 6551 | [Mos6551](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Mos6551.cs) | C64 (SwiftLink), Plus/4, SuperPET | [Acia6551Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Acia6551Demo.cs) |
| UART (druga strona kabla) | [SerialLineUart](../../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLineUart.cs) | C64, VIC-20 | [SerialLineUartDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/SerialLineUartDemo.cs) |

## Układy jednej maszyny

| Maszyna | Układy i klasy | Dema / testy |
|---|---|---|
| Amiga 500 | [CIA 8520](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaCia8520.cs) (nakładka na `Cia6526` z `Is8520`), [Blitter](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaBlitter.cs), [Copper](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaCopper.cs), [układy specjalne](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaCustomChips.cs) | [AmigaCia8520Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AmigaCia8520Demo.cs) (CIA 8520), [AmigaAgnusDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AmigaAgnusDemo.cs) (Copper i Blitter) |
| Atari 800 | [ANTIC](../../../src/Emulation/WpfApp4.Emu.Machines.Atari800/Chips/AtariAntic.cs), [GTIA](../../../src/Emulation/WpfApp4.Emu.Machines.Atari800/Chips/AtariGtia.cs) | [AtariAnticDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AtariAnticDemo.cs), [AtariChipDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AtariChipDemo.cs) |
| Atari ST | [Shifter](../../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/AtariStShifter.cs), [MFP 68901](../../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Mfp68901.cs), [MC6850 ACIA](../../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/Mc6850Acia.cs), [DMA dysku](../../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/AtariStDmaFdc.cs) | [Dma16BitDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Dma16BitDemo.cs), [Mc6850AciaDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Mc6850AciaDemo.cs), [Mfp68901Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Mfp68901Demo.cs), [AtariStShifterDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/AtariStShifterDemo.cs), [AtariStPictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/AtariStPictureModes.cs) |
| VIC-20 | [VIC 6560](../../../src/Emulation/WpfApp4.Emu.Machines.Vic20/Vic6560.cs) | [Vic6560Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Vic6560Demo.cs), [Vic20PictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/Vic20PictureModes.cs) (hires i multicolor 8×16, 176×176) |
| Plus/4 | [TED 7360](../../../src/Emulation/WpfApp4.Emu.Machines.Plus4/Ted7360.cs), [6529](../../../src/Emulation/WpfApp4.Emu.Machines.Plus4/Plus4UserPort6529.cs) | [Ted7360Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Ted7360Demo.cs), [TedPictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/TedPictureModes.cs) |
| SuperPET | [klucz 6702](../../../src/Emulation/WpfApp4.Emu.Machines.Pet/SuperPetDongle6702.cs) | [SuperPet6702Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/SuperPet6702Demo.cs) |
| Amstrad CPC | [Gate Array](../../../src/Emulation/WpfApp4.Emu.Machines.Cpc/CpcGateArray.cs) | [CpcGateArrayDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/CpcGateArrayDemo.cs), [CpcPictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/CpcPictureModes.cs) |
| ZX Spectrum | [ULA](../../../src/Emulation/WpfApp4.Emu.Machines.ZxSpectrum/ZxUla.cs), [W5100](../../../src/Emulation/WpfApp4.Emu.Machines.ZxSpectrum/ZxW5100.cs) | ULA: `ZxUlaDemo` (`zx.ula`) i tryb obrazu `zx`; W5100: `ZxW5100Demo` (`zx.w5100`) |
| Sinclair QL | [ZX8301](../../../src/Emulation/WpfApp4.Emu.Machines.SinclairQl/Zx8301Video.cs), [ZX8302](../../../src/Emulation/WpfApp4.Emu.Machines.SinclairQl/Zx8302Peripheral.cs) | ZX8301: `Zx8301VideoDemo` (`ql.zx8301`) i tryby obrazu `ql`; ZX8302: `Zx8302Demo` (`ql.zx8302`) |
| MSX2 | [V9938](../../../src/Emulation/WpfApp4.Emu.Devices.TexasInstruments/V9938.cs), 128 KiB VRAM, tryby obrazu i polecenia VDP | [Dokumentacja MSX2](../machines/msx2.md) |
| C128 | [8563 VDC](../../../src/Emulation/WpfApp4.Emu.Machines.C128/C128Vdc.cs), rejestry indeksowane, VRAM, tekst i bitmapa | [Dokumentacja C128](../machines/c128.md) |
| MSX | [TMS9918A](../../../src/Emulation/WpfApp4.Emu.Devices.TexasInstruments/Tms9918a.cs) | [Tms9918Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Tms9918Demo.cs), [Tms9918PictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/Tms9918PictureModes.cs) |
| Mega Drive | [VDP](../../../src/Emulation/WpfApp4.Emu.Machines.MegaDrive/MegaDriveVdp.cs), [YM2612](../../../src/Emulation/WpfApp4.Emu.Machines.MegaDrive/Ym2612.cs), [SN76489](../../../src/Emulation/WpfApp4.Emu.Devices.TexasInstruments/Sn76489Psg.cs) | [MegaDriveVdpDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/MegaDriveVdpDemo.cs) (VDP), [MegaDriveAudioDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/MegaDriveAudioDemo.cs) (YM2612 i SN76489) |
| Kaypro | [Z80 PIO](../../../src/Emulation/WpfApp4.Emu.Devices.Zilog/Z80Pio.cs), [Z80 SIO](../../../src/Emulation/WpfApp4.Emu.Devices.Zilog/Z80Sio.cs) | [Z80PioSioDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Z80PioSioDemo.cs) |
| Apple Lisa | [MMU](../../../src/Emulation/WpfApp4.Emu.Machines.AppleLisa/LisaMmu.cs), wspólne VIA 6522 ×2 i SCC 8530, monochromatyczny framebuffer [LisaVideo](../../../src/Emulation/WpfApp4.Emu.Machines.AppleLisa/LisaVideo.cs) | [LisaMmuDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/LisaMmuDemo.cs); boot systemu i COPS pozostają niezaimplementowane |
| Macintosh Classic | wspólne VIA 6522, SCC 8530; [MacIwm](../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacIwm.cs), [napęd Sony](../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacSonyDrive.cs), [RTC](../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacRtc.cs), [servo wskaźnika](../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacPointerServo.cs) | [MacintoshHardwareTests](../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacintoshHardwareTests.cs), [MacIwmTests](../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacIwmTests.cs), [MacSonyDriveTests](../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacSonyDriveTests.cs), [MacPointerServoTests](../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacPointerServoTests.cs); System 4.1 bootuje na Plus, SCSI brak |
| Sharp X68000 | wspólne MFP 68901, SCC 8530 i PPI 8255; [RP5C15](../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Rtc.cs), [TVRAM renderer](../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000TextVideo.cs), HLE klawiatury; CRTC tylko częściowo | [X68000BusTests](../../../tests/Emulation/WpfApp4.Emu.Machines.X68000.Tests/X68000BusTests.cs), [X68000VideoTests](../../../tests/Emulation/WpfApp4.Emu.Machines.X68000.Tests/X68000VideoTests.cs); [FDC/DMA](../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Storage.cs), [OPM](../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Opm.cs) i [ADPCM](../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Adpcm.cs) są modelowane częściowo; rozruch Human68k wymaga lokalnych plików i weryfikacji |
| PC | [8237](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Dma8237.cs), [para 8237 (AT)](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/AtDmaController.cs), [8259](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Pic8259.cs), [para 8259 (AT)](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/CascadedPic8259.cs), [8253/8254](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Pit8253.cs), [8042](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Kbc8042.cs), [MC146818](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Cmos146818.cs), [8250](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Uart8250.cs), [Sound Blaster](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/SoundBlaster.cs), [WD1003](../../../src/Emulation/WpfApp4.Emu.Machines.Pc/Wd1003Controller.cs), [XT-IDE](../../../src/Emulation/WpfApp4.Emu.Machines.Pc/XtIdeController.cs), [NE2000](../../../src/Emulation/WpfApp4.Emu.Devices.Network/Ne2000.cs) | [Dma8237Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Dma8237Demo.cs), [Dma16BitDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Dma16BitDemo.cs), [Pic8259IrqChainDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Pic8259IrqChainDemo.cs), [PicCascadeDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/PicCascadeDemo.cs), [Pit8253ModesDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Pit8253ModesDemo.cs), [Kbc8042Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Kbc8042Demo.cs), [Cmos146818Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Cmos146818Demo.cs), [Uart8250Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Uart8250Demo.cs), [IdeControllerDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/IdeControllerDemo.cs), [Ne2000Demo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Ne2000Demo.cs), [SoundBlasterDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/SoundBlasterDemo.cs), [PcSpeakerDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/PcSpeakerDemo.cs), [CgaPictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/CgaPictureModes.cs), [EgaPictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/EgaPictureModes.cs), [VgaPictureModes](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Picture/Modes/VgaPictureModes.cs) |

## Dodatkowe komponenty ujęte w katalogu

Poprzednia tabela nie wyliczała wszystkich części opisanych w dokumentacji maszyn. Nowy katalog i [checklista](checklist.md) obejmują też PC Speaker, adaptery obrazu PC, ATAPI CD-ROM, Macintosh IWM/napęd Sony/RTC/wskaźnik, MFP/SCC współdzielone z X68000, RP5C15, klawiaturę i renderer X68000 oraz framebuffer Apple Lisa. Karty są indeksowane pod [chips/README.md](README.md); zakres ich emulacji ma konkretne ograniczenia w dokumentach maszynowych.

## Procesory

Każdy rdzeń istnieje raz: [6502](../../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/Cpu6502.cs),
[Z80](../../../src/Emulation/WpfApp4.Emu.Cpu.Z80/CpuZ80.cs), [8080](../../../src/Emulation/WpfApp4.Emu.Cpu.I8080/Cpu8080.cs),
[8086](../../../src/Emulation/WpfApp4.Emu.Cpu.I8086/Cpu8086.cs), [80286](../../../src/Emulation/WpfApp4.Emu.Cpu.I80286/Cpu80286.cs),
[80386](../../../src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.cs), [68000](../../../src/Emulation/WpfApp4.Emu.Cpu.M68000/Cpu68000.cs),
[6809](../../../src/Emulation/WpfApp4.Emu.Cpu.M6809/Cpu6809.cs). Koprocesory 80287 i 80387 dziedziczą po
[8087](../../../src/Emulation/WpfApp4.Emu.Cpu.I8086/Fpu/Fpu8087.cs). Ogólne testy rejestrów i ALU: [RegisterTesterDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/RegisterTesterDemo.cs), [Cpu6809AluDemo](../../../src/Emulation/WpfApp4.Emu.ChipDemos/Demos/Cpu6809AluDemo.cs).

## Ograniczenia: układy wspólne w nietypowych miejscach

To nie duplikaty, ale łatwo przez to napisać drugą wersję, bo układu nie widać:

- Projekty `WpfApp4.Emu.Devices.MosTechnology`, `.Motorola`, `.Nec` i `.WesternDigital` grupują modele według pierwotnego producenta układu; warianty licencjonowane lub zgodne mogą pochodzić od innych wytwórców. `WpfApp4.Emu.Devices.Floppy` zawiera wspólne formaty obrazów i abstrakcje napędu. `WpfApp4.Emu.Devices.Commodore` zawiera sprzęt platformowy i integracje rodziny Commodore.
- `Mos6551` leży w projekcie maszyny C64, a używają go też Plus/4 i PET.
- `Mfp68901` jest wspólny w `WpfApp4.Emu.Abstractions/Chips`; `Z80Pio`, `Z80Sio`, `Tms9918a` i `Sn76489Psg`
  nadal leżą przy pojedynczych maszynach. Przed dodaniem kolejnej maszyny z tymi układami trzeba przenieść wspólny kod,
  a nie przepisywać.
- `Scc8530` jest wspólnym modelem Zilog 8530 w `WpfApp4.Emu.Abstractions/Chips`; jest podłączony do magistral Macintosha,
  X68000 i Apple Lisa. Model obejmuje bazowe tryby asynchroniczne; pozostałe ograniczenia opisują dokumenty tych maszyn.

## VIA 6522: zgodność z wzorcem

Sprawdzone 2026-12-11 programami `VIC20/viavarious` i `VIC20/via_sr` z VICE-testprogs (dane zmierzone na prawdziwym VIC-20) oraz
kodem źródłowym VICE `viacore.c` i MAME `6522via.cpp`. Pliki pobrano za zgodą użytkownika i trzymamy poza repozytorium. Test:
[Vic20ReferenceProgramTests](../../../tests/Emulation/WpfApp4.Emu.Machines.Vic20.Tests/Vic20ReferenceProgramTests.cs), włączany
zmienną `VICE_TESTPROGS_DIR`.

- Wynik: `viavarious` 15 z 15 (przed poprawkami 2 z 15) i `via_sr` 16 z 16 (8 trybów rejestru przesuwnego oraz 8 programów `ifr`,
  które nie przechodzą nawet w VICE). Nie uruchamiano jeszcze: `via_wrap`, `via_pb7`, `via_defaults`, `via_t1irqack`,
  `via_t1crash`, `via_mapping` i wariantów `exp` dla VIC-20 z rozszerzeniem pamięci.
- Liczniki: T1 i T2 czytają wartość zatrzasku w pierwszym cyklu po zapisie i `$FFFF` w cyklu, w którym ustawia się flaga; T1
  przeładowuje się też w trybie jednorazowym, ale przerwanie i zmiana PB7 zdarzają się raz na zapis T1C-H; po wygaśnięciu trybu
  jednorazowego przejście na tryb ciągły nie daje przerwań, dopóki nie zapisze się T1C-H; przełączenie trybu T2 (zegar / impulsy
  PB6) działa o jeden cykl później; reset nie zeruje liczników, zatrzasków ani rejestru przesuwnego.
- T2 w trybach rejestru przesuwnego (ACR `0x04`, `0x10`, `0x14`) jest licznikiem 8-bitowym: bajt niski przeładowuje się z zatrzasku,
  bajt wysoki liczy jego przepełnienia, a flaga T2 pojawia się raz na zapis T2C-H, gdy bajt wysoki zawinie się z 0 na `$FF`.
- Rejestr przesuwny: maszyna stanów jak w VICE. Odczyt albo zapis SR uruchamia bajt, jeśli żaden nie trwa. Bit to dwa półkroki (CB1
  w dół i przesunięcie wyjścia, CB1 w górę i próbkowanie wejścia): w trybach T2 półkrok następuje dwa takty po przepełnieniu
  bajtu niskiego T2, w trybach φ2 co takt, więc bajt φ2 trwa 16 taktów. Wejście przesuwa SR w lewo i wsuwa CB2 na bit 0 (wcześniej
  w prawo, bity były odwrócone), wyjście obraca SR w lewo i wystawia stary bit 7 na CB2. Wyłączenie rejestru przesuwnego w ACR zeruje flagę SR.
- Skutek poza VIC-20: klawiatura Macintosha odpowiada najstarszym bitem naprzód, więc po poprawce w SR leży bajt tak jak go wysłano
  (np. `$7B` dla odpowiedzi „null”), a nie jego lustro. Testy Macintosha oczekiwały lustra i zostały poprawione. Demo układu VIA
  dostosowano do nowego taktowania.
- Zmiana fazy zakłada, że magistrala taktuje VIA po obsłużeniu dostępu CPU w tym samym cyklu (tak robi VIC-20; PET, 1541,
  Macintosh i Lisa przeszły swoje testy). Półkrok oczekujący w chwili zapisu migawki (najwyżej 2 takty) nie jest zapisywany.

## Powiązane materiały

[Status układów Amigi](amiga-500/README.md), [../architecture.md](../../architecture.md).
