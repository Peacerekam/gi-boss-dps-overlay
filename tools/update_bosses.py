"""Rebuilds src/bosses.json from a GenshinData datamine: python tools/update_bosses.py <GenshinData folder>

Max HP = hpBase x the level's value on the monster's HP curve. One name can have several HP values (open world,
Abyss, story and event versions); the likeliest comes first and the app checks it against the damage numbers.
"""
import json
import sys
from collections import Counter, defaultdict
from pathlib import Path

CURVES = ["GROW_CURVE_HP", "GROW_CURVE_HP_2"]
STYGIAN_AFFIX = 5599  # on monsters made for Stygian Onslaught, whose HP comes from lunaris.moe instead

root = Path(sys.argv[1])
load = lambda p: json.loads((root / p).read_text(encoding="utf8"))
excel = lambda n: load(f"ExcelBinOutput/{n}ExcelConfigData.json")

text = {**load("TextMap/TextMapEN.json"), **load("TextMap/TextMap_MediumEN.json")}
describe = {d["id"]: d for d in excel("MonsterDescribe")}
title = {x["titleID"]: text.get(str(x.get("titleNameTextMapHash")), "") for x in excel("MonsterTitle")}

found = defaultdict(Counter)
for m in excel("Monster"):
    d = describe.get(m.get("describeId"), {})
    curve = next((p.get("growCurve") for p in m.get("propGrowCurves", []) if p.get("type") == "FIGHT_PROP_BASE_HP"), None)
    if curve not in CURVES or m.get("hpBase", 0) < 10 or STYGIAN_AFFIX in (m.get("affix") or []):
        continue
    hp = (round(m["hpBase"], 3), CURVES.index(curve))
    for name in {text.get(str(d.get("nameTextMapHash")), ""), title.get(d.get("titleID"), "")} - {""}:
        found[name][hp] += 1

bosses = {n: [list(hp) for hp, _ in sorted(c.items(), key=lambda x: (-x[1], x[0][0]))] for n, c in sorted(found.items())}
curves = [[0] * 201 for _ in CURVES]
for level in excel("MonsterCurve"):
    for i in level["curveInfos"]:
        if i["type"] in CURVES and level["level"] <= 200:
            curves[CURVES.index(i["type"])][level["level"]] = round(i.get("value", 0), 3)

out = Path(__file__).parent.parent / "src" / "bosses.json"
lines = ",\n".join(f"  {json.dumps(n, ensure_ascii=False)}: {json.dumps(v)}" for n, v in bosses.items())
out.write_text(f'{{\n"curves": {json.dumps(curves)},\n"bosses": {{\n{lines}\n}}\n}}\n', encoding="utf8")
print(f"{len(bosses)} names, {sum(len(v) > 1 for v in bosses.values())} with several HP values -> {out}")
