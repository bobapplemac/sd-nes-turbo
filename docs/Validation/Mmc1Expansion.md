# MMC1 development qualification

The optimized board derives its cartridge behavior from canonical SD-NES
`e56d3e8b4f19fa75186abf388a6c1c3268431e86`. That revision documents the
[NES 2.0 geometry and chip evidence](https://github.com/bobapplemac/sd-nes/blob/e56d3e8b4f19fa75186abf388a6c1c3268431e86/docs/Hardware/Mmc1Expansion.md).
The admitted configurations are SEROM with fixed PRG, SLROM with banked PRG,
and SKROM with banked PRG and 8 KiB of battery RAM. The RAM chip is modeled
in memory. This reference does not persist it to disk.

The accelerated schedule closes mapper writes at the M2 strobe using the
last settled CPU bus value. It supplies mapped PRG data only on reads,
applies bank selection to PPU pattern reads, and supplies CIRAM A10 from
the mapper. The register state survives console warm reset.

Windows x64 Release qualification used .NET SDK 10.0.401. All 400 cases
passed with zero skips, including 2,560,000 CPU vector scenarios, the
configured Blargg fixtures, local NROM checks, and six MMC1 cases. The
production CLI independently returned 147/147 with zero skips in full
AccuracyCoin, with the historical result-page SHA-256
`124274efa1417246fe56520954158b0e833417009e37b6793e43ebe2890f0846`.
The desktop project built with zero warnings or errors.

Independently built canonical and Turbo probes matched all 588 historical
NROM checkpoints. On the owner's prepared Tetris SEROM image (SHA-256
`ddb876c302cfd4ee19fabff8e3ede0b6801ded70c49980d1682a32d352953082`),
they matched 492 timed checkpoints through edge 8,000,000 across startup
offsets 0, 2, 4, and 6. The comparison includes CPU bus, PPU transactions,
memory effects, digital pixels, and DAC levels. A separate cold-boot
test matched canonical frame 11, edges 7,147,368–7,801,408, with
opaque ARGB SHA-256
`21bde9c0a6e17625b0d2fffdb7ee36a31a5cd431a4ff0c00f59d7994b026f2b4`.

Build `tests/Differential/Differential.csproj` twice in isolated artifact
directories, once using `-p:CoreProject=<canonical-core-project>` and once
with the default Turbo core. Pass the independent probe DLL paths to
`tests/Differential/Compare.ps1` as `-Reference` and `-Candidate`. Use
`-Edges 8000000 -Workloads <local-Tetris-image>` for the mapper comparison.
