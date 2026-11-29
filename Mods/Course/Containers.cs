using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.DropTables;
using GamesByMalcs.Melvor2.Data.Items;

namespace Astrolabe.Course;

/// <summary>Chests, packs and clumps as a source for the planner: what each gives on average per open.</summary>
static class Containers
{
    static Dictionary<string, List<(Item Box, double Per)>>? s_by;
    static Game? s_for;

    /// <summary>What gives the item (short id) when opened, the most per open first.</summary>
    public static List<(Item Box, double Per)> For(Game game, string localItem)
    {
        if (s_for != game || s_by == null) { s_for = game; s_by = Build(game); }
        return s_by.TryGetValue(localItem, out var list) ? list : new();
    }

    /// <summary>Every item a container gives (short id) to its containers (short ids) and what each gives per open.</summary>
    public static IEnumerable<(string Item, string Box, double Per)> All(Game game)
    {
        if (s_for != game || s_by == null) { s_for = game; s_by = Build(game); }
        foreach (var (item, list) in s_by)
            foreach (var (box, per) in list) yield return (item, Catalog.Local(box.Id), per);
    }

    public static ActionRef Ref(Item box) =>
        new() { Entity = Starter.OpenEntity, Target = box.Id, Label = $"Open from bank: {box.DisplayName}" };

    static Dictionary<string, List<(Item Box, double Per)>> Build(Game game)
    {
        var by = new Dictionary<string, List<(Item Box, double Per)>>();
        try
        {
            foreach (Item box in game.Data.GetDataRegistryOutput<Item>().GetAllObjects())
            {
                if (!box.Capabilities.TryGet<OpenableCapability>(out OpenableCapability? cap) || cap == null) continue;
                var per = new Dictionary<string, double>();
                foreach (WeightedItemDrop d in cap.DropTable.Items)
                    if (d.Item != null)
                        per[Catalog.Local(d.Item.Id)] = per.GetValueOrDefault(Catalog.Local(d.Item.Id))
                                                        + cap.DropTable.GetItemChance(d) * (d.MinQuantity + d.MaxQuantity) / 2.0;
                foreach (ItemQuantity q in cap.AlwaysDrops)
                    if (q.Item != null) per[Catalog.Local(q.Item.Id)] = per.GetValueOrDefault(Catalog.Local(q.Item.Id)) + q.Quantity;
                foreach (var (item, p) in per)
                {
                    if (p <= 0) continue;
                    if (!by.TryGetValue(item, out var list)) by[item] = list = new();
                    list.Add((box, p));
                }
            }
        }
        catch { }
        foreach (var list in by.Values) list.Sort((a, b) => b.Per.CompareTo(a.Per));
        return by;
    }
}
