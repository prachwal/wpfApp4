# YM3812 comparison

The managed OPL2 core is compared at the native chip sample rate against
[ymfm](https://github.com/aaronsgiles/ymfm/tree/7c14828549bcfc0fde5347aa32518eb25386d68b),
copyright Aaron Giles, BSD-3-Clause. The upstream checkout and compiled
reference remain outside the repository. The license for the derived code is
in [ymfm-LICENSE.md](../../../src/Emulation/WpfApp4.Emu.Music.AdLib/ymfm-LICENSE.md).

Build the adapter against a local checkout of that revision using a C++14
compiler. The following commands assume the checkout is in `ymfm` and the
compiler is available as `g++`.

```sh
git clone https://github.com/aaronsgiles/ymfm.git ymfm
git -C ymfm checkout 7c14828549bcfc0fde5347aa32518eb25386d68b
g++ -O2 -std=c++14 -I ymfm/src tools/diagnostics/opl2/ym3812_reference.cpp \
  ymfm/src/ymfm_opl.cpp ymfm/src/ymfm_adpcm.cpp ymfm/src/ymfm_pcm.cpp -o ym3812_reference
dotnet build tools/diagnostics/opl2/Opl2Probe.csproj -c Release
python tools/diagnostics/opl2/compare.py --reference ./ym3812_reference \
  --managed tools/diagnostics/opl2/bin/Release/net10.0/Opl2Probe.dll --strict
```

The traces cover four waveforms, feedback, additive and rhythm modes,
key release, deterministic register changes, CSM, timer reloads and masks.
The comparator checks every native-rate sample and status read. The host
resampler is outside this comparison. The normal application build needs
neither a C++ compiler nor the upstream checkout.

The managed synthesis microbenchmark uses nine active channels and reports
five 100,000-sample passes after warmup. Run it in Release with
`dotnet tools/diagnostics/opl2/bin/Release/net10.0/Opl2Probe.dll --benchmark`.
It measures synthesis only, without host audio output or resampling.
