"""Rebuilds src/bosses.json and src/names.json from a GenshinData datamine: python tools/update_bosses.py <GenshinData folder>

Max HP = hpBase x the level's value on the monster's HP curve. One name can have several HP values (open world,
Abyss, story and event versions); the likeliest comes first and the app checks it against the damage numbers.

names.json has the names in the other game languages, each with the English name that the app uses everywhere.
"""
import json
import re
import sys
from collections import Counter, defaultdict
from multiprocessing import Pool
from pathlib import Path

CURVES = ["GROW_CURVE_HP", "GROW_CURVE_HP_2", "GROW_CURVE_HP_ENVIRONMENT"]  # the last one is for underwater
STYGIAN_AFFIX = 5599  # on monsters made for Stygian Onslaught, whose HP comes from lunaris.moe instead
LEGEND_AFFIX = 2101  # on local legends

# The datamine does not say which local legend has which name, so this comes from the wiki:
# https://genshin-impact.fandom.com/wiki/Local_Legend. Base HP was compared with /wiki/Enemy/Level_Scaling.
LEGENDS = {
    21030801: ["Churldric"],
    26040201: ["Ruler of the Chizhang Mountains: Yiji"],
    26040301: ["Ruler of the Chizhang Mountains: Tianyu"],
    26162301: ["Dobharcu, Lord of the Hidden", "Fading Veteran"],
    26162201: ["Angelica, Fairy Knight Twin", "Medoro, Fairy Knight Twin", "Murgleis, Sword of the Gorge", "Cortana, Sword of the Gorge"],
    26162101: ["Iron Viscount", "Ocean Circuit Judge"],
    26162401: ["Luachra the Brilliant"],
    26162501: ["Chassanion", "Mageblade Corrouge"],
    20051002: ["Ninianne of the Lake"],
    20051102: ["Vivianne of the Lake"],
    23060301: ["Yseut"],
    23060401: ["Deianeira of Snezhevna"],
    24061301: ["Automated Supercomputing Field Generator"],
    25010801: ["Liam"],
    25060201: ["Rocky Avildsen"],
    26051201: ["Cineas"],
    28022601: ['"He Never Dies"'],
    26260601: ['"Ichcahuipilli\'s Aegis"'],
    26260401: ['"Atlatl\'s Blessing"'],
    25515301: ["Cihuacoatl of Chimeric Bone"],
    25515101: ['"Tlatzacuilotl"'],
    26260501: ['"Chimalli\'s Shade"'],
    25516201: ["Ironbeard"],
    26261001: ['"Potapo\'s Solidarity"'],
    26260701: ['"Tupayo\'s Aid"'],
    26240301: ['"Spirit of the Fallen Dawnstar"'],
    26261201: ['"Tupu\'s Lushness"'],
    25515601: ["Reji"],
    25515201: ['"Sappho Amidst the Waves"'],
    28021301: ["Cocijo"],
    23011601: ["Polychrome Tri-Stars: Vasily"],
    23011101: ["Polychrome Tri-Stars: Sidorenko"],
    23011301: ["Polychrome Tri-Stars: Nomokonov"],
    23021101: ['"Balachko"'],
    24030401: ['"Bronzelock"'],
    25515501: ["Rilai"],
    26250301: ["The Peak"],
    28022801: ['"Battlegoat"', '"Ironclaw"'],
    26270401: ['"Infinitesimal"'],
    25560201: ["The Last Survivor of Tenochtzitoc"],
    22132001: ["Sigurd"],
    26162601: ["Crab Tsar"],
    23079402: ["Raskolnikov"],
    20081201: ["Hexadecatonic Mandragora"],
    26300502: ['"The Homesick Lone Wolf"'],
    25600101: ["Hiljetta"],
    20012301: ["Prism Slime"],
    24090701: ["Mushteshir"],
    26120501: ['"Maha Vasudevayaputra"'],
    25139001: ["Churin"],
    26310601: ["Bandersnatch"],
    25133801: ["Furiosa"],
    25137101: ["Elder Blighttree"],
    25132901: ["Rowdy Beast Host: Verkhovensky"],
    25133001: ["Rowdy Beast Host: Varvara"],
    25133101: ["Rowdy Beast Host: Stavrogin"],
}
WIKI_ONLY = {"Ancient Ironquill": [414.203, 1]}  # no matching monster found in the datamine

LANGUAGES = "CHS CHT DE ES FR ID IT JP KR PT RU TH TR VI".split()
SAME = {"Half-Tulpa": "Hydro Tulpa"}  # the same name in some languages; the second is the boss



def texts(root, language):
    """All texts of the game in one language. The larger ones are split over several files."""
    files = [root / "TextMap" / f"{kind}{language}{part}.json" for kind in ("TextMap", "TextMap_Medium") for part in ("", "_0", "_1")]
    return {k: v for f in files if f.exists() for k, v in json.loads(f.read_text(encoding="utf8")).items()}


def without_variant(name):
    """Stygian bosses have a variant after their name: "Hydro Tulpa: ...", "...·...", "... - ...", "...（...）"."""
    return re.split(r" ?[:：] ?| [-–—] |·|（| «", name)[0].strip()


def translate(job):
    root, language, hashes, levels = job
    own, names = texts(root, language), {}
    for english, keys in hashes.items():
        for name in {own.get(k, "") for k in keys} - {""}:
            # Where two names are the same in this language, take the one with more ways to have HP (the list is sorted by that).
            names.setdefault(name, english)
    for english, key in levels.items():
        if name := without_variant(own.get(key, "")):
            names.setdefault(name, english)
    return language, names


def main():
    root = Path(sys.argv[1])
    load = lambda p: json.loads((root / p).read_text(encoding="utf8"))
    excel = lambda n: load(f"ExcelBinOutput/{n}ExcelConfigData.json")

    text = texts(root, "EN")
    describe = {d["id"]: d for d in excel("MonsterDescribe")}
    title = {x["titleID"]: text.get(str(x.get("titleNameTextMapHash")), "") for x in excel("MonsterTitle")}

    found = defaultdict(Counter)
    stygian = set()
    for m in excel("Monster"):
        d = describe.get(m.get("describeId"), {})
        curve = next((p.get("growCurve") for p in m.get("propGrowCurves", []) if p.get("type") == "FIGHT_PROP_BASE_HP"), None)
        if STYGIAN_AFFIX in (m.get("affix") or []):
            stygian.add(text.get(str(d.get("nameTextMapHash")), ""))
            continue
        if curve not in CURVES or m.get("hpBase", 0) < 10:
            continue
        hp = (round(m["hpBase"], 3), CURVES.index(curve))
        names = {text.get(str(d.get("nameTextMapHash")), ""), title.get(d.get("titleID"), "")} - {""}
        if LEGEND_AFFIX in (m.get("affix") or []):
            names = LEGENDS.get(m["id"], [])
        for name in names:
            found[name][hp] += 1

    bosses = {n: [list(hp) for hp, _ in sorted(c.items(), key=lambda x: (-x[1], x[0][0]))] for n, c in sorted(found.items())}
    for names in LEGENDS.values():
        for name in names:
            if name not in bosses:
                print("No longer in the datamine:", name)
    bosses |= {n: [hp] for n, hp in WIKI_ONLY.items()}
    curves = [[0] * 201 for _ in CURVES]
    for level in excel("MonsterCurve"):
        for i in level["curveInfos"]:
            if i["type"] in CURVES and level["level"] <= 200:
                curves[CURVES.index(i["type"])][level["level"]] = round(i.get("value", 0), 3)

    out = Path(__file__).parent.parent / "src" / "bosses.json"
    lines = ",\n".join(f"  {json.dumps(n, ensure_ascii=False)}: {json.dumps(v)}" for n, v in bosses.items())
    out.write_text(f'{{\n"curves": {json.dumps(curves)},\n"bosses": {{\n{lines}\n}}\n}}\n', encoding="utf8")
    print(f"{len(bosses)} names, {sum(len(v) > 1 for v in bosses.values())} with several HP values -> {out}")

    hashes = defaultdict(list)  # of every name, also of those only used in Stygian Onslaught
    named = [d.get("nameTextMapHash") for d in describe.values()] + [x.get("titleNameTextMapHash") for x in excel("MonsterTitle")]
    for key in dict.fromkeys(map(str, named)):
        if (name := text.get(key)) and (name in bosses or name in stygian):
            hashes[name].append(key)
    for key, name in text.items():
        if name in bosses and name not in hashes:
            hashes[name].append(key)
    print("No other languages for:", [n for n in bosses if n not in hashes])
    # Names that only the list of Stygian levels has.
    levels = {}
    for config in excel("LeyLineLevelConfig"):
        name = without_variant(text.get(key := str(config["levelNameTextMapHash"]), ""))
        if name and not any(n.startswith(name) for n in hashes):
            levels[name] = key
    print("Only in the list of Stygian levels:", sorted(levels))
    order = sorted(hashes, key=lambda n: (n in SAME, n.startswith("(test)"), n not in stygian, -len(bosses.get(n, []))))
    with Pool(5) as pool:
        names = dict(pool.map(translate, [(root, l, {n: hashes[n] for n in order}, levels) for l in LANGUAGES], chunksize=1))
    out = out.with_name("names.json")
    out.write_text(json.dumps(names, ensure_ascii=False, indent=0) + "\n", encoding="utf8")
    print({l: len(n) for l, n in names.items()}, "->", out)


if __name__ == "__main__":
    main()
