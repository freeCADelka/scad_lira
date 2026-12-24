# Smart Mesher changes

## 0.32.0 · Experimental preview

Add shared wall contact grids, graded wall-end stations, optional solid
wall geometry, a locally equilibrated transverse shear estimate and
multi-offset convergence checks. Retain the original signed components,
loads and reference geometry for comparison. Add 10 regression checks.

## 0.31.0 · Experimental preview

Replace attributed vertical loads over rectangular contact patches. Add
signed line resultants, local vertical balance and a peak growth screen.
Keep a frozen-mesh comparison mode. Reject new shear-driven meshes with
more perimeter warnings than the preceding L2 mesh.

## 0.30.0 · Experimental preview

Add fixed-line checks for principal moment and shear magnitudes, optional
consistent pressure recovery from equivalent forces, and one additional
graded pass driven by shear changes. Keep direct nodal projection as the
default. The two repeated geometry suites match 0.29.

## 0.29.0 · Experimental preview

Search for sufficient refinement at every selected bearing, rank structured
rows in the primary wing search and rebuild eligible obtuse corners with
three blocks. All 400 grading studies passed across two repeated suites.
Five severe corners were repaired and four acute corners remain flagged.
Review solver peaks separately after changing the local grid.

## 0.28.0 · Experimental preview

Add adaptive graded rows through six-sided bent wings, a fallback for rotated
face transitions, and reviewable meshes for segmented slopes up to 40°.
Keep severe corner flags visible. Both 1,000-plan runs completed. Nine of
the 11 recovered plans still have one severe corner each. All 100 wing
studies met the resolution test. See [scope and limitations](README.md#adaptive-wing-grading-and-steep-corners-in-028).
Windows checks passed with `tools\smart-mesher\build.cmd test` (565) and
`test.cmd` (39). Python verified 3,200 exports and remeasured 334 wing
bands on three levels. No solver results were used.

## 0.27.0 · Experimental preview

Compare alternative wing layouts and smooth the core interface. Keep straight boundary
nodes on their edges and log candidate scores at two precisions. Add a paired benchmark
comparison script. Across two seeds, severe primary cells fell from 300 to zero.
[Results and local regressions](README.md#projecting-wings-in-027) include 11 refusals
and 100 stopped wing refinement studies. Windows checks passed with
`tools\smart-mesher\build.cmd test` (549) and `test.cmd` (39).

## 0.26.0 · Experimental preview

Add the [1,000-plan geometry benchmark](README.md#geometry-benchmark-in-026)
to the adaptive window and CLI. Use six synthetic families, independent
per-ID seeds, a fixed control partition and separate results for generation
and graded refinement. Include an optional independent TXT verification
script. Projecting wings remain a known limitation. No solver or training
is involved. Windows checks passed with `tools\smart-mesher\build.cmd test`
(540) and `test.cmd` (39).

## 0.25.0 · Experimental preview

Add [graded local refinement](README.md#graded-local-convergence-in-025)
to the three-level study. Spread cuts along selected supports, redistribute
nodes, check adjacent sizes and side ratios at both precisions, and try
progressive clearance for five-cell fans. See `grading.csv` alongside
the transition maps. Angular warnings can rise. Refinement paths may still
reach the boundary. An external solve and independent review remain necessary.

Windows checks passed with `tools\smart-mesher\build.cmd test` (517).
New tests cover known area and side ratios, shared-edge projection, locks,
refusal of an elongated cell and the three exported grading reports.

## 0.24.0 · Experimental preview

Add [local convergence](README.md#local-convergence-in-024) in the Windows
interface and CLI. Move residual transitions with a bounded patch search.
Prepare two diagnostic refinements of the same corrected mesh. Verify the
three solver inputs and compare fixed-region plate moments across all cases.
Report a stable last step separately from agreement on both steps.

Windows checks passed with `tools\smart-mesher\build.cmd test` (509)
and `test.cmd` (39). Tests cover a known principal moment, altered files,
duplicate rows, local resolution, zero response and tolerance boundaries.
External solves and independent engineering review remain necessary.

## 0.23.0 · Experimental preview

Add opt-in [transition rerouting](README.md#transition-rerouting-in-023)
for structured adaptive meshes. Reconnect local rows under cross-field,
clearance and shape checks. Recompute parent cells before transfer. Export
the initial and final transition maps and an operation log. The desktop
selector and summary are available in English and Russian.

Windows checks passed with `tools\smart-mesher\build.cmd test` (497)
and `test.cmd` (39). A synthetic turned row checks recovery of a regular
grid, pinned endpoints, area, perimeter, solver precision and a second pass.
Use a new solve after changing a mesh. Engineering validation is pending.

## 0.22.0 · Experimental preview

Add opt-in [cross-field alignment](README.md#cross-field-for-skew-wings-in-022)
to contour plans and adaptive refinement. Fit local directions around skew
wings with fixed boundary nodes and unchanged connectivity. Inspect target
crosses and deviations in the English or Russian desktop interface and
compare pre/post metrics in CSV. The existing mesher remains the default.

Windows checks passed with `tools\smart-mesher\build.cmd test` (486)
and `test.cmd` (39). Coverage includes a quarter-turn wrap, an orthogonal
control, a skew bearing, fixed rims and openings, adaptive transfer with
fitted supports, invalid inputs, field export and desktop controls.

## 0.21.0 · Experimental preview

Fit explicit wall, column and pier faces and axes, including isolated rotated
rectangles. Preserve existing nodes through fitted refinement. Add a desktop
example, geometry audit, fixed-footprint moment comparison and direct nodal
load summaries. See [the guide](README.md#support-footprints-in-021) for
units, clearance limits and the distinction between traces and restraints.

Windows checks passed with `tools\smart-mesher\build.cmd test` (468)
and `test.cmd` (39). Independent engineering verification remains pending.

## 0.20.0 · Experimental preview

Add optional structured rows at a compatible opening, bearing-aware grading,
a finer comparison layout and an interior transition register. Preserve
matched restraints through remeshing. Bound the number of stiffness IDs for
large spring fields and report any grouping. Both layouts are available in
the English and Russian desktop interface and the console.

The Windows runs passed 447 checks with `tools\smart-mesher\build.cmd test`
and 39 with `test.cmd`. Independent engineering validation remains pending.

## 0.19.0 · Experimental preview

Rebuild supported straight boundary transitions with conforming quadrilaterals.
Apply bounded angle and aspect improvements in priority order, then check both
the local and solver-rounded coordinates. Report zone counts, changed nodes
and element groups. The [guide](README.md) explains when node IDs are reused.

The Windows test run passed 437 checks with `tools\smart-mesher\build.cmd test`.
New checks cover the directed edges of both strip templates, an interior
distortion, protected coordinates, conservative fallback and Russian output.
The existing runtime, file permissions and experimental status are unchanged.

## 0.18.0 · Experimental preview

Adaptive runs now attempt local repair of severe span distortions after selecting
the mesh. The goal is to improve quadrilateral angles without changing connectivity,
boundary coordinates, bearing nodes or matched restraints. The full proposal is
discarded if a new shape warning appears at full precision or after rounding to
five decimal places. Compare span-before-rounded.csv with rounded-review.csv and
inspect span-moves.csv for individual displacements in millimetres.

The regression suite includes a distorted interior cell, a protected bearing and
an adaptive patch away from the defect. Run `tools\smart-mesher\build.cmd test`
from the repository root on Windows. The preview passed 426 checks locally.
The portable ZIP now includes a synthetic example of direct load transfer.

## 0.17.0 · Direct force projection

Use the optional original solver file to avoid projecting vertical nodal forces
through multiple successive meshes. Compare changes in nodal forces and use
`support-check` to compare area-weighted means and peaks by bearing and load case.
Moment units follow the supplied tables.

## 0.16.0 · Adaptive transfer

Optionally export a loaded calculation model for the supported subset of LIRA
text files in metres and tonne-force. The transfer includes vertical nodal forces,
restraints and uniform bilateral vertical springs. See the [guide](README.md)
for format restrictions and rejection criteria.

## 0.15.0 · Adaptive transitions

Evaluate alternative quadrilateral transitions with checks at solver precision
and report remaining distorted cells for review.

## Validation and permissions

The tools run locally with the existing .NET Framework runtime. These changes add
no network access, external SDKs or elevation requirements. Mesh indicators are
heuristics. Verify the exported geometry, loads, equilibrium and convergence
independently in the target solver. Independent engineering validation is pending.
