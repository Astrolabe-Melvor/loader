using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using Godot;
using Astrolabe.UI;

namespace Astrolabe.Course;

/// <summary>
/// Answers Spyglass's tooltip: for the ways to get an item, which you can do now (and what the rest need), and about
/// how many an hour each gives. Asked with Messages.Publish("course.sources", (item, keys, reply)); keys are the
/// sources' local ids (a recipe, a fishing spot, a monster, a thieving target).
/// </summary>
static class SourceInfo
{
    static readonly Dictionary<string, (double At, Dictionary<string, (bool, string, double)> Info)> s_cache = new();

    /// <summary>
    /// The skill that gets an item fastest by the planner's rates, and about how many an hour; null when no skill does
    /// (or the rates aren't loaded yet). <paramref name="item"/> is a local or full item id.
    /// </summary>
    public static (string Skill, double PerHour)? Maker(string item)
    {
        if (PlanData.Loaded is not PlanData d) return null;
        string local = Catalog.Local(item);
        (string Skill, double PerHour)? best = null;
        foreach (var r in d.Rates)
        {
            double o = r.Out.Where(x => Catalog.Local(x.Item) == local).Sum(x => x.PerHour);
            if (o > 0 && (best == null || o > best.Value.PerHour)) best = (r.Skill, o);
        }
        return best;
    }

    public static Dictionary<string, (bool Open, string Needs, double PerHour)> For(string item, string[] keys)
    {
        var result = new Dictionary<string, (bool, string, double)>();
        Game? game = KitGame.Current;
        if (game == null || keys.Length == 0) return result;
        double now = Time.GetTicksMsec() / 1000.0;
        string ck = item + "|" + string.Join(",", keys);
        if (s_cache.TryGetValue(ck, out var hit) && now - hit.At < 10) return hit.Info;   // levels change slowly
        if (s_cache.Count > 300) s_cache.Clear();

        var wanted = keys.ToHashSet();
        foreach (SkillChoice s in Catalog.Skills(game))
            foreach (ActionChoice a in s.Actions)
            {
                string k = Catalog.Local(a.Ref.Target);
                if (!wanted.Contains(k)) continue;
                if (result.TryGetValue(k, out var had) && had.Item1) continue;   // a monster in several areas: open in one is enough
                string shut = Catalog.Shut(game, a.Ref);
                result[k] = (shut.Length == 0, shut.StartsWith("needs ") ? shut[6..] : shut, 0);
            }
        if (PlanData.Loaded is PlanData d)
            foreach (var r in d.Rates)
            {
                double o = r.Out.Where(x => Catalog.Local(x.Item) == item).Sum(x => x.PerHour);
                if (o <= 0) continue;
                foreach (string part in r.Id.Split(':').Select(Catalog.Local))
                    if (wanted.Contains(part))
                    {
                        var cur = result.TryGetValue(part, out var c) ? c : (true, "", 0.0);
                        result[part] = (cur.Item1, cur.Item2, Math.Max(cur.Item3, o));
                    }
            }
        s_cache[ck] = (now, result);
        return result;
    }
}
