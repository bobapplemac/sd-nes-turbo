# SD-NES-Turbo architecture review

Turbo preserves the timing and observable digital behavior of the qualified
NTSC NES-001 and NROM configurations. Read the core from `NesMachine` through
`Motherboard.AdvanceClockBy`, then follow the CPU and PPU ports to the circuit
that owns the affected state. The [Turbo charter](Turbo.md) records the
historical experiments and the evidence for each retained change.

## Qualified source revision

`fd725488d68a2502f33c74cf2c236d9412741b72` is the architecture qualification
baseline. The [naming follow-up](#val-012-naming-follow-up) records its own
qualification. The independent canonical reference is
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

- Use the [component VAL-012 review](#component-val-012-source-review) to
  trace the qualified source and record your disposition for each component.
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

## Component VAL-012 source review

This reading review applies to `fd725488d68a2502f33c74cf2c236d9412741b72`.
The [naming follow-up](#val-012-naming-follow-up) records the method and field
names used in the current source. Each trace starts from a named source
method so it can be followed without building the emulator. The hardware
contracts describe the inherited board. Turbo's wiring is expressed by
construction, method arguments, bus drivers and settlement order. The
functional evidence comes from the [recorded Release qualification](#final-release-qualification). This review
adds source analysis and uses the existing test results. Owner disposition is
open for every component. [VAL-012 criteria](../Validation/ValidationStrategy.md#source-review-val-012)

### Motherboard, clock and reset

**Source trace.** The `Motherboard` constructor gives the CPU and PPU the same
`ConsoleReset` and constructs the two settled buses. The board owns the
master timestamp. `TransitionsToNextAction` chooses the next CPU strobe or PPU
dot and checks for unsettled AD while ALE is held. In `AdvanceClockBy`, the CPU
samples NMI before any publication on that timestamp. CPU closure and PPU
sampling see the old bus samples. CPU strobes then settle the CPU port before
raster and PPU memory publication. Finally the shared reset can change at a
CPU boundary. The board completes natural writes first and cancels any
remaining windows on assertion. The chips apply the same reset change and
the board republishes their interfaces. [Motherboard](../../src/SDNES.Core/Hardware/Motherboard.cs) ·
[ConsoleReset](../../src/SDNES.Core/Hardware/ConsoleReset.cs) ·
[Same-edge contract](../Architecture/ExecutionBaseline.md#what-the-same-edge-rules-protect)

**Evidence and disposition.** `ResetReleaseEstablishesTheSelectedCpuAndPpuClockRelationship`
covers startup offsets 0, 2, 4 and 6. The warm-reset `STA $00` case shows
that the closing byte reaches WRAM. The scripted board case independently
checks unfinished CIRAM cancellation. `AdvanceClockBy` can advance several
master transitions as far as the next scheduled action. Owner review
should confirm the same-timestamp order and the scoped deterministic reset
baseline. [VAL-003/008](../Validation/ValidationStrategy.md) ·
[Reference board tests](../../tests/SDNES.Core.Tests/Hardware/ReferenceBoardTests.cs) ·
[Motherboard tests](../../tests/SDNES.Core.Tests/Hardware/MotherboardTests.cs)

### Data buses, WRAM and CIRAM

**Source trace.** `SettleCpuMemoryPins` folds the U3 selects into an M2-gated
address range. A WRAM write opens a window at the mirrored physical index.
At deselection or a change to read, `CloseRamWrite` consumes that index and
checks the previous `KnownMask` before storing the previous byte. The board
publishes and resolves the new drivers afterward. A CIRAM write closes by the
same rule before a new PPU low address can replace the old AD sample. `Ram`
owns the storage and pending index. `DataBus8` owns pending driver values,
the settled byte and masks, and CPU retention. Setters leave the settled
sample intact until `Resolve`. The board qualifies low dominance from the
selected drivers. The bus applies it only on the specified conflicting bits.
`RetainCompletedTransfer` refreshes known driven bits at CPU closure.
[Motherboard](../../src/SDNES.Core/Hardware/Motherboard.cs) ·
[Ram](../../src/SDNES.Core/Hardware/Ram.cs) ·
[DataBus8](../../src/SDNES.Core/Hardware/DataBus8.cs) ·
[SRAM contract](../Architecture/ExecutionBaseline.md#sram-follows-pins)

**Evidence and disposition.** The tests check a `$96` store from the old
sample, one store per window, unknown-data failure without a store, reset
cancellation, and `$E5` to `$55` per-bit retention. The nullable full-byte
drives and the fixture-only injected mask aggregate have distinct purposes.
`SignalId` identifies a bus in fault output and fixture evidence. Keep the
identifier consistent with that evidence. The owner decision is whether the
two settled buses and board-owned closure make the digital contract clear.
[VAL-SRAM-001–004 and VAL-BUS-001](../Validation/ValidationStrategy.md) ·
[Memory tests](../../tests/SDNES.Core.Tests/Hardware/MemoryAccessTests.cs) ·
[Bus tests](../../tests/SDNES.Core.Tests/Hardware/DataBus8Tests.cs)

### CPU instruction core

**Source trace.** `CpuCore` owns registers, opcode/mode state, effective
address and the prepared bus cycle. Follow an absolute-X load from
`LatchAbsoluteAddressHigh` through `PrepareIndexedAccess`. The low-byte adder
publishes a tentative address with the old page and the core retains the
corrected address separately. `CompleteTentativeIndexedRead` chooses the
corrected read when required or consumes the coincident byte. The tentative
access can reach and affect a PPU register. For a read-modify-write, follow
`CompleteMemoryOperandRead` to `WriteOriginalOperand` and the subsequent
result write. Interrupt recognition and vector selection are separate from
stack and bus-cycle sequencing. Names distinguish preparing, latching and
completing, and the page-carry comment explains the extra access.
[CPU core](../../src/SDNES.Core/Hardware/Cpu/CpuCore.cs) ·
[Bus cycles](../../src/SDNES.Core/Hardware/Cpu/CpuCore.BusCycles.cs) ·
[Interrupts](../../src/SDNES.Core/Hardware/Cpu/CpuCore.Interrupts.cs) ·
[CPU contract](../Hardware/CpuCorePlan.md)

**Evidence and disposition.** The pinned vectors exercise 2,560,000 CPU
cases. Directed cases show the tentative read reaching `$2002` and clearing
the write toggle, a dummy read on a store with no carry, and IRQ polling on
branch paths. The partial files correspond to separate operations in the
single CPU state machine. Owner review should trace the tentative access and
an interrupt entry before accepting the cycle organization. Undocumented
operations remain bounded by their documented digital model and fixtures.
[VAL-004](../Validation/ValidationStrategy.md) ·
[CPU cycle tests](../../tests/SDNES.Core.Tests/Hardware/Cpu/CpuBusCycleTests.cs) ·
[Interrupt tests](../../tests/SDNES.Core.Tests/Hardware/Cpu/CpuInterruptAndUndocumentedTests.cs) ·
[Reference board tests](../../tests/SDNES.Core.Tests/Hardware/ReferenceBoardTests.cs)

### RP2A03G bus interface and DMA

**Source trace.** `Rp2A03G` owns M2 phase, external address and direction,
GET/PUT, DMA arbitration and the internal retained byte. Cycle closure
consumes the old sample and returns whether the board should retain an
external transfer. An ordinary or held `$4015` read acknowledges the APU and
uses the internal retained bit 5. The DMA paths can still complete external
traffic while sharing that internal read. `SelectCpuBusOwner` leaves writes
unheld, then considers DMC halt/dummy/fetch and OAM GET/PUT. An OAM GET saves
a buffered byte. The matching PUT publishes `$2004`, consumes the byte and
advances the offset. A DMC fetch can take a GET and leave OAM to retry its
offset. `InternalReadAddress` combines the held CPU high bits and DMA low
bits on DMA reads, explaining controller and `$4015` overlap.
[CPU interface](../../src/SDNES.Core/Hardware/Cpu/Rp2A03G.cs) ·
[DMA](../../src/SDNES.Core/Hardware/Cpu/Rp2A03G.Dma.cs) ·
[RP2A03 contract](../Hardware/Rp2A03Plan.md)

**Evidence and disposition.** The `$4015` test holds an outside drive across
cycle close and then releases it to check the prior external retention. DMA
tests cover DMC insertion, controller-address overlap, the held APU read,
and reset during an OAM PUT. `ServiceCoreRead(..., held: true)` services
the read and its side effects without completing core progress.
`TryPublishCpuStrobe` also signals an M2 settle point when there is no write
byte. The owner should confirm the split between servicing a held read,
advancing the CPU, and refreshing external retention. [VAL-005](../Validation/ValidationStrategy.md) ·
[RP2A03G tests](../../tests/SDNES.Core.Tests/Hardware/Cpu/Rp2A03GTests.cs) ·
[DMA tests](../../tests/SDNES.Core.Tests/Hardware/Cpu/DmaTests.cs)

### RP2C02G CPU port, raster and memory bus

**Source trace.** `Rp2C02G` owns CPU register state, the I/O latch, VRAM read
buffer, scroll registers `v` and `t`, raster, OAM, palette and rendering
pipelines. At a `$2002` select, `SettleCpuPort` samples status, clears vblank
and the write toggle, and can suppress an imminent vblank set. `AdvanceDot`
latches the pending sprite result and returns updated sprite bits for a held
read. The board resolves that byte before publishing PPU memory. For a
rendering `$2007` read, follow the selected read closing, the port restart,
`PublishMemoryPhase`, and `SettlePpuMemoryPins`. A newly asserted read can
drive from the old low address before ALE captures AD once at that dot. An
ALE-only phase can follow settled AD while transparent. The following data
phase is sampled before the raster publishes its new drives. For sprites,
follow evaluation into secondary OAM, pattern returns into the output units,
then sprite selection and the pending sprite-zero comparison. Independent
strobes and retained latches expose ordering that a single address-only
operation would hide. [Raster](../../src/SDNES.Core/Hardware/Ppu/Rp2C02G.cs) ·
[CPU port](../../src/SDNES.Core/Hardware/Ppu/Rp2C02G.CpuPort.cs) ·
[Memory port](../../src/SDNES.Core/Hardware/Ppu/Rp2C02G.MemoryPort.cs) ·
[Background](../../src/SDNES.Core/Hardware/Ppu/Rp2C02G.Background.cs) ·
[Sprites](../../src/SDNES.Core/Hardware/Ppu/Rp2C02G.Sprites.cs) ·
[PPU contract](../Hardware/PpuPlan.md)

**Evidence and disposition.** Directed cases exercise vblank suppression,
held sprite status, transparent ALE, and rendering `$2007` overlap. The
`rendering-read` differential covers all four startup offsets. Names such
as `v`, `t`, ALE and AD preserve correspondence with the hardware references.
`ppuMemoryReadWasActive` denotes prior memory-port read activity during
settlement. Owner review should confirm the selected settle order.
Exact coincident OAM strobes remain unqualified. D34 immediate row copy is an
inherited limitation. D43 uses the previously approved selected-secondary Y
convention. The tests assert that convention, and the physical transition
still needs independent evidence. [PPU timing tests](../../tests/SDNES.Core.Tests/Hardware/Ppu/PpuRegisterAndTimingTests.cs) ·
[Background tests](../../tests/SDNES.Core.Tests/Hardware/Ppu/PpuBackgroundTests.cs) ·
[Sprite tests](../../tests/SDNES.Core.Tests/Hardware/Ppu/PpuSpriteTests.cs) ·
[OAM qualification limits](../Validation/AccuracyCoinOamData.md#correction-scope-and-evidence) ·
[D43 evidence](../Validation/ValidationStrategy.md#first-sprite-load-after-resuming-rendering)

### APU and DMC output

**Source trace.** `AudioProcessingUnit` owns register decode and frame
sequencing. Follow `$4017` through `LatchRegisterWrite` and the parity-dependent
delay to `RestartFrameSequence`. The active mode can differ from the programmed
mode during that interval. At a coincident half-frame clock, the old length
control is applied before pending register writes. The frame clock inhibit
window prevents an overlapping restart from clocking units twice. `ApuStatusPort`
clears the CPU IRQ request when `$4015` is sampled and can leave the readable
flag until GET. Each channel owns its timer and output state. A pulse reload
advances its duty index, while length, envelope and sweep govern its digital
level. The DMC separates reader buffer and output shifter. Its request and
returned byte cross the CPU DMA boundary, while the timer advances DAC state.
[APU](../../src/SDNES.Core/Hardware/Apu/AudioProcessingUnit.cs) ·
[Status port](../../src/SDNES.Core/Hardware/Apu/ApuStatusPort.cs) ·
[Pulse](../../src/SDNES.Core/Hardware/Apu/PulseChannel.cs) ·
[DMC](../../src/SDNES.Core/Hardware/Apu/DeltaModulationChannel.cs) ·
[APU contract](../Hardware/ApuPlan.md)

**Evidence and disposition.** Directed cases cover both `$4017` write
parities, the shared half-frame window, readable status versus IRQ request,
pulse sweep and triangle DAC holding. DMC edge tests cover timer and direct
DAC writes, terminal fetch and rate reload. `ProgrammedFiveStepMode` and
`ActiveFiveStepMode` distinguish the requested mode from the mode used by
the sequencer. Owner review should confirm the delayed
effects and the digital DMC rate rule. The physical latch phase and analog
output are outside this qualification. [APU tests](../../tests/SDNES.Core.Tests/Hardware/Apu/AudioProcessingUnitTests.cs) ·
[DMC tests](../../tests/SDNES.Core.Tests/Hardware/Apu/DeltaModulationChannelTests.cs) ·
[Cross-boundary observations](../../tests/SDNES.Core.Tests/ObservationTests.cs)

### NROM cartridge

**Source trace.** The loader validates the supported image subset and creates
the ROM image. `NromBoard` maps PRG by its address mask and CHR by the pattern
index. The board uses PPU A13 to select CHR or CIRAM, then `MapNametableAddress`
selects CIRAM A10 from A10 or A11 according to mirroring. Selected PRG can
drive during a CPU write. The motherboard resolves contention and ROM storage
remains read-only. `ReadMappedProgramByte` follows a CPU address, while
`ReadProgramByte` reads a physical index for inspection. This distinction
keeps mirrored access and physical image reads understandable.
[Loader](../../src/SDNES.Core/Cartridges/CartridgeImageLoader.cs) ·
[NROM board](../../src/SDNES.Core/Hardware/NromBoard.cs) ·
[NROM wiring contract](../Hardware/CartridgeScope.md#nrom-board-wiring)

**Evidence and disposition.** Directed cases cover all four PRG-size and
mirroring combinations and PRG contention without mutation. The local
fixtures cover equivalent iNES and NES 2.0 images and mapper-1 rejection.
Owner review should confirm direct NROM decoding and fixed mirroring as the
boundary for this revision. [NROM tests](../../tests/SDNES.Core.Tests/Hardware/NromBoardTests.cs) ·
[Local image tests](../../tests/SDNES.Core.Tests/Validation/LocalNromDemonstrations.cs)

### Standard controllers

**Source trace.** On `$4016`, the CPU publishes OUT0 on PUT. `SettleControllerPorts`
applies parallel load even between CPU strobes. The controller owns the
active-low shift register, loads while the strobe is held and shifts on
read-select release. The board inverts the serial input onto D0 and handles
the D0–D4 drive and disconnected-port behavior. [Motherboard](../../src/SDNES.Core/Hardware/Motherboard.cs) ·
[Controller](../../src/SDNES.Core/Hardware/StandardController.cs) ·
[Controller contract](../Hardware/CartridgeScope.md#standard-controllers)

**Evidence and disposition.** Directed cases cover held controller load,
contiguous select, and disconnected pads with retained upper bits.
`StandardController.ApplyPortLevels` detects read release while applying the
current parallel-load and read-select levels. Owner review
should confirm the polarity, clock rules and board-owned DMA overlap.
[Controller tests](../../tests/SDNES.Core.Tests/Hardware/ControllerTests.cs) ·
[DMA overlap tests](../../tests/SDNES.Core.Tests/Hardware/Cpu/DmaTests.cs)

### Machine and observation boundary

**Source trace.** `NesMachine` owns control admission, session, queued input
and reset, and the execution loop. The motherboard owns hardware state. At
a settled action the observation code publishes digital pixels at PPU dot
boundaries and DAC changes at CPU boundaries. Physical inspection reads
arrays through the owning device. Presentation and host pacing sit beyond
these observations. This is the supporting boundary for traceability and
determinism under VAL-009. [Machine](../../src/SDNES.Core/NesMachine.cs) ·
[Observation](../../src/SDNES.Core/NesMachine.Observation.cs) ·
[Machine API](../Architecture/MachineApi.md)

**Evidence and disposition.** Machine and observation tests exercise
session/reset boundaries, physical inspection and samples at retained bus
boundaries. The independent A/V replay and directed coverage support the
digital observation boundary. Practical audio, physical presentation and
input responsiveness remain separate [desktop review items](#remaining-presentation-audio-and-usability-limits).
[Machine tests](../../tests/SDNES.Core.Tests/NesMachineTests.cs) ·
[Observation tests](../../tests/SDNES.Core.Tests/ObservationTests.cs)

### Owner decisions to record

| Decision | Disposition in this review |
| --- | --- |
| Record component source acceptance | Open for each hardware component above. Use the representative trace and its corresponding functional evidence. |
| Review the naming refinements | The six review findings are addressed by the [naming follow-up](#val-012-naming-follow-up). |
| Choose whether to seek additional hardware evidence | Carry forward the inherited OAM coincidence, D34 row-copy and D43 pre-render limits, plus the documented boundaries of the digital reset, NROM and APU models. |
| Record desktop hands-on disposition | Review display cadence, audible delivery, and controls on the target setup. |
| Decide on a release | Separate owner decision. |

### VAL-012 naming follow-up

| Name at `fd72548` | Name after the follow-up | Role |
| --- | --- | --- |
| `Motherboard.StepClockEdge` | `Motherboard.AdvanceClockBy` | Advance by a supplied count of master transitions up to the next scheduled action. |
| `Rp2A03G.CompleteCoreRead` | `Rp2A03G.ServiceCoreRead` | Sample the read and apply its side effects even when the core is held. |
| `Rp2A03G.PublishCpuBusStrobe` | `Rp2A03G.TryPublishCpuStrobe` | Request settlement only when a CPU strobe is due. A strobe can leave the data bus released. |
| `ppuReadWasActive` | `ppuMemoryReadWasActive` | Remember the prior memory-port read strobe for ALE overlap. |
| `AudioProcessingUnit.FiveStepMode` | `AudioProcessingUnit.ActiveFiveStepMode` | Expose the active sequencer mode alongside the programmed mode. |
| `StandardController.Update` | `StandardController.ApplyPortLevels` | Apply parallel load and read selection, including the read-release shift. |

Differential output retains its original record field names so the canonical
and Turbo transcript digests remain directly comparable. The JIT timeline
reader recognizes the motherboard method under both names for archived and
current traces.

The production diff reduces to the six identifier changes and three comments.
The fixture-enabled Release suite passed 394 tests with zero skips. Native
AccuracyCoin returned 147/147 with zero skips and the same result-page hash.
The independently built canonical and Turbo probes matched all 588
checkpoints, and the video and WAV output matched at startup offsets 0, 2,
4 and 6. [Qualification procedures](#reproducing-qualification)

One warmed headless run per workload measured 86.18 million transitions/s
on the bare board, 68.18 million with controller polling, and 61.73 million
with A/V readers. The A/V run delivered 537 frames and 429,105 PCM samples
with zero drops. These runs exercised the updated benchmark and its call
sites. The repeated baseline measurements remain in the performance section.

The Windows local NROM opening averaged 40.50 million transitions/s over
5.063 s. After 12 simulated seconds of warmup, the 60.030 s sustained window
averaged 42.955 million transitions/s. It recorded one frame omission and
zero video transport drops, skipped PCM, queue overruns and SDL input
shortfalls. All 80 synthetic keyboard events reached an updated draw list
with 9.20 ms median and 16.05 ms p95 latency. The Windows desktop control
smokes passed and the WAV smoke wrote 120,138 bytes.

The authored WSLg opening averaged 39.46 million transitions/s over 5.034 s.
The 60.018 s window after the same warmup averaged 42.955 million
transitions/s. It had zero video transport drops, omissions, skipped PCM,
queue overruns or SDL input shortfalls. It submitted 2,880,956 PCM samples.
