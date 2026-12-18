using System.Collections.Generic;

namespace TomeMammet;

/// <summary>
/// Turns Allagan Tools' <c>AllaganTools.GetCharacterItems</c> answer into owned pieces. Each item comes as a
/// ulong[] (InventoryItem.ToNumeric): [2] = item id, [3] = quantity, [21] = InventoryCategory.
/// No game or Dalamud types here, so the tests can feed it made-up answers.
/// </summary>
public static class AllaganItems
{
    // CriticalCommonLib InventoryCategory values.
    public const ulong SaddleBags = 2, PremiumSaddleBags = 3, RetainerBags = 4, RetainerEquipped = 7, RetainerMarket = 9;

    public static IEnumerable<Owned> Retainer(IEnumerable<ulong[]> items, string name, IReadOnlyDictionary<uint, GearItem> relevant)
    {
        foreach (var it in items)
        {
            if (it.Length < 22 || it[2] == 0 || !relevant.ContainsKey((uint)it[2]))
                continue;
            var where = it[21] switch
            {
                RetainerBags => $"retainer {name}",
                RetainerEquipped => $"retainer {name} (wearing it)",
                RetainerMarket => $"retainer {name} (on the market board)",
                _ => null,
            };
            if (where == null)
                continue;
            for (ulong k = 0; k < (it[3] == 0 ? 1 : it[3]); k++)
                yield return new Owned((uint)it[2], Location.Retainer, where);
        }
    }

    public static IEnumerable<Owned> Saddlebag(IEnumerable<ulong[]> items, IReadOnlyDictionary<uint, GearItem> relevant)
    {
        foreach (var it in items)
        {
            if (it.Length < 22 || it[2] == 0 || !relevant.ContainsKey((uint)it[2]) || it[21] is not (SaddleBags or PremiumSaddleBags))
                continue;
            for (ulong k = 0; k < (it[3] == 0 ? 1 : it[3]); k++)
                yield return new Owned((uint)it[2], Location.Saddlebag, it[21] == PremiumSaddleBags ? "premium saddlebag" : "saddlebag");
        }
    }
}
