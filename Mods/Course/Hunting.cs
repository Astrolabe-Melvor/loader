using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Hunting;
using GamesByMalcs.Melvor2.Modifiers;

namespace Astrolabe.Course;

/// <summary>
/// Hunting, worked out from the game's own rules. One hunt: survey until a track is found (the third survey always
/// finds one), follow its tracking steps (a skip chance jumps two), then try to trap; a miss either tries again at once
/// (the reattempt chance) or adds tracking steps first. A trap is used up on each try unless preserved, so a step picks
/// the way with the best trapping chance: going trapless (once unlocked, it uses nothing) or the best trap that fits
/// the animal in the bank. Bait is turned on when a guild task needs it.
/// </summary>
static class Hunting
{
    /// <summary>The animal an action hunts, or null when it isn't hunting.</summary>
    public static ActiveHuntingAnimal? Animal(Game game, ActionRef r)
    {
        if (!game.Entities.TryGetObjectById(r.Entity, out GameEntity? e) || e == null) return null;
        return Component(e)?.Animals.FirstOrDefault(kv => kv.Key.Id == r.Target).Value;
    }

    static HuntingActionComponent? Component(GameEntity e) => e.Components.Values.OfType<HuntingActionComponent>().FirstOrDefault();

    public static HuntingJournalComponent? Journal(Game game) =>
        game.Entities.GetAllObjects().SelectMany(e => e.Components.Values).OfType<HuntingJournalComponent>().FirstOrDefault();

    /// <summary>What a set of bonuses adds to the trapping chance (flat, and "increased" on the animal's base).</summary>
    static double ChanceBonus(ActiveHuntingAnimal a, ModifierValues? bonuses)
    {
        if (bonuses == null) return 0;
        double flat = 0, inc = 0;
        foreach (var m in bonuses.Component)
        {
            if (m.Stat.Name == "FlatTrappingSuccessChance") flat += m.Value;
            else if (m.Stat.Name == "IncreasedTrappingSuccessChance") inc += m.Value;
        }
        return flat + a.Animal.BaseTrapSuccessChance * inc;
    }

    static double Bonus(ModifierValues? bonuses, string stat) => bonuses?.Component.Where(m => m.Stat.Name == stat).Sum(m => m.Value) ?? 0;

    /// <summary>Going trapless is unlocked for this animal (some animals never allow it).</summary>
    public static bool TraplessOpen(ActiveHuntingAnimal a)
    {
        try { return a.Animal.EnableTrapless && a.TraplessBonuses != null && (a.Animal.TraplessRequirements == null || a.Animal.TraplessRequirements.AreMet); }
        catch { return false; }
    }

    /// <summary>How a hunt is set up: a trap (null with Trapless), and the trapping chance it gives.</summary>
    public sealed record Setup(Item? Trap, bool Trapless, double Chance, double Preserve);

    /// <summary>
    /// The best way to trap the animal now: trapless or a fitting trap in the bank, by trapping chance. Trapless wins
    /// a tie (it uses nothing up), then the better trap. Null when there is no way (no trap and no trapless).
    /// </summary>
    public static Setup? Best(Game game, ActiveHuntingAnimal a)
    {
        // The chance without whatever is on now, so each way can be added to it.
        double baseChance = a.Stats.TrappingSuccessChance.Value - (a.TraplessEnabled ? ChanceBonus(a, a.TraplessBonuses)
            : a.SelectedTrap != null && a.SelectedTrapBonuses.TryGetValue(a.SelectedTrap, out var curBonus) ? ChanceBonus(a, curBonus) : 0);
        double basePreserve = a.Stats.PreservationChance.Total.Value - (!a.TraplessEnabled && a.SelectedTrap != null && a.SelectedTrapBonuses.TryGetValue(a.SelectedTrap, out var curBonus2) ? Bonus(curBonus2, "PreservationChance") : 0);
        Setup? best = TraplessOpen(a) ? new Setup(null, true, Math.Clamp(baseChance + ChanceBonus(a, a.TraplessBonuses), 0, 1), 1) : null;
        // The game lists fitting traps weakest first.
        for (int i = a.CompatibleTraps.Count - 1; i >= 0; i--)
        {
            Item trap = a.CompatibleTraps[i];
            if (Queue.BankCount(game, trap.Id) <= 0) continue;
            a.SelectedTrapBonuses.TryGetValue(trap, out var tb);
            double c = Math.Clamp(baseChance + ChanceBonus(a, tb), 0, 1);
            if (best == null || c > best.Chance + 1e-9) best = new Setup(trap, false, c, Math.Clamp(basePreserve + Bonus(tb, "PreservationChance"), 0, 1));
        }
        return best;
    }

    /// <summary>
    /// One caught animal, on average, with a trapping chance: (hours, trap tries, tracking actions). Uses the animal's
    /// live speeds (gear, levels and bait already in them).
    /// </summary>
    public static (double Hours, double Tries, double Steps) Pace(ActiveHuntingAnimal a, double chance)
    {
        var st = a.Stats;
        double survey = st.SurveyInterval.Value;
        double miss = 1 - Math.Clamp(st.TrackingSuccessChance.Value, 0, 1);
        double surveys = 1 + miss + miss * miss;
        var (min, max) = st.TrackingSteps.Value;
        double skip = Math.Clamp(st.SkipTrackingStepChance.Total.Value, 0, 1);
        double steps = (a.JournalEntry.IsDiscovered ? (min + max) / 2.0 : max * 4.0) / (1 + skip);
        var (tMin, tMax) = st.TrackingInterval.Value;
        var (pMin, pMax) = st.TrappingInterval.Value;
        double track = (tMin + tMax) / 2, trap = (pMin + pMax) / 2;
        double c = Math.Clamp(chance, 0.01, 1);
        double tries = 1 / c, fails = tries - 1;
        double reattempt = Math.Clamp(st.TrappingReattemptChance.Total.Value, 0, 1);
        double extra = fails * (1 - reattempt) * min / (1 + skip);
        double ms = surveys * survey + (steps + extra) * track + tries * trap;
        return (ms / 3_600_000, tries, steps + extra);
    }

    /// <summary>Animals caught an hour with the best setup (0 when it can't be hunted now).</summary>
    public static double CatchesPerHour(Game game, ActiveHuntingAnimal a) =>
        Best(game, a) is { } s && Pace(a, s.Chance).Hours is double h && h > 0 ? 1 / h : 0;

    /// <summary>Journal XP an hour for the animal (tracking steps once it's discovered, and each catch).</summary>
    public static double JournalXpPerHour(Game game, ActiveHuntingAnimal a)
    {
        if (Best(game, a) is not { } s) return 0;
        var (h, _, steps) = Pace(a, s.Chance);
        if (h <= 0) return 0;
        double xp = a.Animal.BaseJournalTrappingExperience + (a.JournalEntry.IsDiscovered ? steps * a.Animal.BaseJournalTrackingExperience : 0);
        return xp / h;
    }

    /// <summary>Chance a hunt turns up this rare species (null: any of the animal's rare species).</summary>
    public static double SpeciesChance(ActiveHuntingAnimal a, HuntingAnimalSpecies? species)
    {
        double rare = Math.Clamp(a.Stats.RareSpeciesChance.Value, 0, 1);
        var table = a.Animal.RareSpecies;
        if (species == null) return table.Items.Count > 0 ? rare : 0;
        var hit = table.Items.FirstOrDefault(w => w.Species == species);
        return hit == null ? 0 : rare * table.GetItemChance(hit);
    }

    /// <summary>
    /// Sets the animal up for a step: the best trap or trapless, and bait on when <paramref name="bait"/> (a guild task
    /// counts only catches using it). What was set before is kept to put back. Returns what it changed, and a problem
    /// when it can't hunt (no trap and no trapless), for the step to wait on.
    /// </summary>
    public static (string Did, string Problem) Prepare(Game game, QueueState state, ActiveHuntingAnimal a, bool bait)
    {
        var did = new List<string>();
        string id = a.Animal.Id;
        try
        {
            Setup? best = Best(game, a);
            if (best == null)
            {
                string kind = a.CompatibleTraps.FirstOrDefault()?.DisplayName.ToString() ?? "trap";
                return ("", $"no trap for {a.Animal.DisplayName} in the bank ({kind} and the like are made in Crafting)");
            }
            if (best.Trapless && !a.TraplessEnabled)
            {
                Remember(state, a);
                a.EnableTrapless();
                if (a.TraplessEnabled) did.Add("trapless");
            }
            else if (!best.Trapless && best.Trap != null && (a.TraplessEnabled || a.SelectedTrap != best.Trap))
            {
                Remember(state, a);
                if (a.TraplessEnabled) a.DisableTrapless();
                a.SelectTrap(best.Trap);
                if (a.SelectedTrap == best.Trap) did.Add($"trap {best.Trap.DisplayName}");
            }
            if (bait && !a.UseBait && a.Animal.PreferredBait is { } pb && Queue.BankCount(game, pb.Id) > 0)
            {
                if (!state.HuntRestore.ContainsKey("bait|" + id)) state.HuntRestore["bait|" + id] = "0";
                a.ToggleBaitUsage(true);
                if (a.UseBait) did.Add($"bait {pb.DisplayName}");
            }
        }
        catch { }
        return (string.Join(", ", did), "");
    }

    static void Remember(QueueState state, ActiveHuntingAnimal a)
    {
        string key = "trap|" + a.Animal.Id;
        if (!state.HuntRestore.ContainsKey(key)) state.HuntRestore[key] = a.TraplessEnabled ? "*trapless" : a.SelectedTrap?.Id ?? "";
    }

    /// <summary>Puts back the traps, trapless and bait the queue changed. Returns what it put back.</summary>
    public static string Restore(Game game, QueueState state)
    {
        if (state.HuntRestore.Count == 0) return "";
        var said = new List<string>();
        try
        {
            HuntingActionComponent? hu = game.Entities.GetAllObjects().Select(Component).FirstOrDefault(c => c != null);
            if (hu != null)
                foreach (var (key, was) in state.HuntRestore)
                {
                    int bar = key.IndexOf('|');
                    if (bar < 0) continue;
                    ActiveHuntingAnimal? a = hu.Animals.FirstOrDefault(kv => kv.Key.Id == key[(bar + 1)..]).Value;
                    if (a == null) continue;
                    if (key.StartsWith("trap|", StringComparison.Ordinal))
                    {
                        if (was == "*trapless") { if (!a.TraplessEnabled) { a.EnableTrapless(); said.Add($"{a.Animal.DisplayName}: trapless"); } }
                        else
                        {
                            bool changed = a.TraplessEnabled;
                            if (a.TraplessEnabled) a.DisableTrapless();
                            Item? trap = a.CompatibleTraps.FirstOrDefault(t => t.Id == was);
                            if (trap != null && a.SelectedTrap != trap) { a.SelectTrap(trap); changed = true; }
                            if (changed) said.Add($"{a.Animal.DisplayName}: " + (trap != null ? trap.DisplayName.ToString() : "trapless off"));
                        }
                    }
                    else if (key.StartsWith("bait|", StringComparison.Ordinal) && was == "0" && a.UseBait)
                    {
                        a.ToggleBaitUsage(false);
                        said.Add($"{a.Animal.DisplayName}: no bait");
                    }
                }
        }
        catch { }
        state.HuntRestore.Clear();
        return string.Join(", ", said);
    }
}
