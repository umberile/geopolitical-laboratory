#!/usr/bin/env python3
"""Builds the two 1985 scenarios, and docs/sources-1985.md, from the map and the collected data.

    python3 -I tools/build_1985.py <map.json from tools/build_map.py>

Run from the project root. The output is reproducible.
"""
import json
import math
import re
import sys
import unicodedata
from collections import Counter, defaultdict
from pathlib import Path

DATA = Path("data/central-europe/1985")
MAP = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
FORCES = json.loads((DATA / "forces.json").read_text(encoding="utf-8"))
THEATER = json.loads((DATA / "theater.json").read_text(encoding="utf-8"))
COUNTRIES = THEATER["countries"]
AIR = json.loads((DATA / "air.json").read_text(encoding="utf-8"))
POLITICS = json.loads((DATA / "politics.json").read_text(encoding="utf-8"))
ECONOMY = {c["id"]: c for c in POLITICS["economy"]["countries"]}
MOBILIZATION = {c["id"]: c for c in (POLITICS["mobilization"] or {"countries": []})["countries"]}
RULE = POLITICS["politics"] or dict(nuclear=[], treaties=[], governments=[], relations=[], incidents=[], whyNoWar=[], notes="")
NUCLEAR = {n["id"]: n for n in RULE["nuclear"]}
GOVERNMENTS = {g["id"]: g for g in RULE["governments"]}


def slug(text):
    plain = unicodedata.normalize("NFKD", text).encode("ascii", "ignore").decode()
    return re.sub(r"[^a-z0-9]+", "-", plain.lower()).strip("-")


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


# Garrisons just off the map, and the region that holds their divisions instead.
MOVED = {"Olsztyn": "ciechanow", "Elblag": "gdansk"}
HOSTS = {(home, guest) for home, guests in {
    "frg": ["usa", "gbr", "can", "fra", "bel", "nld"], "nld": ["usa"], "gdr": ["ussr"], "pol": ["ussr"], "csk": ["ussr"]}.items() for guest in guests}


def region_of(f):
    region = MOVED.get(f["town"]) or region_at(f)
    owner = next(r["owner"] for r in MAP["regions"] if r["id"] == region)
    if owner != f["country"] and (owner, f["country"]) not in HOSTS:
        sys.exit(f"{f['name']} of {f['country']} would start in {region}, which belongs to {owner}.")
    return region


def region_at(f):
    if f["town"].startswith("West Berlin"):
        return "west-berlin"
    x, y = place(f["lat"], f["lon"])
    for r in MAP["regions"]:
        if any(inside(x, y, ring) for ring in [r["polygon"], *r["islands"]]):
            return r["id"]
    # The coast is simplified, so a place beside the sea can fall just off it.
    near = min((math.hypot(r["polygon"][i] - x, r["polygon"][i + 1] - y), r["id"]) for r in MAP["regions"] for i in range(0, len(r["polygon"]), 2))
    if near[0] < 150:
        return near[1]
    sys.exit(f"{f['name']} has its garrison at {f['town']}, which is in no region.")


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
                    quality=COUNTRIES[f["country"]]["quality"] * 100, airDefense=round(COUNTRIES[f["country"]]["airDefense"] * dict(division=1.0, brigade=0.4).get(f["size"], 0.2)), speedKmPerDay=speed, carriedDays=4)
    templates.append(template)
    by_shape[shape] = template["id"]
    return template["id"]


def display(f):
    """The formation's own name, or for the Low Countries its name in English."""
    english = re.search(r"\((\d[^,)]*)", f["name"])
    if f["country"] in ("nld", "bel") and english:
        return english.group(1)
    return f["name"] if f["name"].endswith(("(Mechanized)", "(Forward)")) else f["name"].split(" (")[0]


def serving(f):
    """Percent of the formation's people who serve in peace, from its note if that says so."""
    note = f["note"]
    told = re.search(r"division's page: (\d+) men", note) if f["country"] in ("pol", "csk") else re.search(r"actual ([\d,]+) (?:on|\()", note) or re.search(r"peacetime(?: target)? ([\d,]+)", note) if f["country"] == "gdr" else None
    if told:
        return max(10, min(100, round(100 * int(told.group(1).replace(",", "")) / f["personnel"])))
    return next((share for ready, share in THEATER["peacetimeManning"].get(f["country"], []) if f["readinessPercent"] >= ready), 100)


use = {t: Counter() for t in COUNTRIES}
formations, ids = [], set()

for f in FORCES["formations"]:
    c = f["country"]
    template = template_for(f)
    head = next((h["id"] for h in THEATER["headquarters"] if h["country"] == c and f["headquarters"] in h["from"]), None)
    if head is None and f["headquarters"] not in ("US Army Europe", "British Army of the Rhine", "French Forces in Berlin"):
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
        note=f"Peacetime garrison: {f['town']}{', just off the map' if f['town'] in MOVED else ''}. " + (f"In peace about {serving(f)}% of its people serve. " if serving(f) < 100 else "") + ("Strength is an estimate." if f["confidence"] == "estimate" else "Strength is partly estimated."),
        strength=9500 if regular else 9000, peacetimeManning=serving(f) * 100, readiness=ready * 100, organization=max(6000, min(9500, ready * 100 + 500)),
        morale=COUNTRIES[c]["morale"] * 100, training=training * 85, experience=500, maintenance=min(9000, 4000 + ready * 50), supply=10000 if regular else 8000))
    t = next(t for t in templates if t["id"] == template)
    for s in ("ammo", "fuel"):
        use[c][s] += t["supplies"][s]["combat"]
    for k, v in t["equipment"].items():
        use[c][k] += v

# ---- Air wings ------------------------------------------------------------------------------

aircraft, wings, unarmed = [], [], []
for a in AIR["wings"]:
    c = a["country"]
    # The first type named is the main one. "MiG-23BN" also contains "MiG-23", so the longest name wins.
    kind = min((t for t in THEATER["aircraft"] if t["match"] in a["aircraft"]), key=lambda t: (a["aircraft"].index(t["match"]), -len(t["match"])), default=None)
    if a["role"] == "reconnaissance" or kind is None:
        unarmed.append(f"{a['name']} ({a['aircraft']})")
        continue
    if not any(t["name"] == kind["name"] for t in aircraft):
        aircraft.append(dict(id=slug(kind["name"]), name=kind["name"], airCombat=kind["air"], groundAttack=kind["ground"], rangeKm=kind["rangeKm"]))
    key = slug(f"{COUNTRIES[c]['code']}-{a['shortName']}")
    if key in ids:
        sys.exit(f"Two units are called {key}.")
    ids.add(key)
    wings.append(dict(id=key, name=a["name"], shortName=a["shortName"], country=c, aircraft=slug(kind["name"]), region=region_of(a), count=a["count"], readiness=7500, training=COUNTRIES[c]["pilots"] * 100,
                      note=f"Base: {a['town']}. {a['aircraft']}. " + {"sourced": "The number of aircraft is from a source.", "excerpt": "The number of aircraft is from a search excerpt."}.get(a["countBasis"], "The number of aircraft is an estimate.")))
flying = Counter()
for a in wings:
    flying[a["country"]] += a["count"]

# ---- Politics -------------------------------------------------------------------------------

BLOC = {m: a["name"] for a in THEATER["alliances"] for m in a["members"]}
warmth = {frozenset((r["a"], r["b"])): r["warmthPercent"] for r in RULE["relations"]}
told = {frozenset((r["a"], r["b"])): r for r in THEATER["relations"]["pairs"]}
relations = []
names = list(COUNTRIES)
for i, a in enumerate(names):
    for b in names[i + 1:]:
        usual = THEATER["relations"]["defaultWithinAnAlliance" if BLOC[a] == BLOC[b] else "defaultAcrossTheLine"]
        pair = frozenset((a, b))
        own = usual | told.get(pair, {})
        relations.append(dict(a=a, b=b, opinion=round(warmth.get(pair, own["opinion"]) * 100), tension=own["tension"] * 100, incidentsPerDecade=own["incidents"]))
politics = dict(
    relations=relations,
    treaties=[dict(name=t["name"], members=[m for m in t["members"] if m in COUNTRIES], nonAggression=True) for t in RULE["treaties"] if t["kind"] == "nonAggression" or t["name"].startswith("Helsinki")],
    trade=[{"from": t["from"], "to": t["to"], "value": round(t["exportsBillionUsd"] * 1000)} for t in POLITICS["economy"]["trade"] if t["from"] in COUNTRIES and t["to"] in COUNTRIES],
    sanctions=[dict(by="usa", against="pol")],
    incidents=[i | dict(severity=i["severity"] * 100) for i in THEATER["incidents"]])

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
        supplyStock={s: round(v * days, -2) for s, v in daily.items()}, supplyPerDay={"ammo": round(daily["ammo"] * 0.025), "fuel": round(daily["fuel"] * 0.35)},
        manpowerStock=n["reserveManpower"] if n else 500, manpowerPerDay=round(d["recruitsPerDay"] / 10),
        equipmentStock=dict(tanks=n["reserveTanks"], carriers=n["reserveCarriers"], artillery=n["reserveArtillery"]) if n else {},
        equipmentPer100Days={k: round(use[c][k] * v) for k, v in REPLACED.items() if use[c][k]},
        objectives=[dict(region=r, priority=d.get("objectives", {}).get(r, 0) * 100, claim=d.get("claims", {}).get(r, 0) * 100) for r in {**d.get("objectives", {}), **d.get("claims", {})}],
        stability=round(GOVERNMENTS.get(c, {}).get("stabilityPercent", 70) * 100), economy=max(1, round(ECONOMY[c]["gdpBillionUsd"])), population=round(ECONOMY[c]["populationMillions"] * 1_000_000),
        mobilizationDays=max(1, round(MOBILIZATION.get(c, {}).get("daysToFullMobilization", 14))),
        battlefieldWeapons=round(NUCLEAR.get(c, {}).get("theaterWarheads", 0)), strategicWeapons=round(NUCLEAR.get(c, {}).get("strategicWarheads", 0)), nuclearRestraint=d.get("nuclearRestraint", 90) * 100,
        aircraftStock=round(flying[c] * 0.08), aircraftPer100Days=round(flying[c] * 0.08)))

# A sector names areas. Every region of an area belongs to it, the one the area is named after first.
AREAS = defaultdict(list)
for r in sorted(MAP["regions"], key=lambda r: r["id"] != r["group"]):
    AREAS[r["group"]].append(r["id"])
headquarters = []
for h in THEATER["headquarters"]:
    entry = dict(id=h["id"], name=h["name"], shortName=h["short"], country=h["country"], sector=[r for area in h.get("sector", []) for r in AREAS[area]],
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
                    capacity=1500 if c.get("ferry") else 5000 if c.get("causeway") else max(2500, 12500 - LOSS[terrain[c["a"]]] - LOSS[terrain[c["b"]]] - (3000 if c["borderKm"] < 20 else 0)), river=c["river"])
               for c in MAP["connections"]]

# ---- The two scenarios ----------------------------------------------------------------------

SHARED = dict(
    presentation=dict(banner="", water="#0C1318", land="#2A3236", ink="#E8E2D0", accent="#D9A441", backdrop=MAP["backdrop"]),
    # The regions are small, so a headquarters looks one further around itself. Many stand empty, and troops
    # feel their way through undefended enemy land instead of racing across it.
    rules=dict(commandReach=3, hostileTerritorySpeed=3500),
    countries=countries, alliances=THEATER["alliances"], politics=politics)
REST = dict(regions=regions, connections=connections, equipment=EQUIPMENT, supplies=SUPPLIES, templates=templates, aircraft=aircraft, headquarters=headquarters, airWings=wings)
CREDIT = ["Map: Natural Earth (public domain).", "Forces: see docs/sources-1985.md in the project repository."]
LIMITS = "No fresh divisions or air wings arrive from overseas, and there is no war at sea."


def write(name, text):
    Path(name).write_text(text, encoding="utf-8")


def scenario(name, title, start, banner, description, wars, forces, called=0):
    s = dict(formatVersion=3, id=name, name=title, description=description, start=start, **SHARED, wars=wars, **REST, formations=forces, sources=CREDIT)
    s["countries"] = [c | dict(mobilization=min(10000, 10000 * called // c["mobilizationDays"])) for c in countries]
    s["presentation"] = s["presentation"] | dict(banner=banner)
    text = json.dumps(s, indent=1, ensure_ascii=False)
    text = re.sub(r"\[\s*(-?\d+(?:,\s*-?\d+)*)\s*\]", lambda m: "[" + re.sub(r"\s+", " ", m.group(1)) + "]", text)
    write(f"scenarios/{name}.json", text + "\n")


def mobilized(f):
    """After about ten days of open mobilization on both sides."""
    ready = max(f["readiness"], min(9500, f["readiness"] + (500 if f["readiness"] >= 6000 else 2500)))
    return f | dict(readiness=ready, organization=min(9500, max(f["organization"], ready)), supply=10000)


scenario("1985-peace", "1985, at peace", "1985-07-01T04:00:00", "CENTRAL EUROPE, 1985",
         f"The two alliances face each other across the inner-German border. Everyone stands in their peacetime garrisons, and their reserves are at home. Leaders weigh war and peace every day. Usually peace holds. {LIMITS}", [], formations)
scenario("1985-war", "1985, war begins", "1985-07-15T04:00:00", "CENTRAL EUROPE, 1985 // HYPOTHETICAL",
         f"A hypothetical war. After ten days of open mobilization the Warsaw Pact attacks, with everyone still at their garrisons. The Pact starts much stronger on the ground. How far it gets is not decided anywhere. {LIMITS}",
         [dict(attacker="ussr", defender="frg")], [mobilized(f) for f in formations], called=10)

# ---- Sources --------------------------------------------------------------------------------

lines = ["# Sources for the 1985 scenarios", "", "Written by `tools/build_1985.py` from the files in `data/central-europe/1985`. Do not edit by hand.", "", "## How far to trust this", "",
         FORCES["about"], "", "The following are judgements by the author, not data: national temperament, morale, quality of equipment, objectives, headquarters sectors, supply use, replacement rates, and the "
         "terrain, infrastructure, population, industry and depots of each region.", "",
         "Formations whose garrison lies off the map were left out: " + "; ".join(FORCES["leftOut"]) + ". The divisions of Elblag and Olsztyn, just off the map, stand in Gdansk and Ciechanow instead.", "",
         "No formation arrives from North America or Britain. Replacements that would have been flown in are counted in the reserves and are available from the first day. Attack helicopters, army and corps artillery as formations, and naval landings are not represented.", "",
         "'People' is not one kind of figure everywhere. For East Germany, Poland, Czechoslovakia, the Netherlands and the West German home defence brigades it is the strength after mobilization. For the Soviet divisions it is the men present in December 1985, which was close to full strength. For the other Western formations it is a peacetime strength, an establishment or an estimate, and the note on each formation in `forces.json` says which. In peace, formations hold only the share of people given in the note on each, and the rest arrive with mobilization. Every formation starts with 90 or 95% of the strength listed.", "",
         "Borders between countries and between provinces come from Natural Earth's present-day data. Where several regions share a province, in any country, the border between them was drawn by the map tool: land joins the town that is easiest to reach. Those borders were never administrative ones. Because the data is of today, the inner-German border follows today's state borders, which differ from the 1985 line in a few places, and the outline of West Berlin is approximate. The populations of East German regions add up to those of the former districts."]
READ = set(FORCES["pagesRead"])
SHOWN = dict(town="garrison", superior="command", personnel="people", tanks="tanks", armoredCarriers="vehicles", artillery="artillery")


def found(f):
    return ", ".join(name for field, name in SHOWN.items() if field in f["found"]) or "existence only"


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
    lines += ["| Formation | Garrison | People | Tanks | Infantry vehicles | Artillery | Ready | Trained | Found on pages read |", "|---|---|---|---|---|---|---|---|---|"]
    lines += [f"| {f['name']} | {f['town']} | {f['personnel']:,} | {f['tanks']} | {f['armoredCarriers']} | {f['artillery']} | {f['readinessPercent']}% | {f['trainingPercent']}% | {found(f)} |" for f, _ in groups[c]]
    urls = sorted({u for f, _ in groups[c] for u in f["sources"]} | set(n["sources"] if n else []))
    lines += ["", "Pages:", ""] + [f"- {u}{'' if u in READ else ' (seen as a search excerpt only)'}" for u in urls]
PROVEN = dict(sourced="on a page read", excerpt="search excerpt", estimate="estimate")


def cell(text):
    return str(text).replace("|", "/").replace("\n", " ")


def percent(value):
    return "" if value is None else f"{value}%"


lines += ["", "## Air forces", "", AIR["about"], "",
          "Reconnaissance units and strategic bombers are left out, because air wings here only fight for the air and support armies: " + "; ".join(unarmed) + ".", "",
          "How good each type of aircraft is in the air and against the ground, its range, and the skill of the pilots are judgements by the author.", "",
          "| Wing | Country | Base | Aircraft | Number | Number is |", "|---|---|---|---|---|---|"]
lines += [f"| {cell(a['name'])} | {COUNTRIES[a['country']]['name']} | {cell(a['town'])} | {cell(a['aircraft'])} | {a['count']} | {PROVEN[a['countBasis']]} |" for a in AIR["wings"]]
lines += ["", "Not included:", ""] + [f"- {x}" for x in AIR["leftOut"]] + ["", "Notes:", ""] + [f"- {x}" for x in AIR["notes"]]
lines += ["", "## Economies and trade", "", POLITICS["about"], "", *POLITICS["economy"]["notes"].split("\n"), "",
          "| Country | Output, billion 1985 dollars | Basis | People, millions | Exports, billion dollars |", "|---|---|---|---|---|"]
lines += [f"| {COUNTRIES[c['id']]['name']} | {c['gdpBillionUsd']} | {PROVEN[c['gdpBasis']]} | {c['populationMillions']} | {c['exportsBillionUsd']} |" for c in POLITICS["economy"]["countries"]]
how = Counter(PROVEN[t["basis"]] for t in POLITICS["economy"]["trade"])
lines += ["", f"Of {sum(how.values())} trade flows between these countries, " + ", ".join(f"{n} {'were' if n != 1 else 'was'} {'found ' if k != 'estimate' else ''}{dict([('on a page read', 'on a page that was read'), ('search excerpt', 'in a search excerpt'), ('estimate', 'estimated')])[k]}" for k, n in how.most_common()) + ". Each is listed in `politics.json`.",
          "", "The standing Western controls on exports of advanced technology are not modelled as sanctions, because they are already part of the low trade of 1985. The American measures against Poland are."]
lines += ["", "## Mobilization", "", *POLITICS["mobilization"]["notes"].split("\n"), "", "| Country | Days to call everyone up | Basis |", "|---|---|---|"]
lines += [f"| {COUNTRIES[c['id']]['name']} | {c['daysToFullMobilization']} | {PROVEN[c['basis']]} |" for c in POLITICS["mobilization"]["countries"]]
lines += ["", "| Kind of unit | Country | People serving in peace | Basis |", "|---|---|---|---|"]
lines += [f"| {cell(c['category'])} | {COUNTRIES[c['country']]['name']} | {percent(c['peacetimeManningPercent'])} | {PROVEN[c['basis']]} |" for c in POLITICS["mobilization"]["unitCategories"]]
lines += ["", "## Politics", "", *RULE["notes"].split("\n"), "",
          "The stability of governments and the opinions countries hold of each other are judgements based on the pages listed. Tension, how often incidents happen, claims, boldness and nuclear restraint are judgements by the author.", "",
          "The claims of the Soviet Union and East Germany on West Berlin stand for the long dispute over its status. They are weak on purpose, and neither government planned to take the city in 1985 as far as these sources show.", "",
          "| Government | Stability | Why |", "|---|---|---|"]
lines += [f"| {COUNTRIES[g['id']]['name']}: {cell(g['leader'])} | {g['stabilityPercent']}% | {cell(g['why'])} |" for g in RULE["governments"]]
lines += ["", "| Nuclear weapons | Strategic | Against armies | Basis |", "|---|---|---|---|"]
lines += [f"| {COUNTRIES[g['id']]['name']} | {g['strategicWarheads']:,} | {g['theaterWarheads']:,} | {PROVEN[g['basis']]} |" for g in RULE["nuclear"]]
lines += ["", "Why there was no war, according to the pages read. The simulation was not told to keep the peace. These reasons guided what leaders weigh:", ""]
lines += [f"- {x['side']}: {x['reason']} ({PROVEN[x['basis']]})" for x in RULE["whyNoWar"]]
pages = set()


def collect(value):
    if isinstance(value, dict):
        pages.update(value.get("sources") or [])
        for v in value.values():
            collect(v)
    elif isinstance(value, list):
        for v in value:
            collect(v)


collect(AIR)
collect(POLITICS)
opened = set(AIR["pagesRead"]) | set(POLITICS["pagesRead"])
lines += ["", "Pages for air forces, economies, mobilization and politics:", ""] + [f"- {u}{'' if u in opened else ' (seen as a search excerpt only)'}" for u in sorted(pages)]
lines += ["", "## Open doubts", "", "Raised by the second reader, in their words. 'Confirmed' refers to the first reader's result.", ""] + [f"- {d}" for d in FORCES["doubts"] + POLITICS["doubts"] + AIR["doubts"]]
write("docs/sources-1985.md", "\n".join(lines) + "\n")

print(f"{len(regions)} regions, {len(connections)} connections, {len(formations)} formations, {len(templates)} templates, {len(headquarters)} headquarters, {len(wings)} air wings")
crowds = Counter((f["country"], f["region"]) for f in formations)
print("Most crowded:", crowds.most_common(6))
