# SD-NES-Turbo charter

Turbo advances the same qualified North American NTSC NES behavior as canonical
SD-NES through simpler software representations. Prioritize qualified behavior,
source clarity, meaningful abstraction, reliable native-paced gameplay and
additional efficiency where the implementation stays simple. Use conventional
C# and .NET 10 with explicit system, CPU, PPU, APU, DMA, memory, cartridge and
controller responsibilities. The MIT license and inherited attribution apply.

The derivation and differential reference are published SD-NES `main` at
`cc27e0fec5a5e0d4b9e9314719190b3c05817fc8`, including the OAMDATA fix at
`20a17e7e3041ef7eb5c6c52b48eddf1172700741`. GitHub confirmed the branch
tip when Turbo was established. Canonical SD-NES is an independent development
reference. Turbo operates without a canonical checkout at runtime.

## Requirements delta

| Disposition | Requirement | Verification |
| --- | --- | --- |
| Inherited | TUR-001. Preserve NES-CPU-07, RP2A03G, RP2C02G-0, NROM-128/256 and fixed mirroring, standard controllers, deterministic cold power and warm reset, and all four startup alignments. Carry forward the documented omissions and uncertainties. | VAL-003–008 and the independent fixture matrix in the [validation strategy](../Validation/ValidationStrategy.md). |
| Inherited | TUR-002. Preserve qualified CPU, PPU, APU, DMA, memory and controller behavior, open bus and contention consequences, interrupts, and functional digital audio and pixels. Keep the C# implementation deterministic, readable and independently executable. | VAL-002–009, CPU vectors, native AccuracyCoin, and VAL-012 source review. |
| Behavioral | TUR-003. Preserve timestamps and same-transition order for externally meaningful interactions. Logical time retains the master-transition coordinate. The original clock dividers, chip packages, shared signal objects and pin publication may be abstracted. | Four-alignment differential comparison and directed tests at affected boundaries. |
| Behavioral | TUR-004. Preserve gameplay, headless execution, run and pause, power and reset, speed and palette selection, input, video, audio, WAV capture and meaningful stepping. | VAL-010 gameplay, CLI and A/V tests and desktop smoke. |
| Retired | TUR-005. Retire the workbench, logic analyzer, oscilloscope, signal catalog, pin inspection, dynamic diagnostic attachment, triggered/pre-trigger capture, interactive chip inspection, historical diagnostic snapshots and master-edge single-stepping. Keep ordinary error reporting. | Inspect production dependencies after each retirement. Classify inherited structural tests and preserve the associated behavioral checks. |
| New | TUR-006. Compare independently executed builds with identical cartridge, alignment, power, reset, input and duration. Use timed semantic observations, checkpoint digests, and replay through the first divergent observation. | Reproducible differential tooling and targeted mismatch checks. |
| New | TUR-007. Measure equivalent CPU cycles, PPU dots and master transitions per wall second, percent of NTSC speed, frames, simulated/wall time, CPU, allocations, GC and A/V completeness. Measure uncapped and paced play. Aim for sustained real-time NTSC gameplay. | Interleaved Release runs using matched headless and graphical workloads. |
| Owner review | TUR-008. Record provisional design decisions and distinguish passed tests from source acceptance and release approval. | Owner records component acceptance and publication decisions separately. |

See the inherited [charter](Charter.md), [decisions](../Planning/Decisions.md),
[requirements traceability](../Validation/RequirementsTraceability.csv) and
[execution baseline](../Architecture/ExecutionBaseline.md) for the original
contracts. Agreement with canonical SD-NES establishes equivalence only over
the observations and workloads tested.

The [Turbo baseline](../Validation/TurboBaseline.md) records the local
qualification, independent replay procedure, and initial performance.

## Work order

1. Reproduce the qualification and performance baseline. Set up independent
   replay with timestamped CPU transactions, PPU memory activity, DMA, reset,
   interrupts, controller effects, digital pixels and DAC levels.
2. Remove the retired desktop and CLI diagnostic surfaces and the production
   infrastructure they require. Preserve A/V readers and ordinary faults.
3. Start with redundant motherboard settling. Prior profiling identifies PPU
   memory settling and the per-transition machine wrapper as major costs.
   Preserve transparent PPU address capture, SRAM closure, CPU-port side
   effects and reset ordering. Then investigate direct decoding and indexed
   memory access. [Profile and prior trials](../Performance/PostD44Performance.md)
4. Investigate fixed-phase scheduling after both ports have explicit timing
   contracts. A CPU cycle spans 24 master transitions and a PPU dot spans 8.
   CPU closure, M2 rise, write-data drive and NMI sampling retain their
   sub-cycle positions, including when a PPU strobe shares the timestamp.
5. Investigate semantic bus transactions and simplifications to CPU, PPU,
   APU and DMA in independently validated packages. Measure production
   playback, pacing and output completeness as execution changes.

Each execution package records the old and new representation, timing
contract, directed and broader validation, paired measurements, and source and
diagnostic effects. Keep each validated change as its own local commit.
Continue eligible work while decisions are pending.

## Owner review queue

See the [consolidated Turbo owner review](TurboArchitecture.md#owner-review)
for component source acceptance, outstanding timing evidence and hands-on
desktop review.

## Abstraction record

### Frontend instruments

Turbo removed the desktop workbench, waveform and logic analyzer, their
presentation adapters, and the CLI signal-catalog, trigger, export, and
fault-inspection commands. The game keeps power, reset, pause, CPU-cycle
and PPU-dot steps, speed and palette controls, controllers, audio, video,
WAV recording and performance statistics. The CLI keeps exact-duration
scripts, ordinary error reports, machine status and read-only memory access
for qualification.

The 20 retired test cases exercised digital display formatting, waveform
layout, hardware explorer views, logic analyzer presentation, the graphical
memory page and trace CSV formatting. The four-alignment CLI replay still
checks exact timing, warm reset input, state, and memory reads. Core behavior
tests, fault timing, fixture checks and frontend A/V tests remain. The full
Release suite passed 376 cases with zero skips. The game window generated
34–35 frames over each measured workload and exercised live PCM and WAV
recording. The median game rate was 12.65 million transitions/s and WAV
10.16 million in this run. The short trials included competing test work
and varied widely, so they establish a smoke result only. Core execution
and core observation code are unchanged in this package.

### CPU address decode

The motherboard now selects WRAM, the mirrored PPU registers and NROM PRG
directly where it settles the CPU memory port. The dedicated U3 decoder object
and its stored wiring references are gone. Selection still requires valid,
driven M2. PRG remains selected for writes, preserving bus contention and
retained values. Memory, port and controller settlement keep their relative
order.

The truth-table test exercises the motherboard's actual selection path. All
376 applicable Release cases passed with zero skips. All eight differential
runs and the inherited video, WAV, trace and snapshot
transcript matched the published reference. A disposable, deliberately broken
decode reported its first difference at master transition 369, when the CPU
selected the PPU port for its first write to `$2000`.
The complete native AccuracyCoin run remained at 147/147 with zero skips and
the reference result-page digest.

Three interleaved Release pairs measured 48 million transitions per headless
run and approximately 48 million per desktop run. The board median rose from
19.53 to 20.34 million transitions/s (+4.2%). Headless rose from 16.60 to 16.99
million/s (+2.3%), with one unusually slow control. The desktop median moved
from 14.04 to 13.71 million/s (−2.3%) with overlapping samples. Retain the
decoder for simpler ownership and the repeatable bare-board improvement.

### Indexed NROM access

The cartridge board now drives PRG and CHR directly from the immutable
loaded image. This removes two ROM-chip objects and two copies of the ROM
contents for each power session. The board still drives PRG on selected
writes and pulls data from CHR only during its read strobe. NROM-128 address
mirroring, CIRAM routing, bus release and contention keep their prior
behavior and phase ordering.

The generic mask-ROM pin test was replaced by a motherboard test for
immutable PRG data, mirroring, full drive and release. Existing NROM cases
still cover all four width and mirroring combinations, CHR read-strobe
release, cartridge write contention and image parsing. Both differential
workloads matched at all four alignments, as did the inherited video and WAV
transcript. All 376 applicable Release cases passed with zero skips. The
native AccuracyCoin menu reported 147/147 with zero skips and its reference
result-page digest.

Three 48-million-transition interleaved Release pairs moved board throughput
from 20.31 to 20.20 million/s (−0.5%), headless from 16.99 to 16.56 million/s
(−2.5%), and desktop from 14.06 to 13.86 million/s (−1.4%). The samples
overlap in all three workloads. The change reduces representation and
duplicate storage. No throughput gain is established.

### PPU memory settling

The motherboard settles PPU memory at raster-dot and CPU-cycle boundaries,
where the PPU publishes its memory strobes. It still settles between those
boundaries while ALE holds the low-address latch transparent. This retains
sub-dot sampling, read/write closure, ALE and read overlap, and CPU port
access ordering. When ALE is low between strobe boundaries, the selected
NROM or CIRAM driver holds the settled value.

All 376 applicable Release cases, including the four held-address-phase
fault cases, passed. The eight independent differential runs and the
inherited video, WAV, trace and snapshot transcript matched. The native menu
reported 147/147 with zero skips and the reference result-page digest.

| Workload | Before | After | Change |
| --- | ---: | ---: | ---: |
| Bare board | 20.22M | 21.81M | +7.8% |
| Headless | 16.95M | 18.22M | +7.5% |
| Desktop live | 13.65M | 15.70M | +15.0% |
| Desktop WAV | 11.82M | 12.74M | +7.7% |

Rates are median master transitions/s over three interleaved 48-million
transition trials. The desktop generated 67–68 measured frames per trial
and submitted PCM or completed WAV output. Presentation omitted up to five
of those display frames with live audio and two with WAV. To reproduce a
pair, build each revision as in the baseline and pass both `-BuildPath` and
`-ReferenceBuildPath` to `docs/Performance/Run-Benchmarks.ps1`.

### CPU memory settling

CPU memory selection, port sampling and bus resolution now follow the
existing CPU strobes at phases 0, 9 and 12. A held OUT0 still lets the
controller parallel inputs reload on the exact transition when their
buttons change. Between strobes, PPU I/O latch retention still uses the
absolute transition count. Live PPU status updates and reset retain their
existing order and their immediate bus settlement.

The controller test now checks input changes for both ports on phase 1
during the held parallel load. All 376 applicable Release cases passed with
zero skips. The eight normalized differential runs and the four-alignment
inherited replay matched the reference.
The complete native menu matched 147/147 with zero skips and the reference
result-page digest.

| Workload | Before | After | Change |
| --- | ---: | ---: | ---: |
| Bare board | 21.33M | 33.66M | +57.8% |
| Headless | 18.41M | 25.09M | +36.3% |
| Desktop live | 15.72M | 19.36M | +23.1% |

The table reports median transitions/s over three interleaved 48-million
transition trials. Desktop produced 67–68 measured frames and submitted
PCM. Its presentation layer omitted 13–16 of those frames as execution
got faster. This is about 45% of native throughput and still below the
real-time gameplay target.

### Fixed-phase scheduling

The machine now advances by an elapsed transition count to the next CPU
strobe, PPU dot, input, requested stop, or pacing limit. The CPU phase
counter uses strobes at 0, 9, 12 and 17. The PPU tracks the next dot from
reset offset and then its eight-transition phase. The oscillator no longer
drives these dividers. Its legacy observation level is derived from elapsed
time. The board retains its order of sampling old data, publishing CPU
strobes, advancing the raster, settling memory and sampling reset. A pending
AD change while ALE is held forces a one-transition interval, preserving
transparent address capture. An exception reports the attempted strobe and
the prior logical transition even when the intervening time advanced
arithmetically.

All 377 applicable cases passed with zero skips, including a directed fault
after a quiet interval. Canonical replay used individual transitions and
Turbo replay used the new scheduler. All eight workload and alignment pairs
matched. The four accelerated video and WAV digests and the inherited
diagnostic replay matched independently. The inherited signal capture uses
individual transitions until it is retired.
The complete native menu matched 147/147 with zero skips and the reference
result-page digest.

| Workload | Before | After | Change |
| --- | ---: | ---: | ---: |
| Bare board | 30.16M | 51.48M | +70.7% |
| Headless | 25.20M | 42.73M | +69.6% |
| Desktop live | 19.45M | 33.46M | +72.0% |
| Desktop WAV | 15.88M | 31.73M | +99.8% |

These are median equivalent transitions/s over three interleaved trials.
The bare-board workload uses the scheduler after this change. Headless
reached 99.5% of native throughput and live desktop reached 77.9%. One
desktop trial with native pacing set reached 27.07 million/s and generated
69 frames, with 34 omitted by presentation. The next bottlenecks are runner
admission and delivery of individual pixels to the game window.

### Continuous runner

The initial continuous runner shared a lock acquisition and pacing calculation across
at most 192 transitions. It checks for waiting controls at every scheduled
action so input admission, pause and power changes retain their boundary.
The pacer bounds each batch by wall time already elapsed.

All 377 applicable Release cases passed, including paced input, concurrent
control and bounded A/V reader tests. In three paired runs, median headless
runner throughput rose from 39.73 to 43.50 million transitions/s and the
desktop median rose from 30.97 to 32.60 million/s. Desktop results overlapped
and the individual-pixel channel still lost output under load. The headless
runner used less than 0.01 managed bytes per transition with zero collections.

### Complete-frame desktop delivery

The desktop receives complete immutable frames of palette and emphasis
values. The core still emits individually timestamped pixels for validation
and headless readers when requested. The new frame test compares all 61,440
pixels and both time boundaries against that stream. All 378 applicable
Release cases passed with zero skips. The game defaults to native NTSC pacing
and also offers half speed, quarter speed and uncapped execution.

Over three paired 96-million-transition draws, live desktop allocation fell
from 4.89 to 0.22 bytes per transition and collections from 21–23 to five
per generation. Live throughput medians were 39.08 and 36.04 million
transitions/s with overlapping samples. WAV throughput medians were 35.79
and 32.95 million/s. Complete-frame buffering had zero transport drops in
all candidate trials. Display omissions fell from 63–67 to 13–19 in live
trials and from 67–69 to 11–15 with WAV.

One native-target run advanced 30.01 simulated seconds in 29.62 wall
seconds and generated 1,804 frames. The window handed 1,647 to its renderer
and skipped 157 while catching up. Video transport dropped zero frames.
The Windows device accepted 1,442,667 PCM samples including warmup and
reported one queue overrun. The simulation worker used 26.50 CPU seconds.
A separate short paced WAV run advanced at 42.13 million transitions/s,
recorded 435,128 bytes, and omitted 30 of 269 rendered frames from the
display. Audio and display completeness remain in the performance criteria.

### Core diagnostic retirement

The core now owns a scalar transition count. The master clock oscillator
object and its reconstructed level are gone. The runtime no longer exposes
catalog enumeration, dynamic trace attachment, trigger capture, historical
signal snapshots or partial-state fault inspection. The CLI keeps a
read-only memory view while operational, and ordinary faults retain the
attempted timestamp, last completed boundary, access and data masks.

Existing directed assertions use fixture-local readings and a single internal
callback fixed at test-machine construction. The independent differential
probe and deterministic A/V replay have no dependency on those readings.
Two remaining tests for retired rearming and capture mechanics were removed.
Their paced video-reader independence and undefined-access behavior remain
tested. All 376 applicable Release cases passed with zero skips. The eight
normalized runs and all four video and WAV digests matched.

Three paired 48-million-transition trials put the headless median at
47.22 million/s, up from 42.98 million/s, with zero collections. The live
desktop medians were 32.77 and 31.18 million/s with overlapping ranges.
No desktop throughput improvement is established by those short trials.
The full native menu reproduced 147/147 with zero skips and its reference
result-page digest.

### Held CPU read phase

Phase 12 publishes write data only on a write cycle. Turbo now skips the
phase-12 action on reads unless an input, PPU dot, or requested stop
coincides with it. The board evaluates the closing DMA data selection
only at cycle closure. External bus retention, DMA ownership and the
M2 and interrupt timing are unchanged at their observation boundaries.

All 376 applicable Release cases passed and all eight differential runs
matched. Three paired trials moved the median bare-board rate from 51.23
to 59.11 million transitions/s, headless from 46.79 to 49.28 million/s,
and desktop from 35.77 to 40.75 million/s. Desktop samples overlapped.
Headless retained zero collections.
The final native menu matched 147/147, zero skips and the original result
page. Independently built public video and WAV replays matched as well.

### Desktop status and keyboard qualification

The desktop updates controls when their state changes and refreshes the
audio status text separately from sample delivery. The high-frequency
refresh continues to service frames and audio. The simplified status
display retains fault reports and throughput.

Three interleaved 96-million-transition trials put the live uncapped
median at 40.81 million transitions/s (39.40–49.93M) and WAV at 45.06
million/s (35.06–49.08M). The corresponding control medians were 44.92M and
40.56M. Live managed allocation fell from 0.22 to 0.20 bytes per
transition and WAV allocation fell from 0.21 to 0.19. Both versions
collected five times per generation in those trials. Retain this package
for the simpler game status, slightly lower allocation and keyboard
qualification. Live throughput varies with the host.

| Native pacing target | Live audio | WAV recording |
| --- | ---: | ---: |
| Simulated / wall seconds | 30.05 / 29.70 | 8.94 / 8.61 |
| Equivalent master transitions/s | 43.46M | 44.62M |
| CPU cycles/s | 1.811M | 1.859M |
| PPU dots/s | 5.432M | 5.578M |
| Generated / presented frames/s | 60.80 / 52.15 | 62.49 / 53.90 |
| Worker utilization, one logical processor | 72.0% | 94.6% |
| Process utilization, one logical processor equivalent | 79.9% | 118.3% |
| Managed bytes per transition | 0.20 | 0.19 |
| Collections, each generation | 69 | 20 |

These rates describe the measurement window after warmup. This baseline's
pacer tried to recover its wall-clock schedule after startup and host delays. Both
trials had zero video transport drops. The live renderer omitted 257 of
1,806 frames and WAV omitted 74 of 538. The live audio device accepted about
1.44 million samples and reported three queue overruns. The WAV was read
back as 432,134 samples of mono 16-bit PCM at 48 kHz, including warmup.

A separate graphical smoke test routed a Right press and release through
the Avalonia game window. The running NROM program polled the NES controller
port and confirmed both states in WRAM. The commercial NROM fixture tests
qualified their deterministic video workflows separately.

To reproduce the paced and controller runs, build the desktop benchmark and
run its DLL with the arguments below. The last run uses a controller-polling
variant of the authored fixture.

```powershell
dotnet build docs/Performance/Desktop/Desktop.csproj -c Release --artifacts-path artifacts/turbo-qualification
$desktop = 'artifacts/turbo-qualification/bin/Desktop/release/Desktop.dll'
dotnet $desktop game 1288640000 42954545.4545
dotnet $desktop wav 384000000 42954545.4545
dotnet $desktop game 48000000 42954545.4545 controller
```

## Remaining architecture decisions

The [architecture review](TurboArchitecture.md) inventories remaining state,
timing and bus representations and explains why they were retained.

## Continuation from `e8a0979`

The continuation starts at `e8a0979fd53c5cdb2ebded595f3bada12d01bf3d`.
At that revision the production C# source totaled 5,417 core lines,
1,015 desktop lines, 746 presentation lines, and 187 CLI lines, counting
blank lines and comments and excluding generated files.

A fresh Release JIT sampled-thread profile advanced 192 million transitions
on the bare board. The motherboard step accounted for 87% of the selected
CPU-classified stacks, including 31% in PPU dot advancement, 11% in PPU
memory settlement, and 7% in CPU memory settlement. The desktop profile
generated 270 frames and submitted 217 in 4.17 wall seconds uncapped. Its
export attributed 95% of worker samples to the monitor slow path while
process accounting reported 4.03 worker CPU seconds. The desktop stack
attribution is too weak to rank worker functions.

### Direct WRAM and CIRAM access

The motherboard applies address mirroring and selects the RAM read driver.
WRAM and CIRAM own indexed bytes and one pending write address each. The
address follows the access while a write stays open. A natural close
consumes the prior settled bus byte and known mask before new drivers
resolve. Reset still cancels an unfinished write window. The PPU
address phase still settles the old address before capturing the new low
byte. Core source shrank from 5,417 to 5,409 lines.

Directed tests now exercise the motherboard for mirror selection, read
release, write closure, changing an address while the write stays open,
reset cancellation, and unknown closing data. All 378 fixture-enabled
Release cases passed with zero skips. Both independent differential
workloads matched at the four startup alignments, and the independently
built public video and WAV replays matched. Native AccuracyCoin was 147/147
with zero skips and the canonical result-page SHA-256.

Three interleaved Release JIT pairs used a 96-million-transition window
with `Run-Benchmarks.ps1`. Board median throughput moved from 64.77 to
66.37 million equivalent transitions/s. Headless moved from 55.63 to
54.60 million/s, with zero collections and 0.02 managed bytes per
transition. Uncapped desktop medians were 48.90 and 39.39 million/s.
Two desktop pairs were within 1% and one favored the control by 19%.
Ranges overlapped and memory settlement showed no consistent speedup
across workloads. The change removes pin wiring from the RAM model and
makes the bus ordering explicit at the motherboard.

### Scalar PPU memory addresses

The motherboard keeps the captured low address byte and the last published
PPU and CIRAM addresses as values. It captures the low byte at the existing
ALE boundary. When ALE overlaps a new read, memory first drives the data
from the previous low address. When the read is already active, capture
uses the settled data directly. The board still limits this overlap capture
to once per dot timestamp. Closing writes and undefined address faults keep
their earlier samples and timing. Core source fell to 5,393 lines in 49
files.

All 378 Release cases passed with the local fixtures. The transparency test
now exercises the motherboard and retains its held-address assertion. The
test assembly still observes semantic addresses and qualified bus masks.
Both normalized workloads and the public A/V replay matched the independent
reference at all four alignments. Native AccuracyCoin passed 147/147 with
zero skips and matched the canonical result page.

Three interleaved 96-million-transition trials moved the bare-board median
from 63.02 to 68.53 million equivalent transitions/s. Headless medians were
55.49 and 53.72 million/s, and uncapped desktop medians were 49.14 and
47.45 million/s. Headless and desktop ranges overlapped. This package removes
the latch object and its three address objects while preserving the byte and
the two published addresses.

### Multimedia investigation

A disposable .NET 10 probe restored `ppy.SDL3-CS` 2026.1002.1 from NuGet.
The package includes native assets for Windows, Linux, and macOS. On
Windows the packaged SDL runtime reported 3.5.0, opened its default WASAPI
playback stream, and drained 19,200 bytes of queued silence. The bindings
declare MIT and SDL uses the zlib license. This verifies local loading and
basic device streaming. The game window keeps Avalonia for its display
and desktop controls. Windows is the qualified packaging target.
[Binding](https://github.com/ppy/SDL3-CS) ·
[SDL license](https://github.com/libsdl-org/SDL/blob/main/LICENSE.txt) ·
[Audio device stream](https://wiki.libsdl.org/SDL3/SDL_OpenAudioDeviceStream)

### Native-paced desktop comparison workloads

The benchmark reports frames submitted to the game renderer, generated
frames, video transport drops, and application-level omissions. It also
records deltas for submitted PCM, dropped DAC records, skipped PCM, and
audio queue overruns. Physical presentation and audio underruns were
unmeasured.

At the native pacing target, the authored workload advanced 1,290,386,064
equivalent transitions in 29.70 wall seconds. It generated 1,806 frames,
submitted 1,571, omitted 235, and had two audio queue overruns. The local
Super Mario Bros. workload advanced 1,289,569,336 transitions in 29.69 wall
seconds. It generated 1,805 frames, submitted 1,613, and omitted 192.
It submitted 1,440,911 PCM samples in the measured window, with one queue
overrun and zero reported DAC drops and skipped PCM samples. Both workloads
had zero video transport drops. The authored controller smoke still
confirmed a Right press and release at the emulated port.

Use the existing desktop benchmark build command and pass
`game 1288640000 42954545.4545` for the authored run or append
`--rom <local NROM path>` for the local run. The latter queues Start
after one simulated second and holds Right+B from seconds three through
eight. Keep commercial assets outside tracked source. These are Windows
baselines for evaluating a multimedia change under the same workloads.

The first SDL3 audio candidate retained Avalonia for display and used a
48 kHz mono SDL device stream with a 55 ms queue target, a 150 ms limit,
and a playback-rate adjustment of up to 3%. One native-paced run per
workload showed 13 queue resets on the authored ROM and 11 on the local
ROM, compared with two and one in the earlier NAudio runs. The candidate
observed no empty SDL input queues at enqueue time. That sample point
cannot measure device underruns. Application-level frame omissions fell
to 118 and 125 in these runs. The baselines and candidate ran at different
times, so the frame counts do not establish a rendering improvement.
The authored controller smoke detected both the press and release. The
queue resets leave this SDL3 configuration unqualified for adoption.

### Bounded pacing and SDL3 live audio

Queue traces placed the first candidate's resets in the first four
seconds. A standalone WASAPI stream consumed 47,876 input samples per
wall second at a 1.0 rate ratio, 49,427 at 1.03, and 52,793 at 1.10.
Backend, timer-resolution and ratio experiments still showed startup
resets in the game process. The paced runner now gives up wall-clock
debt beyond 50 ms and continues with the next emulated transition.
This prevents startup compilation and other host stalls from delivering
long bursts of stale audio and frames.

SDL3 handles conversion, resampling and playback. The stream uses a
55 ms input queue target, a 150 ms limit and a rate correction of up to
3%. Live PCM is paused outside native NTSC pacing. Deterministic WAV
recording still follows simulated time at any speed. The benchmark records
SDL stream requests that ask for more input than the stream had queued.
SDL estimates these requests and can include resampler padding. Peak
occupancy measures SDL's input queue. Hardware underruns and physical
output latency remain unmeasured.
[SDL stream callback](https://wiki.libsdl.org/SDL3/SDL_AudioStreamCallback) ·
[SDL rate adjustment](https://wiki.libsdl.org/SDL3/SDL_SetAudioStreamFrequencyRatio)

The authored 1,804-frame run submitted 1,735 frames in 30.32 seconds
and reported 33 SDL stream shortfalls. The local 1,805-frame run submitted
1,737 frames in 31.66 seconds and reported 189 shortfalls. Both recorded
zero audio queue overruns, skipped stale PCM samples, video transport drops
and dropped DAC records. The highest sampled input queue occupancies were
2,911 and 2,937 samples, about 61 ms. The authored controller smoke
detected Right and its release, half-speed and uncapped live playback
submitted zero PCM, and the uncapped WAV trial continued writing samples.
Audio starvation under host load and physical presentation remain open.
The fixture-enabled Release suite passed 379 cases, including a new test
that holds the paced runner for 500 ms and checks how it resumes.
The normalized hardware traces and independently built public video and
WAV digests matched at every startup alignment. Native AccuracyCoin
matched all 147 results and the canonical result page.
The framework-dependent Windows x64 publish
included the SDL libraries and notices and started with a local NROM.

### Desktop frame allocation

A completed 256 × 240 frame uses a 122,880-byte pixel array. Desktop
playback usually holds only a few frames, so repeated allocation at
60 frames/s filled the default .NET large object heap and caused
frequent full collections. The desktop executable and its benchmark
set the large object heap threshold to 128 KiB.

Three interleaved pairs processed 858 million equivalent transitions
per local-ROM trial at the native pacing target. The 128 KiB threshold
changed generation 0/1/2 collections from 46/46/46 to 10/1/0 in each
pair. Median equivalent throughput moved from 41.27 to 41.45 million
transitions/s. Median frame omissions fell from 48 to 40, and stream
shortfalls fell from 105 to 94. Both settings reported zero queue
overruns. The higher threshold removes frequent generation-2 collections
on this workload. A final run using the generated runtime configuration
recorded 10/1/0 collections, 31 omissions, zero overruns and 118
shortfalls, illustrating the variability in audio delivery.
[Runtime configuration](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/garbage-collector#large-object-heap-threshold)

### Pacing recovery and frame delivery

Keeping 25 ms of catch-up time after a host stall raised the three
local-ROM stream shortfall counts from 86, 89 and 75 to 109, 115 and 92.
Median equivalent throughput moved from 40.77 to 40.47 million
transitions/s. The authored pair favored retaining time, with 46
shortfalls versus 133, and both policies had zero overruns in all trials.
The current runner discards the accumulated lag after crossing 50 ms.

The game display owns the reusable bitmap and palette conversion. The
benchmark now counts distinct submitted frames that Avalonia records
into its draw list. In four timer trials, the draw-list count was within
one of the submission count. The earlier stage, which keeps only the
newest complete frame available at each drain, accounted for 25–30
omissions per run of about 722 frames. Moving that drain to Avalonia's
animation callback raised omissions to 148–165 and was rejected. Both
policies reported zero transport drops. The draw-list count covers
Avalonia recording. Compositor and physical display cadence still
require separate measurements.
[Avalonia image contract](https://api-docs.avaloniaui.net/docs/T_Avalonia_Media_IImage) ·
[Avalonia animation callback](https://api-docs.avaloniaui.net/docs/M_Avalonia_Controls_TopLevel_RequestAnimationFrame)

### Controller port settlement

Each controller updates its shift register from the shared load and
its own read selection. The motherboard drives D0–D4 directly from
that state or from the disconnected port's pull level. The transfer
closing path still uses the prior drive during qualified DMA overlap.
This removes both read-buffer objects and two serial signal objects.
Validation derives the active-low serial reading from the shift
register when a test requests it.

All 379 fixture-enabled Release cases passed. The render and transfer
workloads and the independent public A/V replays matched the reference
at all four startup alignments. Native AccuracyCoin passed 147/147
with the canonical result page. The game window smoke confirmed a
Right press and release at the running ROM's controller port.

Three interleaved Release pairs used 96 million transitions. Bare-board
median throughput moved from 68.64 to 66.17 million equivalent
transitions/s, with overlapping ranges. The corresponding headless
machine and runner medians moved from 56.11 to 55.76 and from 53.87
to 53.81 million/s. A 30-second local-ROM pair omitted 61 and 51 frames
and reported 72 and 134 audio stream shortfalls. Both had zero
overruns and transport drops. The package simplifies controller
settlement and showed no consistent performance improvement.

### Full-screen gameplay

The Full screen button and F11 use Avalonia's full-screen state. Esc
or F11 restores the previous normal or maximized window. The game
keeps its uniform nearest-neighbor scaling and the controls return
when the machine faults.

Run the Windows desktop benchmark with
`game 185000000 42954545.4545 fullscreen` to exercise both shortcuts,
the toolbar button, window restoration and controller input. The
authored ROM read Right and its release while full screen. Avalonia
recorded all 248 submitted frames during the smoke test.

### SDL stream timing

The desktop benchmark reports SDL's estimated missing input samples
alongside the count of shortfall requests. The estimate includes SDL's
conversion and resampler allowance. It measures input demand at the
stream boundary. Audible gaps and device underruns require separate
measurement. [SDL stream callback](https://wiki.libsdl.org/SDL3/SDL_AudioStreamCallback)

A trial policy smoothed the frequency adjustment and allowed SDL to
consume queued PCM up to 6% slower. Three short local-ROM pairs changed
the median estimated shortfall from 35,788 to 21,170 samples, with one
pair favoring the existing policy. The authored pair favored the
existing policy. In two 30-second local-ROM pairs, the estimate moved
from 38,190 to 28,843 samples and from 19,174 to 31,556. Zero queue
overruns occurred in all pairs. The candidate raised peak sampled queue
occupancy from 3,209–3,246 to 3,836–4,040 samples in the sustained pairs.
The measurements did not justify adopting the wider pitch adjustment.

Run the Windows desktop benchmark with
`game 48000000 42954545.4545 audio-controls` to check native playback,
pause, muted half speed, return to native speed, warm reset and power-off.
The smoke test checks the SDL stream and live reader during these
transitions.

### Scalar CPU controller output

The CPU now exposes its three-bit controller output latch directly.
Writes still publish on the existing PUT boundary. The motherboard
uses bit zero for the controller load throughout the held interval.
The GET and PUT tests verify the full value and its retention through
warm reset. The differential harness now compares all three bits
against the independently built reference and drives all three high
in the transfer workload.

Both differential workloads and public video and WAV replays matched
at every startup alignment. The fixture-enabled Release suite passed
379 cases, and native AccuracyCoin matched the canonical 147/147
result page. Three interleaved Release pairs at 96 million transitions
moved median bare-board, manual machine and runner throughput from
65.90, 54.91 and 53.96 million transitions/s to 66.35, 55.22 and
53.57 million/s, respectively. The measured ranges overlapped.

### Linux x64 under WSLg

The framework-dependent Linux publish contains the SDL, Skia and HarfBuzz
native libraries and their notices. It launched with a local NROM on
Ubuntu 26.04.1 under WSLg with .NET 10.0.15. This installation already
had X11 and fontconfig. The test loaded `libice6`, `libsm6`, `libpulse0`,
and PulseAudio's missing dependencies from official Ubuntu packages
staged in the workspace. SDL used the PulseAudio backend and WSLg's
audio socket. [Avalonia Linux requirements](https://docs.avaloniaui.net/docs/platform-specific-guides/linux)

The audio controls and full-screen smoke tests passed on WSLg.
The full-screen check waits for the window manager to apply window
state changes. The same check also passed on Windows. Independent
Linux .NET runs matched the public video and WAV output at all four
startup alignments.

A 30.94-second local-ROM run advanced 1,289,241,576 transitions.
It generated and submitted 1,804 frames and Avalonia recorded 1,777
draw lists. The stream had zero queue overruns, 96 shortfall requests
and 35,073 estimated missing input samples. The benchmark reported
945 collections in each generation. A separate probe confirmed the
128 KiB heap threshold and generation-zero allocation of the frame-sized
array. The source of the full collections and physical A/V timing remain
unmeasured. Bare-metal Linux and macOS still need platform runs.

### X11 software framebuffer retention

EventPipe attributed all 246 full collections in an eight-second WSLg
run to `InducedNotForced`. Avalonia reports that its X11 software
renderer reallocates the window framebuffer when retention is off.
The application and desktop benchmark now enable
`X11PlatformOptions.UseRetainedFramebuffer`, which keeps one backing
buffer per window. The matched trace recorded zero full collections and
13 ms of GC suspension, down from 668 ms.
[Avalonia issue](https://github.com/AvaloniaUI/Avalonia/issues/22800) ·
[Framebuffer option](https://docs.avaloniaui.net/api/avalonia/x11platformoptions#useretainedframebuffer-property)

In a paired 30-second local-ROM trial, full collections fell from 934
to one. Process CPU time fell from 36.69 to 32.86 seconds. The control
and retained runs submitted all 1,803 and 1,805 generated frames,
respectively. Avalonia recorded 1,772 and 1,775 draw lists. Both runs
had zero audio queue overruns. SDL shortfall requests were 56 and 67,
respectively. Full-screen, keyboard input and audio transitions passed
with retention enabled.

To reproduce the GC measurement, launch the desktop benchmark with
`DOTNET_EnableEventPipe=1`,
`DOTNET_EventPipeConfig=Microsoft-Windows-DotNETRuntime:1:5` and
`DOTNET_EventPipeOutputPath` set to a writable trace path. Use the CSV
start and end timestamps with the `TraceReport` project to report
collection reasons and suspension time for that interval.
[EventPipe tracing](https://learn.microsoft.com/dotnet/core/diagnostics/eventpipe#trace-using-environment-variables)

### Runner batch size

The continuous runner can share a lock acquisition and pacing check
across 32 CPU cycles, up from eight. It checks for waiting controls
after each settled action and limits each paced batch to the elapsed
host schedule.

In three interleaved Release JIT pairs of 192 million transitions,
uncapped runner throughput rose from a median 54.83 to 56.98 million
equivalent transitions per second. Three native-paced Windows
local-ROM pairs moved median throughput from 40.37 to 41.07 million
transitions/s. Median estimated missing audio input fell from 31,378
to 21,470 samples. The authored pair moved from 41.56 to 39.95 million
transitions/s, with estimated missing input rising from 17,368 to
41,757 samples. These Windows trials had zero queue overruns.
All 379 fixture-enabled Release tests passed. AccuracyCoin matched the
canonical result page, and the normalized traces, video, and WAV output
matched at all four startup alignments.

### Live volume and mute

The game window controls volume through SDL's stream gain. Mute sets
gain to zero while keeping the selected level. Reopening the stream
after a console power cycle restores the setting from the window.
WAV recording takes its samples from the deterministic resampler.
[SDL stream gain](https://wiki.libsdl.org/SDL3/SDL_SetAudioStreamGain)

The `audio-controls` benchmark checks the SDL gain on Windows and
WSLg, including volume changes while muted, unmute and a power cycle.
The final 30.78-second Windows local-ROM run advanced 41.92 million
equivalent transitions per second. Avalonia recorded 1,740 draw lists
for 1,741 submitted frames out of 1,805 generated. SDL reported
104 shortfall requests and zero queue overruns.

### Audio and video drain order

Draining audio before the bitmap update failed to reduce SDL shortfalls
in the three native-paced local-ROM pairs. The median estimated missing
input rose from 33,795 to 35,572 samples, even though both variants
had zero overruns. The two authored pairs split directions. Local-ROM
PCM submission averaged 44,721–45,655 samples per wall second across
both orders. At a nominal 48 kHz device rate, even the player's 3%
slowdown would consume about 46,560 input samples per second. During
these runs emulation fell behind the playback clock. The test provides
no evidence for changing the drain order.

### Full CPU bus strobe trial

The trial settled the CPU cycle's address, direction, and controller
selection at its boundary. The phase-nine strobe raised M2 and the
phase-twelve strobe drove write data. Both still requested motherboard
settlement at those timestamps so RAM, cartridge and PPU-port timing
retained their established ordering. Reset still republished the full
bus after the reset-line transition.

All 379 fixture-enabled Release cases passed. The native AccuracyCoin
run matched the canonical 147/147 result page. Both normalized
differential workloads and the independently built public video and
WAV replays matched at all four startup alignments. The Windows and
Linux desktop publishes launched with a local ROM. The Windows
fullscreen and WSLg audio-control smoke tests also passed.

Three interleaved 96-million-transition Release pairs put the
bare-board median at 63.15 million equivalent transitions/s before
the split and 66.22 million/s after it. Manual machine and uncapped
runner medians moved from 56.10 to 55.39 and from 53.95 to 53.46
million/s, respectively. Each workload's observed ranges overlapped.
Windows gameplay was slower and had more estimated missing audio
input in five of six local-ROM pairs. The 30-second pair moved from
42.05 to 41.45 million transitions/s and from 26,521 to 48,702
estimated missing samples. The full split was rejected.

Moving only the M2 publication raised the Windows local-ROM median
from 40.41 to 40.63 million transitions/s. The corresponding
bare-board median fell from 69.44 to 65.21 million/s and the runner
median fell from 53.01 to 52.28 million/s. The M2-only trial passed the
fixture suite and independent comparisons. The measured system
tradeoff favored keeping the existing strobe implementation.

### Audio observation snapshots

Live playback and WAV recording walk each drained DAC batch as a
`ReadOnlySpan<AudioEvent>`. The reader snapshots the queue under its
lock and both consumers reuse that array. The existing read-only
list remains available. A span over a caller-supplied list uses a
snapshot of that list.

In three interleaved Windows local-ROM pairs of eight simulated seconds, median
managed allocation fell from 68.61 MB to 67.66 MB. The throughput
ranges overlapped. Both builds allocated about 112.74 MB in the
headless A/V workload, whose authored ROM produces few DAC changes.
All 380 fixture-enabled Release tests passed, including the new
test for retained snapshots and caller-supplied records. Fullscreen
input passed on Windows, and live audio controls passed on WSLg.
The Windows and Linux x64 packages launched with a local ROM.
Normalized traces, public video and WAV matched the reference at all
four startup alignments. AccuracyCoin matched the complete canonical
result page.

### Desktop gamepad input

The Avalonia window polls SDL's first mapped pad on the existing 8 ms
presentation timer. While looking for a device, it checks every 250 ms.
Keyboard and gamepad presses combine into one player 1 state, scheduled
through the existing input API. Disconnect releases the gamepad's buttons,
and losing window focus releases both sources. SDL handles USB and Bluetooth
device mapping. The native device handle stays in the desktop project.

The desktop benchmark's `gamepad` mode attaches an SDL virtual device
after the console starts. An authored NROM reads all eight mapped buttons
through the serial port. The smoke test also covers overlapping
keyboard input, reconnect, focus, and disconnect while a button is held.
It passed on Windows and Linux under WSLg. Physical USB and Bluetooth
devices remain to be checked.

Run the smoke test with other gamepads disconnected.

```powershell
dotnet run -c Release --project docs/Performance/Desktop -- game 185000000 42954545.4545 gamepad
```

All 380 fixture-enabled Release tests passed. Native AccuracyCoin matched
the canonical result page. Video and WAV replay digests matched at all
four startup alignments.

Three interleaved eight-second Windows trials with a local NROM and no
gamepad attached measured 39.57–39.86 million equivalent master
transitions/s before the change and 37.20–39.98 million/s after it.
Median managed allocation was 67.75 MB before and 67.71 MB after.
Both builds fell below native speed in these runs and delivered
audio shortfalls and display omissions with zero transport drops.
The trial spread leaves the effect of idle polling on throughput unresolved.

### Paced runner batch threshold

The runner waits until elapsed host time permits a useful batch. At
native pacing it waits for the full 768-transition batch, about 18 µs
of simulated time. At low speeds the threshold falls to the transitions
that fit in a millisecond, with a minimum of one transition. The runner
continues to split batches at scheduled inputs and check for waiting
controls after each settled action.

An instrumented Windows local-ROM comparison measured 5.28–7.67 million
pacing checks in the two eight-second control trials. At least 94% of
the checks led to a partial batch. The same comparison after the change
measured about 451,000 checks with zero partial batches. Runner CPU time
fell from an average of 8.14 to 7.70 seconds. Both builds still fell
below native speed in this comparison. The candidate gave up 0.70–0.80
seconds of elapsed host time at the existing 50 ms catch-up limit.

Two uninstrumented pairs ran for 30 simulated seconds each on Windows
at the native NTSC target. The authored fixture used the default
`game 1288640000 42954545.4545` workload, and the local NROM run added
`--rom <local NROM path>`.

| Workload and build | Equivalent transitions/s | Runner CPU seconds | Frames generated / submitted / recorded | SDL shortfalls / estimated missing samples |
| --- | ---: | ---: | ---: | ---: |
| Authored control | 42.53 million | 22.33 | 1,806 / 1,743 / 1,742 | 33 / 12,715 |
| Authored candidate | 42.38 million | 21.52 | 1,805 / 1,740 / 1,739 | 41 / 15,980 |
| Local NROM control | 41.14 million | 28.61 | 1,804 / 1,730 / 1,729 | 156 / 58,034 |
| Local NROM candidate | 41.55 million | 27.33 | 1,804 / 1,741 / 1,740 | 118 / 43,469 |

Runner CPU time fell in both pairs. Throughput, frame delivery and SDL
shortfalls moved in opposite directions across the two workloads.
Every run had zero video transport drops, DAC drops, skipped PCM or
audio queue overruns. All four allocated 247–253 MB and had one full
collection. Sustained native throughput and uninterrupted live audio
remain open.

The 381 fixture-enabled Release tests passed. The paced input replay
now checks both the reduced and full batch thresholds. Native
AccuracyCoin matched the canonical result page. The rendering and DMA
transfer traces and the video and WAV replays matched at all four
startup alignments. Windows gamepad and audio controls and WSLg gamepad
input passed their smoke tests.

### Video observation at dot boundaries

The machine counts raster dots and publishes pixels within the same
settled PPU dot check. The PPU selects a pixel while advancing a dot and
clears it if the same transition asserts reset. Frame start publication
still precedes pixel publication, and DAC changes are sampled independently
at CPU cycle closure.

In three interleaved headless pairs of 192 million transitions, median
uncapped runner throughput moved from 57.63 to 56.65 million transitions/s.
In the pixel and audio reader workload the median moved from 49.18 to
49.90 million/s. The ranges overlapped in both workloads.

Two interleaved eight-second Windows local-game pairs measured
40.22–40.24 million transitions/s before the change and 40.33–40.81
million/s after it. Display omissions were 21–23 before and 20–21
after. SDL shortfalls ranged from 64 to 68 before and 55 to 73 after.
All four runs had zero video and DAC transport drops and zero audio
queue overruns. The simpler publication path was retained. These
trials leave sustained native speed and continuous audio open.

All 381 fixture-enabled Release tests passed. The native AccuracyCoin
result page matched the canonical reference. Rendering and transfer
traces and public video and WAV digests matched at all four startup
alignments, including the scheduled warm reset in the A/V replay.

A separate scheduled-input trial removed a redundant queue lookup from
transitions with no input due. Its uncapped runner median moved from
56.28 to 56.34 million/s over three pairs. The trial was discarded.

### PCM mixing for held DAC levels

The resampler mixes the most recent DAC state once and reuses that PCM
value while the levels are held. When several changes precede a sample,
only the last one determines its value. A change after the last sample
still supplies the levels for the next batch and for playback recovery.

An isolated Release JIT probe generated 48,275,000 mono samples per
trial at 48 kHz, draining every 360,000 equivalent master transitions.
Each of three interleaved pairs per interval produced matching digests
of the exact float bits. Measurements are median elapsed times.

| Transitions between DAC changes | Control | Cached mix |
| ---: | ---: | ---: |
| 360,000 | 335 ms | 89 ms |
| 3,072 | 358 ms | 185 ms |
| 384 | 514 ms | 483 ms |

Two interleaved eight-second Windows local-game pairs measured
38.58–39.68 million equivalent transitions/s before the change and
38.38–38.78 million/s after it. Display omissions fell from 21–23 to
17–20, while SDL shortfalls rose from 84–111 to 119–125. Both builds
had zero video and DAC transport drops, skipped PCM, and audio queue
overruns. These runs establish no desktop playback improvement.

All 381 fixture-enabled Release tests passed. The batch-size test now
covers several DAC changes between samples and a drain that emits no
samples. Public video and WAV digests matched the canonical reference
at all four startup alignments. Audio control smoke tests passed on
Windows and Linux under WSLg.

### Integer video scaling

The game window starts in uniform fit mode. Its **Integer scaling**
checkbox uses the largest whole-number multiple of the 256×240 raster
that fits. The viewport computes that size and centers it in physical
display pixels, including at fractional DPI. Both modes keep the existing
square-pixel aspect ratio and nearest-neighbor sampling. Fit mode also
handles viewports smaller than 1×. Fullscreen and windowed play share the
window's selection.

The `integer-scaling` desktop smoke loads an authored NROM and checks
actual image bounds after toggling the option, resizing, entering
fullscreen and restoring the window. It checks that frames continue to
reach Avalonia and the running ROM still reads controller input.
It passed on Windows and Linux under WSLg, including an additional WSLg
run with 125% Avalonia scaling. The smoke also checks the geometry for a
viewport below 1×. All 381 fixture-enabled Release tests passed and both
x64 desktop packages built.

```powershell
dotnet run -c Release --project docs/Performance/Desktop -- game 185000000 42954545.4545 integer-scaling
```

### Input response and frame delivery timing

The desktop benchmark injects 80 alternating Z presses and releases
through Avalonia's game window. The authored NROM reads player 1's A bit
through the serial controller port and copies it to the PPU's red
emphasis bit. The benchmark waits for the last visible pixel of a
completed frame to reflect each change, and checks the admitted controller
sequence. It times the first matching submission and draw-list recording,
and also measures submission-to-draw delay and the intervals between
recorded game frames. The benchmark timestamps both stages using
callbacks from the desktop renderer.

This measures the routed key event through Avalonia draw-list recording.
Physical keyboard latency, compositor presentation, scanout and panel
response are outside this measurement.

At `f2fbbd8` the optional interval changed the shared timer for video,
audio and controls. At `fb4f099` it changed only the video timer. Run
the commands with interval arguments at those revisions to reproduce
the timer experiments.

```powershell
dotnet run -c Release --project docs/Performance/Desktop -- game 185000000 42954545.4545 input-latency 8
dotnet run -c Release --project docs/Performance/Desktop -- game 185000000 42954545.4545 input-latency 4
```

Three interleaved pairs on each desktop compared the refresh intervals.
The table gives ranges across the three runs in each configuration.

| Platform and refresh | Key to updated draw, median | Key to updated draw, p95 | Submission to draw, p95 |
| --- | ---: | ---: | ---: |
| Windows, 8 ms | 18.23–20.81 ms | 30.09–34.51 ms | 2.14–3.25 ms |
| Windows, 4 ms | 12.92–15.22 ms | 25.37–62.56 ms | 4.15–5.46 ms |
| WSLg, 8 ms | 18.30–22.15 ms | 31.15–32.93 ms | 15.05–15.12 ms |
| WSLg, 4 ms | 16.69–17.71 ms | 28.98–31.55 ms | 12.99–13.59 ms |

One Windows run at each interval had a longer stall. The slowest
measured input responses were 184.19 ms with the 8 ms interval and
75.89 ms with the 4 ms interval. The WSLg authored workload stayed
within 0.02% of the native transition rate across these six runs.

Three additional Windows local-NROM pairs each ran for eight simulated
seconds. The 4 ms interval reduced display omissions from 15–22 to 7–8
per trial. Median throughput fell from 39.64 to 39.00 million equivalent
transitions/s. Both intervals had a median of 98 SDL stream shortfalls.
The median estimated missing input rose from 27,668 to 34,149 samples
with the shorter interval. The 8 ms default was retained after this
combined video and audio test.

All 381 fixture-enabled Release tests passed. The fullscreen smoke
passed on Windows and the virtual gamepad smoke passed on WSLg.

### Independent video refresh

The desktop refreshes video on a 4 ms timer while audio, controls and
status updates run on the 8 ms timer. The video timer follows the
powered cartridge session so paused stepping can still display frames.
Each refresh submits the latest available frame and counts earlier
frames it omitted.

In three interleaved Windows local-NROM pairs of eight simulated
seconds, the median equivalent transition rate rose from 38.78 to
39.98 million/s. Median display omissions fell from 20 to 13, and
median estimated missing input fell from 37,813 to 24,195 samples.
Every trial had zero video and DAC transport drops, skipped PCM
and audio queue overruns.

In two paired input-latency runs per platform, key-to-draw medians
fell from 18.02–19.23 to 12.96–14.67 ms on Windows and from
19.06–24.76 to 18.34–18.83 ms on WSLg. The WSLg p95 values
overlapped, while both Windows p95 measurements were lower with
the split timer. These are draw-list measurements.

In separate 30-second local-ROM trials with the split timer, Windows
advanced 41.83 million transitions/s and WSLg advanced 42.29 million/s.
Both remained below the native target of 42.95 million/s.

| Platform | Frames generated / submitted / recorded | SDL shortfalls / estimated missing samples |
| --- | ---: | ---: |
| Windows | 1,805 / 1,757 / 1,756 | 108 / 33,802 |
| WSLg | 1,803 / 1,803 / 1,786 | 41 / 14,576 |

Both trials had zero transport drops and audio queue overruns.
Sustained native throughput and uninterrupted audio remain open.

All 381 fixture-enabled Release tests passed. Windows scaling and
virtual gamepad smoke tests passed. The audio controls smoke verified
that powering off stops the video timer and restarting reopens it on
Windows and WSLg.

### Frame-ready video delivery

The desktop waits asynchronously for its video reader to have data.
Publication wakes a waiting consumer and reader closure releases it.
The window yields at background priority before draining the reader
so pending input and drawing can run between batches. It submits the
latest queued frame and ignores work from retired cartridge sessions.
[Avalonia dispatcher scheduling](https://docs.avaloniaui.net/docs/app-development/threading)

```powershell
dotnet run -c Release --project docs/Performance/Desktop -- game 185000000 42954545.4545 input-latency
```

In three interleaved Windows local-NROM pairs of eight simulated
seconds, the 4 ms video timer omitted 12–14 frames per run. The
frame-ready build submitted and recorded every generated frame in all
three runs. Median throughput moved from 38.97 to 39.60 million
equivalent transitions/s. Median process CPU time rose from 9.81 to
10.05 seconds. Median estimated missing audio fell from 33,991 to
27,320 samples. All six trials had zero video and DAC transport drops,
skipped PCM and audio queue overruns.

Two interleaved input-latency pairs per platform measured shorter
key-to-draw times. Windows medians fell from 15.45–15.51 to
9.05–9.37 ms, and p95 fell from 29.08–30.75 to 16.09–16.90 ms.
WSLg medians fell from 17.55–17.86 to 15.60–15.66 ms, and p95 fell
from 30.49–30.51 to 25.16–25.41 ms. These samples end at draw-list
recording.

The 30-second local-ROM runs reached 41.83 million transitions/s on
Windows and 41.87 million/s on WSLg. Both fell below the native
42.95 million/s target and reported audio shortfalls.

| Platform | Frames generated / submitted / recorded | SDL shortfalls / estimated missing samples |
| --- | ---: | ---: |
| Windows | 1,804 / 1,803 / 1,802 | 106 / 33,945 |
| WSLg | 1,804 / 1,804 / 1,798 | 66 / 27,188 |

Both long trials had zero video and audio transport drops and zero
audio queue overruns. In two headless A/V pairs, throughput ranges
overlapped at 48.36–50.12 million transitions/s before the change and
47.52–50.79 million/s after it.

All 382 fixture-enabled Release tests passed. The new reader test
checks single and bulk publication, buffered reads after closure,
and waking an empty read on disposal. Canonical video and WAV
digests matched at all four startup alignments. Windows scaling
and virtual gamepad tests passed, and the power-cycle smoke verified
video reader retirement on Windows and WSLg.

### Player 1 keyboard bindings

The **Keyboard…** dialog captures keys for all eight NES buttons.
Opening it releases held keyboard input. Changes take effect when
saved, then a new game window loads them from the local
`SD-NES/keyboard.json` settings file. The editor rejects duplicates
and reserves Tab, Esc and F11 for navigation and shortcuts.
Cancel discards the draft. Restore defaults replaces it with the
original keys. Invalid saved mappings fall back to those defaults.

The desktop smoke injects routed key events and checks that the
authored NROM reads A from the remapped key. It also covers held-key
release, rejected assignments, cancellation, saved settings reload
and invalid-file recovery. It uses a temporary settings file.

```powershell
dotnet run -c Release --project docs/Performance/Desktop -- game 185000000 42954545.4545 keyboard-bindings
```

The keyboard smoke passed on Windows and Linux under WSLg. Windows
fullscreen and virtual gamepad tests passed. All 382 fixture-enabled
Release tests passed and both x64 desktop publishes built locally.

### Desktop preferences

Closing the window saves playback volume and mute, the chosen speed
preset, integer scaling, the normal window size and maximized state.
Closing from fullscreen saves the previous windowed state. On startup
the window establishes its saved normal bounds before maximizing so
that leaving maximized mode restores the correct size on WSLg.
Invalid numeric preferences fall back individually to their defaults.
Desktop, keyboard and palette settings share the same file replacement
helper and keep their existing separate settings files.

The `preferences` desktop smoke round-trips settings through a temporary
file, closes from fullscreen, restores maximized state and then returns
to the saved normal size. It also verifies invalid-field recovery. The
smoke passed on Windows and Linux under WSLg. All 382 fixture-enabled
Release tests passed, and both x64 desktop packages built locally.

```powershell
dotnet run -c Release --project docs/Performance/Desktop -- game 185000000 42954545.4545 preferences
```

### Live audio sample supply

The desktop takes one settled machine state per control refresh and
passes its timestamp to the live PCM drain. It still consumes buffered
DAC changes newer than that timestamp. Standalone callers can let the
playback reader obtain its own state.

Three interleaved Windows local-NROM pairs had median throughput of
38.77 million equivalent transitions/s before the change and
38.73 million/s after it. Median estimated missing audio was 35,765
and 37,698 samples, respectively, with overlapping ranges. Sharing
the snapshot did not establish a desktop audio gain.

Across all six Windows local-NROM trials, the stream received
39,982–43,745 PCM samples per wall second. At nominal 48 kHz output,
the slowest permitted playback ratio of 0.97 consumes 46,560 input
samples per second. Applying that rate over the measured windows
yields a nominal supply deficit of 24,702–63,415 samples. SDL
reported 32,213–73,524 estimated missing samples. Queue occupancy at
the window boundaries, the actual ratio and SDL's resampler allowance
affect the comparison. The sustained supply gap explains much of the
problem in these Windows trials.
[SDL playback ratio](https://wiki.libsdl.org/SDL3/SDL_SetAudioStreamFrequencyRatio)

The four lighter Windows trials supplied 44,802–46,146 samples/s and
reported 33–63 shortfall requests. A 20-second authored WSLg trial
supplied 46,958 samples/s, exceeding the nominal minimum, and
reported 24 requests for an estimated 11,495 missing samples. The
average supply rate alone cannot account for every shortfall.

All 383 fixture-enabled Release tests passed. The live PCM test
checks recovery and reader closure with either source of the settled
state. Canonical video and WAV digests matched at all four startup
alignments. The audio controls smoke passed on Windows and WSLg.

### Single-pass observation delivery

A Windows local-game profile surfaced reader removal in the worker's
publication path. The sampled trace put most of its worker stack
weight in monitor entry, so it could not reliably rank CPU work.
Source inspection showed a separate reader lock acquisition for
checking closure before taking the same lock to publish.

The reader now reports whether it accepted the record while holding
its queue lock. The machine visits subscribers once in their existing
order, removes closed readers and leaves the bounded queue behavior
unchanged. The same path handles DAC records, pixel events and
completed frames.

In three interleaved headless A/V pairs of 192 million equivalent
transitions, median throughput rose from 48.34 to 51.17 million/s.
Each trial produced 268 frames and 214,552 PCM samples with zero
video or audio drops.

In three interleaved Windows local-game pairs of eight simulated
seconds, median throughput rose from 38.76 to 39.19 million/s.
Median estimated missing audio fell from 35,886 to 32,926 samples.
All six trials had zero transport drops, skipped PCM and audio queue
overruns.

In a separate 30-second Windows local-game run, the candidate
advanced 42.05 million transitions/s, or 97.9% of native speed.
Avalonia recorded all 1,805 generated frames. SDL reported 83
shortfall requests and an estimated 26,635 missing input samples.

All 383 fixture-enabled Release tests passed in an isolated rerun.
An earlier concurrent validation run timed out in the wall-clock
pacing test before the deliberate stall. The render and transfer
traces and digital video and WAV digests matched the canonical
reference at all four startup alignments. Native AccuracyCoin
matched the canonical result page. Audio controls passed on Windows
and WSLg.

### Runner batch size sweep

The runner still offers each settled action to pending controls.
Changing the maximum batch only changes how often it releases the
execution lock and reevaluates the host clock. Paced batches are
limited to the elapsed transition budget.

Two experiments each used three interleaved 32-cycle control and
candidate pairs. Headless runs advanced 192 million transitions
uncapped. Windows runs advanced eight simulated seconds with a
local NROM at the native pacing target. The control medians
differ across the two experiments.

| Candidate | Uncapped headless, million transitions/s | Paced Windows, million transitions/s | Windows estimated missing SDL input |
| --- | ---: | ---: | ---: |
| 128 CPU cycles | 56.20 → 57.52 | 39.20 → 38.84 | 31,933 → 35,252 |
| 64 CPU cycles | 57.42 → 56.62 | 38.71 → 39.70 | 29,753 → 25,218 |

The combined candidate used 64 cycles at paced speeds and 128
uncapped. In two longer uncapped pairs of 384 million transitions,
throughput fell from 56.64 to 55.86 million/s and from 60.26 to
59.09 million/s. In the 30-second paced Windows pair it moved from
41.96 to 41.94 million/s. Runner CPU time fell from 27.48 to 26.00
seconds, while estimated missing audio rose from 28,885 to 33,524
samples. SDL reported 95 shortfall requests in each build, and each
build recorded every generated video frame.

The longer runs did not reproduce the short-run gains. The runner
keeps its 32-cycle limit in both modes.

### Sprite status at the PPU dot boundary

The board advances the raster and refreshes the sprite bits of a held
`$2002` read on the dot boundary. A newly selected read still samples
sprite status at the CPU port. The held status bits can change when
the PPU advances a dot, and reset clears the held port access.

Three interleaved bare-board pairs of 192 million transitions raised
median throughput from 67.89 to 72.57 million transitions/s. Two
384-million-transition pairs also improved, from 67.71 to 71.06
million/s and from 70.70 to 71.61 million/s.

In three short Windows local-NROM pairs, median throughput fell from
39.90 to 39.28 million/s and median estimated missing audio rose
from 25,223 to 32,608 samples. The paced results were more variable
than the bare-board results.

The 30-second Windows local-game pair improved from 41.75 to 42.31
million transitions/s. Runner CPU time fell from 26.38 to 25.33
seconds. SDL reports moved from 103 to 55 shortfall requests and
from 39,047 to 19,985 estimated missing input samples. Avalonia
recorded 1,804 and 1,805 of the 1,805 generated frames, respectively.
The candidate reached 98.5% of the native transition rate in this
pair. Full-rate playback and uninterrupted audio remain open.

All 383 fixture-enabled Release tests passed. Native AccuracyCoin
matched the complete canonical result page. The render and transfer
traces, digital video and WAV output matched at all four startup
alignments.

### PPU dot countdown trial

The trial used one countdown for both the startup delay and the
regular eight-transition dot period. A flag identified the first
offset dot so it could leave the raster at 0:0. The production
scheduler already limits each advance to the next dot or an earlier
hardware action.

In three short interleaved pairs, median bare-board throughput
moved from 72.88 to 70.51 million transitions/s. Median Windows
local-game throughput moved from 37.65 to 37.17 million/s, with
estimated missing audio rising from 46,818 to 55,515 samples.
The second trial assigned the boundary flags only once on each
action and used longer paired runs. Bare-board throughput moved
from 67.45 to 68.88 million/s in one pair and from 68.01 to 67.63
million/s in the other. The 30-second Windows pair moved from
41.13 to 41.10 million/s, with estimated missing audio rising from
59,054 to 61,455 samples. The countdown was discarded.

### Dot-only PPU sampling

The PPU clock returns from a quiet transition before preparing its
raster-copy sample or sampling the previous memory phase. The copy
value is read during dot advancement and is replaced before the
next dot. The startup offset and regular phase counters are retained.

The two bare-board pairs of 384 million transitions moved from 72.15
to 73.59 million/s and from 73.09 to 72.14 million/s. In two
eight-second native-paced Windows local-game pairs, throughput moved
from 38.94 to 40.73 million/s and from 39.18 to 39.41 million/s.
Estimated missing audio fell from 37,043 to 19,357 and from 32,511
to 30,319 samples. Both candidate runs remained below native speed.

The startup tests check that the first due dot holds raster 0:0 and
that dot 0:1 arrives exactly eight transitions later, across all
four alignments.

All 383 fixture-enabled Release tests passed. The canonical
render and transfer traces and video and WAV output matched at all
four startup alignments. Native AccuracyCoin matched the entire
canonical result page.

### Sprite output unit layout

An experiment stored the eight sprite output units in a single array
of structs and updated their registers by reference. This kept the
same fetch order, X countdowns, and pattern shift timing. All 87
focused PPU tests passed.

In three interleaved pairs, median bare-board throughput rose from
69.63 to 73.22 million equivalent master transitions per second.
Median throughput in eight-second native-paced Windows gameplay fell
from 39.66 to 38.58 million transitions per second. Median estimated
missing audio rose from 29,519 to 40,045 samples. The sprite units
remain separate objects because the array layout slowed gameplay.

### Empty sprite pattern shifts

The candidate advanced sprite X countdowns as usual and skipped a
pattern shift when both bytes were zero. Shifting either direction
would leave both bytes zero. All eight units still received clocks and
fetches, and tests could still inspect their registers.

Each short workload used three interleaved Release JIT pairs on
Windows x64. The desktop runs used a local Super Mario Bros. NROM.
The table shows median equivalent master transitions per second.

| Workload | Transitions per trial | Control, millions/s | Candidate, millions/s |
| --- | ---: | ---: | ---: |
| Uncapped bare board | 384 million | 72.08 | 73.80 |
| Uncapped headless A/V | 384 million | 53.38 | 51.72 |
| Uncapped desktop | 192 million | 45.33 | 44.94 |
| Native-paced desktop | 8 simulated seconds | 39.43 | 40.15 |

Each headless A/V run produced 537 frames and 429,105 PCM samples
without transport drops. In the short native-paced trials, median
estimated missing SDL input fell from 30,422 to 24,285 samples.

The first 30-second Windows pair moved from 41.88 to 42.02 million/s
and from 32,053 to 29,313 estimated missing SDL input samples. The
second pair reversed the run order. It moved from 42.15 to 42.06
million/s and from 22,745 to 24,799 estimated missing samples. The
four runs submitted every generated frame and had zero transport
drops, skipped PCM, or audio queue overruns.

The candidate passed all 383 fixture-enabled Release tests with
zero skips. The canonical render and transfer traces, video, and
WAV digests matched across all four startup alignments. Native
AccuracyCoin matched the canonical 147/147 result page. The
candidate was discarded because the sustained gameplay gains did
not repeat and uncapped headless A/V throughput fell.

### Direct CPU sampling of PPU NMI

The PPU derives the active-low NMI level from reset, vblank, and
PPUCTRL. The board passes this level to the CPU at phase 17 before
applying this transition's PPU or reset updates. This removes the
shared signal object and its repeated publication. The CPU retains
its edge detector, including sampling while DMA holds the core.
The DMA fixture supplies a one-transition input at phase 16 or 17
and checks the handler count. The differential probe reads the
canonical pin and the corresponding Turbo level with the same
timestamp and polarity.

An earlier trial kept the signal and republished it only on raster
dots and CPU memory settlement. In three interleaved pairs its
bare-board median moved from 71.44 to 70.07 million transitions/s
and its paced Windows median stayed at 39.6 million/s. That trial
was discarded.

The direct sampling trials used three interleaved Release JIT
pairs on Windows x64. Over 384 million transitions per bare-board
trial, median throughput rose from 68.64 to 72.72 million
transitions/s. In eight-second native-paced Super Mario Bros.
trials, throughput rose from 39.11 to 39.68 million/s. Median
estimated missing SDL input fell from 32,512 to 25,979 samples.

A separate 30-second Windows pair moved from 42.02 to 41.92
million transitions/s. The candidate submitted all 1,804 generated
frames, while the control omitted two of 1,805. Estimated missing
SDL input rose from 27,016 to 31,361 samples. Runner CPU time fell
from 25.19 to 24.98 seconds and both runs stayed below native NTSC
throughput. The change was kept to remove shared signal state and
for the bare-board throughput gain. The Windows trials did not
establish a sustained playback gain.

All 383 fixture-enabled Release tests passed with zero skips.
The independently built probes matched all 49 checkpoints in each
of the eight render and transfer comparisons. Video and WAV matched
at all four startup alignments, and native AccuracyCoin matched the
canonical 147/147 result page.

### IRQ sources on NROM

NROM leaves cartridge `/IRQ` undriven. The emulator no longer routes
a constant high signal through the motherboard to the CPU. The CPU
samples the two APU interrupt sources at cycle closure, before
acknowledging a status read or clocking the APU. DMA retains that
same sampling order. The generic CPU core still accepts either
interrupt level. [NROM cartridge contract](../Hardware/CartridgeScope.md)

In three interleaved Windows Release pairs of 384 million
transitions, median bare-board throughput moved from 70.78 to 70.90
million transitions/s. In three eight-second native-paced local
NROM pairs, the median moved from 39.92 to 39.19 million/s and
median estimated missing SDL input went from 25,637 to 32,495
samples. The ranges overlapped in both workloads. All six desktop
runs submitted every generated frame and had zero transport drops,
skipped PCM, or audio queue overruns.

In a 30-second pair, throughput rose from 42.24 to 42.35 million
transitions/s and estimated missing SDL input fell from 21,294 to
18,564 samples. Both runs submitted every generated frame. The
mixed desktop results leave the sustained speed target open. The
change removes state for an undriven input in the qualified scope.

All 383 fixture-enabled Release tests passed with zero skips.
The canonical render and transfer traces, video, and WAV output
matched at all four startup alignments. Native AccuracyCoin matched
the canonical 147/147 result page.

### CPU memory selection from M2 phase

The board now qualifies WRAM, PPU register, and PRG selection from
the CPU's phase and shared reset. M2 rises at phase 9 once reset is
released, and falls at cycle closure. Write data still starts at
phase 12. The board samples the old selections and settled data
before advancing the CPU at closure, then settles the new selections
to close the write window. Cartridge contention and DMA continue to
use those settled selections.

The previous representation stored M2, its drive state, and CPU
bus validity as three signals. The latter two followed the same
reset condition. The decoder test now checks all eight address
ranges at real clock phases before and after the M2 edges.
The WRAM and NROM fixtures that exercise individual settlements
supply the qualified access state directly. The differential probe
compares the derived Turbo M2 level with the canonical pin.

In three interleaved Windows Release JIT pairs of 384 million
transitions, median bare-board throughput rose from 69.52 to 71.03
million transitions/s. In three eight-second Windows local NROM
pairs at native pacing, the median rose from 39.21 to 39.57 million/s
and median estimated missing SDL input fell from 32,170 to 30,814
samples. All six desktop runs submitted every generated frame.

In a separate 30-second Windows pair, throughput rose from 41.70
to 42.17 million transitions/s, or 98.2% of native speed. SDL
shortfalls fell from 113 to 67 and estimated missing input from
36,372 to 23,750 samples. Both runs submitted every generated
frame. Avalonia recorded all 1,804 candidate frames before the
measurement ended. Both runs had zero transport drops, skipped
PCM, and audio queue overruns.

All 383 fixture-enabled Release tests passed with zero skips.
The independently built render and transfer probes matched at all
49 checkpoints for each of the four startup alignments. The video
and WAV replays matched at all alignments, and native AccuracyCoin
matched the canonical 147/147 result page.

### NROM nametable decode

The board uses the current PPU A13 value to choose CIRAM or CHR
ROM on each memory settlement. NROM maps the retained PPU address
into a CIRAM offset using A11 for horizontal mirroring or A10 for
vertical mirroring. The board still samples and captures the low
address in the existing ALE and read sequence. When a newly asserted
read overlaps ALE, the selected memory first drives data addressed
by the current upper bits and the previous low byte. A closing
CIRAM write still commits the previous offset and the settled AD byte.

This removes the separate CHR select, CIRAM select, and CIRAM page
signals and the stored CIRAM address. The focused fixtures use
actual NROM selection and both mirroring modes. The test-only select
readings now report the address decode directly, including at cold
power when neither memory is driving AD.

In three interleaved Windows Release JIT pairs of 384 million
transitions, median bare-board throughput rose from 72.39 to 73.86
million transitions/s. Three eight-second Windows local NROM pairs
at native pacing moved from 39.67 to 39.71 million/s, with median
estimated missing SDL input moving from 26,904 to 29,770 samples.
The observed ranges overlapped.

In one 30-second Windows pair, throughput moved from 41.81 to
42.04 million transitions/s, or 97.9% of native speed. SDL
shortfalls fell from 102 to 78, with estimated missing input
falling from 36,496 to 28,636 samples. The candidate omitted one
display frame out of 1,804 and the control submitted all 1,804.
Neither run had transport drops, skipped PCM, or audio overruns.

All 383 fixture-enabled Release tests passed with zero skips.
The render and transfer checkpoints, video, and WAV replays matched
the canonical reference at all four startup alignments. Native
AccuracyCoin matched the canonical 147/147 result page.

### PPU memory port state

Two layouts replaced the shared upper-address object and three
memory strobes with a single published value. The first layout
grouped the upper address and three Boolean fields in a struct.
Median bare-board throughput rose from 68.29 to 70.58
million equivalent transitions/s, while the eight-second Windows
local NROM median fell from 38.68 to 36.73 million/s. In one
30-second pair, throughput fell from 41.51 to 41.20 million/s and
estimated missing SDL input rose from 46,676 to 57,077 samples.

The second layout packed the address and the strobe levels into
one 16-bit value. Median bare-board throughput rose from 71.94
to 72.36 million/s, but the short Windows median fell from 37.18
to 36.15 million/s. In its 30-second pair, throughput fell from
42.02 to 40.72 million/s and estimated missing SDL input rose
from 30,798 to 74,087 samples. Both layouts were discarded.

A third layout makes the published upper address a PPU-owned
value. It keeps the existing strobe signals and passes the same
upper address through selection and settlement. Idle periods hold
the published upper address. The board still captures the low
byte and resolves the shared AD bus on their established boundaries.

The two interleaved bare-board pairs for the upper-address-only
layout advanced 384 million transitions each. Throughput moved
from 76.64 to 74.71 million/s and from 75.35 to 74.78 million/s.
In the eight-second native-paced Windows pairs, throughput moved
from 38.37 to 35.62 million/s and from 35.81 to 37.56 million/s.

Two 30-second Windows pairs, run in opposite orders, moved from
40.77 to 41.91 million/s and from 41.96 to 42.15 million/s. SDL
shortfalls fell from 186 to 85 and from 80 to 68. The candidate
omitted two and one display frames, respectively. Neither build
had video or DAC transport drops or PCM queue overruns. This
layout was retained for direct ownership of the upper address
and its sustained playback results.

All 383 fixture-enabled Release tests passed with zero skips.
The render and transfer checkpoints, video, and WAV replays matched
at all four startup alignments. Native AccuracyCoin matched the
canonical 147/147 result page.

### Shared PPU memory data drive

NROM's A13 decode selects either CHR ROM or CIRAM. The motherboard
now reads the selected memory and publishes its data through one
driver. It still resolves that contribution with the PPU's AD drive,
including test fixtures that inject undefined or conflicting bits.
The existing ALE and read overlap sequence can drive memory once
before and once after capturing the low address. CIRAM write closure
still consumes the old settled sample before the new drive.

Three interleaved Windows Release JIT pairs of 384 million
transitions moved median bare-board throughput from 75.93 to
76.23 million transitions/s. Three eight-second native-paced
local NROM pairs moved the median from 39.67 to 40.39 million/s.
Median estimated missing SDL input fell from 28,417 to 20,857
samples.

A separate 30-second Windows pair moved from 41.62 to 42.23
million transitions/s, or 98.3% of native speed. SDL shortfalls
fell from 132 to 58 and estimated missing input fell from 42,542
to 21,123 samples. Runner CPU time fell from 24.16 to 23.25
seconds. Both runs submitted every generated frame and had zero
video or DAC transport drops, skipped PCM, or audio queue overruns.

All 383 fixture-enabled Release tests passed with zero skips.
The hardware checkpoints and video and WAV replays matched the
canonical reference at all four startup alignments. Native
AccuracyCoin matched the canonical 147/147 result page.

### PPU address/data resolution with one driver

On a non-retaining bus with two connected drivers and at least one
released driver, the settled sample comes directly from the other
driver. The driven mask still includes unknown bits. The value
contains only known high bits, and the conflict mask is zero.
When both drivers contribute, or a fixture adds another driver,
the existing resolver still merges all contributions. The CPU
bus still resolves retention and qualified contention through
that same resolver.

Three interleaved Windows Release JIT pairs of 384 million
transitions moved median bare-board throughput from 77.17 to
76.86 million transitions/s. Three eight-second native-paced
local NROM pairs moved the median from 39.45 to 39.70 million/s.
Median estimated missing SDL input fell from 31,856 to 27,802
samples.

In the first 30-second Windows pair, throughput rose from 42.11
to 42.30 million/s. SDL shortfalls fell from 78 to 54, and runner
CPU time fell from 23.39 to 22.41 seconds.

Reversing the order in a second pair moved throughput from 40.78
to 42.04 million/s and shortfalls from 186 to 78. The candidate
submitted every generated frame in both sustained runs. Both
builds stayed below native NTSC speed.

All 383 fixture-enabled Release tests passed with zero skips.
The canonical hardware checkpoints, video, and WAV replays
matched at all four startup alignments. Native AccuracyCoin
matched the canonical 147/147 result page.

### Shared reset changes at cycle closure

The reset controller reports when the shared line changes at a CPU
cycle boundary. The board applies that change to the CPU and PPU
and settles their new outputs. Both chips still read the shared line
for clock and bus gating, while the reset controller owns change
detection. Stable cycles leave the line alone.

The board still settles natural write closure before advancing reset.
Assertion then cancels unfinished WRAM and CIRAM writes. Release
still establishes the CPU startup sequence and the configured first
PPU dot phase. PPU-only fixtures apply the same reset change at
their manually driven boundaries.

Three interleaved Windows Release JIT pairs of 384 million
transitions moved median bare-board throughput from 76.99 to
77.22 million transitions/s. Three eight-second native-paced
local NROM pairs moved the median from 39.81 to 40.38 million/s,
with median estimated missing SDL input falling from 27,547 to
20,681 samples. All six runs submitted every generated frame.

In the 30-second Windows pair, throughput moved from 42.11 to
42.02 million/s. Both runs reported 78 SDL shortfalls. Estimated
missing input rose from 26,362 to 28,671 samples, while runner
CPU time fell from 24.64 to 23.41 seconds. The candidate omitted
one display frame and the control submitted every frame. The
change removes duplicate reset state. The Windows results still
leave continuous native-speed playback open.

All 383 fixture-enabled Release tests passed with zero skips.
The canonical render and transfer checkpoints, video, and WAV
matched at all four startup alignments. Native AccuracyCoin matched
the canonical 147/147 result page.

### Reset state owned by the controller

The CPU, PPU, and machine observations read the released state
directly from the reset controller. This removes the separate
signal object and lets the PPU reuse one reset read for each CPU
port settlement. The release and assertion boundaries are the
same as before. The differential probe compares the controller
state with the canonical active-low reset line.

Three interleaved Windows Release JIT pairs of 384 million
transitions moved median bare-board throughput from 73.77 to
77.07 million transitions/s. Three eight-second native-paced
local NROM pairs moved the median from 39.24 to 40.19 million/s.
Median estimated missing SDL input fell from 33,347 to 24,433
samples.

In one 30-second Windows pair, throughput rose from 41.28 to
41.83 million/s, reaching 97.4% of native speed. SDL shortfalls
fell from 144 to 100 and estimated missing input fell from
55,664 to 34,618 samples. The candidate omitted one display
frame and the control submitted every frame. Neither run had
video or DAC transport drops, skipped PCM, or audio queue overruns.

All 383 fixture-enabled Release tests passed with zero skips.
The canonical hardware checkpoints, video, and WAV replays matched
at all four startup alignments. Native AccuracyCoin matched the
canonical 147/147 result page.

### Time discarded by the pacing clock

An instrumented Windows build measured time in the runner's
timed pacing waits and waits for admitted controls. It also counted
clock rebases and the simulated time discarded at those rebases.
All paced trials used the native NTSC target and ran for 30
simulated seconds after warmup.

| Workload | Equivalent transitions/s | Clock rebases | Discarded time | Pacing wait | Control wait |
| --- | ---: | ---: | ---: | ---: | ---: |
| Local NROM, first | 41.09 million | 28 | 1.403 s | 6.979 s | 22 ms |
| Local NROM, second | 41.96 million | 15 | 0.751 s | 3.071 s | 21 ms |
| Authored NROM | 41.96 million | 15 | 0.751 s | 10.404 s | 18 ms |
| Local NROM, uncapped | 54.56 million | 0 | 0 s | 0 s | 20 ms |

The two uninstrumented paced local runs measured 41.24 and 41.69
million transitions/s, within the instrumented range. These
trials did not isolate a throughput cost for the counters. The
paced runner discarded about 50 ms at
each rebase. That accounts for nearly all of the gap between
simulated and wall time, including on the authored workload with
over 10 seconds of pacing waits. The uncapped trial disabled
live PCM under the normal desktop policy.

The candidate retains up to 50 ms of backlog and discards the
excess. At low rates where 50 ms represents at most one
transition, it still makes one transition available after a rebase.
The runner keeps the existing batch limit and control admission
points.

In two instrumented 30-second local NROM pairs, throughput rose
from 42.03 to 42.32 million transitions/s and from 42.05 to
42.36 million/s. Discarded time fell from 701 to 497 ms and
from 650 to 470 ms. SDL shortfalls fell from 87 to 58 and from
88 to 56. The candidate rebased more frequently while reducing
the time discarded. An unpaired authored NROM trial showed no
clear gain. The diagnostic counters were removed for the final
measurements.

The uninstrumented 30-second pairs reported the following results.

| Workload | Throughput in million transitions/s, control → candidate | SDL shortfalls, control → candidate |
| --- | ---: | ---: |
| Local NROM, first | 41.96 → 42.32 | 96 → 56 |
| Local NROM, reverse order | 42.30 → 41.69 | 59 → 116 |
| Authored NROM | 42.51 → 42.36 | 36 → 53 |

All 383 fixture-enabled Release tests passed with the candidate.
The uninstrumented pairs did not reproduce a consistent playback
gain, so the runner keeps its existing rebase policy. The restored
Windows build passed the keyboard press and release smoke test.

### Opening seconds of native-paced playback

Three Windows EventPipe traces compared pacing rebases with CLR
GC suspension intervals. Both local NROM trials recorded 29
rebases and discarded 1.45 seconds each. The authored NROM trial
recorded 22 rebases and discarded 1.10 seconds. Every measured
rebase occurred within the first 3.25 seconds of the trace.

In all 80 cases the immediately preceding pacing checks were
less than 0.22 ms apart. No timed pacing wait or GC suspension
overlapped those intervals. Complete GC suspensions accounted for
22–23 ms per 30-second trial. The runner accumulated the
backlog across many checks during startup. The traces did not
identify which startup work limited its rate.

Disabling Quick JIT with `DOTNET_TC_QuickJit=0` tested whether
compiling optimized code on first use would improve playback.
At default Quick JIT settings, the two local controls reached
41.09 and 42.10 million transitions/s. With Quick JIT disabled
they reached 42.69 and 42.71 million/s, about 99.4% of native
speed, and SDL shortfalls fell from 159 and 79 to two each.
Runner CPU time rose from 23.17–23.78 to 29.80–29.83 seconds.
The candidates dropped 10 and nine video frames in transport.

The authored pair moved from 42.27 to 42.99 million/s and from
72 to four SDL shortfalls. Runner CPU time rose from 20.16 to
29.25 seconds, and the candidate dropped eight video frames in
transport. The global runtime change was discarded because
the improved audio came with higher CPU use and lost video.
[.NET compilation settings](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/compilation)

A narrower candidate applied `AggressiveOptimization` to
`RunMachine`, `Advance`, and `StepClockEdge`. The two 30-second
local pairs moved from 42.33 to 42.37 million transitions/s and
from 41.97 to 42.32 million/s. SDL shortfalls went from 55 to 52
and from 87 to 57. The candidate submitted every generated frame,
but runner CPU time rose from 23.16–23.53 to 24.95–25.00 seconds.
Bare-board throughput fell from 78.33 to 74.29 million/s and from
78.12 to 74.85 million/s. The selective annotations were discarded.
[.NET method optimization options](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.compilerservices.methodimploptions?view=net-10.0)

The restored default build passed all 383 fixture-enabled Release
tests and the Windows keyboard press and release smoke test.

### ReadyToRun desktop startup trial

The Windows x64 benchmark was published twice from the same
source as a framework-dependent app. The candidate set
`PublishReadyToRun=true`. Its core DLL contained a managed native
header, grew from 141,312 to 339,968 bytes, and retained IL. The
full publish grew from 137.65 to 152.79 MB. Both builds used
the runtime's default tiered compilation settings.
[ReadyToRun deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/ready-to-run)

In three interleaved opening-window pairs, each measured roughly
48 million transitions after the standard 2.2-million-transition
warmup. Median throughput rose from 21.40 to 26.95 million
transitions/s. Median SDL shortfalls fell from 133 to 107, and
median estimated missing audio fell from 52,562 to 26,626 samples.
Each ReadyToRun run dropped one video frame in transport. Each
ordinary-build run had zero transport drops.

The full publish's two 30-second local pairs moved from 41.96
to 40.81 million transitions/s and from 41.61 to 41.20
million/s. SDL shortfalls rose from 91 to 249 and from 112 to
191. The authored pair moved from 42.47 to 41.14 million/s
and from 38 to 225 shortfalls. Each precompiled run dropped
one video frame in transport. The full ReadyToRun publish
was discarded.

A second candidate replaced only `SDNES.Core.dll` in a copy of
the ordinary publish. The two 30-second local pairs moved from
41.91 to 42.62 million transitions/s and from 42.30 to 42.41
million/s. Estimated missing SDL input fell from 33,011 to 5,601
samples and from 20,062 to 12,856. Runner CPU time fell in both
pairs. The candidate dropped three video frames in transport in
each run.

The core-only authored pair moved from 42.46 to 41.81 million/s,
and SDL shortfalls rose from 35 to 134. It also dropped one
video frame in transport. Neither publish variant was adopted.

The ordinary Windows publish passed the keyboard press and release
smoke test. All 383 fixture-enabled Release tests passed.

### Preparing the first desktop frame

Preparing the reusable bitmap at power-on moved its allocation
ahead of the first frame submission. In three interleaved
opening-window pairs of about 48 million transitions, median
throughput fell from 30.63 to 19.43 million transitions/s.
The trial ranges overlapped, and all six runs had zero video
transport drops. In a separate 30-second pair, throughput fell
from 42.17 to 42.03 million/s and SDL shortfalls rose from 76 to 84.
The bitmap is still allocated on its first use.

### Desktop palette conversion

A second trial moved palette conversion into a row-level method
that read the lookup table directly. A focused test matched the
existing conversion for all 512 palette-code and emphasis
combinations and verified that row padding was untouched.
Temporary timing covered the bitmap lock, pixel conversion, and
visual invalidation within frame submission.

Across three opening-window local NROM pairs, median bitmap
update time rose from 7.74 to 35.25 ms for roughly 69 submitted
frames. In two 30-second pairs, the ordinary renderer spent
157.68–172.68 ms on about 1,804 updates, or roughly 0.1 ms per
frame. The candidate spent 179.71–185.39 ms. The candidate had
mixed throughput and audio results. The original conversion
was retained and the temporary timers were removed.

The restored desktop build passed the keyboard press and release
smoke test and all 383 fixture-enabled Release tests.

### PPU CPU-port timing from the motherboard clock

This trial passed the motherboard timestamp to PPU CPU-port operations
that read or refresh the I/O latch. It removed a timestamp copy on
transitions with no CPU-port work. Register selection, the early
PPUCTRL write, and held status reads used the timestamp of the edge
that triggered each operation. The diagnostic fixture read the latch
at the board's observed edge.

All 383 fixture-enabled Release tests passed. The render and transfer
workloads matched canonical SD-NES at all 392 checkpoints across four
startup alignments. Deterministic video and WAV hashes matched at all
four alignments. Native AccuracyCoin matched the canonical 147/147
result page with zero skips. The Windows controller smoke test
confirmed a Right press and release at the emulated port.

In three interleaved bare-board pairs, median throughput moved
from 76.86 to 76.33 million transitions/s, with overlapping
ranges. Across three opening-window local NROM pairs, median
throughput moved from 29.57 to 27.23 million transitions/s and
SDL's median estimated missing input rose from 22,861 to
28,173 samples. The ranges overlapped for both opening-window
metrics, and all six runs had zero video transport drops.

In two 30-second local NROM pairs run in opposite orders, throughput
moved from 42.05 to 41.42 and from 42.31 to 42.24 million transitions/s.
Estimated missing SDL input rose from 29,766 to 49,705 and from
19,615 to 23,029 samples. All four runs had zero video transport
drops. The second candidate run omitted two frames before submission.
The PPU's existing timestamp handling was restored after the trial.

### Settled CPU memory selection

The motherboard now decodes the M2-qualified CPU address into a
single selection for WRAM, PPU registers, program ROM, or no external
memory. The previous three select objects represented exclusive
ranges. At cycle closure, DMA and controller overlap still use the
old selection before the CPU publishes the next transfer.

The PPU CPU port receives the selection, address, and direction
directly during settlement. It latches the register and direction
when selected and samples the previously resolved data when a
write closes. The early PPUCTRL write still samples after resolution.
The test fixtures and canonical probe observe the same logical selections.

All 383 fixture-enabled Release tests passed with zero skips.
The render and transfer probes matched canonical SD-NES at all
392 checkpoints across four startup alignments. Video and WAV
hashes matched at all alignments. Native AccuracyCoin matched the
canonical 147/147 result page with zero skips.

In three interleaved Windows Release JIT pairs of 384 million
transitions, median bare-board throughput was 77.30 million
transitions/s before the change and 76.64 million/s after it.
The ranges overlapped, and the benchmark reported 9,080 bytes
allocated in each run with no collections.

Across three eight-second local NROM pairs at native pacing,
median throughput moved from 39.67 to 39.69 million transitions/s.
Median estimated missing SDL input moved from 28,642 to 29,481
samples. All six runs submitted every generated frame with zero
video transport drops. In one uncapped authored pair, throughput
rose from 58.42 to 61.35 million transitions/s. Both submitted
273 frames with zero transport drops. One pair is insufficient
to establish an uncapped gain.

In two 30-second local NROM pairs run in opposite orders,
throughput moved from 42.29 to 41.89 and from 41.82 to 42.31
million transitions/s. Estimated missing SDL input moved from
20,092 to 34,155 and from 35,162 to 19,118 samples. The candidate
ran at 97.5–98.5% of native speed, advancing 1.75–1.76 million
CPU cycles and 5.24–5.29 million PPU dots per wall second and
generating 58.6–59.2 frames/s. Runner CPU time was 23.16–23.53
seconds compared with 23.38–23.48 for the control. Each run
allocated about 256 MB and recorded 16 Gen 0, two Gen 1, and one
Gen 2 collection. The candidate submitted every generated frame.
No run had video transport drops, skipped PCM, or audio overruns.
The controller smoke test confirmed a Right press and release.
The change was retained for the simpler memory selection and
PPU port interface. The paced pairs showed mixed performance.

### Controller read selection and data drive

The CPU now publishes one controller read selection for the whole
read cycle. It decodes the effective internal address after DMA and
CPU address bits have been combined. The motherboard updates both
shift registers with the held parallel-load level and the selected
port. Either port can drive D0–D4 through the same bus contribution.
A disconnected selected port still supplies the pull value.

At ROM DMA cycle closure, the motherboard can still retain the
controller contribution from the old cycle before publishing the
next bus drive. The focused controller and DMA cases check held
selection, both ports, disconnected input, bus conflicts, and
retention during the resumed CPU read.

All 383 fixture-enabled Release tests passed with zero skips.
Both accelerated differential workloads matched canonical SD-NES
at all 392 checkpoints across four startup alignments. Video and
WAV hashes matched at all alignments. Native AccuracyCoin matched
the canonical 147/147 result page with zero skips.

In three interleaved 384-million-transition bare-board pairs on
Windows Release JIT, median throughput moved from 78.55 to 78.07
million transitions/s, with overlapping ranges. Each run allocated
9,080 bytes and recorded zero garbage collections.

In two 30-second local NROM pairs run in opposite orders at native
Windows pacing, throughput moved from 42.04 to 42.24 and from
41.61 to 42.31 million transitions/s. Estimated missing SDL input
fell from 28,838 to 23,435 and from 44,070 to 19,059 samples.
Runner CPU time fell from 23.77 to 22.48 and from 24.14 to 22.27
seconds. The candidate ran at 98.3–98.5% of native speed, advancing
about 1.76 million CPU cycles and 5.28 million PPU dots per wall
second and generating about 59.1 frames/s. Each run allocated
about 256 MB with 16 Gen 0, two Gen 1, and one Gen 2 collection.
Both candidate runs submitted every generated frame. All four
runs had zero video transport drops, audio overruns, and skipped
PCM. The candidate passed the keyboard controller and virtual
SDL gamepad smoke tests.

### Shared CPU memory data drive

WRAM and NROM program ROM now use one CPU data-bus driver owned
by the motherboard. The settled memory selection guarantees that
these sources cannot overlap. WRAM drives only on reads, while a
selected NROM program ROM still drives on writes and can contend
with CPU write data. NROM maps the CPU address to its byte without
owning a CPU bus driver.

When a WRAM write window closes, WRAM still stores the previous
settled data at the pending address. The new memory contribution
takes effect at bus resolution, after the CPU port and controllers
have settled.

All 383 fixture-enabled Release tests passed with zero skips,
including WRAM closing writes, NROM mirroring and contention, and
DMA overlap. The accelerated render and transfer probes matched
canonical SD-NES at all 392 checkpoints across four startup
alignments. Digital video and WAV hashes matched at all alignments.
Native AccuracyCoin matched the canonical 147/147 result page with
zero skips.

Across three interleaved 384-million-transition bare-board pairs on
Windows Release JIT, median throughput moved from 78.72 to 79.02
million transitions/s. The ranges overlapped. Each run allocated
9,080 bytes and recorded zero garbage collections.

In two 30-second local NROM pairs run in opposite orders at native
Windows pacing, throughput moved from 41.96 to 42.30 million
transitions/s and was essentially flat at 42.29 million/s in the
reverse pair. Estimated missing SDL input fell from 31,267 to
19,501 and from 21,252 to 20,114 samples. Runner CPU time fell
from 24.02 to 23.38 and from 24.52 to 22.66 seconds. The candidate
ran at 98.5% of native speed, advancing about 1.76 million CPU
cycles and 5.29 million PPU dots per wall second and generating
about 59.2 frames/s. Each run allocated about 256 MB with 16 Gen 0,
two Gen 1, and one Gen 2 collection. One candidate run omitted a
frame before submission. All runs had zero video transport drops,
skipped PCM, and audio overruns. The keyboard controller smoke
test confirmed a Right press and release at the emulated port.

### PPU register reads on the shared CPU bus drive

The PPU CPU port now returns its full-byte read contribution to the
motherboard. The settled selection lets PPU register reads use the
driver already shared by WRAM and NROM program ROM. CPU writes and
controller overlap keep their separate contributions.

The PPU still samples the closing write before the next bus value
resolves. The early PPUCTRL write still samples after resolution.
When a held status read changes the live sprite bits, the PPU returns
the updated byte and the motherboard resolves it at the same dot.

All 383 fixture-enabled Release tests passed with zero skips.
The accelerated render and transfer probes matched canonical
SD-NES at all 392 checkpoints across the four startup alignments.
Digital video and WAV hashes matched at all alignments. Native
AccuracyCoin matched the canonical 147/147 result page with zero
skips.

Across three interleaved 384-million-transition Windows Release JIT
bare-board pairs, median throughput moved from 80.54 to 78.90 million
transitions/s. The trial ranges overlapped. Each run allocated
9,080 bytes and recorded zero garbage collections.

In three interleaved uncapped Windows desktop pairs using the
authored NROM workload, median throughput moved from 62.45 to
63.10 million transitions/s. The candidate was slower in the first
pair, close in the reverse pair, and faster in the third. Two
candidate runs each omitted a frame before submission. All six
runs had zero video transport drops.

In the two 30-second native-paced local NROM pairs, throughput
moved from 41.83 to 42.23 and from 42.02 to 42.09 million
transitions/s. Estimated missing SDL input fell from 35,202 to
23,484 and from 28,778 to 26,685 samples. Runner CPU time moved
from 23.09 to 23.50 and from 23.31 to 22.81 seconds. The candidate
ran at 98.0–98.3% of native speed, advancing about 1.76 million
CPU cycles and 5.26–5.28 million PPU dots per wall second and
generating 58.9–59.1 frames/s. Each run allocated about 256 MB with
16 Gen 0, two Gen 1, and one Gen 2 collection. All runs submitted
every generated frame with zero transport drops, skipped PCM,
or audio overruns. The keyboard controller smoke test passed.

### Single-driver CPU data-bus resolution

This trial used the same direct resolution path for both production
data buses when at most one source was driving. The two-source PPU
bus already handled this case directly. Extending it to the
three-source CPU bus requires filling only undriven bits with open
bus. Multiple active drivers still use the existing resolution rules,
including qualified contention and unknown bits.

The Release suite passed all 386 cases. Three added cases check
each position on a three-source bus, including a partial drive with
both known and unknown bits, retention, and release to open bus.
The accelerated render and transfer probes matched all 392 canonical
checkpoints across the four startup alignments, and video and WAV
hashes matched at each alignment. Native AccuracyCoin matched the
canonical 147/147 result page with zero skips.

In three interleaved Windows Release JIT pairs of 384 million
transitions, the trial was slower each time. Median bare-board
throughput fell from 81.01 to 79.92 million transitions/s. The
two native-paced 30-second local NROM pairs went in opposite
directions. Throughput moved from 42.31 to 41.21 and from
42.10 to 42.23 million transitions/s. Estimated missing SDL input
moved from 20,376 to 57,883 and from 27,325 to 22,223 samples.
Runner CPU time moved from 22.83 to 24.41 and from 22.89 to 23.22
seconds. All four runs submitted every generated frame, with
zero video transport drops, skipped PCM, and audio overruns.
The candidate passed the keyboard controller smoke test.
The resolver and the trial's extra test cases were reverted.
The restored build passed all 383 Release cases and the controller
smoke test.

### CPU-owned external address and read direction

The RP2A03G now owns the published CPU address and read direction
as values. The motherboard consumes them when it settles the
external ranges. The CPU core still owns its own requested address
and direction. On DMA reads, the external address follows the bus
owner and its low bits still combine with the held core address
for internal I/O decoding.

The values publish at the existing bus strobes and reset transition.
Cycle closure still samples the old address and resolved data before
the next transfer is published. WRAM and NROM fixtures supply
addresses and directions directly to the settlement routine. The
canonical probe still compares the same external bus fields.

All 383 fixture-enabled Release tests passed with zero skips.
The render and transfer probes matched all 392 canonical
checkpoints across four startup alignments. Digital video and WAV
hashes matched at each alignment, and native AccuracyCoin matched
the canonical 147/147 result page with zero skips.

Across three interleaved 384-million-transition Windows Release
JIT bare-board pairs, median throughput moved from 74.45 to 80.51
million transitions/s. The control ranged from 71.04 to 84.10
million/s and the candidate from 79.77 to 81.93 million/s.
Each run allocated 9,080 bytes and recorded no garbage collections.

In two 30-second local NROM pairs run in opposite orders at native
Windows pacing, throughput moved from 41.29 to 42.24 and from
42.02 to 41.95 million transitions/s. Estimated missing SDL input
moved from 55,068 to 22,817 and from 28,820 to 33,419 samples.
Runner CPU time fell from 23.11 to 22.20 and from 23.45 to 22.41
seconds. The candidate ran at 97.7–98.3% of native speed and
generated 58.7–59.1 frames per wall second. Each run allocated
about 256 MB with 16 Gen 0, two Gen 1, and one Gen 2 collection.
All four runs submitted every generated frame, with zero video
transport drops, audio overruns, and skipped PCM. The keyboard
controller smoke test confirmed a Right press and release at
the emulated port.

### PPU-owned memory strobes

The PPU publishes address-latch enable, read, and write as one set
of asserted strobes. The motherboard takes that value at settlement.
This removes the last three shared `Signal` objects from the core.
The test fixtures can supply the same strobe values directly to
exercise the memory path. Diagnostic fixtures still report the
physical read and write signals as active low.

Address-latch enable and read can still be asserted together. The
motherboard retains the prior read state and applies the existing
capture order. At an address phase that closes a CIRAM write, the
write still consumes the old settled AD byte before the new low
address is captured.

All 383 fixture-enabled Release tests passed with zero skips.
The accelerated render and transfer probes matched canonical SD-NES
at all 392 checkpoints across four startup alignments. Digital video
and WAV hashes matched at each alignment. Native AccuracyCoin
matched the canonical 147/147 result page with zero skips.

Across three interleaved 384-million-transition Windows Release JIT
bare-board pairs, median throughput moved from 81.94 to 79.48 million
transitions/s. The control ranged from 68.28 to 82.28 million/s and
the candidate from 76.37 to 80.96 million/s. Each run allocated
9,080 bytes and recorded zero garbage collections.

In two 30-second local NROM pairs at native Windows pacing,
throughput was flat at 42.30 million transitions/s in the first
pair and fell from 42.24 to 41.83 million/s in the reverse pair.
Estimated missing SDL input moved from 19,319 to 19,274 and from
21,652 to 36,254 samples. Worker CPU time moved from 22.30 to
23.22 and from 22.91 to 22.78 seconds. All four runs submitted
every generated frame with zero transport drops, audio overruns,
or skipped PCM. The candidate passed the keyboard controller
smoke test.

In two uncapped authored desktop pairs, throughput moved from
60.96 to 59.51 and from 59.93 to 62.64 million transitions/s.
Every run submitted every generated frame, with zero transport
drops. The change was retained for clearer ownership of the
three strobes. The performance comparisons do not show a
consistent improvement.

### One settled PPU memory address

This trial kept the captured low byte in the settled PPU address.
A data phase could update the upper bits while retaining that byte.
The change removed a separate copy of the low address and the
helper that previously combined it with the upper bits on both
sides of a capture.

The ordinary address phase closes any CIRAM write before reading the
new low byte from AD. During address-latch and read overlap, a newly
asserted read still drives AD using the old low byte before capture.
A continuing read already has that drive settled. The motherboard
captures at most once on the overlap dot and resolves the read at
the resulting address.

All 383 fixture-enabled Release tests passed with zero skips.
Accelerated render and transfer probes matched canonical SD-NES
at all 392 checkpoints across four startup alignments. Digital
video and WAV hashes matched at each alignment. Native AccuracyCoin
matched the canonical 147/147 result page with zero skips.

In three interleaved 384-million-transition Windows Release JIT
bare-board pairs, median throughput rose from 77.70 to 80.09 million
transitions/s. The ranges were 76.66–78.30 million/s for the control
and 79.03–83.08 million/s for the candidate. Every run allocated
9,080 bytes and recorded zero garbage collections.

In the first two 30-second local NROM pairs at native Windows
pacing, throughput fell from 42.30 to 42.03 and from 42.31 to
42.09 million transitions/s. Estimated missing SDL input rose
from 19,259 to 28,160 and from 21,445 to 27,732 samples. Runner
CPU time moved from 22.03 to 23.16 and from 22.72 to 22.38 seconds.
One control and one candidate run each omitted a frame before
submission. There were zero video transport drops, skipped PCM,
or audio overruns. The candidate passed the keyboard controller
smoke test.

In a third paced pair, throughput fell from 42.24 to 42.09 million
transitions/s and estimated missing SDL input rose from 22,603 to
26,956 samples. Each run omitted one frame before submission and
reported zero transport drops, skipped PCM, or audio overruns.
In two uncapped authored desktop pairs, throughput moved from
61.35 to 60.80 and from 61.15 to 61.87 million transitions/s.
One candidate run omitted a frame before submission. The change
was reverted after all three native-paced pairs showed lower
throughput and higher estimated missing SDL input.
The restored build passed all 383 Release cases and the
keyboard controller smoke test.

### Exact PCM sample clock trials

Two trials replaced the resampler's absolute sample-edge division.
One carried a fractional master edge from sample to sample. The
other divided a batch-relative 64-bit numerator for each sample.
Both kept the original integer rounding. Three interleaved Windows
Release JIT pairs per interval produced identical float-bit digests
for 48,275,000 samples per run. The table reports median wall time.

| Transitions between DAC changes | Original, first comparison | Fractional carry | Original, second comparison | Batch-relative division |
| ---: | ---: | ---: | ---: | ---: |
| 360,000 | 89 ms | 196 ms | 86 ms | 205 ms |
| 3,072 | 188 ms | 200 ms | 189 ms | 216 ms |
| 384 | 477 ms | 491 ms | 479 ms | 464 ms |

The fractional-carry trial's two 30-second native-paced local NROM
pairs moved from 41.08 to 41.09 and from 41.89 to 42.30 million
transitions/s. Estimated missing SDL input changed from 60,936 to
61,748 and from 34,922 to 20,673 samples. One candidate run omitted
two frames before submission. All four had zero video transport
drops, skipped PCM, or audio overruns. The audio controls smoke
test passed, and video and WAV hashes matched canonical SD-NES at
each startup alignment.

Both sample clock changes were discarded after the isolated trials.
The retained regression cases check DAC changes just before, on,
and after each sample boundary at 8, 44.1, 48, and 192 kHz. They check
both single-sample drains and a multi-sample batch at a large absolute
master timestamp.

### Constant PCM batches

A trial mapped each DAC change to its first affected sample and
filled the preceding constant-value run. Against the current
resampler, median wall time moved from 93 to 59 ms with changes
every 360,000 transitions and from 188 to 141 ms with changes
every 3,072 transitions. At 384 transitions it rose from 468 to
592 ms, so this broader replacement was discarded.

The retained implementation fills the buffer with the last mixed PCM
value only when the batch contains no DAC changes. Batches with
changes still use the sample-edge calculation. All 387 fixture-enabled
Release tests passed. Digital video and WAV hashes matched canonical
SD-NES at the four startup alignments.

For 48,275,000 samples at 48 kHz in three interleaved Release JIT pairs,
median wall time for constant batches fell from 107 to 41 ms. With
changes every 360,000, 3,072, and 384 transitions, the medians moved
from 87 to 87, 187 to 194, and 475 to 476 ms, respectively. The probe
matched the float-bit digests in every pair.

In two 30-second Windows local NROM pairs run in opposite orders,
throughput moved from 41.18 to 42.16 and from 42.10 to 42.31 million
transitions/s. Estimated missing SDL input moved from 59,468 to
23,786 and from 27,292 to 19,934 samples. Runner CPU time moved
from 23.00 to 22.25 and from 22.33 to 23.25 seconds. One control run
reported seven display omissions, and one candidate run reported one.
All four runs had zero video transport drops, audio overruns, and
skipped PCM. The Windows audio controls smoke test passed. These
desktop runs do not isolate the cause of the pacing differences.

### Comparing core, startup, and sustained delivery

Measure exact simulated work in the warmed `board` and `machine`
scenarios. Pass measured transitions and a separate warmup count to
the headless harness. Compare wall throughput and the calling
thread's CPU time for the same number of transitions. Keep the ROM,
JIT settings, and warmup identical within each pair. Alternate
control and candidate order, and report the individual results or
their ranges alongside the median.

The Windows desktop delivery benchmark launches a fresh process
and emits two rows. The `startup` row covers the first five wall
seconds after the ready-to-run snapshot. It also records managed
entry to window open, ready-to-run time, and the first poll to see
a submitted frame. The `sustained` row starts at the first poll after
the requested simulated warmup time and covers the requested wall duration.
Reporting the starting edge makes the poll overshoot visible. The
original edge-count and smoke-test modes remain available.

```powershell
dotnet $headless board 768000000 768000000
dotnet $headless machine 768000000 768000000
dotnet $desktop game 60 42954545.4545 --delivery 12 --rom $rom
dotnet $desktop game 1 42954545.4545 input-latency 12
```

The desktop rows include monotonic elapsed time, simulated work,
process CPU time, the busiest OS thread's CPU time, and generated,
submitted, and draw-list frame counts. The busiest thread is a
proxy for the emulation worker in these desktop runs. The 100 ms
polls report their longest interval and largest interval pacing
deficit. These measure observed cadence and include dispatcher
variability. They do not count pacing-clock rebases. Queue extrema
are sampled, and draw-list counts record Avalonia submissions to
rendering, not display scanout. SDL's estimated missing input
includes its resampling allowance. The benchmark does not measure
callback output at the audio device or establish audible underruns.

Judge an architectural simplification using source ownership,
behavioral equivalence, and warmed core cost. Use the separate
desktop windows to identify when a delivery regression occurs.
Investigate repeatable sustained regressions before deciding
whether to retain the abstraction.

### Revisiting the settled PPU address

The original experiment was reapplied to the current core
without any other production change. The motherboard keeps the
captured low byte in its settled address word and replaces only
the upper bits in the data phase. This removes nine production
lines, a separate low-byte field, and a settlement helper. A
closing CIRAM write still consumes the old AD byte. An overlap
read that has just asserted still drives from the old low address
before capture. The dot and once-per-edge checks stay in place.

All 387 fixture-enabled Release tests passed. The accelerated
render and transfer workloads matched all 392 canonical
checkpoints. Digital video and WAV hashes matched across four
startup alignments, and native AccuracyCoin matched the canonical
147/147 result page with zero skips.

The warmed headless runs each discarded 768 million transitions
and measured another 384 million. In three interleaved bare-board
pairs, throughput moved from 83.97 to 84.45, 82.60 to 83.11, and
87.75 to 84.11 million transitions/s. Median calling-thread CPU
time moved from 4.59 to 4.58 seconds. The earlier 3.1% gain did
not reproduce after warmup. In two complete-machine pairs,
throughput moved from 69.58 to 71.00 and from 71.52 to 70.64
million/s. The corresponding calling-thread CPU times were
5.53 to 5.42 and 5.38 to 5.45 seconds. Allocation and collection
counts matched in the paired runs.

#### Cold startup

The four default-JIT local NROM launches opened the window
1.016–1.027 seconds after managed entry and were ready to run
at 1.056–1.067 seconds. The 100 ms poll first observed a submitted
frame 332–344 ms after the ready-to-run snapshot. The worst
observed pacing deficit in any single poll interval was
190–198 ms across the four opening windows.

| Pair | Control / candidate throughput, million transitions/s | Control / candidate SDL shortfalls | Control / candidate estimated missing input samples |
| --- | ---: | ---: | ---: |
| Control first | 35.01 / 35.88 | 60 / 51 | 22,277 / 17,591 |
| Candidate first | 34.92 / 35.84 | 60 / 52 | 20,729 / 18,674 |

#### Sustained desktop delivery

Sampling started at 517.42–519.05 million transitions, at the
first poll after 12 simulated seconds. All four sustained windows
advanced at 42.9545 million transitions/s. SDL reported zero
shortfalls and zero estimated missing samples in each. All four
also recorded zero transport drops, skipped PCM, and queue overruns.
The worst per-poll pacing deficit across the four windows was
1.84–3.28 ms. The longest poll intervals were 119–128 ms.

| Pair and build | Wall seconds | Worker CPU seconds | Process CPU seconds | Frames generated / submitted / draw lists | Sampled queued PCM range |
| --- | ---: | ---: | ---: | ---: | ---: |
| First control | 60.046 | 42.66 | 47.88 | 3,609 / 3,609 / 3,609 | 1,323–2,856 |
| First candidate | 60.093 | 43.25 | 48.42 | 3,612 / 3,611 / 3,611 | 1,281–2,859 |
| Reverse control | 60.018 | 44.31 | 49.17 | 3,607 / 3,606 / 3,606 | 1,566–2,886 |
| Reverse candidate | 60.046 | 43.11 | 48.25 | 3,609 / 3,609 / 3,609 | 1,463–2,859 |

An authored input probe injected 80 alternating key events per
build after 12 wall seconds of warmup. Both builds delivered all
80 changes to matching game frames. Key-to-updated-draw median
time was 10.16 ms for the control and 9.10 ms for the candidate.
The corresponding 95th percentiles were 16.19 and 16.41 ms.
The probe measures Avalonia draw-list timing.

#### Runtime settings and retention decision

One additional pair ran with `DOTNET_TC_QuickJit=0`, using the
same local NROM and 12 simulated seconds of warmup. Both builds
were ready to run at about 1.90 seconds, compared with
1.06 seconds in the default runs. Opening throughput rose to
42.20 million transitions/s for the control and 42.36 million/s
for the candidate. SDL reported zero input shortfalls during
both openings, while each dropped 14 video frames in transport.
The busiest OS thread used 29.95 CPU seconds in both 30.09-second
sustained windows. Throughput was 42.10 and 42.47 million/s,
respectively. The default runs used about 71–74% of one OS
thread and sustained native pacing. The runtime default was kept.

The runtime setting changed launch latency and the tradeoff
between audio and video for both builds. In the default-JIT
runs, SDL shortfalls occurred in the measured opening windows.
The intervening warmup was outside both measurement windows.
Sustained delivery was equivalent at the precision of these
trials. This supports startup and host scheduling as
confounders in the original combined measurements. The
recheck did not isolate the cause of the original pairwise
differences or establish a repeatable warmed core speedup.
The address abstraction was retained for clearer ownership
and shorter settlement logic after requalifying hardware
behavior and sustained delivery.

### Demand-driven DAC observation

The machine samples DAC levels at CPU cycle closure only while
an audio reader is registered. Opening a reader samples the
current levels at its settled subscription edge and seeds the
change comparison. This also covers readers opened after
unobserved execution. APU clocks and register effects continue
to run at their established times. Explicit closure unregisters
the reader immediately. Disposed readers may remain registered
until the next audio publication or subscription.

All 388 fixture-enabled Release tests passed. The new case
subscribes after a DMC DAC write and checks the seeded level and
two subsequent transitions. Digital video and WAV hashes matched
canonical SD-NES across four startup alignments. Native AccuracyCoin
matched the canonical 147/147 result page with zero skips.

#### Warmed headless execution

Three reader-free machine pairs measured 384 million transitions
after 768 million transitions of warmup. Throughput moved from
70.33 to 73.72, 73.12 to 73.60, and 70.82 to 74.73 million
transitions/s. Median calling-thread CPU time moved from 5.45
to 5.22 seconds for the same work. Every run allocated 8,546,792
bytes and recorded one Gen 0 collection.

Two headless A/V pairs measured 192 million transitions after
384 million of warmup. Throughput moved from 61.83 to 61.17
and from 60.42 to 61.94 million transitions/s. Calling-thread
CPU time moved from 3.13 to 3.16 and from 3.19 to 3.11 seconds.
Every run produced 268 frames and 214,553 PCM samples with zero
transport drops. Allocation and collection counts matched.

#### Cold desktop startup

In fresh default-JIT Windows local NROM runs, opening throughput
moved from 27.30 to 36.30 and from 29.09 to 36.19 million
transitions/s. Estimated missing SDL input moved from 63,355 to
15,644 and from 56,348 to 15,679 samples. Readiness remained
within 1.04–1.07 seconds after managed entry. The first poll to
see a submitted frame occurred 323–342 ms after readiness.
The comparison did not isolate the cause of the opening
throughput difference.

#### Sustained desktop delivery

After 12 simulated seconds of warmup, all four 60-second windows
paced at about 42.95 million transitions/s. Each had zero SDL
shortfalls, estimated missing input, queue overruns, skipped PCM,
and video transport drops. The worst pacing deficit across the
100 ms poll intervals was 2.03–2.87 ms. The Windows audio controls
test passed native playback, volume, mute, pause, half speed,
resume, warm reset, and power cycling.

| Pair and build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range |
| --- | ---: | ---: | ---: | ---: | ---: |
| First control | 60.094 | 44.53 | 49.45 | 3,611 / 3,611 | 1,497–2,876 |
| First candidate | 60.016 | 41.92 | 47.11 | 3,607 / 3,607 | 1,467–2,853 |
| Reverse control | 60.002 | 43.70 | 48.69 | 3,606 / 3,605 | 1,433–2,846 |
| Reverse candidate | 60.023 | 42.58 | 47.42 | 3,607 / 3,607 | 1,388–2,838 |

### Revisiting CPU bus publication by strobe

The previous full-strobe trial was repeated after moving the
published CPU address, direction, and controller selection into
the RP2A03G. Cycle closure still publishes those values and
releases the old CPU data drive. Phase 9 requests motherboard
settlement with M2 derived from the phase. Phase 12 updates the
write data drive before settlement. The reset transition still
republishes the complete bus. These paths no longer rebuild the
cycle's address and controller selection at the later strobes.

All 388 fixture-enabled Release tests passed. The accelerated
render and transfer probes matched all 392 canonical checkpoints.
Digital video and WAV hashes matched across four startup alignments.
Native AccuracyCoin matched the canonical 147/147 result page with
zero skips.

#### Warmed headless execution

Three pairs per workload warmed up for 768 million transitions
and measured 384 million. Bare-board median throughput moved
from 87.20 to 86.04 million transitions/s, with overlapping
ranges. Median calling-thread CPU time moved from 4.42 to 4.48
seconds. The complete machine pairs moved from 71.11 to 77.21,
74.51 to 74.31, and 76.27 to 79.18 million transitions/s.
Median calling-thread CPU time fell from 5.17 to 4.98 seconds.
Allocation and collection counts matched within each workload.

#### Cold desktop startup

In fresh Windows local NROM processes, first-five-second throughput
moved from 28.24 to 31.46 and from 34.88 to 35.88 million
transitions/s. Estimated missing SDL input moved from 59,430 to
40,857 and from 21,865 to 17,942 samples. Readiness was 1.05–1.10
seconds after managed entry. The first poll to see a submitted
frame occurred 324–343 ms after readiness. The opening windows
still showed shortfalls, and these trials do not isolate the
reason for the pairwise differences.

#### Sustained desktop delivery

After 12 simulated seconds of warmup, both builds sustained
42.95 million transitions/s in each 60-second window. All runs
reported zero video transport drops, SDL shortfalls, skipped PCM,
and audio queue overruns. The worst per-poll pacing deficit was
1.69–2.87 ms. Each run reported one omitted frame.

| Pair and build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range |
| --- | ---: | ---: | ---: | ---: | ---: |
| First control | 60.040 | 42.97 | 47.66 | 3,608 / 3,608 | 1,412–2,820 |
| First candidate | 60.042 | 42.11 | 47.36 | 3,608 / 3,608 | 1,485–2,827 |
| Reverse control | 60.084 | 44.92 | 50.05 | 3,611 / 3,610 | 1,362–2,854 |
| Reverse candidate | 60.040 | 43.72 | 48.77 | 3,608 / 3,608 | 1,505–2,856 |

The candidate delivered all 80 changes in the warmed authored
input probe. Key-to-updated-draw timing was 9.13 ms at the median
and 16.20 ms at the 95th percentile. The split was retained for
clearer strobe responsibilities and lower median machine CPU time.
The earlier playback regression did not reproduce.

### Explicit RAM write-window closure

WRAM and CIRAM now expose separate operations for holding a
write window and closing it with the settled bus sample. The
closing operation uses the pending address owned by RAM.
The motherboard maps CIRAM only for a read or a held write.
An address phase can close a pending CIRAM write before the
next low address is captured. Reset still cancels a window
that has yet to close.

All 388 fixture-enabled Release tests passed, including moving
an address during a held write, committing the old settled
value, and preserving the undefined-write fault. The accelerated
render and transfer probes matched all 392 canonical checkpoints,
and video and WAV hashes matched at all four startup alignments.
Native AccuracyCoin matched the canonical 147/147 result page
with zero skips.

#### Warmed headless execution

Each of three pairs per workload warmed up for 768 million
transitions and then measured 384 million. Bare-board median
throughput moved from 85.76 to 83.45 million transitions/s, with
overlapping ranges. Median calling-thread CPU time moved from
4.48 to 4.63 seconds. Complete-machine median throughput moved
from 77.45 to 78.05 million/s and median calling-thread CPU time
from 4.95 to 4.94 seconds. Two machine pairs favored the change
and one favored the control. Allocation and collection counts
matched within each workload.

#### Cold desktop startup

The two fresh-process Windows local NROM pairs had opening
throughput of 35.85 to 36.24 and 33.34 to 36.63 million
transitions/s. Estimated missing SDL input moved from 19,447
to 17,537 and from 32,660 to 13,887 samples. Readiness was
1.05–1.07 seconds after managed entry. The first poll to see a
submitted frame occurred 328–348 ms after readiness. These
trials did not isolate the cause of the differences.

#### Sustained desktop delivery

After 12 simulated seconds of warmup, all four 60-second
windows ran at 42.95 million transitions/s. Each reported zero
SDL shortfalls, video transport drops, skipped PCM, and audio
queue overruns. Worst per-poll pacing deficit was 1.73–2.29 ms.

| Pair and build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range |
| --- | ---: | ---: | ---: | ---: | ---: |
| First control | 60.072 | 41.72 | 46.83 | 3,610 / 3,610 | 1,376–2,782 |
| First candidate | 60.028 | 41.03 | 46.23 | 3,607 / 3,607 | 1,465–2,835 |
| Reverse control | 60.085 | 41.81 | 47.00 | 3,611 / 3,610 | 1,386–2,860 |
| Reverse candidate | 60.069 | 44.20 | 48.91 | 3,610 / 3,610 | 1,422–2,783 |

The candidate delivered all 80 changes in the warmed input
probe, with median and 95th-percentile key-to-draw times of
10.26 and 15.33 ms. The change was retained for explicit
write-window closure and fewer idle CIRAM mappings. The core
throughput and desktop CPU comparisons show mixed results.

### Earlier tiered compilation during desktop startup

The desktop app and its benchmark set
`System.Runtime.TieredCompilation.CallCountingDelayMs` to zero. Quick
JIT and tiered compilation remain enabled. The setting is scoped to the
desktop host, so the CLI and headless core benchmarks retain their
runtime defaults. The comparison used the same Release binaries with the
setting overridden through `DOTNET_TC_CallCountingDelayMs` on Windows
with .NET 10.0.12. The runtime can defer call counting again while it sees
startup activity. [Runtime defaults](https://github.com/dotnet/runtime/blob/v10.0.12/src/coreclr/inc/clrconfigvalues.h#L439-L453) [Runtime configuration reader](https://github.com/dotnet/runtime/blob/v10.0.12/src/coreclr/vm/eeconfig.cpp#L590-L610)

#### Cold desktop startup

Each trial started a fresh process and recorded the opening five seconds
of emulation. The two local NROM pairs used default/immediate and then
immediate/default order. The authored NROM pair used default/immediate
order.

| Workload | Default to immediate, million transitions/s | Default to immediate, SDL estimated missing samples | Default to immediate, readiness (ms) | Default to immediate, first frame observed after readiness (ms) |
| --- | ---: | ---: | ---: | ---: |
| Local NROM, first pair | 30.37 to 40.93 | 47,119 to 0 | 1,118 to 1,112 | 340 to 353 |
| Local NROM, reverse pair | 35.89 to 40.92 | 18,037 to 0 | 1,056 to 1,114 | 328 to 338 |
| Authored NROM | 34.44 to 40.90 | 21,811 to 0 | 1,045 to 1,108 | 328 to 348 |

All six runs had zero video transport drops. The immediate setting cleared
every reported SDL stream shortfall request in these trials. These are
SDL estimates of missing input samples. Audible underruns were not
independently measured. The change improved progress through the opening
window, while readiness was 58–63 ms later in two pairs and the first
frame was observed 10–21 ms later in all three. The worst individual
startup poll deficit was 186–197 ms with the default and 208–214 ms
with immediate tiering.

In a separate EventPipe pair, optimized `Advance`, `StepClockEdge`, and
`SettlePpuMemoryPins` loaded 2.58–2.59 seconds after readiness with the
default delay and 128–138 ms after readiness with immediate tiering.
The default trace showed repeated call-counting delays after readiness.
`RunMachine` on-stack replacement loaded within 29 ms in both traces.
The comparison associates the opening throughput improvement with
earlier promotion of the hot callees. The instrumented immediate run
recorded four opening video transport drops. Delivery comparisons use
the uninstrumented trials. To reproduce the timeline, collect CLR JIT
and compilation events with `Microsoft-Windows-DotNETRuntime:0x1000000010:5`
and run `TraceReport --jit-timeline <tracePath> <readyUtc>`, using the UTC
window start from the startup row of the desktop CSV.

#### Sustained desktop delivery

Measurement followed 12 simulated seconds of warmup. All four local
windows held 42.95 million transitions/s at native pacing, with zero SDL
shortfalls, queue overruns, video transport drops and skipped PCM. Each
window lasted 60.0–60.1 wall seconds. Each generated and submitted
3,607–3,608 frames. Sampled PCM depth across the four runs was
1,359–2,882 and worst per-poll pacing deficit was 2.23–2.34 ms.

| Workload | Default to immediate, worker CPU seconds | Default to immediate, process CPU seconds |
| --- | ---: | ---: |
| Local NROM, first pair | 42.80 to 42.08 | 47.94 to 47.05 |
| Local NROM, reverse pair | 41.89 to 44.31 | 46.97 to 49.66 |
| Authored NROM, 30.1 wall seconds | 18.13 to 19.13 | 20.95 to 21.72 |

The authored sustained pair generated 1,808 frames in each run,
submitted 1,807 and 1,808 frames, and had zero SDL shortfalls, queue
overruns and video transport drops. The sustained CPU comparisons are
mixed. The setting is retained for the repeatable improvement in opening
emulation progress and SDL stream delivery on Windows.

The generated desktop and benchmark runtime configurations both contain
the setting. Without an environment override, the packaged setting on
Windows reached 40.90 million transitions/s in the opening and had zero
SDL shortfalls. In a 60.089-second sustained window it ran at 42.95
million transitions/s, used 41.86 worker and 47.05 process CPU seconds,
and generated and submitted 3,611 frames. There were zero SDL
shortfalls, audio queue overruns and video transport drops. Sampled PCM
depth was 1,323–3,292 and the worst poll pacing deficit was 2.36 ms.
Live audio controls passed on Windows and on Ubuntu under WSLg.

One local NROM pair on WSLg with .NET 10.0.15 and PulseAudio went
from 36.43 to 39.45 million transitions/s in the opening. SDL
reported 41 shortfall requests and 15,277 estimated missing input
samples with the default and zero with the configured setting.
Readiness moved from 1,273 to 1,346 ms and the first frame was
observed 279 and 287 ms after readiness. The sustained windows
lasted 60.001 and 60.083 seconds and held native pacing. Worker
CPU time was 47.48 and 48.16 seconds and process CPU time was
52.82 and 53.49 seconds. Both windows submitted every generated
frame, with 3,606 and 3,611 frames respectively, and recorded zero
SDL shortfalls, audio queue overruns and video transport drops.
Sampled PCM depth was 1,619–2,818 and 1,620–2,875. The worst poll
pacing deficit was 1.15 and 1.09 ms. This is one cross-platform
comparison of the generated configurations.

The configured Windows build delivered all 80 input changes in the
authored probe after 12 seconds of warmup. Key to updated draw list
was 8.78 ms at the median and 16.04 ms at the 95th percentile.
All 388 fixture-enabled Release tests passed. Native AccuracyCoin
matched the canonical 147/147 result page with zero skips.

### Controller reload between CPU strobes

Held OUT0 can reload the controller shift registers between CPU bus
strobes. These reloads now update the controller drives and resolve CPU
data directly. The PPU CPU-port clock still advances at those edges.
WRAM and PRG selection and PPU register-access transitions are settled
at CPU strobes. The phase that starts a CPU write still resolves the
full data bus before the PPU can latch a selected control write.

All 389 fixture-enabled Release tests passed. The new case changes a
button during a selected controller read while OUT0 stays high and
checks the settled CPU data before the next strobe. The accelerated
render and transfer probes matched all 392 canonical checkpoints at
four startup alignments. Digital video and WAV hashes matched at each
alignment, and native AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Each of three interleaved pairs warmed up for 768 million transitions
and measured 384 million. Bare-board median throughput moved from
86.51 to 85.38 million transitions/s and median calling-thread CPU
time from 4.42 to 4.50 seconds. Complete-machine median throughput
moved from 76.44 to 75.97 million/s and median calling-thread CPU
time from 5.02 to 5.05 seconds. Both workloads had overlapping ranges
and matched allocation and collection counts.

#### Cold desktop startup

One fresh-process Windows local NROM pair ran with immediate tiering
in both builds. Opening throughput was 40.94 and 40.91 million
transitions/s. Readiness was 1,116 and 1,135 ms after managed entry.
The first frame was observed 340 and 337 ms after readiness. Both
runs reported zero video transport drops and zero SDL shortfalls.
SDL's shortfall counter measures stream input requests.

#### Sustained desktop delivery

Both builds held native pacing after 12 simulated seconds of warmup.
Both reported zero SDL shortfalls, PCM skips, audio queue overruns, and
video transport drops. The control recorded one frame omission and the
candidate recorded zero.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.069 | 41.89 | 47.08 | 3,611 / 3,609 | 1,470–2,883 | 1.84 ms |
| Candidate | 60.035 | 42.64 | 48.17 | 3,608 / 3,607 | 1,543–2,852 | 1.77 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw-list timing was 8.84 ms at the median and 16.24 ms at the 95th
percentile.

The split is retained for explicit controller and memory settlement
boundaries. The measured median headless thread cost increased by 1.8%
on the bare board and 0.6% on the complete machine, with overlapping
ranges. The single desktop pair used 0.75 more worker CPU seconds while
sustaining native delivery.

### PPU memory publication at raster and register edges

CPU-port settlement reports whether closing a rendering-time PPUDATA
read restarted the PPU memory sequence. The board refreshes the PPU
memory drives on raster dots and on those read restarts. Ordinary CPU
boundaries between dots leave the drives alone. Reset still republishes
the memory pins, and a pending AD change can still settle while ALE is
held.

The `rendering-read` differential workload repeatedly reads `$2007`
with rendering enabled and stores the CPU-visible samples in WRAM. Pass
it to `Compare.ps1` via `-Workloads` to include it in a comparison.
The existing render and transfer workloads matched all 392 checkpoints.
The new workload matched another 196 across all four startup alignments.
All 389 fixture-enabled Release tests passed. The video and WAV hashes
matched at every alignment, and native AccuracyCoin matched the
canonical 147/147 result with zero skips.

The headless benchmark also accepts an optional PPU startup offset after
the warmup count. It records the offset in each result so coincident and
noncoincident raster and CPU boundaries can be compared separately.

#### Warmed headless execution

Two pairs per workload and alignment ran in opposite order, using the
same benchmark binary with the corresponding core DLL. Each run warmed
up for 768 million transitions and measured 384 million. Offset 0
aligns CPU cycle boundaries and raster dots. Offset 4 puts those
boundaries between dots.

| Workload and offset | Median throughput, control to candidate (million/s) | Median calling-thread CPU, control to candidate (seconds) |
| --- | ---: | ---: |
| Bare board, 0 | 86.81 to 89.27 | 4.445 to 4.320 |
| Bare board, 4 | 80.97 to 85.69 | 4.758 to 4.492 |
| Complete machine, 0 | 76.70 to 75.89 | 5.023 to 5.078 |
| Complete machine, 4 | 68.64 to 71.59 | 5.602 to 5.383 |

Both offset-4 pairs favored the candidate in each workload. The
complete-machine offset-0 comparison was effectively flat in one pair
and slower in the other. Allocation and collections matched in each
workload and alignment.

#### Cold desktop startup

Two Windows local NROM pairs used the default startup alignment and
immediate tiering in both builds. Opening throughput moved from 40.92
to 40.83 million transitions/s in the first pair and from 40.91 to
40.94 in the reverse pair. Readiness moved from 1,115 to 1,152 ms and
from 1,125 to 1,107 ms after managed entry. The first frame was observed
342 to 361 ms and 334 to 339 ms after readiness. Worst startup poll
deficit was 204–223 ms across the four runs. Each reported zero video
transport drops and zero SDL estimated missing input samples. These
estimates describe SDL stream input.

#### Sustained desktop delivery

Each sustained trial started after 12 simulated seconds of warmup. All
four held native pacing with zero SDL shortfalls, PCM skips, queue
overruns, and video transport drops. The first control recorded one
frame omission. The other three recorded zero.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| First control | 60.057 | 42.25 | 47.33 | 3,609 / 3,609 | 1,418–2,847 | 2.05 ms |
| First candidate | 60.015 | 44.02 | 49.70 | 3,607 / 3,607 | 1,348–2,805 | 1.87 ms |
| Reverse candidate | 60.030 | 41.64 | 46.50 | 3,608 / 3,607 | 1,522–2,794 | 1.76 ms |
| Reverse control | 60.099 | 41.83 | 46.44 | 3,612 / 3,611 | 1,315–2,836 | 2.29 ms |

The candidate delivered all 80 changes in the warmed authored input
probe, with 8.56 ms median and 16.11 ms 95th-percentile key-to-draw-list
timings.

The change is retained for tying memory publication to the events that
can change the drives and reducing warmed core CPU time at offset 4.
The first desktop pair used 1.77 more worker CPU seconds. The reverse
pair used 0.19 fewer. The two pairs establish sustained native delivery
at the default offset and show mixed CPU results.

### Motherboard ownership of PPU address/data drives

The PPU publishes an optional AD byte alongside its strobes and upper
address. A byte represents a low-address or write-data drive. With no
byte, the motherboard releases the PPU's drive so a memory read can
drive AD. The motherboard owns both driver handles and passes the
previously settled AD bus to the PPU when advancing its clock. The PPU
no longer stores either a bus reference or a driver for this port.

Raster and reset publication, the transparent ALE path, CIRAM write
closure, and read overlap retain their existing order. The PPU still
checks the settled masks at its read points so undefined bytes carry
the same fault diagnostics.

All 389 fixture-enabled Release tests passed. Render, transfer, and
rendering-time PPUDATA reads matched 588 canonical checkpoints across
four startup alignments. Digital video and WAV hashes matched at each
alignment, and native AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Two pairs per workload at the default startup offset used opposite run
orders. Each fresh process warmed up for 768 million transitions and
measured 384 million. Bare-board median throughput rose from 85.74 to
88.62 million transitions/s, and median calling-thread CPU time fell
from 4.50 to 4.34 seconds. Complete-machine median throughput moved from
76.80 to 76.37 million/s and median calling-thread CPU time went from
5.02 to 5.04 seconds. The complete-machine pairs went in opposite
directions. The older control harness ran the same default alignment
but omitted the offset from its output. The extra output formatting
allocated 24 bytes in the candidate harness. Collection counts matched.

The first attempted offset-4 comparison was discarded because the
older control harness ignored the offset. The rerun used the exact same
harness binary with each core DLL and checked the reported offset. Both
complete-machine pairs favored the candidate. Median throughput rose
from 72.35 to 74.80 million transitions/s and median calling-thread CPU
time fell from 5.33 to 5.14 seconds. Allocation and collection counts
matched.

#### Cold desktop startup

In the first Windows local NROM pair opening throughput was 40.94
and 40.91 million transitions/s. Readiness was 1,121 and 1,149 ms after
managed entry. The first frame was observed 354 and 344 ms after
readiness. In the reverse pair opening throughput moved from 40.95 to
40.92 million/s, readiness from 1,135 to 1,115 ms, and the first frame
was observed 338 ms after readiness in both runs. Worst opening poll
deficit across the four runs was 203–214 ms. Each run reported zero
video transport drops and zero SDL input shortfalls. The SDL counter
describes stream input requests.

#### Sustained desktop delivery

All four Windows runs held native speed after 12 simulated seconds
of warmup. They had zero SDL shortfalls, PCM skips, audio queue
overruns and video transport drops. Three runs recorded one frame
omission each. The first control recorded zero.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| First control | 60.061 | 43.34 | 48.11 | 3,610 / 3,609 | 1,362–2,853 | 1.92 ms |
| First candidate | 60.017 | 44.83 | 50.16 | 3,607 / 3,606 | 1,495–2,856 | 2.00 ms |
| Reverse candidate | 60.016 | 43.06 | 48.42 | 3,607 / 3,606 | 1,569–2,807 | 2.01 ms |
| Reverse control | 60.028 | 42.59 | 48.36 | 3,608 / 3,607 | 1,398–2,828 | 2.26 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw list was 9.39 ms at the median and 16.90 ms at the 95th percentile.

The ownership change is retained for the simpler PPU interface and the
warmed bare-board and offset-4 complete-machine improvement. At the
default desktop alignment the worker used 1.48 and 0.47 more CPU seconds
over roughly 60 seconds. Both pairs met the sustained delivery checks.

### Explicit CPU data sampling in the PPU

The motherboard now passes the CPU bus only to the PPU operations
that can sample it. The raster clock and CPU-port closure see the
previous settled sample. The selected `$2000` write sees the sample
after CPU data resolution, so partial drive or unknown bits still
cannot latch control. The PPU stores neither CPU nor AD bus references.
The motherboard continues to own resolution and fault metadata for
both buses.

All 389 fixture-enabled Release tests passed, including the partial
drive, reset, and horizontal-copy `$2000` timing cases. All 588
render, transfer, and rendering-time `$2007` checkpoints matched the
canonical core. Digital video and WAV hashes matched at four startup
alignments, and native AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Two pairs per workload ran in opposite order at the default alignment.
The harness binary was identical across builds. Each process warmed up
for 768 million transitions and measured 384 million. Bare-board median
throughput moved from 90.13 to 87.92 million transitions/s and median
calling-thread CPU time from 4.27 to 4.38 seconds. The bare-board
ranges overlapped. Complete-machine median throughput stayed at
77.56 and 77.55 million/s, with calling-thread CPU time of 4.95 and
4.98 seconds. Allocation and collection counts matched.

#### Cold desktop startup

The Windows local NROM pair used the default alignment and the same
immediate tiering configuration. Opening throughput was 40.87 and
40.91 million transitions/s. Readiness was 1,120 and 1,138 ms after
managed entry. The first frame was observed 352 and 346 ms after
readiness. Worst opening poll deficit was 219 and 215 ms. Both
runs reported zero SDL stream input shortfalls and video transport
drops.

#### Sustained desktop delivery

The pair held native speed after 12 simulated seconds of warmup. Both
runs reported zero SDL stream input shortfalls, PCM skips, audio queue
overruns, and video transport drops. The control recorded one frame
omission and the candidate recorded zero.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.002 | 43.70 | 48.83 | 3,606 / 3,605 | 1,327–2,809 | 2.58 ms |
| Candidate | 60.006 | 43.91 | 49.08 | 3,606 / 3,606 | 1,464–2,833 | 2.20 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw-list timing was 9.01 ms at the median and 16.26 ms at the 95th
percentile. The change was retained for explicit sampling order and
removal of the PPU's last stored bus reference. The bare-board median
CPU cost increased. The warmed complete-machine and native desktop
comparisons were close.

### Motherboard ownership of the CPU write drive

The RP2A03G receives the previously settled CPU bus when closing a
cycle. It returns the optional write byte when publishing a strobe.
The motherboard applies the byte or releases the write drive before
resolving the next transfer. CPU and DMA reads check the same settled
bits and preserve the original undefined-read diagnostics. APU status
still uses the internal data path, including the qualified WRAM D5
sample for the overlapping OAM read.

The motherboard owns the bus and driver references for both chips.
It settles the drivers and retains completed CPU transfers.

All 389 fixture-enabled Release tests passed, including OAM and DMC
DMA overlaps, CPU open-bus reads, and write contention. The candidate
matched all 588 canonical render, transfer, and rendering-time `$2007`
checkpoints and the digital video and WAV hashes across all four
startup alignments. Native AccuracyCoin matched 147/147 with zero
skips.

The first candidate returned a nullable outgoing byte alongside the
strobe flag. Two interleaved default-alignment pairs put the bare-board
median at 85.51 versus 91.78 million transitions/s for the control.
Median calling-thread CPU time rose from 4.20 to 4.50 seconds over the
same 384 million transitions. The complete-machine comparison was much
closer at 78.44 versus 77.89 million transitions/s. This prompted a
separate trial of a driver supplied only when publishing the strobes.

#### Warmed headless execution

Two three-build rounds ran the bare-board workload in opposite order
at the default alignment. The harness used the same benchmark source.
Each process warmed up for 768 million transitions and measured 384
million.

| Bare-board build | Median throughput (million transitions/s) | Median calling-thread CPU (seconds) |
| --- | ---: | ---: |
| Control | 89.28 | 4.320 |
| Nullable drive return | 88.25 | 4.367 |
| Driver supplied at publication | 87.98 | 4.383 |

The first trial's larger CPU cost did not reproduce in this comparison.
The three-build comparison did not isolate a cause for the first gap.
In two complete-machine pairs the driver-argument candidate moved from
80.16 to 76.52 million transitions/s at the median, with calling-thread
CPU rising from 4.80 to 5.03 seconds. Both pairs favored the control.

The follow-up complete-machine comparison verified the same harness
binary hash across all three builds and reversed the run order.

| Complete-machine build | Median throughput (million transitions/s) | Median calling-thread CPU (seconds) |
| --- | ---: | ---: |
| Control | 74.51 | 5.188 |
| Nullable drive return | 77.92 | 4.945 |
| Driver supplied at publication | 77.09 | 5.000 |

The control moved by more than the difference between the two
candidates across rounds. Both candidates are functionally qualified.
The retained nullable return exposes the CPU's output as a value and
puts driver mutation and resolution under motherboard ownership.

#### Cold desktop startup

The two local NROM pairs comparing the retained candidate and control
opened at 40.90–40.94 million transitions/s. In the first pair readiness
was 1,117 ms in both builds. The first frame was observed 348 and 344 ms
after readiness. In the reverse pair readiness moved from 1,137 to
1,114 ms, and the first frame was observed after 347 and 339 ms.
All four runs reported zero SDL input shortfalls and zero video
transport drops. SDL measures stream input requests.

#### Sustained desktop delivery

The retained and control builds were measured after 12 simulated seconds
of warmup. All four windows held native pacing with zero SDL shortfalls,
PCM skips, audio queue overruns, and video transport drops.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| First control | 60.084 | 42.97 | 47.92 | 3,611 / 3,610 | 1,360–2,831 | 2.04 ms |
| First nullable candidate | 60.018 | 43.52 | 49.25 | 3,607 / 3,606 | 1,301–2,886 | 2.20 ms |
| Reverse nullable candidate | 60.000 | 44.14 | 49.50 | 3,606 / 3,606 | 1,360–2,838 | 2.04 ms |
| Reverse control | 60.089 | 42.80 | 47.83 | 3,611 / 3,611 | 1,311–2,881 | 1.84 ms |

The nullable candidate delivered all 80 warmed input changes. Key to
updated draw list was 8.94 ms at the median and 16.01 ms at the 95th
percentile. Worker CPU time rose by 0.55 and 1.34 seconds in the two
pairs. The driver-argument candidate also held native speed with zero
SDL shortfalls and video drops in its separate 60-second pair. It used
43.39 worker CPU seconds against 42.98 for its control. The retained
source rebuilt to the same core binary hash used in qualification.

### Full-byte drives as bus values

Each data bus stores the chip drive and the external full-byte drive
as optional bytes. A missing byte represents release. This replaces
four connected driver objects and leaves a single production driver
for the controller's D0–D4 output. Masked fixture drives still enter
the same resolution rules as the full-byte sources. A mask change or
byte change leaves the old settled sample available until resolution.

The PPU can settle directly when at most one full-byte source is
active and there are no masked sources. The general resolution path
combines the full bytes with masked drives, including unknown bits and
qualified low-dominant contention. A focused test exercises both full
bytes with a masked unknown bit and checks subsequent open-bus
retention.

All 390 fixture-enabled Release tests passed. Canonical comparison
matched 588 render, transfer, and rendering-time `$2007` checkpoints.
Digital video and WAV hashes matched at every startup alignment, and
native AccuracyCoin matched 147/147 with zero skips.

The first trial stored both drives as nullable bytes. At the default
alignment, two interleaved bare-board pairs moved from 89.53 to 83.66
million transitions/s at the median. Calling-thread CPU went from
4.29 to 4.59 seconds. The complete-machine median moved from 75.25
to 71.48 million/s, with calling-thread CPU rising from 5.11 to 5.39
seconds. A second version kept the optional-byte interface and stored
release as a named value outside the byte range.

The nullable trial's cold Windows pair opened at 40.94 million
transitions/s in both builds. The candidate reached readiness 33 ms
later. Both runs reported zero SDL shortfalls. The separate sustained
windows lasted 60.019 and 60.023 seconds after 12 simulated seconds
of warmup. Both held native pacing and submitted all 3,607 generated
frames with zero SDL shortfalls, audio queue overruns, or video
transport drops. Worker CPU time was 45.03 and 44.83 seconds. Sampled
PCM depth was 1,431–2,859 and 1,327–2,835. The worst poll deficit
was 1.90 and 3.29 ms.

#### Warmed headless execution

The follow-up used a byte-identical harness for all three cores. Each
run warmed up for 768 million transitions and measured 384 million.
The two rounds per workload used opposite run orders at the default
alignment.

| Bare-board build | Median throughput (million transitions/s) | Median calling-thread CPU (seconds) |
| --- | ---: | ---: |
| Control | 85.83 | 4.469 |
| Nullable storage | 83.45 | 4.625 |
| Named release value | 87.30 | 4.414 |

| Complete-machine build | Median throughput (million transitions/s) | Median calling-thread CPU (seconds) |
| --- | ---: | ---: |
| Control | 75.60 | 5.094 |
| Nullable storage | 72.40 | 5.320 |
| Named release value | 77.10 | 4.992 |

The named release value used less calling-thread CPU in both orders
for both workloads. Allocation and collection counts matched within
each workload.

#### Cold desktop startup

In the Windows pair for the named release value, the control opened at
40.94 and the candidate at 41.36 million transitions/s. Readiness was
1,128 and 1,176 ms after managed entry. The first frame was observed
339 and 352 ms after readiness. Both runs reported zero SDL input
shortfalls and zero video transport drops. The SDL measure describes
the stream's input.

#### Sustained desktop delivery

The named release value and control held native pacing in the Windows
pair after 12 simulated seconds of warmup. Both runs reported zero SDL
input shortfalls, skipped PCM, queue overruns, and video transport drops.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.001 | 45.14 | 50.55 | 3,606 / 3,605 | 1,372–2,858 | 2.24 ms |
| Named release value | 60.098 | 42.80 | 48.16 | 3,611 / 3,611 | 1,433–2,837 | 2.12 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw list was 9.43 ms at the median and 15.62 ms at the 95th percentile.
The named release value was retained for direct source ownership and
the repeated warmed headless improvement. The desktop measurements
cover one pair for this representation.

### Controller drive as a CPU bus value

The CPU bus stores the selected controller's D0 as a serial bit or
release. A selected port also drives D1–D4 low, including a port with
no connected pad. The motherboard qualifies the D0–D4 override for
program ROM and controller DMA overlap. Retention takes the override
from the bus's controller value and refreshes only known driven bits.
All production drive sources are now values. The generic masked driver
objects are used by the validation fixtures.

The controller-retention test checks that a qualified D0 conflict can
refresh from the controller while an unresolved D1 retains its prior
value. All 390 fixture-enabled Release tests passed. All 588 canonical
checkpoints and digital video and WAV hashes matched across startup
alignments. Native AccuracyCoin matched 147/147 with zero skips.

The headless benchmark accepts `--poll-controller` after the startup
offset. It selects the authored NROM that continuously polls the first
port and records the selected workload in the CSV.

#### Warmed headless execution

Two pairs per workload used opposite run orders at the default startup
alignment. The harness binary was identical across builds. Each process
warmed up for 768 million transitions and measured 384 million.

| Workload | Median throughput, control to candidate (million transitions/s) | Median calling-thread CPU, control to candidate (seconds) |
| --- | ---: | ---: |
| Bare board | 85.21 to 88.03 | 4.508 to 4.383 |
| Complete machine | 77.15 to 76.70 | 4.977 to 5.008 |
| Complete machine, controller polling | 71.00 to 69.65 | 5.414 to 5.492 |

Both bare-board pairs favored the candidate. Each complete-machine
workload had one CPU result in each direction. Allocation and collection
counts matched within each workload.

#### Cold desktop startup

The Windows local NROM pair opened at 40.90 and 40.89 million
transitions/s. Readiness was 1,108 and 1,129 ms after managed entry.
The first frame was observed 336 and 351 ms after readiness. Both runs
reported zero SDL stream input shortfalls and video transport drops.

#### Sustained desktop delivery

Both builds held native speed after 12 simulated seconds of warmup and
reported zero SDL input shortfalls, skipped PCM, queue overruns, and
video transport drops. Each window recorded one frame omission.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.034 | 43.06 | 48.39 | 3,608 / 3,608 | 1,324–2,797 | 2.03 ms |
| Candidate | 60.083 | 42.02 | 46.77 | 3,611 / 3,610 | 1,374–2,812 | 2.27 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw-list timing was 9.26 ms at the median and 16.53 ms at the 95th
percentile. The change was retained for removing the last production
driver object and keeping controller drive and conditional retention
in one place. Polling performance varied between headless pairs.

### Masked drive injection in validation fixtures

The test project now owns masked driver objects and combines their
high, low, and undefined bit masks. The production bus accepts those
masks through an optional fixture input and applies the same contention,
retention, and undefined-bit rules to the combined drives. With no
fixture attached, the production resolver uses its fixed drive values
directly. Moving the fixture network removes 31 production lines.

All 390 fixture-enabled Release tests passed, including the injected
contention, transparent ALE, and undefined-write cases. All 588 canonical
checkpoints and the digital video and WAV hashes matched at four startup
alignments. Native AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Two pairs per workload used opposite run orders and the same harness
binary at the default alignment. Each process warmed up for 768 million
transitions and measured 384 million.

| Workload | Median throughput, control to candidate (million transitions/s) | Median calling-thread CPU, control to candidate (seconds) |
| --- | ---: | ---: |
| Bare board | 87.53 to 86.05 | 4.391 to 4.469 |
| Complete machine, controller polling | 70.90 to 72.75 | 5.430 to 5.273 |

Both bare-board pairs favored the control. Both polling pairs favored
the candidate. The measured ranges overlapped on the bare board.
Allocation and collection counts matched within each workload.

#### Cold desktop startup

One Windows pair with a local NROM opened at 40.91 and 40.92 million
transitions/s. Readiness was 1,109 and 1,135 ms after managed entry.
The first frame was observed 337 and 343 ms after readiness. Both
runs reported zero SDL input shortfalls and video transport drops.

#### Sustained desktop delivery

Both builds held native speed after 12 simulated seconds of warmup.
Each window recorded one frame omission and zero SDL input shortfalls,
PCM skips, queue overruns, and video transport drops.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.050 | 43.20 | 48.20 | 3,609 / 3,608 | 1,388–2,878 | 2.09 ms |
| Candidate | 60.044 | 41.81 | 46.81 | 3,608 / 3,608 | 1,428–2,856 | 2.09 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw-list timing was 9.51 ms at the median and 15.78 ms at the 95th
percentile. The change was retained for simpler production ownership
and better controller-polling CPU time. The bare-board slowdown and
single-pair desktop comparison are recorded separately.

### Settled bus samples at RAM write closure

WRAM and CIRAM each own the pending physical address and return it
when the write window closes. A named sentinel represents an empty
window. The motherboard reads the previous settled CPU or PPU bus,
checks that the byte is fully known, and writes it at the returned
address. RAM exposes indexed bytes and the pending window as separate
operations. At ALE capture, the old CIRAM write still closes before
the low address changes. The fault test now retries settlement after
an undefined sample and checks that the consumed window cannot replay.

All 390 fixture-enabled Release tests passed, including address changes
during a held write, write faults, and reset cancellation. The three
canonical workloads matched all 588 checkpoints across four startup
alignments. Digital video and WAV hashes matched at each alignment,
and native AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Two pairs per workload used opposite run orders and the same harness
binary at the default alignment. Each run warmed up for 768 million
transitions and measured 384 million. The authored polling workload
repeatedly writes WRAM while the renderer runs.

| Workload | Median throughput, control to candidate (million transitions/s) | Median calling-thread CPU, control to candidate (seconds) |
| --- | ---: | ---: |
| Bare board | 87.50 to 85.40 | 4.406 to 4.516 |
| Complete machine, controller polling | 72.03 to 72.17 | 5.344 to 5.320 |

Both bare-board CPU results favored the control. Both complete-machine
CPU results favored the candidate by small amounts. Allocation and
collection counts matched within each workload.

#### Cold desktop startup

The Windows local NROM pair opened at 40.92 and 40.94 million
transitions/s. Readiness was 1,116 and 1,114 ms after managed entry. The
first frame was observed 341 and 346 ms after readiness. Both runs
reported zero SDL input shortfalls and video transport drops.

#### Sustained desktop delivery

Both runs held native speed after 12 simulated seconds of warmup.
Each recorded one frame omission and zero SDL input shortfalls, skipped
PCM, queue overruns, and video transport drops.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.084 | 42.48 | 47.50 | 3,611 / 3,610 | 1,505–2,790 | 2.12 ms |
| Candidate | 60.050 | 41.48 | 46.73 | 3,609 / 3,608 | 1,374–2,849 | 2.25 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw-list timing was 9.83 ms at the median and 15.86 ms at the 95th
percentile. The change was retained for direct RAM operations and one
owner for bus validation. The bare-board tradeoff and single-pair
desktop comparison are recorded separately.

### Cartridge selection during PPU memory settlement

PPU data settlement uses the current A13 level to select CIRAM through
the cartridge's nametable mapping. A CIRAM write holds the mapped
address. The other paths close the pending write before sampling CIRAM
or CHR ROM. Each path publishes one optional read byte to the bus.
CIRAM mapping uses the cartridge that selected it. The diagnostic
CIRAM address remains available when observing an empty cartridge slot.
Address capture and the two reads on a newly asserted overlap retain
their order.

All 390 fixture-enabled Release tests passed, including the four NROM
wirings and the held-read overlap. The render, transfer and
rendering-time `$2007` workloads matched all 588 canonical checkpoints
across four startup alignments. Digital video and WAV hashes matched at
each alignment, and native AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Two pairs per workload used opposite orders and the same harness binary
at the default startup alignment. Each run warmed up for 768 million
transitions and measured 384 million.

| Workload | Median throughput, control to candidate (million transitions/s) | Median calling-thread CPU, control to candidate (seconds) |
| --- | ---: | ---: |
| Bare board | 87.10 to 88.01 | 4.438 to 4.367 |
| Complete machine, controller polling | 71.79 to 73.36 | 5.336 to 5.250 |

Both bare-board pairs used less calling-thread CPU. One complete-machine
pair used less CPU and the other tied. Allocation and collection counts
matched within each workload.

#### Cold desktop startup

The Windows local NROM pair opened at 40.92 and 40.90 million
transitions/s. Readiness was 1,119 and 1,132 ms after managed entry.
The first frame was observed 342 and 348 ms after readiness. Both
runs reported zero SDL stream input shortfalls and transport drops.

#### Sustained desktop delivery

Both builds held native speed after 12 simulated seconds of warmup.
Both reported zero SDL input shortfalls, PCM skips, queue overruns,
video transport drops, and frame omissions.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.091 | 42.22 | 47.36 | 3,612 / 3,611 | 1,354–2,838 | 1.95 ms |
| Candidate | 60.016 | 42.14 | 46.97 | 3,607 / 3,607 | 1,269–2,881 | 3.44 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw-list timing was 9.11 ms at the median and 16.37 ms at the 95th
percentile. The change was retained for the unified read drive and
lower warmed CPU time. The desktop comparison covers one pair.

### CPU external data from the decoded memory range

The settled CPU memory range now selects a single optional external
data byte. A WRAM read fetches the mirrored byte. A PPU register read
uses the value supplied by the CPU port, and a selected NROM PRG range
supplies data even during a CPU write. Write-window closure and PPU port
settlement precede publication. Controller drive and qualified
contention are resolved after publication, before the selected `$2000`
write can latch. The diagnostic range selections still describe the
settled address.

All 390 fixture-enabled Release tests passed, including the CPU address
decode, WRAM mirror, PPU register closure, and NROM contention cases.
The render, transfer and rendering-time `$2007` workloads matched all
588 canonical checkpoints across four startup alignments. Digital video
and WAV hashes matched at each alignment, and native AccuracyCoin
matched 147/147 with zero skips.

The first version used a switch over the decoded range. Two interleaved
bare-board pairs gave medians of 90.58 and 87.15 million transitions/s,
with calling-thread CPU of 4.22 and 4.42 seconds. The polling-machine
medians were 70.54 and 73.16 million/s with CPU of 5.46 and 5.26 seconds.
The revised version still publishes one optional byte and uses the
existing selection predicates for its two memory sources.

The switch trial's Windows pair opened at 40.93 and 40.92 million
transitions/s. Readiness was 1,123 and 1,129 ms after managed entry.
Both runs had zero SDL input shortfalls and video transport drops.
The separate sustained windows lasted 60.077 and 60.017 seconds after
12 simulated seconds of warmup. Both held native speed, with worker CPU
of 41.69 and 41.83 seconds and zero SDL shortfalls, queue overruns, or
video transport drops. The candidate delivered all 80 warmed inputs.

#### Warmed headless execution

The three-build rerun used a byte-identical harness, default startup
alignment, and both run orders. Each trial warmed up for 768 million
transitions and measured 384 million.

| Bare-board build | Median throughput (million transitions/s) | Median calling-thread CPU (seconds) |
| --- | ---: | ---: |
| Control | 89.67 | 4.305 |
| Switch | 87.03 | 4.445 |
| Conditional selection | 88.54 | 4.352 |

| Complete machine, controller polling | Median throughput (million transitions/s) | Median calling-thread CPU (seconds) |
| --- | ---: | ---: |
| Control | 73.31 | 5.234 |
| Switch | 70.80 | 5.445 |
| Conditional selection | 73.57 | 5.234 |

The switch's first polling improvement did not repeat. The conditional
form was close to the control on both workloads. Allocation and
collection counts matched within each workload.

#### Cold desktop startup

The conditional version's Windows pair opened at 40.94 and 40.92
million transitions/s for control and candidate respectively. Readiness
was 1,119 and 1,112 ms after managed entry. The first frame was observed
340 and 334 ms after readiness. Both runs reported zero SDL input
shortfalls and video transport drops.

#### Sustained desktop delivery

The conditional version and control held native speed after 12 simulated
seconds of warmup. Both reported zero SDL input shortfalls, skipped PCM,
queue overruns, and video transport drops.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.054 | 40.77 | 45.98 | 3,609 / 3,609 | 1,467–2,872 | 1.90 ms |
| Conditional selection | 60.014 | 41.42 | 46.22 | 3,607 / 3,606 | 1,192–2,799 | 1.98 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw list was 8.75 ms at the median and 16.18 ms at the 95th percentile.
The conditional version was retained for one external publication and
similar warmed core and desktop results. In this desktop pair it used
0.66 more worker CPU seconds.

### Direct resolution for a lone full-byte source

The earlier single-driver CPU trial walked a collection of driver
objects. Both buses now expose their full-byte sources directly. When
there is at most one full-byte source and there are no controller or
injected drives, the bus settles the byte directly. A released CPU bus
retains the previous byte. A released PPU bus has no known bits.
Contention and partial drives still use the bitwise resolver. Focused
tests cover both retention rules and a driven zero byte.

All 392 fixture-enabled Release tests passed. The render, transfer and
rendering-time `$2007` workloads matched all 588 canonical checkpoints.
Digital video and WAV hashes matched at four startup alignments, and
native AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Two pairs per workload at the default alignment ran in opposite order
using the same harness binary. Each warmed up for 768 million
transitions and measured 384 million.

| Workload | Median throughput, control to candidate (million transitions/s) | Median calling-thread CPU, control to candidate (seconds) |
| --- | ---: | ---: |
| Bare board | 90.24 to 91.86 | 4.273 to 4.195 |
| Complete machine, controller polling | 74.14 to 74.41 | 5.195 to 5.156 |

Both bare-board pairs favored direct settlement. The polling-machine
CPU and throughput results went in opposite directions across orders.
Allocation and collection counts matched within each workload.

#### Cold desktop startup

In the Windows local NROM pair, opening throughput was 40.89 and 40.93
million transitions/s. Readiness was 1,114 and 1,140 ms after managed
entry. The first frame was observed 346 and 338 ms after readiness.
Both launches reported zero SDL input shortfalls and transport drops.

#### Sustained desktop delivery

Both Windows runs held native speed after 12 simulated seconds of
warmup. Each recorded one frame omission and zero SDL input shortfalls,
PCM skips, queue overruns, and video transport drops.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.067 | 41.22 | 46.50 | 3,610 / 3,609 | 1,464–2,843 | 2.03 ms |
| Candidate | 60.040 | 42.11 | 46.97 | 3,608 / 3,608 | 1,512–2,846 | 2.22 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw list was 9.42 ms at the median and 15.46 ms at the 95th percentile.
Direct settlement was retained for the shared resolution rule and the
repeatable bare-board improvement. The Windows pair used 0.89 more
worker CPU seconds with the candidate.

### Bus retention without resettlement

Retention refreshes only bits that were both known and driven in the
closing sample. The open portion of the settled byte uses retained
data only on undriven bits, so retention alone leaves that sample valid.
A changed driver or contention mask still calls for resolution. The
tests cover a controller bit whose retained value differs from the
driven sample, as well as a driver release already pending when the
closing sample refreshes retention.

All 393 fixture-enabled Release tests passed. All 588 canonical
render, transfer, and rendering-time `$2007` checkpoints matched. The
digital video and WAV hashes matched across four startup alignments.
Native AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Two pairs per workload ran in opposite order with the same benchmark
binary and default alignment. Each process warmed up for 768 million
transitions and measured 384 million.

| Workload | Median throughput, control to candidate (million transitions/s) | Median calling-thread CPU, control to candidate (seconds) |
| --- | ---: | ---: |
| Bare board | 90.64 to 90.11 | 4.250 to 4.273 |
| Complete machine, controller polling | 74.35 to 74.38 | 5.156 to 5.109 |

Both workloads had one CPU result in each direction. Allocation and
collection counts matched within each workload.

#### Cold desktop startup

In the Windows local NROM pair, opening throughput was 40.94 and 40.92
million transitions/s. Readiness was 1,111 and 1,146 ms after managed
entry. The first frame was observed 339 and 337 ms after readiness.
Both launches reported zero SDL stream input shortfalls and video
transport drops.

#### Sustained desktop delivery

Both Windows runs held native speed after 12 simulated seconds of
warmup. Both generated and submitted every frame counted in their
measurement windows and reported zero SDL input shortfalls, PCM skips,
queue overruns, and video transport drops.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.089 | 41.50 | 46.06 | 3,611 / 3,611 | 1,453–2,823 | 3.19 ms |
| Candidate | 60.076 | 41.67 | 47.08 | 3,610 / 3,610 | 1,346–2,826 | 2.04 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw-list timing was 8.56 ms at the median and 15.85 ms at the 95th
percentile. The update was retained for the explicit separation of
retention from settlement. The headless and desktop comparisons show
small differences.

### Shared phase values during board clock advancement

The board calculates the ending CPU phase once. Closing-transfer
qualification, NMI sampling, and CPU clock advancement use that value.
CPU cycle closure still advances DMA and the APU before publishing the
next bus cycle. The board reads the PPU dot boundary once for both
raster advancement and memory publication. A CPU-port read restart
can still publish PPU memory between dots.

All 393 fixture-enabled Release tests passed. All 588 canonical
render, transfer, and rendering-time `$2007` checkpoints matched. Digital
video and WAV hashes matched across four startup alignments, and native
AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Two pairs per workload ran in opposite order with the same harness
binary at the default startup alignment. Each warmed up for 768 million
transitions and measured 384 million.

| Workload | Median throughput, control to candidate (million transitions/s) | Median calling-thread CPU, control to candidate (seconds) |
| --- | ---: | ---: |
| Bare board | 92.25 to 90.53 | 4.180 to 4.250 |
| Complete machine, controller polling | 73.98 to 73.84 | 5.188 to 5.203 |

Each workload favored the candidate in one order and the control in the
other. Allocation and collection counts matched within each workload.

#### Cold desktop startup

The Windows local NROM pair opened at 40.90 and 40.93 million
transitions/s. Readiness was 1,105 and 1,128 ms after managed entry. The
first frame was observed 358 and 346 ms after readiness. Both reported
zero SDL input shortfalls and video transport drops.

#### Sustained desktop delivery

Both runs held native speed after 12 simulated seconds of warmup. Both
reported zero SDL input shortfalls, PCM skips, queue overruns, and video
transport drops.

| Build | Wall seconds | Worker CPU seconds | Process CPU seconds | Generated / submitted frames | Sampled queued PCM range | Worst poll deficit |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control | 60.097 | 41.81 | 47.25 | 3,612 / 3,611 | 1,318–2,845 | 2.26 ms |
| Candidate | 60.030 | 42.17 | 47.55 | 3,608 / 3,607 | 1,548–2,884 | 2.17 ms |

The candidate delivered all 80 warmed input changes. Key to updated
draw-list timing was 8.40 ms at the median and 16.74 ms at the 95th
percentile. The phase handoff was retained for using one ending phase
across the operations that depend on it. The headless results varied
by run order, and the single desktop pair used 0.36 more worker CPU
seconds with the candidate.

### Live CPU status from PPU dot advancement

A PPU dot returns an optional updated CPU status byte. The PPU owns
the held `$2002` check and the sprite-bit refresh at the end of the dot.
The motherboard publishes the returned byte before settling PPU memory.
The focused test holds `$2002` across a sprite-zero comparison and
checks that the hit bit appears on the following dot. The dot fixture
applies this returned byte in the same order as the board.

All 394 fixture-enabled Release tests passed. The three differential
workloads matched all 588 canonical checkpoints across four startup
alignments. Digital video and WAV hashes matched at each alignment,
and native AccuracyCoin matched 147/147 with zero skips.

#### Warmed headless execution

Each process warmed up for 768 million transitions and measured 384
million at the default startup alignment. Both builds used the same
harness binary. The two bare-board pairs used opposite orders and had
median throughput of 89.04 and 90.23 million transitions/s. Median
calling-thread CPU time was 4.31 and 4.28 seconds. One pair favored
each build.

The first two polling-machine pairs measured control CPU times of 5.39
and 5.41 seconds and candidate times of 6.08 and 5.34 seconds. In the
repeat with opposite orders, median CPU time was 5.42 seconds for
control and 5.37 seconds for the candidate. The slower candidate result
did not recur. Throughput changed direction with run order.

#### Cold desktop startup

The Windows local NROM pair opened at 40.48 and 40.45 million
transitions/s. Readiness was 1,120 and 1,123 ms after managed entry.
The first frame was observed 337 and 344 ms after readiness. Both
reported zero SDL input shortfalls and transport drops. Peak sampled
PCM depth in the opening window was 4,138 and 4,893 samples.

#### Sustained Windows desktop delivery

The same local NROM ran at native pace. Each measurement began after
12 simulated seconds of warmup.

| Measure | Control | Dot status publication |
| --- | ---: | ---: |
| Measured elapsed time (s) | 60.050 | 60.097 |
| Equivalent transitions/s (millions) | 42.954 | 42.954 |
| Emulation-thread CPU (s) | 41.234 | 40.984 |
| Process CPU (s) | 46.844 | 47.453 |
| Frames generated / submitted | 3,609 / 3,608 | 3,612 / 3,611 |
| Video omission counter | 1 | 0 |
| Sampled PCM depth (samples) | 1,377–2,861 | 1,483–2,854 |
| Worst poll pacing deficit (ms) | 2.80 | 2.24 |

Both runs reported zero video transport drops, skipped PCM, queue
overruns and SDL-estimated input shortfalls. Audible underruns require
independent observation. A separate warmed input trial delivered 80
keyboard events with 8.77 ms median and 16.14 ms p95 from key to draw-list
submission. The evidence supports keeping the ownership change.

### External transfer completion from CPU cycle advancement

The CPU reports whether the just-closed cycle completed an external transfer
as the result of advancing its clock phase. Previously the clock method reset
a mutable flag that the write, read, and DMA paths set at different depths.
The board still uses the closing cycle's selections and refreshes bus retention
after the PPU has sampled the old data. An ordinary or held `$4015` read uses
the internal latch and reports no external transfer. A DMA transfer can still
report completion while the CPU reads the internal status port.

The directed `$4015` test now drives different external data through cycle
closure and verifies that the former retained byte survives when the drive
is released. The change adds three CPU source lines and removes the mutable
completion flag. All 394 fixture-enabled Release tests passed with zero
skips, all 588 differential checkpoints matched, and the video and WAV
output matched at all four startup alignments. Native AccuracyCoin remained
147/147 with zero skips. See the [architecture review](TurboArchitecture.md)
for the remaining state boundaries and performance measurements.

### Production source size

Counts cover tracked C# source under `src`, including comments and
blank lines. Build output and tests are outside that scope. Machine
API counts the files at the core project root. Board and bus code
counts `Hardware` outside the CPU, PPU, and APU directories.

| Project or core subsystem | Canonical `cc27e0fe` | Continuation start `e8a0979f` | Architecture review |
| --- | ---: | ---: | ---: |
| **Core total** | **5,983** | **5,417** | **5,354** |
| CPU | 1,650 | 1,659 | 1,641 |
| PPU | 1,366 | 1,362 | 1,322 |
| APU | 789 | 789 | 789 |
| Board and bus code | 642 | 603 | 542 |
| Machine API | 706 | 645 | 660 |
| Cartridge | 215 | 215 | 215 |
| Observation | 615 | 144 | 185 |
| Desktop | 1,628 | 1,015 | 1,747 |
| Presentation | 1,255 | 746 | 776 |
| CLI | 251 | 187 | 187 |
| **Production total** | **9,117** | **7,365** | **8,064** |

The continuation shrank the board and bus code through direct memory
addressing and controller state. Desktop source grew as live audio,
fullscreen, playback controls and gamepad support were added. Core source
review and final acceptance remain with the owner.
