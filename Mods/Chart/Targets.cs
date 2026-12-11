using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Components.SlayerTasks;
using GamesByMalcs.Melvor2.Entities.Combat;

namespace Astrolabe.Chart;

/// <summary>Every fight in the game, read from the running game: each enemy of each area, and each dungeon.</summary>
static class Targets
{
    public static CombatEntity? Combat(Game game) => game.Entities.GetAllObjects().OfType<CombatEntity>().FirstOrDefault();

    /// <summary>
    /// Areas in the game's own order. Hidden ones (whose display requirements are not met) are left out unless
    /// <paramref name="spoilers"/>; locked ones are kept and marked, since a simulation of them is a fair question.
    /// </summary>
    public static List<Target> All(Game game, bool spoilers)
    {
        var list = new List<Target>();
        CombatEntity? combat = Combat(game);
        if (combat == null) return list;
        SlayerTasksComponent? tasks = combat.SlayerTasks;
        int order = 0;
        var slayer = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (tasks != null)
                foreach (var m in tasks.ActiveMasters.Values)
                    foreach (CombatArea a in m.Data.Areas)
                        foreach (Enemy e in a.Enemies) slayer.Add(a.Id + "/" + e.Id);
        }
        catch { }
        foreach (var (area, _) in combat.Areas.ActiveAreas)
        {
            bool shown = spoilers || Met(area.DisplayRequirements);
            if (!shown) continue;
            bool locked = !Met(area.UnlockRequirements);
            string group = area.Category.DisplayName.ToString();
            if (area is Dungeon d)
                list.Add(new Target(TargetKind.Dungeon, d.Id, "", d.DisplayName.ToString(), group, order++, locked));
            else if (area is CombatArea ca)
                foreach (Enemy e in ca.Enemies)
                {
                    if (!spoilers && e.DisplayRequirements != null && !Met(e.DisplayRequirements)) continue;
                    bool task = false;
                    try { task = tasks?.HasTaskForEnemy(e) == true; } catch { }
                    list.Add(new Target(TargetKind.Enemy, ca.Id, e.Id, e.DisplayName.ToString(), $"{group}: {ca.DisplayName}", order++, locked || !Met(e.Requirements)) { Task = task, Slayer = slayer.Contains(ca.Id + "/" + e.Id) });
                }
        }
        return list;
    }

    static bool Met(GamesByMalcs.Melvor2.Conditions.ConditionGroup? g)
    {
        if (g == null) return true;
        try { return g.AreMet; } catch { return true; }
    }

    /// <summary>What the character is fighting now, or null.</summary>
    public static Target? Current(Game game, List<Target> all)
    {
        CombatEntity? combat = Combat(game);
        if (combat?.Areas.CurrentArea is not { } cur) return null;
        if (cur.Area is Dungeon) return all.FirstOrDefault(t => t.Kind == TargetKind.Dungeon && t.Area == cur.Area.Id);
        string enemy = combat.Areas.SelectedEnemy?.Id ?? "";
        return all.FirstOrDefault(t => t.Kind == TargetKind.Enemy && t.Area == cur.Area.Id && t.Enemy == enemy);
    }
}
