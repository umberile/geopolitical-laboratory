#!/usr/bin/env python3
"""Builds regions, connections and a backdrop from Natural Earth map data.

    python3 -I tools/build_map.py data/<theater> <folder with Natural Earth GeoJSON> <output.json>

The theater folder holds map.json (projection, frame and extras) and regions.txt. Regions that share a
province divide it by the easiest way to a town: rivers are hard to cross and the ground is uneven, so
borders follow rivers and wander a little instead of running straight. moreTowns gives a region further
towns for that. Land is painted on a grid, one square kilometre a cell by default, and shared borders are
traced once, so neighbours always have identical outlines. Natural Earth is in the public domain. The files
used are ne_10m_admin_1_states_provinces, ne_10m_land, ne_10m_rivers_lake_centerlines and
ne_10m_rivers_europe, from https://github.com/nvkelso/natural-earth-vector (geojson folder).
"""
import json
import math
import sys
import unicodedata
from collections import defaultdict
from pathlib import Path

import numpy as np

THEATER, SOURCE, OUTPUT = Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3])
MAP = json.loads((THEATER / "map.json").read_text(encoding="utf-8"))
CELL = MAP.get("cellKm", 1.0)
SEA, OTHER = 0, 1   # Region i is painted as i + 2.


def plain(text):
    return "".join(c for c in unicodedata.normalize("NFKD", text) if not unicodedata.combining(c)).lower()


# ---- Projection: Lambert conformal conic on a sphere, in km, with y pointing south ----------

R = 6371.0
P1, P2, P0, L0 = (math.radians(MAP["projection"][k]) for k in ("parallel1", "parallel2", "latitude", "longitude"))
N = math.log(math.cos(P1) / math.cos(P2)) / math.log(math.tan(math.pi / 4 + P2 / 2) / math.tan(math.pi / 4 + P1 / 2))
F = math.cos(P1) * math.tan(math.pi / 4 + P1 / 2) ** N / N
RHO0 = R * F / math.tan(math.pi / 4 + P0 / 2) ** N
WEST, NORTH, EAST, SOUTH = MAP["frameKm"]
W, H = round((EAST - WEST) / CELL), round((SOUTH - NORTH) / CELL)


def project(points):
    """Longitude and latitude in degrees to grid coordinates."""
    p = np.radians(np.clip(np.asarray(points, dtype=float)[:, :2], [-180, -80], [180, 84]))
    rho = R * F / np.tan(np.pi / 4 + p[:, 1] / 2) ** N
    angle = N * (p[:, 0] - L0)
    return np.stack([(rho * np.sin(angle) - WEST) / CELL, (rho * np.cos(angle) - RHO0 - NORTH) / CELL], axis=1)


# ---- Painting -------------------------------------------------------------------------------

def rings_of(geometry):
    if geometry is None:
        return
    parts = geometry["coordinates"] if geometry["type"] == "MultiPolygon" else [geometry["coordinates"]]
    for polygon in parts:
        yield polygon


def paint(polygon):
    """Rows and columns of the cells whose centre lies inside, counting holes."""
    crossings = defaultdict(list)
    for ring in polygon:
        q = project(ring)
        if q[:, 0].max() < 0 or q[:, 1].max() < 0 or q[:, 0].min() > W or q[:, 1].min() > H:
            continue
        for (x0, y0), (x1, y1) in zip(q, np.roll(q, -1, axis=0)):
            if y0 == y1:
                continue
            if y0 > y1:
                x0, y0, x1, y1 = x1, y1, x0, y0
            for row in range(max(0, math.ceil(y0 - 0.5)), min(H - 1, math.ceil(y1 - 0.5) - 1) + 1):
                crossings[row].append(x0 + (row + 0.5 - y0) * (x1 - x0) / (y1 - y0))
    rows, columns = [np.zeros(0, dtype=int)], [np.zeros(0, dtype=int)]
    for row, xs in crossings.items():
        xs.sort()
        for a, b in zip(xs[::2], xs[1::2]):
            run = np.arange(max(0, math.ceil(a - 0.5)), min(W, max(0, math.ceil(b - 0.5))))
            columns.append(run)
            rows.append(np.full(len(run), row))
    return np.concatenate(rows), np.concatenate(columns)


def features(name):
    return json.loads((SOURCE / f"{name}.geojson").read_text(encoding="utf-8"))["features"]


regions, wanted = [], defaultdict(list)
for line in (THEATER / "regions.txt").read_text(encoding="utf-8").splitlines():
    if not line.strip() or line.startswith("#"):
        continue
    f = [part.strip() for part in line.split("|")]
    lat, lon = (float(v) for v in f[2].split(","))
    region = dict(id=f[0], name=f[1], owner=f[3], terrain=f[4], infrastructure=int(f[5]) * 100, population=int(f[6]) * 1000, industry=int(f[7]),
                  depotCapacity=int(f[8]), fortification=int(f[9]) * 100, capital=f[10] == "yes", group=f[12] if len(f) > 12 else f[0])
    region["town"] = project([(lon, lat)])[0]
    more = MAP.get("moreTowns", {}).get(region["id"], [])
    region["towns"] = [region["town"], *(project([(o, a) for a, o in more]) if more else [])]
    for province in f[11].split(","):
        wanted[plain(province)].append(len(regions))
    regions.append(region)

grid = np.zeros((H, W), dtype=np.int16)
for feature in features("ne_10m_land"):
    for polygon in rings_of(feature["geometry"]):
        grid[paint(polygon)] = OTHER


def river_lines(names):
    """The named rivers inside the frame, as lists of points on the grid."""
    out = {}
    for feature in features("ne_10m_rivers_lake_centerlines") + features("ne_10m_rivers_europe"):
        p, g = feature["properties"], feature["geometry"]
        if g is None or (p.get("name") or "") not in names:
            continue
        for line in g["coordinates"] if g["type"] == "MultiLineString" else [g["coordinates"]]:
            q = project(line)
            within = (q[:, 0] > 0) & (q[:, 0] < W) & (q[:, 1] > 0) & (q[:, 1] < H)
            for run in np.split(np.arange(len(q)), np.nonzero(np.diff(within.astype(int)))[0] + 1):
                if within[run[0]] and len(run) > 1:
                    out.setdefault(p["name"], []).append(q[run])
    return out


def effort():
    """What it takes to enter each cell, 10 on average. A river costs as much as many kilometres of land."""
    rng = np.random.default_rng(1985)
    total = np.zeros((H, W))
    for step, weight in ((9, 0.5), (24, 0.5)):
        size = max(2, round(step / CELL))
        knots = rng.random((H // size + 2, W // size + 2))
        y, x = np.arange(H) / size, np.arange(W) / size
        r, c, fy, fx = y.astype(int), x.astype(int), (y % 1)[:, None], (x % 1)[None, :]
        near, far = knots[r], knots[r + 1]
        total += weight * ((near[:, c] * (1 - fx) + near[:, c + 1] * fx) * (1 - fy) + (far[:, c] * (1 - fx) + far[:, c + 1] * fx) * fy)
    cost = np.rint(5 + 10 * total).astype(np.int32)
    for lines_of in river_lines(set(MAP["rivers"]) | set(MAP.get("borderRivers", []))).values():
        for line in lines_of:
            q = np.concatenate([a + (b - a) * np.linspace(0, 1, max(2, int(math.hypot(*(b - a)) * 3)))[:, None] for a, b in zip(line[:-1], line[1:])])
            r, c = q[:, 1].astype(int), q[:, 0].astype(int)
            cost[r, c] = cost[r, np.minimum(c + 1, W - 1)] = round(60 / CELL)   # Two cells wide, so that no diagonal step slips through.
    return cost


# Which provinces a cell lies in decides which regions may claim it.
province = np.full((H, W), -1, dtype=np.int16)
claims, found = [], set()


def mark(cells, key):
    province[cells] = len(claims)
    claims.append(wanted[key])
    found.add(key)


for feature in features("ne_10m_admin_1_states_provinces"):
    key = plain(f"{feature['properties']['adm0_a3']}:{feature['properties'].get('name') or ''}")
    if key in wanted:
        for polygon in rings_of(feature["geometry"]):
            mark(paint(polygon), key)
for name, outline in MAP.get("shapes", {}).items():
    mark(paint([[(lon, lat) for lat, lon in outline]]), plain(name))
missing = set(wanted) - found
if missing:
    sys.exit(f"Not in the map data: {sorted(missing)}")


def spread():
    """Lets every region grow from its towns over the provinces it may claim, always by the cheapest step."""
    allowed = np.zeros((len(claims), len(regions)), dtype=bool)
    for i, claim in enumerate(claims):
        allowed[i, claim] = True
    cost, reached, owner = effort(), np.full((H, W), 1 << 30, dtype=np.int32), np.full((H, W), -1, dtype=np.int16)
    waiting = defaultdict(list)
    claimed = province >= 0
    for i, region in enumerate(regions):
        for x, y in region["towns"]:
            top, left = max(0, int(y) - 12), max(0, int(x) - 12)
            r, c = np.nonzero(claimed[top:top + 25, left:left + 25])
            mine = allowed[province[r + top, c + left], i]
            r, c = r[mine] + top, c[mine] + left
            if len(r) == 0:
                sys.exit(f"The town of {region['id']} is not in its provinces.")
            k = ((c + 0.5 - x) ** 2 + (r + 0.5 - y) ** 2).argmin()
            if owner[r[k], c[k]] >= 0:
                sys.exit(f"{region['id']} and {regions[owner[r[k], c[k]]]['id']} have their towns in the same place.")
            reached[r[k], c[k]], owner[r[k], c[k]] = 0, i
            waiting[0].append(np.array([[r[k], c[k]]]))
    at = 0
    while waiting:
        while at not in waiting:
            at += 1
        cells = np.unique(np.concatenate(waiting.pop(at)), axis=0)
        cells = cells[reached[cells[:, 0], cells[:, 1]] == at]
        steps, prices, owners = [], [], []
        for dr, dc in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)):
            r, c = cells[:, 0] + dr, cells[:, 1] + dc
            ok = (r >= 0) & (r < H) & (c >= 0) & (c < W)
            who = owner[cells[ok, 0], cells[ok, 1]]
            r, c = r[ok], c[ok]
            ok = claimed[r, c]
            r, c, who = r[ok], c[ok], who[ok]
            ok = allowed[province[r, c], who]
            r, c, who = r[ok], c[ok], who[ok]
            price = at + cost[r, c] * (14 if dr and dc else 10) // 10
            ok = price < reached[r, c]
            steps.append(np.stack([r[ok], c[ok]], axis=1))
            prices.append(price[ok])
            owners.append(who[ok])
        steps, prices, owners = np.concatenate(steps), np.concatenate(prices), np.concatenate(owners)
        if len(steps) == 0:
            continue
        order = np.lexsort((owners, prices, steps[:, 1], steps[:, 0]))
        steps, prices, owners = steps[order], prices[order], owners[order]
        first = np.concatenate(([True], (np.diff(steps, axis=0) != 0).any(axis=1)))
        steps, prices, owners = steps[first], prices[first], owners[first]
        reached[steps[:, 0], steps[:, 1]], owner[steps[:, 0], steps[:, 1]] = prices, owners
        for price in np.unique(prices):
            waiting[int(price)].append(steps[prices == price])
    # Islands join the nearest town.
    for i, claim in enumerate(claims):
        cells = np.nonzero((province == i) & (owner < 0))
        if len(cells[0]):
            distances = np.stack([np.min([(cells[1] + 0.5 - x) ** 2 + (cells[0] + 0.5 - y) ** 2 for x, y in regions[k]["towns"]], axis=0) for k in claim])
            owner[cells] = np.array(claim)[distances.argmin(axis=0)]
    grid[claimed] = owner[claimed] + 2


spread()


# ---- Pieces: one mainland for each region, and its islands ----------------------------------

def pieces(mask):
    """Connected pieces as arrays of row and column, largest first. Works on runs of cells, not on single ones."""
    runs, parent, above = [], [], []

    def root(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for row in np.nonzero(mask.any(axis=1))[0]:
        edges = np.nonzero(np.diff(np.concatenate(([0], mask[row].astype(np.int8), [0]))))[0].tolist()
        here = []
        for a, b in zip(edges[::2], edges[1::2]):
            here.append(len(runs))
            parent.append(len(runs))
            runs.append((int(row), a, b))
        k = 0
        for i in here:
            while k < len(above) and runs[above[k]][2] <= runs[i][1]:
                k += 1
            j = k
            while j < len(above) and runs[above[j]][1] < runs[i][2] and runs[above[j]][0] == row - 1:
                parent[root(above[j])] = root(i)
                j += 1
        above = here
    groups = defaultdict(list)
    for i, run in enumerate(runs):
        groups[root(i)].append(run)
    made = [np.concatenate([np.stack([np.full(b - a, row), np.arange(a, b)], axis=1) for row, a, b in group]) for group in groups.values()]
    return sorted(made, key=lambda piece: (-len(piece), *piece[0]))


def neighbours(piece):
    ring = np.concatenate([piece + d for d in ((1, 0), (-1, 0), (0, 1), (0, -1))])
    ring = ring[(ring[:, 0] >= 0) & (ring[:, 0] < H) & (ring[:, 1] >= 0) & (ring[:, 1] < W)]
    own = grid[piece[0][0], piece[0][1]]
    around = grid[ring[:, 0], ring[:, 1]]
    return around[around != own]


for label in range(len(regions) + 2):
    for k, piece in enumerate(pieces(grid == label)):
        # Slivers join whatever surrounds them. So do parts of a region cut off by a neighbour.
        if k == 0 and label != OTHER:
            continue
        around = neighbours(piece)
        if len(around) == 0:
            continue
        values, counts = np.unique(around, return_counts=True)
        beside_land = counts[values > OTHER].sum() > 0
        if len(piece) * CELL ** 2 < 60 or label > OTHER and beside_land:
            best = values[counts.argmax()]
            if label > OTHER and beside_land:
                land = values > OTHER
                best = values[land][counts[land].argmax()]
            grid[piece[:, 0], piece[:, 1]] = best


# A lagoon or lake that lies wholly inside one region belongs to it. An outline cannot have a hole.
for piece in pieces(grid == SEA)[1:]:
    values = np.unique(neighbours(piece))
    if len(values) == 1 and values[0] > OTHER:
        grid[piece[:, 0], piece[:, 1]] = values[0]


def join_corners():
    """Where a label touches itself only at a corner, its outline would pinch. Fill one more cell."""
    changed = 0
    a, b, c, d = grid[:-1, :-1], grid[:-1, 1:], grid[1:, :-1], grid[1:, 1:]
    for r, k in zip(*np.nonzero((a == d) & (b != a) & (c != a))):
        if grid[r, k] == grid[r + 1, k + 1] and grid[r, k + 1] != grid[r, k] != grid[r + 1, k]:
            # Land wins over sea, and otherwise the falling diagonal over the rising one.
            if grid[r, k] >= max(grid[r, k + 1], grid[r + 1, k]) or grid[r, k + 1] != grid[r + 1, k]:
                grid[r, k + 1] = grid[r, k]
            else:
                grid[r, k] = grid[r, k + 1]
            changed += 1
    for r, k in zip(*np.nonzero((b == c) & (a != b) & (d != b))):
        if grid[r, k + 1] == grid[r + 1, k] and grid[r, k] != grid[r, k + 1] != grid[r + 1, k + 1]:
            if grid[r, k + 1] >= max(grid[r, k], grid[r + 1, k + 1]) or grid[r, k] != grid[r + 1, k + 1]:
                grid[r, k] = grid[r, k + 1]
            else:
                grid[r, k + 1] = grid[r, k]
            changed += 1
    return changed


for _ in range(50):
    if join_corners() == 0:
        break
else:
    sys.exit("Outlines still touch themselves at corners.")


# ---- Tracing --------------------------------------------------------------------------------

padded = np.full((H + 2, W + 2), -1, dtype=np.int16)
padded[1:-1, 1:-1] = grid


def edge_map():
    """Unit edges between unlike cells, as a graph of grid corners."""
    graph = defaultdict(list)
    a, b = padded[:, :-1], padded[:, 1:]
    for r, c in zip(*np.nonzero(a != b)):
        graph[(c + 1, r)].append((c + 1, r + 1))
        graph[(c + 1, r + 1)].append((c + 1, r))
    a, b = padded[:-1, :], padded[1:, :]
    for r, c in zip(*np.nonzero(a != b)):
        graph[(c, r + 1)].append((c + 1, r + 1))
        graph[(c + 1, r + 1)].append((c, r + 1))
    return graph


def simplify(line, tolerance):
    keep = [0, len(line) - 1]
    stack = [(0, len(line) - 1)]
    while stack:
        a, b = stack.pop()
        if b - a < 2:
            continue
        p, q = line[a], line[b]
        d = q - p
        length = math.hypot(*d)
        rest = line[a + 1:b] - p
        away = np.abs(rest[:, 0] * d[1] - rest[:, 1] * d[0]) / length if length else np.hypot(rest[:, 0], rest[:, 1])
        k = int(away.argmax())
        if away[k] > tolerance:
            keep.append(a + 1 + k)
            stack += [(a, a + 1 + k), (a + 1 + k, b)]
    return line[sorted(keep)]


def soften(corners, tolerance):
    """Turns a staircase into a natural line whose ends stay where they are."""
    line = np.array(corners, dtype=float)
    for _ in range(3):
        if len(line) > 4:
            line[1:-1] = (line[:-2] + 2 * line[1:-1] + line[2:]) / 4
    if corners[0] == corners[-1] and len(line) > 8:
        # A closed line has no fixed end, so split it, or its two halves would collapse.
        middle = len(line) // 2
        first, second = simplify(line[:middle + 1], tolerance / CELL), simplify(line[middle:], tolerance / CELL)
        line = np.concatenate([first, second[1:]])
    else:
        line = simplify(line, tolerance / CELL)
    units = [tuple(int(round(v * CELL * 10)) for v in p) for p in line]
    return [p for i, p in enumerate(units) if i == 0 or p != units[i - 1]]


graph = edge_map()
nodes = {p for p, links in graph.items() if len(links) != 2}
arcs, used = {}, set()


def walk(start, step):
    line = [start, step]
    while line[-1] not in nodes and line[-1] != start:
        a, b = graph[line[-1]]
        line.append(b if a == line[-2] else a)
    return line


def cells_beside(a, b):
    """Labels on the two sides of a unit edge, the left one first."""
    (x0, y0), (x1, y1) = a, b
    if x0 == x1:
        left, right = padded[min(y0, y1), x0], padded[min(y0, y1), x0 - 1]
        return (left, right) if y1 > y0 else (right, left)
    above, below = padded[y0 - 1, min(x0, x1)], padded[y0, min(x0, x1)]
    return (above, below) if x1 > x0 else (below, above)


lines = []
for start in sorted(nodes) + sorted(set(graph) - nodes):
    for step in graph[start]:
        if (start, step) in used:
            continue
        if start not in nodes and used and any((start, s) in used or (s, start) in used for s in graph[start]):
            continue
        line = walk(start, step)
        used.update(zip(line, line[1:]))
        used.update(zip(line[1:], line))
        lines.append(line)

tolerances = [MAP["toleranceKm"]] * len(lines)


def lay_out():
    """Directed arcs around each label, with the label on the right-hand side."""
    sides.clear()
    for k, line in enumerate(lines):
        points = soften(line, tolerances[k])
        left, right = cells_beside(line[0], line[1])
        sides[int(right)].append((line[0], line[1], line[-2], line[-1], points, int(left), k))
        sides[int(left)].append((line[-1], line[-2], line[1], line[0], points[::-1], int(right), k))


sides = defaultdict(list)


def outlines(label):
    """Closed rings around a label, each as points and the labels met on the way."""
    pending = defaultdict(list)
    for arc in sides[label]:
        pending[arc[0]].append(arc)
    rings = []
    for start in list(pending):
        while pending[start]:
            arc = pending[start].pop()
            ring, around = list(arc[4][:-1]), [(arc[5], arc[4], arc[6])]
            while arc[3] != start:
                options = pending[arc[3]]
                if len(options) > 1:
                    # Where the label touches itself at a corner, keep to its own cells.
                    back = (arc[2][0] - arc[3][0], arc[2][1] - arc[3][1])
                    turn = lambda o: (back[0] * (o[1][1] - o[0][1]) - back[1] * (o[1][0] - o[0][0]), 0)
                    options.sort(key=turn)
                arc = options.pop()
                ring += arc[4][:-1]
                around.append((arc[5], arc[4], arc[6]))
            rings.append((ring, around))
    return rings


def area(ring):
    p = np.array(ring, dtype=float)
    q = np.roll(p, -1, axis=0)
    return float((p[:, 0] * q[:, 1] - q[:, 0] * p[:, 1]).sum() / 2)


def crosses_itself(ring):
    p = np.array(ring, dtype=float)
    q = np.roll(p, -1, axis=0)
    n = len(p)
    cross = lambda a, b, c: (b[..., 0] - a[..., 0]) * (c[..., 1] - a[..., 1]) - (b[..., 1] - a[..., 1]) * (c[..., 0] - a[..., 0])
    for i in range(n - 2):
        j = np.arange(i + 2, n - (i == 0))
        if len(j) == 0:
            continue
        a, b = p[i][None], q[i][None]
        hit = (cross(a, b, p[j]) * cross(a, b, q[j]) < 0) & (cross(p[j], q[j], a) * cross(p[j], q[j], b) < 0)
        if hit.any():
            return True
    return len(set(ring)) != n


# Simplifying can make an outline cross itself. Trace those stretches more closely until none does.
for attempt in range(8):
    lay_out()
    bad = {k for label in range(OTHER, len(regions) + 2) for ring, around in outlines(label) if crosses_itself(ring) for _, _, k in around}
    if not bad:
        break
    for k in bad:
        tolerances[k] /= 2
else:
    sys.exit(f"The outlines of {sorted({regions[l - 2]['id'] for k in bad for l in map(int, cells_beside(*lines[k][:2])) if l > OTHER})} cross themselves.")


# ---- Rivers ---------------------------------------------------------------------------------

# Finer pieces than a cell, so that nearness can be measured from points alone.
rivers = {name: [q * CELL * 10 for q in lines_of] for name, lines_of in river_lines(set(MAP["rivers"])).items()}


def dense(line, step=20.0):
    out = []
    for a, b in zip(line[:-1], line[1:]):
        n = max(1, int(math.hypot(*(b - a)) / step))
        out.append(a + (b - a) * np.arange(n)[:, None] / n)
    return np.concatenate(out + [line[-1:]])


stream = np.concatenate([dense(line) for lines in rivers.values() for line in lines])


def follows_river(line):
    points = dense(np.array(line, dtype=float))
    near = np.array([np.hypot(*(stream - p).T).min() for p in points]) < MAP["riverNearKm"] * 10
    return near.sum(), len(near)


# ---- Result ---------------------------------------------------------------------------------

borders = defaultdict(lambda: [0.0, 0, 0])
for i, region in enumerate(regions):
    rings = sorted(outlines(i + 2), key=lambda r: abs(area(r[0])), reverse=True)
    (ring, around), rest = rings[0], rings[1:]
    for other, line, _ in around:
        if other > i + 2:
            near, points = follows_river(line)
            b = borders[(i, other - 2)]
            b[0] += sum(math.dist(p, q) for p, q in zip(line, line[1:])) / 10
            b[1] += near
            b[2] += points
    outer = area(ring) > 0
    if any((area(r) > 0) != outer for r, _ in rest):
        sys.exit(f"{region['id']} surrounds other land, which an outline cannot describe.")
    region["polygon"] = [v for p in ring for v in p]
    region["islands"] = [[v for p in r for v in p] for r, _ in rest if len(r) > 3 and abs(area(r)) > MAP["smallestIslandKm2"] * 100]

    # The centre is where counters stand: well inside the region, but near its town.
    where = np.nonzero(grid == i + 2)
    top, left = where[0].min() - 1, where[1].min() - 1
    mask = np.zeros((where[0].max() - top + 2, where[1].max() - left + 2), dtype=bool)
    mask[where[0] - top, where[1] - left] = True
    depth = np.zeros(mask.shape, dtype=np.int16)
    inner = mask
    while inner.any():
        depth += inner
        smaller = np.zeros_like(inner)
        smaller[1:-1, 1:-1] = inner[1:-1, 1:-1] & inner[:-2, 1:-1] & inner[2:, 1:-1] & inner[1:-1, :-2] & inner[1:-1, 2:]
        inner = smaller
    rows, columns = np.mgrid[0:mask.shape[0], 0:mask.shape[1]] + 0.5
    score = np.where(mask, np.minimum(depth, 45 / CELL) - 0.45 * np.hypot(columns + left - region["town"][0], rows + top - region["town"][1]), -1e9)
    r, c = np.unravel_index(score.argmax(), score.shape)
    region["center"] = [int(round((c + left + 0.5) * CELL * 10)), int(round((r + top + 0.5) * CELL * 10))]
    region["areaKm2"] = int(mask.sum() * CELL ** 2)
    region["townAt"] = [int(round(v * CELL * 10)) for v in region.pop("town")]
    del region["towns"]

# Rivers missing from the map data, dams and bridges over open water, and crossings between islands.
crossings = [set(pair) for pair in MAP.get("riverBorders", [])]
causeways = [set(pair) for pair in MAP.get("causeways", [])]
connections = []
for (a, b), (length, near, points) in sorted(borders.items()):
    if length < MAP["shortestBorderKm"]:
        continue
    connections.append(dict(a=regions[a]["id"], b=regions[b]["id"], borderKm=round(length), river=bool(near >= 0.5 * points) or {regions[a]["group"], regions[b]["group"]} in crossings or {regions[a]["id"], regions[b]["id"]} in causeways,
                            causeway={regions[a]["id"], regions[b]["id"]} in causeways,
                            straightKm=round(math.dist(regions[a]["center"], regions[b]["center"]) / 10)))

by_id = {region["id"]: region for region in regions}
for a, b in MAP.get("bridges", []) + MAP.get("ferries", []):
    connections.append(dict(a=a, b=b, borderKm=0, river=True, ferry=[a, b] in MAP.get("ferries", []), straightKm=round(math.dist(by_id[a]["center"], by_id[b]["center"]) / 10)))

land = []
for ring, _ in outlines(OTHER):
    if abs(area(ring)) > MAP["smallestIslandKm2"] * 100 and area(ring) > 0:
        land.append([v for p in ring for v in p])
drawn = []
for name in sorted(rivers):
    for line in rivers[name]:
        q = simplify(line, 12.0)
        if len(q) > 1:
            drawn.append([int(round(v)) for p in q for v in p])

OUTPUT.write_text(json.dumps(dict(regions=regions, connections=connections, backdrop=dict(land=land, rivers=drawn),
                                  projection=dict(n=N, radiusTimesF=R * F, rho0=RHO0, longitude=math.degrees(L0), west=WEST, north=NORTH)), ensure_ascii=False), encoding="utf-8")
print(f"{len(regions)} regions, {len(connections)} connections, {sum(len(r['polygon']) for r in regions) // 2} outline points, "
      f"{sum(len(r['islands']) for r in regions)} islands, {len(land)} pieces of other land, {len(rivers)} rivers")
