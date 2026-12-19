# Smart Mesher changes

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
