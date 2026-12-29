using System;
using System.Collections.Generic;
using System.Linq;

namespace Astrolabe.Course;

/// <summary>What a step does when it is short of an ingredient (<see cref="Recovery"/>).</summary>
public enum WhenShort
{
    Default,    // as Options say
    MakeMore,   // get the rest in steps put before this one, then come back
    Wait,       // wait for more to turn up, then be skipped
}

/// <summary>
/// The rules of getting a step more of what it runs out of, on plain values: <see cref="Queue"/> reads the bank and
/// puts the steps in.
/// </summary>
static class Recovery
{
    /// <summary>One ingredient of a step (planner id): how many the rest of the step uses, and how many of them its
    /// next action needs in the bank to start.</summary>
    public readonly record struct Need(string Item, int Amount, int Start);

    /// <summary>
    /// Every ingredient the rest of a step uses, also those the bank has enough of, so a plan for the others doesn't
    /// use them up. Doubling and preservation count at their average. Empty when a goal is reached or none
    /// counts actions.
    /// </summary>
    /// <param name="goals">What is left of each item goal (the item's planner id) and Times goal (null). The one that
    /// takes least ends the step, so only that much is needed.</param>
    public static List<Need> Needs(PlanData.Rate rate, IEnumerable<(string? Item, double Left)> goals)
    {
        string? item = null;
        double left = 0, hours = double.PositiveInfinity;
        foreach (var (of, much) in goals)
        {
            double made = of == null ? 0 : rate.Out.Where(o => o.Item == of).Sum(o => o.PerHour);
            double? takes = of == null ? Queue.TimesHours(rate, much) : made > 0 ? much / made : null;
            if (takes is double h && h < hours) (item, left, hours) = (of, much, h);
        }
        if (left <= 0) return new();

        return rate.In.Select(i =>
        {
            double average = hours * i.PerHour;
            if (rate.Uses.FirstOrDefault(u => u.Item == i.Item) is not { Start: > 0 } use) return new Need(i.Item, Math.Max(1, RoundUp(average)), 1);
            // A batch counts by its bottles: the goal ends the step after any of them.
            double start = Math.Ceiling(use.Start / (double)rate.Batch), uses = use.PerAction / rate.Batch;
            double actions = item == null ? RoundUp(left * rate.Batch / rate.Done) : uses > 0 ? RoundUp(average / uses) : 1;
            int begin = (int)(start * Math.Min(rate.Batch, actions));
            // The first needs its whole recipe there (or the average, where one takes several tries), the others the
            // average.
            return new Need(i.Item, Math.Max(begin, RoundUp(Math.Max(start, uses) + (actions - 1) * uses)), begin);
        }).ToList();
    }

    /// <summary>
    /// Whether a step gets more when it is short: its own choice, else the option. Only steps with a set amount left,
    /// on an action of their own; one that may end by using something up is left to do so.
    /// </summary>
    public static bool On(Step s, bool option) =>
        !s.IsErrand && !s.IsBest && !s.IsSlayer && SetAmount(s.Goals.Select(g => g.Goal))
        && (s.WhenShort == WhenShort.Default ? option : s.WhenShort == WhenShort.MakeMore);

    /// <summary>These goals leave a set amount to do: items to make or times to do it, and none is about using
    /// something up.</summary>
    public static bool SetAmount(IEnumerable<Goal> goals)
    {
        var all = goals.ToList();
        return all.Any(g => g is Goal.BankCount or Goal.MoreItems or Goal.Times) && !all.Any(g => g is Goal.UntilStops or Goal.ItemLeft);
    }

    /// <summary>Two recoveries with no action of the step in between: more of them won't get it going. Not a time
    /// limit, as one recovery can take hours.</summary>
    public static bool GivenUp(int recoveries) => recoveries >= 2;

    /// <summary>An action of a skill was done: when it is the running step's, its recoveries count from none again.
    /// True when that changed the count.</summary>
    public static bool Performed(Step s, string entity)
    {
        if (s is not { Begun: true, Waiting: false, Recoveries: > 0 } || s.Action.Entity != entity) return false;
        s.Recoveries = 0;
        return true;
    }

    /// <summary>
    /// Why a plan can't be used for a recovery, or "": it takes only actions open now (no training, no unlocking), and
    /// is all or nothing.
    /// </summary>
    /// <param name="wanted">The ingredients (planner ids) the plan has to get.</param>
    public static string Refusal(IReadOnlyCollection<PlanLine> plan, IEnumerable<string> wanted)
    {
        foreach (PlanLine l in plan)
        {
            if (l.Problem.Length > 0) return $"{l.ItemName}: {l.Problem}";
            if (l.LevelNeeded > 0) return $"{l.ItemName}: needs level {l.LevelNeeded}";
            if (l.Unlock != null) return $"{l.ItemName}: what makes it isn't open for you yet";
            if (l.Action == null) return $"{l.ItemName}: no way to make it";
        }
        return wanted.All(w => plan.Any(l => l.Item == w)) ? "" : "no way to make it";
    }

    /// <summary>A plan's steps as the recovery of <paramref name="step"/>: in its group, and getting more themselves
    /// when it would.</summary>
    public static List<Step> MarkFor(Step step, List<Step> plan)
    {
        foreach (Step n in plan)
        {
            n.Recovers = true;
            n.WhenShort = step.WhenShort;
            n.Group = step.Group;
            n.GroupName = step.GroupName;
        }
        return plan;
    }

    /// <summary>The finished recovery steps to take off the list: the step they were for runs again, is over or gone.
    /// Left on, a looping queue would do them again.</summary>
    public static List<Step> Spent(IReadOnlyList<Step> steps)
    {
        var spent = new List<Step>();
        Step? step = null;   // the one that the recovery steps above it are for
        foreach (Step s in steps.Reverse())
        {
            if (!s.Recovers) step = s;
            else if (s.Done && step is null or { Done: true } or { Begun: true, Waiting: false }) spent.Insert(0, s);
        }
        return spent;
    }

    static int RoundUp(double amount) => (int)Math.Min(int.MaxValue, Math.Ceiling(amount - 1e-9));
}
