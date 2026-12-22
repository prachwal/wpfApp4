# Headless game verification

The `game` command runs a local DOS scenario on the same PC machine and
profile mapper used by `verify`. It reads BIOS, option ROMs and disk images
from the paths supplied by the operator. Images are mounted read-only.
No ROMs, DOS or games are included. Use only material you are entitled to use.

Build and run from the repository root.

```powershell
dotnet build tools/profile-verify/profile-verify.csproj -c Release --nologo -v minimal
dotnet tools/profile-verify/bin/Release/net10.0/profile-verify.dll game --help
dotnet tools/profile-verify/bin/Release/net10.0/profile-verify.dll game --scenario C:\\local\\keen.json --output C:\\local\\run1
dotnet tools/profile-verify/bin/Release/net10.0/profile-verify.dll game --scenario C:\\local\\keen.json --output C:\\local\\run2 --baseline C:\\local\\run1\\report.json
dotnet tools/profile-verify/bin/Release/net10.0/profile-verify.dll game compare --actual C:\\local\\run2\\report.json --baseline C:\\local\\run1\\report.json
```

Copy [game.example.json](game.example.json) to a local directory and replace
the paths with local files. Relative paths are resolved beside the scenario.
The example assumes the launchers installed by
[the DOS game installer](../dos/games/README.md) on a new image. Profile IDs
are the IDs in the PC preset catalog. Select ROMs and media matching the
profile. The output directory must be empty or absent.

Each step has one action. `text` queues ASCII keyboard input, including
`\r` for Enter. `key` plus `down` sends a physical key transition.
Supported keys are A–Z, F1–F10, arrows, ENTER, ESC, SPACE, CTRL, ALT and SHIFT.
For example, hold a key with `{"key":"RIGHT","down":true}`, advance with
`{"cycles":1000000}`, then release it with
`{"key":"RIGHT","down":false}`. Allow cycles between keyboard events when
the guest controller buffer is full. `waitFor` searches text mode for a
case-insensitive substring until its `timeoutCycles` expires. Use a distinct
marker to avoid matching stale screen text. `capture` writes a named PPM
image. A final image is always written.

`bootPrompt` is optional. When present it must appear within `bootCycles`.
After boot, `requireNonBlank`, `expectedText` and `minimumRms` apply
to the final picture or the audio collected during the scenario. A nonblank
picture alone can be a splash screen. Choose a baseline and meaningful
expectations for each game. Audio RMS uses signed 16-bit mono samples, with
the actual sample count and rate in the report. An RMS of zero may indicate
silence or no samples, so check the count. The runner does not verify audible
host output or physical timing.

The report records input and configuration hashes, scenario hash, capture
hashes and cycles, RMS, sample count and verdict. Baseline comparison requires
two passing reports with identical inputs, scenario, capture hashes and
cycles, and audio measurements. It compares reports, so keep the baseline
and its images together. Changed paths in the scenario change its hash.
Exit codes are 0 for pass, 1 for failed expectations or comparison, and 2
for invalid arguments or execution errors.

Text-mode reports also include the final screen text and CPU address.

The local Keen 1 EGA trial reached the title screen and reproduced its
baseline. A local Monkey Island 2 VGA/SB trial booted DOS and entered
320×200 graphics but produced a black picture through 2.1 billion further
cycles. Its nonblank expectation failed. This does not establish a working
game or audio path for that configuration.

Run the synthetic tests after building the project references and restoring
NuGet assets.

```powershell
python -m unittest discover -s tools/profile-verify -p test_game.py -v
```
