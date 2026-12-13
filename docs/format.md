# Static exchange profile

This is a deliberately bounded subset of the text archives. Files use Cartesian coordinates and spatial scheme 5. The converter keeps the original node and element sequence. If an importer renumbers objects, compare the ID maps before interpreting any mismatch.

## File conventions

Read UTF-8 or Windows-1251. Write Windows-1251 model files with CRLF line breaks and UTF-8 CSV reports with a byte order mark. The writer rejects unrepresentable names. The parser accepts decimal points and commas, plus scientific notation. Each document starts with a parenthesis and its number. A slash terminates each record. SCAD output declares archive version 21.

Use metres for coordinates, centimetres for rectangular bar dimensions, tonne-force for forces and degrees Celsius for temperature units. If field 33 is absent the reader assumes these defaults and records a warning. A present field must declare the expected factors and unit labels. Export again in the supported units if the file is rejected.

| Document | SCAD input or output | LIRA input or output |
| --- | --- | --- |
| 0 | Versioned header, project name, scheme, optional units | Project name, scheme, units and field 39 case labels |
| 1 | Bar 10, shells 41/42/44, support spring 51 | Bar 10, shells 41/42/44, support spring 56 |
| 3 | GE or GEI, S0, six-component SPRING with TYPE 51 | GEI, S0 with continuation rows, six spring coefficients |
| 4 | Ordered XYZ coordinates | Ordered XYZ coordinates |
| 5 | Direction list followed by a colon and node list | Node ID followed by restraint directions |
| 6 | Numbered static cases with optional names | Target, load type, axis, **value reference**, **case ID** |
| 7 | Type, direction, magnitude, Load number, colon and target list | Numbered scalar values with optional zero padding |

For quadrilaterals use the solver order A B D C for a perimeter A B C D. A geometric check rejects folded or degenerate cells. For rectangular S0 bars the SCAD material weight density converts to LIRA weight per unit length by multiplication by the section area in square metres. This changes a property and adds no automatic load. A one-node SCAD 51 support becomes LIRA 56. SCAD 56 has a different meaning and is rejected.

Simple numeric ranges are supported for SCAD restraint and load lists. Coordinate and connectivity rows support the previous-block repetition form `R count repeats : increments`. Expanded loads and geometry rows have a limit of 2 million per category. Input is limited to 128 MiB and 10,000 sequential load cases. Very large files may need more memory than the source archive size suggests.

## How to read the audit

Each application is identified by its case, load type, direction and target. The reader sorts all magnitudes for each key and verifies both count and value. A pair of opposite loads cannot disappear unnoticed. Missing cases, renamed cases, changed coordinates, support directions, properties and connectivity are also flagged. A change to a project title is a warning. Display and solver fields 28 and 50–55 in LIRA are omitted with a warning. Node, element and property labels may be discarded. Structural IDs and load case labels are retained.

The comparison uses an absolute tolerance of 1e-9 plus a relative tolerance of 1e-10 times the larger absolute operand. Precision loss in an external text export can produce differences. Check the original magnitudes and coordinates before accepting any change.

| Code | Calculation |
| --- | --- |
| 0, axes 1–3 | Nodal force |
| 0, axes 4–6 | Nodal moment |
| 16, axes 1–3 | Global uniform bar load times length, or pressure times planar shell area |
| 6, axes 1–3 | Uniform local load checked at the original element and axis, excluded from global totals |

The CSV uses input signs and force units of tf. For force entries the archive convention takes positive values against the respective positive axes. The moment totals in tf·m include nodal moments and the cross product of application position with force about the global origin. A uniform load acts at the segment midpoint or area centroid. These totals can differ from a solver's bare sums of applied nodal couples. Rows labeled `delta` are target minus source. The CSV lists the first 200 differences and counts all of them.

A `MATCH` from conversion checks the generated TXT against the source through the converter's readers. For an independent check, import that file, export a fresh TXT from the receiving application and run Compare two exports. Check the solver protocol separately. Review the local axes, load direction conventions and self-weight treatment.

## Limits

The supported documents contain simple linear static data. Unknown document types stop conversion. Examples outside the profile include load combinations, dynamic cases, construction staging, releases, offsets, nonuniform actions, imposed displacements, automatic self-weight instructions and arbitrary section libraries. Input files should contain explicit applications. The code does not deduce missing actions or generate design combinations. Check the export for implicit loads before using it.

An archive round trip cannot validate structural adequacy, equivalent finite element formulations, local coordinate conventions or solver settings. Review and reanalyse converted models in the destination solver.

## Format references

- [SCAD Office manual, chapter 34, pages 908–926](https://scadsoft.com/download/SCAD1049.pdf#page=908) covers the archive grammar, properties and static load records. Chapter 3 covers node numbering and special elements.
- [SCAD Office text import and export](https://scadsoft.com/help/SCAD/ru/SCAD1049/service_function_import_export.htm) describes the file workflow.
- [SCAD archive compatibility notes](https://scadsoft.com/help/SCAD/ru/SCAD1049/archives-export_import.htm) explain changes across versions.
- [LIRA application API](https://help.liraland.com/ru-ru/extensions/lira-fem-api.html) gives background on model automation. The adapter targets the registered LIRA-SAPR 2024 COM server. The examples were checked using the installed 2024 R2.3 application.
