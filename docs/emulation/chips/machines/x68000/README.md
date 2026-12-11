# Układy Sharp X68000

## Cel i zakres

Indeks obecnych kontrolerów X68000 CZ-600C. Obecny MVP jest częściowy; wpis nie oznacza uruchamialności Human68k.

## Komponenty

- Procesor: [MC68000](../../processors/m68000/README.md).
- Magistrala i rejestry CRTC: [X68000Bus.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Bus.cs); timing CRTC, GVRAM i warstwy obrazu są niepełne.
- Wideo/TVRAM: [X68000TextVideo.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000TextVideo.cs), [karta renderera](x68000-video/README.md).
- RTC RP5C15: [X68000Rtc.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Rtc.cs), [karta układu](rp5c15/README.md).
- Klawiatura HLE: [X68000Keyboard.cs](../../../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Keyboard.cs), [karta](keyboard/README.md).
- Współdzielone układy: MFP 68901, SCC 8530 i PPI 8255; [MFP](../../shared/mfp-68901/README.md), [SCC](../../shared/scc-8530/README.md), [PPI](../../shared/ppi-8255/README.md).

## Ograniczenia

Niezaimplementowane pozostają m.in. kompletne CRTC/raster, kompozycja GVRAM, FDC/DMA, OPM/ADPCM i boot Human68k. Szczegóły źródeł i rejestrów: [x68000.md](../../../x68000.md).

## Powiązane materiały

[Checklista](../../checklist.md), [Sharp X68000](../../../x68000.md).
