"""Package locally built original binaries; never downloads or executes payloads."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import zipfile

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument("--output", type=Path, required=True)
args = parser.parse_args()
args.output.mkdir(parents=True, exist_ok=True)
common = ["LICENSE", "NOTICE", "THIRD_PARTY_NOTICES.md", "docs/format.md", "docs/manual-integration.md"]
packages = {
    "ModelConverter-windows-x64-0.1.0.zip": ["bin/ScadLira.exe", "bin/scad-lira.exe", "tools/converter/README.md", "tools/converter/app.yaml", "examples/frame.lira.txt", "examples/plate.scad.txt"],
    "SmartMesher-windows-x64-0.26.0.zip": [
        "bin/SmartMesher.exe", "bin/smart-mesher.exe",
        *["tools/smart-mesher/" + item for item in (
            "README.md", "CHANGELOG.md", "app.yaml", "wings.mesh", "junctions.mesh", "faces.mesh",
            "local.mesh", "courtyard.mesh", "bearing.mesh", "edge-bays.mesh",
            "steep.mesh", "beams.lira.txt", "transfer-example/source.mesh",
            "transfer-example/mesh.lira.txt", "transfer-example/solver.txt",
            "transfer-example/moments.csv", "transfer-example/original.txt",
        )],
    ],
}
provenance = {"source_repository": "https://github.com/freeCADelka/scad_lira", "source_commit": os.environ.get("GITHUB_SHA", "local-working-tree"),
              "runtime": "Microsoft .NET Framework 4.8, Windows x64", "compiler": "installed Framework64 csc.exe; /warn:4 /warnaserror+",
              "engineering_validation": "not_validated", "status": "preview", "files": {}}
for name, members in packages.items():
    with zipfile.ZipFile(args.output / name, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        for relative in common + members:
            path = root / relative
            if not path.is_file() or path.is_symlink():
                raise ValueError("Missing or unsafe package input: " + relative)
            raw = path.read_bytes()
            provenance["files"][relative] = hashlib.sha256(raw).hexdigest()
            archive.writestr(relative.removeprefix("bin/").removeprefix("tools/smart-mesher/"), raw)
checksums = []
for name in packages:
    checksums.append(hashlib.sha256((args.output / name).read_bytes()).hexdigest() + "  " + name)
(args.output / "SHA256SUMS.txt").write_text("\n".join(checksums) + "\n", encoding="utf-8")
(args.output / "BUILD-PROVENANCE.json").write_text(json.dumps(provenance, indent=2) + "\n", encoding="utf-8")
print("Packaged two previews with SHA256 and provenance; publication is a separate owner action.")
