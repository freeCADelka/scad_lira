[SCAD LIRA Toolbox](README.md) / Product catalog

# Tool roadmap

Each tool has its own scope and delivery status. **Available** means a downloadable Windows preview with a guide, examples and tests. **Planned** describes a candidate tool without a published binary. Order reflects the current development proposal. Dates and engineering code coverage remain open.

## Available now

| Tool | Delivered | Next improvement |
| --- | --- | --- |
| [Model Converter](tools/converter/) | Static text exchange and load auditing | Validate with live SCAD exports and expand supported records |
| [Smart Mesher (preview 0.32.0)](tools/smart-mesher/) | Shared wall meshes, transverse shear recovery, multi-offset checks, contact-area transfer, signed section checks, local balance and shear feedback, equivalent pressure transfer, adaptive wing grading, steep corner review, automatic wing layout selection, paired 1,000-plan benchmarks, all-quad plans and connected models, graded local refinement and moment convergence, transition rerouting, cross-field alignment on skew wings, physical contact outlines, rotated rectangular supports, structured opening rows, interior transition maps, boundary and bearing checks, adaptive refinement, span repair, original-load projection and bearing comparisons | Investigate force recovery at discontinuities, partial contacts and acute corners |

## Planned · Model quality

| Tool | Deliverable |
| --- | --- |
| 3D Model Viewer | Linked views by story, object type, group and ID |
| Model Checker | Duplicate nodes, disconnected components, intersections and missing connections |
| Mesh Inspector | Standalone diagnostics for imported meshes, including triangles, skew and support zones |
| Model Compare | Geometry, properties, supports and load changes between revisions |
| Stiffness Manager | Preview and apply stiffness edits by story and object group |
| Model Cleaner | Review and approve individual geometry repairs with a change log |

## Planned · Loads

| Tool | Deliverable |
| --- | --- |
| Load Collector | Traceable build-ups for floors, roofs and partitions |
| Load Auditor | Standalone review of missing cases, duplicated applications and directions |
| Load Transfer | Coordinate-aware transfer of reactions between models with force and moment checks |
| Load Balance | Compare applied actions with support reactions by load case |
| Combination Manager | Generate and inspect combinations for a chosen design basis |
| Floor Load Map | Plan views of applied loads by level and region |

The converter already compares explicit loads. Smart Mesher checks totals during subdivision. Reaction equilibrium and general load transfer are separate future tools.

## Planned · Concrete and foundations

| Tool | Deliverable |
| --- | --- |
| Rebar Optimizer | Compare bar diameter and spacing options against required area |
| Rebar Unifier | Group similar reinforcement layouts across floors |
| Punching Checker | Document control perimeters and punching checks |
| Column Checker | Review combined axial and bending demands |
| Crack Checker | Trace serviceability assumptions and crack-width checks |
| Deflection Checker | Review deflection envelopes and limits |
| Rebar Quantity | Compare reinforcement quantities across variants |
| Ground Model Viewer | Locate boreholes and inspect geological sections relative to the project |
| Foundation Review | Inspect subgrade stiffness, contact pressure and differential settlements |
| Steel Member Review | Review member utilization and governing load combinations |

Design checks require a documented basis, explicit units and independent reference examples before publication.

## Planned · Results and documentation

| Tool | Deliverable |
| --- | --- |
| Report Generator | Assemble calculation notes in Word and PDF |
| Results Extractor | Export forces, movements and reinforcement tables |
| Envelope Builder | Locate extreme results and governing cases |
| Drawing Checker | Flag model and drawing discrepancies |
| Quantity Takeoff | Summarize concrete, formwork and steel quantities |
| Project Passport | Produce a concise model, material and calculation summary |
