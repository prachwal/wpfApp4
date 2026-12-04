# PC: default boot media of a new copy

A new PC copy (first open only, `IEmulatorFirstUseMedia`; never when the copy already has a saved choice or configuration image) mounts boot media from `images/<folder>/` (local, not in git; `ImageLibrary.Discover` finds `images/` next to the app or the repo; a missing folder or no match does nothing, silently).

Order in `PcViewModel.MountFirstUseMedia`:

1. `MountDefaultHardDisk`: only when the profile has a controller (`HasHardDisk`: the AT/PS/2-286/386 WD1003, or a fitted XT-IDE) and C: is empty. Image choice among `*.img`: name starting with the folder name (`generic-pc-386-hdd-60mb.img`), then `freedos-hdd-*`, then the first by name. Names with `games` or `floppy` are never chosen. Writable when no other machine holds the file, else read only.
2. `MountDefaultFloppy`: when no hard disk was mounted (no controller, or no suitable image) and A: is empty: the first `*floppy*.img` (read only). An image the drive does not accept is skipped.
3. `MountDefaultCdRom` (386 only, unchanged).

Folder per board (`PcEmulatorSession.ImageFolderKey`, then `ImageLibrary.MachineFolder`):

| Profile / board | Folder | Default image (reference layout) |
|---|---|---|
| `pc5150-*` (no XT-IDE in a basic profile) | `ibm-pc-5150` | floppy `freedos-floppy-144.img` in A: |
| `pc5160-*`, `ibm-ps2-25`, `ibm-ps2-30` | `ibm-pc-5150` (existing alias) | floppy as above; `freedos-hdd-10mb.img` when XT-IDE is fitted |
| `ibm-ps2-30-286`, `ibm-ps2-50`, `ibm-ps2-60` | `ibm-pc-5150` (existing alias) | `freedos-hdd-10mb.img` on the WD1003 |
| `pc5170-*` | `ibm-pc-at-5170` (as before) | the first non-games `.img` |
| `pc386-vga` | `generic-pc-386` | `generic-pc-386-hdd-60mb.img` (+ first `.iso` in the CD-ROM) |

PS/2 shares the `ibm-pc-5150` folder because `ImageLibrary.MachineFolder` already maps those boards there (their disks are DOS images for the same 8086/286 class); a dedicated `ibm-ps2-*` folder would need a new alias. The `generic-pc-8088/8086/286` folders have no board in the catalog yet, so nothing reads them. `ibm-pc-5170` holds only games images and is not read.

Tests: `PcDefaultMediaTests` (fake images in temporary folders).
