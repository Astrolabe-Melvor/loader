using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GamesByMalcs.Melvor2;

namespace Astrolabe.Course;

/// <summary>
/// Queues as text to paste anywhere: "CRS1:" + base64 (older "AQ1:" codes still load) of a small JSON. Ids are written without their namespace
/// ("Woodcutting:MahoganyTree"), so the Astrolabe wiki can write the same codes from its planner. A queue with an "or"
/// goal, a condition, an "only N left" or currency goal, or bank-then-gather materials is written as "CRS2:" (Course 0.17 on): an older Course would
/// drop those parts and run the steps anyway, so it is made to refuse the code instead.
/// </summary>
/// <remarks>
/// Format: { "loop":false, "steps":[ { "a":"Skill:Action", "area":"Area", "g":"BankCount", "n":100,
/// "i":"Item", "s":"Skill", "l":1, "gp":"group", "gn":"group name", "f":"Self", "sell":false, "rm":true, "pr":"*best", "fo":"*heal", "li":"LitLantern,prayer:Radiance", "ld":"Loadout2", "ldn":"Melee", "we":"*best", "st":"*best", "be":"set id", "ben":"set name" } ] }. "f" (funding: Self, None or BankThenSelf),
/// "sell" (Most GP sells its output), "rm" (the recipe's other mode), a combat step's "pr" (prayers), "fo" (food), "li" (light: ids, "*only:" first for only those, or "*off"), "ld"/"ldn" (loadout id and name, or "*keep"), "we" and "st" (weapon and stance: "*best" or an id), and a skill step's "be"/"ben" (toolbelt set id and name) are written only when not the default, so older codes read as before. "a" is "Skill:*best" to train a skill, "*sell" to sell "i", "*open" to open "i" down to "n", "*bury" to bury "i" (or "*bones" for any) until "n" prayer points, "*shop:Purchase" to buy until the bank holds "n" of "i", "Skill:*slayer" for slayer tasks.
/// "Skill:*slayer:" and a master's full id: slayer tasks of that master only. A Course that doesn't know it reports an unknown action and loads the other steps.
/// CRS2 adds: "or":[{ "g","n","i","s" }] (more goals; "i" is the currency for g "Currency"), "if":[{ "k":"Level", "n":40,
/// "i":"Fishing", "v":"Other item", "lt":true }] (k: Level, BankCount, ItemVsItem or Currency; "lt": less than, else at
/// least) and "else":"wait" (left out: skip). In these a kind Course doesn't know makes the whole step unreadable, never
/// a step without it.
/// </remarks>
static class ShareCode
{
    const string Prefix = "CRS1:";
    const string OldPrefix = "AQ1:";
    const string Prefix2 = "CRS2:";

    /// <summary>What a queue needs a newer Course for, said wherever its code is copied.</summary>
    public const string NeedsNewer = "It uses \"or\" goals, conditions, newer goals or the newest Materials choice, so it only loads in Course 0.17 or newer.";

    /// <summary>What a queue with a Slayer tasks step for one master needs: an older Course leaves that step out.</summary>
    public const string NeedsNewerMaster = "It has a Slayer tasks step for one master, so it needs Course 0.17.1 or newer.";

    /// <summary>What the steps need a newer Course for, the newest version when several do; "" when any Course can load them.</summary>
    public static string Needs(IReadOnlyCollection<Step> steps) =>
        steps.Any(s => s.SlayerMaster.Length > 0) ? NeedsNewerMaster : NewParts(steps) ? NeedsNewer : "";

    /// <summary>The text looks like a share code (any version this Course reads).</summary>
    public static bool IsCode(string text) => text.StartsWith(Prefix) || text.StartsWith(Prefix2) || text.StartsWith(OldPrefix);

    /// <summary>The steps use something Course before 0.17 can't read.</summary>
    public static bool NewParts(IEnumerable<Step> steps) => steps.Any(s => s.Or.Count > 0 || s.OnlyIf.Count > 0 || s.Has(Goal.ItemLeft) || s.Has(Goal.Currency) || s.Funding == Funding.BankThenSelf);

    /// <summary>A queue as a code. With the game, a step's loadout also goes by its name, so another player's loadout of
    /// the same name is found; a toolbelt set goes by its name too, from <paramref name="belts"/> (else the queue's own).</summary>
    public static string Export(QueueState q, Game? game = null, IReadOnlyList<BeltSet>? belts = null)
    {
        var steps = new JsonArray();
        foreach (Step s in q.Steps)
        {
            var o = new JsonObject
            {
                ["a"] = s.IsSell ? Starter.SellEntity : s.IsOpen ? Starter.OpenEntity : s.IsBury ? PrayerCare.Entity : s.IsShop ? $"{ShopSource.Entity}:{Catalog.Local(s.Action.Target)}" : $"{Catalog.Local(s.Action.Entity)}:{(s.IsBest || s.IsSlayer ? s.Action.Target : Catalog.Local(s.Action.Target))}",
                ["g"] = s.Goal.ToString(),
                ["n"] = s.Amount,
            };
            if (s.Action.Area.Length > 0) o["area"] = Catalog.Local(s.Action.Area);
            if (s.Item.Length > 0) o["i"] = Catalog.Local(s.Item);
            if (s.Prayers is PrayerCare.Best or PrayerCare.None) o["pr"] = s.Prayers;
            if (s.Food is "*heal" or "*cheap" or "*best") o["fo"] = s.Food;
            if (s.Light.Length > 0) o["li"] = CombatSetup.LightToCode(s.Light);
            if (s.Gear.Length > 0)
            {
                o["ld"] = s.Gear == Gear.Keep ? s.Gear : Catalog.Local(s.Gear);
                if (s.Gear != Gear.Keep && game != null) o["ldn"] = Gear.Name(game, s.Gear);
            }
            if (s.Weapon.Length > 0) o["we"] = s.Weapon == CombatSetup.Best ? s.Weapon : Catalog.Local(s.Weapon);
            if (s.Stance.Length > 0) o["st"] = s.Stance == CombatSetup.Best ? s.Stance : Catalog.Local(s.Stance);
            if (s.Belt.Length > 0)
            {
                o["be"] = s.Belt;
                if ((belts ?? q.Belts).FirstOrDefault(b => b.Id == s.Belt) is { } set) o["ben"] = set.Name;
            }
            if (s.Skill.Length > 0) o["s"] = Catalog.Local(s.Skill);
            if (s.Group.Length > 0) { o["gp"] = s.Group; o["gn"] = s.GroupName; }
            if (s.Funding != Funding.Bank) o["f"] = s.Funding.ToString();
            if (!s.SellOutput) o["sell"] = false;
            if (s.UseRewardMode) o["rm"] = true;
            if (s.Opens != null)
            {
                o["o"] = $"{Catalog.Local(s.Opens.Entity)}:{Catalog.Local(s.Opens.Target)}";
                if (s.Opens.Area.Length > 0) o["oa"] = Catalog.Local(s.Opens.Area);
            }
            if (s.Or.Count > 0)
            {
                var goals = new JsonArray();
                foreach (StepGoal g in s.Or)
                {
                    var x = new JsonObject { ["g"] = g.Goal.ToString(), ["n"] = g.Amount };
                    if (g.Item.Length > 0) x["i"] = Catalog.Local(g.Item);
                    if (g.Skill.Length > 0) x["s"] = Catalog.Local(g.Skill);
                    goals.Add(x);
                }
                o["or"] = goals;
            }
            if (s.OnlyIf.Count > 0)
            {
                var conditions = new JsonArray();
                foreach (StepCondition c in s.OnlyIf)
                {
                    var x = new JsonObject { ["k"] = c.Kind.ToString(), ["n"] = c.Amount, ["i"] = Catalog.Local(c.Id) };
                    if (c.Other.Length > 0) x["v"] = Catalog.Local(c.Other);
                    if (c.Below) x["lt"] = true;
                    conditions.Add(x);
                }
                o["if"] = conditions;
                if (s.IfNot == IfNot.Wait) o["else"] = "wait";
            }
            steps.Add(o);
        }
        var root = new JsonObject { ["loop"] = q.Loop, ["steps"] = steps };
        return (NewParts(q.Steps) ? Prefix2 : Prefix) + Convert.ToBase64String(Encoding.UTF8.GetBytes(root.ToJsonString()));
    }

    /// <summary>A step as a code writes it, before its ids are looked up in the game: ids without their namespace,
    /// "" for a field the code leaves out, and the default where "g", "n", "f", "sell" or "rm" is missing or unreadable.
    /// Prayers, Food and Light are the step's own settings ("pr", "fo", "li"), "" when unknown. Gear is the loadout's id
    /// ("*keep" to leave it) and GearName its name ("ld", "ldn"); Weapon and Stance "*best" or an id ("we", "st"); Belt
    /// a toolbelt set's id and BeltName its name ("be", "ben"). Or, OnlyIf and Wait are "or", "if" and "else", null (and
    /// false) when the code has none.</summary>
    public sealed record CodeStep(string Action, Goal Goal, int Amount, Funding Funding, bool SellOutput, bool UseRewardMode,
        string Area, string Item, string Skill, string Group, string GroupName, string Opens, string OpensArea,
        string Prayers = "", string Food = "", string Light = "",
        string Gear = "", string GearName = "", string Weapon = "", string Stance = "", string Belt = "", string BeltName = "",
        IReadOnlyList<CodeGoal>? Or = null, IReadOnlyList<CodeCondition>? OnlyIf = null, bool Wait = false);

    public sealed record CodeGoal(Goal Goal, int Amount, string Item, string Skill);
    public sealed record CodeCondition(ConditionKind Kind, bool Below, int Amount, string Id, string Other);

    /// <summary>
    /// Reads a code's text; needs no game. Problem says why when the whole code can't be read. A step that can't be read
    /// (not an object, or a field of the wrong kind) is null, so the rest still load and it can be reported by number.
    /// </summary>
    public static (List<CodeStep?> Steps, string? Problem) Read(string code)
    {
        JsonNode? root = Root(code, out string? problem);
        if (problem != null) return (new(), problem);
        if ((root as JsonObject)?["steps"] is not JsonArray list) return (new(), "The code has no steps.");

        bool newer = code.Trim().StartsWith(Prefix2);
        var steps = new List<CodeStep?>();
        foreach (JsonNode? node in list)
        {
            try { steps.Add(node is JsonObject n ? ReadStep(n) : null); }
            catch (Exception) { steps.Add(null); }
        }
        return (steps, null);

        // A list in the code, at most "most" long: null when there is none, unreadable when any part of it is.
        static List<T>? Parts<T>(JsonObject n, string key, int most, Func<JsonObject, T> read)
        {
            if (n[key] == null) return null;
            if (n[key] is not JsonArray a || a.Count > most) throw new FormatException(key);
            return a.Count == 0 ? null : a.Select(x => read(x as JsonObject ?? throw new FormatException(key))).ToList();
        }

        static T Known<T>(string name) where T : struct, Enum =>
            Enum.TryParse(name, out T v) && Enum.IsDefined(v) ? v : throw new FormatException(name);

        static CodeGoal ReadGoal(JsonObject n)
        {
            Goal goal = Known<Goal>(Str(n, "g"));
            if (!StepGoal.CanBeExtra(goal)) throw new FormatException(goal.ToString());
            return new(goal, Int(n, "n", 1), Str(n, "i"), Str(n, "s"));
        }

        static CodeCondition ReadCondition(JsonObject n) =>
            new(Known<ConditionKind>(Str(n, "k")), Bool(n, "lt", false), Int(n, "n", 1), Str(n, "i"), Str(n, "v"));

        CodeStep ReadStep(JsonObject n) => new(
            Action: Str(n, "a"),
            Goal: newer ? Known<Goal>(Str(n, "g")) : Enum.TryParse(Str(n, "g"), out Goal g) ? g : Goal.UntilStops,
            Amount: Int(n, "n", 1),
            Funding: Enum.TryParse(Str(n, "f"), out Funding f) && Enum.IsDefined(f) ? f : Funding.Bank,
            SellOutput: Bool(n, "sell", true),
            UseRewardMode: Bool(n, "rm", false),
            Area: Str(n, "area"),
            Item: Str(n, "i"),
            Skill: Str(n, "s"),
            Group: Str(n, "gp"),
            GroupName: Str(n, "gn"),
            Opens: Str(n, "o"),
            OpensArea: Str(n, "oa"),
            Prayers: Str(n, "pr") is PrayerCare.Best or PrayerCare.None ? Str(n, "pr") : "",
            Food: Str(n, "fo") is "*heal" or "*cheap" or "*best" ? Str(n, "fo") : "",
            Light: Str(n, "li"),
            Gear: Str(n, "ld"),
            GearName: Str(n, "ldn"),
            Weapon: Str(n, "we"),
            Stance: Str(n, "st"),
            Belt: Str(n, "be"),
            BeltName: Str(n, "ben"),
            Or: Parts(n, "or", Step.MaxGoals - 1, ReadGoal),
            OnlyIf: Parts(n, "if", Step.MaxConditions, ReadCondition),
            Wait: Str(n, "else") == "wait");
    }

    /// <summary>Whether the queue a code came from loops ("loop"). Adding a code's steps to your queue leaves your own
    /// loop setting alone; saving the code as a new queue keeps the code's.</summary>
    public static bool Loops(string code) => Root(code, out _) is JsonObject o && Bool(o, "loop", false);

    static JsonNode? Root(string code, out string? problem)
    {
        problem = null;
        code = code.Trim();
        int skip = code.StartsWith(Prefix) || code.StartsWith(Prefix2) ? Prefix.Length : code.StartsWith(OldPrefix) ? OldPrefix.Length : -1;
        if (skip < 0 && System.Text.RegularExpressions.Regex.IsMatch(code, @"^CRS\d+:"))
        {
            problem = "This code is from a newer Course. Update Astrolabe to load it.";
            return null;
        }
        if (skip < 0) { problem = "That is not a Course code (they start with CRS1: or CRS2:)."; return null; }
        try { return JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(code[skip..]))); }
        catch { problem = "The code is damaged or incomplete."; return null; }
    }

    /// <summary>Reads a code and looks its ids up in the game. Steps the game does not know are reported, not added.</summary>
    public static (List<Step> Steps, List<string> Problems) Import(Game game, string code, IReadOnlyList<BeltSet>? belts = null)
    {
        var steps = new List<Step>();
        var problems = new List<string>();
        var (read, problem) = Read(code);
        if (problem != null) { problems.Add(problem); return (steps, problems); }

        var skills = Catalog.Skills(game);
        var items = Catalog.Items(game);
        string? ItemId(string local) => items.FirstOrDefault(i => Catalog.Local(i.Id) == local).Id;
        string ItemName(string id) => items.FirstOrDefault(i => i.Id == id).Name ?? id;
        SkillChoice? Skill(string local) => skills.FirstOrDefault(s => Catalog.Local(s.Id) == local || s.Name == local);

        // An item, skill or currency a goal or condition names: its id and name, or null (reported by the caller).
        (string Id, string Name)? ItemOf(string local) => ItemId(local) is { } id ? (id, ItemName(id)) : null;
        (string Id, string Name)? CurrencyOf(string local) => local.Length > 0 && Money.Find(game, local) is { } cur ? (cur.Id, cur.DisplayName.ToString()) : null;
        (string Id, string Name)? SkillOf(string local) =>
            game.LeveledEntities.OfType<GamesByMalcs.Melvor2.Entities.GameEntity>().FirstOrDefault(x => Catalog.Local(x.Id) == local) is { } e
                ? (e.Id, e.DisplayName.ToString()) : null;

        var groups = new Dictionary<string, string>();   // the code's group ids to new ones, so they never clash with yours
        for (int index = 0; index < read.Count; index++)
        {
            // One step that can't be read or looked up is reported and the rest still load.
            try
            {
                if (read[index] is CodeStep c) AddStep(c);
                else problems.Add($"Step {index + 1} could not be read");
            }
            catch (Exception) { problems.Add($"Step {index + 1} could not be read"); }
        }
        return (steps, problems);

        void AddStep(CodeStep n)
        {
            string a = n.Action;
            var step = new Step
            {
                Goal = n.Goal,
                Amount = n.Amount,
                Funding = n.Funding,
                SellOutput = n.SellOutput,
                UseRewardMode = n.UseRewardMode,
                Prayers = n.Prayers,
                Food = n.Food,
            };
            if (n.Light.Length > 0)
            {
                step.Light = CombatSetup.LightFromCode(game, n.Light, out string? unknown);
                if (unknown != null) problems.Add($"Unknown light source {unknown} (left out of that step's light)");
            }
            if (n.Group is { Length: > 0 } gp)
            {
                if (!groups.TryGetValue(gp, out string? id)) groups[gp] = id = Guid.NewGuid().ToString("N")[..8];
                step.Group = id;
                step.GroupName = n.GroupName;
            }

            // More goals and conditions first: a step missing one of them would run when or for as long as it shouldn't,
            // so it is left out.
            foreach (CodeGoal g in n.Or ?? Array.Empty<CodeGoal>())
            {
                var extra = new StepGoal { Goal = g.Goal, Amount = g.Amount };
                if (g.Goal is Goal.BankCount or Goal.MoreItems or Goal.ItemLeft or Goal.Currency)
                {
                    if ((g.Goal == Goal.Currency ? CurrencyOf(g.Item) : ItemOf(g.Item)) is not { } what)
                    {
                        problems.Add($"{n.Action}: unknown {(g.Goal == Goal.Currency ? "currency" : "item")} {g.Item} in one of its goals");
                        return;
                    }
                    (extra.Item, extra.ItemName) = what;
                }
                else if (g.Goal == Goal.Level)
                {
                    if (SkillOf(g.Skill) is not { } what) { problems.Add($"{n.Action}: unknown skill {g.Skill} in one of its goals"); return; }
                    (extra.Skill, extra.SkillName) = what;
                }
                step.Or.Add(extra);
            }
            foreach (CodeCondition c in n.OnlyIf ?? Array.Empty<CodeCondition>())
            {
                var about = c.Kind == ConditionKind.Level ? SkillOf(c.Id) : c.Kind == ConditionKind.Currency ? CurrencyOf(c.Id) : ItemOf(c.Id);
                var other = c.Kind == ConditionKind.ItemVsItem ? ItemOf(c.Other) : ("", "");
                if (about is not { } a1 || other is not { } a2)
                {
                    problems.Add($"{n.Action}: unknown {(about == null ? c.Id : c.Other)} in its conditions");
                    return;
                }
                step.OnlyIf.Add(new StepCondition { Kind = c.Kind, Below = c.Below, Amount = c.Amount, Id = a1.Id, Name = a1.Name, Other = a2.Item1, OtherName = a2.Item2 });
            }
            if (n.Wait) step.IfNot = IfNot.Wait;

            string itemLocal = n.Item;
            if (step.Goal == Goal.Currency)
            {
                if (CurrencyOf(itemLocal) is not { } cur) { problems.Add($"Unknown currency {itemLocal}"); return; }
                (step.Item, step.ItemName) = cur;
            }
            else if (step.Goal == Goal.Observed)
            {
                // "until you observe X": X is an Astrology observation, found on the action it opens ("o").
                string o = n.Opens;
                int oc = o.IndexOf(':');
                SkillChoice? os = oc > 0 ? Skill(o[..oc]) : null;
                string oarea = n.OpensArea;
                ActionChoice? opens = os?.Actions.FirstOrDefault(x => Catalog.Local(x.Ref.Target) == o[(oc + 1)..] && (oarea.Length == 0 || Catalog.Local(x.Ref.Area) == oarea));
                var ev = opens == null ? null : Catalog.Groups(game, opens.Ref).SelectMany(grp => grp.Conditions)
                    .OfType<GamesByMalcs.Melvor2.Entities.Astrology.Statistics.AstrologyEventStatisticCondition>()
                    .FirstOrDefault(cond => Catalog.Local(cond.Event.Id) == itemLocal);
                if (ev == null) { problems.Add($"Unknown observation {itemLocal}"); return; }
                step.Item = ev.Event.Id;
                step.ItemName = ev.Event.DisplayName.GetPluralText(1);
                step.Opens = opens!.Ref;
            }
            else if (a == PrayerCare.Entity && itemLocal == PrayerCare.AnyBones)
            {
                step.Item = PrayerCare.AnyBones;
                step.ItemName = "Any bones";
            }
            else if (itemLocal.Length > 0 && step.Goal is not (Goal.Technique or Goal.Knowledge or Goal.MinorNodes or Goal.MasteryRank))
            {
                string? id = ItemId(itemLocal);
                if (id == null) { problems.Add($"Unknown item {itemLocal}"); return; }
                step.Item = id;
                step.ItemName = ItemName(id);
            }

            if (a == PrayerCare.Entity)
            {
                step.Action = new ActionRef { Entity = PrayerCare.Entity, Label = step.Item == PrayerCare.AnyBones ? "Bury bones" : $"Bury {step.ItemName}" };
                steps.Add(step);
                return;
            }

            if (a == Starter.OpenEntity)
            {
                step.Action = new ActionRef { Entity = Starter.OpenEntity, Label = $"Open from bank: {step.ItemName}" };
                steps.Add(step);
                return;
            }

            if (a == Starter.SellEntity)
            {
                step.Action = new ActionRef { Entity = Starter.SellEntity, Label = $"Sell from bank: {step.ItemName}" };
                steps.Add(step);
                return;
            }

            if (a.StartsWith(ShopSource.Entity + ":"))
            {
                var p = ShopSource.ById(game, a[(ShopSource.Entity.Length + 1)..]);
                if (p == null) { problems.Add($"Unknown shop purchase in {a}"); return; }
                step.Action = ShopSource.Ref(p);
                steps.Add(step);
                return;
            }

            int colon = a.IndexOf(':');
            if (a == $"{Starter.AnyEntity}:{Starter.GoldTarget}")
            {
                step.Action = new ActionRef { Entity = Starter.AnyEntity, Target = Starter.GoldTarget, Label = "Most GP: any skill" };
                steps.Add(step);
                return;
            }
            SkillChoice? skill = colon > 0 ? Skill(a[..colon]) : null;
            string target = colon > 0 ? a[(colon + 1)..] : "";
            if (skill == null) { problems.Add($"Unknown skill in {a}"); return; }

            if (target == Starter.BestTarget)
                step.Action = new ActionRef { Entity = skill.Id, Target = Starter.BestTarget, Label = $"Train {skill.Name}" };
            else if (target == Slayer.Target)
                step.Action = new ActionRef { Entity = skill.Id, Target = Slayer.Target, Label = "Slayer tasks" };
            else if (Slayer.MasterOf(target) is { Length: > 0 } masterId)
            {
                var master = Slayer.Master(game, masterId);
                if (master == null) { problems.Add($"Unknown slayer master in {a}"); return; }
                step.Action = Slayer.MasterRef(skill.Id, master.Id, master.DisplayName.ToString());
            }
            else if (target == Starter.GoldTarget)
                step.Action = new ActionRef { Entity = skill.Id, Target = Starter.GoldTarget, Label = $"Most GP: {skill.Name}" };
            else if (target == Mastery.Target)
            {
                step.Action = new ActionRef { Entity = skill.Id, Target = Mastery.Target, Label = $"{skill.Name}: Mastery Guild tasks" };
                if (step.Goal == Goal.MasteryRank)
                {
                    var rank = Mastery.Guild(game, skill.Id) is { } guild ? Mastery.Ranks(guild).FirstOrDefault(r => Catalog.Local(r.Id) == itemLocal) : null;
                    if (rank == null) { problems.Add($"Unknown Mastery Guild rank {itemLocal} for {a}"); return; }
                    step.Item = rank.Id;
                    step.ItemName = rank.DisplayName.ToString();
                }
            }
            else if (target.StartsWith(Finesse.TechPrefix))
            {
                var tech = Finesse.Technique(game, target[Finesse.TechPrefix.Length..]);
                if (tech == null) { problems.Add($"Unknown technique in {a}"); return; }
                step.Action = Finesse.TechRef(skill.Id, tech);
                if (step.Goal == Goal.Technique) { step.Item = tech.Technique.Id; step.ItemName = tech.Technique.DisplayName.ToString(); }
            }
            else
            {
                string area = n.Area;
                ActionChoice? act = skill.Actions.FirstOrDefault(x => Catalog.Local(x.Ref.Target) == target && (area.Length == 0 || Catalog.Local(x.Ref.Area) == area));
                if (act == null) { problems.Add($"Unknown action {a}"); return; }
                step.Action = act.Ref;
            }

            // An agility course stopped at a technique level: the technique is "i".
            if (step.Goal == Goal.Technique && step.Item.Length == 0)
            {
                var tech = Finesse.CourseTechniques(game, step.Action).FirstOrDefault(t => Catalog.Local(t.Technique.Id) == itemLocal);
                if (tech == null) { problems.Add($"Unknown technique {itemLocal} for {a}"); return; }
                step.Item = tech.Technique.Id;
                step.ItemName = tech.Technique.DisplayName.ToString();
            }
            // Astrology knowledge and minor node goals: the constellation the step studies.
            if (step.Goal is Goal.Knowledge or Goal.MinorNodes)
            {
                var con = Queue.Constellation(game, step.Action);
                if (con == null) { problems.Add($"{a} is not a constellation to study"); return; }
                step.Item = step.Action.Target;
                step.ItemName = con.Constellation.DisplayName.ToString();
            }

            Gears(n, step);

            string skillLocal = n.Skill;
            if (step.Goal == Goal.Level)
            {
                SkillChoice? lv = skillLocal.Length > 0 ? Skill(skillLocal) : skill;
                var leveled = game.LeveledEntities.OfType<GamesByMalcs.Melvor2.Entities.GameEntity>()
                    .FirstOrDefault(e => Catalog.Local(e.Id) == (skillLocal.Length > 0 ? skillLocal : Catalog.Local(skill.Id)));
                step.Skill = leveled?.Id ?? lv?.Id ?? skill.Id;
                step.SkillName = leveled?.DisplayName.ToString() ?? lv?.Name ?? skill.Name;
            }
            steps.Add(step);
        }

        // A step's loadout (by name first, so another player's "Melee" is found, then by id), weapon, stance and
        // toolbelt set (by id, then by name for the same skill). What this game or character doesn't have is left at
        // its default and reported.
        void Gears(CodeStep n, Step step)
        {
            string label = n.Action;
            if (n.Gear == Gear.Keep) step.Gear = Gear.Keep;
            else if (n.Gear.Length > 0 || n.GearName.Length > 0)
            {
                var loadouts = Gear.Loadouts(game);
                Gear.Choice? l = (n.GearName.Length > 0 ? loadouts.FirstOrDefault(x => string.Equals(x.Name, n.GearName, StringComparison.OrdinalIgnoreCase)) : null)
                    ?? loadouts.FirstOrDefault(x => Catalog.Local(x.Id) == n.Gear);
                if (l != null) step.Gear = l.Id;
                else problems.Add($"{label}: no loadout {(n.GearName.Length > 0 ? n.GearName : n.Gear)} here, so it wears the combat default");
            }
            string? weaponId = null;
            if (n.Weapon == CombatSetup.Best) step.Weapon = n.Weapon;
            else if (n.Weapon.Length > 0)
            {
                weaponId = ItemId(n.Weapon);
                if (weaponId != null) step.Weapon = weaponId;
                else problems.Add($"{label}: unknown weapon {n.Weapon}, so it uses the loadout's own");
            }
            if (n.Stance == CombatSetup.Best) step.Stance = n.Stance;
            else if (n.Stance.Length > 0)
            {
                var stances = CombatSetup.Owned(game).Where(w => weaponId == null || w.Item.Id == weaponId).SelectMany(w => w.W.Type.Stances);
                if (stances.FirstOrDefault(x => Catalog.Local(x.Id) == n.Stance) is { } st) step.Stance = st.Id;
                else problems.Add($"{label}: stance {n.Stance} isn't one of your weapons', so it leaves the stance as is");
            }
            if (n.Belt.Length > 0)
            {
                BeltSet? set = belts?.FirstOrDefault(b => b.Id == n.Belt)
                    ?? (n.BeltName.Length > 0 ? belts?.FirstOrDefault(b => b.Skill == step.Action.Entity && string.Equals(b.Name, n.BeltName, StringComparison.OrdinalIgnoreCase)) : null);
                if (n.Belt == Belts.Leave) step.Belt = Belts.Leave;
                else if (set != null) step.Belt = set.Id;
                else problems.Add($"{label}: no toolbelt set {(n.BeltName.Length > 0 ? n.BeltName : n.Belt)} here, so the toolbelt is left as it is");
            }
        }
    }

    /// <summary>A field as text: a string as it is, a number as written, anything else (or missing) "".</summary>
    static string Str(JsonNode n, string key) => n[key] is JsonValue v
        ? v.TryGetValue(out string? t) ? t ?? "" : v.GetValueKind() is JsonValueKind.Number ? v.ToJsonString() : ""
        : "";

    /// <summary>A field as a whole number: a number (rounded, kept within int) or a number written as text; else the default.</summary>
    static int Int(JsonNode n, string key, int fallback)
    {
        if (n[key] is not JsonValue v) return fallback;
        double d;
        if (v.GetValueKind() is JsonValueKind.Number) d = v.GetValue<double>();
        else if (!(v.TryGetValue(out string? t) && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))) return fallback;
        return double.IsFinite(d) ? (int)Math.Clamp(Math.Round(d), int.MinValue, int.MaxValue) : fallback;
    }

    /// <summary>A field as true or false (also "true"/"false" as text); else the default.</summary>
    static bool Bool(JsonNode n, string key, bool fallback) => n[key] is JsonValue v
        ? v.GetValueKind() switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => v.TryGetValue(out string? t) && bool.TryParse(t, out bool b) ? b : fallback }
        : fallback;
}
