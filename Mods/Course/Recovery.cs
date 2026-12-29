using System;
using System.Collections.Generic;
using System.Linq;

namespace Astrolabe.Course;

/// <summary>
/// The rules of getting a step more of what it runs out of, on plain values: <see cref="Queue"/> reads the bank and
/// puts the steps in.
/// </summary>
static class Recovery
{
    /// <summary>One ingredient of a step (planner id): how many the rest of the step uses, and how many of them its next
    /// action needs in the bank to start.</summary>
    public readonly record struct Need(string Item, int Amount, int Start);

    /// <summary>
    /// Every ingredient the rest of a step uses, also those the bank has enough of, so a plan for the others doesn't use
    /// them up. Doubling and preservation count at their average. Empty when a goal is reached or none counts actions.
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
            if (rate.Uses.FirstOrDefault(u => u.Item == i.Item) is not { Start: > 0 } use) return new Need(i.Item, Math.Max(1, Up(average)), 1);
            // A batch counts by its bottles: the goal ends the step after any of them.
            double start = Math.Ceiling(use.Start / (double)rate.Batch), uses = use.PerAction / rate.Batch;
            double actions = item == null ? Up(left * rate.Batch / rate.Done) : uses > 0 ? Up(average / uses) : 1;
            int begin = (int)(start * Math.Min(rate.Batch, actions));
            // The first needs its whole recipe there, the others the average (more than that where one takes several tries).
            return new Need(i.Item, Math.Max(begin, Up(Math.Max(start, uses) + (actions - 1) * uses)), begin);
        }).ToList();
    }

    static int Up(double amount) => (int)Math.Min(int.MaxValue, Math.Ceiling(amount - 1e-9));
}
