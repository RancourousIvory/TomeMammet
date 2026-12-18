"""Spot-check Tome Mammet's snapshot against Garland Tools (independent item database).
Usage: python spotcheck.py [snapshot.json] > results.md
Picks 10 top-tier Poetics pieces per level (spread over slots and groups) and compares
item level, equip level, slot, jobs that can wear it and the Poetics price."""
import json, sys, time, urllib.request, os
here = os.path.dirname(os.path.abspath(__file__))
snap = json.load(open(sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "..", "snapshot", "gear.json"), encoding="utf-8"))
jobs = {j["Id"]: j["Abbr"] for j in snap["Jobs"]}
items = {int(k): v for k, v in snap["Items"].items()}
SLOTS = {"MainHand": {1, 13}, "OffHand": {2}, "Head": {3}, "Body": {4}, "Hands": {5}, "Legs": {7}, "Feet": {8}, "Ears": {9}, "Neck": {10}, "Wrists": {11}, "Ring": {12}}
order = ["Head", "Body", "Hands", "Legs", "Feet", "Ears", "Neck", "Wrists", "Ring", "MainHand"]
rows, fails = [], 0
for band in (50, 60, 70, 80, 90):
    offers = [(o, items[o["ItemId"]]) for o in snap["Offers"] if items.get(o["ItemId"], {}).get("Level") == band]
    top = max(i["ILvl"] for _, i in offers)
    pick = []
    for n, slot in enumerate(order):  # one per slot, rotating through the pieces
        cands = sorted([x for x in offers if x[1]["Slot"] == slot and x[1]["ILvl"] == top], key=lambda x: x[1]["Id"])
        if cands:
            pick.append(cands[(n * 3) % len(cands)])
    for o, it in pick[:10]:
        url = f"https://www.garlandtools.org/db/doc/item/en/3/{it['Id']}.json"
        g = json.load(urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "tome-mammet-spotcheck"}), timeout=30))["item"]
        time.sleep(0.4)
        mine = {jobs[j] for j in jobs if it["Jobs"] >> j & 1}
        gjobs = set(g.get("jobCategories", "").split()) & set(jobs.values())
        if g.get("jobCategories") == "All Classes":
            gjobs = set(jobs.values())
        price = sorted({c["amount"] for s in g.get("tradeShops", []) for l in s["listings"] for c in l["currency"] if c["id"] == "28"})
        checks = {
            "ilvl": g["ilvl"] == it["ILvl"],
            "elvl": g["elvl"] == it["Level"],
            "slot": g["slot"] in SLOTS[it["Slot"]],
            "jobs": gjobs == mine,
            "price": o["Cost"] in price,
        }
        ok = all(checks.values())
        fails += not ok
        rows.append(f"| {band} | {it['Id']} | {it['Name']} | {it['ILvl']} / {g['ilvl']} | {it['Level']} / {g['elvl']} | {it['Slot']} / {g['slot']} | {'same' if checks['jobs'] else 'DIFF: ' + ' '.join(sorted(mine ^ gjobs))} | {o['Cost']} / {','.join(map(str, price)) or '—'} | {'ok' if ok else '**FAIL** ' + ' '.join(k for k, v in checks.items() if not v)} |")
print("| Lv | Item id | Name | ilvl (ours / Garland) | equip lv | slot (ours / Garland EquipSlotCategory) | jobs | Poetics (ours / Garland) | result |")
print("|---|---|---|---|---|---|---|---|---|")
print("\n".join(rows))
print(f"\n{len(rows)} items checked, {fails} mismatches.")
