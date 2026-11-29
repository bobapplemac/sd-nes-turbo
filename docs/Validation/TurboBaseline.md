# Turbo derivation baseline

The baseline is the published SD-NES commit
`cc27e0fec5a5e0d4b9e9314719190b3c05817fc8`, built in Release with .NET SDK
10.0.401 before changing execution. Turbo ran all 396 inherited tests with zero
failures and zero skips, including all 2,560,000 NES6502 CPU vectors, Blargg
fixtures, directed AccuracyCoin cases, and the local commercial NROM checks.
Use the four fixture environment variables and the pinned inputs in the
[inherited suite instructions](ValidationStrategy.md#optional-fixture-run-results).

At the default alignment the native AccuracyCoin menu reported **147/147 with
zero skips** after 3,000,059,440 transitions. The 256-byte result page SHA-256
was `124274EFA1417246FE56520954158B0E833417009E37B6793E43EBE2890F0846`.
The inherited four-alignment video, WAV, snapshot and trace replay also matched
its recorded transcript digest
`903511FC606088FBC530C1DB323DE5C4F5C029D664A16BD9427E5D40F3943AC3`.
[Native ROM reproduction](AccuracyCoinOamData.md#reproduce-the-complete-result-through-the-cli) ·
[Inherited replay procedure](../Performance/DemandBasedObservation.md#reproduce-the-equivalence-check)

To assert the same native result on a Release CLI build, use
`tests/Differential/Run-NativeAccuracyCoin.ps1 -Cli <SDNES.Cli.dll> -Rom <AccuracyCoin.nes>`.

## Independent differential replay

Build the probe twice. The reference build compiles the exact tracked core
from a Git archive. The candidate build compiles the local Turbo core. The
probe is a development tool and is absent from the runtime.

```powershell
$ref = 'cc27e0fec5a5e0d4b9e9314719190b3c05817fc8'
$folder = New-Item -ItemType Directory -Force artifacts/turbo-baseline/reference
git archive --format=tar --output=artifacts/turbo-baseline/reference.tar $ref -- src/SDNES.Core
tar -xf artifacts/turbo-baseline/reference.tar -C $folder.FullName
$core = Join-Path $folder.FullName 'src/SDNES.Core/SDNES.Core.csproj'
dotnet build tests/Differential/Differential.csproj -c Release `
    --artifacts-path artifacts/turbo-baseline/reference-probe "-p:CoreProject=$core"
dotnet build tests/Differential/Differential.csproj -c Release `
    --artifacts-path artifacts/turbo-baseline/turbo-probe
& tests/Differential/Compare.ps1 `
    -Reference artifacts/turbo-baseline/reference-probe/bin/Differential/release/SDNES.Core.Tests.dll `
    -Candidate artifacts/turbo-baseline/turbo-probe/bin/Differential/release/SDNES.Core.Tests.dll
```

The two authored NROM programs ran for 3.2 million transitions each at offsets
0, 2, 4 and 6. All 49 checkpoints per pair matched. The rendering workload
produces pixels and pulse audio. The transfer workload adds OAM and DMC DMA,
controller latching and serial reads, and vblank NMI. Both run from cold power
with the same timed button changes and warm reset.

At each settled transition the comparison records changes to CPU bus data and
ownership, cartridge and port selection, CPU registers and interrupt recognition,
PPU transactions and register effects, raster, pixels, audio DACs and frame
sequencer state. It also records CPU cycle boundaries and checks WRAM, CIRAM,
primary OAM and palette bytes at each checkpoint. A mismatch reruns through
the first unequal checkpoint and reports the first differing record with its
timestamp. Transient effects inside one settled transition and a memory effect
without a corresponding observed transaction can only be localized to the
observation boundary. Equivalent hashes depend on the workloads exercising the
affected behavior. `-Workloads` also accepts local NROM file paths.

To compare the public video and WAV streams independently of internal
readings, build and run `docs/Performance/ObservationReplay/ObservationReplay.csproj`.
The project accepts `-p:SourceRoot=<exported canonical tree>` to compile
against the pinned source. Use separate build output directories for the two
executables. Compare the four lines exactly. Historical pin and snapshot
digests can still be reproduced at the reference revision.

## Performance

Three fresh processes per uncapped workload measured at least 24 million
transitions after a 2.2 million-transition warmup. Native speed is 42.95 million
transitions/s. CPU and PPU rates below are nominal equivalents at 24 transitions
per CPU cycle and 8 per PPU dot. One simulated second advances per wall second
at 100% native speed.

| Workload | Transitions/s | CPU cycles/s | PPU dots/s | Native speed | Frames/s | Managed B/transition |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Bare board | 18.74M | 781k | 2.34M | 43.6% | — | <0.01 |
| Headless | 16.75M | 698k | 2.09M | 39.0% | — | 0.02 |
| Headless A/V | 15.65M | 652k | 1.96M | 36.4% | 21.5 | 4.70 |
| Desktop live | 12.65M | 527k | 1.58M | 29.4% | 17.9 | 5.28 |
| Desktop WAV | 11.47M | 478k | 1.43M | 26.7% | 16.2 | 5.29 |
| Desktop native target, one trial | 8.71M | 363k | 1.09M | 20.3% | 12.3 | 5.18 |

The simulation worker used approximately one logical processor. Bare board and
headless had zero collections. Headless A/V ran 8 Gen 0 and 4 each Gen 1 and
Gen 2 collections per trial. Desktop live saw 14–20 per generation and WAV
saw 11–19. Each headless A/V trial collected 33 frames and 26,819 PCM samples
with zero drops. Each uncapped desktop trial generated 34 measured frames.
The live audio device submitted PCM and WAV recorded 59–61 kB including
warmup. Native-target pacing also submitted PCM but stayed below real time.
These records establish automated playback and capture evidence. Keyboard play
and audio quality still need a hands-on check.

Use the [inherited benchmark commands](../Performance/PostD44Performance.md#combined-release-results)
with the `board`, `machine`, `av`, `game` and `wav` scenarios.
For a native-target desktop trial, run the benchmark DLL with
`game 24000000 42954545.4545`. Keep builds, results and local ROMs outside
tracked source.
