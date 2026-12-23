[SCAD LIRA Toolbox](https://github.com/freeCADelka/scad_lira) / **02** / Mesh generation

# Smart Mesher

**Experimental preview 0.32.0 · Windows x64** · [Published Windows ZIP · 0.22.0](https://github.com/freeCADelka/scad_lira/releases/download/smart-mesher-v0.22.0/SmartMesher-windows-x64-0.22.0.zip) · [Verify download](../../downloads/SHA256.md)

The development build passes 598 automated checks, including benchmark reproducibility, independent case dimensions, adjacent size limits, local moment comparisons, transition rerouting, cross-field alignment, fitted footprints, strip connectivity, priority zones, direct projection of original forces, bearing-zone integration, adaptive subdivision, precision-aware transition placement, spring integration and the Windows interface. The portable package contains the desktop and console applications and synthetic examples.

### Shared wall meshes and transverse shear recovery in 0.32

Use **Adaptive mesh → Local convergence** with an existing contact study as the source, the same original force deck and contact table, and the monitor IDs for straight walls. Select **Fit existing contact levels to walls**, then choose a new destination. Inspect each level before solving. For postprocessing, enable signed checks and enter comma-separated offsets in metres, using a decimal point. Leave the offsets empty for the previous signed checks.

```text
smart-mesher wall-level CONTACT_LEVEL ORIGINAL.txt CONTACTS.csv WALL_IDS NEW_FOLDER [--diagnostic]
smart-mesher wall-volume LEVEL HEIGHT_M MAX_STEP_M NEW_FOLDER
smart-mesher recover-check ROOT 5 IDS 0.34,0.44,0.54 NEW.csv [--last]
```

- **Wall mesh.** The selected straight bearing axes must be covered by constant-width W patches. Collinear chains with matching end and start points use one block. The search walks opposite sides of actual adjacent Q4s. It selects a continuous grid with matching end rows and a station at every load break. A symmetric sinusoidal spacing law concentrates existing rows toward the ends. No extra nodes are created in the slab. The operation needs sufficiently refined source levels. It does not repair an under-resolved topology, handle branching interfaces or model separation.
- **Guards.** Fixed points and the entire outer and opening rim cell rows stay fixed. Interior deformation spreads through ten rings. The original full and rounded shape checks and adjacent growth limits apply. Three placement trials vary clearance, aspect reserve and movement damping. A normal export requires no support transitions. A failed trial produces no level. The diagnostic switch allows transitions and omits the repulsion step. Never combine diagnostic and regular levels. A frozen comparison can inherit a worse rim on a finer source level. Compare perimeter warnings across levels before adopting a mesh.
- **Interface.** Read interface.csv as bearing, row, column, slab node (one-based), U and V in metres. Optional wall-volume extrudes the fitted grid in global +Z to wall-nodes.csv and wall-hex.csv, sharing the base and joint nodes by ID. Height and maximum vertical spacing are user inputs. This geometry export assigns no stiffness. The LIRA study remains a plate with equivalent loads. Adding loaded walls to that deck can double count their forces. The volume tool checks base faces and connectivity, not intersections with other structures or suitability for analysis.
- **Recovery.** For raw K44 data as below, recover the smallest change in the quadrature-weighted L2 norm subject to local vertical equilibrium. With B the integrated gradient test operator, solve the Q4 gradient Gram system for multipliers with residual f_down + Kz uz − BQ. Use 2×2 quadrature and conjugate gradients with a diagonal preconditioner (relative residual target 1e-11). Add the multiplier gradient to the raw field, then use its cell mean for line and area comparisons. The fit includes free interior nodes within four bearing radii of the selected axes. Excluded nodes have zero multiplier. Results depend on the selected set. Weak equilibrium at quadrature points does not imply exact contour equilibrium of the cell means.
- **Interpretation.** Original Q and Qn rows remain unchanged. Qr denotes recovered magnitudes, Qrn denotes recovered signed line integrals. Use 2–16 distinct positive offsets no larger than 2.5 bearing radii. For every raw or fit flux the normal points inward. A pass requires a decreasing effective step (at least 5% each time), both flux changes within tolerance, and local imbalance within tolerance on all three levels. An uncovered box cannot pass. The all_contours row requires every offset to pass separately. This diagnostic shares data with the recovery operator and is not an independent solver or a design check. Never substitute recovered values for an unverified raw peak.
- **Checks.** Run build.cmd test. Tests cover a rectangular element with known gradients, a constant shear patch, a nonzero residual, coincident joint nodes and repeated offsets. Repeat the two geometry benchmarks described below. Those standard inputs do not exercise wall loads or recovery. Engineering review is pending.

### Physical contact loads and signed sections in 0.31

**Scope.** Transfer known vertical contributions from the original force deck through fully covered rectangular patches. Compare signed section resultants, peak trends and a local vertical balance on horizontal Q4 meshes. This is an experimental diagnostic. It does not derive wall forces from an image, model lift-off or certify a structure.

#### Contact replacement

Open **Adaptive mesh → Local convergence**. Supply the original equivalent forces and the optional contact CSV. This overrides the pressure-only selection. Use an empty study folder for new levels. For a controlled comparison, `contact-level` reuses a pressure or original-load level and retains its exact mesh, restraint and spring layout. Use a separate output directory per level. Solve the new loaded deck, then export its own result tables.

```text
smart-mesher study-level PLAN.mesh MESH SOLVER PROPERTY CASE IDS LEVEL NEW_FOLDER --contacts ORIGINAL.txt CONTACTS.csv
smart-mesher contact-level EXISTING_LEVEL ORIGINAL.txt CONTACTS.csv NEW_FOLDER
smart-mesher section-check ROOT 5 IDS NEW.csv --refine MESH SOLVER ORIGINAL.txt CONTACTS.csv
smart-mesher signed-check ROOT 5 IDS NEW.csv [--last]
```

The contact CSV uses decimal points, single-line records, no quotes and this exact header.

```csv
part,kind,case,u1,v1,u2,v2,width_m,force_tf,source_node,contribution_tf
1,W,1,0.3,0.5,0.7,0.5,0.4,1,3,1
```

- A positive part ID identifies one rectangle. W, C and P denote wall, column and pier. The two local UV points in metres define the centre line from end face to end face. The width is perpendicular to it. Split variable distributions into physical subpatches before use. The example assumes source node 3 at (0.5, 0.5) m.
- Repeat the total signed force in tf on each row of that part and case. Enter each original node once per part and case with its attributable signed contribution. Do not copy the full nodal load for each overlapping contact. Missing part/case contributions stay in the residual. Supply the decomposition from the source analysis. The tool cannot infer it from nodal totals. Check for duplicate physical patches and consistency of signs before use.
- Require the contributions to reproduce the part resultant and both first moments at its centre. Subtract them once from the source before pressure recovery. Clip each rectangle against target cells. Integrate their Q4 shape functions over the intersection using three quadrature points per triangle of the integration polygon. The finite element mesh remains all-quad. Assume uniform pressure within each part. Check coverage, centroid, total force and moments. An uncovered part or an eccentric resultant is rejected. Unspecified forces follow the existing equivalent pressure path.
- Review `contact-audit.csv`, `contact-weights.csv`, `source-pressure.csv` (residual pressure), `pressure-loads.csv` (combined nodal loads) and `transfer-balance.csv`. The two load input hashes are bound into the study metadata.

#### Signed checks and balance

Choose **Signed sections and balance** and enter the monitor IDs. Supply the [0.30 tables](#fixed-sections-equivalent-loads-and-shear-feedback-in-030) plus `displacements.csv` with columns `load_case_id,node_id,x_raw,y_raw,z_raw`, in metres, once per node and case. The first three levels use L0–L2. Use `--last` for L1–L3. Keep the original result axes. Do not use globally transformed or user-aligned plate output. The tool assumes X1 from node 1 to 2, Y1 to its left, positive Z up. It uses the unrounded geometric directions. See the [LIRA plate force conventions](https://lira.land/public_private/lira/2019/book_lirasapr_the_basics_2019.pdf#page=141).

- The positive normal points left along each directed line in the CSV. Resolve it in local plate axes, then integrate nᵀMn (tf m) and Q·n (tf). Reversing the normal changes the sign of shear only. The signed quantities can cancel or change sign. Inspect absolute differences for small resultants.
- The rectangular control boundary extends one band radius on both sides and past each end. Compare downward nodal forces inside or on the rectangle minus positive upward spring reactions with the inward signed shear integral. The relative error uses the larger absolute value as denominator. The check is unavailable for an incomplete perimeter, no included nodes or a fixed vertical DOF inside. A plate value at a single section approximates the field as piecewise constant. This diagnostic can have a large discrepancy despite small global solver residuals. Changing the contour changes which nodes contribute.
- A rising peak above the relative threshold on both steps with a stable area mean and sufficient step reduction triggers POSSIBLE_SINGULARITY. This is a screening heuristic. An oscillating peak can still be mesh sensitive. Do not infer a mathematical singularity or accept a design from the flag.
- New shear-driven L3 candidates must also keep the rim review count at or below L2. A frozen historical level can exceed this limit and should be treated as a comparison only. The feedback action uses the magnitude checks. Signed checks are independent.

Regression tests include signed normal reversal, force and first-moment conservation, a rotated contact, rejection of clipped and eccentric contacts, synthetic peak histories and signed control lines. Both repeated geometry suites matched all 3,200 prior mesh files. The solver-independent benchmark does not test contact physics.

### Fixed sections, equivalent loads and shear feedback in 0.30

**Purpose.** Check the same physical lines across three meshes, compare pressure transfer with direct point projection and prepare one further mesh where shear remains sensitive. All new operations are local. The solver is external. An engineer must review the load idealization and interpret the results. No code-compliance check is performed.

Open **Adaptive mesh → Local convergence**. Leave pressure recovery off for concentrated loads. Enter monitor IDs to include the shear tables and section checks. The monitor list can include bearings outside the original refinement set. Enable the L3 option to build one additional mesh after checking L0, L1 and L2. Solve the new mesh and repeat the check to see L1 through L3.

```text
smart-mesher study-level PLAN.mesh MESH SOLVER PROPERTY CASE IDS LEVEL ROOT/L0 --pressure ORIGINAL.txt
smart-mesher section-check ROOT 5 MONITOR_IDS sections.csv
smart-mesher section-check ROOT 5 MONITOR_IDS selection.csv --refine MESH SOLVER ORIGINAL.txt
smart-mesher section-check ROOT 5 MONITOR_IDS last.csv --last
```

- Generate L0, L1 and L2 separately, matching LEVEL and the output folder. Follow the [local study workflow](#graded-local-convergence-in-025). Use one transfer method throughout. For a study without an original TXT use a dash as the final argument of `--refine`. Place the actual solver input in `solver.txt`, moments in `moments.csv` and shears in `shears.csv` in each level folder. Columns for shear are `case,element,type,section_count,Qx,Qy`. Supply every plate (type 44, one section) in each load case exactly once. Use tf/m for Q and tf m/m for M. Verify source model and result identity externally. IDs and row counts alone cannot authenticate a result file.
- **Pressure transfer is experimental and opt-in.** For equivalent vertical nodal forces only, solve the consistent Q4 mass system for the original pressure coefficients using diagonal preconditioning. Integrate with 2 × 2 Gauss points for the mass and 8 × 8 per original cell for projection to the target. Preserve force and first moments and audit the serialized deck. The auxiliary field can be signed, oscillatory or locally larger than the inputs. It does not represent measured soil pressure. Nonmatching cell boundaries introduce quadrature error. Do not use this option to spread actual point forces or mixed loads without reviewing the source. Inspect `source-pressure.csv`, `pressure-loads.csv` and `transfer-balance.csv`. The point-load comparison files remain controls.
- **Fixed lines.** Line 1 and 2 run along the input segment at plus and minus one band radius on its left normal. Line 3 crosses the midpoint over two radii. Point bearings use two diameters along local U and V. Coordinates and covered length are in metres. Only the part within the plate contributes. Coincident edges split their weight equally. Empty lines have NO_COVERAGE. Each output is a length average of the maximum absolute principal moment or the Euclidean shear magnitude. These invariant intensities do not give signed normal forces or integrated design resultants. Area means and individual element peaks are separate rows.
- **Feedback.** Use the same symmetric percentage test on both steps. A STABLE result also requires the effective band size to fall by at least 5% per step. The percentage is a user-selected diagnostic tolerance. On the last step any Q measure exceeding tolerance, or insufficient resolution with a nonzero Q signal, selects that bearing. The refinement command rebuilds from the regular baseline and tests candidates against the measured L2 sizes. It first tries the union of the original and selected bands, then the selected bands alone. An exhausted search stops without exporting a poor mesh. Review `L3/shear-targets.txt` and solve L3 separately. The last window may show insufficient refinement in unselected regions, even if values change little.

Regression results on suite v1 (26026 and 982933) match 0.29. The 2,000 primary meshes and 1,200 study levels were byte-identical. All 400 grading studies passed. Four acute-corner warnings remain severe. These geometry runs contain no solver data.

### Bearing resolution, corner blocks and automatic wings in 0.29

**Acceptance criteria.** Preserve the input plan, shrink the effective step in every selected bearing by at least 5% at each of two stages, and reduce severe cells without relaxing any quality limits. Steps are in metres. The shape and growth tests are geometric. They do not establish convergence of moments or transverse shear.

- **Bearing studies.** For plans outside the bent-strip path, try 18–38% of selected paths at L1 and 52–100% at L2. Each trial starts from L0 and must improve on the preceding accepted level at every selected band. If the search is exhausted, the study stops. More rows can change the loading interpolation and the peaks outside the requested bands.
- **Steep polygons.** For one eligible obtuse corner on a single unloaded plate without holes, replace a support-free patch with three conforming blocks. Remove one boundary station per straight leg and keep both interior interfaces fixed. Retain the old patch if shape, contour, precision or quality checks fail. Acute physical corners remain flagged. No input vertex is cut off.
- **Automatic layout.** The primary wing search now scores a continuous-row mesh alongside the existing candidates, including the rounded mesh. It can reuse graded rows at L0. This option is restricted to eligible six-sided strips without holes, fitted faces or pinned plate nodes. Cross-field alignment can fall back to the graded layout.

| Suite v1 | Version | Built | Clean | Review only | Severe plans | Grading passed | Insufficient |
|---|---|---:|---:|---:|---:|---:|---:|
| 26026 | 0.28 | 1,000 | 821 | 175 | 4 | 157 | 43 |
| 26026 | 0.29 | 1,000 | 821 | 177 | 2 | 200 | 0 |
| 982933 | 0.28 | 1,000 | 826 | 169 | 5 | 162 | 38 |
| 982933 | 0.29 | 1,000 | 826 | 172 | 2 | 200 | 0 |

Repeat the [paired benchmark checks](#projecting-wings-in-027) using the same two seeds and suite v1. The 100 eligible wings selected continuous rows. Their primary review cell count fell from 6,576 to 572. Across all plans the perimeter review count fell from 3,462 to 2,669 and the support review count from 782 to 705. All five obtuse cases passed the severity screen. Four acute corners remain severe. Both suites have already informed development. They are regression sets, not fresh validation data. No structural solver runs are included in these counts.

### Adaptive wing grading and steep corners in 0.28

**Goal.** Recover previously unsupported geometry without changing the source polygons, bearing coordinates or quality categories. Run a three-level resolution study on skew wings. A completed export can carry severe warnings. Review individual cells before any analysis.

Open **Adaptive mesh → Local convergence** or run the [study-level commands](#graded-local-convergence-in-025). The primary mesh remains separate. For a six-vertex bent strip with a horizontal base, two vertical returns and three oblique edges, the study can rebuild the baseline without interior fans. The plan must have no opening, fitted faces or pinned plate nodes. Other supported inputs use the earlier grading path. The new path uses only geometry and selected bearing IDs. It does not use solved moments to determine the local step.

- **L0** creates continuous quadrilateral rows using discrete harmonic smoothing. Corners stay fixed. Other boundary stations can move along the straight segments. The baseline uses the original plate area and primary cell count to set the characteristic size, preserving the contour while replacing connectivity. Check the actual spacing at both ends of a bend. Large cells can remain outside the selected bands.
- **L1 and L2** trace opposite-edge paths intersecting selected bands. Trial fractions range from 16% to 32% at L1 and from 47% to 92% at L2. Each trial starts from L0. L2 reproduces the accepted L1 step for comparison. Reject a trial if it fails the shape, grading or transition checks, or if any selected band misses a 5% decrease from the preceding level. Effective size is the average of the square root of cell area weighted by cell overlap with the band. Continuous rows and smoothing can affect unselected spans.
- **Steep polygon runs.** For segmented inclined runs up to 40° from local U, redistribute interior nodes with the boundary and support cells fixed. The preliminary sizing pass allows more variation within the mapped band. Final mesh checks still apply. The previous minimum-angle rejection now has one explicit exception for fixed boundary corners. A physical angle from 50° to 60° can be exported for inspection. A corner over 120° can also remain in one cell. The 59.99–120.01° severity screen remains unchanged. See the element IDs in `report.md` and inspect the shape in `quality.csv`.
- **Rotated faces.** A failed first fit can retry with a finer step and a flexible transition around the fixed faces. Positive corners, fitted face and axis coverage, and rounded-coordinate checks remain mandatory.

| Suite v1 | Version | Primary meshes | Refused | Severe Q4 | Grading passed | Insufficient | Stopped |
|---|---|---:|---:|---:|---:|---:|---:|
| 26026 | 0.27 | 996 | 4 | 0 | 107 | 43 | 50 |
| 26026 | 0.28 | 1,000 | 0 | 4 | 157 | 43 | 0 |
| 982933 | 0.27 | 993 | 7 | 0 | 112 | 38 | 50 |
| 982933 | 0.28 | 1,000 | 0 | 5 | 162 | 38 | 0 |

All 1,989 shared primary cases retained the same shape metrics and counts. Of the 11 additional exports, two fitted plans had no severe cells. Nine slopes had one severe corner each, including four acute and five obtuse corners. All 100 previous wing stops passed both steps across 334 bands. Median L0 to L2 step reduction was 31.3%. The 81 remaining insufficient studies were outside the new wing path. These figures describe the two previously inspected synthetic sets. They do not measure solver accuracy.

After the [paired benchmark checks](#projecting-wings-in-027), run `python scripts/verify_wings.py After` on each 0.28 folder. The optional verifier independently clips exported cells against the input bands, compares the measured sizes to the reported values and checks adjacent growth in full and rounded coordinates. See `wing-audit.csv`, with one row per level. Paired CSV files now include all three level counts and the sizes by bearing in metres.

### Projecting wings in 0.27

**Goal.** Reduce distorted quadrilaterals where a convex projecting wing meets an orthogonal core. Preserve the contour, openings, conformity and corner orientation. Use the same input coordinates, step in metres and thresholds as 0.26. This automatic search applies to supported `contour` caps without fitted faces. Other meshing modes keep their existing paths.

The program compares 13 layouts and smoothing policies, including the unsmoothed reference after initial conditioning. It tries rows parallel to the outside edge or the seam, different offsets and pitches, a corner split and, for five-sided caps, three quadrilateral blocks sharing the core stations. Up to four more seam layouts are tested if strong distortions remain. Interior nodes may move in two directions. Sliding on straight exterior segments keeps corner and opening coordinates fixed. An invalid layout is discarded. If none pass, the build fails. A valid mesh can still contain flagged cells.

**Selection.** Each element counts once if flagged at full or rounded solver precision. The lowest tuple wins, in this order.

1. Severe count anywhere, then on the boundary, then at bearings away from the boundary.
2. Weighted review count (9 per boundary cell, 6 per other bearing cell and 1 per span cell).
3. Boundary review count, total review count, then number of quads. Ties keep the earlier layout.

These are program heuristics. Lower aggregate counts can hide a local increase. Review both protected zones on individual projects. The export includes `wing-options.csv` with pre-alignment scores and the chosen strategy. Cross-field alignment runs afterwards when enabled. Use `quality.csv` for final geometry. Benchmark runs include `strategy`, `attempts` and `meshes/ID-options.csv`.

**Paired regression on Windows x64.** Each row covers 1,000 synthetic plans. Rim and support columns count flagged cells and can overlap. Severe counts were identical at both precisions.

| Seed | Version | Built | Clean | Review only | Severe plans | Severe Q4 | Flagged Q4 | Rim | Support |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 26026 | 0.26 | 996 | 821 | 136 | 39 | 180 | 36,654 | 1,860 | 519 |
| 26026 | 0.27 | 996 | 821 | 175 | 0 | 0 | 35,592 | 1,673 | 436 |
| 982933 | 0.26 | 993 | 826 | 135 | 32 | 120 | 27,287 | 1,612 | 379 |
| 982933 | 0.27 | 993 | 826 | 167 | 0 | 0 | 26,202 | 1,429 | 336 |

The second seed was reserved before evaluation. Both sets use suite v1 and have disjoint local plan records. All 100 wing plans had fewer flags but still required review. Boundary flags increased on 26026/0045, 26026/0665 and 982933/0865. Support flags increased on 26026/0285, 26026/0925 and 982933/0765. The other 1,900 results were unchanged. Both versions refused nine slopes outside the polygon profile and two fitted-face builds with inverted cells. Of 400 grading studies, 219 met both resolution steps, 81 fell short and all 100 wing studies stopped at the clearance guard. Primary mesh improvements do not establish force convergence or validate a building design.

To reproduce, run the benchmark with each executable into separate folders using the same seed. Run the independent verifier on each folder once, then join verified exports by ID using Python from the repository root. The comparison rejects missing audits, changed inputs or different steps. Use a new CSV path for each run.

```text
python scripts/verify_benchmark.py Before
python scripts/verify_benchmark.py After
python scripts/compare_benchmark.py Before After pairs.csv
```

### Geometry benchmark in 0.26

Open **Adaptive mesh → Mesh benchmark**. Choose a seed and partition, then a parent folder. Run locally with up to six workers. Allow about 2 GB of disk space. Cancel between cases. Partial results stay on disk. A completed run has `summary.md`.

```text
smart-mesher.exe benchmark NewRun 26026 all
smart-mesher.exe benchmark NewDev 26026 development
smart-mesher.exe benchmark NewControl 26026 holdout
```

Suite v1 uses integer seeds from 0 to 1,000,000 (default 26026) and a separate .NET Framework random stream for each ID. IDs 0001–0800 are development plans. IDs 0801–1000 are a fixed 20% holdout within each family, including H and comb outlines, additional holes and steeper edges. Keep this split fixed for regression comparisons. Once inspected, use a fresh seed and independently sourced plans for future blind testing. No user models, network, solver processes or model training are involved.

| Family | Count | Features |
|---|---:|---|
| Rectangle | 100 | Point, line and intersecting bearing bands |
| Returns | 200 | L, U, T, Z, H and comb plans |
| Skew | 200 | Ridges, valleys, skew quadrilaterals and projecting wings |
| Openings | 200 | Multiple shafts, recessed edges and courtyards |
| Supports | 200 | Offset grids, crossing walls, fitted columns and rotated piers |
| Combined | 100 | Recesses, sloping returns, multiple voids and guides |

Read inputs from `plans/ID.mesh`. Coordinates and step are in metres, angles in degrees. Use the step in `results.csv` with local grading and auto direction for polygon plans. The contour inputs contain the cross-field flag. Primary geometry is exported in `meshes/ID.txt` as LIRA TXT for inspection only. These unrestrained slabs have no loads. Rows are appended in completion order. Join by ID. Rim and support flags may overlap.

- **CLEAN** has no primary shape flags. **REVIEW** has flags but no severe cells. **SEVERE** means an angle below 59.99° or above 120.01°, or a longest-to-shortest side ratio above 2.5. Primary flags use full precision. **REJECTED** is an input, build or validation refusal. **ERROR** is an unexpected failure (CLI exit 3). Check the stage and reason.
- The 200 cases using bearing bands also exercise the three-level geometry path from the previous release, without transfer or analysis. Inspect available exports under `levels/ID-Ln.txt`. **REFINED** requires more cells and at least a 5% drop in effective size at every band on each step. **INSUFFICIENT** misses that test. **STOPPED** fails a study guard. **NA** is outside this profile. Band sizes in columns h0_m through h2_m follow input order. Passing these checks says nothing about force convergence.
- An optional independent check from the source repository uses Python 3, NumPy and Shapely 2. Run `python scripts/verify_benchmark.py NewRun` once. It reads the saved geometry, checks the domain, directed edge pairing, boundary and holes, area, elevation, corner orientation, cell counts and shape metrics, and writes `independent.csv`. An OK row means geometry checks and reported severe counts agree. Severe cells are still listed.

**Historical 0.26 result, seed 26026, Windows x64.** 996 primary exports, 821 clean, 136 review, 39 severe and 4 rejected at the polygon slope limit. All 39 severe cases were projecting wings. Of 200 band studies, 107 met both local resolution steps, 43 had insufficient refinement and all 50 wing studies stopped at the clearance checks. These are synthetic geometry regressions, with deliberately challenging cases. They do not measure accuracy or success rates on real buildings.

### Graded local convergence in 0.25

Open **Adaptive mesh → Local convergence**. Use a contour plan with `bearing` records, a matching plate mesh and its LIRA solver TXT. Use the same property and reference case as in the adaptive window. Where available, supply the original force deck to avoid repeated interpolation. Enter one-based bearing numbers in plan order, separated by commas. Choose an empty folder and prepare the three levels. The study uses the transfer profile for separate horizontal Q4 plates, vertical nodal forces, restraints and optional uniform-area vertical springs. Fitted-face plans are outside this mode.

For the new bent-strip profile, follow the [0.28 grading rules](#adaptive-wing-grading-and-steep-corners-in-028) for steps 1 and 2. Steps 3 and 4 apply to both profiles.

1. **L0** first tries to clear irregular vertices from bearing bands. A five-cell fan can use progressive relaxation of one soft constraint at a time. The grade pass keeps the original boundary vertices, connectivity and restraints. It may redistribute interior nodes beyond the selected bearings to repair inherited long cells. A successful shift does not remove a fan from the mesh. Inspect final locations in `transitions.csv`. The local counts in `clearance.csv` precede grading.
2. **L1 and L2** start independently from L0. Choose 13% and 41% (rounded up) of the opposing-edge paths touching the requested zones. Rank by local coverage and penalize adjacent cuts. The paths may extend to the boundary to keep complete quad edges. Redistribute nodes within six edge rings of actual cuts, permit tangential motion along straight boundary segments, preserve corners and restraints, and project size, aspect and angle constraints. A local target does not guarantee local-only changes or sufficient refinement. The 120,000-cell and LIRA material limits still apply.
3. **Check geometry before solving.** `grading.csv` reports the longest/shortest side and the larger/smaller adjacent h, where h is the square root of the cell area in m². The study rejects ratios above 1.6 and 1.5 respectively (numerical tolerance 1e-8), both locally and after rounding world coordinates to 0.00001 m. These are experimental mesh targets. Angles outside 75–105° still warrant review. To remove a fan, L0 may accept up to five extra bearing warnings per cleared support vertex. Total extra warnings cannot exceed the number of originally elongated cells. Perimeter warnings must not increase on L0. These trade-offs can increase the number of angular warnings. Refinements must pass the hard checks and must not add support transitions. A failed check stops that level. Choose other bearings or repair the source mesh before retrying.
4. Solve each `loaded.lira.txt` separately. In each level folder place the corresponding actual solver input as `solver.txt` and the complete plate result table as `moments.csv`. Use the header `case,element,type,section_count,Mx,My,Mxy` with one section per plate, all load cases and consistent units. Open the same study folder and choose **Check results**. The app does not invoke LIRA. Match each CSV to its run carefully. The CSV schema carries no solver-run identity.

```text
smart-mesher study-level PLAN.mesh MESH SOLVER PROPERTY CASE 1,2 0 ROOT/L0 [--original ORIGINAL.txt]
smart-mesher study-level PLAN.mesh MESH SOLVER PROPERTY CASE 1,2 1 ROOT/L1 [--original ORIGINAL.txt]
smart-mesher study-level PLAN.mesh MESH SOLVER PROPERTY CASE 1,2 2 ROOT/L2 [--original ORIGINAL.txt]
smart-mesher study-check ROOT 5 NEW.csv
```

The checker matches input digests, coordinates, connectivity, cases, stiffnesses, restraints and forces with allowances for TXT rounding. It rejects repeated result files, missing rows, inconsistent coverage and severe geometric defects. For each fixed band, compute the larger absolute principal moment from Mx, My and Mxy. Compare its area-weighted mean and the maximum over intersecting cells. Use the overlap area as the weight for both the mean and the effective size h (weighted mean of the square root of the full cell area in m²). The moment units follow the solver table. This check covers plate moments only.

For each step the percentage is 100 × |a − b| / max(|a|, |b|), with equal values giving zero. Each step must reduce h by at least 5%. The separate moment tolerance defaults to 5% and is adjustable. **STABLE** means both changes are within tolerance. **LAST_STEP_ONLY** means only the second change is within tolerance. **REVIEW** indicates a failed final step. **NO_SIGNAL** and **INSUFFICIENT_REFINEMENT** do not establish stability. These are screening rules. They give no bound on discretization error or structural adequacy.

### Transition rerouting in 0.23

Open **Adaptive mesh** and choose **Structured mesh with transition rerouting**. This optional mode enables cross-field alignment. It requires the standard structured layout, a compatible near-rectangular opening and bearing records. For the CLI add `--reroute` last. To compare against 0.22, repeat the same job with a different output folder and omit only `--reroute`.

```text
smart-mesher adapt SOURCE.mesh MESH.lira.txt SOLVER.txt MOMENTS.csv PROPERTY CASE RINGS NEW_FOLDER --structured --cross-field --reroute
```

For load transfer insert `--transfer` and optionally `--original ORIGINAL.txt` before `--structured`. The refinement, opening block and first field pass run as in 0.22. The next step can **change connectivity**. A five-cell interior vertex near a support starts a search for two adjacent 2×2 blocks. An alternate internal row reconnects eight quads around a twelve-edge loop. The algorithm tries several offsets towards the span, relaxes positions and scores local shape, support transitions and fit to the original direction field. It then recomputes the field and aligns only the affected neighbourhoods. The row changes keep the node and cell counts, first boundary row and pinned nodes of the aligned structured mesh. The earlier refinement and opening replacement can change IDs.

Each accepted patch must reduce the number of irregular interior vertices inside the bearing bands, without increasing the count in any individual band. The search rejects new near misses outside the bands within the larger of 0.02 mm and 12% of the shortest incident edge at candidate evaluation. It checks full and five-decimal solver precision, rejects severe shapes and requires non-increasing support and total review counts. Individual cells can still become worse. These are geometric heuristics. The search stops at 128 trials and skips neighbourhoods larger than 1,600 nodes. Unsupported patterns and rejected candidates leave the existing rows in place. Fine and fitted-face refinement do not support this operation.

* `transitions-before.csv` and `transitions.csv` list interior nodes whose incident quad count differs from four, in local and global metres. Compare the zone counts and locations. A row change can replace the irregular node with a different one.
* `reroute.csv` lists the old and new row endpoints (one-based node IDs) and local counts before and after each change. Patches can overlap. Use the complete transition tables for totals. A header alone indicates zero accepted operations. `field-check.csv` describes the final field pass only.
* Regenerate loads and springs, verify the exported restraints and repeat the solve. Compare moments over the same physical regions. The same element number can now identify a different area. Fewer geometric flags do not establish better force accuracy or mesh convergence.

### Cross field for skew wings in 0.22

Open [wings.mesh](wings.mesh), set the spacing to 0.30 m and select **Cross field alignment** before building. Turn on **Show field** and zoom in to see the violet target axes. Hover over a cell to compare its orientation with the target. For a reproducible pair, use two new output folders.

```text
smart-mesher plan wings.mesh 0.30 baseline
smart-mesher plan wings.mesh 0.30 aligned --cross-field
```

Alternatively add one line containing `cross-field` to a contour or fitted-footprint recipe. This option is off by default. In adaptive refinement use the same checkbox or append `--cross-field` last, after any transfer and structured options. The field acts on the selected mesh before force transfer. Repeat the solver run and compare reactions, local extrema and averages over the same physical areas.

The local U,V frame still follows the core. Each Q4 has a target cross, with directions 90° apart treated as equivalent. The algorithm averages (cos 4θ, sin 4θ) over shared edges, biased towards rim and void tangents, finite bearing segments, fitted rectangles and weakly towards the original mesh. Point bearings supply no angle. Up to 140 alternating sweeps relax this field. A small vector magnitude indicates competing directions. A near-zero vector falls back to the original orientation.

Up to 65 position updates reduce field mismatch and angles between adjacent elements while penalizing skew and stretch. Rim, opening, fitted footprint and pinned nodes stay fixed. Interior field steps are bounded relative to the original shortest incident edge (45%, reduced to 18% inside bearings). Plain unfitted plans may also use the existing simultaneous span repair for severe cells. The field stage preserves connectivity and checks cell shape at full and rounded solver precision. It retains a candidate only if global field error, RMS turn and largest turn do not increase within numerical tolerance. Local turns and aspect ratios can still increase. These are tuning parameters and diagnostics, with no design-code acceptance implied.

* `directions.png` overlays sampled crosses. `directions.csv` lists each element centre in metres, target, original and fitted rotations in degrees, and mean absolute turn to edge neighbours. Confidence is the relaxed vector length, with no statistical interpretation.
* `field-check.csv` compares confidence-weighted RMS misalignment, unweighted RMS and peak absolute turn across shared edges, shape counts and moved nodes. The measured angle is the polar rotation at the Q4 centre, compared modulo 90°. It describes geometry only.

Existing contour restrictions apply. The field cannot remove extraordinary vertices, change the core frame, infer missing contact geometry or add restraints. Inspect transitions, shape flags and load balance before re-solving. This preview has no independent engineering validation.

### Support footprints in 0.21

Select **Footprints** in the desktop app to load [a synthetic plan](faces.mesh) at 0.20 m. Blue outlines show the physical faces. Edit the plan, build the mesh and export to a new directory. The console uses the same generator.

```text
smart-mesher plan faces.mesh 0.20 result
smart-mesher contact-check faces.mesh MESH.lira.txt SOLVER.txt PROPERTY NEW_FOLDER
smart-mesher face-moments faces.mesh MESH_A SOLVER_A MOMENTS_A MESH_B SOLVER_B MOMENTS_B PROPERTY CASE NEW.csv
```

Use a contour and optional void or a single rectangular slab and optional opening. The local U,V frame applies to all records. Use unique positive integer IDs, metres and counterclockwise angles in degrees from U. Supply dimensions explicitly. Each wall has straight ends at its two axis endpoints. Width follows the rotated first axis of the column or pier, depth follows its perpendicular. For eccentric sections supply the actual footprint centre.

```text
wall-face   ID U1 V1 U2 V2 thickness
column-face ID U V width depth angle
pier-face   ID U V width depth angle
```

The generator fixes rows at both faces and the axis of each wall, and both centre axes and all faces of each rectangular column or pier. Orthogonal rectangles can intersect. A rotated insert uses a rigid central patch with decreasing rotation in the surrounding rows. Angle and side-ratio corrections operate in the transition region. The maximum target spacing can be reduced throughout the mesh to accommodate narrow sections. Hard station conflicts, inadequate clearance, a face beyond the slab or inside a void, partial cells, missing edges and severe shape defects stop fitted export. Use a frame aligned with long walls. The solver precision screen uses five decimal places. Check the actual solver input after import.

The footprint records constrain geometry only. They create no physical vertical members, springs, rigid zones, restraints or loads. A bearing radius still defines a separate review region. The tool does not infer footprint dimensions from those radii or extract them from a native SPF. The existing wall and column guide syntax remains separate.

* **faces.csv** reports nominal and clipped area, the number of cells crossed by a face, perimeter covered by complete mesh edges, centreline alignment and fit. The fit flag requires full coverage, zero cut cells and all specified edge chains. Each contact is evaluated independently. Do not sum overlapping contacts.
* **face-edges.csv** lists mesh node pairs along the four sides and centre axes. **face-cells.csv** gives intersections above 10⁻¹² m². A cut leaves an uncovered fraction above 10⁻⁸ and area above 10⁻¹² m². The standalone contact check also accepts partial and missing contacts on an existing Q4 mesh. It verifies correspondence with the solver, evaluates exact export coordinates and reports solver element IDs.
* **face-moments** compares area-weighted means and peaks of the larger absolute principal moment over the physical rectangles clipped to the slab. Units follow the moment tables. The command checks equal covered areas. Peaks include any intersecting cell above the area cutoff. Review small slivers separately. Face averages are sensitivity diagnostics and cannot establish section forces, punching resistance or convergence.
* In **Adaptive** mode the source must already fit. Midpoint splits propagate to opposite edges and through protected contacts and borders. All existing nodes stay fixed. Propagation can refine the entire slab. The two opening replacement modes are incompatible with mandatory face edges. **input-face-moments.csv** describes the source case. Direct load projection adds **face-loads.csv** with sums for nodes on or inside each rectangle in tf. These mesh-dependent sums do not represent reactions.

Scope and evidence. This experimental approach takes inspiration from the discussion of support idealization and critical sections in [Pacoste, Plos and Johansson, KTH report 144, sections 2–3](https://publications.lib.chalmers.se/records/fulltext/176734/local_176734.pdf) and the [AFGC guidance on mesh refinement tests](https://wiki.afgc.asso.fr/books/finite-element-modeling-and-computations-in-the-field-of-civil-engineering/page/c3-fe-and-meshing). Numerical cutoffs and rotation rules are software heuristics. The implementation is limited to rectangular footprints with adequate spacing and does not determine the appropriate support model or design section. Independent technical and structural review is pending.

### Adaptive mesh from solved plate moments

Choose **Adaptive mesh…** in the desktop app. Supply the original contour plan, its previous mesh.lira.txt export, the actual LIRA solver input and a matching plate moment CSV. Select the property, load case and buffer width (2 to 12 rows). Choose a new output folder.

```text
smart-mesher adapt SOURCE.mesh MESH.lira.txt SOLVER.txt MOMENTS.csv PROPERTY CASE RINGS NEW_FOLDER [--transfer [--original ORIGINAL.txt]] [--structured|--structured-fine]
smart-mesher converge steps.txt trend.csv 5 1
```

The optional last argument of converge restricts the comparison to one plate property when other plates are unchanged. For adaptive runs use a consistent local size measure in the manifest, for example the square root of the peak element area in the controlling load case.

The adaptive mode accepts a single contour plan and the corresponding Q4 plate region. Solver IDs may be offset, but the selected property must preserve element order and coordinates. The program checks the contour, material, solver coordinates and completeness of the selected result set. Make sure the CSV comes from the same solve. Result IDs alone cannot prove provenance.

The indicator adds 0.65 times the largest absolute jump across an edge to the larger absolute principal moment. Cells at 90% or more of the maximum seed the patch. These are selection heuristics. The program evaluates two vertex colours at two buffer widths, then prioritizes boundary and bearing quality. The new geometry has shared edge midpoints and all-quad transitions. Geometry-only export remains the default. Reapply and verify loads, restraints and springs unless you explicitly request transfer.

Inspect adaptive.csv for source IDs, adaptive-inputs.txt for input hashes and rounded-review.csv for severe shape flags on coordinates rounded to five decimal places. Compare with the real solver input. Further refinement can increase a point peak at a sharp corner even while fixed-area averages stabilize.

#### Structured rows in 0.20

Select **Structured opening and bearing zones** under **Mesh layout**, or append `--structured` as the last argument. Standard adaptive refinement remains the default. Start from the same solved input for a second run with `--structured-fine`. Export to separate folders and repeat the solver and fixed-region checks for each model.

This experimental mode targets one approximately rectangular opening aligned with the local plan axes. The solver indicator selects the nearer short end. A compatible five-run seam must exist in the regularized mesh. The replacement uses continuous quadrilateral rows around both corners of that end. Splits propagate across opposite edges to avoid new hanging nodes. The regular layout divides edges in two, with three divisions along strips through the two corners. The fine check uses three divisions throughout. The selected plate is limited to 120,000 cells. Incompatible seams, lost restraints and failed shape checks stop the export.

The grading pass concentrates rows towards the two corners. It allows sliding along straight boundaries, holds corners and transferred restraints, and favors smaller aspect ratios at edges and inside bearing radii. Enter walls as segments and point bearings as zero-length segments with a positive radius in metres. These are review zones. This mode does not infer a column footprint or enforce wall axes as mesh lines. Transitions can remain near supports, especially at changes in wing direction.

Inspect `transitions.csv` for interior nodes incident to other than four quads, local and world XY in metres, and one-based bearing IDs in plan order. Nodes on boundaries are excluded. The candidate must avoid increases in the number of such nodes at walls, point bearings and their union. It also must pass both precision checks, reduce total shape warnings and avoid increases at the rim and bearings. See `structured.csv` for before and after counts. Earlier span and regularization logs describe the intermediate mesh. Final node and cell numbers change. In `adaptive.csv` the source element contains the new cell centre. Loads are projected using physical coordinates and shape functions.

For LIRA 2024 compatibility, if the model would exceed 32,767 stiffness IDs, the exporter groups only new foundation springs with the same six-significant-digit representation. Each group uses its arithmetic mean to conserve total stiffness up to floating-point rounding. The export fails if the relative change exceeds 0.00001 or the ID count is still too high. Inspect `transfer.txt`, the imported stiffness table and the reaction balance. Compare peaks and area averages separately. Geometric improvement alone does not demonstrate convergence or engineering validity.

#### Boundary strips and bearing quality in 0.19

After span repair the adaptive tool attempts to reduce ordinary shape warnings. It skips this stage if any severe defect remains. The limits are unchanged. The review band is 75–105 degrees with a maximum longest-to-shortest side ratio of 1.6 along the rim and at bearings, or 2 elsewhere. The severe band is 59.99–120.01 degrees with a maximum ratio of 2.5. These are geometric screening rules.

At three-way junctions on a straight rim, three angles must share 180 degrees. Moving only the inner nodes cannot put all three angles above 75 degrees. The program recognizes two local layouts and replaces nine cells with eleven, or fifteen with nineteen. It preserves the directed boundary edges of the patch and moves the transition inward. The exterior and opening nodes remain fixed. Other patterns can remain flagged.

Local corrections target the rim first, then bearings and spans. A second pass tries to improve elongation even where angle warnings remain. Short smoothing steps reduce a weighted combination of angle and side-ratio errors. Each existing node outside the rebuilt interiors can move by at most 24% of its initial shortest incident edge in this stage. Inside a bearing the limit is 12%. The pass pins nodes within one tenth of that edge length from the bearing axis inside its radius. It limits movement at the edge of each bearing radius and preserves matched restraints when transfer is enabled. Rebuilt interiors use new positions and can reuse node IDs. Include every physical bearing in the plan and inspect point loads and wall intersections after export.

The final candidate must reduce the total number of flagged cells without increasing the rim or bearing counts. The program checks the mean maximum angular deviation per cell and the worst side ratio in each priority zone at full precision. It checks severe flags and review counts at full and rounded precision. Warnings can move inside a rebuilt patch. Inspect the new elements and compare the results by physical region. The adaptive option table describes the accepted mesh for the selected row. Other rows describe the initial candidates.

- **review-counts.csv** compares ordinary warnings before and after the new stage. A cell touching both zones is counted once on the rim.
- **regularization.csv** identifies replaced groups and individual corrections. A strip row gives the entire old and new list of element IDs. For rebuilt cells the source ID in **adaptive.csv** refers to the parent of the nearest old cell centre in the patch. This is a diagnostic association. Force transfer uses coordinates and interpolation weights.
- **regularized-nodes.csv** lists changed global positions in metres. Empty initial coordinates indicate added nodes. Combine this log with **span-moves.csv** to trace both stages.

Repeat the solution after any change. Compare total forces, moments, spring stiffness, displacement and area-weighted local results. An unchanged warning count or a stable global maximum alone gives no guarantee of local convergence.

#### Span repair in 0.18

The adaptive workflow now checks the winning mesh for severe span defects before exporting. This step also covers inherited defects outside the refined patch. It leaves the element connectivity and type unchanged. It locks contour and opening nodes, nodes within bearing radii and, when transfer is enabled, the matched restraint nodes. In geometry-only mode the program has no physical restraint information.

The repair considers two neighboring rows around the affected cells. It projects angle errors along their coordinate gradients and adjusts long and short edges. It limits each displacement to one quarter of the shortest incident edge. It discards the entire proposal if an element inverts, a node enters a bearing radius, a new review or severe flag appears at either precision, or the number of severe span cells fails to decrease. Interior vertices shared with rim cells may move. Inspect neighboring shapes even when flag counts improve.

- **span-before-rounded.csv** records severe flags before this pass at five-decimal solver precision. Compare it with **rounded-review.csv**. The report also counts the union of full and rounded flags.
- **span-moves.csv** lists accepted node changes in global metres and displacement magnitudes in millimetres. A header alone indicates that no change was applied.
- **adaptive-options.csv** reports the final accepted geometry in the selected row. Use **quality.csv** for the broader review filter. A clear severe count alone cannot establish local accuracy.

The regression fixture skews one interior node of a 6 m square plate with a 0.25 m grid. It checks repair away from the driving peak, verifies the bounded moves and repeats with a bearing over the defect. The protected case must retain its warning. Check the actual solver input and repeat the analysis after every geometry change.

#### Direct transfer and bearing checks in 0.17

When refining repeatedly, enable transfer and select **Original loads (optional)**. Use the same high-precision LIRA input TXT for each iteration. Leave this field empty for sequential transfer from the current solver input. Keep the current solver file, matching mesh and moment results together. Only the selected property's vertical nodal forces come from the original model. The current model supplies all restraints, foundation springs, material definitions and other plates.

```text
smart-mesher adapt transfer-example/source.mesh transfer-example/mesh.lira.txt transfer-example/solver.txt transfer-example/moments.csv 1 1 2 direct-output --transfer --original transfer-example/original.txt
smart-mesher support-check PLAN.mesh MESH_A SOLVER_A MOMENTS_A MESH_B SOLVER_B MOMENTS_B PROPERTY CASE NEW.csv
```

The original model must satisfy the transfer format below. Its selected plate can have a different Q4 mesh. The program checks the property, elevation, contour, area, perimeter, loaded case IDs and force and moment resultants by case. Coordinates are in metres. Use the pre-import model with at least eight decimal places for precise boundary points. A boundary projection may move an application point by at most 0.00000005 m. Confirm that the case IDs refer to the same physical actions. Matching totals cannot rule out every incorrect load pattern.

The selected forces are projected once from their original coordinates, replacing the sequential forces. The original source SHA-256 is recorded in transfer.txt. In transfer-forces.csv, use source_file with source_node to identify each contribution. transfer-map.csv always refers to the current geometry. Only loaded.lira.txt contains the transferred calculation model.

- **projection-delta.csv** ranks changed nodes by absolute difference between direct and sequential loads in each case.
- **support-loads.csv** compares signed nodal sums inside each bearing radius and reports the sum of absolute nodal changes. A point can enter or leave a region as a load moves to adjacent nodes. Overlapping regions must not be added together. These sums do not represent support reactions.
- **input-support-moments.csv** describes the incoming solution for the selected case. After solving the export, run **support-check** with two matching sets of geometry, solver input and moments. It compares area-weighted means and peaks of the absolute principal moment in input units. Each bearing uses the local segment buffered by its radius, with 64 chords per semicircle. The mean weights each Q4 by its intersection area. The peak considers any cell with more than 1e-12 square metres of overlap. Changes are B minus A. Use consistent units and load cases in both tables.

#### Adaptive transfer in 0.16

Select **Transfer vertical nodal forces, restraints and uniform foundation springs** in the adaptive dialog. Import **loaded.lira.txt** into LIRA. Keep mesh.lira.txt as the geometry input for the next iteration. Run the analysis in LIRA and check solver coordinates, loads, reactions and local results before continuing.

Try the [synthetic example](transfer-example/) from the extracted package directory. The supplied moments are artificial test values for selecting a patch. Use property 1, case 1 and two rings. The example contains a second plate and a second load case with forces of opposite signs.

```text
smart-mesher adapt transfer-example/source.mesh transfer-example/mesh.lira.txt transfer-example/solver.txt transfer-example/moments.csv 1 1 2 demo-output --transfer
```

The supported subset uses scheme 5, metres and tonne-force. Supply separate horizontal type 44 plates with GEI properties numbered from 1 without gaps, ordinary nodal restraints and global vertical nodal forces (0 3). The selected plate can have one positive vertical type 56 spring per node or no springs. Use this option only for a uniform, two-sided vertical foundation. The importer tests proportionality to nodal tributary areas within a rounding allowance. A matching numerical pattern alone cannot identify the physical support model. Other plate properties must have disjoint nodes. Unsupported sections, mixed spring fields and unsupported load records stop the export.

- Existing restraint nodes are locked during smoothing. The selected plate is placed first in the new model. Node, element and spring property numbers can change.
- Bilinear Q4 interpolation distributes each source force to the new nodes. The program checks nonnegative weights, unit sum and reproduction of the application point. A consistent nodal area integral redistributes the original total vertical stiffness.
- **transfer-balance.csv** compares signed Fz, y Fz and −x Fz about the global origin by property and load case. It shows the original solver coordinates and the matched pre-rounding mesh separately. Case 0 records the stiffness sum. The program reads back the new file before publishing the folder.
- **transfer-map.csv** lists node IDs, weights and restrained directions. **transfer-forces.csv** traces each contribution. Sum only contribution_tf because source and destination totals repeat. **transfer.txt** includes the loaded file hash.

Sequential transfer uses forces already present on the previous solver mesh. Repeated projection can spread concentrations, even when resultants match. Use original forces whenever available. The transfer check covers exported actions and stiffness. Reaction equilibrium requires a separate solve.

#### Transition selection in 0.15

The four base layouts can each have an alternative that carries the finer mesh across nearby boundary or bearing cells. Growth stops after two passes or before doubling the initial active vertex count would be exceeded. A local search tests single and paired node moves in global coordinates. Each precision correction is limited to 0.00003 m from the smoothed location. Contours, opening edges and nodes outside the smoothing patch stay fixed during this search. The earlier smoothing step can move internal nodes. A bearing is a quality zone, not a prescribed mesh line.

The program compares up to eight layouts at full precision and after rounding X and Y to five decimal places in metres. A severe flag means an angle below 59.99° or above 120.01°, or a longest-to-shortest edge ratio above 2.5. The broader review filter uses 75° to 105° and ratios up to 1.6 near edges and bearings or 2.0 elsewhere. These are geometric screening thresholds. A clear severe count alone does not establish solution accuracy.

In `adaptive-options.csv`, the selected row has `selected=1`. Rim includes opening edges and cells that also touch bearings. Support counts exclude the rim. Span covers the rest. The severe and review columns count a cell once if either precision triggers the filter. Rounded columns count only severe flags at five decimals. The ranking minimizes severe rim and support counts first, then their rounded counts, then severe span flags, review counts by region and finally mesh size. Failed geometric trials are excluded and recorded in report.md when another trial succeeds.

### Fitted contours and plate moment checks

Open [wings.mesh](wings.mesh) in the desktop app or run the CLI. This mode accepts a single ordered `contour` in the local frame. Use a simple quadrilateral, or an orthogonal core with optional convex caps at vertical returns. A cap can include 45° edges. The local frame must follow the core. One near-rectangular internal `void` is supported. A `bearing x1 y1 x2 y2 radius` record prioritizes cells near a segment or point. It does not create physical restraints.

The step is a target. The generator grades both axes near opening corners, compares [wing layouts](#projecting-wings-in-027) and exports conforming quads. The edge and seam layouts use internally paired and subdivided triangles. It checks areas, boundary lengths, topology and positive corner Jacobians. Review remaining flags in quality.csv. Q1–Q4 are local sides in the edge inspector. Standard polygon and imported-model workflows remain separate.

```text
smart-mesher plan wings.mesh 0.30 new-folder
smart-mesher converge steps.txt trend.csv 5
```

The second command is an offline postprocessor. Provide at least three lines of `step;solver-input.txt;moments.csv` in descending step order. Paths are relative to the manifest. Use actual LIRA solver inputs with horizontal plates (42 or 44) and optional springs (56), one section per plate, one consistent material ID per study region. Export matching comma-delimited RES data with header `case,element,type,section_count,Mx,My,Mxy` and a row for each plate and load case. Use the same units across runs. Verify matching loads, restraints, materials and result provenance separately. Geometry checks compare area and centroid per property.

Output reports the area-weighted mean and 95th percentile of the larger absolute principal moment, the peak and its FE number, and absolute percentage changes relative to the previous run. A zero baseline followed by nonzero values requires review. Both consecutive pairs must meet the specified threshold. This diagnostic cannot establish convergence at singularities or replace engineering checks. Native SPF extraction and solving the adaptive export require external software.

[Model Converter](https://github.com/freeCADelka/scad_lira/tree/main/tools/converter)

Generate an all-quad slab plan or refine connected floors, beams, walls and columns from a static text model. Review the joints in 3D, select an elevation to inspect the mesh and compare load totals before and after subdivision. Files stay local.

![Three slab levels with wall panels, columns and beams](desktop.png)

**Preview 0.31.0** · [Automatic direction](#automatic-direction-and-corner-alignment) · [Review flagged elements](#inspect-perimeter-and-opening-edges) · [Adaptive repair](#automatic-perimeter-repair) · [Repair impact](#compare-perimeter-repair-at-one-spacing) · [Wall intersections](#wall-intersections-and-piers) · [Wall tip example](#free-wall-tips) · [Select a mesh](#select-a-mesh) · [Build and solve a series](#build-and-solve-a-series) · [Local grading](#local-grading) · [Beams and subdivided walls](#connected-floors) · [Compare 2–6 LIRA solutions](#compare-lira-solutions)

## First mesh in a minute

1. Extract the ZIP and open **SmartMesher.exe** on Windows x64 with .NET Framework 4.8. The executables are unsigned. The language switch on the top bar remembers your choice on this PC. Input keywords, export schemas and report files stay the same.
2. The built-in **Three levels** example opens at a target spacing of 0.60 m. In **All levels / 3D**, green lines show wall contacts, brown lines show beams and dark lines show column axes.
3. Pick **Z = 6.4 m** in the elevation list to see the roof setback. Blue marks perimeter and opening edges. Green marks support contact, including corner contact. Orange calls for a closer look. Hover for element ID, area, minimum angle, edge ratio and scaled Jacobian. Scroll to zoom and double-click to fit.
4. Change **Target spacing** to 0.40 m and press **Build mesh**. Try **Plan** to edit a slab with two columns and an opening. **Three levels** restores the multi-level input.
5. Choose **Export checked files** and type a new folder name. The export always includes the full model, even when viewing a single floor. Existing folders are protected. Start with `report.md` and `levels.csv` before importing either archive.

## Automatic direction and corner alignment

**Auto direction and corners** starts on for editable plans in the desktop app. It includes perimeter repair. To try it, open [bearing.mesh](bearing.mesh), select **Local grading at supports and joints**, set the spacing to 0.50 m and choose **Build mesh**. The status line gives the global U bearing followed by boundary warning counts at three stages. The stages are the initial mesh, the first perimeter pass and the final corner adjustment.

![Automatic alignment on the rotated pentagon with an internal wall guide](bearing.png)

The pentagon and its wall are rotated 36.87° inside a drawing frame already rotated 12°. The selected U axis points 48.87° counterclockwise from global X. The local view puts the 4 m wall along U. The SCAD and LIRA exports keep the original global vertices and wall ends. The example gives 1,240 slab quads and 46 → 12 → 4 boundary warnings.

### How the axes are selected

For a `polygon`, the program tests axes derived from edge bearings and the two drawing axes. A compatible sweep needs parallel returns along V. Other edges must stay within 30° of U, extended to 40° on segmented runs. The program favors lower skew, then a longer total projection along U, then a smaller rotation. Walls must align with the selected axes. An axis-aligned rectangular opening or column footprint restricts the choices to the drawing axes or a quarter turn. The program checks transformed coordinates against the supplied vertices and keeps the original text in `source.mesh`. `slab` and `outline` keep the supplied axes. The existing polygon and clearance limits still apply.

The corner pass works on mapped `polygon` and `outline` plans with remaining perimeter warnings. It tests joint movements of nearby interior nodes to change row directions around corners and slope changes. Trials keep the exterior and opening vertices, support cells, prior local patches and element connectivity fixed. The program rejects new flagged cells, inverted corners and excessive edge lengths. It compares the count of flagged boundary cells first, then span flags and shape error. Individual flagged span cells can become less regular within the angular and edge limits. A fixed corner angle may keep a warning even when both adjoining runs improve.

- `direction.csv` gives the basis, number of edge-compatible candidate axes, rotation relative to the frame, global bearing, maximum projection discrepancy in metres, three warning counts and number of nodes adjusted during corner alignment.
- `corners.csv` gives each turning vertex, its global coordinates, the interior angle on the slab side and the two incident boundary element IDs. The last columns count distinct flagged incident edge cells before and after corner alignment. A rectangular opening has four 270° turns.
- **Mesh series… → Before and after perimeter repair at one spacing** keeps the same selected axes for both exports. Use `after/edge-warnings.csv` for the final list. Arrow buttons in the inspector select runs. **F8** advances through individual warnings.

The desktop option and `--auto-direction` apply to plan files. Existing SCAD and LIRA TXT models keep their axes and the earlier repair workflow. To use the manual plan workflow, clear **Auto direction and corners**, then choose the desired perimeter repair setting. Some rotated polygons require the automatic basis to be representable.

Try [steep.mesh](steep.mesh) with local grading at 0.58 m for a more difficult case. The two 29° slopes produced 202 → 142 → 64 boundary warnings. Use the element list to review the remaining angles. These counts describe the supplied geometry only.

## Inspect perimeter and opening edges

Select **Inspect edges** above the plan. From the 3D view this opens the active floor. Use the arrows to step through the runs or click a cell on an exposed side. At an outer corner, click again to switch sides. **Zoom to FE** centers the marked element. Double-click to fit the floor. Changing the elevation restarts the ranking for that floor.

![Selected edge of an opening and its highlighted cell](edge-plan.png)

Choose **Next flagged FE** or press **F8** to zoom to a flagged element on the current floor. Use **Shift+F8** to step back. The yellow cell, its ID, angle range and longest-to-shortest edge ratio refer to that one element. The arrows return to run inspection. Switching floors starts a new list.

![Zooming to the second flagged boundary element](warning.png)

`edge-warnings.csv` lists each flagged perimeter or opening cell once per floor in navigation order. Corner cells belong to the first ranked run that contains them. The file includes the reason (`angle`, `ratio` or `angle+ratio`), the mean global X and Y coordinates of the four nodes in metres, elevation, both extreme angles, edge ratio and minimum scaled Jacobian. Compare the same element ID in the before and after files. The warning numbers can change. A clear mesh gives a header-only file.

A run is a continuous exposed side in the U–V grid. It may follow several slopes on a mapped outline. The overlay follows the actual geometry. Red indicates at least one flagged cell on that run. Purple indicates a run within the inspection limits. Yellow marks the cell selected for review.

Try [edge-review.mesh](edge-review.mesh) at 0.50 m for a deliberate angle warning. For each run, the viewer compares the maximum edge ratio divided by 1.6 with the largest absolute deviation from 90° divided by 15°. The larger value determines which cell to mark, with the ratio breaking a tie. The two maxima can occur on different cells. Runs with flags appear first, then the viewer sorts by this normalized value within each group. These limits are screening criteria for mesh geometry.

Every export includes `edge-inspection.csv` in the same order as the viewer, with rank restarting at 1 on each floor. The file records the measured length in metres, the two element IDs for the maxima, the governing check and the highlighted `selected_fe`. Grid coordinates identify the run before outline mapping. A corner cell can contribute to two sides, so adding the flag counts can count the same cell twice. The inspector only reads the mesh.

## Compare perimeter repair at one spacing

To inspect a completed run offline, choose **Mesh series… → Show solved pair**. The built-in [27 result groups](repair-values.csv) come from two LIRA-SAPR 2024 R2.3 analyses of the synthetic [repair-test.lira.txt](repair-test.lira.txt) model. Filter by load case and select a row for the signed change at the indicated source node.

![Signed change at node 3 in the first load case](impact.png)

### Run the example

1. Choose **Open file…**, set the file type to **LIRA archive (*.txt)** and open `repair-test.lira.txt`. Select **Local grading at supports and joints**, set **Target spacing** to 0.60 m and choose **Build mesh**.
2. Open **Mesh series…**, check **Before and after perimeter repair at one spacing**, enter 0.60 and select **Build pair…**. Choose a new folder. This mode controls the repair setting separately for each run.
3. Review `repair.md`, `node-changes.csv`, `after/edge-repair.csv` and both mesh reports. The program checks connectivity, property IDs, loads and restraints. Original nodes, exposed edges, direct support cells and wall, beam and column nodes must stay fixed. Only generated interior nodes may move in plan. If none move, the program skips analysis.
4. For a supported TXT model with explicit loads, save any other LIRA work and choose **Solve in LIRA 2024…**. See the [solver requirements](#compare-lira-solutions) and [stop behavior](#build-and-solve-a-series). Two uniquely named copies remain open in LIRA. The reader checks the source, reconstructed meshes, protocols, solver build and exported header fields 28 and 50–55 before comparing results.
5. Open **View results…** or read `comparison/comparison.md`. The `summary.csv` file lists each group maximum. Use `samples.csv` to inspect all matched values and coordinates.

![Same spacing and slab count before and after repair](pair.png)

**Reading the numbers** · Each group combines one case, object kind and component. The two values are taken at the same location where the absolute change is greatest. The signed change equals after minus before. The percentage uses the largest absolute **before** value across the group as denominator and stays blank for peaks at or below 1e-10. This mode has no acceptance threshold. Use a [decreasing series](#build-and-solve-a-series) to study refinement separately.

**Measured example** · The 9 × 6 m slab has four columns, a wall and a beam. Each run produced 888 slab quads. Repair shifted 87 interior nodes. On both 9 m sides, the worst edge ratio fell from 1.505 to 1.463 while the largest angle error increased from 0° to 2.877°. The worst contact ratio stayed at 1.500. Three load cases gave 279 matched values at 21 original nodes and the ends of five members. The largest absolute DZ change was 0.000102 mm at node 3 in case 1. These measurements describe this example only. The comparison covers global DX, DY, DZ and local member-end N, My, Qz. It excludes reactions, shell forces and stresses, and cannot establish convergence or design adequacy.

## Automatic perimeter repair

Open [edge-bays.mesh](edge-bays.mesh), choose **Local grading at supports and joints**, and leave **Auto direction and corners** selected. Set **Target spacing** to 0.60 m and press **Build mesh**. **Inspect edges** shows the earlier and final metrics for the same run even when its rank changes. To see the first pass only, clear **Auto direction and corners** and enable **Improve mesh along edges and openings**. Clear both boxes and rebuild for the original mesh.

![Before and after counts for the upper boundary of the small sloping example](repair-plan.png)

For [edge-review.mesh](edge-review.mesh) at 0.50 m the first pass takes the top run from 16 to 6 flagged cells. The count across the entire slab boundary falls from 18 to 8 on the first pass and to 6 after automatic corner alignment. Both runs still include the fixed corner angles. An improved run can still need review.

The first repair pass keeps the mesh connectivity, boundary vertices, source nodes, support cells and prior local patches fixed. It operates after the initial grading pass. It works on supported plans and text models in standard, refined and local modes. Nested subdivision of existing wall rows disables it.

- On straight stretches, the first interior row moves toward a spacing based on the geometric mean of the two neighboring edge lengths. A taper can introduce up to 3° of angular deviation from a right angle on a previously rectangular run. Its worst ratio must improve by at least 0.01.
- On sloping upper and lower boundaries the program moves interior nodes along mapped grid lines toward a normal alignment. It tapers the shift where the surrounding rows have angular clearance and reduces the move locally at tight intervals.
- On flagged inclined runs of `outline` and `polygon` plans the program also tests combinations of neighboring shifts using dynamic programming. Each candidate column extends at most 32 rows into the slab. The search ranks compatible choices by the number of boundary warnings cleared, then span warnings cleared, then boundary shape score. A guide axis can shift away from its actual support if all four neighboring cells are free. Contact cells, corners, openings and boundary nodes stay fixed. The search keeps the original repair if the combined candidate fails validation or loses an earlier correction. The TXT workflow is unchanged.
- The program rejects new flagged cells, inverted corners and excessive edge lengths. It compares the mean of `((ratio − 1) / 0.6)² + (deviation / 15°)²` on each affected run. Lower values are preferred. Among candidates that improve the score, removing more flags takes priority. Individual span cells can become less regular.
- A final check covers area, load balance by case and elevation, support quality and zone flag counts. Failed validation restores the preceding mesh and records a rollback in the report. These thresholds guide geometric screening. Check forces and displacements separately in the solver.

### Rotated slab test

The 328 m² example has two openings, an entrance recess, sloping sides, three wall intersections and four rectangular piers. Each row compares local grading at the same target spacing, with repair off and on. Counts refer to distinct slab cells.

| Step | Quads | Initial boundary flags | 0.10 boundary flags | 0.11 boundary flags | 0.12 boundary flags | All flags before → after in 0.12 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 0.50 m | 15,780 | 173 | 65 | 24 | 10 | 978 → 456 |
| 0.60 m | 12,429 | 156 | 70 | 34 | 10 | 876 → 454 |
| 0.65 m | 12,008 | 155 | 60 | 34 | 10 | 870 → 433 |

For each spacing the serialized slab connectivity and coordinates of all boundary and support nodes matched the uncorrected export. At 0.60 m the mean angular deviation on the upper edge fell from 18.43° to 11.44°. The maximum stayed at 18.43°. All 10 remaining boundary flags concern angles. Inspect those cells and the transition region separately. These geometry checks use a synthetic plan without loads. They do not measure solver error.

## Two inputs

### Connected floors

Choose **Open file** and select **LIRA archive** for [beams.lira.txt](beams.lira.txt), [levels.lira.txt](levels.lira.txt) or [junction.lira.txt](junction.lira.txt). Choose **SCAD archive** for a SCAD TXT file. The mode cannot be inferred from the extension.

The program groups slabs by Z and uses the union of all locked X and Y coordinates. Each level keeps its own footprint, openings and guides. The same strip subdivisions run through all levels, including floors with different outlines. An element spanning two slabs is processed once. A wall must share a full plate edge at each attached end. Its vertical rows match neighboring panels in the same tier. Every wall segment at a slab is checked against the slab node IDs. The 3D view is a [fixed transparent projection](assembly.png).

A **horizontal type 10 beam** must follow one full source slab edge at its elevation and share both node IDs. Split a longer member at source plate corners before import. Each child follows a slab edge. The generator preserves the original section, end order and uniform global line loads, including on beams drawn in reverse. Inspect the first and last child IDs in `contacts.csv`.

**Previously subdivided walls** can have several rectangular type 44 rows per tier. Each vertical strip must keep a constant plan trace and share complete seams with its neighbors. The program detects these rows and uses the same integer subdivision factor for each source plate edge. It rounds the longest slab side or wall row height divided by the target spacing up to a whole number. This preserves existing joints and can produce many cells. Choose a smaller step than the longest source side to get a finer mesh. Local grading is disabled for this pattern.

A vertical bar marks a point on the grid. The program preserves bar orientation, section, restraints and applied actions. It does not infer a column footprint, rigid link, line support or bearing area from a section name.

### New plan

![Polygonal plan with a recessed entrance, opening and support zones](setback.png)

**Modeling boundary.** In plan mode walls and columns are geometric guides only. The output contains slab shells with the specified property. Supply physical connections, restraints, springs and loads separately. Do not solve an unrestrained standalone slab as a building.

Use a UTF-8 `.mesh` file with one feature per line. Coordinates, widths and thicknesses are in metres. Coordinates are local to the optional frame. Decimal points and decimal commas work. A hash starts a comment.

```text
frame 0 0 -3.2 0
plate 3000000 0.2 0.32
slab 0 0 18 9
slab 0 9 12 12
opening 7.5 3 10.5 6
wall 1.5 1.5 1.5 10.5
column 4.5 7.5 0.6 0.6
```

| Keyword | Arguments | Purpose |
| --- | --- | --- |
| `frame` | X Y Z angle | Optional origin and counterclockwise rotation about global Z, in degrees. The preview stays in local U–V axes. |
| `plate` | E nu thickness | One stiffness set. E in tf/m². Enter your own material data. |
| `slab` | U1 V1 U2 V2 | Opposite corners. Join several non-overlapping rectangles edge to edge. |
| `polygon` | U1 V1 U2 V2 ... | One simple boundary, including recesses, returns and supported inclined runs. |
| `outline` | U1 V1 U2 V2 … | One ordered boundary with two piecewise linear chains. Use this in place of all slab records. |
| `opening` | U1 V1 U2 V2 | Remove a rectangular area covered by the slab. |
| `wall` | U1 V1 U2 V2 | Lock a horizontal or vertical axis and both ends. |
| `column` | U V width depth | Lock the centerlines and all four footprint edges. |

The supplied [courtyard](courtyard.mesh) and [rotated slab](rotated.mesh) are synthetic examples. The material values illustrate file syntax.

#### Polygon with returns and angled edges

[setback.mesh](setback.mesh) combines an entrance recess, an opening and a sloping edge. Choose either winding direction and omit the repeated closing vertex.

```text
plate 3000000 0.2 0.28
polygon 0 0 6 0 6 3 12 3 12 0 18 0 18 12 12 12.6 6 12 0 12
opening 7.5 6 10.5 9
wall 3 3 3 9
column 6 6 0.6 0.6
```

Use one of `polygon`, `outline` or `slab`. The polygon accepts simple orthogonal contours including C and U shapes. Use 4–512 vertices and merge consecutive vertical edges in the selected frame. Between vertical edges, U must change monotonically. Single-segment runs may slope up to 30° from local U, multi-segment runs up to 40°. Each inclined run needs its own non-overlapping V interval clear of other runs, guides and openings, plus space for a transition. Rectangular openings must be internal. The sweep rejects crossings and checks final area and total boundary length against the original vertices. Curves and unrestricted oblique polygons are outside this version.

#### Legacy outline

In [faceted.mesh](faceted.mesh), start at the lower left. Traverse the lower edge with strictly increasing U, go vertically up the right end, then traverse the upper edge with strictly decreasing U. Both ends must be vertical in the local frame. Omit the repeated starting point.

```text
outline 0 0 6 0 12 0.6 18 0 18 12 12 13.2 6 12 0 12
```

The outline accepts 4–512 vertices. Either chain may have inward or outward bends up to 30° from local U. The highest point on the lower chain must stay below the lowest point on the upper chain. Rectangular openings must be internal and separated. Openings and support guides must fit within that common horizontal band. The program keeps that region straight, locks each boundary vertex and interpolates the rows between the protected region and each angled edge. It checks net area and total boundary length. Narrow transitions, overhangs, curves and arbitrary free-form polygons are outside this version.

### TXT input limits

In **Open file** choose the SCAD or LIRA TXT filter explicitly. The source must follow the [static exchange profile](https://github.com/freeCADelka/scad_lira/blob/main/docs/format.md). Smart Mesher accepts a **narrower** subset.

- One connected horizontal region per elevation, with 1–64 slab levels and rectangular type 44 plates along global +X and +Y. Optional one-node springs are supported.
- Each pair of adjacent elevations needs at least one connecting type 10 bar or type 44 wall. Use vertical bars, axis-aligned rectangular wall panels and shared source node IDs. Split members at every slab elevation. A single additional tier can extend below the lowest or above the highest slab. Exterior wall panels must share a common end elevation on each side.
- The program rejects skipped levels, unattached members, duplicate contacts, hanging plate nodes, coincident IDs and bars along a wall end on the same side. A connectivity check cannot establish structural stability.
- Original node IDs, point restraints, nodal springs, nodal forces and couples stay at their nodes. A uniform global pressure is copied to each child of its loaded parent. Element numbers change. Use `quality.csv` for the map.
- A row of restrained nodes remains a set of point restraints. New intermediate nodes receive no inferred restraints. A guide at a spring or restrained node carries no assumed footprint.
- A rotated or faceted plan can be generated for export. The TXT refinement reader requires axis-aligned rectangles, so it cannot re-refine an angled plan export. Rebuild locally graded meshes from the original input as well. Curved or diagonal beams, wall openings within a strip, local element loads, unresolved joints, triangles and nonplanar elements are excluded.
- Units are m and tf. Check the warnings if the source omitted its unit record. A native `.lir`, `.spr` or `.spf` requires a supported export first.

## Reading the result

| Output | How to use it |
| --- | --- |
| `mesh.lira.txt`, `mesh.scad.txt` | Import the chosen text model into the receiving software. |
| `preview.png`, `report.md` | Review the lowest plan, local axes, perimeter, net area, worst ratios and warnings. |
| `levels.csv`, `level-01.png`, ... | Check slab areas, boundary lengths, ID ranges and quality by elevation. Perimeter and support counts overlap. Separate images are included for multi-level runs. |
| `quality.csv` | Locate each slab cell by Z, refined ID, source parent (0 for plans), local corners, area, edge ratio, min/max angle and minimum scaled Jacobian. |
| `edge-inspection.csv` | Review final boundary runs ranked by floor. |
| `edge-repair.csv` | Compare flags, maximum ratios, maximum and mean angular deviations, and scores. Results include `improved`, `within_target`, `locked`, `quality_limit` and `validation_rollback`. Only written when repair is selected. |
| `edge-checks.csv` | Compare each run before and after the junction pass in local mode, prior to perimeter repair. |
| `contacts.csv` | Map each detected column, wall or beam to its original slab nodes, base and far elevations, refined IDs, segments per attached edge, vertical rows and attachment at both ends. |
| `patches.csv` | Check point supports, footprints and free wall tips, including the fraction applied and the reason for each skip. Only written in local mode. |
| `original.lira.txt`, `refinement.txt` | Keep the normalized source, spacing, mode and SHA-256 digests with the export for comparison. Only written for TXT input. |
| `assembly.png` | View attached walls and bars in a transparent projection. Only produced for detected structural members. |
| `balance.csv` | Compare global forces in tf and moments about the origin in tf·m per case. Counts can increase when pressure is subdivided. A header alone means there were no cases. |
| `level-balance.csv` | Verify each loaded elevation or tier independently for each case. Point loads and slab loads use their own Z. A wall or bar load uses the Z interval of the original member. |
| `lira-readback.csv`, `scad-readback.csv` | Compare the refined model to each serialized archive using the shared readers. A geometry-only run reports NO LOADS. |

### Local grading

![All-quad slab around a central opening and two supports](local.png)

Choose **Plan** to open [local.mesh](local.mesh) with **Local grading at supports and joints** enabled. Build at 0.60 m. Toggle local grading off, keep **Extra refinement at supports** on and build again to compare cell counts.

The initial local pass keeps the main grid and redistributes generated nodes around isolated points or column footprints. It omits the extra full-length offset lines for those guides. The displacement tapers to zero within three strips. The perimeter, openings, source nodes and locked axes stay in place. Small angle changes are allowed in the span. Contact cells in an accepted patch must retain right angles.

The generator tries inward shifts from 38% down to 8% of the adjacent spacing. A trial requires positive corner determinants, angles from 75° to 105° and ratios up to 1.6 at supports and 2.0 elsewhere. A nearby wall, beam, boundary, locked station or another patch can prevent a shift. Check `patches.csv` before using the mesh. If a location was skipped, inspect it and try the full support refinement mode.

### Wall intersections and piers

Open [junctions.mesh](junctions.mesh), enable **Local grading at supports and joints**, set **Target spacing** to 0.60 m and build. Export to a fresh folder. The 24 × 12 m slab is rotated by 12° and has two openings, three types of wall intersection and a 1.2 × 0.4 m pier footprint. Walls and footprints on a plan are geometric guides. Use a supported TXT model for actual members and applied loads.

| Check on this plan at 0.60 m | 0.7.1 | 0.8.0 |
| --- | ---: | ---: |
| Slab quads | 9,429 | 8,631 |
| Worst edge ratio at the T | 1.481 | 1.333 |
| Worst edge ratio at the cross | 1.481 | 1.333 |
| Worst edge ratio at the L | 1.000 | 1.000 |
| Worst edge ratio along the perimeter including openings | 1.531 | 1.500 |

An edge ratio of 1 means equal edge lengths. Check the angles too. At 0.70 m the same example takes a different path. The pier ratio falls from 1.475 to 1.333 with 124 additional quads. These are geometric comparisons on a synthetic input. Verify the effect on forces and displacements using separate solved meshes.

The program first builds the 0.7.1 mesh. It identifies corners, tees and crosses on each side of the slab independently, skips straight seams and checks cells around column axes or footprints. If a target ratio exceeds 1.20, it can try moving the first generated offset from 0.45 to 0.50 times the spacing on wall and column stations. It can also try additional subdivisions on up to eight promising intervals, together or individually. Each trial reruns grid sizing, local adjustments, member generation and load checks. There are at most six trials, fewer on large models. Fixed geometry stays in place. Generated nodes and element IDs can change across connected floors.

A trial must improve at least one target's worst ratio by 0.01 or more. It must preserve or improve the worst ratio at every other checked site, including free ends. Each continuous boundary run, including each side of a cutout, has its own limits based on the previous maximum ratio, angular deviation and flag count. The same checks cover the full perimeter, supports and attached wall rows as groups. Additional flags in the transition ring or span reject the trial. Total element count may grow by at most 5% over the starting mesh. These thresholds guide the search. Individual cells within a run can still change shape.

- `junctions.csv` lists local coordinates, kind, slab side, incident cells, before and after ratios and the final worst element ID. The desktop counter includes improvements of at least 0.01 at intersections and columns. Free ends are recorded separately from that count.
- `edge-checks.csv` lists boundary runs in the plan grid. For example, `-V` marks the exposed side toward decreasing V. The line coordinate is V and the start and end are U. Compare ratios, deviations from 90° and flagged cells on the same row.
- `strip-trials.csv` records accepted and rejected changes. `UV` denotes offset adjustment. `U` and `V` mark split intervals. Rows with the same trial number belong to one candidate. A rejected candidate leaves the last accepted mesh intact.

### Free wall tips

Open [wall-tips.mesh](wall-tips.mesh) as a plan, set the spacing to 0.60 m, enable **Local grading at supports and joints** and rebuild. The floor has a recess, two openings, four column footprints and three walls. The same adjustment runs on eligible walls in supported TXT models. Multi-row wall subdivision still uses the nested method.

![Wall end before and after the local adjustment](wall-tips.svg)

At a free end the program tries to move three generated nodes along the wall axis, just beyond the tip. It uses the two transverse spacings to choose a target width and limits movement to one quarter of the smaller adjacent axial spacing. The two cells ahead of the tip must remain rectangular. Neither edge ratio may deteriorate and the worse ratio must improve. Transition cells in the span can skew within the local quality limits. Existing mesh connectivity, wall nodes, locked coordinates and perimeter cells stay fixed. Straight seams and junctions are excluded. Openings, nearby supports and overlapping patches can prevent the change.

In `patches.csv`, `wall_tip` rows use the tip coordinates. The signed shift is positive away from the wall. The two ratios refer to the cells directly ahead of that tip. The fraction is the absolute shift divided by the original width. A blank ratio indicates an early clearance or geometry check. For a series, `zones.csv` covers all cells at wall ends and junctions.

### How spacing is selected

Outside nested subdivision, **Extra refinement at supports** is automatic for multiple levels. In the desktop app it starts enabled. For single-level command-line jobs, add `--refine` to enable it. For guides using full strips, where space permits, the initial two offsets from a guide are 0.45 and 1.05 times the target spacing. Contact strips target at most half the requested spacing. Enhanced mode requires right angles at contacts within 0.00001° and targets edge ratios up to 1.55 in critical strips and 2.0 in the span. These are inspection settings. Narrow clearances may require a smaller target or a different layout.

The edge ratio for an oblique cell is its longest edge divided by its shortest. The scaled corner Jacobian is the signed sine of the corner angle. Cell orientation is checked before computing the minimum. The software marks angles under 75° for review and rejects angles below 60° (except for the flagged physical corners described in 0.28), ratios above 2.5 in the span, or ratios above 1.8 at contacts, wall panels or boundaries. These thresholds guide mesh inspection and do not certify a design.

The generator partitions the plan at all feature coordinates, inserts offset stations near supports where space allows and subdivides the strips. Adjacent strip widths are smoothed. The grid shares nodes across tile boundaries. Since grid lines extend across the plan, a narrow gap may increase the cell count far from a support. The tool does not move guides to hide a short gap.

For a rectangle, the edge ratio is the longer side divided by the shorter side. The original single-level mode targets ratios up to 1.7 in critical strips and 2.3 elsewhere. A cell touching the perimeter or a support is flagged above 1.6 and rejected above 1.8. The span review threshold is 2.0. These are software heuristics for this grid family. See [quadrilateral quality metrics](https://coreform.com/cubit_help/mesh_generation/mesh_quality_assessment/quadrilateral_metrics.htm) for broader background. Review the mesh and test [solution convergence](https://www.comsol.com/paper/download/62568/gobbert_paper.pdf) before relying on analysis results.

TXT refinement rounds newly inserted coordinates to five decimal places in metres to match the tested LIRA solver export. Locked source nodes keep their original coordinates. Rounding can affect spacing by up to 0.00001 m. The force and moment check uses an absolute tolerance of 1e-9 plus a relative tolerance of 1e-10. It does not establish equivalence of stresses, reactions, releases or stiffness formulations.

Limits include 120,000 candidate cells across the entire stack including voids, a 0.005–100 m target spacing, 5,000 tiles per floor, 10,000 source elements, 220,000 output elements, 25,000 input nodes and 12 MiB input files (2 MB for the plan editor). The minimum permitted station gap is the larger of 0.0001 m and target spacing divided by 40. Unsupported geometry stops the operation.

## Build and solve a series

![Three exports from one original model](series.png)

1. Build a single mesh to check the model and the refinement settings. Open **Mesh series**. Enter two to six strictly decreasing spacings in metres separated by spaces. Both decimal points and commas are accepted.
2. Select **Build series** and name a new folder. Each run starts from the same model. Smart Mesher checks that each smaller spacing produces more slab cells. A failed build leaves no partial series.
3. Inspect `selection.md` and `series.csv`, then review the contacts, load balance and warnings in `mesh-1`, `mesh-2` and subsequent folders. Plan inputs can be exported for inspection. Automatic solving requires a supported TXT model with explicit loads.
4. To run the checked series, choose **Solve in LIRA 2024** and confirm. Use a short local output path. Save other work before starting and leave LIRA alone while the series runs. The program imports new copies under unique names, runs one analysis at a time and checks each result against the expected mesh. The documents remain open in LIRA.
5. The results window opens after the last successful analysis. The `comparison` folder contains the study or two-run comparison described below. An `SM_*.csv` file maps each export to its solver name. The `_input` suffix identifies the intermediate import copy.

**Stop series** requests cancellation between operations. It does not terminate an active LIRA analysis. If a solve or validation fails, inspect the last protocol in LIRA before restarting. Prepared meshes and solver files remain available. The protocol wait limit is 30 minutes per run. A modal dialog in LIRA may require attention before control returns.

This preview uses the installed LIRA-SAPR 2024 x64 automation server and the result reader requirements below. The application does not choose design loads, certify convergence or automatically select a final mesh. The synthetic **Three levels** input completed an end-to-end series at 0.60, 0.40 and 0.25 m in LIRA-SAPR 2024 R2.3. All 36 trend directions and reported maximum locations matched the independent runs.

## Select a mesh

**Mesh series** ranks the spacings you enter. The highlighted row is provisional until the analyses finish. Hover over a zone for its element count, flags, worst ratio and angle error, element IDs and elevations. **Review** counts slab warnings from the original mesh report. Each **!** marks a separate zone check. A cell can belong to multiple zones.

1. Check the perimeter first, including openings and slabs touching a corner of the boundary. The largest edge divided by the shortest must stay within 1.6 and each angle within 15° of 90° for this screen.
2. Check slab cells touching wall ends, turns, junctions and columns, all direct support contacts, and wall elements next to the slab. The ratio limit stays at 1.6. Direct support cells must be rectangular within 0.00001°. Wall elements are rectangular by construction. A straight seam between panels on the same side of the slab does not create an extra wall end. Column bars use their actual node, while plan guides use the specified footprint.
3. Among the remaining options, keep the best perimeter angle, then perimeter ratio. Next consider the worst ratio at wall ends or columns, all contacts and adjoining wall rows in that order. Then check the angle and ratio of the next ring around wall ends and columns. At each step retain meshes within 0.1° or 0.01 in ratio of the best remaining value. Resolve ties by the fraction of span cells flagged, then total element count, then input order. Ring and span flags use a ratio of 2 and a 15° angle deviation.

For a **solved** comparison, each candidate needs at least two finer references. The candidate and every finer mesh must pass the critical geometry checks. All pairs in that set, including nonadjacent pairs, must pass the response check before ranking. A pair alone can be compared but cannot yield a recommendation.

For each case, member or node kind, component and unit, the numerator is the greatest absolute difference at matching source locations. The denominator is the largest absolute value in that group on the finer mesh. A peak at or below 1e-10 leaves the percentage blank. Any nonzero difference against such a peak blocks the candidate. A set without any measurable response also produces no candidate. The **Change limit (%)** defaults to 5 and accepts 0.01–100. These screening settings are heuristics. The engineer must check convergence, loads, shell behavior, reactions and design requirements independently.

| File | What to inspect |
| --- | --- |
| `selection.md` | Decision and reason for each run. After an automatic study, open `comparison/selection.md` for the solved decision. The series root keeps the geometry-only ranking. |
| `selection.csv` | Machine-readable decision per mesh, with the change limit for solved studies. |
| `zones.csv` | Zone counts, flags, worst ratios and angle errors with element IDs and levels. |
| `response-screen.csv` | Every solved pair and group, including the controlling source ID, node, change, peak and limit check. |

**Try the example.** Three spacings of 0.60, 0.40 and 0.25 m give 2,166, 4,355 and 9,943 elements. Geometry favors 0.40 m. Its worst wall row ratio of 1.250 is close to 1.248 on the finest run. The solved example gives **no candidate at 5%**. In case 2, beam 27 at node 5 has a Qz change of 1.88606 tf from the first mesh to the last. The finer group peak is 4.60494 tf, so the change is 40.96%. Adjacent comparisons alone show 23.11% and 23.21%. Change the threshold in the built-in example to explore the decision without running a solver.

## Compare LIRA solutions

![Three mesh sizes and the largest changes between consecutive solutions](comparison.png)

Open **Compare LIRA results → Show solved example** to inspect [36 groups](beams-summary.csv) without a solver. The app reads [744 values per mesh](beams-values.tsv) from three LIRA solutions of the synthetic three-level model. For new runs, Smart Mesher reads completed solutions through the installed [LIRA results API](https://help.liraland.com/ru-ru/extensions/lira-fem-res-api.html). Use the automatic series above or compare existing runs with the manual workflow below.

1. Export two to six meshes from the same **loaded TXT model** using the same refinement options. Use separate new folders and keep all files together. Each successive mesh needs a smaller target spacing and more slab cells. Version 0.12.0 reads exports from 0.4 through 0.9. Use the same perimeter repair setting on every run. Repaired TXT exports use revision 0.9. With repair off, the existing grading metadata is preserved. Older exports retain their original local grading when rebuilt. Keep local runs from the same grading revision together.
2. Import each folder’s `mesh.lira.txt` into LIRA-SAPR 2024 x64. Keep the original numbering, loads, units and model settings. Give the runs distinct names such as `Beam060`, `Beam040` and `Beam025`. Solve each model and keep its solver files.
3. In **Compare LIRA results**, set **Meshes** and fill the rows from coarse to fine. Browse to each export’s `refinement.txt` on the left and the solver-generated TXT on the right, for example `%PUBLIC%\Documents\LIRA SAPR\LIRA SAPR 2024\Data\Beam060.txt`. Choose **Compare and save** and name a new folder.
4. For three or more meshes, read **study.md** for every step. The desktop table shows the last two intervals. Compare **Prior |Δ|** with **Last |Δ|**. Orange marks a larger absolute difference. Hover over the trend for the prior location. A maximum can move between members or nodes.
5. Check the same source ID and node across steps using the signed values in `pair-1/samples.csv`, `pair-2/samples.csv` and subsequent pairs. `history.csv` lists every group for each interval. `trend.csv` compares the latest two intervals and includes both locations. With ties, the first maximum is reported. The movement flag stays blank if either maximum is zero.

Each pair contains `comparison.md` with solver fingerprints, `summary.csv` with group maxima and `samples.csv` with signed values, coordinates, section and element IDs. Two-run comparisons retain the original layout with these three files directly in the output folder.

The reader requires the default public Documents **Data** and **Work** folders, a successful Russian 2024 calculation protocol and the registered 2024 x64 results library. It checks export hashes, regenerates each mesh, matches the solver inputs, checks file timestamps and validates case and result IDs. It supports up to 300,000 paired scalar values. Keep the model names unique and avoid recalculating while reading.

**What is compared** · Global DX, DY and DZ in mm at original nodes and local N, My and Qz in tf or tf·m at both ends of original columns and beams. For a split beam, the first and last children supply the original end sections. Each signed difference is fine minus coarse. The percentage is the largest absolute difference divided by the largest fine magnitude for that case, member kind and component. For peaks at or below 1e-10 the field stays blank.

### What the third mesh reveals

| Response | 0.60 → 0.40 m | 0.40 → 0.25 m | Location |
| --- | ---: | ---: | --- |
| Case 1 · max absolute change in DZ | 0.003029 mm | 0.002992 mm | Node 6 |
| Case 2 · max absolute change in beam Qz | 0.8174 tf | 1.0687 tf | Beam 27 at node 5 |

The largest differences grew in 18 groups and fell in 18. The latest beam Qz change in case 2 is 23.21% of the latest group peak. This percentage uses a different peak for each interval. The trend column compares the **absolute** changes in the reported unit. It applies no acceptance threshold. Smaller changes alone cannot establish convergence. The comparison excludes shell stresses, reactions and interior beam stations.

## Command line

For automatic plan direction and local corner alignment use `--auto-direction`. It includes the first repair pass. The `impact` command gives both meshes in the selected frame.

```bat
smart-mesher.exe plan bearing.mesh 0.50 Bearing --local --auto-direction
smart-mesher.exe impact plan edge-bays.mesh 0.60 Corners --local --auto-direction
smart-mesher.exe series plan steep.mesh "0.60 0.45" Steep --local --auto-direction
```

Run from the extracted archive and choose a new output directory each time.

```bat
smart-mesher.exe plan local.mesh 0.60 Local --local
smart-mesher.exe plan edge-bays.mesh 0.60 Repaired --local --repair
smart-mesher.exe lira beams.lira.txt 0.60 Coarse
smart-mesher.exe lira beams.lira.txt 0.40 Fine
smart-mesher.exe lira beams.lira.txt 0.25 Dense
smart-mesher.exe lira Coarse\mesh.lira.txt 0.20 Nested
smart-mesher.exe lira levels.lira.txt 0.60 Levels
smart-mesher.exe lira levels.lira.txt 0.40 FinerLevels
smart-mesher.exe plan setback.mesh 0.60 Setback --refine
smart-mesher.exe plan courtyard.mesh 0.60 Courtyard
smart-mesher.exe plan faceted.mesh 0.60 Faceted
smart-mesher.exe lira junction.lira.txt 0.50 Junction
smart-mesher.exe plan rotated.mesh 0.40 Rotated
smart-mesher.exe scad plate.scad.txt 0.50 Refined
smart-mesher.exe lira Refined\mesh.lira.txt 0.30 Finer
```

Use `impact` with a single spacing to export a matched pair. The second command also solves it. For existing solutions use `impact-read` with the two export folders and their matching LIRA solver inputs in before/after order. Replace `Before.txt` and `After.txt` with the full paths in the LIRA **Data** folder. Each output folder must be new.

```bat
smart-mesher.exe impact lira repair-test.lira.txt 0.60 Repair-check --local
smart-mesher.exe impact lira repair-test.lira.txt 0.60 Repair-solved --local --solve
smart-mesher.exe impact-read Repair-check\before Before.txt Repair-check\after After.txt Repair-results
```

Use `series` to build all variants. The first command only exports the meshes. The second explicitly starts LIRA-SAPR 2024 and compares the results in a separate folder. Review the export-only run first. Add `--repair` to a single build or a series to apply perimeter repair after grading. The optional refinement flags are `--refine` or `--local`.

```bat
smart-mesher.exe series lira beams.lira.txt "0.60 0.40 0.25" Meshes
smart-mesher.exe series lira beams.lira.txt "0.60 0.40 0.25" SolvedMeshes --solve --limit=5
```

For existing solved runs, pass the **export folders** on the command line.

```bat
set "DATA=%PUBLIC%\Documents\LIRA SAPR\LIRA SAPR 2024\Data"
smart-mesher.exe compare Coarse "%DATA%\Beam060.txt" Fine "%DATA%\Beam040.txt" Comparison
smart-mesher.exe compare Coarse "%DATA%\Beam060.txt" Fine "%DATA%\Beam040.txt" Dense "%DATA%\Beam025.txt" Study --limit=5
```

For `compare` or `series` with `--solve`, put the optional `--limit=5` argument last. Exit code 0 indicates a completed export, including studies with no candidate. Check `selection.csv` for the decision. Exit code 2 reports a rejected input or export error. To compile from the full repository run `tools\smart-mesher\build.cmd`. Append `test` for the regression suite.

## Checked examples

| Input | Result |
| --- | --- |
| Beams at 0.60 m | 1,287 slab quads, 792 wall quads, 9 columns, 78 beam segments and 2,223 nodes. All 90 wall contact segments matched. LIRA-SAPR 2024 R2.3 solved the model with 2,164 load applications. |
| Beams at 0.40 m | 2,574 slab quads, 1,664 wall quads, 9 columns, 108 beam segments and 4,440 nodes. All 130 wall contact segments matched. The second solve had 4,353 load applications. The two solutions supplied 744 pairs across four cases. |
| Beams at 0.25 m | 5,852 slab quads, 3,914 wall quads, 9 columns, 168 beam segments and 10,079 nodes. All 190 wall contact segments matched. The third solution adds 744 values across the same four cases. |
| Beams reimported from 0.60 m at 0.20 m | 5,148 slab quads, 3,168 wall quads, 9 columns, 156 beam segments and 8,600 nodes. |
| Free wall tips at 0.60 m | Two tips improved. The worst ratio across 24 tip cells decreased from 1.481 to 1.296. All 6,043 quads, 464 boundary nodes and 92 wall guide nodes retained their connectivity. The worst ratio over all supports remained 1.481. |
| Local at 0.60 m | Both patches applied at 26%. 1,200 quads compared with 1,496 using full support strips. All 32 support cells have right angles, worst support ratio 1.05 and worst perimeter ratio 1.50. |
| Three levels without beams at 0.60 m | 891 slab quads, 792 wall quads, 9 bars, 1,803 nodes. The slabs cover 24, 24 and 18 m². All 90 wall contact segments share slab node IDs. LIRA-SAPR 2024 R2.3 solved this synthetic model and its regenerated TXT matched 1,690 load applications across four cases. |
| Same model at 0.40 m | 1,859 slab quads, 1,664 wall quads, 9 bars and 3,695 nodes. All 130 wall contact segments matched. Both meshes preserve slab areas, perimeters and applied forces and moments. This comparison checks geometry and load transfer only. |
| Setback at 0.60 m with `--refine` | 5,895 slab quads, net 192.6 m², minimum angle 84.29°. Worst perimeter ratio 1.512. All 292 support cells have right angles, with a worst ratio of 1.524. |
| Faceted outline at 0.60 m | 1,416 slab quads, net 210.6 m², minimum angle 78.69°, worst perimeter ratio 1.567 and worst support ratio 1.450. |
| Slab and wall junction at 0.50 m | 216 slab quads, 84 wall quads, 3 bars, 341 nodes. Twelve common wall and slab segments. LIRA-SAPR 2024 R2.3 solved the synthetic model. Its regenerated TXT matched all 303 load applications across three cases. |
| Courtyard at 0.60 m | 1,226 quads, 1,316 nodes, net area 189 m², boundary including opening 72 m. Worst support ratio 1.436 and worst perimeter ratio 1.580. |
| Rotated at 0.60 m | 398 quads at 23°, area 58 m². |
| Spring-supported plate at 0.50 m | 99 shells plus 4 springs, 120 nodes, 105 load applications. LIRA-SAPR 2024 R2.3 solved this synthetic model. Its regenerated TXT matched the refined export. The three global vertical totals were 2.4, 5 and −1.5 tf. |

The multi-level, setback, faceted, courtyard, rotated and spring-supported slab examples passed an independent geometry check on serialized coordinates and connectivity. Live SCAD import remains unverified. Check the solver model separately after import.

[Previous 0.6 guide and test set](https://github.com/freeCADelka/scad_lira/tree/7edf9878a90e4ca8d930032ca5c75ae488bfe120/tools/smart-mesher) · [0.5 guide and test set](https://github.com/freeCADelka/scad_lira/tree/da34b51a48189ee76492d200960e524e1b975594/tools/smart-mesher) · [0.4 guide and test set](https://github.com/freeCADelka/scad_lira/tree/55985c7da36b16644ee840d154277591b1b9ee7a/tools/smart-mesher) · [0.3 guide and test set](https://github.com/freeCADelka/scad_lira/tree/d259ecd225fcdc852e1d62655583edd2773dd59b/tools/smart-mesher) · [0.2 guide and test set](https://github.com/freeCADelka/scad_lira/tree/687ebf022d72ac1a87f1fa3058dbd6d0ff23fdbe/tools/smart-mesher) · [0.1 guide and test set](https://github.com/freeCADelka/scad_lira/tree/b49ea3362c5919f5ea747c652bd320b82da54624/tools/smart-mesher)
