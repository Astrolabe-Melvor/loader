using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Agility;
using GamesByMalcs.Melvor2.Entities.Astrology;
using GamesByMalcs.Melvor2.Entities.Cooking;
using GamesByMalcs.Melvor2.Entities.Firemaking;
using GamesByMalcs.Melvor2.Entities.Fishing;
using GamesByMalcs.Melvor2.Entities.Herblore;
using GamesByMalcs.Melvor2.Entities.Hunting;
using GamesByMalcs.Melvor2.Entities.Mining;
using GamesByMalcs.Melvor2.Entities.Thieving;
using GamesByMalcs.Melvor2.Entities.Woodcutting;
using Astrolabe.UI;

namespace Astrolabe.Course;

/// <summary>
/// Your own rates for the making and gathering skills, read from the running game. The game keeps a stats object for every recipe
/// with all your bonuses already applied (gear, upgrades, mastery, astrology, pets); Kit's RecipeRate turns each one
/// into per-action numbers the same way the game performs the action (Spyglass's recipe rates use the same), and this
/// puts them over the planner's base (or Tools) rates. Smithing, Crafting, Fletching, Runecrafting and Beastcrafting
/// (artisan recipes), Cooking, Herblore, Firemaking, Woodcutting, Mining, Fishing, Thieving, Agility, Hunting and
/// Astrology. Food eaten and
/// bait used aren't counted as ingredients. Other skills keep the rates plan.json or Astrolabe Tools gave.
/// </summary>
static class LiveRates
{
    static PlanData? s_for;
    static Game? s_game;
    /// <summary>The plan's own rates, which each reading goes over (<see cref="Restore"/>): the last reading's may be
    /// another character's.</summary>
    static List<PlanData.Rate> s_plan = new();
    static double s_at = double.NegativeInfinity;
    const double RefreshSeconds = 60;

    /// <summary>How many rates the last pass replaced (0 when the game isn't loaded yet).</summary>
    public static int Count { get; private set; }

    /// <summary>The skills this covers, for the planner's note.</summary>
    public const string Skills = "Smithing, Crafting, Fletching, Runecrafting, Beastcrafting, Cooking, Herblore, Firemaking, Woodcutting, Mining, Fishing, Thieving, Agility, Hunting and Astrology";

    /// <summary>The queue's "Hunting steps pick the best trap": on, a hunt is rated with the best way in the bank
    /// (<see cref="Hunting.Best"/>); off, with the way you set it.</summary>
    public static bool PickTraps { get; set; } = true;

    /// <summary>Puts your live rates over <paramref name="data"/>. Cheap to call often: it runs at most once a minute,
    /// and straight away for newly loaded data or another character. It reads game objects, so call it from the thread
    /// the game runs on: the main one, or its worker while it catches up on time away.</summary>
    public static void Apply(PlanData data, Game? game, Action<string> log)
    {
        if (game == null) return;
        double now = Godot.Time.GetTicksMsec() / 1000.0;
        if (!Due(ReferenceEquals(data, s_for), ReferenceEquals(game, s_game), now - s_at)) return;
        if (!ReferenceEquals(data, s_for)) s_plan = data.Rates.ToList();
        s_for = data;
        s_game = game;
        s_at = now;
        Restore(data, s_plan);
        try
        {
            var index = new Dictionary<string, int>();
            for (int i = 0; i < data.Rates.Count; i++) index[data.Rates[i].Id] = i;
            int n = 0;
            foreach (GameEntity e in game.Entities.GetAllObjects())
            {
                string skill = Local(e.Id);
                foreach (object c in e.Components.Values)
                {
                    // Keyed as plan.json keys them after the skill: the recipe's id, or "course:path" for Agility.
                    IEnumerable<(string Key, object Active)> recipes = c switch
                    {
                        ArtisanActionComponent art => art.ActiveRecipes.Values.Select(r => (Local(r.Recipe.Id), (object)r)),
                        CookingActionComponent cook => cook.ActiveRecipes.Values.Select(r => (Local(r.Recipe.Id), (object)r)),
                        HerbloreActionComponent herb => herb.ActiveRecipes.Values.Select(r => (Local(r.Recipe.Id), (object)r)),
                        FiremakingActionComponent fire => fire.ActiveRecipes.Values.Select(r => (Local(r.Recipe.Id), (object)r)),
                        WoodcuttingActionComponent wood => wood.Trees.Values.Select(t => (Local(t.Recipe.Id), (object)t)),
                        MiningActionComponent mine => mine.Rocks.Values.Select(m => (Local(m.Recipe.Id), (object)m)),
                        FishingActionComponent fish => fish.Recipes.Values.Select(f => (Local(f.Recipe.Id), (object)f)),
                        ThievingActionComponent thief => thief.ActiveRecipes.Values.Select(t => (Local(t.Recipe.Id), (object)t)),
                        AgilityActionComponent agil => agil.Courses.Values.SelectMany(ac => ac.ActivePaths.Values
                            .Select(p => (Local(ac.Course.Id) + ":" + Local(p.Path.Id), (object)p))),
                        HuntingActionComponent hunt => hunt.Animals.Values.Select(h => (Local(h.Animal.Id), (object)h)),
                        AstrologyActionComponent astro => astro.ActiveConstellations.Values.Select(k => (Local(k.Constellation.Id), (object)k)),
                        _ => Enumerable.Empty<(string, object)>(),
                    };
                    foreach (var (key, active) in recipes)
                        if (index.TryGetValue(skill + ":" + key, out int at))
                            n += Put(data, at, Rate(game, active), bottles: active is ActiveHerbloreRecipe h ? Math.Max(1, h.MaxBottledCount) : 0);
                }
            }
            Count = n;
        }
        catch (Exception ex) { Count = 0; log("Live rates: " + ex.Message); }
    }

    /// <summary>Puts the plan's own rates back, all of them before a reading: an action it gives no live rate, or
    /// doesn't get to when it fails, keeps none of an earlier one's.</summary>
    internal static void Restore(PlanData data, List<PlanData.Rate> plan)
    {
        for (int i = 0; i < plan.Count; i++) data.Rates[i] = plan[i];
    }

    /// <summary>Whether to read the rates again, <paramref name="age"/> seconds after the last time.</summary>
    internal static bool Due(bool samePlan, bool sameGame, double age) => !samePlan || !sameGame || age >= RefreshSeconds;

    /// <summary>
    /// The live rate of one action. A hunt is rated with the setup its step will use (<see cref="Hunting.Used"/>), not
    /// the one it has now; with no way to trap the animal (no trap in the bank and no trapless) there is none, so the
    /// plan's rate, which lists a trap, stays.
    /// </summary>
    static RecipeRate? Rate(Game game, object active) => active is ActiveHuntingAnimal hunt
        ? Hunting.Used(game, hunt, PickTraps) is { } s ? RecipeRate.OfHunt(hunt, s.Trap, s.Chance, s.Preserve) : null
        : RecipeRate.Of(active);

    /// <summary>What a plan asks for of what an action uses: items, but not supplies (food, bait), which the action
    /// runs without.</summary>
    internal static IEnumerable<RecipeRate.Part> Inputs(IEnumerable<RecipeRate.Part> used) => used.Where(x => x.Item != null && !x.Supply);

    // Herblore (bottles above 0): RecipeRate counts one bottle, and plan.json's Herblore action is a whole batch of
    // bottles, so the rate is a batch's: your seconds for one, the bottles a Times goal counts in it, and its uses
    // (see Uses).
    static int Put(PlanData data, int i, RecipeRate? a, int bottles)
    {
        if (a == null) return 0;
        double perHour = a.PerHour;
        data.Rates[i] = data.Rates[i] with
        {
            Sec = Math.Round(a.Seconds * Math.Max(1, bottles), 3),
            Xp = a.XpPerHour,
            Out = a.Made.Where(x => x.Item != null).Select(x => (Local(x.Item!.Id), x.PerAction * perHour)).ToList(),
            In = Inputs(a.Used).Select(x => (Local(x.Item!.Id), x.PerAction * perHour)).ToList(),
            Done = a.Done * Math.Max(1, bottles),
            Batch = Math.Max(1, bottles),
            Doubling = a.Doubling,
            Uses = Uses(Inputs(a.Used).Select(x => (Local(x.Item!.Id), x.ToStart, x.PerAction)), Math.Max(1, bottles)),
        };
        return 1;
    }

    /// <summary>
    /// What one action needs and uses, from the game's per-action stats. Herblore's are per bottle, and a batch fills
    /// <paramref name="bottles"/> of them: there the action is the batch, so plans make whole batches (once a batch
    /// has brewed, all of its bottles are worth filling). 1 elsewhere.
    /// </summary>
    internal static List<PlanData.Use> Uses(IEnumerable<(string Item, long ToStart, double PerAction)> used, int bottles) =>
        used.Select(u => new PlanData.Use(u.Item, (int)(u.ToStart * bottles), u.PerAction * bottles)).ToList();

    /// <summary>Expected actions to clear <paramref name="steps"/> steps when each can clear one more with chance
    /// <paramref name="skip"/> while more than one is left.</summary>
    public static double ExpectedActions(int steps, double skip) => RecipeRate.ExpectedActions(steps, skip);

    static string Local(string id) => id.Contains(':') ? id[(id.LastIndexOf(':') + 1)..] : id;
}
