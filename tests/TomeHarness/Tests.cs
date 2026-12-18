using System;
using System.Collections.Generic;
using System.Linq;
using TomeMammet;

/// <summary>Loader and planner checks. Runs on the saved snapshot (or the installed game with "live").</summary>
static class Tests
{
    private static int fails;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "   ok" : "!! FAIL")} {what}");
        if (!ok) fails++;
    }

    private static readonly Slot[] ArmorAcc = [.. Slots.Armor, .. Slots.Accessories];

    public static int Run(GearData d, bool live)
    {
        Console.WriteLine($"   data: patch {d.Patch}, {d.Offers.Count} offers, {d.Items.Count} items");
        Check(d.Problems.Count == 0, "sheets load with no problems" + (d.Problems.Count > 0 ? ": " + string.Join("; ", d.Problems) : ""));
        LoaderChecks(d);
        PlannerChecks(d);
        Console.WriteLine(fails == 0 ? "\nAll checks passed." : $"\n{fails} check(s) failed.");
        return fails == 0 ? 0 : 1;
    }

    private static JobInfo J(GearData d, string abbr) => d.Job(abbr)!;
    private static IEnumerable<JobInfo> Combat(GearData d) => d.Jobs.Where(j => !j.Limited);

    private static void LoaderChecks(GearData d)
    {
        Check(d.PoeticsItemId == 28, $"Poetics is item 28 (TomestonesItem → Tomestones 1): got {d.PoeticsItemId}");
        Check(Combat(d).Count() == 21, $"21 combat jobs that aren't limited: {string.Join(" ", Combat(d).Select(j => j.Abbr))}");

        foreach (var band in GearData.Bands)
        {
            var offers = d.OffersAt(band).ToList();
            if (band == 100)
            {
                Console.WriteLine($"   info: level 100 Poetics gear: {offers.Count} pieces");
                continue;
            }
            Check(offers.Count > 0, $"level {band}: {offers.Count} Poetics pieces, item levels {string.Join("/", offers.Select(x => x.Item.ILvl).Distinct().OrderBy(x => x))}, vendors {string.Join(", ", offers.Select(x => x.Offer.Vendor).Distinct())}");
            var top = offers.Max(x => x.Item.ILvl);
            var topArmorAcc = offers.Where(x => x.Item.ILvl == top && !x.Item.Slot.IsWeapon()).ToList();
            var armorGroups = topArmorAcc.Where(x => !x.Item.Slot.IsAccessory()).Select(x => d.GroupLabel(x.Item)).Distinct().OrderBy(x => x).ToList();
            var accGroups = topArmorAcc.Where(x => x.Item.Slot.IsAccessory()).Select(x => d.GroupLabel(x.Item)).Distinct().OrderBy(x => x).ToList();
            Check(armorGroups.SequenceEqual(new[] { "Aiming", "Casting", "Fending", "Healing", "Maiming", "Scouting", "Striking" }) && topArmorAcc.Count(x => !x.Item.Slot.IsAccessory()) == 35,
                $"level {band} i{top}: 7 armor groups × 5 slots ({string.Join(" ", armorGroups)})");
            Check(accGroups.SequenceEqual(new[] { "Aiming", "Casting", "Fending", "Healing", "Slaying" }) && topArmorAcc.Count(x => x.Item.Slot.IsAccessory()) == 20,
                $"level {band} i{top}: 5 accessory groups × 4 slots ({string.Join(" ", accGroups)})");
            Check(offers.Where(x => !x.Item.Slot.IsWeapon()).All(x => x.Offer.Cost == (x.Item.Slot is Slot.Body or Slot.Legs ? 510 : x.Item.Slot.IsAccessory() ? 280 : 345)),
                $"level {band}: head/hands/feet 345, body/legs 510, accessories 280");

            // Every job that can be at this level gets exactly one top-tier piece per armor/accessory slot.
            var bad = new List<string>();
            foreach (var j in Combat(d).Where(j => j.StartLevel < band + 10))
                foreach (var slot in ArmorAcc)
                {
                    var n = topArmorAcc.Count(x => x.Item.Slot == slot && GearData.Suits(x.Item, j));
                    if (n != 1)
                        bad.Add($"{j.Abbr} {slot}={n}");
                }
            Check(bad.Count == 0, $"level {band}: each job suits exactly one top-tier piece per slot" + (bad.Count > 0 ? ": " + string.Join(", ", bad.Take(8)) : ""));
        }

        var helm = d.Item(8876)!; // Augmented Ironworks Helm of Fending
        Check(helm.Wearable(J(d, "PLD").Id) && helm.Wearable(J(d, "GNB").Id) && !helm.Wearable(J(d, "MNK").Id),
            "ClassJobCategory read right: Ironworks fending helm fits PLD and GNB, not MNK");
        var fendRing = d.Item(8885)!; var slayRing = d.Item(8901)!; var castRing = d.Item(8931)!;
        Check(GearData.Suits(fendRing, J(d, "WAR")) && !GearData.Suits(slayRing, J(d, "WAR")) && GearData.Suits(slayRing, J(d, "DRG")) && !GearData.Suits(castRing, J(d, "WAR")),
            "accessories every job can wear: fending ring for WAR, slaying for DRG not WAR, casting ring for neither");
        var primal = d.Item(14444)!;
        Check(GearData.Suits(primal, J(d, "PLD")) && !GearData.Suits(primal, J(d, "SAM")), "Primal earrings of fending (no Tenacity, Vitality first) go to tanks");
        Check(d.OffersAt(50).Any(x => x.Offer.Vendor == "Auriana") && d.OffersAt(90).Any(x => x.Offer.Vendor == "Cihanti" && x.Offer.Place.StartsWith("Radz-at-Han")),
            "vendors: Auriana (50), Cihanti in Radz-at-Han (90)");
    }

    private static Plan MakePlan(GearData d, int level, IEnumerable<string>? jobs = null, IEnumerable<Owned>? owned = null, PlanSettings? s = null, Dictionary<string, int>? levelOf = null)
    {
        var levels = d.Jobs.ToDictionary(j => j.Id, j => levelOf != null && levelOf.TryGetValue(j.Abbr, out var l) ? l : level);
        var leveling = (jobs == null ? Combat(d) : jobs.Select(a => J(d, a))).Select(j => j.Id).ToHashSet();
        return Planner.Make(d, levels, leveling, (owned ?? []).ToList(), s ?? new PlanSettings());
    }

    private static PlanRow Row(Plan p, int band, Slot slot, string group) => p.Rows.Single(r => r.Band == band && r.Item.Slot == slot && r.Group == group);

    private static void PlannerChecks(GearData d)
    {
        // Fresh character, every job at 1: one set per role group per level, not one per job.
        var fresh = MakePlan(d, 1);
        foreach (var band in new[] { 50, 60, 70, 80, 90 })
        {
            var q = fresh.Queue.Where(r => r.Band == band).ToList();
            Check(q.Count == 50 && q.Sum(r => r.TotalCost) == 19985 && q.Where(r => r.Item.Slot == Slot.Ring).All(r => r.Quantity == 2),
                $"fresh, level {band}: 50 pieces (35 armor + 15 accessories, no earrings), rings ×2, 19,985 Poetics: got {q.Count}, {q.Sum(r => r.TotalCost):N0}");
        }
        Check(fresh.TotalCost == 5 * 19985, $"fresh: {fresh.TotalCost:N0} Poetics in all (5 × 19,985)");
        Check(fresh.Rows.All(r => r.Item.Slot != Slot.Ears), "earrings off by default (Halone's Earring)");
        var withEars = MakePlan(d, 1, null, null, new PlanSettings { Earrings = true });
        Check(withEars.Queue.Count(r => r.Band == 90) == 55 && withEars.Queue.Where(r => r.Band == 90).Sum(r => r.TotalCost) == 21385,
            "earrings on: 55 pieces and 21,385 Poetics at 90 (5 earrings × 280 more)");
        Check(fresh.EmptyBands.SequenceEqual(new[] { 100 }) == !d.OffersAt(100).Any(), $"fresh: level 100 reported empty when Poetics sells nothing there ({string.Join(",", fresh.EmptyBands)})");
        Check(fresh.Queue.Where(r => r.Band != 100).Select(r => Planner.BandPriority(r.Band)).Zip(fresh.Queue.Skip(1).Select(r => Planner.BandPriority(r.Band))).All(x => x.First <= x.Second)
              && fresh.Queue[0].Band == 90 && fresh.Queue.Last().Band <= 60,
            $"queue order 90 → 80 → 70 → 60/50 (first {fresh.Queue[0].Band}, last {fresh.Queue.Last().Band})");
        var top90 = d.OffersAt(90).Max(x => x.Item.ILvl);
        Check(fresh.Queue.Where(r => r.Band == 90).All(r => r.Item.ILvl == top90), $"level 90 plan buys the top tier (i{top90}), same price as the lower one");
        Check(fresh.Rows.All(r => !r.Item.Slot.IsWeapon()), "weapons off by default");

        // Coverage per job-level of use: a group with more jobs comes first within a level.
        var q90 = fresh.Queue.Where(r => r.Band == 90).ToList();
        Check(q90.First().Needs.Count >= q90.Last().Needs.Count, $"within 90: most jobs per Poetic first ({q90.First().Group} {q90.First().Needs.Count} jobs → {q90.Last().Group} {q90.Last().Needs.Count})");

        var next = fresh.BuyNext(2000);
        Check(next.Count > 0 && next[0] == fresh.Queue[0] && next.Sum(r => r.TotalCost) <= 2000, $"buy next with 2,000: {next.Count} pieces, {next.Sum(r => r.TotalCost):N0}");

        // Level gating.
        var pld = J(d, "PLD");
        var s = new PlanSettings();
        Check(Planner.NeedsBand(pld, 92, 90, s) && !Planner.NeedsBand(pld, 92, 80, s) && !Planner.NeedsBand(pld, 92, 90, new PlanSettings { CurrentBand = false }),
            "PLD 92 needs 90 gear (not with 'current band' off), not 80");
        Check(!Planner.NeedsBand(J(d, "GNB"), 0, 50, s) && Planner.NeedsBand(J(d, "GNB"), 0, 60, s) && !Planner.NeedsBand(J(d, "PCT"), 0, 70, s) && Planner.NeedsBand(J(d, "PCT"), 0, 80, s),
            "jobs that start later skip earlier bands (GNB from 60, PCT from 80)");
        var gnb = MakePlan(d, 0, ["GNB"]);
        Check(gnb.Queue.All(r => r.Band >= 60) && gnb.Queue.Count(r => r.Band == 60) == 8, $"GNB alone, not unlocked: nothing at 50, 8 pieces at 60 (got {gnb.Queue.Count(r => r.Band == 60)})");
        var at90 = MakePlan(d, 95, ["PLD", "WHM"]);
        Check(at90.Queue.All(r => r.Band == 90) && at90.Queue.Count == 16, $"PLD + WHM at 95: only level 90 pieces, 2 groups × 8 = 16 (got {at90.Queue.Count})");

        // Dominance: owned pieces at the band's Poetics item level or better cover the slot, whatever they are.
        var fendHead90 = Row(fresh, 90, Slot.Head, "Fending").Item;
        var tanks = new[] { "PLD", "WAR", "DRK", "GNB" };
        var tanksOnly = MakePlan(d, 85, tanks, [new Owned(fendHead90.Id, Location.Armoury, "armoury chest")]);
        Check(Row(tanksOnly, 90, Slot.Head, "Fending").State == RowState.Owned, "owning the Poetics helm itself ticks it off");
        var floor90 = d.OffersAt(90).Min(x => x.Item.ILvl);
        var raidHead = d.Items.Values.Where(g => g.Slot == Slot.Head && g.Level == 90 && g.ILvl > floor90 && !d.TomeSold.Contains(g.Id) && tanks.All(t => GearData.Suits(g, J(d, t))))
            .OrderBy(g => g.ILvl).First();
        var byRaid = MakePlan(d, 85, tanks, [new Owned(raidHead.Id, Location.Retainer, "retainer Test")]);
        var rr = Row(byRaid, 90, Slot.Head, "Fending");
        Check(rr.State == RowState.Covered && rr.CoveredJobs.Count == 4 && rr.CoveredJobs.All(c => c.Piece.Id == raidHead.Id && c.By.Where == "retainer Test"),
            $"a non-tome piece at i{raidHead.ILvl} ≥ {floor90} ({raidHead.Name}) covers all four tanks, with where it's kept");
        Check(!byRaid.Queue.Any(r => r.Band == 90 && r.Item.Slot == Slot.Head), "covered slot leaves the buy queue");
        var strict = MakePlan(d, 85, tanks, [new Owned(raidHead.Id, Location.Retainer, "retainer Test")], new PlanSettings { TopTierOnly = raidHead.ILvl < top90 });
        if (raidHead.ILvl < top90)
            Check(Row(strict, 90, Slot.Head, "Fending").State == RowState.Buy, $"'top tier only': i{raidHead.ILvl} < i{top90} no longer covers");
        var lowHead = d.Items.Values.Where(g => g.Slot == Slot.Head && g.Level == 90 && GearData.Suits(g, pld)).OrderBy(g => g.ILvl).FirstOrDefault();
        var lowHeadSynthetic = lowHead ?? new GearItem(990001, "test low helm", Slot.Head, 90, floor90 - 10, fendHead90.Jobs, Stat.Str, true, true);
        if (lowHead == null || lowHead.ILvl >= floor90)
            d.Items[lowHeadSynthetic.Id] = lowHeadSynthetic = lowHeadSynthetic with { Id = 990001, ILvl = floor90 - 10 };
        var low = MakePlan(d, 85, ["PLD"], [new Owned(lowHeadSynthetic.Id, Location.Bags, "bags")]);
        Check(Row(low, 90, Slot.Head, "Fending").State == RowState.Buy, $"a piece below i{floor90} doesn't cover ({lowHeadSynthetic.Name} i{lowHeadSynthetic.ILvl})");

        // Equip level must be at or below the band, even for a higher item level.
        var lv100 = fendHead90 with { Id = 990002, Name = "test level 100 helm", Level = 100, ILvl = 999 };
        d.Items[lv100.Id] = lv100;
        Check(Row(MakePlan(d, 85, ["PLD"], [new Owned(lv100.Id, Location.Armoury, "armoury chest")]), 90, Slot.Head, "Fending").State == RowState.Buy,
            "a level 100 piece doesn't cover level 90, whatever its item level");

        // Gear with an equip level inside the band counts once the job can wear it.
        var inBand = d.Items.Values.Where(g => g.Slot == Slot.Head && g.Level is > 90 and < 100 && g.ILvl >= top90 && GearData.Suits(g, pld)).OrderBy(g => g.Level).First();
        Owned[] hasInBand = [new(inBand.Id, Location.Armoury, "armoury chest")];
        Check(Row(MakePlan(d, inBand.Level, ["PLD"], hasInBand), 90, Slot.Head, "Fending").State == RowState.Covered,
            $"a level {inBand.Level} piece ({inBand.Name} i{inBand.ILvl}) covers the 90 slot for a level {inBand.Level} job");
        Check(Row(MakePlan(d, inBand.Level - 1, ["PLD"], hasInBand), 90, Slot.Head, "Fending").State == RowState.Buy,
            $"but not for a level {inBand.Level - 1} job, which can't wear it yet");
        foreach (var band in new[] { 50, 60, 70, 80, 90 })
            Check(d.Items.Values.Any(g => g.Level > band && g.Level < band + 10 && g.ILvl >= d.OffersAt(band).Min(x => x.Item.ILvl)), $"loader keeps gear with an equip level inside {band}-{band + 9}");

        // Order by what can be worn soonest.
        var spread = new Dictionary<string, int> { ["PLD"] = 52, ["WHM"] = 78 };
        var near = MakePlan(d, 1, ["PLD", "WHM"], null, new PlanSettings { NearestFirst = true }, spread);
        Check(near.Queue[0].LevelsAway == 0 && near.Queue.Zip(near.Queue.Skip(1)).All(x => x.First.LevelsAway <= x.Second.LevelsAway) && near.Queue.Last().Band == 90,
            $"'soonest first' with jobs at 52 and 78: starts at {near.Queue[0].Band}, ends at {near.Queue.Last().Band}");
        Check(MakePlan(d, 1, ["PLD", "WHM"], null, null, spread).Queue[0].Band == 90, "off: still 90 first");

        // Limited jobs: only the band they're in.
        if (d.Jobs.FirstOrDefault(j => j.Limited) is { } limited)
            Check(Planner.NeedsBand(limited, 80, 80, s) && !Planner.NeedsBand(limited, 80, 90, s), $"{limited.Abbr} (limited) at 80 plans 80, not 90");

        // The leveling earring is tracked but never planned around.
        Check(d.Relevant(GearData.LevelingEarringId) && d.PoeticsCap == 2000, $"{d.LevelingEarring} is tracked; Poetics cap {d.PoeticsCap:N0}");

        // Stats: an intelligence ring can't stand in for a tank's.
        var castRing90 = Row(fresh, 90, Slot.Ring, "Casting").Item;
        var wrongStat = MakePlan(d, 85, ["PLD"], [new Owned(castRing90.Id, Location.Armoury, "a"), new Owned(castRing90.Id, Location.Armoury, "a")]);
        Check(Row(wrongStat, 90, Slot.Ring, "Fending").State == RowState.Buy, "two casting rings don't cover a paladin's rings");
        Check(!wrongStat.Rows.Any(r => r.Group == "Casting"), "and casting pieces aren't planned for a paladin at all");

        // Rings: two needed; a unique ring counts once however many you hold.
        var fendRing90 = Row(fresh, 90, Slot.Ring, "Fending").Item;
        var oneRing = MakePlan(d, 85, ["PLD"], [new Owned(fendRing90.Id, Location.Armoury, "a")]);
        var ringRow = Row(oneRing, 90, Slot.Ring, "Fending");
        Check(fendRing90.Unique || (ringRow.State == RowState.Buy && ringRow.Quantity == 1 && ringRow.TotalCost == 280), $"one Poetics ring owned → buy 1 more (unique={fendRing90.Unique})");
        var twoRings = MakePlan(d, 85, ["PLD"], [new Owned(fendRing90.Id, Location.Armoury, "a"), new Owned(fendRing90.Id, Location.Bags, "b")]);
        Check(Row(twoRings, 90, Slot.Ring, "Fending").State == (fendRing90.Unique ? RowState.Buy : RowState.Owned), "two copies of a non-unique ring cover both ring slots");
        var uniq = fendRing90 with { Id = 990003, Name = "test unique ring", Unique = true, ILvl = top90 };
        d.Items[uniq.Id] = uniq;
        var twoUnique = MakePlan(d, 85, ["PLD"], [new Owned(uniq.Id, Location.Armoury, "a"), new Owned(uniq.Id, Location.Bags, "b")]);
        Check(Row(twoUnique, 90, Slot.Ring, "Fending") is { State: RowState.Buy, Quantity: 1 }, "two copies of a unique ring count once → buy 1");

        // One piece serves every job in the group; a covered job doesn't stop the others from needing it.
        var mixed = MakePlan(d, 85, ["PLD", "WAR"], [new Owned(raidHead.Id, Location.Armoury, "a")], levelOf: new() { ["PLD"] = 85, ["WAR"] = 85 });
        Check(Row(mixed, 90, Slot.Head, "Fending").State == RowState.Covered && mixed.Queue.Count(r => r.Group == "Fending" && r.Band == 90) == 7, "PLD + WAR share one fending set: 7 to buy once the helm is covered");

        // Weapons toggle.
        var weapons = MakePlan(d, 85, null, null, new PlanSettings { Weapons = true });
        var w90 = weapons.Queue.Where(r => r.Band == 90 && r.Item.Slot.IsWeapon()).ToList();
        Check(w90.Count == 22 && w90.Count(r => r.Item.Slot == Slot.OffHand) == 1, $"weapons on: 21 level 90 weapons + the paladin shield (got {w90.Count})");

        // 50/60 raid alternatives.
        var farm50 = fresh.Rows.Where(r => r.Band == 50 && r.FarmInstead != null).ToList();
        var farm60 = fresh.Rows.Where(r => r.Band == 60 && r.FarmInstead != null).ToList();
        Console.WriteLine($"   info: level 50 rows with a raid alternative: {farm50.Count}/{fresh.Rows.Count(r => r.Band == 50)}, e.g. {string.Join("; ", farm50.Take(3).Select(r => $"{r.Item.Name} → {r.FarmInstead!.Name}"))}");
        Console.WriteLine($"   info: level 60 rows with a raid alternative: {farm60.Count}/{fresh.Rows.Count(r => r.Band == 60)}, e.g. {string.Join("; ", farm60.Take(3).Select(r => $"{r.Item.Name} → {r.FarmInstead!.Name}"))}");
        Check(fresh.Rows.Where(r => r.Band >= 70).All(r => r.FarmInstead == null), "raid alternatives are only flagged at 50 and 60");
        Check(farm50.Concat(farm60).All(r => r.FarmInstead!.ILvl >= r.Item.ILvl && r.FarmInstead.Level == r.Band && !d.TomeSold.Contains(r.FarmInstead.Id) && !d.Crafted.Contains(r.FarmInstead.Id)),
            "every flagged alternative is same level, ≥ item level, not tome-sold, not crafted");
        var skipped = MakePlan(d, 1, null, null, new PlanSettings { SkipFarmable = true });
        Check(skipped.Queue.All(r => r.FarmInstead == null) && skipped.Queue.Count == fresh.Queue.Count - farm50.Count - farm60.Count, "'leave farmable out' drops exactly the flagged rows");

        // Recommend Gear check: after buying, each slot's pick is the bought Poetics piece.
        var rec = Planner.Recommend(d, pld, 90, [], MakePlan(d, 85, ["PLD"]));
        Check(rec.Where(x => !x.Slot.IsWeapon() && x.Slot != Slot.Ears).All(x => x.Piece != null && x.Piece.ILvl == top90 && x.Source.StartsWith("buy")) && rec.Count(x => x.Slot == Slot.Ring && x.Piece != null) == 2,
            "recommend PLD 90 after buying: top-tier Poetics piece in every armor/accessory slot, both rings");
        var recRaid = Planner.Recommend(d, pld, 90, [new Owned(raidHead.Id, Location.Armoury, "armoury chest")], MakePlan(d, 85, ["PLD"], [new Owned(raidHead.Id, Location.Armoury, "armoury chest")]));
        var recHead = recRaid.Single(x => x.Slot == Slot.Head);
        Check(recHead.Piece!.Id == raidHead.Id, $"recommend picks the owned {raidHead.Name} for the head, nothing bought there");

        // Retainers through Allagan Tools: the 660 fending necklace held by a retainer covers the tanks' necklace,
        // whether in its bags or worn; a glamour dresser copy (category 10) doesn't count.
        var neck = Row(fresh, 90, Slot.Neck, "Fending").Item;
        ulong[] AtItem(uint id, ulong category, ulong qty = 1) { var a = new ulong[25]; a[2] = id; a[3] = qty; a[21] = category; return a; }
        foreach (var (cat, label) in new[] { (AllaganItems.RetainerBags, "retainer Bob"), (AllaganItems.RetainerEquipped, "retainer Bob (wearing it)") })
        {
            var got = AllaganItems.Retainer([AtItem(neck.Id, cat), AtItem(1, cat)], "Bob", d.Relevant).ToList();
            var plan = MakePlan(d, 85, tanks, got);
            var row = Row(plan, 90, Slot.Neck, "Fending");
            Check(got.Count == 1 && row.State == RowState.Owned && row.CoveredJobs.All(c => c.By.Where == label) && !plan.Queue.Any(r => r.Item.Id == neck.Id),
                $"Allagan Tools answer: {neck.Name} in {label} ticks off the 90 fending necklace");
        }
        var glam = AllaganItems.Retainer([AtItem(neck.Id, 10)], "Bob", d.Relevant).Concat(AllaganItems.Saddlebag([AtItem(neck.Id, 10)], d.Relevant)).ToList();
        Check(glam.Count == 0, "glamour dresser (category 10) pieces from Allagan Tools are ignored");
        var saddleRings = AllaganItems.Saddlebag([AtItem(fendRing90.Id, AllaganItems.PremiumSaddleBags, 2)], d.Relevant).ToList();
        Check(saddleRings.Count == 2 && Row(MakePlan(d, 85, ["PLD"], saddleRings), 90, Slot.Ring, "Fending").State == RowState.Owned,
            "a stack of 2 Poetics rings in the premium saddlebag covers both ring slots");

        // Armoury space.
        Check(fresh.ArmouryUse[Slot.Ring] == 5 * 5 * 2 && fresh.ArmouryUse[Slot.Head] == 5 * 7, $"armoury use, fresh: rings {fresh.ArmouryUse[Slot.Ring]} (50), heads {fresh.ArmouryUse[Slot.Head]} (35)");

        foreach (var id in new uint[] { 990001, 990002, 990003 })
            d.Items.Remove(id);
    }
}
