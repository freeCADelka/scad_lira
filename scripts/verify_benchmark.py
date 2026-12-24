"""Optional independent check of benchmark v1. Python 3, NumPy and Shapely 2."""
import csv
import math
import sys
from pathlib import Path
import numpy as np
import shapely as sh
from shapely import affinity


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def domain(source):
    holes, guides = [], []
    for line in source.read_text(encoding="utf-8-sig").splitlines():
        if not line or line.startswith("#"):
            continue
        key, *args = line.split()
        a = np.array(args, float)
        if key == "frame":
            frame = a
        if key in ("polygon", "contour"):
            outline = a.reshape(-1, 2)
        if key == "opening":
            holes.append(sh.box(*a).exterior.coords)
        if key == "void":
            holes.append(a.reshape(-1, 2))
        if key in ("wall", "bearing", "wall-face"):
            x, y, u, v = a[1:5] if key == "wall-face" else a[:4]
            axis = sh.Point(x,y) if (x,y) == (u,v) else sh.LineString([(x,y),(u,v)])
            guides.append(axis.buffer(a[5]/2, cap_style="flat") if key == "wall-face" else axis)
        if key in ("column", "column-face", "pier-face"):
            x, y, w, h = a[:4] if key == "column" else a[1:5]
            plate = sh.box(x-w/2, y-h/2, x+w/2, y+h/2)
            guides.append(plate if key == "column" else affinity.rotate(plate, a[5]))
    shape = sh.Polygon(outline, holes)
    require(shape.is_valid and shape.area > 0, "Invalid source polygon or holes")
    require(all(shape.covers(g) for g in guides), "Guide outside slab or across void")
    return shape, frame


def audit(file, shape, frame):
    text = file.read_text(encoding="ascii")
    def block(n, cols, dtype):
        section = text.split(f"({n}/")[1].split(")")[0]
        return np.fromstring(section.replace("/", " "), dtype=dtype, sep=" ").reshape(-1,cols)
    xyz = block(4, 3, float)
    data = block(1, 6, np.int64)
    require(np.isfinite(xyz).all() and np.all(data[:,0] == 44) and np.all(data[:,1] == 1), "Not a single Q4 plate")
    q = data[:,[2,3,5,4]] - 1
    n = len(xyz)
    require(q.min() == 0 and q.max() == n-1 and np.bincount(q.ravel()).min() > 0, "Missing node")
    x, y, z, angle = frame
    require(np.abs(xyz[:,2]-z).max() < 1e-8, "Elevation")
    c, s = math.cos(math.radians(angle)), math.sin(math.radians(angle))
    p = (xyz[:,:2] - [x,y]) @ [[c,-s],[s,c]]
    # Each internal edge must have precisely two opposite uses.
    left, right = q.ravel(), np.roll(q,-1,1).ravel()
    key = np.minimum(left,right)*n + np.maximum(left,right)
    order = key.argsort()
    same = np.diff(key[order]) == 0
    require(not (same[1:] & same[:-1]).any(), "Non-manifold edge")
    require((left[order[:-1][same]] == right[order[1:][same]]).all(), "Edge orientation")
    edge = order[~(np.r_[same,False] | np.r_[False,same])]
    require(n-(len(key)-same.sum())+len(q) == 1-len(shape.interiors), "Euler characteristic")
    require(np.array_equal(np.sort(left[edge]),np.sort(right[edge])) and
            len(np.unique(left[edge])) == len(edge), "Broken boundary")
    # Compare complete edge segments with the source, including all holes.
    u, v = p[left[edge]], p[right[edge]]
    segments = np.stack([u,v], axis=1)
    require(sh.covered_by(sh.linestrings(segments),shape.boundary.buffer(2e-7)).all(), "Boundary/void mismatch")
    require(abs(np.linalg.norm(v-u,axis=1).sum()-shape.length) < 1e-6, "Perimeter mismatch")
    result = []
    for rounded in (False,True):
        xy = np.round(xyz[:,:2],5) if rounded else xyz[:,:2]
        t = xy[q]
        e = np.roll(t,-1,1) - t
        back = -np.roll(e,1,1)
        det = e[:,:,0]*back[:,:,1]-e[:,:,1]*back[:,:,0]
        require(det.min()>0,"Inverted or flat corner")
        if not rounded:
            require(abs(det.sum()/4-shape.area) < 1e-6,"Area mismatch")
        lens = np.linalg.norm(e,axis=2)
        r = lens.max(1)/lens.min(1)
        ang = np.degrees(np.arctan2(det,(e*back).sum(2)))
        severe = (r>2.5) | (ang.min(1)<59.99) | (ang.max(1)>120.01)
        result += [int(severe.sum()),int((r>1.60000001).sum()),float(r.max())]
    return [len(q),len(xyz),*result]


def run(root):
    if not (root/"summary.md").is_file():
        raise ValueError("Incomplete run")
    with (root/"results.csv").open(encoding="utf-8-sig") as f:
        rows = list(csv.DictReader(f))
    ids = {r["id"] for r in rows}
    require(len(ids) == len(rows) and ids and ids == {f"{i:04d}" for i in range(1,1001)
            if (root/"plans"/f"{i:04d}.mesh").is_file()}, "Unknown, repeated or missing case")
    failures = 0
    with (root/"independent.csv").open("x",newline="",encoding="utf8") as out:
        writer=csv.writer(out)
        writer.writerow("id,level,status,quads,nodes,severe,over16,max_ratio,rounded_severe,rounded_over16,rounded_max_ratio,issue".split(","))
        for row in sorted(rows,key=lambda r:r["id"]):
            id_ = row["id"]
            try:
                shape, frame = domain(root/"plans"/(id_+".mesh"))
            except Exception as exc:
                writer.writerow([id_,"input","FAIL",*([""]*8),str(exc)])
                failures += 1
                continue
            for level in ("primary","L0","L1","L2"):
                file = root/"meshes"/(id_+".txt") if level=="primary" else root/"levels"/(id_+"-"+level+".txt")
                if not file.exists():
                    if level=="primary" or int(row[level])>0:
                        expected = row["status"]=="REJECTED" and level=="primary"
                        failures += int(not expected)
                        writer.writerow([id_,level,"REJECTED" if expected else "MISSING",*([""]*8),""])
                    continue
                try:
                    data=audit(file,shape,frame)
                    require(data[0]==int(row["quads" if level=="primary" else level]),"Different count")
                    if level=="primary":
                        require(data[2]==int(row["severe"]),"Severe count mismatch")
                    else:
                        require(data[2]==data[3]==data[5]==data[6]==0,"Invalid graded cells")
                    writer.writerow([id_,level,"OK",*data,""])
                except Exception as exc:
                    writer.writerow([id_,level,"FAIL",*([""]*8),str(exc)])
                    failures += 1
    print("Independently checked",len(ids),"plans. Audit failures",failures)
    return int(failures>0)


if __name__=="__main__":
    sys.exit(run(Path(sys.argv[1])))
