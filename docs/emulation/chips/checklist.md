# Checklista układów i procesorów

## Cel i zakres

Ta lista porównuje klasy w bieżącym drzewie kodu z testami i dokumentacją. Status odnosi się do wskazanego zakresu, nie do pełnej zgodności każdego modelu sprzętowego.

## Znaczenie flag

- 🟢 Implementacja i istotny zakres funkcji mają jawne testy lub akceptację ROM-u; nadal sprawdź opisane ograniczenia.
- 🟠 Kod istnieje, ale zakres jest częściowy, testy są demonstracyjne albo brak weryfikacji z prawdziwym układem.
- 🔴 Brak funkcji/układu albo integracji wymienionej w kolumnie „Brak”.

## Wykaz komponentów

### Współdzielone układy

| Status | Układ | Implementacja | Test / demonstracja | Użycie i uwagi |
|---|---|---|---|---|
| 🟠 | VIA 6522 | [Via6522.cs](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Via6522/Via6522.cs) | [Vic20ReferenceProgramTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.Vic20.Tests/Vic20ReferenceProgramTests.cs) | VIC-20, PET, 1541, Macintosh, Apple Lisa; test odniesienia obejmuje tylko wskazane programy VIC-20 |
| 🟠 | PIA 6820/6821 | [Pia6820.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Motorola/Pia/Pia6820.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/Pia6820DemoTests.cs) | Apple I, PET, Atari 800 |
| 🟠 | PPI 8255 | [Ppi8255.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Ppi8255.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/Ppi8255Tests.cs) | PC, Amstrad CPC, MSX, Chip demos |
| 🟠 | CRTC 6845/6545 | [Crtc6545.cs](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Crtc/Crtc6545.cs) | [Crtc6545DemoTests.cs](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/Crtc6545DemoTests.cs) | Amstrad CPC, PET, PC CGA/MDA/Hercules; warianty mają różnice |
| 🟠 | WD1793 | [Wd1793.cs](../../../src/Emulation/WpfApp4.Emu.Devices.WesternDigital/Fdc/Wd1793.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/Wd1793DemoTests.cs) | Atari ST/800, Kaypro, MSX, TRS-80, ZX Spectrum Beta Disk |
| 🟠 | µPD765 / FDC 765 | [Fdc765.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Nec/Fdc/Fdc765.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/Fdc765Tests.cs) | PC DMA, Amstrad CPC PIO, ZX Spectrum PIO |
| 🟠 | AY-3-8910/YM2149 | [Ay38910.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Ay/Ay38910.cs) | [AyDemoTests.cs](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/AyDemoTests.cs) | CPC, MSX, ZX Spectrum, Atari ST, odtwarzacz AY; różnice wariantów analogowe niezweryfikowane |
| 🟠 | SID 6581 | [Mos6581Sid.cs](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Sid/Mos6581Sid.cs) | [SidVoicesDemoTests.cs](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/SidVoicesDemoTests.cs) | C64, odtwarzacz SID |
| 🟠 | VIC-II | [C64VicIIRegisters.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Commodore/Chips/VicII/C64VicIIRegisters.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.C64.Tests/Video/C64VicIICycleModesTests.cs) | C64, Chip demos |
| 🟠 | Paula audio | [AmigaPaulaAudio.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaPaulaAudio.cs) | [test/demonstracja](../../../tests/Modules/WpfApp4.Modules.Amiga.Tests/AmigaPaulaAudioTests.cs) | Amiga 500, odtwarzacz MOD/8SVX, Chip demos; luka: DMA arbitraż audio niepełny |
| 🟠 | Paula UART | [AmigaPaulaSerial.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaPaulaSerial.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Amiga.Tests/AmigaPaulaSerialTests.cs) | Amiga 500, Chip demos; luka: Wspólny kabel bajtowy nie przenosi bitu dziewiątego |
| 🟠 | Denise | [AmigaDenise.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaDenise.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Amiga.Tests/AmigaDeniseTests.cs) | Amiga 500, Chip demos; luka: ECS i dokładność per piksel wiązki niezaimplementowane |
| 🟠 | POKEY | [AtariPokey.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pokey/AtariPokey.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/AtariPokeyTimersDemoTests.cs) | Atari 800, odtwarzacz SAP |
| 🟠 | OPL2 | [AdLibOpl2.cs](../../../src/Emulation/WpfApp4.Emu.Music.AdLib/AdLibOpl2.cs) | [AdLibOpl2DemoTests.cs](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/AdLibOpl2DemoTests.cs) | PC AdLib/Sound Blaster, odtwarzacz |
| 🟠 | CIA 6526/8520 | [Cia6526.cs](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Cia/Cia6526.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.C64.Tests/Devices/Cia6526PipelineTests.cs) | C64, Amiga (Is8520), SID player, Chip demos |
| 🟠 | ACIA 6551 | [Mos6551.cs](../../../src/Emulation/WpfApp4.Emu.Machines.C64/Serial/Mos6551.cs) | [Acia6551DemoTests.cs](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/Acia6551DemoTests.cs) | SwiftLink C64, Plus/4, SuperPET |
| 🟠 | UART kabla szeregowego | [SerialLineUart.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLineUart.cs) | [SerialLineUartDemoTests.cs](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/SerialLineUartDemoTests.cs) | Druga strona kabla dla C64 i VIC-20 |

### Układy jednej maszyny

| Status | Układ | Implementacja | Test / demonstracja | Użycie i uwagi |
|---|---|---|---|---|
| 🟠 | Agnus: Copper, Blitter i DMA | [AmigaCustomChips.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaCustomChips.cs) | brak wskazanego testu układu | Amiga 500 OCS; luka: Arbitraż slotów DMA jest przybliżony; ECS brak |
| 🟢 | Gary i dekodowanie magistrali | [AmigaBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaBus.cs) | [AmigaCiaAndBusTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.Amiga.Tests/AmigaCiaAndBusTests.cs) | Amiga 500 |
| 🟢 | Protokół klawiatury Amiga | [AmigaKeyboard.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaKeyboard.cs) | [AmigaInputTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.Amiga.Tests/AmigaInputTests.cs) | Amiga 500; luka: bufor klawiszy emulatora jest większy niż sprzętowy |
| 🟠 | ANTIC | [AtariAntic.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Atari800/Chips/AtariAntic.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/AtariChipDemoTests.cs) | Atari 800 |
| 🟠 | GTIA | [AtariGtia.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Atari800/Chips/AtariGtia.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/AtariChipDemoTests.cs) | Atari 800 |
| 🟠 | Shifter | [AtariStShifter.cs](../../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/AtariStShifter.cs) | brak wskazanego testu układu | Atari ST; luka: Maszyna nie jest cycle-exact |
| 🟠 | MFP 68901 | [Mfp68901.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Mfp68901.cs) | brak wskazanego testu układu | Atari ST |
| 🟠 | MC6850 ACIA | [Mc6850Acia.cs](../../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/Mc6850Acia.cs) | brak wskazanego testu układu | Atari ST; luka: MIDI niepodłączone |
| 🟠 | Atari ST DMA/FDC | [AtariStDmaFdc.cs](../../../src/Emulation/WpfApp4.Emu.Machines.AtariSt/AtariStDmaFdc.cs) | brak wskazanego testu układu | Atari ST, kontroler WD1793 |
| 🟠 | VIC 6560 | [Vic6560.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Vic20/Vic6560.cs) | brak wskazanego testu układu | VIC-20 |
| 🟠 | TED 7360 | [Ted7360.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Plus4/Ted7360.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Plus4.Tests/Ted7360ModesTests.cs) | Plus/4 |
| 🟠 | MOS 6529 | [Plus4UserPort6529.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Plus4/Plus4UserPort6529.cs) | brak wskazanego testu układu | Plus/4 user port |
| 🟠 | Klucz MOS 6702 | [SuperPetDongle6702.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pet/SuperPetDongle6702.cs) | brak wskazanego testu układu | SuperPET |
| 🟠 | Amstrad Gate Array | [CpcGateArray.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Cpc/CpcGateArray.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/CpcGateArrayDemoTests.cs) | Amstrad CPC |
| 🟠 | ZX Spectrum ULA | [ZxUla.cs](../../../src/Emulation/WpfApp4.Emu.Machines.ZxSpectrum/ZxUla.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/ZxUlaDemoTests.cs) | ZX Spectrum |
| 🟠 | W5100 | [ZxW5100.cs](../../../src/Emulation/WpfApp4.Emu.Machines.ZxSpectrum/ZxW5100.cs) | brak wskazanego testu układu | Rozszerzenie sieciowe ZX Spectrum |
| 🟠 | ZX8301 | [Zx8301Video.cs](../../../src/Emulation/WpfApp4.Emu.Machines.SinclairQl/Zx8301Video.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/Zx8301VideoDemoTests.cs) | Sinclair QL; luka: Raster i timing ograniczone |
| 🟠 | ZX8302 | [Zx8302Peripheral.cs](../../../src/Emulation/WpfApp4.Emu.Machines.SinclairQl/Zx8302Peripheral.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/Zx8302DemoTests.cs) | Sinclair QL; luka: IPC zawiera HLE |
| 🟠 | TMS9918A | [Tms9918a.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Msx/Tms9918/Tms9918a.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/Tms9918DemoTests.cs) | MSX |
| 🟠 | Mega Drive VDP | [MegaDriveVdp.cs](../../../src/Emulation/WpfApp4.Emu.Machines.MegaDrive/MegaDriveVdp.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.MegaDrive.Tests/MegaDriveMachineTests.cs) | Sega Mega Drive / Genesis; luka: Line rendering; timing DMA przybliżony |
| 🟠 | YM2612 | [Ym2612.cs](../../../src/Emulation/WpfApp4.Emu.Machines.MegaDrive/Ym2612.cs) | brak wskazanego testu układu | Sega Mega Drive / Genesis; luka: Model syntezy FM uproszczony |
| 🟠 | SN76489 PSG | [Sn76489Psg.cs](../../../src/Emulation/WpfApp4.Emu.Machines.MegaDrive/Sn76489Psg.cs) | brak wskazanego testu układu | Sega Mega Drive / Genesis |
| 🟠 | Z80 PIO | [Z80Pio.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Kaypro/Devices/Z80Pio.cs) | brak wskazanego testu układu | Kaypro |
| 🟠 | Z80 SIO | [Z80Sio.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Kaypro/Devices/Z80Sio.cs) | brak wskazanego testu układu | Kaypro |
| 🟠 | Apple Lisa MMU | [LisaMmu.cs](../../../src/Emulation/WpfApp4.Emu.Machines.AppleLisa/LisaMmu.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/LisaMmuDemoTests.cs) | Apple Lisa; luka: System Lisa nie bootuje; kontrolery wejścia/nośników niekompletne |
| 🟠 | Apple Lisa video | [LisaVideo.cs](../../../src/Emulation/WpfApp4.Emu.Machines.AppleLisa/LisaVideo.cs) | testy w `WpfApp4.Emu.Machines.AppleLisa.Tests` | Apple Lisa; raster i synchronizacja ograniczone |
| 🟠 | X68000 video / TVRAM | [X68000TextVideo.cs](../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000TextVideo.cs) | [X68000VideoTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.X68000.Tests/X68000VideoTests.cs) | Sharp X68000; bitmapowy renderer, brak pełnego CRTC/GVRAM |
| 🟠 | X68000 RTC RP5C15 | [X68000Rtc.cs](../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Rtc.cs) | [X68000BusTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.X68000.Tests/X68000BusTests.cs) | Sharp X68000; alarm i CLKOUT niezaimplementowane |
| 🟠 | X68000 keyboard HLE | [X68000Keyboard.cs](../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Keyboard.cs) | [X68000BusTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.X68000.Tests/X68000BusTests.cs) | Sharp X68000; ograniczone kody wejścia |

### PC

| Status | Układ | Implementacja | Test / demonstracja | Użycie i uwagi |
|---|---|---|---|---|
| 🟠 | DMA 8237 | [Dma8237.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Dma8237.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/Dma8237Tests.cs) | PC/XT |
| 🟠 | AT DMA | [AtDmaController.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/AtDmaController.cs) | brak wskazanego testu układu | PC/AT |
| 🟠 | PIC 8259 | [Pic8259.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Pic8259.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/Pic8259Tests.cs) | PC/XT |
| 🟠 | Kaskada PIC 8259 AT | [CascadedPic8259.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/CascadedPic8259.cs) | brak wskazanego testu układu | PC/AT |
| 🟠 | PIT 8253/8254 | [Pit8253.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Pit8253.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/Pit8253Tests.cs) | PC/XT/AT |
| 🟠 | Kontroler 8042 | [Kbc8042.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Kbc8042.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/Kbc8042KeyboardTests.cs) | PC/AT, klawiatura i port systemowy; luka: Model interfejsu; bez emulacji firmware MCS-48 |
| 🟠 | RTC/CMOS MC146818 | [Cmos146818.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Cmos146818.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/Cmos146818Tests.cs) | PC/AT |
| 🟠 | UART 8250 | [Uart8250.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/Uart8250.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/Uart8250Tests.cs) | PC/XT/AT |
| 🟠 | Sound Blaster 2.0 | [SoundBlaster.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/SoundBlaster.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/SoundBlasterRecordingTests.cs) | PC; luka: DMA 8-bit mono; brak ADPCM i trybu 16-bit |
| 🟠 | WD1003 | [Wd1003Controller.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pc/Wd1003Controller.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/Wd1003ControllerTests.cs) | PC/AT; luka: PIO uproszczone; bez pełnego DMA/timingu |
| 🟠 | XT-IDE rev. 2 | [XtIdeController.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pc/XtIdeController.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/XtIdeControllerTests.cs) | PC/XT; luka: Polling; bez IRQ/DMA |
| 🟠 | NE2000 / DP8390 | [Ne2000.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Network/Ne2000.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Network.Tests/Ne2000Tests.cs) | Karta sieciowa PC; luka: Sieć hosta wymaga jawnej zgody i bramki polityki |
| 🟠 | PC Speaker | [PcSpeaker.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/PcSpeaker.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/PcSpeakerTests.cs) | PC |
| 🟠 | ATAPI CD-ROM | [AtapiCdController.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Pc/AtapiCdController.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/AtapiCdControllerTests.cs) | Generic PC 386, kanał IDE secondary |
| 🟠 | CGA | [PcVideo.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pc/PcVideo.cs) | brak wskazanego testu układu | PC; luka: Adaptery i timing zależą od modelu |
| 🟠 | EGA | [EgaAdapter.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pc/EgaAdapter.cs) | brak wskazanego testu układu | PC |
| 🟠 | MCGA | [McgaAdapter.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pc/McgaAdapter.cs) | brak wskazanego testu układu | PC |
| 🟠 | VGA | [VgaAdapter.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pc/VgaAdapter.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/VgaAdapterTests.cs) | PC |

### Macintosh

| Status | Układ | Implementacja | Test / demonstracja | Użycie i uwagi |
|---|---|---|---|---|
| 🟠 | VIA 6522 w Macintosh | [Via6522.cs](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Via6522/Via6522.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Vic20.Tests/Vic20ReferenceProgramTests.cs) | Macintosh Classic; luka: Wspólny układ; protokół maszyny osobno |
| 🟠 | SCC 8530 | [Scc8530.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Scc8530.cs) | brak wskazanego testu układu | Macintosh / Lisa / X68000 (wspólny rdzeń); luka: Sprawdź integrację SCC w magistrali danej maszyny |
| 🟠 | IWM | [MacIwm.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacIwm.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacIwmTests.cs) | Macintosh Classic |
| 🟠 | Napęd Sony 3.5 cala | [MacSonyDrive.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacSonyDrive.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacSonyDriveTests.cs) | Macintosh Classic |
| 🟠 | Macintosh RTC | [MacRtc.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacRtc.cs) | brak wskazanego testu układu | Macintosh Classic |
| 🟠 | Sterowanie wskaźnikiem | [MacPointerServo.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Macintosh/MacPointerServo.cs) | [test/demonstracja](../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacPointerServoTests.cs) | Macintosh Classic |

### Procesory

| Status | Układ | Implementacja | Test / demonstracja | Użycie i uwagi |
|---|---|---|---|---|
| 🟠 | MOS 6502 | [Cpu6502.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.Mos6502/Cpu6502.cs) | brak wskazanego testu układu | Maszyny 6502/6510 |
| 🟠 | Zilog Z80 | [CpuZ80.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.Z80/CpuZ80.cs) | brak wskazanego testu układu | ZX, MSX, CPC, Kaypro i inne |
| 🟠 | RCA CDP1802, 1804AC, 1805AC, 1806AC | [CPU](../../../src/Emulation/WpfApp4.Emu.Cpu.Cdp1802/Cpu.cs) | [testy CPU](../../../tests/Emulation/WpfApp4.Emu.Cpu.Cdp1802.Tests/Cdp1802RegistryTests.cs) | Rdzeń z testami ISA i cykli; brak integracji z maszyną WPF |
| 🟠 | Intel 8080 | [Cpu8080.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.I8080/Cpu8080.cs) | brak wskazanego testu układu | Maszyny CP/M i inne |
| 🟠 | Intel 8086 | [Cpu8086.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.I8086/Cpu8086.cs) | brak wskazanego testu układu | PC/XT |
| 🟠 | Intel 80286 | [Cpu80286.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.I80286/Cpu80286.cs) | brak wskazanego testu układu | PC/AT |
| 🟠 | Intel 80386 | [Cpu80386.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.I80386/Cpu80386.cs) | brak wskazanego testu układu | Generic PC 386/486 (wspólny rdzeń) |
| 🟠 | Motorola 68000 | [Cpu68000.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.M68000/Cpu68000.cs) | brak wskazanego testu układu | Amiga, Atari ST, Mac, Lisa, QL, Mega Drive |
| 🟠 | Motorola 6809 | [Cpu6809.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.M6809/Cpu6809.cs) | brak wskazanego testu układu | TRS-80 i inne |
| 🟠 | Intel 8087 FPU | [Fpu8087.cs](../../../src/Emulation/WpfApp4.Emu.Cpu.I8086/Fpu/Fpu8087.cs) | brak wskazanego testu układu | Koprocesory 8087/80287/80387 |

### Funkcje i układy brakujące lub niepodłączone

| Status | Brak | Kontekst i źródło sprawdzenia |
|---|---|---|
| 🔴 | Agnus ECS / Denise ECS | Model Amigi obejmuje OCS; zob. [audyt Amigi](amiga-500/README.md). |
| 🔴 | Arbitraż slotów DMA dla audio, Blittera, sprite'ów i dysku | Amiga 500; wpływa na timing, wymienione jako luka w [audytzie Amigi](amiga-500/README.md). |
| 🔴 | Paula: bitowe RXD, parzystość i dziewiąty bit wspólnego kabla | UART działa z ograniczonym transportem bajtowym; [audyt Amigi](amiga-500/README.md). |
| 🔴 | Macintosh SCSI NCR 5380 | Brak układu w obecnym zakresie Macintosha; [dokument Macintosha](../macintosh-classic.md). |
| 🔴 | Lisa: pełny boot systemu, COPS/klawiatura, FDC/nośniki i audio | Układy poszczególne istnieją, ale maszyna nie jest kompletna; [Apple Lisa](../apple-lisa.md). |
| 🔴 | Atari ST blitter i pełna obsługa MIDI | Niezaimplementowane funkcje platformy; [Atari ST](../atari-st.md). |
| 🔴 | Sound Blaster ADPCM, tryby 16-bit i mikser SB Pro | Implementacja ograniczona do SB 2.0 i 8-bit DMA; [PC](machines/pc/README.md). |
| 🔴 | X68000 CRTC, GVRAM i kompletna grafika | Brak w aktualnym MVP; [Sharp X68000](../x68000.md). |

## Uwagi o walidacji

- Link do klasy potwierdza istnienie implementacji, nie jej dokładność.
- Testy demonstracyjne potwierdzają tylko scenariusze demo. Wiersz bez testu układowego otrzymuje 🟠.
- Najmocniejszy test odniesienia w tym wykazie to VIA: viavarious 15/15 i via_sr 16/16; kilka pozostałych programów referencyjnych nadal nieuruchomionych. Szczegóły i warunki uruchomienia: [inwentarz](inventory.md#via-6522-zgodność-z-wzorcem).
- Macintosh ma testy sprzętowe, IWM, napędu i wskaźnika. Test akceptacyjny ROM-u zależy od lokalnego ROM-u; patrz [Macintosh](../macintosh-classic.md) i [test akceptacyjny ROM-u](../../../tests/Emulation/WpfApp4.Emu.Machines.Macintosh.Tests/MacRomAcceptanceTests.cs).
- Wybrane porównania upstream są przypisane do konkretnych kart układów; nie zakładamy, że projekt referencyjny jest bezbłędny.

