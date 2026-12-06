WpfApp4 Virtual Absolute Mouse (0x310..0x317, IRQ 12 / Timer)
==================================================================

Contents of this disk:
  INSTALL.BAT          - Auto-detects CPU (8086/8088, 286, 386+) and installs
                         the optimal DOS and Windows 3.1 drivers to C:\
  CPUCHECK.COM         - CPU detection utility
  OEMSETUP.INF         - Windows 3.1 Setup OEM driver definition
  DOS\WPFM8086.COM     - DOS INT 33h driver for 8086/8088 (XT + AT fallback)
  DOS\WPFM286.COM      - DOS INT 33h driver for 80286 (IRQ 12)
  DOS\WPFM386.COM      - DOS INT 33h driver for 80386+ (32-bit math, IRQ 12)
  WIN31\WPFM286.DRV    - Windows 3.1 driver for 80286
  WIN31\WPFM386.DRV    - Windows 3.1 driver for 80386+

Manual installation:
  DOS:
    Copy the appropriate DOS\WPFM*.COM to C:\MOUSE\WPFMOUSE.COM
    and add C:\MOUSE\WPFMOUSE.COM to C:\AUTOEXEC.BAT.
  Windows 3.1:
    Run Windows Setup -> Options -> Change System Settings -> Mouse ->
    "Other mouse (requires disk from OEM)" and point to A:\
    (or copy WIN31\WPFM386.DRV to C:\WINDOWS\SYSTEM\WPFMOUSE.DRV
     and set mouse.drv=wpfmouse.drv in C:\WINDOWS\SYSTEM.INI).
