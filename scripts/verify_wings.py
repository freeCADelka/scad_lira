"""Independently check graded wing sizes with NumPy and Shapely 2."""
import csv
import sys
from pathlib import Path

import numpy as np
import shapely as sh
from verify_benchmark import domain, require


def read_mesh(path):
    text = path.read_text(encoding="ascii")

    def block(n, width, dtype):
        section = text.split(f"({n}/")[1].split(")")[0]
        return np.fromstring(section.replace("/", " "), dtype=dtype, sep=" ").reshape(-1, width)

    xyz = block(4, 3, float)
    q = block(1, 6, np.int64)[:, [2, 3, 5, 4]] - 1
    return xyz[:, :2], q


def growth(xy, q):
    edges = np.sort(np.stack([q, np.roll(q, -1, 1)], axis=2), axis=2).reshape(-1, 2)
    keys = edges[:, 0] * len(xy) + edges[:, 1]
    order = np.argsort(keys)
    equal = np.diff(keys[order]) == 0
    sizes = np.sqrt(sh.area(sh.polygons(xy[q])))
    ratios = sizes[order[1:][equal] // 4] / sizes[order[:-1][equal] // 4]
    return np.maximum(ratios, 1 / ratios).max()


def check(root, row):
    key = row["id"]
    require(key.isdecimal() and len(key) == 4, "Invalid ID")
    source = root / "plans" / (key + ".mesh")
    shape, (x, y, _, angle) = domain(source)
    bands = []
    for line in source.read_text(encoding="utf-8-sig").splitlines():
        if line.startswith("bearing "):
            a, b, u, v, radius = map(float, line.split()[1:])
            axis = sh.Point(a, b) if (a, b) == (u, v) else sh.LineString([(a, b), (u, v)])
            bands.append(sh.buffer(axis, radius, quad_segs=32).intersection(shape))
    c, s = np.cos(np.radians(angle)), np.sin(np.radians(angle))
    require(bool(bands), "No bearings")
    previous, count = None, 0
    for level in range(3):
        path = root / "levels" / f"{key}-L{level}.txt"
        xy, q = read_mesh(path)
        require(len(q) == int(row[f"L{level}"]) and len(q) > count, "Level count mismatch")
        count = len(q)
        jumps = [growth(p, q) for p in (xy, np.round(xy, 5))]
        require(max(jumps) <= 1.50000001, "Grading jump")
        cells = sh.polygons(((xy - [x, y]) @ [[c, -s], [s, c]])[q])
        size = np.sqrt(sh.area(cells))
        values = []
        for band in bands:
            overlap = sh.area(sh.intersection(cells, band))
            require(abs(overlap.sum() - band.area) < 1e-7 and band.area > 0, "Incomplete bearing")
            values.append(np.average(size, weights=overlap))
        measured = np.array(values)
        claimed = np.array(row[f"h{level}_m"].split(), float)
        require(measured.shape == claimed.shape and np.allclose(measured, claimed, atol=1e-8, rtol=0),
                "Reported bearing size differs from file")
        if previous is not None:
            require((measured <= previous * .95 + 1e-10).all(), "Insufficient reduction")
        yield [key, level, count, *jumps, *values]
        previous = measured


def run(root):
    require((root / "summary.md").is_file(), "Incomplete suite")
    with (root / "results.csv").open(encoding="utf-8-sig") as stream:
        wings = sorted((r for r in csv.DictReader(stream) if r["shape"] == "wing"), key=lambda r: r["id"])
    split = (root / "run.txt").read_text().split(" / ")[3]
    require(len(set(r["id"] for r in wings)) == len(wings) ==
            {"all": 50, "development": 40, "holdout": 10}[split], "Incomplete set of wings")
    rows = [value for row in wings for value in check(root, row)]
    width = max(map(len, rows))
    with (root / "wing-audit.csv").open("x", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(["id", "level", "quads", "growth", "rounded_growth",
                         *(f"bearing_{j+1}_m" for j in range(width - 5))])
        writer.writerows(r + [""] * (width - len(r)) for r in rows)
    print(f"{len(wings)} wings, {len(rows)} levels. Maximum growth {max(max(r[3:5]) for r in rows):.6f}")


if __name__ == "__main__":
    run(Path(sys.argv[1]))
