using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.DropTables;
using GamesByMalcs.Melvor2.Data.Items;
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
using GamesByMalcs.Melvor2.Random;
using GamesByMalcs.Melvor2.Stats.Nodes;

namespace Astrolabe.UI;

/// <summary>
/// What one recipe gives and uses on average, per action, read from the game's live stats for it. Those stats already
/// hold every bonus (gear, upgrades, mastery, astrology, pets), so the numbers move with them. Each skill is worked out
/// the way the game performs its action; chances count as their long-run average. Used by Course's planner (your own
/// rates) and Spyglass's recipe rates, so the two always agree.
/// </summary>
sealed class RecipeRate
{
    /// <summary>An item or currency made or used. <see cref="PerAction"/> is the average per action (0 or more);
    /// <see cref="ToStart"/> is how many one action needs in the bank to start (0 for what is made). <see cref="Supply"/>
    /// marks food eaten and bait used: the action runs without them, so a plan doesn't count them as ingredients.</summary>
    public sealed record Part(Item? Item, Currency? Currency, double PerAction, long ToStart, bool Supply = false)
    {
        public string Name => Item?.DisplayName.GetPluralText(2) ?? Currency?.DisplayName.ToString() ?? "";
    }

    const string Gold = "MelvorBase:GoldPieces";

    /// <summary>Average seconds per action: a completed item, a cook, a bottle, a burn; a hit (Woodcutting, Mining), a
    /// cast (Fishing), an attempt (Thieving), a lap (Agility), a catch (Hunting), a study (Astrology).</summary>
    public double Seconds { get; private init; }
    /// <summary>Average XP per action (a failed cook gives none).</summary>
    public double Xp { get; private init; }
    /// <summary>The chance an action succeeds (Cooking, Thieving); 1 elsewhere.</summary>
    public double Success { get; private init; } = 1;
    /// <summary>How much of one action the game counts as one done: a felled tree (Woodcutting) or a broken rock
    /// (Mining) per hit, a target got through its last stage (Thieving) per attempt; 1 elsewhere.</summary>
    public double Done { get; private init; } = 1;
    /// <summary>The doubling chance's factor in <see cref="Made"/> (1.1 for 10%) where all of it doubles (Herblore);
    /// 1 elsewhere.</summary>
    public double Doubling { get; private init; } = 1;
    /// <summary>What one action is called when it isn't an item made ("hit", "cast", "attempt", "lap"); empty otherwise.</summary>
    public string Each { get; private init; } = "";
    /// <summary>Average hit points lost per action (Thieving, Agility).</summary>
    public double HpPerAction { get; private init; }
    /// <summary>What <see cref="SecondsOfStock"/> runs out of: "bank" (ingredients), "bait" or "food".</summary>
    public string StockOf { get; private set; } = "bank";
    public List<Part> Made { get; } = new();
    public List<Part> Used { get; } = new();

    public double PerHour => Seconds > 0 ? 3600 / Seconds : 0;
    public double XpPerHour => Xp * PerHour;
    /// <summary>What an hour's products sell for, in gold (gold made directly counts as itself).</summary>
    public double SellPerHour => Made.Sum(GoldOf) * PerHour;
    /// <summary>What an hour uses, at the ingredients' own sell price plus any gold spent.</summary>
    public double CostPerHour => Used.Sum(GoldOf) * PerHour;
    /// <summary>Sell value made minus sell value used: what an hour is worth over selling the ingredients.</summary>
    public double ProfitPerHour => SellPerHour - CostPerHour;

    static double GoldOf(Part p) =>
        p.Item is { SellsFor: { Currency.Id: Gold } price } ? p.PerAction * price.Quantity
        : p.Currency?.Id == Gold ? p.PerAction : 0;

    /// <summary>The rate of a recipe the game holds (ActiveArtisanRecipe, ActiveCookingRecipe, ActiveHerbloreRecipe,
    /// ActiveFiremakingRecipe, WoodcuttingTree, MiningRock, ActiveFishingRecipe, ActiveThievingRecipe,
    /// ActiveAgilityCoursePath or an agility course's selected path, ActiveHuntingAnimal, ActiveAstrologyConstellation),
    /// or null for any other kind or broken stats. Call it from the thread the game runs on: the main one, or its worker
    /// while it catches up on time away.</summary>
    public static RecipeRate? Of(object? active)
    {
        RecipeRate? r = active switch
        {
            ActiveArtisanRecipe a => Artisan(a),
            ActiveCookingRecipe c => Cooking(c),
            ActiveHerbloreRecipe h => Herblore(h),
            ActiveFiremakingRecipe f => Firemaking(f),
            WoodcuttingTree t => Woodcutting(t),
            MiningRock m => Mining(m),
            ActiveFishingRecipe f => Fishing(f),
            ActiveThievingRecipe t => Thieving(t),
            ActiveAgilityCoursePath p => Agility(p),
            ActiveAgilityCourse { SelectedPath: { } sp } => Agility(sp),
            ActiveHuntingAnimal h => Hunting(h),
            ActiveAstrologyConstellation c => Astrology(c),
            _ => null,
        };
        return r != null && r.Seconds > 0 && !double.IsNaN(r.Seconds) && !double.IsInfinity(r.Seconds) ? r : null;
    }

    /// <summary>
    /// How long the stock lasts at this pace, in seconds: the first thing used that runs out decides. 0 when one action
    /// can't start; null when the recipe uses nothing that runs out.
    /// </summary>
    public double? SecondsOfStock(Func<Item, long> items, Func<Currency, long> coins)
    {
        double? actions = null;
        foreach (Part p in Used)
        {
            long have = p.Item != null ? items(p.Item) : p.Currency != null ? coins(p.Currency) : 0;
            double can = have < p.ToStart ? 0 : p.PerAction > 1e-9 ? have / p.PerAction : double.PositiveInfinity;
            if (double.IsPositiveInfinity(can)) continue;   // always kept: never runs out
            actions = actions == null ? can : Math.Min(actions.Value, can);
        }
        return actions * Seconds;
    }

    // ArtisanActionComponent (Smithing, Crafting, Fletching, Runecrafting, Beastcrafting): each action takes one
    // interval and clears one step, or two with the skip-step chance while more than one is left. On the last step the
    // costs are paid unless preserved, every product rolls its own chance and is doubled with the doubling chance, and
    // the XP is given.
    static RecipeRate Artisan(ActiveArtisanRecipe a)
    {
        var st = a.Stats;
        double keep = 1 - Chance(st.PreservationChance), doubling = 1 + Chance(st.DoublingChance);
        var r = new RecipeRate { Seconds = st.Interval.Value / 1000.0 * ExpectedActions(st.Steps.Value, Chance(st.SkipStepChance)), Xp = st.Experience.XpToAdd.Value };
        foreach (var p in st.Products.Values)
            if (p.Value is { } q) r.Made.Add(new Part(q.Item, null, Clamp01(q.Chance) * q.Quantity * doubling, 0));
        r.AddCosts(st.ItemCost.Values.Select(c => c.Value), st.CurrencyCost.Values.Select(c => c.Value), keep);
        return r;
    }

    // CookingActionComponent: one interval per cook. It succeeds with the success chance; the costs stay with the
    // preservation chance, or on a failed cook also with the fail preservation chance. A successful cook gives one
    // product picked by the products' chances (lowest first), doubled with the doubling chance, and the XP.
    static RecipeRate Cooking(ActiveCookingRecipe c)
    {
        var st = c.Stats;
        double success = Clamp01(st.SuccessChance.Value), doubling = 1 + Chance(st.DoublingChance);
        double used = (1 - Chance(st.PreservationChance)) * (1 - (1 - success) * Chance(st.PreservationChanceOnFail));
        var r = new RecipeRate { Seconds = st.Interval.Value / 1000.0, Xp = success * st.Experience.XpToAdd.Value, Success = success };
        r.PickOne(st.Products.Values.Select(p => p.Value), success * doubling);
        r.AddCosts(st.ItemCost.Values.Select(x => x.Value), st.CurrencyCost.Values.Select(x => x.Value), used);
        return r;
    }

    // HerbloreActionComponent: a batch is preparing, heating and stirring once, then bottling MaxBottledCount times.
    // Each bottling pays the costs unless preserved, gives one potion picked by the products' chances (lowest first),
    // doubled with the doubling chance, and the XP. So one bottle carries its share of the first three stages.
    static RecipeRate Herblore(ActiveHerbloreRecipe h)
    {
        var st = h.Stats;
        int bottles = Math.Max(1, h.MaxBottledCount);
        double ms = (st.PreparingInterval.Value + st.HeatingInterval.Value + st.StirringInterval.Value) / bottles + st.BottlingInterval.Value;
        double doubling = 1 + Chance(st.DoublingChance);
        var r = new RecipeRate { Seconds = ms / 1000.0, Xp = st.Experience.XpToAdd.Value, Doubling = doubling };
        r.PickOne(st.Products.Values.Select(p => p.Value), doubling);
        r.AddCosts(st.ItemCost.Values.Select(x => x.Value), st.CurrencyCost.Values.Select(x => x.Value), 1 - Chance(st.PreservationChance));
        return r;
    }

    // FiremakingActionComponent: one interval per burn. The costs are paid unless preserved; every product (ashes and
    // the rest) rolls its own chance, and it and the currency reward are doubled with the doubling chance; then the XP.
    static RecipeRate Firemaking(ActiveFiremakingRecipe f)
    {
        var st = f.Stats;
        double doubling = 1 + Chance(st.DoublingChance);
        var r = new RecipeRate { Seconds = st.Interval.Value / 1000.0, Xp = st.Experience.XpToAdd.Value };
        foreach (var p in st.ProductChances.Values)
            if (p.Value is { } q) r.Made.Add(new Part(q.Item, null, Clamp01(q.Chance) * q.Quantity * doubling, 0));
        if (st.CurrencyReward.Value is { Quantity: > 0 } coins) r.Made.Add(new Part(null, coins.Currency, coins.Quantity * doubling, 0));
        r.AddCosts(st.ItemCost.Values.Select(x => x.Value), st.CurrencyCost.Values.Select(x => x.Value), 1 - Chance(st.PreservationChance));
        return r;
    }

    // WoodcuttingActionComponent: one interval per hit. Every hit rolls the on-hit items. While the tree has more than
    // 1 health a hit can cut it at once (instant cut), else does 1 damage, or 3 + a tenth of its health on a weak spot,
    // doubled with the double damage chance; at 1 health a hit does 1. When the tree falls: the on-cut items, the logs
    // (doubled with the doubling chance), the XP, and the tree is whole again. One action here is one hit.
    static RecipeRate? Woodcutting(WoodcuttingTree t)
    {
        var st = t.Stats;
        int max = Math.Max(1, st.MaxHealth.Value);
        double instant = Chance(st.InstantCutChance), weak = Chance(st.WeakSpotChance), twice = Chance(st.DoubleDamageChance);
        int weakHit = 3 + (int)(0.1 * max);
        // hits[h]: expected hits to fell a tree with h health left.
        var hits = new double[max + 1];
        for (int h = 1; h <= max; h++)
        {
            if (h == 1) { hits[h] = 1; continue; }
            double After(int dmg) => hits[Math.Max(0, h - dmg)];
            double rest = weak * (twice * After(2 * weakHit) + (1 - twice) * After(weakHit))
                        + (1 - weak) * (twice * After(2) + (1 - twice) * After(1));
            hits[h] = 1 + (1 - instant) * rest;
        }
        double cut = 1 / hits[max], doubling = 1 + Chance(st.DoublingChance);
        var r = new RecipeRate { Seconds = st.Interval.Value / 1000.0, Xp = cut * st.Experience.XpToAdd.Value, Done = cut, Each = "hit" };
        r.Made.Add(new Part(t.Recipe.Product.Item, null, cut * st.ProductQuantity.Value * doubling, 0));
        r.AddChances(st.OnHitItemChances.Values.Select(v => v.Value), doubling);
        r.AddChances(st.OnCutItemChances.Values.Select(v => v.Value), cut * doubling);
        r.Merge();
        return r;
    }

    // MiningActionComponent: one interval per hit. Every hit rolls the on-hit items and, for each stone and essence the
    // skill has, its chance of one (two when doubled). The rock breaks early with its break chance, else its progress
    // grows by that chance and it breaks on reaching full; after a break it starts again from the minimum prospecting.
    // A break gives the ore (one more with the extra ore chance, doubled with the doubling chance, tripled and with
    // double XP on a shatter), the XP, and the bar with its chance. One action here is one hit.
    static RecipeRate? Mining(MiningRock m)
    {
        var st = m.Stats;
        double b = Clamp01(st.RockBreakChance.Value), start = Clamp01(st.MinimumProspecting.Value);
        if (b <= 0) return null;
        int n = Math.Max(1, (int)Math.Ceiling((0.9999 - start) / b - 1e-9));
        double hitsPerBreak = b >= 1 ? 1 : (1 - Math.Pow(1 - b, n)) / b;
        double brk = 1 / hitsPerBreak, doubling = 1 + Chance(st.DoublingChance), shatter = Chance(st.ShatterChance);
        double ore = (st.ProductQuantity.Value + Chance(st.AdditionalProductQuantityChance)) * doubling * (1 + 2 * shatter);
        var r = new RecipeRate { Seconds = st.Interval.Value / 1000.0, Xp = brk * (1 + shatter) * st.Experience.XpToAdd.Value, Done = brk, Each = "hit" };
        r.Made.Add(new Part(m.Recipe.Product.Item, null, brk * ore, 0));
        if (m.Recipe.BarItem is { } bar) r.Made.Add(new Part(bar, null, brk * Chance(st.BarItemChance) * doubling, 0));
        r.AddChances(st.OnHitItemChances.Values.Select(v => v.Value), doubling);
        if (Find<MiningActionComponent>(c => c.Rocks.ContainsKey(m.Recipe)) is { } comp)
        {
            foreach (Item stone in comp.StoneItems) r.Made.Add(new Part(stone, null, Chance(st.StoneItemChance) * doubling, 0));
            foreach (Item essence in comp.EssenceItems) r.Made.Add(new Part(essence, null, Chance(st.EssenceItemChance) * doubling, 0));
        }
        r.Merge();
        return r;
    }

    // FishingActionComponent: each cast takes a random time between the spot's least and most. With a fish picked to
    // focus, the cast first tries for it alone (the fish chance, then the fish table landing on it); when that misses
    // it fishes as usual: a fish from the table with the fish chance (or the junk reroll), else junk (one, two when
    // doubled), which turns into gold when you have that. Then the special items, lowest chance first, a second one
    // with its chance; the selected bait is used unless kept. Fish and specials are doubled with the doubling chance.
    static RecipeRate? Fishing(ActiveFishingRecipe f)
    {
        var st = f.Stats;
        var (lo, hi) = st.Interval.Value;
        double doubling = 1 + Chance(st.DoublingChance), fish = Clamp01(st.FishChance.Value);
        IReadOnlyWeightedTable<FishingProduct> table = f.Recipe.RandomProducts;
        double focus = 0;
        if (f.PriorityProduct is { } want)
            focus = fish * table.Items.Where(p => p.Item == want).Sum(p => Clamp01(table.GetItemChance(p)));
        double normal = 1 - focus, caught = fish + (1 - fish) * Chance(st.JunkRerollChance);
        var r = new RecipeRate { Seconds = (lo + hi) / 2 / 1000.0, Xp = st.Experience.XpToAdd.Value, Each = "cast" };
        foreach (FishingProduct p in table.Items)
        {
            double share = Clamp01(table.GetItemChance(p)), avg = (p.MinQuantity + p.MaxQuantity) / 2.0;
            double times = normal * caught * share + (f.PriorityProduct != null && p.Item == f.PriorityProduct ? fish * share : 0);
            if (times > 0) r.Made.Add(new Part(p.Item, null, times * avg * doubling, 0));
        }
        double junk = normal * (1 - caught) * doubling;
        if (junk > 0 && f.Recipe.JunkItem is { } j)
        {
            double toGold = Math.Max(0, st.JunkToGP.Total.Value);
            if (toGold > 0 && j.SellsFor is { } price) r.Made.Add(new Part(null, price.Currency, junk * price.Quantity * toGold, 0));
            else r.Made.Add(new Part(j, null, junk, 0));
        }
        var specials = st.SpecialProductChances.Values.Select(v => v.Value).OfType<ItemQuantityChance>().OrderBy(q => q.Chance).ToList();
        double none = 1;
        foreach (var q in specials) none *= 1 - Clamp01(q.Chance);
        double again = 1 + (1 - none) * Chance(st.SecondSpecialItemChance);
        double left = 1;
        foreach (var q in specials)
        {
            double c = Clamp01(q.Chance), first = left * c;
            left *= 1 - c;
            if (first > 0) r.Made.Add(new Part(q.Item, null, first * again * q.Quantity * doubling, 0));
        }
        if (Find<FishingBaitComponent>(_ => true) is { SelectedBait: { } bait } baits)
        {
            r.Used.Add(new Part(bait, null, 1 - Chance(baits.Stats.PreservationChance), 1, Supply: true));
            r.StockOf = "bait";
        }
        r.Merge();
        return r;
    }

    // ThievingActionComponent: each attempt takes one interval and succeeds with the success chance. A fail hurts for 1
    // to the target's damage unless avoided, and stuns unless avoided, which adds the stun time. A success rolls gold
    // (its chance, between its least and most), a common and a rare item (each its chance, one roll of its table,
    // the amount raised by fortune and doubled with the doubling chance), and moves a stage on (two with the skip
    // chance); clearing the last stage gives the completion item the same way and the XP. Pickpocketing the area's
    // other targets is left out. One action here is one attempt; food eaten comes from the hurt and your food's heal.
    static RecipeRate? Thieving(ActiveThievingRecipe t)
    {
        var st = t.Stats;
        double p = Clamp01(st.SuccessChance.Value);
        double ms = st.Interval.Value + (1 - p) * (1 - Chance(st.StunAvoidanceChance)) * st.StunInterval.Value;
        double done = p / ExpectedActions(Math.Max(1, st.MaxStages.Value), Chance(st.SkipStageChance));
        double hp = (1 - p) * (1 - Chance(st.DamageAvoidanceChance)) * (1 + Math.Max(1, t.Recipe.Damage)) / 2.0;
        double fortune = 1 + st.Fortune.Value / 100, doubling = 1 + Chance(st.DoublingChance);
        var r = new RecipeRate { Seconds = ms / 1000.0, Xp = done * st.Experience.XpToAdd.Value, Success = p, Done = done, Each = "attempt", HpPerAction = hp };
        if (st.CurrencyReward.Value is { } gold)
            r.Made.Add(new Part(null, gold.Currency, p * Clamp01(st.CurrencyLootChance.Value) * (gold.MinQuantity + gold.MaxQuantity) / 2.0, 0));
        r.AddTable(t.Recipe.CommonDropTable, p * Clamp01(st.CommonLootChance.Value), fortune, doubling);
        r.AddTable(t.Recipe.RareDropTable, p * Clamp01(st.RareLootChance.Value), fortune, doubling);
        r.AddTable(t.Recipe.CompletionDropTable, done, fortune, doubling);
        r.Merge();
        r.AddFood(t.Component.Entity);
        return r;
    }

    // AgilityActionComponent: a lap is the path's obstacles in turn, each taking its own interval (none with a
    // shortcut built, which always passes). Passing one can skip the next with that one's skip chance. A fail hurts
    // for 1 to the obstacle's damage unless avoided, then starts the path over (paying the entry cost again, unless
    // kept) or, with the repeat chance, tries the same obstacle again. A finished lap gives the item and gold rewards
    // and the XP, and picks one obstacle's reward for the next lap, collected when that obstacle is passed (lost on a
    // fail unless kept). One action here is one lap; food eaten comes from the hurt and your food's heal.
    static RecipeRate? Agility(ActiveAgilityCoursePath path)
    {
        var obs = path.Obstacles;
        int n = obs.Count;
        if (n == 0) return null;
        // Worked out from the last obstacle back: the cost to finish from "trying obstacle i" is c + k * (cost from the
        // start), as (time ms, hit points, restarts); then the start's own cost solves for itself.
        var c = new double[n][];
        var k = new double[n];
        for (int i = n - 1; i >= 0; i--)
        {
            var o = obs[i];
            bool shortcut = o.ShortcutCreated;
            double p = shortcut ? 1 : Clamp01(o.GetSuccessChance()), t = shortcut ? 0 : o.Stats.Interval.Value;
            double hurt = (1 - Chance(o.Stats.AvoidDamageChance)) * (1 + Math.Max(1, (int)o.Stats.Damage.Value)) / 2.0;
            double repeat = Chance(o.Stats.RepeatFailedObstacleChance);
            // After passing it: the next can be skipped with its own chance; a skipped one goes straight to the one after.
            double[] after = new double[3];
            double afterK = 0;
            if (i < n - 1)
            {
                double skip = Chance(obs[i + 1].Stats.SkipObstacleChance);
                double[] skipC = i + 1 < n - 1 ? c[i + 2] : new double[3];
                double skipK = i + 1 < n - 1 ? k[i + 2] : 0;
                for (int x = 0; x < 3; x++) after[x] = skip * skipC[x] + (1 - skip) * c[i + 1][x];
                afterK = skip * skipK + (1 - skip) * k[i + 1];
            }
            double den = 1 - (1 - p) * repeat;
            if (den <= 1e-12) return null;
            c[i] = new[]
            {
                (t + p * after[0]) / den,
                (p * after[1] + (1 - p) * hurt) / den,
                (p * after[2] + (1 - p) * (1 - repeat)) / den,
            };
            k[i] = (p * afterK + (1 - p) * (1 - repeat)) / den;
        }
        if (k[0] >= 1 - 1e-12) return null;
        double ms = c[0][0] / (1 - k[0]), hp = c[0][1] / (1 - k[0]), starts = 1 + c[0][2] / (1 - k[0]);
        var st = path.Stats;
        double doubling = 1 + Chance(st.DoublingChance);
        var r = new RecipeRate { Seconds = ms / 1000.0, Xp = st.Experience.XpToAdd.Value, Each = "lap", HpPerAction = hp };
        foreach (var v in st.ItemRewards.Values)
            if (v.Value is { Quantity: > 0 } q) r.Made.Add(new Part(q.Item, null, q.Quantity, 0));
        foreach (var v in st.CurrencyRewards.Values)
            if (v.Value is { Quantity: > 0 } q) r.Made.Add(new Part(null, q.Currency, q.Quantity, 0));
        // The obstacle reward: one obstacle picked at random; past the lowest chance the game always lands on the
        // highest one in its list, with the chances added up (at most 1). Kept until that obstacle is passed.
        double reach = 1;
        foreach (var o in obs)
        {
            bool keeps = o.ShortcutCreated || o.Stats.KeepObstacleRewardOnFail.Total.Value > 0;
            reach *= keeps ? 1 : Clamp01(o.GetSuccessChance());
            var rewards = o.Stats.ObstacleRewards.Values.Select(v => v.Value).OfType<ItemQuantityChance>().OrderBy(q => q.Chance).ToList();
            if (rewards.Count == 0) continue;
            double chance = Math.Min(1, rewards.Sum(q => Math.Max(0, q.Chance)));
            var top = rewards[^1];
            r.Made.Add(new Part(top.Item, null, chance / n * reach * top.Quantity * doubling, 0));
        }
        if (path.Course.Course.EntryCost is { } entry)
            r.AddCosts(entry.Items.Cast<ItemQuantity?>(), entry.Currencies.Cast<CurrencyQuantity?>(), starts * (1 - Chance(st.EntryCostPreservationChance)));
        r.Merge();
        r.AddFood(path.Component.Entity);
        return r;
    }

    // HuntingActionComponent: a hunt surveys until a track turns up (the third survey always finds one), follows its
    // tracking steps (a skip chance jumps two while more than one is left; three times the most steps before the
    // animal is discovered), then tries to trap. Each try uses the trap unless preserved, and the bait if it's on. A
    // miss either tries again (the reattempt chance) or adds the fewest tracking steps first. A catch gives the
    // products scaled by its size (on average 0.9 plus the journal level over 100), doubled with the doubling chance,
    // twice as many for a rare species (plus its extra products), and the XP scaled the same way. Survey finds come
    // at most once per catch. One action here is one catch.
    static RecipeRate? Hunting(ActiveHuntingAnimal a) =>
        OfHunt(a, a.TraplessEnabled ? null : a.SelectedTrap, a.Stats.TrappingSuccessChance.Value, Chance(a.Stats.PreservationChance));

    /// <summary>
    /// The animal's rate when hunted with <paramref name="trap"/> (null: trapless or no trap) at a trapping
    /// <paramref name="chance"/>, the trap kept with chance <paramref name="preserve"/> on each try, rather than with the
    /// way it is set up now. Null when the chance is 0.
    /// </summary>
    public static RecipeRate? OfHunt(ActiveHuntingAnimal a, Item? trap, double chance, double preserve)
    {
        var st = a.Stats;
        double c = Clamp01(chance);
        if (c <= 0) return null;
        double miss = 1 - Clamp01(st.TrackingSuccessChance.Value), surveys = 1 + miss + miss * miss;
        var (min, max) = st.TrackingSteps.Value;
        double skip = Chance(st.SkipTrackingStepChance);
        double steps;
        if (!a.JournalEntry.IsDiscovered) steps = ExpectedActions(Math.Max(1, max * 4), skip);
        else
        {
            int lo = Math.Max(1, Math.Min(min, max)), hi = Math.Max(lo, max);
            steps = Enumerable.Range(lo, hi - lo + 1).Average(n => ExpectedActions(n, skip));
        }
        double tries = 1 / c, again = (tries - 1) * (1 - Chance(st.TrappingReattemptChance));
        steps += again * ExpectedActions(Math.Max(1, min), skip);
        var (tMin, tMax) = st.TrackingInterval.Value;
        var (pMin, pMax) = st.TrappingInterval.Value;
        double ms = surveys * st.SurveyInterval.Value + steps * (tMin + tMax) / 2 + tries * (pMin + pMax) / 2;
        double size = 0.9 + a.JournalEntry.Experience.Level / 100.0;
        double rare = Clamp01(st.RareSpeciesChance.Value), doubling = 1 + Chance(st.DoublingChance);
        var r = new RecipeRate { Seconds = ms / 1000.0, Xp = size * st.Experience.XpToAdd.Value, Each = "catch" };
        foreach (var v in st.Products.Values)
            if (v.Value is { } q && q.Chance > 0)
                r.Made.Add(new Part(q.Item, null, Clamp01(q.Chance) * Math.Max(1, q.Quantity * size) * doubling * (1 + rare), 0));
        foreach (var w in a.Animal.RareSpecies.Items)
        {
            double share = rare * Clamp01(a.Animal.RareSpecies.GetItemChance(w));
            foreach (var p in w.Species.ExtraProducts)
                if (share > 0) r.Made.Add(new Part(p.Item, null, share * Clamp01(p.Chance) * p.Quantity * doubling, 0));
        }
        foreach (var v in st.SurveyingProducts.Values)
            if (v.Value is { } q && q.Chance > 0)
                r.Made.Add(new Part(q.Item, null, (1 - Math.Pow(1 - Clamp01(q.Chance), surveys)) * q.Quantity * doubling, 0));
        r.Used.AddRange(HuntUses(trap, a.UseBait ? a.Animal.PreferredBait : null, tries, preserve));
        r.Merge();
        return r;
    }

    /// <summary>
    /// What a catch uses: <paramref name="trap"/> on each of its <paramref name="tries"/> unless preserved (one in the
    /// bank to start), and <paramref name="bait"/> on each try, a supply as Fishing's bait is: the hunt runs without it.
    /// </summary>
    internal static List<Part> HuntUses(Item? trap, Item? bait, double tries, double preserve)
    {
        var used = new List<Part>();
        if (trap != null) used.Add(new Part(trap, null, tries * (1 - Clamp01(preserve)), 1));
        if (bait != null) used.Add(new Part(bait, null, tries, 0, Supply: true));
        return used;
    }

    // AstrologyActionComponent: each study takes one interval and gives the XP, then every event of the constellation
    // rolls its own chance. An item event gives its base amount plus 0 to (level x its scaling), doubled with the
    // event's doubling chance; a table event runs one of its events by weight. Bonus and observation events give no
    // items. One action here is one study.
    static RecipeRate? Astrology(ActiveAstrologyConstellation c)
    {
        var st = c.Stats;
        var r = new RecipeRate { Seconds = st.Interval.Value / 1000.0, Xp = st.Experience.XpToAdd.Value, Each = "study" };
        var comp = Find<AstrologyActionComponent>(x => x.ActiveConstellations.ContainsKey(c.Constellation));
        int level = comp?.Entity.Components.Values.OfType<ExperienceComponent>().FirstOrDefault()?.Level ?? 1;
        var doubling = st.EventStats.List.GroupBy(x => x.Event.Value).ToDictionary(g => g.Key, g => Chance(g.First().ItemDoublingChance));
        void Add(AstrologyEvent e, double times, int depth)
        {
            if (times <= 0 || depth > 4) return;
            if (e is AstrologyItemEvent item)
                r.Made.Add(new Part(item.Item, null, times * (item.BaseQuantity + level * item.LevelScalingQuantity / 2.0) * (1 + doubling.GetValueOrDefault(e)), 0));
            else if (e is AstrologyTableEvent table)
                foreach (var w in table.Events.Items) Add(w.Event, times * Clamp01(table.Events.GetItemChance(w)), depth + 1);
        }
        foreach (var e in st.EventStats.List) Add(e.Event.Value, Clamp01(e.Chance.Value), 0);
        r.Merge();
        return r;
    }

    // Each item that rolls its own chance per action.
    void AddChances(IEnumerable<ItemQuantityChance?> chances, double times)
    {
        foreach (ItemQuantityChance q in chances.OfType<ItemQuantityChance>())
            if (q.Chance > 0 && q.Quantity > 0) Made.Add(new Part(q.Item, null, Clamp01(q.Chance) * q.Quantity * times, 0));
    }

    // One roll of a drop table <paramref name="times"/> times per action; the amount (any between its least and most)
    // raised by fortune and rounded down, as the game does, then doubled.
    void AddTable(IReadOnlyWeightedTable<WeightedItemDrop> table, double times, double fortune, double doubling)
    {
        if (times <= 0) return;
        foreach (WeightedItemDrop d in table.Items)
        {
            int lo = Math.Min(d.MinQuantity, d.MaxQuantity), hi = Math.Max(d.MinQuantity, d.MaxQuantity);
            double sum = 0;
            for (int q = lo; q <= hi; q++) sum += Math.Floor(q * fortune);
            double avg = sum / (hi - lo + 1), share = Clamp01(table.GetItemChance(d));
            if (share > 0 && avg > 0) Made.Add(new Part(d.Item, null, times * share * avg * doubling, 0));
        }
    }

    // Food eaten to make up the hit points lost: the selected food, auto-eaten at its auto-eat heal.
    void AddFood(GameEntity entity)
    {
        if (HpPerAction <= 0 || entity is not IFoodEntity { Food: { SelectedFood: { } food, Stats: { } fs } }) return;
        int heal = fs.AutoEatHealing.Value;
        if (heal <= 0) return;
        if (Used.Count == 0) StockOf = "food";   // with an entry cost too, whichever runs out first: "bank"
        Used.Add(new Part(food.Item, null, HpPerAction / heal, 0, Supply: true));
    }

    // The same item or currency from more than one roll (a stone that is also an on-hit item) as one line.
    void Merge()
    {
        var merged = Made.GroupBy(p => (object?)p.Item ?? p.Currency)
            .Select(g => g.Count() == 1 ? g.First() : g.First() with { PerAction = g.Sum(x => x.PerAction) })
            .Where(p => p.PerAction > 1e-12).ToList();
        Made.Clear();
        Made.AddRange(merged);
    }

    // A component of the open game, remembered per game.
    static readonly Dictionary<Type, (WeakReference Game, object? Found)> s_found = new();
    static T? Find<T>(Func<T, bool> match) where T : class
    {
        var game = KitGame.Current;
        if (game == null) return null;
        if (s_found.TryGetValue(typeof(T), out var f) && ReferenceEquals(f.Game.Target, game) && f.Found is T hit && match(hit)) return hit;
        T? found = game.Entities.GetAllObjects().SelectMany(e => e.Components.Values).OfType<T>().FirstOrDefault(match);
        s_found[typeof(T)] = (new WeakReference(game), found);
        return found;
    }

    // One product per action, picked by chance: the lowest chance is checked first, each taking its share of what is
    // left, as Cooking and Herblore do.
    void PickOne(IEnumerable<ItemQuantityChance?> products, double times)
    {
        double before = 0;
        foreach (ItemQuantityChance q in products.OfType<ItemQuantityChance>().OrderBy(q => q.Chance))
        {
            double upTo = Math.Min(1, before + Math.Max(0, q.Chance));
            double chance = upTo - before;
            before = upTo;
            if (chance > 0) Made.Add(new Part(q.Item, null, chance * q.Quantity * times, 0));
        }
    }

    void AddCosts(IEnumerable<ItemQuantity?> items, IEnumerable<CurrencyQuantity?> coins, double share)
    {
        foreach (ItemQuantity c in items.OfType<ItemQuantity>())
            if (c.Quantity > 0) Used.Add(new Part(c.Item, null, c.Quantity * share, c.Quantity));
        foreach (CurrencyQuantity c in coins.OfType<CurrencyQuantity>())
            if (c.Quantity > 0) Used.Add(new Part(null, c.Currency, c.Quantity * share, c.Quantity));
    }

    /// <summary>Expected actions to clear <paramref name="steps"/> steps when each action can clear one more with chance
    /// <paramref name="skip"/> while more than one is left.</summary>
    public static double ExpectedActions(int steps, double skip)
    {
        if (steps <= 1) return 1;
        double two = 0, one = 1;   // E(0), E(1)
        for (int k = 2; k <= steps; k++) { double e = 1 + (1 - skip) * one + skip * two; two = one; one = e; }
        return one;
    }

    static double Chance(ModifierStatNodes? n) => n == null ? 0 : Clamp01(n.Total.Value);
    static double Clamp01(double x) => double.IsNaN(x) ? 0 : Math.Clamp(x, 0, 1);
}
