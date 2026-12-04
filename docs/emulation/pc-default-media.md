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

## Images named by a configuration (preset, `machine_configure`, saved copy)

`PcEmulatorSession.SetConfiguration` (also used when a copy starts with a saved configuration) puts the images the configuration names in the drives: `hd0` `hdd-image` (`image`, `writable`), `driveA` / `driveB` (`image`, `writable`), `cd0` `cdrom-image` (`image`, always read only). They win over the first-use defaults above (`MountFirstUseMedia` skips a drive that already has a path). Nothing is built at that moment: the paths are kept like a manual insert and the drives take them at the next build (power-on, reset, `machine_configure apply`).

Paths are untrusted (they come from a file): each one goes through `HostFolderPolicy.Resolve(ImageRoot, path)` (relative, no `..`, no drive, below the image directory, links checked). `writable` is the string `true`; absent means read only. A file another machine writes is mounted read only. A missing file or a refused path never throws: it is logged (warning) and listed in the MCP state as `hostFolder.mediaProblems` (`"hd0: generic-pc-8088/x.img: image not found"`). Tests: `PcConfiguredMediaTests`.

# PC keyboard: arrow keys

Host arrows go to the machine as scan codes (`PcKeyboardMap`): XT (83-key keyboard, IBM 5150/5160 Technical Reference, keyboard scan codes) has no separate arrows, they are the numeric pad keys: Up 48h, Left 4Bh, Right 4Dh, Down 50h, make then make|80h, no `E0` prefix. The BIOS turns them into arrows only while NumLock is off (cursor-pad function); with NumLock on it returns digits, as the real machine does (NumLock is the guest's state, not the host's). AT: the 101-key keyboard sends set 2 `E0 75/72/6B/74`, which the 8042 translates to `E0 48/50/4B/4D`. Before this, arrows were sent as text and dropped, so they did nothing on either board.
