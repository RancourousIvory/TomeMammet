using System;
using System.Collections.Generic;
using System.Linq;

namespace TomeMammet;

public sealed class PlanSettings
{
    /// <summary>Plan weapons (and the paladin shield) too.</summary>
    public bool Weapons { get; set; }

    /// <summary>Plan earrings too. Off by default: Halone's Earring (level 1, every job, scales with level, +30% EXP
    /// to 100) takes that slot while leveling.</summary>
    public bool Earrings { get; set; }

    /// <summary>Also plan the band a job is already in (a level 92 job still wears level 90 gear until 100).</summary>
    public bool CurrentBand { get; set; } = true;

    /// <summary>
    /// Only the top Poetics tier counts. Off (default): an owned piece covers a slot once it reaches the band's
    /// lowest Poetics item level (e.g. 630 at 90, where Poetics sells 630 and 660 for the same price).
    /// </summary>
    public bool TopTierOnly { get; set; }

    /// <summary>Leave 50 and 60 pieces out of the buy queue when a raid drop of the same item level exists.</summary>
    public bool SkipFarmable { get; set; }

    /// <summary>
    /// Buy what your jobs can wear soonest first. Off (default): 90, then 80, then 70, then 60 and 50, whatever
    /// level the jobs are at.
    /// </summary>
    public bool NearestFirst { get; set; }
}

public enum RowState { Buy, Owned, Covered }

/// <summary>One Poetics piece in the plan.</summary>
/// <param name="Needs">Jobs that need it (leveling, band not finished, slot not covered by something else you own).</param>
/// <param name="CoveredJobs">Jobs that would use it but already own something as good, with that piece.</param>
/// <param name="Quantity">How many to buy (rings: up to 2).</param>
/// <param name="Value">Job-levels of use: for each job that needs it, the levels left in the band.</param>
/// <param name="LevelsAway">Levels until the first job that needs it can wear it (0: now).</param>
/// <param name="FarmInstead">For 50/60: a non-tome, non-crafted piece of the same item level that would do (a raid drop).</param>
public sealed record PlanRow(int Band, string Group, Offer Offer, GearItem Item, RowState State, int Quantity,
    IReadOnlyList<JobInfo> Needs, IReadOnlyList<(JobInfo Job, Owned By, GearItem Piece)> CoveredJobs, int Value, int LevelsAway, GearItem? FarmInstead)
{
    public int TotalCost => Offer.Cost * Quantity;
    public double ValuePerPoetic => TotalCost == 0 ? 0 : (double)Value / TotalCost;
}

public sealed class Plan
{
    public List<PlanRow> Rows { get; } = new();

    /// <summary>Rows to buy, in the order to buy them.</summary>
    public List<PlanRow> Queue { get; } = new();

    // Worked out once: the window asks for these every frame, and the queue doesn't change after Make.
    private int? totalCost;
    private Dictionary<int, int>? costByBand;
    private Dictionary<Slot, int>? armouryUse;

    public int TotalCost => totalCost ??= Queue.Sum(r => r.TotalCost);
    public Dictionary<int, int> CostByBand => costByBand ??= Queue.GroupBy(r => r.Band).ToDictionary(g => g.Key, g => g.Sum(r => r.TotalCost));

    /// <summary>Bands someone needs but Poetics sells nothing for.</summary>
    public List<int> EmptyBands { get; } = new();

    /// <summary>Pieces the queue adds per armoury slot.</summary>
    public Dictionary<Slot, int> ArmouryUse => armouryUse ??= Queue.GroupBy(r => r.Item.Slot).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));

    /// <summary>The front of the queue you can afford now, in order, skipping what doesn't fit.</summary>
    public List<PlanRow> BuyNext(int poetics)
    {
        var take = new List<PlanRow>();
        foreach (var r in Queue)
            if (r.TotalCost <= poetics)
            {
                take.Add(r);
                poetics -= r.TotalCost;
            }
        return take;
    }
}

public static class Planner
{
    /// <summary>Buy order between bands: 90, then 80, then 70, then 60 and 50 together (raids cover those too), then 100.</summary>
    public static int BandPriority(int band) => band switch { 90 => 0, 80 => 1, 70 => 2, 60 or 50 => 3, _ => 4 };

    /// <summary>Does this job still need gear for this band? Level 0 means not unlocked: it starts at its starting level.</summary>
    public static bool NeedsBand(JobInfo job, int level, int band, PlanSettings s)
    {
        var from = Math.Max(level, job.StartLevel);
        if (from >= band + 10)
            return false; // past the band
        if (!s.CurrentBand && from >= band)
            return false;
        // The sheets don't say where a limited job's level cap is, so never plan further than the band it's in.
        if (job.Limited && from < band)
            return false;
        return band + 10 > job.StartLevel;
    }

    /// <summary>Levels a job will spend wearing this band's gear.</summary>
    public static int LevelsLeft(JobInfo job, int level, int band) => band + 10 - Math.Max(band, Math.Max(level, job.StartLevel));

    /// <summary>
    /// Highest equip level that can stand in for this band's Poetics pieces: the band itself, or the job's own level
    /// once it's inside the band (a level 96 job can wear level 95 dungeon gear over level 90 pieces).
    /// </summary>
    public static int WearableUpTo(int level, int band) => level < band + 10 ? Math.Max(band, level) : band;

    public static Plan Make(GearData d, IReadOnlyDictionary<uint, int> levels, IReadOnlySet<uint> leveling, IReadOnlyList<Owned> owned, PlanSettings s)
    {
        var plan = new Plan();
        var ownedItems = owned.Select(o => (o, d.Item(o.ItemId))).Where(x => x.Item2 != null).Select(x => (Owned: x.o, Item: x.Item2!)).ToList();
        var slots = Slots.All.Where(x => (s.Weapons || !x.IsWeapon()) && (s.Earrings || x != Slot.Ears)).ToArray();

        foreach (var band in GearData.Bands)
        {
            var jobs = d.Jobs.Where(j => leveling.Contains(j.Id) && NeedsBand(j, levels.GetValueOrDefault(j.Id), band, s)).ToList();
            var offers = d.OffersAt(band).ToList();
            if (offers.Count == 0)
            {
                if (jobs.Count > 0)
                    plan.EmptyBands.Add(band);
                continue;
            }

            // Per offer: which jobs need it, which are covered and by what.
            var needs = new Dictionary<uint, (int Qty, List<JobInfo> Jobs, List<(JobInfo, Owned, GearItem)> Covered)>();
            foreach (var job in jobs)
            {
                var upTo = WearableUpTo(levels.GetValueOrDefault(job.Id), band);
                foreach (var slot in slots)
                {
                    var choices = offers.Where(x => x.Item.Slot == slot && GearData.Suits(x.Item, job)).ToList();
                    if (choices.Count == 0)
                        continue; // e.g. no shield for a non-paladin, or a job newer than this band's weapons
                    var best = choices.OrderByDescending(x => x.Item.ILvl).ThenBy(x => x.Offer.Cost).First();
                    var floor = s.TopTierOnly ? best.Item.ILvl : choices.Min(x => x.Item.ILvl);

                    var good = ownedItems
                        .Where(x => x.Item.Slot == slot && x.Item.Level <= upTo && x.Item.ILvl >= floor && GearData.Suits(x.Item, job))
                        .OrderByDescending(x => x.Item.ILvl)
                        .ToList();
                    // Unique pieces count once however many copies you hold (you can't wear two unique rings).
                    var have = good.GroupBy(x => x.Item.Id).Sum(g => g.First().Item.Unique ? 1 : g.Count());
                    var missing = Math.Max(0, slot.Count() - have);

                    if (!needs.TryGetValue(best.Offer.ItemId, out var n))
                        needs[best.Offer.ItemId] = n = (0, new List<JobInfo>(), new List<(JobInfo, Owned, GearItem)>());
                    if (missing > 0)
                    {
                        n.Jobs.Add(job);
                        n.Qty = Math.Max(n.Qty, missing);
                        needs[best.Offer.ItemId] = n;
                    }
                    else
                        n.Covered.Add((job, good[0].Owned, good[0].Item));
                }
            }

            foreach (var (itemId, n) in needs)
            {
                var (offer, item) = offers.First(x => x.Offer.ItemId == itemId);
                var state = n.Jobs.Count == 0 ? (n.Covered.All(c => c.Item3.Id == itemId) ? RowState.Owned : RowState.Covered) : RowState.Buy;
                var value = n.Jobs.Sum(j => LevelsLeft(j, levels.GetValueOrDefault(j.Id), band)) * n.Qty;
                var away = n.Jobs.Select(j => Math.Max(0, band - Math.Max(levels.GetValueOrDefault(j.Id), j.StartLevel))).DefaultIfEmpty(0).Min();
                GearItem? farm = null;
                if (band <= 60)
                    farm = d.Drops(item.Slot, band).FirstOrDefault(g => g.ILvl >= item.ILvl
                        && (n.Jobs.Count == 0 ? n.Covered.All(c => GearData.Suits(g, c.Item1)) : n.Jobs.All(j => GearData.Suits(g, j))));
                plan.Rows.Add(new PlanRow(band, d.GroupLabel(item), offer, item, state, n.Qty, n.Jobs, n.Covered, value, away, farm));
            }
        }

        plan.Rows.Sort((a, b) =>
        {
            var c = a.Band.CompareTo(b.Band);
            if (c != 0) return -c;
            c = string.CompareOrdinal(a.Group, b.Group);
            return c != 0 ? c : a.Item.Slot.CompareTo(b.Item.Slot);
        });

        plan.Queue.AddRange(plan.Rows
            .Where(r => r.State == RowState.Buy && !(s.SkipFarmable && r.FarmInstead != null))
            .OrderBy(r => s.NearestFirst ? r.LevelsAway : 0)
            .ThenBy(r => BandPriority(r.Band))
            .ThenByDescending(r => r.ValuePerPoetic)
            .ThenByDescending(r => r.Needs.Count)
            .ThenBy(r => r.Item.Id));
        return plan;
    }

    /// <summary>
    /// What the game's Recommend Gear should equip for this job at this level once the queue is bought: per slot,
    /// the highest item level piece it can wear (owned or about to be bought). For checking the plan in game.
    /// </summary>
    public static List<(Slot Slot, int Index, GearItem? Piece, string Source)> Recommend(GearData d, JobInfo job, int level, IReadOnlyList<Owned> owned, Plan plan)
    {
        var pool = new List<(GearItem Item, string Source)>();
        foreach (var o in owned)
            if (d.Item(o.ItemId) is { } g)
                pool.Add((g, o.Where));
        foreach (var r in plan.Queue)
            for (var i = 0; i < r.Quantity; i++)
                pool.Add((r.Item, $"buy ({r.Offer.Vendor})"));
        pool.RemoveAll(x => x.Item.Level > level || !GearData.Suits(x.Item, job));
        var result = new List<(Slot, int, GearItem?, string)>();
        foreach (var slot in Slots.All)
        {
            var picks = pool.Where(x => x.Item.Slot == slot).OrderByDescending(x => x.Item.ILvl).ThenBy(x => x.Source.StartsWith("buy") ? 1 : 0).ToList();
            var used = new HashSet<uint>();
            for (var i = 0; i < slot.Count(); i++)
            {
                var pick = picks.FirstOrDefault(x => !(x.Item.Unique && used.Contains(x.Item.Id)));
                if (pick.Item != null)
                {
                    picks.Remove(pick);
                    used.Add(pick.Item.Id);
                }
                result.Add((slot, i, pick.Item, pick.Item == null ? "" : pick.Source));
            }
        }
        return result;
    }
}
