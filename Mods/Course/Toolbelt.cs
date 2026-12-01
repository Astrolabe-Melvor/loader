using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Components.Toolbelt.Conditions;
using GamesByMalcs.Melvor2.Components.ToolbeltEquipping;
using GamesByMalcs.Melvor2.Conditions;

namespace Astrolabe.Course;

/// <summary>
/// Some actions need an item in a skill's toolbelt (Warped Cacti needs a Filtered Vial in the Woodcutting toolbelt).
/// Before a step starts, anything like that which is in the bank is put into the toolbelt, as the game's own equip
/// button does.
/// </summary>
static class Toolbelt
{
    public sealed record Need(ToolbeltItemEquippedCondition Condition, string Skill, long Have);

    // The same requirement groups the lock check uses: the action, its recipe, and its place. The Mage Tower itself
    // needs the Fire Wizard Hat and Robes in the Thieving toolbelt, not its targets; looking only at the target missed it.
    static IEnumerable<ConditionGroup> Groups(Game game, ActionRef r) => Catalog.Groups(game, r);

    /// <summary>Toolbelt items the action needs, met or not.</summary>
    public static List<ToolbeltItemEquippedCondition> Needs(Game game, ActionRef r)
    {
        var list = new List<ToolbeltItemEquippedCondition>();
        try
        {
            foreach (ConditionGroup g in Groups(game, r))
                foreach (Condition c in g.Conditions)
                    if (c is ToolbeltItemEquippedCondition t && list.All(n => n.Item != t.Item)) list.Add(t);
        }
        catch { }
        return list;
    }

    /// <summary>
    /// The action needs a toolbelt item that gets used up (a sightings log for meteorite ore and the like), which
    /// comes from the bank whether or not it is in place now.
    /// </summary>
    public static bool UsesConsumable(Game game, ActionRef r)
    {
        return Needs(game, r).Any(t => Belts.IsConsumable(t.Item));
    }

    /// <summary>True when every unmet requirement of the action (its place's included) is a toolbelt item.</summary>
    public static bool OnlyBelt(object key)
    {
        if (Catalog.QuestOnly(key)) return false;
        try { return !Catalog.Groups(new[] { key }).Any(g => g.Conditions.Any(c => !c.IsMet && c is not ToolbeltItemEquippedCondition)); }
        catch { return false; }
    }

    /// <summary>
    /// Open now, or locked only by toolbelt items the bank has (Meteorite Ore with sightings logs in the bank): the step
    /// puts them in place before it starts the action.
    /// </summary>
    public static bool Usable(Game game, ActionChoice a)
    {
        if (!a.LockedNow) return true;
        if (a.Key == null || !OnlyBelt(a.Key)) return false;
        List<Need> m = Missing(game, a.Ref);
        return m.Count > 0 && m.All(n => n.Have > 0);
    }

    /// <summary>Toolbelt items the action needs that are not in place yet.</summary>
    public static List<Need> Missing(Game game, ActionRef r)
    {
        var list = new List<Need>();
        foreach (ToolbeltItemEquippedCondition t in Needs(game, r))
            if (!t.IsMet) list.Add(new Need(t, t.Component.Entity.DisplayName.ToString(), Queue.BankCount(game, t.Item.Id)));
        return list;
    }

    /// <summary>Puts what the action needs into the toolbelt. Returns what happened, or "" when nothing was needed.</summary>
    public static string Prepare(Game game, ActionRef r)
    {
        var said = new List<string>();
        foreach (Need n in Missing(game, r))
        {
            ToolbeltItemEquippedCondition t = n.Condition;
            string what = $"{t.Item.DisplayName} in the {n.Skill} toolbelt";
            if (n.Have <= 0) { said.Add($"needs {what}, and there is none in the bank"); continue; }
            ToolbeltComponent tb = t.Component;
            if (tb.Entity is not IToolbeltEntity owner) continue;
            ToolbeltSlot? slot = tb.GetAvailableSlotsForItem(t.Item).FirstOrDefault()?.Slot;
            if (slot == null) { said.Add($"needs {what}, but no toolbelt slot can hold it"); continue; }
            owner.ToolbeltEquipping.EquipItem(t.Item, (int)System.Math.Min(int.MaxValue, n.Have), slot);
            said.Add(t.IsMet ? $"put {what}" : $"could not put {what}");
        }
        return string.Join(", ", said);
    }
}
