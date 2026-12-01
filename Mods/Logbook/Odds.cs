using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Data.Items;

namespace Astrolabe.Logbook;

/// <summary>
/// The game's own odds of each item from what an action is doing (a thieving target, a monster, a fishing spot, a tree):
/// drop tables times the chance of rolling them, plus items with their own chance. Read from the game's data once per
/// target, so "rare" means rare by the game's numbers and not by an early-session count.
/// </summary>
static class Odds
{
    /// <summary>Chance per action (0..1), and whether it comes from a table the game calls rare.</summary>
    public readonly record struct Odd(double P, bool RareTable);

    static readonly ConditionalWeakTable<object, Dictionary<string, Odd>> s_cache = new();
    static readonly Dictionary<string, string> s_names = new();

    /// <summary>An item's name, for any item <see cref="Of"/> has returned.</summary>
    public static string NameOf(string id) => s_names.TryGetValue(id, out string? n) ? n : id[(id.LastIndexOf(':') + 1)..];

    /// <summary>Item id to its odds per action of <paramref name="what"/> (empty when the game has no odds for it).</summary>
    public static Dictionary<string, Odd> Of(object what) => s_cache.GetValue(what, Build);

    static Dictionary<string, Odd> Build(object what)
    {
        var map = new Dictionary<string, Odd>();
        try { Walk(what, 1, false, map, 0); }
        catch { map.Clear(); }
        return map;
    }

    static void Add(Dictionary<string, Odd> map, Item? item, double p, bool rare)
    {
        if (item == null || !(p > 0)) return;
        s_names[item.Id] = item.DisplayName.Singular;
        map[item.Id] = map.TryGetValue(item.Id, out Odd o) ? new Odd(Math.Min(1, o.P + p), o.RareTable || rare) : new Odd(Math.Min(1, p), rare);
    }

    // What an action costs or needs is not what it gives.
    static bool Skip(string name) =>
        name.Contains("Cost") || name.Contains("Input") || name.Contains("Requirement") || name.Contains("Ingredient")
        || name.Contains("Bonus") || name.Contains("Modifier") || name.Contains("Placeholder");

    static void Walk(object o, double mult, bool rare, Dictionary<string, Odd> map, int depth)
    {
        if (depth > 3) return;
        Type t = o.GetType();
        foreach (PropertyInfo pi in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (pi.GetIndexParameters().Length > 0 || Skip(pi.Name)) continue;
            object? v;
            try { v = pi.GetValue(o); }
            catch { continue; }
            if (v == null || v is string || v is Item) continue;
            bool r = rare || pi.Name.Contains("Rare");

            if (WeightedItems(v) is { } table)
            {
                // A weighted table rolls only as often as its own chance: Base<Name>LootChance on thieving targets,
                // FishChance for a fishing spot's catch, Chance on a monster's table. A table with no known roll chance
                // (a heist's completion table) is left out rather than guessed.
                double? roll = RollChance(o, pi.Name);
                if (roll == null) continue;
                foreach (var (item, share) in table) Add(map, item, mult * roll.Value * share, r);
                continue;
            }
            if (v is IEnumerable list)
            {
                foreach (object? x in list)
                {
                    if (x == null) continue;
                    double? chance = Number(x, "Chance");
                    if (x is ItemQuantity or ItemQuantityRange)
                        Add(map, (x as ItemQuantity)?.Item ?? (x as ItemQuantityRange)?.Item, mult * (chance ?? 1), r);
                    else if (chance != null && x.GetType().GetProperty("Table")?.GetValue(x) is { } inner && WeightedItems(inner) is { } tbl)
                        foreach (var (item, share) in tbl) Add(map, item, mult * chance.Value * share, r);
                }
                continue;
            }
            // Nested data that belongs to this action (a monster's drops), not other game objects it points at.
            if (v is not NamespacedObject && v.GetType().Namespace?.StartsWith("GamesByMalcs") == true && v.GetType().IsClass)
                Walk(v, mult, r, map, depth + 1);
        }
    }

    /// <summary>The items of a weighted table and each one's share of a roll, or null when it isn't one.</summary>
    static List<(Item Item, double Share)>? WeightedItems(object v)
    {
        Type? iface = v.GetType().GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition().Name.StartsWith("IReadOnlyWeightedTable"));
        if (iface == null) return null;
        MethodInfo? chance = iface.GetMethod("GetItemChance");
        if (chance == null || iface.GetProperty("Items")?.GetValue(v) is not IEnumerable items) return null;
        var list = new List<(Item, double)>();
        foreach (object? x in items)
            if (x?.GetType().GetProperty("Item")?.GetValue(x) is Item item && chance.Invoke(v, new[] { x }) is double share)
                list.Add((item, share));
        return list;
    }

    static double? RollChance(object owner, string table)
    {
        string stem = table.Replace("DropTable", "");
        return Number(owner, $"Base{stem}LootChance")
               ?? (table == "RandomProducts" ? Number(owner, "FishChance") : null)
               ?? (table == "Table" ? Number(owner, "Chance") : null);
    }

    static double? Number(object o, string name) =>
        o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(o) is double d ? d : null;
}
