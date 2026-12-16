"""Fail on CodeQL error-level or security-severity >= 7 findings; preserve every finding."""
import json
from pathlib import Path
import sys

files = list(Path(sys.argv[1]).glob("*.sarif"))
if not files:
    raise SystemExit("No SARIF produced")
blocking = 0
total = 0
for path in files:
    for run in json.loads(path.read_text(encoding="utf-8")).get("runs", []):
        rules = {rule["id"]: rule for rule in run.get("tool", {}).get("driver", {}).get("rules", [])}
        for result in run.get("results", []):
            total += 1
            properties = rules.get(result.get("ruleId"), {}).get("properties", {})
            severity = float(properties.get("security-severity", 0))
            if result.get("level") == "error" or severity >= 7:
                blocking += 1
print(json.dumps({"findings": total, "blocking": blocking}))
raise SystemExit(int(blocking > 0))
