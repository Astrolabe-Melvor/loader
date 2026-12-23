using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2.Entities.Herblore;

namespace Astrolabe.Course;

/// <summary>
/// The rules of steps that gather their own ingredients (<see cref="Funding.Self"/> and
/// <see cref="Funding.BankThenSelf"/>), on plain numbers: <see cref="Queue"/> asks when to gather, and
/// <see cref="Starter"/> what an action is worth.
/// </summary>
static class Ingredients
{
    /// <summary>How much better another action must be before a step that uses up the bank leaves the one it is on.</summary>
    const double Better = 1.1;

    /// <summary>
    /// The step needs more of an ingredient: too few for the next action to start, counting only what is above
    /// <paramref name="keep"/>. An action underway goes on until nothing is left, as a Herblore batch uses its herbs
    /// one bottle at a time and stopping it throws the brewing away.
    /// </summary>
    /// <param name="start">What one action needs in the bank to start.</param>
    public static bool Short(int have, int keep, int start, bool underway) => have - keep < (underway ? 1 : start);

    /// <summary>
    /// Stopping the action now would waste what it has done. The game goes from one Herblore batch straight into the
    /// next while there is enough for one bottle, so a batch still preparing counts as not started: that is the time to
    /// stop when there is too little for all of its bottles.
    /// </summary>
    /// <param name="batch">Where the Herblore batch is; null for any other action.</param>
    public static bool Underway(bool running, HerbloreRecipeState? batch) => running && batch != HerbloreRecipeState.Preparing;

    /// <summary>One ingredient of an action.</summary>
    /// <param name="PerHour">How many an hour of the action uses.</param>
    /// <param name="Start">How many it needs in the bank to start.</param>
    /// <param name="GatherHours">Hours to gather one; infinity when it can't be gathered.</param>
    /// <param name="Price">What one sells for (0 when ranking by XP).</param>
    public readonly record struct Input(double PerHour, int Start, int Bank, double GatherHours, double Price);

    /// <summary>
    /// What an action makes per hour of your own time when it uses the bank first and gathers the rest: over the next
    /// hour of it, what comes from the bank costs its sale value and what is gathered costs the time. Where an
    /// ingredient can't be gathered, over as long as the bank's lasts. Null when it can't start.
    /// </summary>
    /// <param name="made">What an hour of the action makes: GP or XP.</param>
    public static double? BankFirst(double made, IReadOnlyCollection<Input> inputs)
    {
        double making = 1;
        foreach (Input i in inputs.Where(i => i.PerHour > 0 && double.IsInfinity(i.GatherHours)))
        {
            if (i.Bank < Math.Max(1, i.Start)) return null;
            making = Math.Min(making, i.Bank / i.PerHour);
        }
        double sold = 0, gathering = 0;
        foreach (Input i in inputs)
        {
            double uses = i.PerHour * making, banked = Math.Min(i.Bank, uses);
            sold += banked * i.Price;
            if (!double.IsInfinity(i.GatherHours)) gathering += (uses - banked) * i.GatherHours;
        }
        return (made * making - sold) / (making + gathering);
    }

    /// <summary>
    /// The action to work on: the best of <paramref name="ranked"/> (best first), or the one the step is on while the
    /// best is only a little better. Using up the bank lowers an action's rate, so two close ones would otherwise take
    /// turns at every check.
    /// </summary>
    public static ActionRef? Pick(List<(ActionRef Ref, double Score)> ranked, ActionRef? current)
    {
        if (ranked.Count == 0) return null;
        foreach (var (action, score) in ranked)
            if (current != null && action.Target == current.Target && action.Area == current.Area && ranked[0].Score < score * Better)
                return action;
        return ranked[0].Ref;
    }
}
