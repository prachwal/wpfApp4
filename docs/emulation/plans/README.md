# Plany emulacji

Indeks planów implementacji. Opis stanu działających funkcji znajduje się w dokumentacji tematycznej w katalogu `emulation/`; plan nie zastępuje tej dokumentacji.

## Plany przekrojowe

- [Sprzęt RS-232](2026-11-29-rs232-hardware.md) i [specyfikacja](../specs/2026-11-29-rs232-hardware-design.md)
- [Uzupełnienie braków SuperPET](2026-11-29-superpet-gaps.md)
- [Procesor Motorola 68000](2026-12-07-cpu-m68000-plan.md)
- [Mechanizm Custom CPU, pilot 8080/8085](2026-12-11-custom-cpu-framework-plan.md) i [projekt](../specs/2026-12-11-custom-cpu-framework-design.md); opis działającego mechanizmu: [custom-cpu-framework.md](../custom-cpu-framework.md)
- [Próbkowanie IRQ i NMI w CPU 6502/6510](2026-12-10-cpu6510-interrupt-timing.md)
- [WiC64 i RR-Net dla C64](2026-12-01-c64-wic64-rr-net-plan.md)
- [Układy 68000](2026-12-09-m68000-chips/README.md)
- [Dema i testery układów](2026-12-10-chip-demos/README.md)
- [Drukarki](printers/README.md)
- [Maszyny 68000](m68000/README.md)
- [Dokończenie maszyn oznaczonych jako częściowe](2026-12-13-finish-partial-machines.md) — kolejność prac, gotowość ROM, weryfikacja przez MCP
- [Plan nadrzędny uzupełnienia luk maszyn](2026-12-14-machine-gaps-implementation-plan.md) — priorytety dla całego katalogu 26 emulatorów, bramki uruchomienia i przekazania implementacji
- [Zaległości z roadmapy emulacji](2026-12-17-emulation-roadmap-remaining.md) — otwarte zadania z etapów 0–3 i weryfikacja MCP UI
- [Rodzina PC](pc/README.md)
- [Klawiatura matrycowa — mapa klawiszy PC na maszyny emulowane](2026-12-21-klawiatury-macierze-design.md)

## Plany maszyn

- [Peryferia nowych maszyn — analiza infrastruktury](2026-12-20-new-machines-peripherals-analysis.md) i [plan](2026-12-20-new-machines-peripherals-design.md)
- [Peryferia nowych maszyn — plan wdrożenia](2026-12-20-new-machines-peripherals-implementation-plan.md)
- [Brakujące peryferia — osobne plany](peripheral-gaps/README.md)

- [Dokończenie Apple II 48K](2026-12-16-apple2-completion-plan.md) — grafika, głośnik, firmware, Disk II i karty
- [Apple Lisa — uruchomienie systemu operacyjnego](2026-12-13-apple-lisa-boot-plan.md)
- [Nintendo Game Boy](2026-12-11-game-boy-plan.md)
  - Projekty bloków DMG: [CPU](game-boy/cpu.md), [PPU/LCD](game-boy/ppu-lcd.md), [timer](game-boy/timer.md), [przerwania](game-boy/interrupt-controller.md), [APU](game-boy/apu.md), [OAM DMA](game-boy/oam-dma.md), [joypad](game-boy/joypad.md), [serial](game-boy/serial.md), [magistrala/pamięć](game-boy/bus-memory.md), [kartridż/MBC](game-boy/cartridge-mbc.md)
- [Nintendo NES](../nes/README.md): plany, projekt maszyny i kartridże
