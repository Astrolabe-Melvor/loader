using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.Toolbelt.Conditions;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Astrology;
using GamesByMalcs.Melvor2.Entities.Astrology.Statistics;

namespace Astrolabe.Course;

/// <summary>
/// What it takes to open an action you can't do yet, as queue steps: "train to level N" for levels, and for places
/// found through Astrology, the constellation's own requirements plus "study it until you observe it". Used by the
/// planner and by Add a step, so a locked step never goes in the queue without what opens it.
/// </summary>
static class Opener
{
    static string Local(string id) => Catalog.Local(id);

    /// <summary>A group's conditions in their "or" runs: a condition with IsOr joins the run before it; a run is met
    /// when any one of its conditions is.</summary>
    public static List<List<Condition>> Runs(ConditionGroup g)
    {
        var runs = new List<List<Condition>>();
        foreach (Condition c in g.Conditions)
            if (c.IsOr && runs.Count > 0) runs[^1].Add(c); else runs.Add(new List<Condition> { c });
        return runs;
    }

    static int Level(Game game, string skillLocal)
    {
        foreach (GameEntity e in game.Entities.GetAllObjects())
            if (Local(e.Id) == skillLocal)
                return e.Components.Values.OfType<ExperienceComponent>().FirstOrDefault()?.Level ?? 1;
        return 1;
    }

    static string SkillOf(LevelCondition lc) => Local(lc.Component.Entity.Id);

    /// <summary>A "train this skill the fastest way until level N" step.</summary>
    public static Step? Train(Game game, string skillName, int level)
    {
        SkillChoice? skill = Catalog.Skills(game).FirstOrDefault(s => Local(s.Id) == skillName || s.Name == skillName);
        if (skill == null) return null;
        GameEntity? leveled = game.LeveledEntities.OfType<GameEntity>().FirstOrDefault(e => e.Id == skill.Id);
        return new Step
        {
            Action = new ActionRef { Entity = skill.Id, Target = Starter.BestTarget, Label = $"Train {skill.Name}" },
            Goal = Goal.Level, Amount = level, Skill = leveled?.Id ?? skill.Id, SkillName = skill.Name,
        };
    }

    /// <summary>
    /// The steps that open the action, or null when something in the way can't be planned (a quest, a toolbelt item
    /// you don't have). An empty list: it's open already.
    /// </summary>
    public static List<Step>? Steps(Game game, ActionRef opens, int depth = 0)
    {
        if (depth > 2) return null;
        var steps = new List<Step>();
        try
        {
            foreach (ConditionGroup g in Catalog.Groups(game, opens))
                foreach (List<Condition> run in Runs(g))
                {
                    if (run.Any(c => c.IsMet)) continue;
                    List<Step>? way = null;
                    foreach (Condition c in run.OrderBy(x => Gap(game, x)))
                        if (Opening(game, c, opens, depth) is { } w) { way = w; break; }
                    if (way == null) return null;
                    steps.AddRange(way);
                }
        }
        catch { return null; }
        return Merge(steps);
    }

    // One training step per skill (the highest level wanted, where it first came), one step per observation.
    static List<Step> Merge(List<Step> steps)
    {
        var result = new List<Step>();
        foreach (Step s in steps)
        {
            Step? same = result.FirstOrDefault(x => x.Goal == s.Goal && (s.Goal == Goal.Level ? x.Skill == s.Skill : x.Item == s.Item));
            if (same == null) result.Add(s);
            else same.Amount = Math.Max(same.Amount, s.Amount);
        }
        return result;
    }

    // How far off a condition is, so an "or" picks the nearest: levels by levels to go, anything else after them.
    static int Gap(Game game, Condition c) => c is LevelCondition lc ? Math.Max(0, lc.Level - Level(game, SkillOf(lc))) : 1000;

    static List<Step>? Opening(Game game, Condition c, ActionRef opens, int depth)
    {
        switch (c)
        {
            case LevelCondition lc:
                return Train(game, SkillOf(lc), lc.Level) is { } train ? new List<Step> { train } : null;
            case ToolbeltItemEquippedCondition t:
                return Queue.BankCount(game, t.Item.Id) > 0 ? new List<Step>() : null;
            case AstrologyEventStatisticCondition ae when ae.Statistic.Id.Contains("Observed"):
                {
                    ActionChoice? con = Catalog.Skills(game).SelectMany(s => s.Actions)
                        .FirstOrDefault(x => x.Key is AstrologyConstellation ac && Shows(ac, ae.Event.Id));
                    if (con == null) return null;
                    List<Step>? first = Steps(game, con.Ref, depth + 1);
                    if (first == null) return null;
                    first.Add(new Step
                    {
                        Action = con.Ref, Goal = Goal.Observed, Amount = Math.Max(1, (int)Math.Ceiling(ae.Value)),
                        Item = ae.Event.Id, ItemName = ae.Event.DisplayName.GetPluralText(1), Opens = opens,
                    });
                    return first;
                }
            default:
                return null;
        }
    }

    /// <summary>The constellation can show this observation while you study it (directly or from one of its tables).</summary>
    static bool Shows(AstrologyConstellation c, string eventId) =>
        c.Events.Any(e => e.Id == eventId || (e is AstrologyTableEvent t && t.Events.Items.Any(w => w.Event.Id == eventId)));

    /// <summary>
    /// What still shuts the action once the given steps have run (they come before it in the queue): "" when they
    /// cover every lock (a training step to the level, a study step for the observation), else the game's words for
    /// what is left.
    /// </summary>
    public static string Uncovered(Game game, ActionRef r, IEnumerable<Step> before)
    {
        var earlier = before.ToList();
        var left = new List<string>();
        try
        {
            foreach (ConditionGroup g in Catalog.Groups(game, r))
                foreach (List<Condition> run in Runs(g))
                {
                    if (run.Any(c => c.IsMet || Covered(game, c, earlier))) continue;
                    string d = string.Join(" or ", run.Select(Catalog.Describe).Where(x => x.Length > 0));
                    if (d.Length > 0 && !left.Contains(d)) left.Add(d);
                }
        }
        catch (Exception e) { return "could not check its requirements (" + e.Message + ")"; }
        return string.Join(", ", left);
    }

    static bool Covered(Game game, Condition c, List<Step> earlier) => c switch
    {
        LevelCondition lc => earlier.Any(s => s.Goal == Goal.Level && Local(s.Skill) == SkillOf(lc) && s.Amount >= lc.Level),
        AstrologyEventStatisticCondition ae => earlier.Any(s => s.Goal == Goal.Observed && s.Item == ae.Event.Id),
        ToolbeltItemEquippedCondition t => Queue.BankCount(game, t.Item.Id) > 0,
        _ => false,
    };
}
