using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace TomeMammet;

public interface ISheets
{
    ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T>;
    SubrowExcelSheet<T> Subrows<T>() where T : struct, IExcelSubrow<T>;
    ExcelSheet<RawRow> Raw(string name);
    T? File<T>(string path) where T : Lumina.Data.FileResource;
    string Version { get; }
}

#if !TOME_HARNESS
public sealed class DalamudSheets(Dalamud.Plugin.Services.IDataManager data) : ISheets
{
    public ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => data.GetExcelSheet<T>();
    public SubrowExcelSheet<T> Subrows<T>() where T : struct, IExcelSubrow<T> => data.GetSubrowExcelSheet<T>();
    public ExcelSheet<RawRow> Raw(string name) => data.Excel.GetSheet<RawRow>(name: name);
    public T? File<T>(string path) where T : Lumina.Data.FileResource => data.GetFile<T>(path);
    public string Version => data.GameData.Repositories.TryGetValue("ffxiv", out var r) ? r.Version : "";
}
#endif

/// <summary>
/// Builds <see cref="GearData"/> from the game's sheets, with no item or shop lists of its own: the Poetics currency comes from
/// TomestonesItem, the shops from SpecialShop (tomestone shops that charge it and that an NPC actually opens), and
/// the vendors from ENpcBase and Level.
/// </summary>
public static class GearLoader
{
    /// <summary>SpecialShop.UseCurrencyType for tomestone shops: a cost "item" is then a Tomestones row, not an Item row.</summary>
    public const byte TomestoneCurrency = 4;

    /// <summary>The Tomestones row that is always Poetics (the uncapped one).</summary>
    public const uint PoeticsSlot = 1;

    private const int Tenacity = 19;

    public static GearData Load(ISheets sheets)
    {
        var d = new GearData { Patch = sheets.Version };
        var items = sheets.Sheet<Item>();

        // Which tomestone is Poetics, and every tomestone currency slot in use.
        var tomeSlots = new HashSet<uint>();
        foreach (var t in sheets.Sheet<TomestonesItem>())
        {
            if (t.Tomestones.RowId == 0)
                continue;
            tomeSlots.Add(t.Tomestones.RowId);
            if (t.Tomestones.RowId == PoeticsSlot)
                d.PoeticsItemId = t.Item.RowId;
        }
        if (d.PoeticsItemId == 0)
            d.Problems.Add("TomestonesItem: no row maps to Tomestones 1 (Poetics)");
        else if (items.TryGetRow(d.PoeticsItemId, out var poetics) && poetics.StackSize > 0)
            d.PoeticsCap = (int)poetics.StackSize;
        if (items.TryGetRow(GearData.LevelingEarringId, out var earring) && !earring.Name.IsEmpty)
            d.LevelingEarring = earring.Name.ToString();

        LoadJobs(sheets, d);
        // Only the NPCs behind shops that take Poetics matter; placing every shop's NPC would read far more layouts.
        var poeticsShops = sheets.Sheet<SpecialShop>()
            .Where(x => x.UseCurrencyType == TomestoneCurrency && x.Item.Any(e => e.ItemCosts.Any(c => c.CurrencyCost > 0 && c.ItemCost.RowId == PoeticsSlot)))
            .Select(x => x.RowId).ToHashSet();
        var vendors = FindVendors(sheets, poeticsShops, d.Problems);

        // Shops: every tomestone shop (for TomeSold), and the Poetics gear lines sold by an NPC.
        var poeticsItems = new HashSet<uint>();
        foreach (var shop in sheets.Sheet<SpecialShop>())
        {
            if (shop.UseCurrencyType != TomestoneCurrency)
                continue;
            foreach (var entry in shop.Item)
            {
                var costs = entry.ItemCosts.Where(c => c.CurrencyCost > 0 && c.ItemCost.RowId != 0).ToList();
                if (costs.Count == 0 || !costs.All(c => tomeSlots.Contains(c.ItemCost.RowId)))
                    continue;
                foreach (var r in entry.ReceiveItems)
                {
                    if (r.Item.RowId == 0 || !items.TryGetRow(r.Item.RowId, out var it) || SlotOf(it.EquipSlotCategory.RowId) == null)
                        continue;
                    d.TomeSold.Add(r.Item.RowId);
                    if (costs.Count != 1 || costs[0].ItemCost.RowId != PoeticsSlot || r.ReceiveCount != 1)
                        continue;
                    if (!vendors.TryGetValue(shop.RowId, out var v))
                        continue; // no NPC opens it: an old shop left in the data
                    if (d.Offers.Any(o => o.ItemId == r.Item.RowId))
                        continue;
                    d.Offers.Add(new Offer(r.Item.RowId, (int)costs[0].CurrencyCost, shop.RowId, shop.Name.ToString(), v.Name, v.Place));
                    poeticsItems.Add(r.Item.RowId);
                }
            }
        }
        if (d.Offers.Count == 0)
            d.Problems.Add("SpecialShop: no Poetics gear sold by any NPC");

        foreach (var r in sheets.Sheet<Recipe>())
            if (r.ItemResult.RowId != 0)
                d.Crafted.Add(r.ItemResult.RowId);

        // Gear: Poetics pieces first, then anything that could stand in for one.
        var jobCats = sheets.Raw("ClassJobCategory");
        var maskCache = new Dictionary<uint, ulong>();
        ulong Mask(uint cat)
        {
            if (maskCache.TryGetValue(cat, out var m))
                return m;
            m = 0;
            if (jobCats.TryGetRow(cat, out var row))
                foreach (var j in d.Jobs)
                    if (row.ReadColumn((int)j.Id + 1) is bool b && b)
                        m |= 1UL << (int)j.Id;
            return maskCache[cat] = m;
        }

        var tanks = d.Jobs.Where(j => j.Tank).Aggregate(0UL, (m, j) => m | 1UL << (int)j.Id);
        var strOthers = d.Jobs.Where(j => !j.Tank && j.Primary == Stat.Str).Aggregate(0UL, (m, j) => m | 1UL << (int)j.Id);

        GearItem? Make(in Item it)
        {
            if (SlotOf(it.EquipSlotCategory.RowId) is not { } slot)
                return null;
            int str = 0, dex = 0, intl = 0, mnd = 0;
            var ten = false;
            for (var i = 0; i < it.BaseParam.Count; i++)
            {
                var p = (int)it.BaseParam[i].RowId;
                var v = it.BaseParamValue[i];
                switch (p)
                {
                    case 1: str += v; break;
                    case 2: dex += v; break;
                    case 4: intl += v; break;
                    case 5: mnd += v; break;
                    case Tenacity: ten |= v > 0; break;
                }
            }
            var mask = Mask(it.ClassJobCategory.RowId);
            // Accessories every job can wear (before Stormblood): tank ones have Tenacity or list Vitality first.
            var tankStats = (mask & tanks) != 0 && ((mask & strOthers) == 0 || ten || it.BaseParam[0].RowId == 3);
            var best = new[] { (Stat.Str, str), (Stat.Dex, dex), (Stat.Int, intl), (Stat.Mnd, mnd) }.OrderByDescending(x => x.Item2).First();
            return new GearItem(it.RowId, it.Name.ToString(), slot, it.LevelEquip, (int)it.LevelItem.RowId, mask,
                best.Item2 > 0 ? best.Item1 : Stat.None, tankStats, it.IsUnique);
        }

        foreach (var id in poeticsItems)
            if (Make(items.GetRow(id)) is { } g)
                d.Items[id] = g;

        // Lowest Poetics item level per band: anything below it can't stand in for a Poetics piece. Gear with an equip
        // level inside the band counts too: a job partway through the band can wear it.
        var floor = GearData.Bands.ToDictionary(b => b, b => d.OffersAt(b).Select(x => x.Item.ILvl).DefaultIfEmpty(int.MaxValue).Min());
        foreach (var it in items)
        {
            if (it.LevelEquip < 50 || d.Items.ContainsKey(it.RowId) || it.Name.IsEmpty)
                continue;
            var ok = GearData.Bands.Any(b => it.LevelEquip < b + 10 && it.LevelItem.RowId >= floor[b]);
            if (ok && Make(it) is { } g && g.Jobs != 0)
                d.Items[it.RowId] = g;
        }
        return d;
    }

    public static Slot? SlotOf(uint equipSlotCategory) => equipSlotCategory switch
    {
        1 or 13 or 14 => Slot.MainHand,
        2 => Slot.OffHand,
        3 => Slot.Head,
        4 or 15 or 16 or 19 or 20 or 21 or 22 or 23 => Slot.Body,
        5 => Slot.Hands,
        7 or 18 => Slot.Legs,
        8 => Slot.Feet,
        9 => Slot.Ears,
        10 => Slot.Neck,
        11 => Slot.Wrists,
        12 => Slot.Ring,
        _ => null,
    };

    private static void LoadJobs(ISheets sheets, GearData d)
    {
        foreach (var j in sheets.Sheet<ClassJob>())
        {
            // Jobs only (classes share their job's level); battle jobs are ClassJobCategory 30 (DoW) and 31 (DoM).
            if (j.JobIndex == 0 || j.ClassJobCategory.RowId is not (30 or 31))
                continue;
            d.Jobs.Add(new JobInfo(j.RowId, j.Abbreviation.ToString(), Title(j.Name.ToString()), j.Role, (Stat)j.PrimaryStat,
                j.ExpArrayIndex, j.StartingLevel, j.IsLimitedJob));
        }
        if (d.Jobs.Count < 21)
            d.Problems.Add($"ClassJob: only {d.Jobs.Count} combat jobs");
    }

    private sealed record Vendor(string Name, string Place);

    /// <summary>Which NPC opens each shop, following the indirections the game uses (CustomTalk, TopicSelect, PreHandler).</summary>
    private static Dictionary<uint, Vendor> FindVendors(ISheets sheets, HashSet<uint> wantedShops, List<string> problems)
    {
        var topic = sheets.Sheet<TopicSelect>();
        var pre = sheets.Sheet<PreHandler>();
        var talk = sheets.Sheet<CustomTalk>();
        var shops = new Dictionary<uint, List<uint>>(); // shop -> npc ids

        IEnumerable<uint> Expand(uint v, int depth)
        {
            if (depth > 4)
                yield break;
            switch (v >> 16)
            {
                case 0x1B: // SpecialShop
                    yield return v;
                    break;
                case 0x36 when pre.TryGetRow(v, out var p):
                    foreach (var x in Expand(p.Target.RowId, depth + 1))
                        yield return x;
                    break;
                case 0x32 when topic.TryGetRow(v, out var t):
                    foreach (var s in t.Shop)
                        foreach (var x in Expand(s.RowId, depth + 1))
                            yield return x;
                    break;
                case 0x0B when talk.TryGetRow(v, out var c):
                    foreach (var sc in c.Script)
                        if ((sc.ScriptArg >> 16) is 0x1B or 0x32 or 0x36)
                            foreach (var x in Expand(sc.ScriptArg, depth + 1))
                                yield return x;
                    break;
            }
        }

        foreach (var npc in sheets.Sheet<ENpcBase>())
            foreach (var data in npc.ENpcData)
                foreach (var shop in Expand(data.RowId, 0))
                {
                    if (!wantedShops.Contains(shop))
                        continue;
                    if (!shops.TryGetValue(shop, out var l))
                        shops[shop] = l = new List<uint>();
                    if (!l.Contains(npc.RowId))
                        l.Add(npc.RowId);
                }

        // NPC id -> where it stands.
        var wanted = shops.Values.SelectMany(x => x).ToHashSet();
        var places = new Dictionary<uint, string>();
        foreach (var lv in sheets.Sheet<Level>())
        {
            if (lv.Type != 8 || !wanted.Contains(lv.Object.RowId) || places.ContainsKey(lv.Object.RowId) || !lv.Map.IsValid)
                continue;
            var map = lv.Map.Value;
            var place = map.PlaceName.ValueNullable?.Name.ToString() ?? "";
            if (place.Length == 0)
                continue;
            places[lv.Object.RowId] = $"{place} ({Coord(lv.X, map.OffsetX, map.SizeFactor):0.0}, {Coord(lv.Z, map.OffsetY, map.SizeFactor):0.0})";
        }

        // Newer NPCs have no Level row: find them in the zones' event layouts instead.
        var missing = wanted.Where(n => !places.ContainsKey(n)).ToHashSet();
        var seen = new HashSet<string>();
        if (missing.Count > 0)
            foreach (var tt in sheets.Sheet<TerritoryType>())
            {
                var bg = tt.Bg.ToString();
                var cut = bg.IndexOf("/level/", StringComparison.Ordinal);
                if (cut < 0 || !tt.Map.IsValid)
                    continue;
                var path = "bg/" + bg[..(cut + 7)] + "planevent.lgb";
                if (!seen.Add(path))
                    continue;
                Lumina.Data.Files.LgbFile? lgb;
                try
                {
                    lgb = sheets.File<Lumina.Data.Files.LgbFile>(path);
                }
                catch (Exception e)
                {
                    problems.Add($"{path}: {e.GetType().Name}"); // one unreadable zone shouldn't cost the whole plan
                    continue;
                }
                if (lgb == null)
                    continue;
                foreach (var layer in lgb.Layers)
                    foreach (var o in layer.InstanceObjects)
                    {
                        if (o.AssetType != Lumina.Data.Parsing.Layer.LayerEntryType.EventNPC)
                            continue;
                        var id = ((Lumina.Data.Parsing.Layer.LayerCommon.ENPCInstanceObject)o.Object).ParentData.ParentData.BaseId;
                        if (!missing.Remove(id))
                            continue;
                        var map = tt.Map.Value;
                        var place = tt.PlaceName.ValueNullable?.Name.ToString() ?? "";
                        var t = o.Transform.Translation;
                        places[id] = $"{place} ({Coord(t.X, map.OffsetX, map.SizeFactor):0.0}, {Coord(t.Z, map.OffsetY, map.SizeFactor):0.0})";
                    }
                if (missing.Count == 0)
                    break;
            }

        var residents = sheets.Sheet<ENpcResident>();
        var result = new Dictionary<uint, Vendor>();
        foreach (var (shop, npcs) in shops)
        {
            // Prefer an NPC that stands somewhere (some shops are also attached to unplaced copies).
            var npc = npcs.FirstOrDefault(places.ContainsKey);
            if (npc == 0)
                continue;
            var name = residents.TryGetRow(npc, out var r) ? Title(r.Singular.ToString()) : $"NPC {npc}";
            result[shop] = new Vendor(name, places[npc]);
        }
        return result;
    }

    private static float Coord(float pos, short offset, ushort sizeFactor)
    {
        var c = sizeFactor / 100f;
        return 41f / c * ((pos + offset) * c + 1024f) / 2048f + 1f;
    }

    private static string Title(string s) =>
        string.Join(' ', s.Split(' ').Select(w => w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));
}
