# SD-NES-Turbo

SD-NES-Turbo is an independent MIT-licensed C# and .NET 10 derivative of
[canonical SD-NES](https://github.com/bobapplemac/sd-nes). It investigates simpler,
faster software representations of the North American NTSC NES while preserving
qualified digital behavior and event timing. Its source should remain readable as
an explanation of that behavior.

Turbo starts from published SD-NES commit
`cc27e0fec5a5e0d4b9e9314719190b3c05817fc8`. Its scheduler advances to CPU and
PPU actions on the original master-transition time coordinate. It uses
direct CPU address decoding, indexed NROM, WRAM and CIRAM access, and scalar
state for PPU memory addresses. The desktop consumes
complete digital frames. The CLI and desktop offer software-level controls.
Canonical SD-NES provides the hardware workbench.

The qualified Turbo build passed 394 fixture-enabled Release tests with zero
skips, including all 2,560,000 CPU vectors. Native AccuracyCoin scored 147/147
with zero skips. All 588 differential checkpoints, digital video and WAV
output matched the independent canonical reference across the four startup
alignments. The desktop uses Avalonia for the game window and SDL3 for live
audio. Three warmed Windows trials sustained native NES speed for 60 seconds
each. Video omissions and SDL stream shortfalls were observed in testing.
[Architecture, qualification and owner handoff](docs/Project/TurboArchitecture.md)

[Turbo charter and experiment history](docs/Project/Turbo.md)

## Inherited SD-NES baseline

**All 147 native AccuracyCoin cases passed with zero skips at the reference revision.** The complete pinned ROM ran through its own test menu at the default NTSC startup alignment. [Qualification and reproduction](#inherited-accuracycoin-qualification)

A readable, clock-stepped simulation of the North American NTSC NES-001. The motherboard connects independently modeled chips through shared digital signals and buses. Chips own their registers, clock division, and hardware operations. The portable library exposes the resulting digital state and timing for inspection.

The human-readable C# source is a primary deliverable, at least as important as the compiled executable. It serves as a living technical reference that readers can learn from by reading the code alone.

**Platform:** C# / .NET 10 · **License:** [MIT](LICENSE)

## Start here

1. [Project charter](docs/Project/Charter.md) — enduring intent and priorities.
2. [Agent instructions](AGENTS.md) — repository and development rules.
3. [Master specification index](docs/Planning/SpecificationIndex.md) — required design coverage, owners and dependencies.
4. [Architecture baseline](docs/Architecture/SystemArchitecture.md) — proposed software and hardware boundaries.
5. [Execution semantics](docs/Architecture/ExecutionAndSignals.md) — clock, signals, determinism and unresolved decisions.
6. [Hardware specification plan](docs/Hardware/SubsystemPlan.md) — component responsibilities and design questions.
7. [Reference research](docs/Research/ReferenceCatalog.md) — candidate sources and evidence workflow.
8. [Validation strategy](docs/Validation/ValidationStrategy.md) — correctness and traceability.
9. [Frontend contracts](docs/Frontends/FrontendPlan.md) — instruments and game interface.
10. [Roadmap and gates](docs/Planning/Roadmap.md), [planning work packages](docs/Planning/PlanningBacklog.md), [decision register](docs/Planning/Decisions.md).

## Inherited features and scope

- The modeled NES-CPU-07 board includes the RP2A03G CPU and APU, RP2C02G-0 PPU, motherboard memory, two standard controller ports, and NROM-128 and NROM-256 cartridges with fixed horizontal or vertical mirroring.
- The Windows-first Avalonia game window displays video, accepts controller input, and offers clock controls, palette selection, offline WAV capture, and measured throughput. Canonical SD-NES also includes a hardware workbench.
- In owner demonstrations, Donkey Kong and Super Mario Bros. reached their title screens. On the optimized graphical build, the owner completed Super Mario Bros. World 1-1 at approximately 30% of native speed. In an earlier demonstration, the owner reported that the music and effects in a local WAV recording sounded as expected. [Owner integration record](docs/Planning/OwnerReview.md#owner-integration-demonstration)

## Inherited SD-NES performance

The optimized preview baseline (`0ea6e0c`) was benchmarked in Release JIT on an AMD Ryzen 9 5950X with Windows 11 25H2 x64, .NET SDK 10.0.401 and runtime 10.0.12. Each median uses three fresh processes, an authored deterministic NROM workload, 2.2 million warmup transitions, and a target of 24 million measured transitions. The desktop tests use the uncapped Avalonia game window and count its actual simulated transitions. Paired runs after the $2004 correction showed no material throughput regression. [Methodology and reproduction](docs/Performance/PostD44Performance.md#combined-release-results) · [Correction benchmark](docs/Validation/AccuracyCoinOamData.md#corrected-behavioral-baseline-and-throughput)

| Workload | Median master transitions/s | Approximate native speed |
| --- | ---: | ---: |
| Bare motherboard | 19.30 million | 45% |
| Headless machine | 16.87 million | 39% |
| Game window with live audio | 11.64 million | 27% |
| Game window with WAV recording | 8.57 million | 20% |
| Game window with active logic analyzer | 8.13 million | 19% |

The original published revision, `54fcb02`, sustained 14.19 million transitions/s on the bare motherboard over the same 24 million-transition interval. The optimized build is 36% faster in that workload. Compared with the original shorter runs, the measured headless rate is about 34× higher and the game-window rate about 18× higher. Those two comparisons use different measurement intervals. Headless allocation fell from 72.02 to 0.02 managed bytes per transition. Each master transition still runs through the canonical hardware model. [Original measurements](docs/Performance/README.md) · [D44 fault contract and results](docs/Performance/FaultCheckpointReview.md#d44-approved-refinement)

## Inherited AccuracyCoin qualification

The corrected behavioral baseline is `20a17e7`. The complete native run and a separate public CLI run both scored **147/147 with zero skips** using AccuracyCoin revision `fa5e13463e497626cc3c460662f9d56a08d75603`. The isolated $2004 case and ROM-independent OAMDATA tests pass at startup offsets 0, 2, 4, and 6. The full local Release regression passed 396 cases with zero skips. [Pinned AccuracyCoin source](https://github.com/100thCoin/AccuracyCoin/tree/fa5e13463e497626cc3c460662f9d56a08d75603) · [Results and differential baseline](docs/Validation/AccuracyCoinOamData.md#complete-native-rom-result)

To reproduce the full result, obtain the pinned ROM locally, verify its SHA-256, and save the reproduction commands as a script. Run it with `dotnet run -c Release --project src/SDNES.Cli -- --ppu-startup-offset 0 path/to/script.txt`. Passing all 147 pass/fail cases establishes the result for this pinned suite and configuration. Physical hardware has behaviors and timing boundaries beyond the suite's coverage. [ROM digest and script](docs/Validation/AccuracyCoinOamData.md#reproduce-the-complete-result-through-the-cli)

## Inherited preview limits

Execution remains below real time on the measured system. Live audio can be intermittent. Offline WAV recording plays back at the intended speed.

Supported cartridge hardware includes NROM and the MMC1 and MMC3 development configurations. The scope excludes 10NES authentication, the expansion port, and analog electrical behavior. [MMC1 development qualification](docs/Validation/Mmc1Expansion.md) · [MMC3 development qualification](docs/Validation/Mmc3Expansion.md) Exact coincident CPU-port and OAM evaluation or fetch strobes remain unqualified. Immediate OAM row-copy behavior under D34 and the exact pre-render sprite transition under D43 remain uncertain. Component-level VAL-012 acceptance, full reference conformance, and formal release approval remain open. [Scope and limitations](docs/Project/Charter.md#scope) · [Release review](docs/Planning/OwnerReview.md#release-review)

## Document conventions

- **MUST**: mandatory baseline; **SHOULD**: preferred, deviations justified; **MAY**: permitted.
- **Settled**: owner-directed principle; **Proposed**: draft approach for review; **Open**: requires evidence or decision.
- Each detailed spec carries an ID, status, revision, applicable hardware, evidence references, requirements, interfaces, state, timing, abstractions, verification and dependencies.
- Original hardware behavior is incorporated by reference; do not paraphrase an entire reference manual. Record only necessary implementation interpretation, evidence gaps and design decisions.

## Repository layout

Specifications, research, validation and planning documents live under `docs/`. Portable library source lives under `src/` and automated tests under `tests/`.

## Build and test

Install the .NET SDK feature band specified in `global.json`. Run these commands from the repository root.

```text
dotnet build SD-NES.slnx
dotnet test SD-NES.slnx
```

The standard suite uses MSTest 4.1.0 and Microsoft.NET.Test.Sdk 18.0.1. It requires no cartridge image files. Optional local runs are skipped when their fixture variables are absent. See the [validation run instructions and results](docs/Validation/ValidationStrategy.md#optional-fixture-run-results).

Run a headless script with `dotnet run --project src/SDNES.Cli -- path/to/script.txt`. Turbo scripts support `load`, `power-on`, `power-off`, `eject`, `step cpu`, `step dot`, `step <transitions>`, `reset <edge|next>`, `buttons <port> <mask> <edge|next>`, `state`, and `inspect <region> <offset> <length>`. The numeric step advances a deterministic duration for replay and benchmarks.

Open the graphical game window on Windows with `dotnet run -c Release --project src/SDNES.Desktop`. Choose **Load cartridge…** and select a supported local iNES or NES 2.0 image. The machine powers on paused. Use **Run** or the individual step controls. To load an image at startup, append `-- "path/to/game.nes"`.

Player 1 uses the arrow keys, **Z** for A, **X** for B, **Enter** for Start, and **Right Shift** for Select. The active game window also accepts the first USB or Bluetooth gamepad recognized by SDL. Use its D-pad, bottom face button for A, right face button for B, Start, and Back for Select. You can connect the gamepad while the console is running and use the keyboard at the same time. At slow execution rates, hold each button long enough for the game to poll the controller.

Use **Keyboard…** to change player 1's keys. Select an NES button, press its new key, then choose **Save**. Your bindings carry over to new windows. Use **Restore defaults** and **Save** to reset them. Tab, Esc and F11 remain available for window navigation and fullscreen.

Live audio plays at Native NTSC speed. WAV recording follows simulated time at any speed. Commercial images are optional local files.

Use **Full screen** or **F11** to fill the display with the game. Press **Esc** or **F11** to restore the window and controls.

Enable **Integer scaling** to center the game at the largest whole-number pixel scale that fits, in a window or fullscreen. Both modes preserve the 256×240 square-pixel aspect ratio and use nearest-neighbor sampling. The window starts in fit mode and uses it when the viewport is smaller than 1×.

In **Live host audio** mode, use **Volume** and **Mute** to control playback. Closing the game window saves both settings, the selected speed preset, integer scaling, and the last normal window size and maximized state.

To listen afterward at the intended speed, select **WAV recording** under **Audio**, then choose **Start recording…** and pick a destination. Run or step the machine, then choose **Stop recording**. The game window also displays measured throughput against native NTSC speed and keeps the configured rate visible separately. [Recording and measurements](docs/Frontends/FrontendPlan.md#offline-audio-and-simulation-throughput)

Turbo's desktop controls step by CPU cycle and PPU dot. Use canonical SD-NES
for the workbench, logic analyzer and signal capture. Automated Turbo
validation uses the [independent differential probe](docs/Validation/TurboBaseline.md#independent-differential-replay).

## Local CLI publish

Create a framework-dependent CLI build and include the project's MIT license. The destination machine needs the .NET 10 runtime.

```powershell
dotnet publish src/SDNES.Cli/SDNES.Cli.csproj -c Release --self-contained false -p:UseAppHost=false -o artifacts/cli
Copy-Item LICENSE artifacts/cli/
dotnet artifacts/cli/SDNES.Cli.dll --help
```

Run a script by passing its path in place of `--help`. Keep local cartridge images outside the publish directory. [Publish verification and release status](docs/Validation/ValidationStrategy.md#release-rules)

## Local Windows desktop publish

Create a framework-dependent x64 build on Windows. The destination machine needs the .NET 10 runtime.

```powershell
dotnet publish src/SDNES.Desktop/SDNES.Desktop.csproj -c Release -r win-x64 --self-contained false -o artifacts/desktop-win-x64
& .\artifacts\desktop-win-x64\SDNES.Desktop.exe
```

The publish includes the project license and dependency notices. Keep local cartridge images outside the publish directory. [Windows publish verification and release status](docs/Validation/ValidationStrategy.md#windows-desktop-publish)

## Local Linux desktop publish

The framework-dependent Linux x64 build needs the .NET 10 runtime and an X11 display. On Debian and Ubuntu, Avalonia uses `libx11-6`, `libice6`, `libsm6`, and `libfontconfig1`. Live audio uses an SDL playback backend. The WSLg tests used PulseAudio with `libpulse0`. [Avalonia Linux requirements](https://docs.avaloniaui.net/docs/platform-specific-guides/linux)

```sh
dotnet publish src/SDNES.Desktop/SDNES.Desktop.csproj -c Release -r linux-x64 --self-contained false -p:UseAppHost=false -o artifacts/publish-linux-x64
dotnet artifacts/publish-linux-x64/SDNES.Desktop.dll
```

The publish includes SDL, Skia and HarfBuzz native libraries and their notices. The Linux checks ran under Ubuntu WSLg. [Platform verification](docs/Project/Turbo.md#linux-x64-under-wslg)

Use **Palette** to recolor the game window, including while paused. The swatches show the selected palette’s 64 base colors. **Import .pal…** accepts both 192-byte and 1536-byte NES RGB palettes. The window uses **Persune 2C02G (US)** by default and restores any saved selection on launch. [Palette sources](docs/Frontends/FrontendPlan.md#game-window-color-palettes)
