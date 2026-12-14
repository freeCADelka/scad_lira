[SCAD LIRA Toolbox](https://github.com/jatvardur28/scad_lira) / **02** / Mesh generation

# Smart Mesher

**Available · Preview 0.2.0 · Windows x64**

[Download Smart Mesher](https://github.com/jatvardur28/scad_lira/raw/refs/heads/main/downloads/SmartMesher-windows-x64.zip) · [Checksums](https://github.com/jatvardur28/scad_lira/blob/main/downloads/SHA256.md) · [Model Converter](https://github.com/jatvardur28/scad_lira/tree/main/tools/converter)

Build a connected quadrilateral mesh from a plan with angled edges, or refine a single slab level with attached wall panels and vertical bars from a TXT archive. Inspect support contacts and load totals before exporting separate SCAD and LIRA files. Files stay local.

![Smart Mesher showing a faceted slab with a cutout and protected support guides](desktop.png)

## First mesh in a minute

1. Extract the ZIP and open **SmartMesher.exe** on a Windows x64 computer with .NET Framework 4.8. The executables are unsigned.
2. The built-in example shows a faceted slab with a cutout. Edit the plan on the left or change **Target spacing** in metres. Press **Build mesh**.
3. Blue marks the external perimeter and opening edges. Green marks support contact, including corner contact. Orange calls for a closer look. Hover for the element ID, area, minimum angle, edge ratio and scaled Jacobian. Scroll to zoom and double-click to fit.
4. Choose **Export checked files** and type a new folder name. Read `report.md` before importing either archive. Existing folders are protected. The export includes the current plan in `source.mesh` when you use the plan editor.

**Modeling boundary.** In plan mode walls and columns are geometric guides only. The output contains slab shells with the specified property. Supply physical connections, restraints, springs and loads separately. Do not solve an unrestrained standalone slab as a building.

## Two inputs

### Try the new connection view

Select **Open file**, change the file type to **LIRA archive**, and choose [junction.lira.txt](junction.lira.txt). Set the spacing to 0.50 m and press **Build mesh**. Select **3D joints** to see how three vertical bars and two wall panels meet the plate. The fixed axonometric view uses dark lines for bar axes and green for the walls. Switch back to **Plan view** to inspect individual slab cells.

![Transparent connection view of the sample model](assembly.png)

The detection uses shared source IDs and connectivity. A vertical bar marks a point on the grid. A wall must share an entire plate edge. Each wall panel is subdivided to match the refined slab nodes and adjacent panel rows. Bar orientation, section, restraints and applied actions stay in the model. The program does not infer a column footprint, rigid link, line support or bearing area from a section name.

### New plan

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
| `outline` | U1 V1 U2 V2 … | One ordered boundary with two piecewise linear chains. Use this in place of all slab records. |
| `opening` | U1 V1 U2 V2 | Remove a rectangular area covered by the slab. |
| `wall` | U1 V1 U2 V2 | Lock a horizontal or vertical axis and both ends. |
| `column` | U V width depth | Lock the centerlines and all four footprint edges. |

The supplied [courtyard](courtyard.mesh) and [rotated slab](rotated.mesh) are synthetic examples. The material values illustrate file syntax.

#### Angled edges

In [faceted.mesh](faceted.mesh), start at the lower left. Traverse the lower edge with strictly increasing U, go vertically up the right end, then traverse the upper edge with strictly decreasing U. Both ends must be vertical in the local frame. Omit the repeated starting point.

```text
outline 0 0 6 0 12 0.6 18 0 18 12 12 13.2 6 12 0 12
```

Version 0.2 accepts 4–512 vertices. Either chain may have inward or outward bends up to 30° from local U. The highest point on the lower chain must stay below the lowest point on the upper chain. Rectangular openings must be internal and separated. Openings and support guides must fit within that common horizontal band. The program keeps that region straight, locks each boundary vertex and interpolates the rows between the protected region and each angled edge. It checks net area and total boundary length. Narrow transitions, overhangs, curves and arbitrary free-form polygons are outside this version.

### Existing slab

In **Open file** choose the SCAD or LIRA TXT filter explicitly. The source must follow the [static exchange profile](https://github.com/jatvardur28/scad_lira/blob/main/docs/format.md). Smart Mesher accepts a **narrower** subset.

- A connected horizontal region of rectangular type 44 plates with local axes along global +X and +Y. Optional one-node springs are supported.
- Optional type 10 vertical bars and axis-aligned rectangular type 44 wall panels can extend above or below the slab. Each must directly share a node or edge with that level. Use one wall tier per side, with a common far elevation on each side. The program rejects duplicate contacts, hanging nodes, coincident IDs and bars along a wall end.
- Original node IDs, point restraints, nodal springs, nodal forces and couples stay at their nodes. A uniform global pressure is copied to each child of its loaded parent. Element numbers change. Use `quality.csv` for the map.
- A row of restrained nodes remains a set of point restraints. New intermediate nodes receive no inferred restraints. A guide at a spring or restrained node carries no assumed footprint.
- A rotated or faceted plan can be generated for export. The TXT refinement reader requires axis-aligned rectangles, so it cannot re-refine an angled plan export. A refined multi-row wall also falls outside the single-tier input profile. When comparing mesh sizes, start each run from the original source. Multi-floor buildings, beams, local element loads, unresolved joints, triangles and nonplanar elements are excluded.
- Units are m and tf. Check the warnings if the source omitted its unit record. A native `.lir`, `.spr` or `.spf` requires a supported export first.

## Reading the result

| Output | How to use it |
| --- | --- |
| `mesh.lira.txt`, `mesh.scad.txt` | Import the chosen text model into the receiving software. |
| `preview.png`, `report.md` | Review local axes, perimeter, net area, worst ratios by region and warnings. |
| `quality.csv` | Locate each slab cell by refined ID, source parent (0 for plans), local corners, area, edge ratio, min/max angle and minimum scaled Jacobian. |
| `contacts.csv` | Map each detected column or wall to its original slab nodes, far elevation, refined IDs, common edge count and row count. |
| `assembly.png` | View attached walls and bars in a transparent projection. Only produced for detected structural members. |
| `balance.csv` | Compare global forces in tf and moments about the origin in tf·m per case. Counts can increase when pressure is subdivided. A header alone means there were no cases. |
| `lira-readback.csv`, `scad-readback.csv` | Compare the refined model to each serialized archive using the shared readers. A geometry-only run reports NO LOADS. |

### How spacing is selected

The edge ratio for an oblique cell is its longest edge divided by its shortest. The scaled corner Jacobian is the signed sine of the corner angle. Cell orientation is checked before computing the minimum. The software marks angles under 75° for review and rejects angles below 60°, ratios above 2.5 in the span, or ratios above 1.8 at contacts, wall panels or boundaries. These thresholds guide mesh inspection and do not certify a design.

The generator partitions the plan at all feature coordinates, inserts offset stations near supports where space allows and subdivides the strips. Adjacent strip widths are smoothed. The grid shares nodes across tile boundaries. Since grid lines extend across the plan, a narrow gap may increase the cell count far from a support. The tool does not move guides to hide a short gap.

For a rectangle, the edge ratio is the longer side divided by the shorter side. The algorithm targets ratios up to 1.7 in critical strips and 2.3 elsewhere. A cell touching the perimeter or a support is flagged above 1.6 and rejected above 1.8. The span review threshold is 2.0. These are software heuristics for this grid family. See [quadrilateral quality metrics](https://coreform.com/cubit_help/mesh_generation/mesh_quality_assessment/quadrilateral_metrics.htm) for broader background. Review the mesh and test [solution convergence](https://www.comsol.com/paper/download/62568/gobbert_paper.pdf) before relying on analysis results.

TXT refinement rounds newly inserted coordinates to five decimal places in metres to match the tested LIRA solver export. Locked source nodes keep their original coordinates. Rounding can affect spacing by up to 0.00001 m. The force and moment check uses an absolute tolerance of 1e-9 plus a relative tolerance of 1e-10. It does not establish equivalence of stresses, reactions, releases or stiffness formulations.

Limits include 120,000 candidate cells including voids, a 0.005–100 m target spacing, 5,000 tiles, 25,000 input nodes and 12 MiB input files (2 MB for the plan editor). The minimum permitted station gap is the larger of 0.0001 m and target spacing divided by 40. Unsupported geometry stops the operation.

## Command line

Run from the extracted archive and choose a new output directory each time.

```bat
smart-mesher.exe plan courtyard.mesh 0.60 Courtyard
smart-mesher.exe plan faceted.mesh 0.60 Faceted
smart-mesher.exe lira junction.lira.txt 0.50 Junction
smart-mesher.exe plan rotated.mesh 0.40 Rotated
smart-mesher.exe scad plate.scad.txt 0.50 Refined
smart-mesher.exe lira Refined\mesh.lira.txt 0.30 Finer
```

Exit code 0 indicates a completed export. Exit code 2 reports a rejected input or export error. To compile from the full repository run `tools\smart-mesher\build.cmd`. Append `test` for the regression suite.

## Checked examples

| Input | Result |
| --- | --- |
| Faceted outline at 0.60 m | 1,416 slab quads, net 210.6 m², minimum angle 78.69°, worst perimeter ratio 1.567 and worst support ratio 1.450. |
| Slab and wall junction at 0.50 m | 216 slab quads, 84 wall quads, 3 bars, 341 nodes. Twelve common wall and slab segments. LIRA-SAPR 2024 R2.3 solved the synthetic model. Its regenerated TXT matched all 303 load applications across three cases. |
| Courtyard at 0.60 m | 1,226 quads, 1,316 nodes, net area 189 m², boundary including opening 72 m. Worst support ratio 1.436 and worst perimeter ratio 1.580. |
| Rotated at 0.60 m | 398 quads at 23°, area 58 m². |
| Spring-supported plate at 0.50 m | 99 shells plus 4 springs, 120 nodes, 105 load applications. LIRA-SAPR 2024 R2.3 solved this synthetic model. Its regenerated TXT matched the refined export. The three global vertical totals were 2.4, 5 and −1.5 tf. |

The faceted, courtyard, rotated and spring-supported slab examples passed an independent geometry check on serialized coordinates and connectivity. Live SCAD import remains unverified. Check the solver model separately after import.

[Previous 0.1 guide and test set](https://github.com/jatvardur28/scad_lira/tree/b49ea3362c5919f5ea747c652bd320b82da54624/tools/smart-mesher)
