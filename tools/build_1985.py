#!/usr/bin/env python3
"""Builds the two 1985 scenarios, and docs/sources-1985.md, from the map and the collected data.

    python3 -I tools/build_1985.py <map.json from tools/build_map.py>

Run from the project root. The output is reproducible.
"""
import json
import math
import re
import sys
from collections import Counter, defaultdict
from pathlib import Path

DATA = Path("data/central-europe/1985")
MAP = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
FORCES = json.loads((DATA / "forces.json").read_text(encoding="utf-8"))
THEATER = json.loads((DATA / "theater.json").read_text(encoding="utf-8"))
COUNTRIES = THEATER["countries"]


def slug(text):
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")


# ---- Where a garrison lies ------------------------------------------------------------------

P = MAP["projection"]


def place(lat, lon):
    rho = P["radiusTimesF"] / math.tan(math.pi / 4 + math.radians(lat) / 2) ** P["n"]
    angle = P["n"] * math.radians(lon - P["longitude"])
    return (rho * math.sin(angle) - P["west"]) * 10, (rho * math.cos(angle) - P["rho0"] - P["north"]) * 10


def inside(x, y, ring):
    odd = False
    for i in range(0, len(ring), 2):
        x0, y0, x1, y1 = ring[i - 2], ring[i - 1], ring[i], ring[i + 1]
        if (y0 > y) != (y1 > y) and x < x0 + (y - y0) * (x1 - x0) / (y1 - y0):
            odd = not odd
    return odd


def region_of(f):
    if "Berlin" in f["town"] and f["country"] in ("usa", "gbr"):
        return "west-berlin"
    x, y = place(f["lat"], f["lon"])
    for r in MAP["regions"]:
        if any(inside(x, y, ring) for ring in [r["polygon"], *r["islands"]]):
            return r["id"]
    return min(MAP["regions"], key=lambda r: math.dist(r["townAt"], (x, y)))["id"]


# ---- Units ----------------------------------------------------------------------------------

EQUIPMENT = [
    dict(id="tanks", name="Tanks", attack=30, defense=22),
    dict(id="carriers", name="Infantry vehicles", attack=7, defense=9),
    dict(id="artillery", name="Artillery", attack=24, defense=26),
]
SUPPLIES = [
    dict(id="ammo", name="Ammunition", attackWithout=2000, defenseWithout=2000, enoughDays=10000, daysToAttack=12000, daysToAbandon=1500),
    dict(id="fuel", name="Fuel", attackWithout=3500, defenseWithout=7500, enoughDays=5000, speedWithout=2000, daysToAttack=8000, daysToAbandon=700),
]
KINDS = {   # name, symbol, km a day
    "tank": ("tank", ["ellipse"], 95), "mechanized": ("mechanized", ["cross", "ellipse"], 90), "infantry": ("infantry", ["cross"], 65),
    "airborne": ("airborne", ["cross", "wings"], 60), "mountain": ("mountain", ["cross", "peak"], 75), "cavalry": ("cavalry", ["slash", "ellipse"], 110),
    "reserve": ("reserve", ["cross", "dot"], 70),
}
ADJECTIVE = dict(frg="West German", usa="US", gbr="British", can="Canadian", fra="French", bel="Belgian", nld="Dutch", dnk="Danish", ussr="Soviet", gdr="East German", pol="Polish", csk="Czechoslovak")
templates, by_shape = [], {}


def template_for(f):
    """One template for each establishment found in the data."""
    shape = (f["country"], f["type"], f["size"], f["personnel"], f["tanks"], f["armoredCarriers"], f["artillery"])
    if shape in by_shape:
        return by_shape[shape]
    kind, symbol, speed = KINDS[f["type"]]
    people, tanks, carriers, guns = shape[3:]
    ammo = round((people * 12 / 1000 + tanks * 0.8 + carriers * 0.3 + guns * 3) / 10) * 10
    fuel = round((people * 8 / 1000 + tanks * 1.9 + carriers * 0.55) / 10) * 10
    same = sum(1 for s in by_shape if s[:3] == shape[:3])
    template = dict(id=slug(f"{f['country']}-{f['type']}-{f['size']}") + (f"-{same + 1}" if same else ""), name=f"{ADJECTIVE[f['country']]} {kind} {f['size']}", symbol=symbol,
                    personnel=people, equipment={k: v for k, v in (("tanks", tanks), ("carriers", carriers), ("artillery", guns)) if v},
                    supplies=dict(ammo=dict(combat=ammo), fuel=dict(idle=max(5, round(fuel * 0.09)), moving=round(fuel * 0.8), combat=fuel)),
                    quality=COUNTRIES[f["country"]]["quality"] * 100, speedKmPerDay=speed, carriedDays=4)
    templates.append(template)
    by_shape[shape] = template["id"]
    return template["id"]


def display(f):
    """The formation's own name, or for the Low Countries its name in English."""
    english = re.search(r"\((\d[^,)]*)", f["name"])
    if f["country"] in ("nld", "bel") and english:
        return english.group(1)
    return f["name"] if f["name"].endswith(("(Mechanized)", "(Forward)")) else f["name"].split(" (")[0]


use = {t: Counter() for t in COUNTRIES}
formations, ids = [], set()

for f in FORCES["formations"]:
    c = f["country"]
    template = template_for(f)
    head = next((h["id"] for h in THEATER["headquarters"] if h["country"] == c and f["headquarters"] in h["from"]), None)
    if head is None and f["headquarters"] not in ("US Army Europe", "British Army of the Rhine"):
        sys.exit(f"{f['name']} answers to {f['headquarters']}, which has no headquarters in theater.json.")
    key = slug(f"{COUNTRIES[c]['code']}-{f['shortName']}")
    if key in ids:
        sys.exit(f"Two formations are called {key}.")
    ids.add(key)
    ready, training = f["readinessPercent"], f["trainingPercent"]
    regular = ready >= 60
    formations.append(dict(
        id=key, name=display(f), shortName=f["shortName"], country=c, template=template,
        **({"headquarters": head} if head else {}), region=region_of(f),
        note=f"Peacetime garrison: {f['town']}. " + ("Strength is an estimate." if f["confidence"] == "estimate" else "Strength is partly estimated."),
        strength=9500 if regular else 9000, readiness=ready * 100, organization=max(6000, min(9500, ready * 100 + 500)),
        morale=COUNTRIES[c]["morale"] * 100, training=training * 85, experience=500, maintenance=min(9000, 4000 + ready * 50), supply=10000 if regular else 8000))
    t = next(t for t in templates if t["id"] == template)
    for s in ("ammo", "fuel"):
        use[c][s] += t["supplies"][s]["combat"]
    for k, v in t["equipment"].items():
        use[c][k] += v

# ---- Countries ------------------------------------------------------------------------------

REPLACED = dict(tanks=0.10, carriers=0.09, artillery=0.06)   # Share of the equipment in formations delivered new in 100 days.
countries = []
for c, d in COUNTRIES.items():
    n = FORCES["nations"].get(c)
    days = n["stockpileDays"] if n else 5
    daily = {s: max(20, use[c][s]) for s in ("ammo", "fuel")}
    countries.append(dict(
        id=c, name=d["name"], code=d["code"], color=d["color"], warSupport=d["warSupport"] * 100, casualtyTolerance=d["casualtyTolerance"] * 100,
        aggression=d["aggression"] * 100, attackThreshold=round(d["odds"] * 10000), intelligenceReliability=d["intelligence"] * 100, allianceCommitment=d["commitment"] * 100,
        supplyStock={s: round(v * days, -2) for s, v in daily.items()}, supplyPerDay={"ammo": round(daily["ammo"] * 0.25), "fuel": round(daily["fuel"] * 0.4)},
        manpowerStock=n["reserveManpower"] if n else 500, manpowerPerDay=d["recruitsPerDay"],
        equipmentStock=dict(tanks=n["reserveTanks"], carriers=n["reserveCarriers"], artillery=n["reserveArtillery"]) if n else {},
        equipmentPer100Days={k: round(use[c][k] * v) for k, v in REPLACED.items() if use[c][k]},
        objectives=[dict(region=r, priority=p * 100) for r, p in d.get("objectives", {}).items()]))

headquarters = []
for h in THEATER["headquarters"]:
    entry = dict(id=h["id"], name=h["name"], shortName=h["short"], country=h["country"], sector=h.get("sector", []),
                 objectives=[dict(region=r, priority=p * 100) for r, p in h.get("objectives", {}).items()])
    if h["under"]:
        entry["superior"] = h["under"]
    if "aggression" in h:
        entry["aggression"] = h["aggression"] * 100
    headquarters.append(entry)

# ---- Map ------------------------------------------------------------------------------------

regions = []
for r in MAP["regions"]:
    region = {k: r[k] for k in ("id", "name", "owner", "terrain", "infrastructure", "fortification", "population", "industry", "depotCapacity")}
    if r["depotCapacity"] and THEATER["guests"].get(r["owner"]):
        region["depotSharedWith"] = THEATER["guests"][r["owner"]]
    regions.append(region | dict(capital=r["capital"], center=r["center"], polygon=r["polygon"], islands=r["islands"]))
terrain = {r["id"]: r["terrain"] for r in regions}
LOSS = dict(plains=0, urban=-1500, hills=1800, forest=2200, marsh=2200, mountains=4500)
connections = [dict(a=c["a"], b=c["b"], lengthKm=max(15, round(c["straightKm"] * 1.2)),
                    capacity=1500 if c.get("ferry") else max(2500, 14000 - LOSS[terrain[c["a"]]] - LOSS[terrain[c["b"]]] - (3000 if c["borderKm"] < 40 else 0)), river=c["river"])
               for c in MAP["connections"]]

# ---- The two scenarios ----------------------------------------------------------------------

SHARED = dict(
    presentation=dict(banner="", water="#0C1318", land="#2A3236", ink="#E8E2D0", accent="#D9A441", backdrop=MAP["backdrop"]),
    # The regions are larger than in the small theater, so more divisions find room in one.
    rules=dict(stackLimit=6, terrainFrontage=[5, 4, 4, 2, 4, 2]),
    countries=countries, alliances=THEATER["alliances"])
REST = dict(regions=regions, connections=connections, equipment=EQUIPMENT, supplies=SUPPLIES, templates=templates, headquarters=headquarters)
CREDIT = ["Map: Natural Earth (public domain).", "Forces: see docs/sources-1985.md in the project repository."]
LIMITS = "Ground forces only, without air power, nuclear weapons or reinforcements from overseas."


def write(name, text):
    Path(name).write_text(text, encoding="utf-8")


def scenario(name, title, start, banner, description, wars, forces):
    s = dict(formatVersion=2, id=name, name=title, description=description, start=start, **SHARED, wars=wars, **REST, formations=forces, sources=CREDIT)
    s["presentation"] = s["presentation"] | dict(banner=banner)
    text = json.dumps(s, indent=1, ensure_ascii=False)
    text = re.sub(r"\[\s*(-?\d+(?:,\s*-?\d+)*)\s*\]", lambda m: "[" + re.sub(r"\s+", " ", m.group(1)) + "]", text)
    write(f"scenarios/{name}.json", text + "\n")


def mobilized(f):
    """After about ten days of open mobilization on both sides."""
    ready = min(9500, f["readiness"] + (500 if f["readiness"] >= 6000 else 2500))
    return f | dict(readiness=ready, organization=min(9500, max(f["organization"], ready)), supply=10000)


scenario("1985-peace", "1985, at peace", "1985-07-01T04:00:00", "CENTRAL EUROPE, 1985",
         f"The two alliances face each other across the inner-German border. Everyone stands in their peacetime garrisons, and nothing happens until you change something. {LIMITS}", [], formations)
scenario("1985-war", "1985, war begins", "1985-07-15T04:00:00", "CENTRAL EUROPE, 1985 // HYPOTHETICAL",
         f"A hypothetical war. After ten days of open mobilization the Warsaw Pact attacks, with everyone still at their garrisons. Who wins is not decided anywhere. {LIMITS}",
         [dict(attacker="ussr", defender="frg")], [mobilized(f) for f in formations])

# ---- Sources --------------------------------------------------------------------------------

lines = ["# Sources for the 1985 scenarios", "", "Written by `tools/build_1985.py` from `data/central-europe/1985/forces.json`. Do not edit by hand.", "", "## How far to trust this", "",
         FORCES["about"], "", "The following are judgements by the author, not data: national temperament, morale, quality of equipment, objectives, headquarters sectors, supply use, replacement rates, and the "
         "terrain, infrastructure, population, industry and depots of each region.", "",
         "Formations whose garrison lies off the map were left out: " + "; ".join(FORCES["leftOut"]) + ". Reinforcements from North America and Britain, air forces, attack helicopters, army and corps artillery, and naval landings are not represented.", "",
         "Borders come from Natural Earth's present-day provinces. The inner-German border therefore follows today's state borders, which differ from the 1985 line in a few places, and the outline of West Berlin is approximate."]
groups = defaultdict(list)
for f, made in zip(FORCES["formations"], formations):
    groups[f["country"]].append((f, made))
for c, d in COUNTRIES.items():
    lines += ["", f"## {d['name']}", ""]
    n = FORCES["nations"].get(c)
    if n:
        lines += [f"Reserves in the theater: {n['reserveManpower']:,} people, {n['reserveTanks']:,} tanks, {n['reserveCarriers']:,} infantry vehicles, {n['reserveArtillery']:,} guns and launchers, "
                  f"{n['stockpileDays']} days of supply. {n['defenceNotes']}", ""]
    if c not in groups:
        lines += ["No formation is represented."]
        continue
    lines += ["| Formation | Garrison | People | Tanks | Infantry vehicles | Artillery | Ready | Trained | Confidence |", "|---|---|---|---|---|---|---|---|---|"]
    lines += [f"| {f['name']} | {f['town']} | {f['personnel']:,} | {f['tanks']} | {f['armoredCarriers']} | {f['artillery']} | {f['readinessPercent']}% | {f['trainingPercent']}% | {f['confidence']} |" for f, _ in groups[c]]
    urls = sorted({u for f, _ in groups[c] for u in f["sources"]} | set(n["sources"] if n else []))
    lines += ["", "Pages reported by the searches:", ""] + [f"- {u}" for u in urls]
write("docs/sources-1985.md", "\n".join(lines) + "\n")

print(f"{len(regions)} regions, {len(connections)} connections, {len(formations)} formations, {len(templates)} templates, {len(headquarters)} headquarters")
crowds = Counter((f["country"], f["region"]) for f in formations)
print("Most crowded:", crowds.most_common(6))
