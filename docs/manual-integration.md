# Ручная интеграционная проверка / Manual integration acceptance

Automated tests use synthetic files and offline embedded results. They do not validate live commercial
solver operation or engineering suitability. Use a disposable Windows VM and synthetic models only.
Record reviewer, date, exact source SHA, executable SHA256, OS/.NET and licensed solver version.

1. Converter: open a supported linear static SCAD export; convert; import into licensed LIRA-SAPR.
   Compare nodes/elements, axes, units, restraints, materials, explicit loads and case names against
   the original. Export again and run the converter's comparison. Repeat in the reverse direction.
2. Verify a frame, a plate, nodal springs, sign changes and a deliberately unsupported record.
   Expect refusal rather than silent data loss. Confirm no existing output is overwritten.
3. Smart Mesher: use wings.mesh, junctions.mesh and the three-level example. Inspect openings,
   positive Jacobians, support connections, source node IDs and force/moment balance.
4. With an authorized local LIRA-SAPR 2024 install, import generated TXT, solve manually, export results,
   then compare multiple mesh sizes. Verify case/element mapping, coordinate frames and units.
5. Test optional COM import/results access only with no working project open. Record every output path.
   Confirm the registered COM component comes from the intended licensed installation.
6. Exercise invalid data, missing solver, denied write permission and cancelled operations.

Acceptance: attach logs, anonymized model hashes, discrepancies and limits to a validation issue.
Independent technical and engineering reviewers must sign their own conclusions for the same SHA.
Current live SCAD/LIRA acceptance is **not completed** by the infrastructure setup. Do not mark it green.
