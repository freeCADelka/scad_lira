"""Join two completed and independently verified geometry runs by ID."""
import argparse
import csv
from collections import Counter
from pathlib import Path


def load(root):
    if not (root / "summary.md").is_file():
        raise ValueError(f"Incomplete run in {root}")
    with (root / "results.csv").open(encoding="utf-8-sig", newline="") as stream:
        data = list(csv.DictReader(stream))
    rows = {r["id"]: r for r in data}
    if not rows or len(rows) != len(data) or any(
        len(k) != 4 or not k.isdecimal() or not 1 <= int(k) <= 1000 for k in rows
    ):
        raise ValueError(f"Missing, invalid or duplicate IDs in {root}")
    expected = {(k, "primary") for k in rows}
    expected.update((k, l) for k, r in rows.items() for l in ("L0", "L1", "L2") if int(r[l]))
    with (root / "independent.csv").open(encoding="utf-8-sig", newline="") as stream:
        for record in csv.DictReader(stream):
            k, level = record["id"], record["level"]
            expected.remove((k, level))
            r = rows[k]
            rejected = level == "primary" and r["status"] == "REJECTED"
            if record["status"] != ("REJECTED" if rejected else "OK") or r["status"] == "ERROR":
                raise ValueError(f"Failed audit or run in {root} at {k} {level}")
            if level == "primary":
                r["rounded_severe"] = record["rounded_severe"] or "0"
                if not rejected and (record["severe"] != r["severe"] or record["quads"] != r["quads"]):
                    raise ValueError(f"Inconsistent audit for {k} in {root}")
    if expected:
        raise ValueError(f"Missing audits in {root}")
    return rows


def compare(before, after):
    a, b = load(before), load(after)
    if a.keys() != b.keys():
        raise ValueError("ID sets differ")
    for k in sorted(a):
        shared = ("id", "split", "family", "shape", "mode", "step_m", "holes")
        source = Path("plans") / (k + ".mesh")
        if any(a[k][f] != b[k][f] for f in shared) or (
            (before / source).read_bytes() != (after / source).read_bytes()
        ):
            raise ValueError(f"Different input for {k}")
        row = {f: a[k][f] for f in shared}
        for suffix, data in (("before", a[k]), ("after", b[k])):
            row.update({f"{f}_{suffix}": data[f] for f in (
                "status", "quads", "severe", "rounded_severe", "review", "rim_review",
                "support_review", "min_angle", "max_angle", "max_ratio", "study", "reason",
                "L0", "L1", "L2", "h0_m", "h1_m", "h2_m"
            )})
        row["strategy"] = b[k].get("strategy", "")
        row["attempts"] = b[k].get("attempts", "")
        yield row


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("before", "after", "csv"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    pairs = list(compare(args.before, args.after))
    with args.csv.open("x", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(pairs[0]))
        writer.writeheader()
        writer.writerows(pairs)
    for tag in ("before", "after"):
        print(tag, dict(Counter(r["status_" + tag] for r in pairs)))
        print({f: sum(int(r[f + "_" + tag]) for r in pairs)
               for f in ("quads", "severe", "rounded_severe", "review", "rim_review", "support_review")})
