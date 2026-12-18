using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace TomeMammet;

/// <summary>Main stats, numbered as in the BaseParam sheet.</summary>
public enum Stat { None = 0, Str = 1, Dex = 2, Vit = 3, Int = 4, Mnd = 5 }

/// <summary>Gear slots. Two-handed weapons count as MainHand; body pieces that also cover other slots count as Body.</summary>
public enum Slot { MainHand = 1, OffHand = 2, Head = 3, Body = 4, Hands = 5, Legs = 7, Feet = 8, Ears = 9, Neck = 10, Wrists = 11, Ring = 12 }

/// <summary>Where an owned piece is kept. Glamour dresser and armoire pieces are never read: they can't be equipped from there.</summary>
public enum Location { Equipped, Armoury, Bags, Saddlebag, Retainer }

public static class Slots
{
    public static readonly Slot[] Armor = [Slot.Head, Slot.Body, Slot.Hands, Slot.Legs, Slot.Feet];
    public static readonly Slot[] Accessories = [Slot.Ears, Slot.Neck, Slot.Wrists, Slot.Ring];
    public static readonly Slot[] Weapons = [Slot.MainHand, Slot.OffHand];
    public static readonly Slot[] All = [.. Weapons, .. Armor, .. Accessories];

    public static bool IsAccessory(this Slot s) => s is Slot.Ears or Slot.Neck or Slot.Wrists or Slot.Ring;
    public static bool IsWeapon(this Slot s) => s is Slot.MainHand or Slot.OffHand;

    /// <summary>How many of this slot a job wears.</summary>
    public static int Count(this Slot s) => s == Slot.Ring ? 2 : 1;

    public static string Name(this Slot s) => s switch
    {
        Slot.MainHand => "Weapon",
        Slot.OffHand => "Shield",
        Slot.Ears => "Earrings",
        Slot.Neck => "Necklace",
        Slot.Wrists => "Bracelets",
        Slot.Ring => "Ring",
        _ => s.ToString(),
    };
}

/// <summary>A combat job (classes are folded into their job: they share its level).</summary>
public sealed record JobInfo(uint Id, string Abbr, string Name, int Role, Stat Primary, int ExpIndex, int StartLevel, bool Limited)
{
    public bool Tank => Role == 1;
}

/// <summary>A piece of gear, as far as planning needs it.</summary>
/// <param name="Jobs">Bitmask of ClassJob row ids that can equip it (bit n = ClassJob n).</param>
/// <param name="Main">Its main stat (the largest of STR/DEX/INT/MND), None if it has none.</param>
/// <param name="TankStats">A strength piece meant for tanks: wearable only by tanks, or (for accessories every job can wear) it has Tenacity or lists Vitality first.</param>
public sealed record GearItem(uint Id, string Name, Slot Slot, int Level, int ILvl, ulong Jobs, Stat Main, bool TankStats, bool Unique)
{
    public bool Wearable(uint jobId) => jobId < 64 && (Jobs & (1UL << (int)jobId)) != 0;
}

/// <summary>A Poetics shop line: one item, its price, and who sells it.</summary>
public sealed record Offer(uint ItemId, int Cost, uint ShopId, string ShopName, string Vendor, string Place);

/// <summary>Everything Tome Mammet reads from the game's data sheets. Serializable, so tests can run on a saved copy.</summary>
public sealed class GearData
{
    public string Patch { get; set; } = "";
    public uint PoeticsItemId { get; set; }

    /// <summary>How many Poetics you can hold.</summary>
    public int PoeticsCap { get; set; } = 2000;

    /// <summary>Halone's Earring: level 1, every job, item level follows yours. No sheet says "this is the leveling earring", so its id is fixed here.</summary>
    public const uint LevelingEarringId = 52439;
    public string LevelingEarring { get; set; } = "Halone's Earring";

    public List<JobInfo> Jobs { get; set; } = new();
    public List<Offer> Offers { get; set; } = new();

    /// <summary>Gear that can matter: every Poetics piece, plus anything at or above the lowest Poetics item level of a band it can be worn in (up to the last level of the band).</summary>
    public Dictionary<uint, GearItem> Items { get; set; } = new();

    /// <summary>Items sold for any tomestone (Poetics or otherwise): not raid drops.</summary>
    public HashSet<uint> TomeSold { get; set; } = new();

    /// <summary>Items a crafter can make: not raid drops.</summary>
    public HashSet<uint> Crafted { get; set; } = new();

    /// <summary>Problems found while reading the sheets (shown in the window and checked by the tests).</summary>
    public List<string> Problems { get; set; } = new();

    public static readonly int[] Bands = [50, 60, 70, 80, 90, 100];

    /// <summary>Is this an item the plugin keeps track of? Planning gear, and the leveling earring.</summary>
    public bool Relevant(uint id) => id == LevelingEarringId || Items.ContainsKey(id);

    [JsonIgnore] private Dictionary<(Slot, int), List<GearItem>>? drops;

    /// <summary>Gear for this slot and equip level that isn't sold for tomestones or crafted, best first. Grouped once: the plan asks for every 50 and 60 row.</summary>
    public IReadOnlyList<GearItem> Drops(Slot slot, int level)
    {
        drops ??= Items.Values.Where(g => !TomeSold.Contains(g.Id) && !Crafted.Contains(g.Id))
            .GroupBy(g => (g.Slot, g.Level))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.ILvl).ThenBy(x => x.Id).ToList());
        return drops.TryGetValue((slot, level), out var l) ? l : [];
    }

    public GearItem? Item(uint id) => Items.GetValueOrDefault(id);
    public JobInfo? Job(uint id) => Jobs.FirstOrDefault(j => j.Id == id);
    public JobInfo? Job(string abbr) => Jobs.FirstOrDefault(j => string.Equals(j.Abbr, abbr, StringComparison.OrdinalIgnoreCase));

    /// <summary>Poetics offers for gear whose equip level is this band.</summary>
    public IEnumerable<(Offer Offer, GearItem Item)> OffersAt(int band) =>
        Offers.Select(o => (o, Item(o.ItemId))).Where(x => x.Item2 != null && x.Item2.Level == band).Select(x => (x.o, x.Item2!));

    /// <summary>Can this job use this piece? It has to be able to equip it, and its main stat has to be the job's.
    /// Before Stormblood accessories could be worn by every job, so for strength ones the tank/slaying split goes by
    /// <see cref="GearItem.TankStats"/>.</summary>
    public static bool Suits(GearItem item, JobInfo job)
    {
        if (!item.Wearable(job.Id) || item.Main != job.Primary)
            return false;
        if (item.Slot.IsAccessory() && item.Main == Stat.Str)
            return item.TankStats == job.Tank;
        return true;
    }

    /// <summary>The role-group name shown for a Poetics piece: Fending, Maiming, Slaying and so on, or the jobs for a weapon.</summary>
    public string GroupLabel(GearItem item)
    {
        var suited = Jobs.Where(j => !j.Limited && Suits(item, j)).ToList();
        if (suited.Count == 0)
            return "—";
        if (item.Slot.IsWeapon())
            return string.Join(" ", suited.Select(j => j.Abbr));
        var j0 = suited[0];
        if (j0.Tank)
            return "Fending";
        if (item.Slot.IsAccessory())
            return j0.Primary switch { Stat.Str => "Slaying", Stat.Dex => "Aiming", Stat.Int => "Casting", Stat.Mnd => "Healing", _ => "—" };
        return j0.Primary switch
        {
            Stat.Int => "Casting",
            Stat.Mnd => "Healing",
            Stat.Str when suited.Any(j => j.Abbr == "DRG") => "Maiming",
            Stat.Str => "Striking",
            Stat.Dex when suited.Any(j => j.Role == 3) => "Aiming",
            Stat.Dex => "Scouting",
            _ => "—",
        };
    }
}

/// <summary>A piece you own and where it is.</summary>
public sealed record Owned(uint ItemId, Location Location, string Where);
