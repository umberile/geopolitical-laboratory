#!/usr/bin/env python3
"""Writes scenarios/test-theater.json, the small fictional theater used to prove the simulation.

Region shapes are Voronoi cells of a jittered grid whose shared edges are roughened once, so
neighbours always have identical borders. Run from the project root; the output is reproducible.
"""
import json
import math
import random
import re
from pathlib import Path

RNG = random.Random(1985)
STEP = 620          # Map units are 100 m, so cells are about 62 km across.
OWNERS = ["..HHKK..", ".HHHKKK.", "VVVVKKKK", "VVVVKKKK", ".VVVDDDD", "..VLLDD."]
TERRAIN = ["..pfpf..", ".uphpfp.", "puphpfup", "fphfhppf", ".pfhphuf", "..hmuhm."]
CAPITALS = {(1, 1), (2, 1), (2, 6), (4, 6), (5, 4)}
DEPOTS = {(1, 1): 7000, (2, 1): 11000, (3, 1): 6000, (2, 6): 13000, (3, 5): 7000, (4, 6): 8000, (5, 4): 2000}
FORTS = {(2, 3): 2000, (3, 3): 1500, (1, 3): 1000, (4, 4): 1500}
KINDS = {"p": "plains", "f": "forest", "h": "hills", "m": "mountains", "u": "urban", "w": "marsh"}
NAMES = {
    "H": ["Skerry", "Nordvik", "Haldenport", "Ravn", "Ostmark Gate"],
    "V": ["Lowmarch", "Varnholm", "Ellern", "Brackwater Ridge", "Westerwood", "Carrow", "Tarn Hills",
          "Grauwald", "Medlin", "Aldwood", "Sorrel Heights", "Kestrel Pass"],
    "K": ["Pelna", "Dorsk Forest", "Zarov", "Lipno", "Vostrel", "Kamen Plain", "Orsha Woods", "Korvingrad",
          "Belz", "Stara Hills", "Miren", "Tolva", "Eastwald"],
    "D": ["Drava Plain", "Sorn Hills", "Droskau", "Upper Sorn", "Red Hills", "Morna Peaks"],
    "L": ["Lethe Alps", "Lethe City"],
}


def clip(poly, a, b):
    """Keeps the part of a convex polygon closer to a than to b."""
    mx, my, dx, dy = (a[0] + b[0]) / 2, (a[1] + b[1]) / 2, b[0] - a[0], b[1] - a[1]
    side = lambda p: (p[0] - mx) * dx + (p[1] - my) * dy
    out = []
    for i, p in enumerate(poly):
        q = poly[(i + 1) % len(poly)]
        sp, sq = side(p), side(q)
        if sp <= 0:
            out.append(p)
        if sp * sq < 0:
            t = sp / (sp - sq)
            out.append((p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t))
    return out


points = {}
for r in range(-1, len(OWNERS) + 1):
    for c in range(-1, 9):
        points[(r, c)] = (
            (c + 1 + (0.5 if r % 2 else 0)) * STEP + RNG.uniform(-130, 130),
            (r + 1) * STEP * 0.9 + RNG.uniform(-120, 120),
        )

corners = []


def corner(p):
    """Snaps nearly identical Voronoi vertices to one shared integer point."""
    for q in corners:
        if math.dist(p, q) < 45:
            return q
    q = (round(p[0]), round(p[1]))
    corners.append(q)
    return q


rough = {}


def roughen(a, b):
    """Returns points from a up to but excluding b, identical for both neighbours."""
    key = (min(a, b), max(a, b))
    if key not in rough:
        line = [key[0], key[1]]
        scale = 0.11
        while max(math.dist(p, q) for p, q in zip(line, line[1:])) > 70:
            new = []
            for p, q in zip(line, line[1:]):
                k = RNG.uniform(-scale, scale)
                new += [p, (round((p[0] + q[0]) / 2 - (q[1] - p[1]) * k), round((p[1] + q[1]) / 2 + (q[0] - p[0]) * k))]
            line = new + [line[-1]]
        rough[key] = line
    line = rough[key]
    return (line if a == key[0] else line[::-1])[:-1]


land = [(r, c) for r, row in enumerate(OWNERS) for c, o in enumerate(row) if o != "."]
names = {k: iter(v) for k, v in NAMES.items()}
regions, edges = [], {}
for cell in land:
    r, c = cell
    poly = [(-3000, -3000), (9000, -3000), (9000, 9000), (-3000, 9000)]
    for other, p in points.items():
        if other != cell:
            poly = clip(poly, points[cell], p)
    ring = []
    for p in map(corner, poly):
        if not ring or ring[-1] != p:
            ring.append(p)
    if ring[0] == ring[-1]:
        ring.pop()
    outline = []
    for a, b in zip(ring, ring[1:] + ring[:1]):
        edges.setdefault((min(a, b), max(a, b)), []).append(cell)
        outline += roughen(a, b)
    owner = OWNERS[r][c]
    name = next(names[owner])
    kind = TERRAIN[r][c]
    capital = cell in CAPITALS
    regions.append({
        "id": name.lower().replace(" ", "-"), "name": name, "owner": {"H": "halden", "V": "varn", "K": "korvia", "D": "drosk", "L": "lethe"}[owner],
        "terrain": KINDS[kind],
        "infrastructure": {"p": 7500, "f": 6000, "h": 6000, "m": 4000, "u": 9000, "w": 5000}[kind],
        "fortification": FORTS.get(cell, 0),
        "population": {"p": 420, "f": 160, "h": 210, "m": 60, "u": 1900, "w": 90}[kind] * 1000,
        "industry": {"p": 12, "f": 5, "h": 8, "m": 3, "u": 60, "w": 2}[kind],
        "depotCapacity": DEPOTS.get(cell, 0), "capital": capital,
        "center": [round(sum(p[0] for p in ring) / len(ring)), round(sum(p[1] for p in ring) / len(ring))],
        "polygon": [v for p in outline for v in p],
    })
ids = {cell: region["id"] for cell, region in zip(land, regions)}
centers = {cell: region["center"] for cell, region in zip(land, regions)}

connections = []
for (a, b), cells in edges.items():
    if len(cells) != 2 or math.dist(a, b) < 120:
        continue
    x, y = cells
    kinds = TERRAIN[x[0]][x[1]] + TERRAIN[y[0]][y[1]]
    owners = {OWNERS[x[0]][x[1]], OWNERS[y[0]][y[1]]}
    capacity = 9000 - 2200 * sum(k in "fhw" for k in kinds) - 3200 * kinds.count("m") + (2500 if "u" in kinds else 0)
    connections.append({
        "a": ids[x], "b": ids[y], "lengthKm": max(20, round(math.dist(centers[x], centers[y]) / 10)), "capacity": max(1800, capacity),
        # The Sarn runs along the middle of the front.
        "river": owners == {"V", "K"},
    })

COUNTRIES = [
    dict(id="varn", name="Varn", code="VAR", color="#5B8DB8", warSupport=7500, casualtyTolerance=5000, aggression=5500, attackThreshold=14500,
         intelligenceReliability=7500, allianceCommitment=6500, supplyStock=dict(ammo=100000, fuel=95000), supplyPerDay=dict(ammo=2900, fuel=2800),
         manpowerStock=30000, manpowerPerDay=350, equipmentStock=dict(tanks=220, carriers=380, artillery=70),
         equipmentPer100Days=dict(tanks=350, carriers=600, artillery=120),
         objectives=[dict(region="korvingrad", priority=5000), dict(region="kamen-plain", priority=4000)]),
    dict(id="halden", name="Halden", code="HAL", color="#6FA8A0", warSupport=7000, casualtyTolerance=3500, aggression=2500, attackThreshold=17000,
         intelligenceReliability=6500, allianceCommitment=4500, supplyStock=dict(ammo=36000, fuel=32000), supplyPerDay=dict(ammo=1000, fuel=900),
         manpowerStock=9000, manpowerPerDay=110, equipmentStock=dict(tanks=50, carriers=90, artillery=20),
         equipmentPer100Days=dict(tanks=60, carriers=150, artillery=30), objectives=[dict(region="pelna", priority=3500)]),
    dict(id="korvia", name="Korvia", code="KOR", color="#B5564A", warSupport=6800, casualtyTolerance=6500, aggression=7500, attackThreshold=13000,
         intelligenceReliability=6000, allianceCommitment=5500, supplyStock=dict(ammo=100000, fuel=85000), supplyPerDay=dict(ammo=3000, fuel=2600),
         manpowerStock=52000, manpowerPerDay=520, equipmentStock=dict(tanks=420, carriers=520, artillery=130),
         equipmentPer100Days=dict(tanks=520, carriers=700, artillery=180),
         objectives=[dict(region="varnholm", priority=9000), dict(region="brackwater-ridge", priority=6000), dict(region="haldenport", priority=4500)]),
    dict(id="drosk", name="Drosk", code="DRO", color="#C08A4E", warSupport=5200, casualtyTolerance=3500, aggression=5000, attackThreshold=16500,
         intelligenceReliability=5500, allianceCommitment=3500, supplyStock=dict(ammo=38000, fuel=32000), supplyPerDay=dict(ammo=1000, fuel=900),
         manpowerStock=15000, manpowerPerDay=180, equipmentStock=dict(tanks=90, carriers=130, artillery=30),
         equipmentPer100Days=dict(tanks=100, carriers=160, artillery=40), objectives=[dict(region="sorrel-heights", priority=5000)]),
    dict(id="lethe", name="Lethe", code="LET", color="#8C8A7A", warSupport=3000, supplyStock=dict(ammo=5000, fuel=5000), manpowerStock=5000),
]
EQUIPMENT = [
    dict(id="tanks", name="Tanks", attack=30, defense=22),
    dict(id="carriers", name="Carriers", attack=7, defense=9),
    dict(id="artillery", name="Artillery", attack=24, defense=26),
]
# Without ammunition nobody can fight. Without fuel attackers cannot manoeuvre, and defenders suffer less.
SUPPLIES = [
    dict(id="ammo", name="Ammunition", attackWithout=2000, defenseWithout=2000, enoughDays=10000, daysToAttack=12000, daysToAbandon=1500),
    dict(id="fuel", name="Fuel", attackWithout=3500, defenseWithout=7500, enoughDays=5000, speedWithout=2000, daysToAttack=8000, daysToAbandon=700),
]
TEMPLATES = [
    dict(id="armored", name="Armored division", symbol=["ellipse"], personnel=13500, equipment=dict(tanks=300, carriers=280, artillery=72),
         speedKmPerDay=95, supplies=dict(ammo=dict(combat=750), fuel=dict(idle=70, moving=650, combat=800)), carriedDays=4),
    dict(id="mechanized", name="Mechanized division", symbol=["cross", "ellipse"], personnel=13800, equipment=dict(tanks=150, carriers=420, artillery=72),
         speedKmPerDay=85, supplies=dict(ammo=dict(combat=750), fuel=dict(idle=55, moving=480, combat=600)), carriedDays=4),
    dict(id="infantry", name="Infantry division", symbol=["cross"], personnel=13000, equipment=dict(tanks=40, carriers=90, artillery=72),
         speedKmPerDay=55, supplies=dict(ammo=dict(combat=600), fuel=dict(idle=25, moving=200, combat=220)), carriedDays=5),
]
ORDER_OF_BATTLE = [
    ("varn", "armored", "1st Armored Division", "1 Arm", "ellern", {}), ("varn", "armored", "4th Armored Division", "4 Arm", "tarn-hills", {}),
    ("varn", "mechanized", "2nd Mechanized Division", "2 Mech", "brackwater-ridge", {}), ("varn", "mechanized", "6th Mechanized Division", "6 Mech", "grauwald", {}),
    ("varn", "mechanized", "9th Mechanized Division", "9 Mech", "kestrel-pass", dict(readiness=7000)),
    ("varn", "infantry", "11th Infantry Division", "11 Inf", "brackwater-ridge", {}), ("varn", "infantry", "12th Infantry Division", "12 Inf", "grauwald", {}),
    ("varn", "infantry", "14th Infantry Division", "14 Inf", "sorrel-heights", dict(readiness=6500, training=5000)),
    ("varn", "infantry", "21st Reserve Division", "21 Res", "varnholm", dict(strength=8000, readiness=4500, training=4000, organization=7500)),
    ("halden", "mechanized", "Halden Guards Division", "Gds", "ravn", dict(training=7000)), ("halden", "infantry", "1st Halden Division", "1 Hal", "ostmark-gate", {}),
    ("halden", "infantry", "2nd Halden Division", "2 Hal", "nordvik", dict(readiness=7000)),
    ("halden", "infantry", "3rd Halden Division", "3 Hal", "haldenport", dict(strength=8500, readiness=5000, training=4500)),
    ("korvia", "armored", "3rd Guards Tank Division", "3 GTk", "kamen-plain", dict(training=7000, experience=2000)),
    ("korvia", "armored", "7th Tank Division", "7 Tk", "belz", {}), ("korvia", "armored", "10th Tank Division", "10 Tk", "miren", dict(training=5500)),
    ("korvia", "mechanized", "20th Motor Rifle Division", "20 MR", "stara-hills", {}), ("korvia", "mechanized", "27th Motor Rifle Division", "27 MR", "kamen-plain", {}),
    ("korvia", "mechanized", "32nd Motor Rifle Division", "32 MR", "zarov", dict(training=5000)), ("korvia", "mechanized", "39th Motor Rifle Division", "39 MR", "orsha-woods", dict(training=5000)),
    ("korvia", "mechanized", "57th Motor Rifle Division", "57 MR", "stara-hills", dict(training=5500)), ("korvia", "infantry", "81st Rifle Division", "81 Rfl", "pelna", dict(training=4500)),
    ("korvia", "infantry", "88th Rifle Division", "88 Rfl", "zarov", dict(training=4500, readiness=7000)),
    ("korvia", "infantry", "94th Rifle Division", "94 Rfl", "korvingrad", dict(training=4000, readiness=5000, strength=8000)),
    ("drosk", "mechanized", "1st Droskan Mechanized", "1 DrM", "drava-plain", dict(morale=6000)), ("drosk", "armored", "2nd Droskan Tank Division", "2 DrT", "sorn-hills", dict(morale=6000, training=5000)),
    ("drosk", "infantry", "5th Droskan Division", "5 Dro", "drava-plain", dict(morale=5500, training=4500)),
    ("drosk", "infantry", "8th Droskan Division", "8 Dro", "droskau", dict(morale=5500, training=4500, readiness=5500)),
]
scenario = {
    "formatVersion": 2, "id": "test-theater", "name": "The Sarn Theater",
    "description": "A fictional theater used to prove the simulation. Two loose alliances meet along the river Sarn, with a neutral state to the south.",
    "start": "2000-05-01T04:00:00",
    "presentation": {"banner": "TEST THEATER // FICTIONAL", "water": "#0D141A", "land": "#2C353A", "ink": "#E6E1D3", "accent": "#E0A83C"},
    "countries": COUNTRIES,
    "alliances": [{"name": "Western Compact", "members": ["varn", "halden"]}, {"name": "Eastern Pact", "members": ["korvia", "drosk"]}],
    "wars": [{"attacker": a, "defender": d} for a in ("korvia", "drosk") for d in ("varn", "halden")],
    "regions": regions, "connections": connections, "equipment": EQUIPMENT, "supplies": SUPPLIES, "templates": TEMPLATES,
    "formations": [dict(id=short.lower().replace(" ", "-"), name=name, shortName=short, country=country, template=template, region=region, **extra)
                   for country, template, name, short, region, extra in ORDER_OF_BATTLE],
}
text = json.dumps(scenario, indent=1)
# Keep coordinate lists on one line so the file stays readable.
text = re.sub(r"\[\s*(-?\d+(?:,\s*-?\d+)*)\s*\]", lambda m: "[" + re.sub(r"\s+", " ", m.group(1)) + "]", text)
Path("scenarios/test-theater.json").write_text(text + "\n", encoding="utf-8")
print(f"{len(regions)} regions, {len(connections)} connections, {len(ORDER_OF_BATTLE)} formations")
