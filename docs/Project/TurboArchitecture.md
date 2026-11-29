# SD-NES-Turbo architecture review

Turbo preserves the timing and observable digital behavior of the qualified
NTSC NES-001 and NROM configurations. Read the core from `NesMachine` through
`Motherboard.StepClockEdge`, then follow the CPU and PPU ports to the circuit
that owns the affected state. The [Turbo charter](Turbo.md) records the
historical experiments and the evidence for each retained change.

## Qualified source revision

`fd725488d68a2502f33c74cf2c236d9412741b72` is the qualified source on local
`main`. The independent canonical reference is
`cc27e0fec5a5e0d4b9e9314719190b3c05817fc8`. The continuation started at
`e8a0979fd53c5cdb2ebded595f3bada12d01bf3d`. The
[source-size comparison](Turbo.md#production-source-size) gives the totals by
subsystem for those three points. The qualified core is 5,354 lines, down
629 from canonical and 63 from the continuation baseline.

## State ownership and remaining hardware representations

| Area | Present representation | Reason to retain it |
| --- | --- | --- |
| Clock and reset | The motherboard schedules CPU strobes and PPU dots on a master-transition coordinate. The CPU and PPU own their phases. `ConsoleReset` holds a release state and a pending warm-reset request. | The four startup alignments and same-timestamp ordering are observable. The board samples NMI and the old bus values before publishing new values. Reset takes effect after natural cycle closure and cancels leftover RAM write windows. A shared reset state avoids two independently maintained copies. |
| CPU and DMA | CPU microcycles, M2 selection, GET/PUT phase, DMA owner and pending transfer state. The CPU tracks its internal retained byte separately from the motherboard bus. | DMC and OAM can hold CPU reads, affect peripheral reads, and share controller clocks. `$4015` uses the internal latch and can leave the external bus floating. A single instruction-level read or write cannot express those cases. |
| CPU data bus | One settled byte, retained data, and masks for driven, known, and conflicting bits. The chip and decoded memory each supply a full byte or release. Controllers drive bits 0–4. | Open bus, NROM write contention, and controller overlap can change results. Drivers may change while the old sample is still needed for CPU/DMA consumption or SRAM closure. A single value would lose that distinction and obscure when contention can be resolved. |
| PPU CPU port and raster | The PPU owns the port latch, delayed effects, `v` and `t`, raster phase, background shifters, sprite evaluation and sprite output state. It returns changed held `$2002` data with the dot that produced it. | The live read and internal flags can change at different times. Delayed scroll loads, CPU-port interactions, interrupted sprite work and raster-visible pixels retain meaningful timing. Replacing these state machines with a scanline renderer would collapse qualified behavior. |
| PPU memory port | The PPU publishes upper address bits, overlapping ALE/read/write strobes and an optional AD byte. The board owns one settled PPU address, the shared AD byte and the once-per-dot overlap capture. | ALE can stay transparent or coincide with read. A newly asserted read can drive from the previous low address before capture. A closing CIRAM write consumes the previous AD byte. Carrying a single final address or using mutually exclusive address/read/write operations would omit these events. |
| WRAM, CIRAM and NROM | SRAM is indexed storage with a pending write address. NROM maps program and pattern reads and chooses the CIRAM page from fixed mirroring. CPU selection is recorded once at settlement. | SRAM writes commit when their window closes. The pending index and the previously settled byte are sufficient. A package or pin object for each chip would add indirection to direct addressing. |
| Controllers | Each standard controller owns one active-low shift register and remembers the load and read-select states. The motherboard combines their output with the CPU bus. | OUT0 can reload between bus strobes, and the end of a qualified read clocks the register. Remembering those changes preserves reads across DMA and disconnected-port behavior. |
| APU | The APU owns the frame sequencer and register decode. The channels own their dividers, length and envelope state, noise shift state, or DMC reader and output unit. | Programmed frame mode and active mode can differ until the delayed restart. The frame IRQ request and readable status clear at different boundaries. A single host audio clock or PCM queue cannot replace those hardware states. |
| Observation and presentation | The core exposes timestamped digital pixels and DAC levels. Presentation assembles frames and resamples audio. `NesMachine` owns scheduling, synchronization and observation readers. | Host pacing, stream conversion, queue management, and frontend delivery are outside the hardware clock. Readers can observe the same core independently with separate storage and delivery policies. |

There are no shared `Signal` objects, general pin graph, clock components or
per-chip bus-driver objects in production. The CPU and PPU `DataBus8` values
share byte-resolution code. `IInjectedDrives` adds masked inputs for directed
tests through one aggregate. Fault reporting uses the settled sample already
needed to distinguish undefined data. Derived PPU latch and CIRAM readings
have no independent state and let fixtures examine the qualified timing and
mirroring. Building another observation provider for them would add a second
path for those readings.

The event flags for a cycle or dot mark what happened at the current
transition. They let stepping and observation distinguish an actual boundary
from a phase value of zero at reset. PPU sampling and raster advance have
separate entry points because the CPU port can change between them on the
same transition. The pending dot is consumed once. The PPU CPU-port latch,
VRAM read buffer, and bus data describe separate sampled values.

## Simplifications and stopping point

- The [settled-address recheck](Turbo.md#revisiting-the-settled-ppu-address)
  replaced separate PPU latch and address storage with one board-owned
  address. Warmed headless and sustained desktop trials did not reproduce the
  earlier mixed result. Startup shortfalls were observed separately. The
  simpler representation stayed after qualification.
- The [CPU strobe recheck](Turbo.md#revisiting-cpu-bus-publication-by-strobe)
  retained distinct CPU responsibilities for cycle, M2, and write-data
  publication. Sustained desktop delivery held native pace in both orders,
  and the CPU stopped rebuilding cycle address and controller selection at
  the later strobes.
- The PPU publishes changed live status through the dot result. The CPU
  likewise reports external transfer completion as the result of advancing
  the clock phase. The board uses the result at the same point in settlement.
  Only the CPU classifies internal `$4015` reads, held reads, and DMA cycles.
- The remaining clock, reset, bus, and component state above carries concrete
  information about ordering or ownership. Collapsing bus resolution into a
  transaction API would still require split samples, closing writes and
  overlap notifications, with less direct control flow. Merging old and new
  bus values, programmed and active APU mode, or PPU `v` and `t` would change
  observable behavior.
- No further core package emerged from the review with a demonstrated
  simplification. Reconsider a boundary when a failing directed test or a new
  supported behavior gives a concrete reason to change it. Minor dispatch,
  arithmetic and branch experiments are deferred.

## Foundation for subsequent projects

`SDNES.Core` has no project dependencies. Its cartridge loader and `NromBoard`
show where image validation and the current fixed memory mapping live. New
mapper behavior will need its own qualification against canonical SD-NES.
Use the requirements of the first supported mapper to decide which ordering
or mapping interfaces are needed.

For a readable independent C17 Libretro core, the motherboard settlement
sequence, chip state and digital output are explicit porting boundaries. The
four startup alignments and differential workloads provide portable checks
for order-sensitive changes. Managed synchronization and reader code belongs
to the current host boundary. For a later SDL frontend, native pacing,
complete-frame delivery, input mapping and PCM buffering are separate from
hardware execution. These are assessment findings. The current architecture
introduces no mapper, native interop, or companion-frontend framework.

## Final Release qualification

### Managed suite

All 394 fixture-enabled tests passed with zero skips. The run included the
2,560,000 CPU vectors, pinned Blargg and directed AccuracyCoin fixtures,
local NROM tests, and ROM-independent core, CLI and presentation coverage.
The Release build completed with zero warnings and errors.

### Native AccuracyCoin

The pinned ROM ran its native menu at startup offset 0 and reported 147/147,
zero skips at transition 3,000,059,440. Result-page SHA-256 matched canonical.

```text
124274EFA1417246FE56520954158B0E833417009E37B6793E43EBE2890F0846
```

### Canonical differential

The independently compiled canonical and Turbo probes matched all 588
checkpoints. `render`, `transfers` and `rendering-read` each ran to
3,200,000 transitions at startup offsets 0, 2, 4 and 6, yielding 49
checkpoints for each workload and alignment.

### Deterministic video and audio

The Release `ObservationReplay` output matched the independently built
canonical output at offsets 0, 2, 4 and 6. Each alignment's video hash
matched exactly. All four deterministic WAV byte streams matched the
canonical SHA-256 `A5540D03528AE8B42957744672D6CF039000CD03B10B8D810B11EC6D9A14DA3B`.

### Desktop controls and WAV recording

Windows Release smoke checks exercised fullscreen and window restoration,
integer scaling, volume and mute, pause and speed controls, warm reset and
power cycling, keyboard remapping, preference persistence, and virtual SDL
gamepad hotplug, focus, and disconnect. The desktop WAV run wrote 118,454
bytes for 1.233 seconds of simulated time.

## Final performance measurements

### Warmed headless execution

Windows 11 x64 on a Ryzen 9 5950X, .NET 10.0.12 Release JIT. Each of three
fresh processes per workload warmed up for 768 million equivalent transitions
and measured a fixed 384 million at startup offset 0. The bare board stopped
at the same settled transition in all three runs. The machine trials used
the same emulated work per workload.

| Workload | Median transitions/s (millions) | Range (millions/s) | Median emulation-thread CPU (s) |
| --- | ---: | ---: | ---: |
| Bare board | 88.44 | 87.14–89.05 | 4.36 |
| Machine with controller polling | 73.01 | 72.67–73.35 | 5.28 |
| Machine with video and audio readers | 59.11 | 52.24–60.96 | 6.52 |

The A/V reader trial delivered 537 frames and 429,105 PCM samples in each
measured window with zero reader drops. The bare board had zero GC
collections. Controller polling had one gen-0 collection, and the A/V reader
workload had 120 gen-0 and 60 each gen-1 and gen-2 collections in each run.
The headless A/V workload includes assembling and draining frames outside
the desktop's native-paced delivery loop.

### Cold Windows startup

Three fresh launches used the local Super Mario Bros. NROM with scheduled
controller input. From managed entry, the window opened in 1.06–1.12 s and
was ready to run in 1.10–1.17 s. The 100 ms poll first saw a frame
328–357 ms after readiness. In the 5.07–5.08 s opening windows the emulator
averaged 40.47–40.51 million transitions/s. Worst per-poll pacing deficit
was 197.58–211.64 ms. Each run began with a sampled PCM minimum of one
sample. The maxima ranged from 3,626 to 4,148 samples. All three had zero
transport drops, skipped PCM, queue overruns and SDL input shortfalls.
The first run counted one video omission.

Earlier EventPipe traces found every observed pacing-clock rebase in the
first 3.25 seconds. A later same-binary runtime comparison associated
earlier tier promotion of the hot callees with increased throughput and
fewer SDL shortfalls in the opening window. It left a roughly 200 ms worst
opening poll deficit. Immediate call counting remains scoped to the desktop
host. The settled-address comparisons and final trials use separate cold
and sustained windows so startup effects stay visible.
[Rebase traces](Turbo.md#opening-seconds-of-native-paced-playback) ·
[Tiering comparison](Turbo.md#earlier-tiered-compilation-during-desktop-startup)

### Sustained Windows desktop delivery

Measurement began after 12 simulated seconds. Each window averaged
42.954 million transitions/s, essentially native pacing. The busiest OS
thread is used as the emulation worker estimate for the desktop tool.

| Trial | Elapsed (s) | Busiest thread / process CPU (s) | Generated / submitted / drawn | Transport drops / omissions | Sampled PCM depth | Worst poll pacing deficit (ms) | SDL shortfalls / estimated missing input samples |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 60.077 | 42.09 / 47.14 | 3,610 / 3,589 / 3,588 | 13 / 9 | 7–3,350 | 10.66 | 13 / 6,037 |
| 2 | 60.007 | 40.52 / 45.75 | 3,606 / 3,606 / 3,606 | 0 / 1 | 1,402–2,820 | 1.76 | 0 / 0 |
| 3 | 60.069 | 42.31 / 47.08 | 3,610 / 3,607 / 3,605 | 0 / 3 | 1,326–2,867 | 2.16 | 0 / 0 |

Each sustained window allocated about 514 MB and counted 32 gen-0, three
gen-1 and one gen-2 collections. Trial 1 had two queue overruns and the
longest dispatcher poll interval, 234 ms. The other two had no overruns
and longest intervals of 127 and 130 ms. All three had zero skipped PCM
and zero DAC reader drops. Comparable CPU use and native progression
coexisted with different application delivery outcomes. The first trial's
losses did not recur in the next two. These runs do not isolate the cause
of the delayed poll or establish an audible underrun.

A separate Windows authored input run after 12 seconds of warmup delivered
all 80 scheduled key changes. Key event to updated draw list measured
8.66 ms median and 15.64 ms p95. The recorded-frame interval was 16.62 ms
median and 20.10 ms p95.

### Authored desktop workload on WSLg

Ubuntu under WSLg used .NET 10.0.15 and SDL's PulseAudio backend. The
authored NROM opened in 1.209 s, was ready at 1.260 s and had its first
frame observed 276 ms later. Opening progress averaged 39.45 million
transitions/s over 5.019 s. The worst opening poll deficit was 143.59 ms
with 277 frames submitted and 275 draw lists recorded.

After 12 simulated seconds of warmup, the 60.001 s window averaged 42.955
million transitions/s. The busiest thread used 39.97 s and the process
45.19 s of CPU. The run generated and submitted 3,606 frames, recorded
3,605 draw lists, and counted zero video transport drops or omissions.
It submitted 2,879,736 PCM samples and sampled 1,618–2,869 queued samples.
The worst poll pacing deficit was 1.13 ms. There were zero DAC reader drops,
skipped PCM, queue overruns, or SDL stream shortfalls in either window.
The sustained run allocated 486 MB and counted 30 gen-0, two gen-1 and one
gen-2 collections. The audio run used the staged PulseAudio libraries and
their private dependency directory.
[WSLg library setup](Turbo.md#linux-x64-under-wslg)

## Remaining presentation, audio and usability limits

- The display uses complete frames and nearest-neighbor scaling. Some frames
  can be omitted or dropped during dispatcher delays. Submission and draw
  records end at the toolkit boundary. Physical display cadence and
  key-to-photon latency remain unmeasured.
- Live audio plays at native NTSC speed through SDL. WAV recording advances
  in simulation time at any configured speed. The final Windows series
  observed intermittent SDL input starvation and queue overruns. Device or
  acoustic underruns and perceived sound quality need hands-on review.
- The desktop maps keyboard and the first SDL-recognized gamepad to player 1.
  Gamepad hotplug and mappings are exercised with a virtual device. Physical
  controller, second-player desktop mapping, bare-metal Linux and macOS
  behavior remain outside the final measured coverage. The core retains its
  separate controller ports.

## Reproducing qualification

Use the four local fixture variables and run `dotnet test SD-NES.slnx -c Release`.
Run the native AccuracyCoin ROM through the Release CLI and compare the result
page. Build the differential probe independently from Turbo and the pinned
canonical source. Pass `-Workloads render,transfers,rendering-read` to
`tests/Differential/Compare.ps1` and use all four default offsets. Compare the
four `ObservationReplay` output lines for deterministic pixels and WAV bytes.
[Fixture setup](../Validation/ValidationStrategy.md#optional-fixture-run-results) ·
[Independent builds and native ROM commands](../Validation/TurboBaseline.md)

The benchmark takes a fresh process for each trial. Build `Headless.csproj`
and `Desktop.csproj` under `docs/Performance` in Release. The headless
executable is `SDNES.Core.Tests.dll` in the Headless output directory.

```powershell
dotnet $headless board 384000000 768000000 0
dotnet $headless machine 384000000 768000000 0 --poll-controller
dotnet $headless av 384000000 768000000 0
dotnet $desktop game 60 42954545.4545 --delivery 12 --rom $localNrom
dotnet $desktop game 60 42954545.4545 --delivery 12
dotnet $desktop game 2400000 42954545.4545 input-latency 12
```

The desktop delivery tool records roughly five wall seconds from run start
and a separate sustained window starting after 12 simulated seconds. It
reports real elapsed time, simulated progress, thread and process CPU, frames,
draw lists, pacing deficits and SDL queue behavior. SDL's missing-sample
estimate measures input supply at the stream boundary. Audibility and physical
scanout require separate observation. The input probe measures the interval
to an updated Avalonia draw list after synthetic keyboard input.

## Owner review

- Apply [VAL-012](../Validation/ValidationStrategy.md#source-review-val-012)
  to the board, CPU and DMA, PPU, APU, reset, controllers and cartridge
  boundaries. Review ordering and diagnostic assumptions alongside the
  directed tests. Record component acceptance and release authorization.
- Review the inherited qualification gaps for coincident CPU-port and OAM
  strobes, immediate D34 row copy and the D43 pre-render transition.
  [OAMDATA qualification and limits](../Validation/AccuracyCoinOamData.md)
- Confirm desktop controls, stepping and inspection during hands-on play.
  Verify perceived presentation and audio quality on target devices. The
  current telemetry ends at application frame and SDL stream delivery.
  [Inherited owner review](../Planning/OwnerReview.md#review-queue)
