using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Components.Inventories;
using GamesByMalcs.Melvor2.Components.ItemSales;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Agility;
using GamesByMalcs.Melvor2.Entities.Astrology;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Entities.Fishing;
using GamesByMalcs.Melvor2.Entities.Hunting;
using GamesByMalcs.Melvor2.Entities.Mining;
using GamesByMalcs.Melvor2.Entities.Thieving;
using GamesByMalcs.Melvor2.Entities.Woodcutting;

namespace Astrolabe.Course;

/// <summary>An action the player can be doing: a skill's action component plus what it is working on.</summary>
public sealed class ActionRef
{
    public string Entity { get; set; } = "";   // skill entity id, e.g. "melvor2:Woodcutting"
    public string Target { get; set; } = "";   // what is being done, e.g. a tree, recipe or enemy id
    public string Area { get; set; } = "";     // combat only: the area or dungeon id
    public string Label { get; set; } = "";    // "Woodcutting: Mahogany Tree"

    public override string ToString() => Label;
}

/// <summary>Reads what the player is doing and starts actions, skill by skill.</summary>
static class Starter
{
    /// <summary>Entity id of the pseudo action "sell from the bank".</summary>
    public const string SellEntity = "*sell";
    /// <summary>Entity id of the pseudo action "open from the bank" (chests, packs, clumps).</summary>
    public const string OpenEntity = "*open";

    /// <summary>Target of the pseudo action "train this skill the fastest way" (picks the action as you level).</summary>
    public const string BestTarget = "*best";
    /// <summary>Target of a "most GP" step; with <see cref="AnyEntity"/> it compares every skill.</summary>
    public const string GoldTarget = "*gold";
    public const string AnyEntity = "*any";

    /// <summary>Sells an item down to <paramref name="keep"/>. Locked stacks are never sold.</summary>
    public static string Sell(Game game, string itemId, int keep)
    {
        ItemSaleComponent? sale = game.Entities.GetAllObjects().SelectMany(e => e.Components.Values).OfType<ItemSaleComponent>().FirstOrDefault();
        if (sale == null) return "the bank could not be found";
        Item? item = Catalog.FindItem(game, itemId);
        if (item == null) return "item not found";
        IReadonlyItemStack? stack = sale.Inventory.Stacks.FirstOrDefault(st => st.Item == item && st.Quantity > 0);
        if (stack == null) return "";
        if (stack.IsLocked) return "the bank stack is locked";
        int sell = ((IInventory)sale.Inventory).GetQuantity(item) - Math.Max(0, keep);
        if (sell <= 0) return "";
        // The game's sale stats hook into its bonus tables until destroyed; the game destroys its own after a sale.
        var stats = sale.GetItemStats(item);
        try { sale.SellItem(item, stats, sell); }
        finally { stats.Destroy(); }
        return "";
    }

    /// <summary>
    /// Opens a chest or pack in the bank down to keep, with the game's own bank action. "" when that's done, else why
    /// it waits (a locked stack, its requirements, a full bank). opened: how many it opened.
    /// </summary>
    public static string Open(Game game, string itemId, int keep, out int opened)
    {
        opened = 0;
        BankEntity? bank = game.Entities.GetAllObjects().OfType<BankEntity>().FirstOrDefault();
        if (bank == null) return "the bank could not be found";
        Item? item = Catalog.FindItem(game, itemId);
        if (item == null) return "item not found";
        if (!item.Capabilities.TryGet<OpenableCapability>(out OpenableCapability? cap) || cap == null) return "it can't be opened";
        IReadonlyItemStack? stack = bank.Inventory.Stacks.FirstOrDefault(st => st.Item == item && st.Quantity > 0);
        if (stack == null) return "";
        if (stack.IsLocked) return "the bank stack is locked";
        if (cap.Requirements != null && !cap.Requirements.AreMet)
            return "needs " + string.Join(", ", cap.Requirements.Conditions.Where(c => !c.IsMet).Select(Catalog.Describe).Where(d => d.Length > 0));
        int n = ((IInventory)bank.Inventory).GetQuantity(item) - Math.Max(0, keep);
        if (n <= 0) return "";
        var res = bank.ItemOpening.OpenItem(item, n);
        opened = res.Count;
        return res.WasStopped ? "the bank is full" : "";
    }

    /// <summary>
    /// Open for Fastest XP or Most GP: open now, or once the step puts toolbelt gear from the bank in place (the Mage
    /// Tower's Fire Wizard Hat and Robes). "Nothing from the bank" leaves out what would use up a toolbelt item.
    /// </summary>
    static bool Doable(Game game, ActionChoice a, Funding funding) =>
        !a.LockedNow || (Toolbelt.Usable(game, a) && (funding != Funding.None || !Toolbelt.UsesConsumable(game, a.Ref)));

    /// <summary>Whether the item is a chest or pack the bank can open.</summary>
    public static bool Openable(Item item) => item.Capabilities.TryGet<OpenableCapability>(out OpenableCapability? cap) && cap != null;

    /// <summary>The action running right now, or null.</summary>
    public static ActionRef? Current(Game game)
    {
        ActionComponent? comp = game.ActionManager.ActiveActions.FirstOrDefault();
        IDescribedObject? what = comp?.CurrentDescription;
        if (comp == null || what == null) return null;

        var r = new ActionRef
        {
            Entity = comp.Entity.Id,
            Target = what.Id,
            Label = $"{comp.Entity.DisplayName}: {what.DisplayName.Text}",
        };
        if (comp is CombatActionComponent)
        {
            CombatAreasComponent? areas = Areas(comp.Entity);
            BaseCombatArea? area = areas?.CurrentArea?.Area;
            if (area != null)
            {
                r.Area = area.Id;
                if (area is Dungeon) r.Label = $"{comp.Entity.DisplayName}: {area.DisplayName}";
                else r.Label = $"{comp.Entity.DisplayName}: {what.DisplayName.Text} ({area.DisplayName})";
            }
        }
        return r;
    }

    public static ActionComponent? Component(Game game, ActionRef r)
    {
        if (!game.Entities.TryGetObjectById(r.Entity, out GameEntity? entity) || entity == null) return null;
        return entity.Components.Values.OfType<ActionComponent>().FirstOrDefault();
    }

    /// <summary>True when the player is doing exactly this action.</summary>
    public static bool IsRunning(Game game, ActionRef r)
    {
        ActionComponent? comp = Component(game, r);
        if (comp == null || !comp.IsStarted) return false;
        // Agility: the right course on a different path (Simple instead of Advanced) is not this step.
        if (comp is AgilityActionComponent ag && r.Area.Length > 0 && ag.CurrentPath is { } cp && cp.Course.Course.Id == r.Target)
            return cp.Path.Id == r.Area;
        string? now = comp.CurrentDescription?.Id;
        return now == r.Target || (r.Area.Length > 0 && now == r.Area);
    }

    /// <summary>Starts the action. Returns an empty string on success, or why it could not start.</summary>
    public static string Start(Game game, ActionRef r)
    {
        ActionComponent? comp = Component(game, r);
        if (comp == null) return "that skill is not in this game version";
        // Never past a lock: the game's calls below don't check requirements (its buttons do), so Course must.
        string shut = Catalog.Shut(game, r);
        if (shut.Length > 0)
        {
            if (IsRunning(game, r)) try { comp.TryStop(true); } catch { }
            return "locked: " + shut;
        }
        if (IsRunning(game, r)) return "";

        try
        {
            switch (comp)
            {
                case WoodcuttingActionComponent wc:
                    {
                        var tree = wc.Trees.FirstOrDefault(kv => kv.Key.Id == r.Target).Value;
                        if (tree == null) return "tree not found";
                        wc.SelectTree(tree);
                        break;
                    }
                case MiningActionComponent mi:
                    {
                        var rock = mi.Rocks.FirstOrDefault(kv => kv.Key.Id == r.Target).Value;
                        if (rock == null) return "rock not found";
                        mi.SelectRock(rock);
                        break;
                    }
                case FishingActionComponent fi:
                    {
                        var fish = fi.Recipes.FirstOrDefault(kv => kv.Key.Id == r.Target).Value;
                        if (fish == null) return "fishing spot not found";
                        fi.SelectRecipe(fish);
                        break;
                    }
                case ThievingActionComponent th:
                    {
                        var target = th.ActiveRecipes.FirstOrDefault(kv => kv.Key.Id == r.Target).Value;
                        if (target == null) return "thieving target not found";
                        th.TryStartActiveRecipe(target);
                        break;
                    }
                case HuntingActionComponent hu:
                    {
                        var animal = hu.Animals.FirstOrDefault(kv => kv.Key.Id == r.Target).Value;
                        if (animal == null) return "animal not found";
                        hu.SelectAnimal(animal);
                        hu.StartTracking();
                        break;
                    }
                case AgilityActionComponent ag:
                    {
                        var course = ag.Courses.FirstOrDefault(kv => kv.Key.Id == r.Target).Value;
                        if (course == null) return "course not found";
                        Finesse.PickPath(game, r);
                        ag.SelectCourse(course);
                        break;
                    }
                case AstrologyActionComponent ast:
                    {
                        var con = ast.ActiveConstellations.FirstOrDefault(kv => kv.Key.Id == r.Target).Value;
                        if (con == null) return "constellation not found";
                        ast.StudyConstellation(con);
                        break;
                    }
                case CombatActionComponent:
                    {
                        string why = StartCombat(comp.Entity, r);
                        if (why.Length > 0) return why;
                        break;
                    }
                default:
                    {
                        string why = StartCrafting(comp, r);
                        if (why.Length > 0) return why;
                        break;
                    }
            }
        }
        catch (Exception e) { return "the game refused: " + e.Message; }

        return IsRunning(game, r) ? "" : "it would not start (level, unlock or materials missing?)";
    }

    /// <summary>
    /// The actions that make the most GP per hour now: what they make at its sell price, minus what they use. Only
    /// actions you can do and whose inputs are in the bank. <paramref name="entityId"/> "*any": every skill.
    /// </summary>
    public static List<ActionRef> GoldFor(Game game, string entityId, Funding funding = Funding.Bank) =>
        GoldScored(game, entityId, funding).Select(x => x.Ref).ToList();

    /// <summary>Most GP's ranking with each action's GP per hour (of your own time when self-funded).</summary>
    public static List<(ActionRef Ref, double Gp)> GoldScored(Game game, string entityId, Funding funding = Funding.Bank)
    {
        PlanData? data = PlanData.Loaded;
        if (data == null) return new();
        Planner? self = funding is Funding.Self or Funding.BankThenSelf ? SelfPlanner(game, data) : null;
        var skills = Catalog.Skills(game).Where(s => entityId == AnyEntity ? !Gear.IsCombat(game, s.Id) : s.Id == entityId).ToList();
        var full = Catalog.Items(game).GroupBy(i => Catalog.Local(i.Id)).ToDictionary(g => g.Key, g => g.First().Id);
        // What the game would pay for one now: its sale stats hold your sell-price bonuses (base SellsFor doesn't).
        // Each item's stats are made once per ranking and destroyed straight away (they hook the game's modifiers).
        ItemSaleComponent? sale = game.Entities.GetAllObjects().SelectMany(e => e.Components.Values).OfType<ItemSaleComponent>().FirstOrDefault();
        var prices = new Dictionary<string, double>();
        double Price(string local)
        {
            if (prices.TryGetValue(local, out double known)) return known;
            double p = 0;
            if (full.TryGetValue(local, out string? id) && Catalog.FindItem(game, id) is { } it)
            {
                p = it.SellsFor?.Quantity ?? 0;
                if (sale != null)
                    try
                    {
                        var st = sale.GetItemStats(it);
                        try { p = st.PricePerItem.Value; } finally { st.Destroy(); }
                    }
                    catch { /* base price */ }
            }
            return prices[local] = p;
        }
        var scored = new List<(ActionRef Ref, double Gp)>();
        foreach (SkillChoice skill in skills)
        {
            var rates = data.Rates.Where(r => r.Skill == skill.Name || r.Skill == Catalog.Local(skill.Id))
                .GroupBy(r => Catalog.Local(r.Id[(r.Id.IndexOf(':') + 1)..])).ToDictionary(g => g.Key, g => g.First());
            foreach (ActionChoice a in skill.Actions.Where(a => Doable(game, a, funding)).DistinctBy(a => a.Ref.Target))
            {
                if (!rates.TryGetValue(Catalog.Local(a.Ref.Target), out var r)) continue;
                if ((funding is Funding.None or Funding.Self) && Toolbelt.UsesConsumable(game, a.Ref)) continue;
                double sales = r.Out.Sum(o => o.PerHour * Price(o.Item));
                // Smithing with the Sacrificial Anvil unlocked: Most GP sacrifices what it makes (its sale value, a
                // little more on average) instead of making and selling it.
                if (RewardModes.Unlocked(game, a.Ref) is { } anvil && RewardModes.IsAnvil(anvil)) sales *= RewardModes.Gain(anvil).Gp;
                double gp;
                switch (funding)
                {
                    case Funding.None:
                        if (r.In.Count > 0) continue;
                        gp = sales;
                        break;
                    case Funding.Self:
                        // GP per hour of your own time: sales over the hour of making plus the hours of gathering.
                        double ih = self!.InputHours(r);
                        if (double.IsInfinity(ih)) continue;
                        gp = sales / (1 + ih);
                        break;
                    case Funding.BankThenSelf:
                        if (BankFirst(game, r, sales, self!, full, Price) is not double mixed) continue;
                        gp = mixed;
                        break;
                    default:
                        if (r.In.Any(i => !full.TryGetValue(i.Item, out string? fid) || Queue.BankCount(game, fid) <= 0)) continue;
                        gp = sales - r.In.Sum(i => i.PerHour * Price(i.Item));
                        break;
                }
                if (gp > 0) scored.Add((a.Ref, gp));
            }
        }
        return scored.OrderByDescending(x => x.Gp).ToList();
    }

    /// <summary>A rate's GP or XP per hour of your own time, using the bank first (<see cref="Ingredients.BankFirst"/>).</summary>
    /// <param name="full">Item ids by their local id.</param>
    static double? BankFirst(Game game, PlanData.Rate r, double made, Planner planner, Dictionary<string, string> full, Func<string, double> price) =>
        Ingredients.BankFirst(made, r.In.Select(i => new Ingredients.Input(i.PerHour,
            r.Uses.FirstOrDefault(u => u.Item == i.Item)?.Start ?? 1,
            full.TryGetValue(i.Item, out string? id) ? Queue.BankCount(game, id) : 0,
            planner.GatherHours(i.Item), price(i.Item))).ToList());

    public static List<ActionRef> BestFor(Game game, string entityId, bool gold) => gold ? GoldFor(game, entityId) : BestFor(game, entityId);

    /// <summary>For a step: Most GP, train a technique (Agility), or Fastest XP.</summary>
    public static List<ActionRef> BestFor(Game game, string entityId, string target, Funding funding = Funding.Bank, bool rewardMode = false) =>
        target == GoldTarget ? GoldFor(game, entityId, funding)
        : target == Mastery.Target ? Mastery.For(game, entityId, funding)
        : target.StartsWith(Finesse.TechPrefix) ? Finesse.BestForTechnique(game, target[Finesse.TechPrefix.Length..])
        : BestFor(game, entityId, funding, rewardMode);

    public static List<ActionRef> BestFor(Game game, string entityId, Funding funding = Funding.Bank, bool rewardMode = false) =>
        BestScored(game, entityId, funding, rewardMode).Select(x => x.Ref).ToList();

    /// <summary>Fastest XP's ranking with each action's XP per hour (NaN where the plan has no rate: Thieving, Agility).</summary>
    /// <param name="rewardMode">The step uses the skill's other mode where unlocked (the Sacrificial Anvil's extra XP counts).</param>
    public static List<(ActionRef Ref, double Xp)> BestScored(Game game, string entityId, Funding funding = Funding.Bank, bool rewardMode = false)
    {
        // Thieving and Agility: rank by the game's live success chances instead of the plan's base rates (they use
        // nothing from the bank, so every funding choice allows them).
        if (Finesse.BestFor(game, entityId) is { } live) return live.Select(r => (r, double.NaN)).ToList();
        SkillChoice? skill = Catalog.Skills(game).FirstOrDefault(s => s.Id == entityId);
        if (skill == null) return new();
        var open = skill.Actions.Select((a, i) => (a, i)).Where(x => Doable(game, x.a, funding)).ToList();
        PlanData? data = PlanData.Loaded;
        if (data != null)
        {
            Planner? self = funding is Funding.Self or Funding.BankThenSelf ? SelfPlanner(game, data, SelfBuys) : null;
            var full = Catalog.Items(game).GroupBy(i => Catalog.Local(i.Id)).ToDictionary(g => g.Key, g => g.First().Id);
            var xp = new Dictionary<string, double>();
            var ins = new Dictionary<string, List<(string Item, double PerHour)>>();
            foreach (var r in data.Rates)
            {
                if (r.Skill != skill.Name && r.Skill != Catalog.Local(skill.Id)) continue;
                ins[Catalog.Local(r.Id[(r.Id.IndexOf(':') + 1)..])] = r.In;
                double v = r.Xp;
                if (funding == Funding.None && r.In.Count > 0) v = double.NaN;
                if (funding == Funding.BankThenSelf) v = BankFirst(game, r, r.Xp, self!, full, _ => 0) ?? double.NaN;
                else if (self != null)
                {
                    // XP per hour of your own time, gathering the ingredients counted in.
                    double ih = self.InputHours(r);
                    v = double.IsInfinity(ih) ? double.NaN : r.Xp / (1 + ih);
                }
                xp[Catalog.Local(r.Id[(r.Id.IndexOf(':') + 1)..])] = v;
            }
            if (funding == Funding.Bank)
            {
                // Only what the bank can feed now: an action whose ingredients aren't there would just fail to start
                // (Apple Pancake topped Cooking with no apples).
                open = open.Where(x => !ins.TryGetValue(Catalog.Local(x.a.Ref.Target), out var need)
                                       || need.All(n => full.TryGetValue(n.Item, out string? id) && Queue.BankCount(game, id) > 0)).ToList();
            }
            else if (funding == Funding.BankThenSelf)
                // What the bank feeds (actions the plan doesn't know rank last, as they do there) or gathering can.
                open = open.Where(x => !xp.TryGetValue(Catalog.Local(x.a.Ref.Target), out double v) || !double.IsNaN(v)).ToList();
            else
                // Only actions the plan knows and that fit the funding choice (no used-up toolbelt items either).
                open = open.Where(x => xp.TryGetValue(Catalog.Local(x.a.Ref.Target), out double v) && !double.IsNaN(v)
                                       && !Toolbelt.UsesConsumable(game, x.a.Ref)).ToList();
            double Xp((ActionChoice a, int i) x)
            {
                if (!xp.TryGetValue(Catalog.Local(x.a.Ref.Target), out double v)) return double.NaN;
                if (rewardMode && !double.IsNaN(v) && RewardModes.Unlocked(game, x.a.Ref) is { } m) v *= RewardModes.Gain(m).Xp;
                return v;
            }
            return open.Select(x => (x.a, x.i, Xp: Xp(x))).OrderByDescending(x => double.IsNaN(x.Xp) ? -1 : x.Xp)
                       .ThenByDescending(x => x.i).Select(x => (x.a.Ref, x.Xp)).ToList();
        }
        return funding == Funding.Bank ? open.OrderByDescending(x => x.i).Select(x => (x.a.Ref, double.NaN)).ToList() : new();
    }

    // A self-funded planner is costly to build (it prices every item); one per half minute is plenty.
    static readonly Planner?[] s_selfPlanner = new Planner?[2];
    static readonly DateTime[] s_selfPlannerAt = new DateTime[2];
    static readonly object?[] s_selfPlannerFor = new object?[2];

    /// <summary>Fastest XP's gathering may buy what no skill makes from the shop (Course's option, set by the queue).</summary>
    public static bool SelfBuys = true;

    /// <param name="buy">Buy what no skill makes from the shop (Fastest XP when allowed; never for Most GP, whose GP it would spend).</param>
    public static Planner SelfPlanner(Game game, PlanData data, bool buy = false)
    {
        int i = buy ? 1 : 0;
        if (s_selfPlanner[i] == null || s_selfPlannerFor[i] != game || DateTime.UtcNow - s_selfPlannerAt[i] > TimeSpan.FromSeconds(30))
        {
            s_selfPlanner[i] = new Planner(data, game, selfFunded: true, buy: buy);
            s_selfPlannerAt[i] = DateTime.UtcNow;
            s_selfPlannerFor[i] = game;
        }
        return s_selfPlanner[i]!;
    }

    /// <summary>The planner's rate for an action (null when the plan doesn't know it).</summary>
    public static PlanData.Rate? RateFor(Game game, PlanData data, ActionRef a)
    {
        SkillChoice? skill = Catalog.Skills(game).FirstOrDefault(s => s.Id == a.Entity);
        if (skill == null) return null;
        string target = Catalog.Local(a.Target);
        return data.Rates.FirstOrDefault(r => (r.Skill == skill.Name || r.Skill == Catalog.Local(skill.Id))
                                              && Catalog.Local(r.Id[(r.Id.IndexOf(':') + 1)..]) == target);
    }


    static CombatAreasComponent? Areas(GameEntity entity) =>
        entity.Components.Values.OfType<CombatAreasComponent>().FirstOrDefault();

    static string StartCombat(GameEntity entity, ActionRef r)
    {
        CombatAreasComponent? areas = Areas(entity);
        if (areas == null) return "combat areas not found";
        BaseCombatArea? area = areas.ActiveAreas.Keys.FirstOrDefault(a => a.Id == r.Area);
        switch (area)
        {
            case Dungeon d:
                areas.SelectDungeon(d);
                return "";
            case CombatArea ca:
                Enemy? enemy = ca.Enemies.FirstOrDefault(e => e.Id == r.Target);
                if (enemy == null) return "monster not found in that area";
                areas.SelectEnemy(ca, enemy);
                return "";
            default:
                return "combat area not found";
        }
    }

    // Every crafting skill (Smithing, Cooking, Firemaking, Crafting, Fletching, Herblore...) shares one generic base:
    // ActiveRecipes[recipe] -> SelectRecipe(active) -> StartCreating(). Generic, so reached by reflection.
    static string StartCrafting(ActionComponent comp, ActionRef r)
    {
        Type t = comp.GetType();
        PropertyInfo? recipesProp = t.GetProperty("ActiveRecipes", BindingFlags.Public | BindingFlags.Instance);
        MethodInfo? select = t.GetMethod("SelectRecipe", BindingFlags.Public | BindingFlags.Instance);
        MethodInfo? start = t.GetMethod("StartCreating", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes);
        if (recipesProp?.GetValue(comp) is not IDictionary recipes || select == null || start == null)
            return "this skill is not supported yet";

        object? active = null;
        foreach (DictionaryEntry kv in recipes)
            if (kv.Key is INamespacedObject key && key.Id == r.Target) { active = kv.Value; break; }
        if (active == null) return "recipe not found";

        select.Invoke(comp, new[] { active });
        start.Invoke(comp, null);
        return "";
    }
}
