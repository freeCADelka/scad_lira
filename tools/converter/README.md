[SCAD LIRA Toolbox](../../README.md) / **01** / Model exchange

# Model Converter

**Available · Preview 0.1.0 · Windows x64**

[Download Model Converter](https://github.com/freeCADelka/scad_lira/raw/refs/heads/main/downloads/ScadLira-windows-x64.zip) · [Checksums](../../downloads/SHA256.md) · [Smart Mesher](../smart-mesher/)

Convert structural models between **SCAD Office** and **LIRA-SAPR** on Windows. Verify forces and moments by load case and catch changes in where loads are applied, even when the totals stay the same.

![Model Converter with source, destination and load verification table](desktop.png)

**Preview 0.1.0** supports a subset of linear static text archives. Export native `.spr` and `.lir` projects to TXT first. An optional COM adapter can also save a native `.lir` from the generated LIRA text archive. SCAD desktop import still needs independent validation.

## Try it on Windows

1. Extract the ZIP to a writable folder and run **ScadLira.exe**. The app uses Windows Forms and .NET Framework 4.8 on x64 Windows. The portable builds are unsigned.
2. Select **SCAD Office → LIRA-SAPR** and drop `examples\plate.scad.txt` into the source field.
3. Choose a new TXT filename and click **Convert and verify**. The table should show three cases with Fz values of 2.4, 5 and −1.5 tf. Select **Show report** to locate the CSV.
4. To try the reverse direction, select **LIRA-SAPR → SCAD Office** and open `examples\frame.lira.txt`.

The application runs locally. Existing destination files and reports are protected against overwrite.

## Use your own project

| Direction | Source | Destination |
| --- | --- | --- |
| SCAD → LIRA | Save project data as a text archive in SCAD Office | Import the generated TXT in LIRA-SAPR or enable native LIR output with LIRA-SAPR 2024 installed |
| LIRA → SCAD | Export or obtain the current LIRA solver input TXT | Read the generated text project in SCAD Office and save it as an SPR |

Use spatial scheme 5 with metres, centimetres for bar sections and tonne-force. The converter handles rectangular bars, planar shells, support springs, restraints, static nodal forces and moments, and uniform element loads. Unsupported sections stop conversion. See the [complete profile](../../docs/format.md) before exporting a large model.

**Convert and verify** reopens the serialized TXT and compares the converted records. **Compare two exports** compares an original TXT against a fresh export from the other application. Use the second check after importing the model. The CSV records per-case source totals, target totals, differences, warnings and affected load IDs. Local loads are verified separately and excluded from global sums.

A match describes the supported records only. Review units, element axes, self-weight, combinations and solver settings before making design decisions.

## Command line

Run these commands from the extracted folder. Use a new destination name on each run.

```bat
scad-lira.exe convert scad examples\plate.scad.txt plate.lira.txt
scad-lira.exe convert lira examples\frame.lira.txt frame.scad.txt
scad-lira.exe audit scad examples\plate.scad.txt plate.lira.txt
scad-lira.exe convert scad examples\plate.scad.txt native.lira.txt --native
```

The first argument after the operation is the **source** dialect. In audit mode the second file must be an export in the opposite dialect. Conversions produce `<destination>.audit.csv` and comparisons produce `<second-file>.comparison.csv`. The native option requests an additional LIR from the local 2024 COM server and stops if that server has documents open. The TXT audit remains available if native import fails.

| Exit code | Meaning |
| --- | --- |
| 0 | Supported records match |
| 1 | Differences found |
| 2 | Invalid input, unsupported data, I/O or native import error |
| 3 | No explicit loads to verify |

## Build and test

From the repository root, run `tools\converter\build.cmd` to compile the GUI and CLI in `bin\`. Run `tools\converter\build.cmd test` to rebuild and execute the regression suite. The [application and shared archive readers](../../src/) and [tests](../../tests/) remain at their original paths. The scripts use the .NET Framework C# compiler and require no NuGet packages.

The two synthetic examples were imported into LIRA-SAPR 2024 R2.3 and solved. Their regenerated solver input files passed the application-level comparison. The pressure example produced 2.4 tf over 12 m². The frame example produced 4 tf vertical force, −1 tf lateral force and 0.1 tf·m applied nodal couple. SCAD syntax was checked against the vendor manual. A live SCAD import has not been tested.

Please use small anonymized reproductions when reporting issues. Keep private engineering data out of public issues and pull requests.
