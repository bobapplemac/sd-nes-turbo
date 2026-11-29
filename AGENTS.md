# Agent operating instructions

## SD-NES-Turbo authorization

Work on local `main` in the independent Turbo repository under the
[Turbo charter](docs/Project/Turbo.md). The canonical instructions below are
retained as provenance. Apply their behavior, evidence, source quality, scope,
and licensing requirements with the Turbo delta. The canonical prohibition on
performance work and its closed autonomous phase apply to canonical SD-NES.
Turbo packages may proceed provisionally and must record their validation,
measurements, and owner review items. Commit validated packages locally. Final
source acceptance, pushing, and releases require explicit owner authorization.
Use the canonical repository as a read-only reference.

Read README.md, docs/Project/Charter.md, docs/Planning/Decisions.md, docs/Planning/Roadmap.md and the assigned work package before taking action. This package is suitable for Paseo/OpenCode, Codex, Claude or another coding agent; it is not tool-specific.

## Current authorization
Work in the owner-provided `sd-nes` repository. The canonical machine is the North American NTSC NES-001 with NES-CPU-07 / RP2A03G / RP2C02G-0. Preserve normal digital reset behavior within the declared boundary, with 10NES authentication and expansion support excluded. The simulator has no runtime AI dependency. Original physical measurements are outside initial development. Consider them later only for a concrete, significant issue that existing sources and validation cannot reasonably resolve, and seek owner approval.

The [recorded provisional G0 decision](docs/Planning/OwnerReview.md#g0-readiness-assessment) authorized the original implementation. The owner has [closed the autonomous development phase](docs/Planning/OwnerReview.md#autonomous-development-phase-complete). Follow the current owner instructions for public development and maintain the [owner-review queue](docs/Planning/OwnerReview.md#review-queue). Final owner source acceptance of major components remains mandatory.

The owner ended autonomous implementation after publication of the qualified $2004 development preview. Subsequent changes are owner-directed and part of collaborative source review and refinement. [Publication and review status](docs/Planning/OwnerReview.md#release-review)

## Work discipline
- Work one bounded package at a time. Read its governing requirements and dependencies; stop if missing or contradictory.
- Start with applicable hardware documentation and established validation. When those leave a gap, compare accuracy-oriented emulators, FPGA implementations and hardware reference models. Agreement between credible implementations supports an initial behavioral baseline. Record revisions or versions, sections, applicability, differences and limits. Treat implementation agreement as reference practice with limited evidentiary scope.
- Prefer references over duplicated hardware prose. State the software mapping and implementation-specific decisions explicitly.
- Distinguish hardware observations, reverse engineering, implementation practice and model assumptions. Use documented deterministic defaults for analog-dependent or nonblocking uncertainty. Block only when the uncertainty materially prevents a coherent implementation contract. Raise material architecture, scope and fidelity decisions to the owner. Revisit assumptions when evidence or tests expose a discrepancy.
- Use stable requirement IDs and connect every mandatory requirement to verification and a work package. Update only affected docs; avoid scope creep.
- Keep documentation plain Markdown and structured CSV/JSON only where helpful. Do not add a project management framework.
- Report completed deliverables, evidence consulted, unresolved issues, dependencies, and recommended next work. Do not claim tests were run if they were not.

## Implementation rules
Use ordinary readable C#: classes, primitive integer types, bools, bitwise expressions, switch/case, if/else, direct methods. No performance tuning, event-driven chip execution, hidden hardware shortcuts, generalized HDL framework or gratuitous abstraction. Hardware-facing names should follow the selected reference. Source comments explain why and link to evidence, not duplicate code. Only one canonical state representation per modeled hardware value. Validate on each bounded task; do not modify approved requirements to make tests pass. If evidence contradicts an approved spec, stop the affected work, file a decision/change request, and continue only after review. No game-specific hacks. No ROMs with unclear redistribution rights in project artifacts.

## Executable documentation
SD-NES models an idealized digital hardware system. Preserve relevant digital behavior, clock relationships and component interactions within the declared boundary. Analog startup, electrical contention amplitudes, propagation delays and component tolerances are outside that boundary.

Treat the source as a primary deliverable and review it as a reader would, without building or running the simulator. The reader must be able to follow hardware ownership, state, signal wiring and the order of observable operations. Document the hardware reason for complexity where it is needed and remove software indirection that obscures those relationships. Apply the [PRJ-R010 source review](docs/Validation/ValidationStrategy.md#source-review-val-012) in each applicable implementation package. The project owner gives final source acceptance for each major modeled hardware component.

Name variables, properties, methods, classes, enumerations and constants for the hardware they represent. Keep established names such as M2, ALE, and the PPU's `v` and `t` where the reference correspondence helps. Use longer names when they clarify ownership or timing, and distinguish preparation, sampling, latching, counter advance, register changes and pin drive in the operation names. Use comments for hardware rationale, timing dependencies and unusual behavior.

Do not translate existing emulator source wholesale or use another emulator as the architecture. Respect source licenses. Use existing hardware references and validation material, and write implementation-specific contracts rather than rewriting NESdev. Source code must remain readable independently of AI, with explicit hardware names and control flow; no generated opaque hardware logic or inference-based substitution. Physical instrumentation is a deferred stretch goal.

## Repository conventions
Use C# and .NET 10 (`net10.0` for the portable core). The project is MIT-licensed; honor third-party license and attribution requirements. Keep specifications in `docs/`, with README.md, AGENTS.md, LICENSE and .gitignore at the repository root. Do not scaffold source/test projects until G0 is approved. All document paths in instructions are repository-root relative unless explicitly stated otherwise.
