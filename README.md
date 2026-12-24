# SCAD LIRA · Structural Engineering Toolbox

**Windows x64** · **2 tools available** · [All tools and development plans](ROADMAP.md) · [Verify downloads](downloads/SHA256.md)

Choose the job you need to do. Each application runs independently, includes a command-line version and works locally. Both use the same [static text exchange profile](docs/format.md).

| **01　[Model Converter](tools/converter/)** | **02　[Smart Mesher](tools/smart-mesher/)** |
| :--- | :--- |
| [![Model Converter for SCAD and LIRA](tools/converter/desktop.png)](tools/converter/) | [![Smart Mesher showing three connected levels](tools/smart-mesher/desktop.png)](tools/smart-mesher/) |
| **Available · Preview 0.1.0** | **Available · Experimental preview 0.32.0** |
| Exchange linear static TXT models between SCAD Office and LIRA-SAPR. Compare applications, forces and moments by case. | Build all-quad slab plans and connected models. Run a 1,000-plan geometry benchmark, grade local refinements on skew wings, check moment convergence, move transitions away from supports, compare wing layouts and align them with a cross field, grade opening corners and refine selected zones using solved LIRA plate moments. Inspect boundary and bearing cells, audit loads and compare result changes. |
| **[Download Converter for Windows](https://github.com/freeCADelka/scad_lira/raw/refs/heads/main/downloads/ScadLira-windows-x64.zip)** · [Guide](tools/converter/) | **[Download Smart Mesher 0.32 for Windows](https://github.com/freeCADelka/scad_lira/releases/download/smart-mesher-v0.32.0/SmartMesher-windows-x64-0.32.0.zip)** · [Guide](tools/smart-mesher/) |

### Get started

Extract the ZIP for the tool you want. Launch **ScadLira.exe** to convert a model or **SmartMesher.exe** to generate a mesh. Both previews require .NET Framework 4.8 and are unsigned. Start with the included synthetic examples.

In Smart Mesher, open [the fitted contour example](tools/smart-mesher/wings.mesh) at 0.30 m to try the contour generator. Use **Adaptive mesh…** with matching plate moment results to refine a solved plate. The 0.21 build adds [fitted footprints](tools/smart-mesher/#support-footprints-in-021) for walls, columns and piers. Choose **Footprints** in the desktop app to try the editable example. Check the [transfer limits](tools/smart-mesher/#direct-transfer-and-bearing-checks-in-017) and verify the imported model before solving. The console converge command compares mean, percentile and peak plate moments across runs.

Open [the wall intersection example](tools/smart-mesher/junctions.mesh) with local grading enabled at 0.60 m or **Compare LIRA results → Show solved example** to explore a three-mesh study and adjust the change limit offline. Choose **Mesh series** to prepare several spacings from one source. Automatic analysis and result reading require a local LIRA-SAPR 2024 installation.

Smart Mesher can export a pair of TXT files. To check a solver import separately, export the imported scheme again and use **Compare two exports** in Model Converter. Compare the same refinement level. Element IDs change when a plate is subdivided.

**Scope** · The tools read supported text exports. Native SPR, LIR and SPF input is outside this preview. The converter can request a native LIR through an installed LIRA-SAPR 2024 COM server. Live SCAD import still needs verification. Check geometry, units, restraints, loads and solver assumptions independently before design use.

### Planned tools

| Group | Planned applications |
| --- | --- |
| Model quality | 3D Model Viewer, Model Checker, Mesh Inspector, Model Compare, Stiffness Manager, Model Cleaner |
| Loads | Load Collector, Load Auditor, Load Transfer, Load Balance, Combination Manager, Floor Load Map |
| Design and foundations | Reinforcement, punching, columns, serviceability, ground models, foundations and steel members |
| Results and documentation | Report Generator, Results Extractor, Envelope Builder, Drawing Checker, Quantity Takeoff, Project Passport |

[See the complete roadmap and individual scopes →](ROADMAP.md)

### Build from source

Clone the entire repository. Run the command for the desired tool at the repository root. Add `test` to rebuild and execute its checks.

| Application | Build | Tests | Implementation |
| --- | --- | --- | --- |
| Model Converter | `tools\converter\build.cmd` | `tools\converter\build.cmd test` | [Windows application and shared exchange code](src/) · [Tests](tests/) |
| Smart Mesher | `tools\smart-mesher\build.cmd` | `tools\smart-mesher\build.cmd test` | [Generator, desktop, tests and plans](tools/smart-mesher/) |

The original root scripts still build and test Model Converter. Both builds use the .NET Framework C# compiler, write to `bin\` and need no NuGet packages.

Please report issues with small, anonymized examples. Keep private engineering data out of public issues and pull requests.


### Open source and releases

Original project materials are licensed under [Apache-2.0](LICENSE); see [third-party notices](THIRD_PARTY_NOTICES.md).
[Official Preview releases](https://github.com/freeCADelka/scad_lira/releases) carry independent converter-v*
and smart-mesher-v* tags, SHA256 and build provenance. Existing downloads/ paths remain available.
[Contributing in English](CONTRIBUTING.en.md) · [Security in English](SECURITY.en.md)
· [Codex-assisted development](docs/ai-assisted-development.md) · [Manual integration acceptance](docs/manual-integration.md).
The project has not received OpenAI program support or Codex Security access. Independent engineering
verification remains outstanding; passing software tests does not establish design validity.
