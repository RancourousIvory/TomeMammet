# Tome Mammet — verification

Two checks, both reproducible. Re-run them after a patch (`export` first if the shops changed).

## 1. Planner tests on a saved sheet snapshot

`tests/snapshot/gear.json` is the game data the plugin reads (Poetics offers, vendors, 8,197 relevant gear items, jobs), saved from game version **2026.11.25.0000.0000**. The tests run on it without the game:

```
dotnet run -c Release --project tests/TomeHarness          # tests on the snapshot
dotnet run -c Release --project tests/TomeHarness -- live  # same tests on the installed game
dotnet run -c Release --project tests/TomeHarness -- export # re-save the snapshot after a patch
```

Result on 2026-12-18: **all checks passed**, on the snapshot and on the live game. They cover:

- **Dedupe:** every band from 50 to 90 has 7 armor groups × 5 slots and 5 accessory groups × 4 slots at the top tier, and every job matches exactly one piece per slot. With every job at level 1 the plan is 50 rows per band (55 pieces, as rings are bought twice) (not 21 jobs × 10 slots; no earrings) and 19,985 Poetics per band, 99,925 in total. With earrings turned on it's 55 rows and 21,385 per band.
- **Dominance:**
  - Owning the Poetics piece ticks it off.
  - A non-tome i635 raid piece (Voidmoon Circlet of Fending) covers all four tanks, and the plan shows where it's kept.
  - An i620 piece doesn't count, and neither does a level 100 piece at any item level.
  - Gear with an equip level inside the band (91 to 99 for the 90 band) covers the slot once the job is high enough to wear it, and not before.
  - With "top tier only" on, i635 no longer covers 660.
  - Casting rings never cover a paladin.
  - Two copies of a non-unique ring cover both ring slots. A unique ring counts once.
- **Level gating:**
  - PLD at 92 needs level 90 gear but not 80.
  - Gunbreaker starts at 60 and Pictomancer at 80, so earlier bands are skipped for them.
  - Turning off "current band" drops the band a job is already in.
  - Limited jobs are planned only for the band they're in, because the sheets don't give their level cap.
- **Queue:**
  - Order is 90, then 80, then 70, then 60/50. With "soonest first" on, it starts with what the jobs can wear now.
  - Within a band, the most job-levels of use per Poetic comes first.
  - "Buy next" with 2,000 Poetics picks 6 pieces costing 1,960.
  - Armoury use for a fresh character is 50 rings and 35 heads.
- **Earrings:** off by default, because Halone's Earring covers that slot.
- **Weapons toggle:** off by default. Turned on, level 90 adds 21 weapons plus the paladin shield.
- **Raid alternatives:** flagged only at 50 and 60. Every flagged piece is the same equip level, at least the same item level, not tome-sold and not crafted (e.g. Dreadwyrm at 50, Alexandrian at 60). "Leave farmable out" drops exactly those.
- **Retainers through Allagan Tools:** a made-up Allagan Tools answer with the 660 fending necklace in a retainer's bags, or worn by the retainer, ticks off the level 90 fending necklace. Glamour dresser copies are ignored. A stack of 2 rings in the premium saddlebag covers both ring slots.
- **Recommend check:** for PLD 90 after buying, every armor and accessory slot except earrings gets the 660 Poetics piece, and both rings. With an owned raid helm, the helm is picked instead.

## 2. Spot-check against Garland Tools

`tests/spotcheck/spotcheck.py` takes 10 top-tier Poetics pieces per level (one per slot, rotating through the role groups). It compares item level, equip level, slot, the jobs that can wear the piece, and the Poetics price against Garland Tools' item database (`garlandtools.org/db/doc/item/en/3/<id>.json`).

Result on 2026-12-15: **50 items checked, 0 mismatches.** Garland's "Poetics" column lists every Poetics price it knows for the item; ours has to be one of them.

| Lv | Item id | Name | ilvl (ours / Garland) | equip lv | slot (ours / Garland EquipSlotCategory) | jobs | Poetics (ours / Garland) | result |
|---|---|---|---|---|---|---|---|---|
| 50 | 8876 | Augmented Ironworks Helm of Fending | 130 / 130 | 50 / 50 | Head / 3 | same | 345 / 100,345 | ok |
| 50 | 8903 | Augmented Ironworks Corselet of Aiming | 130 / 130 | 50 / 50 | Body / 4 | same | 510 / 100,510 | ok |
| 50 | 9475 | Augmented Ironworks Vambraces of Scouting | 130 / 130 | 50 / 50 | Hands / 5 | same | 345 / 100,345 | ok |
| 50 | 8895 | Augmented Ironworks Hose of Striking | 130 / 130 | 50 / 50 | Legs / 7 | same | 510 / 100,510 | ok |
| 50 | 8926 | Augmented Ironworks Boots of Casting | 130 / 130 | 50 / 50 | Feet / 8 | same | 345 / 100,345 | ok |
| 50 | 8883 | Augmented Ironworks Earrings of Fending | 130 / 130 | 50 / 50 | Ears / 9 | same | 280 / 100,280 | ok |
| 50 | 8920 | Augmented Ironworks Choker of Healing | 130 / 130 | 50 / 50 | Neck / 10 | same | 280 / 100,280 | ok |
| 50 | 8898 | Augmented Ironworks Bracelet of Slaying | 130 / 130 | 50 / 50 | Wrists / 11 | same | 280 / 100,280 | ok |
| 50 | 8931 | Augmented Ironworks Ring of Casting | 130 / 130 | 50 / 50 | Ring / 12 | same | 280 / 100,280 | ok |
| 50 | 10585 | Augmented Ironworks Magitek Orrery | 130 / 130 | 50 / 50 | MainHand / 13 | same | 600 / 100,600 | ok |
| 60 | 16341 | Augmented Shire Custodian's Circlet | 270 / 270 | 60 / 60 | Head / 3 | same | 345 / 100,345 | ok |
| 60 | 16360 | Augmented Shire Conservator's Coat | 270 / 270 | 60 / 60 | Body / 4 | same | 510 / 100,510 | ok |
| 60 | 16379 | Augmented Shire Philosopher's Gloves | 270 / 270 | 60 / 60 | Hands / 5 | same | 345 / 100,345 | ok |
| 60 | 16356 | Augmented Shire Pankratiast's Hose | 270 / 270 | 60 / 60 | Legs / 7 | same | 510 / 100,510 | ok |
| 60 | 16375 | Augmented Shire Preceptor's Thighboots | 270 / 270 | 60 / 60 | Feet / 8 | same | 345 / 100,345 | ok |
| 60 | 16383 | Augmented Shire Custodian's Earrings | 270 / 270 | 60 / 60 | Ears / 9 | same | 280 / 100,280 | ok |
| 60 | 16391 | Augmented Shire Preceptor's Choker | 270 / 270 | 60 / 60 | Neck / 10 | same | 280 / 100,280 | ok |
| 60 | 16394 | Augmented Shire Pankratiast's Bracelets | 270 / 270 | 60 / 60 | Wrists / 11 | same | 280 / 100,280 | ok |
| 60 | 16402 | Augmented Shire Philosopher's Ring | 270 / 270 | 60 / 60 | Ring / 12 | same | 280 / 100,280 | ok |
| 60 | 16337 | Augmented Shire Grimoire | 270 / 270 | 60 / 60 | MainHand / 13 | same | 600 / 100,600 | ok |
| 70 | 23488 | Augmented Scaevan Helm of Fending | 400 / 400 | 70 / 70 | Head / 3 | same | 345 / 100,345 | ok |
| 70 | 23507 | Augmented Scaevan Tabard of Aiming | 400 / 400 | 70 / 70 | Body / 4 | same | 510 / 100,510 | ok |
| 70 | 23526 | Augmented Scaevan Gloves of Casting | 400 / 400 | 70 / 70 | Hands / 5 | same | 345 / 100,345 | ok |
| 70 | 23503 | Augmented Scaevan Trousers of Striking | 400 / 400 | 70 / 70 | Legs / 7 | same | 510 / 100,510 | ok |
| 70 | 23522 | Augmented Scaevan Shoes of Healing | 400 / 400 | 70 / 70 | Feet / 8 | same | 345 / 100,345 | ok |
| 70 | 23530 | Augmented Scaevan Ear Cuff of Fending | 400 / 400 | 70 / 70 | Ears / 9 | same | 280 / 100,280 | ok |
| 70 | 23538 | Augmented Scaevan Choker of Healing | 400 / 400 | 70 / 70 | Neck / 10 | same | 280 / 100,280 | ok |
| 70 | 23541 | Augmented Scaevan Bracelet of Slaying | 400 / 400 | 70 / 70 | Wrists / 11 | same | 280 / 100,280 | ok |
| 70 | 23549 | Augmented Scaevan Ring of Casting | 400 / 400 | 70 / 70 | Ring / 12 | same | 280 / 100,280 | ok |
| 70 | 23480 | Augmented Scaevan Magitek Cane | 400 / 400 | 70 / 70 | MainHand / 13 | same | 600 / 100,600 | ok |
| 80 | 32516 | Augmented Cryptlurker's Elmo of Fending | 530 / 530 | 80 / 80 | Head / 3 | same | 345 / 100,345 | ok |
| 80 | 32535 | Augmented Cryptlurker's Corselet of Aiming | 530 / 530 | 80 / 80 | Body / 4 | same | 510 / 100,510 | ok |
| 80 | 32554 | Augmented Cryptlurker's Vambraces of Casting | 530 / 530 | 80 / 80 | Hands / 5 | same | 345 / 100,345 | ok |
| 80 | 32531 | Augmented Cryptlurker's Hose of Striking | 530 / 530 | 80 / 80 | Legs / 7 | same | 510 / 100,510 | ok |
| 80 | 32550 | Augmented Cryptlurker's Shoes of Healing | 530 / 530 | 80 / 80 | Feet / 8 | same | 345 / 100,345 | ok |
| 80 | 32558 | Augmented Cryptlurker's Earring of Fending | 530 / 530 | 80 / 80 | Ears / 9 | same | 280 / 100,280 | ok |
| 80 | 32566 | Augmented Cryptlurker's Choker of Healing | 530 / 530 | 80 / 80 | Neck / 10 | same | 280 / 100,280 | ok |
| 80 | 32569 | Augmented Cryptlurker's Bracelet of Slaying | 530 / 530 | 80 / 80 | Wrists / 11 | same | 280 / 100,280 | ok |
| 80 | 32577 | Augmented Cryptlurker's Ring of Casting | 530 / 530 | 80 / 80 | Ring / 12 | same | 280 / 100,280 | ok |
| 80 | 32504 | Augmented Cryptlurker's Guillotine | 530 / 530 | 80 / 80 | MainHand / 13 | same | 600 / 100,600 | ok |
| 90 | 40110 | Augmented Credendum Circlet of Fending | 660 / 660 | 90 / 90 | Head / 3 | same | 345 / 100,345 | ok |
| 90 | 40126 | Augmented Credendum Mail of Aiming | 660 / 660 | 90 / 90 | Body / 4 | same | 510 / 100,510 | ok |
| 90 | 40142 | Augmented Credendum Gauntlets of Casting | 660 / 660 | 90 / 90 | Hands / 5 | same | 345 / 100,345 | ok |
| 90 | 40123 | Augmented Credendum Trousers of Striking | 660 / 660 | 90 / 90 | Legs / 7 | same | 510 / 100,510 | ok |
| 90 | 40139 | Augmented Credendum Sollerets of Healing | 660 / 660 | 90 / 90 | Feet / 8 | same | 345 / 100,345 | ok |
| 90 | 40145 | Augmented Credendum Earrings of Fending | 660 / 660 | 90 / 90 | Ears / 9 | same | 280 / 100,280 | ok |
| 90 | 40153 | Augmented Credendum Necklace of Healing | 660 / 660 | 90 / 90 | Neck / 10 | same | 280 / 100,280 | ok |
| 90 | 40156 | Augmented Credendum Bracelets of Slaying | 660 / 660 | 90 / 90 | Wrists / 11 | same | 280 / 100,280 | ok |
| 90 | 40164 | Augmented Credendum Ring of Casting | 660 / 660 | 90 / 90 | Ring / 12 | same | 280 / 100,280 | ok |
| 90 | 40096 | Augmented Blood Rapture | 660 / 660 | 90 / 90 | MainHand / 13 | same | 600 / 100,600 | ok |

50 items checked, 0 mismatches.
