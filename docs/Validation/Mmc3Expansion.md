# MMC3 development qualification

The cartridge and PPU pin behavior derive from canonical SD-NES
`b15e82062ca6e4de171f6ddbca613057151de962`. See its
[board and fixture record](https://github.com/bobapplemac/sd-nes/blob/b15e82062ca6e4de171f6ddbca613057151de962/docs/Hardware/Mmc3Expansion.md)
for permitted NES 2.0 board configurations, payload hashes, and
physical specimens.

Turbo samples the same M2 falling edge and uses the settled upper PPU
address to detect A12 rises. The CPU samples the cartridge IRQ level
with its APU IRQ sources before the new bus strobes at a cycle boundary.
PRG RAM enable, write protection, CHR ROM and RAM, bank switching, and
CIRAM routing use the same data bus order as canonical.

On Windows x64, the 18 targeted Release cases passed, including all six
independent Blargg IRQ ROMs, four Holy Mapperel cases, and the exact
first visible frames of both local games. The desktop Release build
had zero warnings or errors. The production CLI scored 147/147 with
zero skips in AccuracyCoin. The result-page SHA-256 was
`124274efa1417246fe56520954158b0e833417009e37b6793e43ebe2890f0846`.

The probe compared both local game images at offsets 0, 2, 4, and 6
through 12,000,000 transitions each, for 1,472 matching checkpoints.
It includes actual PPU A12 and cartridge IRQ transitions and the
complete PRG RAM contents at the checkpoints. All 588 historical NROM
checkpoints still match the previously pinned Turbo revision.

Build `tests/Differential/Differential.csproj` against the canonical
core using `-p:CoreProject=<canonical-core-project>` and independently
against the default Turbo core. Run `tests/Differential/Compare.ps1`
with both probe DLLs, `-Edges 12000000` and the two local ROM paths as
`-Workloads`. The case and benchmark fixtures require the same variables
and source hashes documented for the canonical revision.
