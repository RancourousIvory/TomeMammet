using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace TomeMammet;

/// <summary>
/// The gear you own. Equipped, armoury chest and bags are read from the game every time. Saddlebags and retainers
/// come from Allagan Tools when it's installed (it remembers them); without it, from what this plugin saw the last
/// time they were open. Glamour dresser and armoire are never read: pieces there can't be equipped.
/// </summary>
public sealed unsafe class Ownership
{
    public static readonly InventoryType[] ArmouryTypes =
    [
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
    ];

    private static readonly InventoryType[] BagTypes = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];
    private static readonly InventoryType[] SaddleTypes = [InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];
    private static readonly InventoryType[] RetainerTypes =
    [
        InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3, InventoryType.RetainerPage4,
        InventoryType.RetainerPage5, InventoryType.RetainerPage6, InventoryType.RetainerPage7, InventoryType.RetainerEquippedItems,
    ];

    private readonly GearData data;
    private readonly Configuration config;

    /// <summary>Saddlebag and retainer pieces from the last Allagan Tools pass (item id → where).</summary>
    private List<Owned> fromAllagan = new();

    public string AllaganStatus { get; private set; } = "not asked yet";
    public DateTime? AllaganDoneUtc { get; private set; }
    public DateTime LastAskUtc { get; private set; } = DateTime.MinValue;

    public Ownership(GearData data, Configuration config)
    {
        this.data = data;
        this.config = config;
    }

    /// <summary>Everything owned that could matter for the plan.</summary>
    public List<Owned> Read(CharacterData mem)
    {
        var list = new List<Owned>();
        Scan([InventoryType.EquippedItems], Location.Equipped, "equipped", list);
        Scan(ArmouryTypes, Location.Armoury, "armoury chest", list);
        Scan(BagTypes, Location.Bags, "bags", list);

        // Saddlebag: live when open, remembered otherwise.
        var saddle = new List<Owned>();
        if (Scan(SaddleTypes, Location.Saddlebag, "saddlebag", saddle))
        {
            var ids = saddle.Select(o => o.ItemId).OrderBy(x => x).ToList();
            if (!ids.SequenceEqual(mem.Saddlebag))
            {
                mem.Saddlebag = ids;
                mem.SaddlebagSeenUtc = DateTime.UtcNow;
                config.Save();
            }
        }
        RememberRetainer(mem);

        var useAt = config.UseAllaganTools && AllaganDoneUtc != null;
        if (useAt)
            list.AddRange(fromAllagan);
        else
        {
            list.AddRange(mem.Saddlebag.Select(id => new Owned(id, Location.Saddlebag, "saddlebag")));
            foreach (var (rid, ids) in mem.Retainers)
            {
                var name = config.RetainerNames.GetValueOrDefault(rid, "a retainer");
                list.AddRange(ids.Select(id => new Owned(id, Location.Retainer, "retainer " + name)));
            }
        }
        return list;
    }

    /// <summary>Free and total slots per armoury chest page.</summary>
    public static Dictionary<Slot, (int Free, int Size)> ArmouryFree()
    {
        var result = new Dictionary<Slot, (int, int)>();
        var inv = InventoryManager.Instance();
        if (inv == null)
            return result;
        foreach (var t in ArmouryTypes)
        {
            var c = inv->GetInventoryContainer(t);
            if (c == null || !c->IsLoaded)
                continue;
            var free = 0;
            for (var i = 0; i < c->Size; i++)
                if (c->GetInventorySlot(i)->ItemId == 0)
                    free++;
            result[SlotOf(t)] = (free, (int)c->Size);
        }
        return result;
    }

    public static int Poetics(uint itemId)
    {
        var inv = InventoryManager.Instance();
        return inv == null ? 0 : inv->GetInventoryItemCount(itemId);
    }

    private static Slot SlotOf(InventoryType t) => t switch
    {
        InventoryType.ArmoryMainHand => Slot.MainHand,
        InventoryType.ArmoryOffHand => Slot.OffHand,
        InventoryType.ArmoryHead => Slot.Head,
        InventoryType.ArmoryBody => Slot.Body,
        InventoryType.ArmoryHands => Slot.Hands,
        InventoryType.ArmoryLegs => Slot.Legs,
        InventoryType.ArmoryFeets => Slot.Feet,
        InventoryType.ArmoryEar => Slot.Ears,
        InventoryType.ArmoryNeck => Slot.Neck,
        InventoryType.ArmoryWrist => Slot.Wrists,
        _ => Slot.Ring,
    };

    /// <summary>Adds the relevant gear in these containers; false if none of them is loaded.</summary>
    private bool Scan(InventoryType[] types, Location loc, string where, List<Owned> into)
    {
        var inv = InventoryManager.Instance();
        if (inv == null)
            return false;
        var any = false;
        foreach (var t in types)
        {
            var c = inv->GetInventoryContainer(t);
            if (c == null || !c->IsLoaded)
                continue;
            any = true;
            for (var i = 0; i < c->Size; i++)
            {
                var id = c->GetInventorySlot(i)->ItemId;
                if (id != 0 && data.Items.ContainsKey(id))
                    into.Add(new Owned(id, loc, where));
            }
        }
        return any;
    }

    /// <summary>While a retainer's inventory is open, remember its gear and name.</summary>
    private void RememberRetainer(CharacterData mem)
    {
        var rm = RetainerManager.Instance();
        if (rm == null)
            return;
        var changed = false;
        foreach (ref var r in rm->Retainers)
            if (r.RetainerId != 0 && r.NameString.Length > 0 && config.RetainerNames.GetValueOrDefault(r.RetainerId) != r.NameString)
            {
                config.RetainerNames[r.RetainerId] = r.NameString;
                changed = true;
            }
        var active = rm->LastSelectedRetainerId;
        var list = new List<Owned>();
        if (active != 0 && Scan(RetainerTypes, Location.Retainer, "", list))
        {
            var ids = list.Select(o => o.ItemId).OrderBy(x => x).ToList();
            if (!mem.Retainers.TryGetValue(active, out var old) || !old.SequenceEqual(ids))
            {
                mem.Retainers[active] = ids;
                changed = true;
            }
        }
        if (changed)
            config.Save();
    }

    /// <summary>
    /// Ask Allagan Tools for your saddlebags and every retainer: one call per retainer (GetCharacterItems), which
    /// covers retainer bags, what retainers are wearing and what they have on the market board. Older Allagan
    /// Tools without that call: falls back to counting each relevant item (bags and equipped categories).
    /// Returns true when it got an answer.
    /// </summary>
    public bool AskAllagan()
    {
        LastAskUtc = DateTime.UtcNow;
        if (!config.UseAllaganTools)
            return false;
        var pi = Plugin.PluginInterface;
        try
        {
            if (!pi.GetIpcSubscriber<bool>("AllaganTools.IsInitialized").InvokeFunc())
            {
                SetStatus("Allagan Tools isn't ready yet: retrying");
                return false;
            }
        }
        catch (Exception e)
        {
            SetStatus($"Allagan Tools isn't installed or enabled ({e.GetType().Name}): saddlebag and retainers are as last seen open");
            return false;
        }

        var me = Plugin.PlayerState.ContentId;
        HashSet<ulong> retainerIds;
        try
        {
            retainerIds = pi.GetIpcSubscriber<bool, HashSet<ulong>>("AllaganTools.GetCharactersOwnedByActive").InvokeFunc(false);
        }
        catch (Exception e)
        {
            SetStatus($"Allagan Tools didn't list your retainers ({e.GetType().Name}): saddlebag and retainers are as last seen open");
            return false;
        }

        var found = new List<Owned>();
        var how = "";
        try
        {
            var items = pi.GetIpcSubscriber<ulong, HashSet<ulong[]>>("AllaganTools.GetCharacterItems");
            found.AddRange(AllaganItems.Saddlebag(items.InvokeFunc(me), data.Items));
            foreach (var rid in retainerIds)
                found.AddRange(AllaganItems.Retainer(items.InvokeFunc(rid), config.RetainerNames.GetValueOrDefault(rid, "#" + (rid % 10000)), data.Items));
            how = "per retainer";
        }
        catch (Exception e)
        {
            Plugin.Log.Information($"Tome Mammet: AllaganTools.GetCharacterItems failed ({e.GetType().Name}); counting item by item");
            found.Clear();
            try
            {
                var counts = pi.GetIpcSubscriber<uint, bool, uint[], bool, Dictionary<ulong, uint>>("AllaganTools.GetItemCountsByCharacter");
                uint[] saddle = [(uint)AllaganItems.SaddleBags, (uint)AllaganItems.PremiumSaddleBags];
                uint[] retainer = [(uint)AllaganItems.RetainerBags, (uint)AllaganItems.RetainerEquipped, (uint)AllaganItems.RetainerMarket];
                foreach (var id in data.Items.Keys)
                {
                    foreach (var (who, n) in counts.InvokeFunc(id, true, saddle, false))
                        if (who == me)
                            for (var k = 0; k < n; k++)
                                found.Add(new Owned(id, Location.Saddlebag, "saddlebag"));
                    foreach (var (who, n) in counts.InvokeFunc(id, true, retainer, false))
                        if (retainerIds.Contains(who))
                            for (var k = 0; k < n; k++)
                                found.Add(new Owned(id, Location.Retainer, "retainer " + config.RetainerNames.GetValueOrDefault(who, "#" + (who % 10000))));
                }
                how = "item by item";
            }
            catch (Exception e2)
            {
                SetStatus($"Allagan Tools didn't answer ({e2.GetType().Name}): saddlebag and retainers are as last seen open");
                return false;
            }
        }

        fromAllagan = found;
        AllaganDoneUtc = DateTime.UtcNow;
        SetStatus($"Allagan Tools ({how}): {retainerIds.Count} retainers, {found.Count(o => o.Location == Location.Retainer)} relevant retainer pieces, {found.Count(o => o.Location == Location.Saddlebag)} saddlebag pieces");
        return true;
    }

    private void SetStatus(string status)
    {
        if (status != AllaganStatus)
            Plugin.Log.Information($"Tome Mammet: {status}");
        AllaganStatus = status;
    }
}
