# WpfApp4 Virtual Absolute Mouse Drivers (`tools/wpfmouse`)

Dedicated driver project for `VirtualAbsoluteMouse` (`0x310..0x317`, IRQ 12 / XT timer), optimized per CPU generation:

- **DOS (`INT 33h` TSR)**:
  - `WPFM8086.COM` — 8086/8088 (`INT 74h` + `INT 1Ch` timer fallback for XT/PS2-25/30)
  - `WPFM286.COM` — 80286 (`pusha/popa`, immediate shifts, IRQ 12)
  - `WPFM386.COM` — 80386+ (32-bit coordinate math, `pusha/popa`, IRQ 12)
- **Windows 3.1 (`MOUSE.DRV` 16-bit NE DLL, `SF_ABSOLUTE`)**:
  - `WPFM286.DRV` — 80286
  - `WPFM386.DRV` — 80386+
- **Setup Floppy (`images/boot-floppies/wpfmouse-setup.img`)**:
  - `INSTALL.BAT` + `CPUCHECK.COM` auto-detects CPU and installs the matching DOS/Windows 3.1 driver.
  - `OEMSETUP.INF` allows installation directly from Windows 3.1 Setup (`Other mouse`).

## Build
```bash
bash tools/wpfmouse/build.sh
python tools/wpfmouse/make_floppy.py
```
