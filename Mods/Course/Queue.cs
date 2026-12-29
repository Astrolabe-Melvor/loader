using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Herblore;
using GamesByMalcs.Melvor2.EventBus;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Course;

public enum Goal
{
    UntilStops,   // until the action ends by itself (out of materials, bank full)
    BankCount,    // until the bank holds N of an item
    MoreItems,    // until N more of an item have been added since the step began
    Level,        // until a skill reaches a level
    Minutes,      // for N minutes
    Times,        // until the action has been done N times
    Gold,         // until you have N GP (Most GP steps)
    Technique,    // until an Agility technique (Item) reaches level N
    Observed,     // Astrology: until an observation (Item, an event) has been seen N times; it opens Opens
    Knowledge,    // Astrology: until the constellation studied (Item) has N knowledge
    MinorNodes,   // Astrology: until the constellation studied (Item) has enough knowledge to unlock minor node N
    MasteryRank,  // Mastery Guild tasks: until the skill's guild reaches the rank (Item)
    JournalLevel, // Hunting: until the hunted animal's journal entry reaches level N
    ItemLeft,     // until only N of an item are left (in the bank, plus ammo worn)
    Currency,     // until you have N of a currency other than GP (Item, its id): Slayer Coins, Prayer Points
}

/// <summary>Most GP and Fastest XP: what the picked actions may use from the bank.</summary>
public enum Funding
{
    Bank,      // anything whose ingredients are in the bank
    None,      // only actions that use nothing (gathering, thieving...)
    Self,      // gather the ingredients first, then make; your existing stock is left alone
    BankThenSelf,   // use the ingredients in the bank, and gather more when they run out
}

/// <summary>Thieving and Agility: what a queue step does when the bank runs out of the healing food it may use.</summary>
public enum FoodOut
{
    KeepGoing,   // carry on; the game auto-eats the selected bonus food
    NextStep,    // stop the step and move on
    MakeMore,    // make more healing food in steps put before this one, then come back
    Idle,        // stop and do the idle action until there is healing food again, then come back
}

public sealed class Step
{
    public ActionRef Action { get; set; } = new();
    /// <summary>The step's first goal. Goal to ItemName below (and StartCount and Held) read and write it, so a step
    /// with one goal is used and saved as it always was.</summary>
    [JsonIgnore] public StepGoal First { get; } = new();
    public Goal Goal { get => First.Goal; set => First.Goal = value; }
    public int Amount { get => First.Amount; set => First.Amount = value; }
    public string Skill { get => First.Skill; set => First.Skill = value; }
    public string SkillName { get => First.SkillName; set => First.SkillName = value; }
    public string Item { get => First.Item; set => First.Item = value; }
    public string ItemName { get => First.ItemName; set => First.ItemName = value; }
    /// <summary>More goals: the step ends when any of its goals is met.</summary>
    public List<StepGoal> Or { get; set; } = new();
    /// <summary>Conditions that must all hold when the step's turn comes; else it does <see cref="IfNot"/>.</summary>
    public List<StepCondition> OnlyIf { get; set; } = new();
    public IfNot IfNot { get; set; }
    public const int MaxGoals = 4, MaxConditions = 4;
    /// <summary>Every goal, the first one first.</summary>
    [JsonIgnore] public IEnumerable<StepGoal> Goals => Or.Prepend(First);
    /// <summary>Whether any of its goals is this kind.</summary>
    public bool Has(Goal goal) => First.Goal == goal || Or.Any(g => g.Goal == goal);
    /// <summary>Whether any goal counts an item coming into the bank.</summary>
    [JsonIgnore] public bool CountsItems => Has(Goal.BankCount) || Has(Goal.MoreItems);
    /// <summary>Loadout to wear: "" = the skill's gear set from Options, "*keep" = leave it, else a game loadout id.</summary>
    public string Gear { get; set; } = "";
    /// <summary>Combat only. Weapon: "" = the loadout's own, "*best" = best you own against the monster, else an item id.</summary>
    public string Weapon { get; set; } = "";
    /// <summary>Combat only. Stance: "" = leave as is, "*best" = best for the weapon, else a stance id (Slash, Crush...).</summary>
    public string Stance { get; set; } = "";
    /// <summary>Combat only. Light in dark areas: "" = automatic (Options), "*off" = none, else item ids (and
    /// "prayer:" ids) always put on together, comma separated; automatic fills any gap unless it starts "*only:".</summary>
    public string Light { get; set; } = "";
    /// <summary>Combat only. Prayers: "" = the loadout's own, "*best" = the best for the fight (Chart's answer, else a
    /// rule of thumb), "*off" = none.</summary>
    public string Prayers { get; set; } = "";
    /// <summary>Combat only. Food: "" = as it is (the loadout's), "*heal" = the biggest heal, "*cheap" = the cheapest per HP,
    /// "*best" = the best food you have for the fight (Chart).</summary>
    public string Food { get; set; } = "";
    /// <summary>Skills: a toolbelt set (its id) to put on when the step starts; "" = leave the toolbelt as it is.</summary>
    public string Belt { get; set; } = "";
    /// <summary>Observed goal: the action the observation opens (Moonlit Stream for an Ameria observation).</summary>
    public ActionRef? Opens { get; set; }
    /// <summary>
    /// Steps added together to reach one thing (a plan, or a locked step with what opens it) share a group: they stay
    /// together and in order, and a run inside them starts from the group's first step. "" = not in a group.
    /// </summary>
    public string Group { get; set; } = "";
    public string GroupName { get; set; } = "";

    // Progress, saved so a game restart picks up where it was.
    public bool Begun { get; set; }
    public bool Done { get; set; }
    /// <summary>Set by "Run from here": the queue went past it without running it. Still counts as behind the queue.</summary>
    public bool PassedOver { get; set; }
    /// <summary>It was running (or had run) when "Run from here" passed over it: stopped early, not "not run".</summary>
    public bool PassedAfterStart { get; set; }
    public int StartCount { get => First.StartCount; set => First.StartCount = value; }
    /// <summary>Its conditions held when its turn came: they aren't checked again.</summary>
    public bool Cleared { get; set; }
    public DateTime StartedUtc { get; set; }
    /// <summary>Times goal: actions (kills, slayer tasks) done while this was the step the queue was on. Counted as
    /// they happen and saved, so a game restart or going to the title screen carries on from the same count.</summary>
    public long TimesDone { get; set; }
    /// <summary>More-items goal while the queue is paused: what it had gained at Pause, so items that come in
    /// meanwhile don't count. Null while it runs.</summary>
    public int? Held { get => First.Held; set => First.Held = value; }
    /// <summary>Deaths while this was the step the queue was on (any skill that can kill you). Saved like the Times
    /// count; Options decide what happens at the limit.</summary>
    public int Deaths { get; set; }

    /// <summary>Reached its goal (not skipped, not passed over by "Run from here").</summary>
    [JsonIgnore] public bool Finished { get; set; }
    [JsonIgnore] public string State { get; set; } = "";
    /// <summary>How a step that is over ended ("skipped", "stopped", ...), saved so a restart or Undo doesn't turn it
    /// into a plain "done".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ended { get => Done && State.Length > 0 ? State : null; set => State = value ?? ""; }
    [JsonIgnore] public bool Waiting { get; set; }
    [JsonIgnore] public double RetryAt { get; set; }
    [JsonIgnore] public double BeltCheckAt { get; set; }
    [JsonIgnore] public double ShutCheckAt { get; set; }
    [JsonIgnore] public double RefillWindowStart { get; set; }
    [JsonIgnore] public int Refills { get; set; }
    [JsonIgnore] public double LastRestart { get; set; }
    [JsonIgnore] public int Restarts { get; set; }
    [JsonIgnore] public int Tries { get; set; }
    [JsonIgnore] public int DeathsNoted { get; set; }
    [JsonIgnore] public string LastLoss { get; set; } = "";
    /// <summary>A dungeon step "until it stops by itself": the game finished a run of it (it would start the next itself).</summary>
    [JsonIgnore] public bool RunEnded { get; set; }

    [JsonIgnore] public ActionRef? Resolved { get; set; }      // "train a skill": the action picked right now
    [JsonIgnore] public double BestCheckAt { get; set; }
    /// <summary>A Mastery step: the guild task it is working on (to note when it finishes).</summary>
    [JsonIgnore] internal Mastery.Pick? MasteryTask { get; set; }
    [JsonIgnore] public Dictionary<string, double> FailedUntil { get; } = new();

    [JsonIgnore] public bool IsSell => Action.Entity == Starter.SellEntity;
    [JsonIgnore] public bool IsOpen => Action.Entity == Starter.OpenEntity;
    /// <summary>Bury bones from the bank until you have Amount prayer points (Item: one kind of bone, or any).</summary>
    [JsonIgnore] public bool IsBury => Action.Entity == PrayerCare.Entity;
    /// <summary>Buy from the shop (Action.Target is the purchase id) until the bank holds Amount of Item.</summary>
    [JsonIgnore] public bool IsShop => Action.Entity == ShopSource.Entity;
    /// <summary>Done from the bank or the shop in a moment (sell, open, bury, buy), not an action that runs.</summary>
    [JsonIgnore] public bool IsErrand => IsSell || IsOpen || IsBury || IsShop;
    /// <summary>Fight slayer tasks, master after master (Action.Entity is the combat skill).</summary>
    [JsonIgnore] public bool IsSlayer => Action.Target == Slayer.Target;
    [JsonIgnore] public bool IsBest => Action.Target == Starter.BestTarget || Action.Target == Starter.GoldTarget || IsTech || IsMastery;
    /// <summary>Works on the skill's Mastery Guild tasks, quickest points first (Resolved is the action for the task it's on).</summary>
    [JsonIgnore] public bool IsMastery => Action.Target == Mastery.Target;
    /// <summary>Train an Agility technique: the course and path giving it the most XP, switching as it levels.</summary>
    [JsonIgnore] public bool IsTech => Action.Target.StartsWith(Finesse.TechPrefix);
    [JsonIgnore] public bool IsGold => Action.Target == Starter.GoldTarget;
    /// <summary>Most GP steps: sell what the action makes as it comes in (never locked bank stacks).</summary>
    public bool SellOutput { get; set; } = true;
    /// <summary>Most GP and Fastest XP: what the picked actions may use from the bank.</summary>
    public Funding Funding { get; set; }
    /// <summary>Self-funded: bank stock of each ingredient when the step started using it. Making stops there.</summary>
    public Dictionary<string, int> Reserve { get; set; } = new();
    /// <summary>Put in by a self-funded step to gather its ingredients; removed once done, at the next round.</summary>
    public bool Gather { get; set; }
    /// <summary>What it does when the bank has too few of an ingredient (item and Times goals).</summary>
    public WhenShort WhenShort { get; set; }
    /// <summary>A recovery step: put in to get the shortfall of the step after it, removed once done and that step runs again
    /// (<see cref="Recovery.Spent"/>).</summary>
    public bool Recovers { get; set; }
    /// <summary>Recoveries since an action of this step was last done (<see cref="Recovery.GivenUp"/>).</summary>
    public int Recoveries { get; set; }
    /// <summary>Short with no recovery to be had: when to look again.</summary>
    [JsonIgnore] public double RecoverAt { get; set; }
    /// <summary>What it is out of and why it can't get more, "" when it isn't short.</summary>
    [JsonIgnore] public string ShortWhy { get; set; } = "";
    /// <summary>Smithing and Beastcrafting: use the recipe's other mode (Sacrificial Anvil, Astral Offerings) where
    /// unlocked. Never for steps that count items. Most GP uses the anvil without asking.</summary>
    public bool UseRewardMode { get; set; }
    [JsonIgnore] public double FoodWindowStart { get; set; }
    [JsonIgnore] public int FoodRuns { get; set; }
    /// <summary>Stopped for want of healing food (<see cref="FoodOut.Idle"/>): starts again once there is some.</summary>
    [JsonIgnore] public bool FoodWait { get; set; }
    /// <summary>Rounds of gathering per action and task (<see cref="Ingredients.TooMany"/>).</summary>
    [JsonIgnore] public Dictionary<string, (double Start, int Count)> GatherRounds { get; } = new();
    /// <summary>The action to run: the step's own, or for "train a skill" the one picked for now.</summary>
    [JsonIgnore] public ActionRef Effective => IsBest || IsSlayer ? Resolved ?? Action : Action;
    /// <summary>A whole dungeon (its area is also its target), not one monster. Only combat sets an area that can match
    /// its target (an agility path's id is never its course's).</summary>
    [JsonIgnore] public bool IsDungeon => Action.Area.Length > 0 && Action.Area == Action.Target;
    /// <summary>What the Times goal counts: finished tasks for a Slayer tasks step, finished runs of this dungeon for a
    /// dungeon, else the skill's actions (kills in combat).</summary>
    [JsonIgnore] public string CountKey => IsSlayer ? Slayer.DoneKey : IsDungeon ? Queue.DungeonRunKey + Action.Area : Action.Entity;

    /// <summary>What ends the step, in words; several goals joined with "or".</summary>
    public string GoalText() =>
        IsSell ? $"keep {Amount:N0}, sell the rest"
        : IsOpen ? Amount > 0 ? $"keep {Amount:N0}, open the rest" : "open them all"
        : IsBury ? $"until {Amount:N0} prayer points"
        : OrText(Goals.Select(g => g.Text(this)));

    /// <summary>"until 100 Yew Log in the bank or 3 more Eagle Nest": "until" once for goals in a row that share it.</summary>
    static string OrText(IEnumerable<string> goals)
    {
        string all = "";
        bool until = false;
        foreach (string goal in goals)
        {
            bool now = goal.StartsWith("until ", StringComparison.Ordinal);
            all += (all.Length > 0 ? " or " : "") + (now && until ? goal[6..] : goal);
            until = now;
        }
        return all;
    }

    /// <summary>"only if Fishing is level 40 or higher, else it waits", or "" with no conditions.</summary>
    public string ConditionText() => OnlyIf.Count == 0 ? ""
        : $"only if {string.Join(" and ", OnlyIf.Select(c => c.Text()))}, else {(IfNot == IfNot.Wait ? "it waits" : "it is skipped")}";

    /// <summary>A Times goal in the goal list: what it counts for a dungeon, a monster, or anything else.</summary>
    public static string TimesGoalLabel(bool dungeon, bool combat) =>
        dungeon ? "this many runs are done" : combat ? "this many kills are done" : "it is done";

    /// <summary>The unit after a Times goal's amount: slayer tasks, dungeon runs, or times.</summary>
    public static string TimesUnit(bool slayer, bool dungeon) => slayer ? "tasks" : dungeon ? "runs" : "times";

    public Step Copy() => new()
    {
        Action = Action, Goal = Goal, Amount = Amount, Skill = Skill, SkillName = SkillName, Item = Item, ItemName = ItemName, Opens = Opens, Group = Group, GroupName = GroupName, Gear = Gear, Weapon = Weapon, Stance = Stance, Light = Light, Prayers = Prayers, Food = Food, Belt = Belt, SellOutput = SellOutput, Funding = Funding, UseRewardMode = UseRewardMode, WhenShort = WhenShort,
        Or = Or.Select(g => g.Copy()).ToList(), OnlyIf = OnlyIf.Select(c => c.Copy()).ToList(), IfNot = IfNot,
    };

    /// <summary>Time away runs on a clock of its own, hours ahead: times noted on it would hold the step up after.</summary>
    internal void ClockChanged()
    {
        RetryAt = BestCheckAt = BeltCheckAt = ShutCheckAt = LastRestart = RecoverAt = 0;
        // A window from 0 isn't over until the clock is past its length, so what it counts starts again too.
        RefillWindowStart = FoodWindowStart = 0;
        Refills = FoodRuns = 0;
        FailedUntil.Clear();
    }

    public void Reset()
    {
        Begun = Done = PassedOver = PassedAfterStart = Waiting = Finished = Cleared = false;
        State = "";
        TimesDone = 0;
        foreach (StepGoal g in Goals) g.Held = null;
        Deaths = DeathsNoted = 0;
        LastLoss = "";
        RunEnded = false;
        Restarts = Tries = Recoveries = 0;
        RetryAt = LastRestart = BestCheckAt = RecoverAt = 0;
        ShortWhy = "";
        Resolved = null;
        MasteryTask = null;
        FailedUntil.Clear();
        Reserve.Clear();
        GatherRounds.Clear();
    }
}

public sealed class QueueState
{
    public string Name { get; set; } = "";
    public List<Step> Steps { get; set; } = new();
    /// <summary>What of its file this version couldn't read ("2 steps"), "" when it read all of it.</summary>
    [JsonIgnore] public string Unread { get; set; } = "";
    /// <summary>The Mastery tab's Materials: what its times count, and what Queue to next rank gives its step.</summary>
    public Funding MasteryFunding { get; set; } = Funding.BankThenSelf;
    public bool Running { get; set; }
    /// <summary>When Pause was pressed (or the queue paused itself); null when it isn't paused. Resume carries on from
    /// there: the step keeps its count, its timer leaves out the paused time.</summary>
    public DateTime? PausedUtc { get; set; }
    public bool Loop { get; set; }
    /// <summary>Done while a step waits for materials and after the queue ends. Null: leave the game as it is.</summary>
    public ActionRef? Idle { get; set; }

    public bool Alerts { get; set; } = true;      // sound and taskbar flash when it finishes or gets stuck
    public bool FoodGuard { get; set; } = true;   // a combat step whose food runs out puts on other food from the bank
    /// <summary>In any fight: eat the selected food before one of the monster's biggest hits could knock you out ahead of
    /// the game's auto-eat, or, with <see cref="FightHealBelow"/>, only at or below <see cref="FightFloor"/>.</summary>
    public bool FightHeal { get; set; } = true;
    /// <summary>Heal in fights only at or below <see cref="FightFloor"/> percent HP.</summary>
    public bool FightHealBelow { get; set; }
    /// <summary>The HP percent for <see cref="FightHealBelow"/> (0 reads as 50).</summary>
    public int FightFloor { get; set; } = 50;
    /// <summary>In fights, keep the selected bonus food on and heal with food under Heals with.</summary>
    public bool FightKeepBonus { get; set; } = true;
    public bool AmmoSwap { get; set; } = true;    // a combat step whose ammo runs out puts on more from the bank
    public bool BankGuard { get; set; } = true;   // pause when the bank is full
    public int DeathLimit { get; set; } = 3;      // deaths on one step before Course acts (0: never)
    public bool DeathPause { get; set; }          // at the limit: pause the queue (else skip the step)
    public bool Hud { get; set; } = true;         // show the current step in a corner of the screen
    public bool PageButton { get; set; } = true;   // a Queue button on the game's skill pages
    public bool RemoveFinished { get; set; }      // take steps off the list once they reach their goal (not while looping): every queue's default
    /// <summary>This queue's own choice for taking finished steps off (null: the default above). Saved with the queue.</summary>
    public bool? RemoveHere { get; set; }
    /// <summary>A saved queue to load and start when this one ends ("" = none: the idle action). Saved with the queue.</summary>
    public string Then { get; set; } = "";
    /// <summary>When a step starts its action, the game shows that skill's page (watch the queue play).</summary>
    public bool FollowView { get; set; }
    /// <summary>Finished steps come off this queue: its own choice, else the default.</summary>
    [JsonIgnore] public bool RemovesFinished => RemoveHere ?? RemoveFinished;
    public float HudX { get; set; } = -1;          // panel position, -1 = default spot (top-left, beside the logo)
    public float HudY { get; set; } = -1;
    /// <summary>Panel position as a share of the free screen (0 left/top, 1 right/bottom), -1 = not set; replaces HudX/HudY.</summary>
    public float HudFx { get; set; } = -1;
    public float HudFy { get; set; } = -1;
    public bool HudMin { get; set; }              // folded to one line
    public bool AutoGear { get; set; } = true;    // swap loadouts when a combat step starts
    /// <summary>Entity id to game loadout id; only the combat entity is used (steps left on "combat default").</summary>
    public Dictionary<string, string> SkillGear { get; set; } = new();
    /// <summary>Loadout id to the weapon it held before a step swapped it ("" = none), so it can be put back.</summary>
    public Dictionary<string, string> WeaponRestore { get; set; } = new();
    /// <summary>Same for the offhand (a two-handed weapon pushes it into the bank).</summary>
    public Dictionary<string, string> OffhandRestore { get; set; } = new();
    /// <summary>"loadout|slot" to the item that slot held before a step changed it (the slayer gauntlet's gloves).</summary>
    public Dictionary<string, string> SlotRestore { get; set; } = new();
    /// <summary>Light prayers Course turned on for a dark area, to turn off again in a lit one or at the end.</summary>
    public HashSet<string> LightPrayers { get; set; } = new();
    /// <summary>Prayer slot id to the prayer it held ("" = none) before a step changed it, so it can be put back.</summary>
    public Dictionary<string, string> PrayerRestore { get; set; } = new();
    /// <summary>While prayers are on in a fight, keep prayer points up by burying bones from the bank.</summary>
    public bool BuryBones { get; set; } = true;
    public bool SlayerGauntlet { get; set; } = true;   // wear a slayer gauntlet when the monster is a slayer task
    /// <summary>Fights in dark areas: put on light you own (toolbelt, glowing food, lanterns and light gear) to match the darkness.</summary>
    public bool Light { get; set; } = true;
    /// <summary>Monsters (enemy ids) to reroll whenever a master gives them as a task.</summary>
    public HashSet<string> SlayerSkip { get; set; } = new();
    /// <summary>Masters (ids) whose tasks are extended as soon as they are given.</summary>
    public HashSet<string> SlayerExtend { get; set; } = new();
    /// <summary>Rerolls and extensions never take slayer coins below this.</summary>
    public long SlayerReserve { get; set; }
    /// <summary>Reroll tasks in areas you can't enter yet.</summary>
    public bool SlayerRerollLocked { get; set; }
    /// <summary>Apply the reroll and extend rules all the time, not only while a Slayer tasks step runs.</summary>
    public bool SlayerAlways { get; set; }
    /// <summary>Thieving and Agility steps (with no toolbelt set of their own) wear the best gear you own for them.</summary>
    public bool FinesseGear { get; set; } = true;
    /// <summary>While thieving or doing agility: keep the skill's buff food selected, and eat healing food when HP gets low.</summary>
    public bool FinesseFood { get; set; } = true;
    /// <summary>Also heal when HP drops below this percent (always when one failure could take the rest).</summary>
    public int FinesseFloor { get; set; } = 30;
    /// <summary>Toolbelt sets per skill, made in the Toolbelts tab.</summary>
    public List<BeltSet> Belts { get; set; } = new();
    /// <summary>Food (item ids) never used for thieving and agility: not as bonus food, not to heal.</summary>
    public HashSet<string> FoodSkip { get; set; } = new();
    /// <summary>Other skills' bonus food (combat) it may heal with; kept for its own skill otherwise.</summary>
    public HashSet<string> FoodAllow { get; set; } = new();
    /// <summary>Heal with the biggest heal first instead of the cheapest per HP.</summary>
    public bool HealBiggestFirst { get; set; }
    [JsonIgnore] internal Finesse.FoodRules FoodRules => new(FoodSkip, FoodAllow, HealBiggestFirst);
    /// <summary>What a thieving or agility step does when the healing food it may use runs out.</summary>
    public FoodOut FoodOut { get; set; }
    /// <summary>For <see cref="FoodOut.MakeMore"/>: the food to make (item id), "" = the cheapest per HP you can make.</summary>
    public string FoodMake { get; set; } = "";
    public int FoodMakeAmount { get; set; } = 500;
    /// <summary>For <see cref="FoodOut.MakeMore"/>: gather every ingredient instead of using what's in the bank.</summary>
    public bool FoodSelfFund { get; set; }
    /// <summary>Fastest XP gathering its own ingredients buys what no skill makes from the shop (earning the GP first).</summary>
    public bool SelfBuys { get; set; } = true;
    /// <summary>Ways Plan an item doesn't use (<see cref="Planner.AvoidKinds"/> keys).</summary>
    public HashSet<string> PlanAvoid { get; set; } = new();
    /// <summary>A step that is short of an ingredient gets more, then carries on (steps can choose otherwise).</summary>
    public bool Recover { get; set; } = true;
    /// <summary>Ways a recovery and "Make what it needs first" don't use, as <see cref="PlanAvoid"/>. Null in a queue
    /// file without it: loading one starts it as a copy of that.</summary>
    public HashSet<string>? RecoverAvoid { get; set; }
    /// <summary>Turn on a waiting rare event bonus (Aurora and the like) for the skill a step is training.</summary>
    public bool RareEvents { get; set; } = true;
    /// <summary>History keeps this many lines (in the tab and on disk); older ones are dropped.</summary>
    public int HistoryLimit { get; set; } = 2000;
    /// <summary>Kinds of history line to highlight (see <see cref="Queue.HistoryKinds"/>).</summary>
    public HashSet<string> HistoryFlags { get; set; } = new() { "skipped", "paused", "failed" };
    /// <summary>Highlighted lines you've looked at ("time|text"), so they stop counting.</summary>
    public HashSet<string> HistorySeen { get; set; } = new();
    /// <summary>"entity|recipe" to the reward mode it had before a step changed it ("" = none), so it can be put back.</summary>
    public Dictionary<string, string> RewardRestore { get; set; } = new();
    /// <summary>Mastery steps fishing pick the priority fish and bait that help their task (put back after).</summary>
    public bool MasteryTune { get; set; } = true;
    /// <summary>While the queue runs, Course does open Mastery Guild "equip this item" tasks (puts your gear back).</summary>
    public bool MasteryEquip { get; set; } = true;
    /// <summary>After an equip task, Chart (when installed) simulates the fight you're in; an upgrade stays on.</summary>
    public bool KeepUpgrades { get; set; } = true;
    /// <summary>"bait" and "prio|spot" to what was set before a Mastery step changed it ("" = none), to put back.</summary>
    public Dictionary<string, string> FishRestore { get; set; } = new();
    /// <summary>Hunting steps put on the best trap (or go trapless), and bait for guild tasks that need it (put back after).</summary>
    public bool HuntTune { get; set; } = true;
    /// <summary>"trap|animal" and "bait|animal" to what was set before a step changed it, to put back.</summary>
    public Dictionary<string, string> HuntRestore { get; set; } = new();
}

public sealed record HistoryEntry(DateTime Time, string Text);

/// <summary>Runs the steps one at a time, in order. Checked twice a second from the loader's frame event.</summary>
sealed class Queue
{
    static readonly JsonSerializerOptions s_json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    const double RetryWait = 20;   // seconds between tries while a step waits

    readonly string _folder;
    readonly Action<string> _log;
    string _character = "";
    double _nextCheck;
    Game? _game;

    // ---- while the game is closed ----
    // The game catches up on time away by running its ticks on a worker thread with the screen paused. A tick
    // listener (OfflineTicker) runs the queue then too, every two game seconds, on that thread. Anything that would
    // touch the screen (alerts, window refreshes) waits until the game is back; times use the game time being
    // simulated, so "for 30 minutes" and history times come out right.
    int _mainThread = -1;   // the thread frames run on; set from the first frame or the game screen appearing
    readonly object _gate = new();
    bool _offline, _wasOffline, _hadOffline, _pendingChanged;
    readonly List<string> _pendingAlerts = new();
    DateTime _virtualBase, _virtualUtc, _lastOnlineUtc;
    double _simSeconds, _nextOfflineRun, _lastNow;
    int _offlineSteps;
    Game? _tickerFor;

    DateTime UtcNow => _offline ? _virtualUtc : DateTime.UtcNow;

    void Notify()
    {
        _stateSig = null;   // the queue may have changed: "changed since saved" works it out again when next asked
        if (_offline) _pendingChanged = true;
        else Changed?.Invoke();
    }

    public QueueState State { get; private set; } = new();
    public string Status { get; private set; } = "Not running";
    public event Action? Changed;
    /// <summary>Something worth a sound: finished, a step skipped, the bank full.</summary>
    public event Action<string>? Alert;

    public List<HistoryEntry> History { get; } = new();
    string HistoryFile => Path.Combine(_folder, "queues", Safe(_character) + ".history.txt");

    /// <summary>Writes a line to the history (shown in the History tab, kept on disk) and the loader log.</summary>
    public void Note(string text)
    {
        _log(text);
        var e = new HistoryEntry(_offline ? _virtualUtc.ToLocalTime() : DateTime.Now, text);
        History.Add(e);
        int limit = HistoryLimit;
        if (History.Count > limit) History.RemoveRange(0, History.Count - limit);
        if (!HasCharacter) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile)!);
            File.AppendAllText(HistoryFile, $"{e.Time:yyyy-MM-dd HH:mm:ss}\t{text}{Environment.NewLine}");
            // The file only grows by appending: now and then cut it back to what the tab keeps.
            if (++_historyLines > limit + 500) WriteHistory();
        }
        catch { }
    }

    int HistoryLimit => Math.Clamp(State.HistoryLimit, 100, 100_000);

    /// <summary>What History can highlight, how it spots each one, and whether it's on unless you change it.</summary>
    public static readonly (string Id, string Name, bool On)[] HistoryKinds =
    {
        ("skipped", "Skipped steps", true),
        ("paused", "The queue pausing (a full bank, say)", true),
        ("failed", "Something that didn't work (can't, couldn't, gear not changed, no way to make)", true),
        ("ranout", "Running out of food or a refill (Course makes more and carries on)", false),
        ("finished", "The queue finishing", false),
    };

    /// <summary>Which kind of line this is, by its wording; null for ordinary lines.</summary>
    public static string? KindOf(string text) =>
        text.StartsWith("Skipped") ? "skipped"
        : text.StartsWith("Paused") || text.StartsWith("Queue paused") ? "paused"
        : text.Contains("can't") || text.Contains("couldn't") || text.Contains("Could not") || text.Contains("not changed") || text.Contains("no way to make") ? "failed"
        : text.Contains(": out of ") ? "ranout"
        : text.StartsWith("Queue finished") || text.Contains("the queue finished") ? "finished"
        : null;

    static string SeenKey(HistoryEntry e) => $"{e.Time:yyyy-MM-dd HH:mm:ss}|{e.Text}";
    public bool Flagged(HistoryEntry e) => KindOf(e.Text) is string k && State.HistoryFlags.Contains(k);
    public bool Seen(HistoryEntry e) => State.HistorySeen.Contains(SeenKey(e));
    public bool NeedsLook(HistoryEntry e) => Flagged(e) && !Seen(e);

    public void MarkSeen(IEnumerable<HistoryEntry> lines)
    {
        var keys = lines.Where(Flagged).Select(SeenKey).ToList();
        if (keys.Count > 0) Edit(() => State.HistorySeen.UnionWith(keys));
    }

    public void SetHistoryFlag(string kind, bool on) => Edit(() => { if (on) State.HistoryFlags.Add(kind); else State.HistoryFlags.Remove(kind); });

    // Seen marks for lines no longer in the history are dropped, so the list stays small.
    void PruneSeen()
    {
        if (State.HistorySeen.Count == 0) return;
        var have = History.Select(SeenKey).ToHashSet();
        State.HistorySeen.RemoveWhere(k => !have.Contains(k));
    }
    int _historyLines;   // lines in the history file, roughly (to know when to cut it back)

    void WriteHistory()
    {
        if (!HasCharacter) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile)!);
            WriteFile(HistoryFile, string.Concat(History.Select(h => $"{h.Time:yyyy-MM-dd HH:mm:ss}\t{h.Text}{Environment.NewLine}")));
            _historyLines = History.Count;
            PruneSeen();
        }
        catch { }
    }

    /// <summary>Clears history older than <paramref name="before"/>, or all of it.</summary>
    public void ClearHistory(DateTime? before = null)
    {
        if (before is DateTime b) History.RemoveAll(h => h.Time < b); else History.Clear();
        if (History.Count == 0) { try { File.Delete(HistoryFile); } catch { } _historyLines = 0; State.HistorySeen.Clear(); }
        else WriteHistory();
        Notify();
    }

    public void SetHistoryLimit(int lines)
    {
        Edit(() => State.HistoryLimit = lines);
        if (History.Count > HistoryLimit) { History.RemoveRange(0, History.Count - HistoryLimit); WriteHistory(); }
        else Notify();
    }

    void LoadHistory()
    {
        History.Clear();
        try
        {
            _historyLines = 0;
            if (!File.Exists(HistoryFile)) return;
            var lines = File.ReadAllLines(HistoryFile);
            _historyLines = lines.Length;
            foreach (string line in lines.TakeLast(HistoryLimit))
            {
                int tab = line.IndexOf('\t');
                if (tab > 0 && DateTime.TryParse(line[..tab], out DateTime t)) History.Add(new HistoryEntry(t, line[(tab + 1)..]));
            }
            if (lines.Length > HistoryLimit + 500) WriteHistory();   // an old, long file: cut it back once
            PruneSeen();
        }
        catch { }
    }

    public void Raise(string text)
    {
        Note(text);
        if (_offline) { _pendingAlerts.Add(text); return; }   // sounds and Beacon once the game is back
        if (State.Alerts) Alert?.Invoke(text);
        Messages.Publish("course.alert", text);   // Beacon can show it or post it to Discord
    }

    public Queue(string folder, Action<string> log)
    {
        _folder = folder;
        _log = log;
    }

    public bool HasCharacter => _character.Length > 0;
    public string Folder => _folder;
    public void Log(string message) => _log(message);

    /// <summary>The step the queue is on (the game runs one action at a time).</summary>
    public IEnumerable<Step> CurrentSteps() => State.Steps.Where(s => !s.Done).Take(1);

    // ---- files ----

    static string Safe(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }

    string LiveFile => Path.Combine(_folder, "queues", Safe(_character) + ".json");
    string SavedFolder => Path.Combine(_folder, "saved");

    internal void LoadFor(string character)
    {
        _character = character;
        State = Read(LiveFile) ?? new QueueState();
        State.RecoverAvoid ??= new(State.PlanAvoid);
        ShareOptions();
        LoadHistory();
        Status = State.Running ? "Resuming" : CanResume ? "Paused" : "Not running";
        if (State.Unread.Length > 0)
        {
            // Without some of its steps the rest might not be what you want: wait for you.
            bool was = State.Running;
            if (was) { State.Running = false; State.PausedUtc = UtcNow; Status = "Paused: part of the queue couldn't be read"; }
            Note($"This version of Course can't read {State.Unread} of your queue file (a newer version made them), so they are left out{(was ? " and the queue is paused" : "")}. The whole file is kept as {Path.GetFileName(LiveFile)}.bad");
        }
        Notify();
    }

    /// <summary>Files already reported as partly unreadable: the saved list reads them again and again.</summary>
    readonly HashSet<string> _toldUnread = new();

    /// <summary>Hands the options the rankings and rates go by to the classes that work them out. Before
    /// <see cref="Notify"/>: an open Course window reads the rates as soon as it hears of a change.</summary>
    void ShareOptions()
    {
        Starter.SelfBuys = State.SelfBuys;
        Mastery.Tune = State.MasteryTune;
        LiveRates.PickTraps = State.HuntTune;   // the planner's Hunting rates follow the trap the steps will use
    }

    QueueState? Read(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            QueueState? q = QueueFile.Read(File.ReadAllText(file), s_json, out string lost);
            if (q == null || lost.Length == 0) return q;
            q.Unread = lost;
            if (_toldUnread.Add(file))
            {
                File.Copy(file, file + ".bad", true);
                _log($"{Path.GetFileName(file)}: left out {lost}, which this version can't read. The whole file is kept as {Path.GetFileName(file)}.bad.");
            }
            return q;
        }
        catch (Exception e)
        {
            // Kept beside it, since the next save writes over the file: the steps can still be read out by hand.
            string bad = file + ".bad";
            try { File.Copy(file, bad, true); } catch { }
            _log($"Could not read {Path.GetFileName(file)}: {e.Message}. A copy is kept as {Path.GetFileName(bad)}.");
            return null;
        }
    }

    void Write(string file, QueueState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            WriteFile(file, JsonSerializer.Serialize(state, s_json));
        }
        catch (Exception e) { _log($"Could not save {Path.GetFileName(file)}: {e.Message}"); }
    }

    /// <summary>Writes to a temp file and swaps it in, so a crash mid-write leaves the old file whole.</summary>
    static void WriteFile(string file, string text)
    {
        string temp = file + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, file, overwrite: true);
    }

    public void Save() { _countDirty = false; if (HasCharacter) Write(LiveFile, State); }

    public IEnumerable<string> SavedNames() =>
        Directory.Exists(SavedFolder)
            ? Directory.EnumerateFiles(SavedFolder, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>().OrderBy(n => n)
            : Enumerable.Empty<string>();

    public bool SavedExists(string name) => Safe(name).Length > 0 && File.Exists(SavedFile(name));
    string SavedFile(string name) => Path.Combine(SavedFolder, Safe(name) + ".json");

    public void SaveAs(string name)
    {
        name = Safe(name);
        if (name.Length == 0) return;
        Write(SavedFile(name), new QueueState { Name = name, Loop = State.Loop, Idle = State.Idle, RemoveHere = State.RemoveHere, Then = State.Then, Steps = State.Steps.Select(s => s.Copy()).ToList() });
        _savedSig.Remove(name);
        Edit(() => State.Name = name);
    }

    /// <summary>Saves steps under a name without touching the current queue (a pasted share code).</summary>
    public void SaveStepsAs(string name, IEnumerable<Step> steps, bool loop = false)
    {
        name = Safe(name);
        if (name.Length == 0) return;
        Write(SavedFile(name), new QueueState { Name = name, Loop = loop, Steps = steps.Select(s => s.Copy()).ToList() });
        _savedSig.Remove(name);
        Notify();
    }

    /// <summary>A saved queue as it is on disk (null if it can't be read).</summary>
    public QueueState? ReadSaved(string name) => Read(SavedFile(name));

    // The Saved tab's list: each file read again only when it changed on disk (it read every file on every refresh).
    readonly Dictionary<string, (DateTime Time, QueueState? Q)> _peeked = new();

    /// <summary>A saved queue to look at (not to change: the copy is shared), read again only when its file changed.</summary>
    public QueueState? PeekSaved(string name)
    {
        DateTime t = SavedTime(name);
        if (_peeked.TryGetValue(name, out var c) && c.Time == t) return c.Q;
        QueueState? q = ReadSaved(name);
        _peeked[name] = (t, q);
        return q;
    }

    public DateTime SavedTime(string name)
    {
        try { return File.GetLastWriteTime(SavedFile(name)); } catch { return default; }
    }

    public void RenameSaved(string from, string to)
    {
        to = Safe(to);
        if (to.Length == 0 || to == from || SavedExists(to)) return;
        QueueState? q = ReadSaved(from);
        if (q == null) return;
        q.Name = to;
        Write(SavedFile(to), q);
        try { File.Delete(SavedFile(from)); } catch { }
        _savedSig.Remove(from);
        if (State.Name == from) Edit(() => State.Name = to); else Notify();
    }

    /// <summary>Adds a saved queue's steps to the end of this one.</summary>
    public void AddSaved(string name)
    {
        QueueState? q = ReadSaved(name);
        if (q == null || q.Steps.Count == 0) return;
        var copies = FreshGroups(q.Steps.Select(s => s.Copy()));
        Change($"add \"{q.Name}\"", () => State.Steps.AddRange(copies));
    }

    /// <summary>Replaces the steps with these (a pasted share code); the queue is then unsaved.</summary>
    public void ReplaceSteps(IEnumerable<Step> steps)
    {
        var list = steps.Select(s => s.Copy()).ToList();
        Change("replace the queue", () => { State.Steps = list; State.Name = ""; State.Running = false; });
    }

    // What a queue looks like for "changed since you saved it": steps (without their progress), loop and idle action.
    readonly Dictionary<string, (DateTime Time, string Sig)> _savedSig = new();
    string? _stateSig;   // Signature(State), until the next Notify
    static string Signature(QueueState q) =>
        JsonSerializer.Serialize(new { q.Loop, q.Idle, q.RemoveHere, q.Then, Steps = q.Steps.Select(s => s.Copy()).ToList() }, s_json);

    /// <summary>The current queue differs from the saved one it was loaded from or saved as (or was never saved).</summary>
    public bool ChangedSinceSaved
    {
        get
        {
            if (State.Name.Length == 0) return State.Steps.Count > 0;
            DateTime t = SavedTime(State.Name);
            if (!_savedSig.TryGetValue(State.Name, out var c) || c.Time != t)
            {
                QueueState? q = ReadSaved(State.Name);
                if (q == null) return true;
                _savedSig[State.Name] = c = (t, Signature(q));
            }
            return c.Sig != (_stateSig ??= Signature(State));
        }
    }

    public void LoadSaved(string name)
    {
        QueueState? q = Read(SavedFile(name));
        if (q == null) return;
        Snapshot($"load \"{q.Name}\"");
        Edit(() =>
        {
            // Options and gear sets belong to the character, not the saved queue: every one of them is kept (a copy of
            // the state), and only the queue's own fields come from the file. Loading stops the queue.
            QueueState n = JsonSerializer.Deserialize<QueueState>(JsonSerializer.Serialize(State, s_json), s_json)!;
            n.Name = q.Name; n.Loop = q.Loop; n.Idle = q.Idle; n.RemoveHere = q.RemoveHere; n.Then = q.Then;
            n.Steps = q.Steps.Select(s => s.Copy()).ToList();
            n.Running = false; n.PausedUtc = null;
            State = n;
            Status = $"Loaded \"{q.Name}\"" + (q.Unread.Length > 0 ? $", without {q.Unread} this version can't read" : "");
        });
        if (q.Unread.Length > 0) Note($"Loaded \"{q.Name}\" without {q.Unread}: a newer version of Course made them. The whole file is kept with .bad after its name");
    }

    public void DeleteSaved(string name)
    {
        try { File.Delete(SavedFile(name)); } catch { }
        _savedSig.Remove(name);
        if (State.Name == name) Edit(() => State.Name = ""); else Notify();
    }

    void Edit(Action change)
    {
        change();
        ShareOptions();
        Save();
        Notify();
    }

    readonly List<(string Steps, string Name, bool Loop, ActionRef? Idle, bool? RemoveHere, string Then, string What)> _undo = new();

    /// <summary>What Undo puts back: the steps, and the queue's own settings that loading changes (name, loop, idle
    /// action, take finished steps off, then load).</summary>
    void Snapshot(string what)
    {
        _undo.Add((JsonSerializer.Serialize(State.Steps), State.Name, State.Loop, State.Idle, State.RemoveHere, State.Then, what));
        if (_undo.Count > 30) _undo.RemoveAt(0);
    }

    /// <summary>What Undo would put back, or "" when there is nothing to undo.</summary>
    public string UndoWhat => _undo.Count == 0 ? "" : _undo[^1].What;

    /// <summary>A change to the step list that Undo can take back.</summary>
    void Change(string what, Action change)
    {
        Snapshot(what);
        Edit(() => { change(); Settle(); });
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var (json, name, loop, idle, removeHere, then, what) = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        List<Step>? steps = null;
        try { steps = JsonSerializer.Deserialize<List<Step>>(json); } catch { }
        if (steps == null) return;
        Edit(() =>
        {
            State.Steps = steps;
            State.Name = name;
            State.Loop = loop;
            State.Idle = idle;
            State.RemoveHere = removeHere;
            State.Then = then;
            if (steps.Count == 0) State.Running = false;
            foreach (Step st in steps.Where(x => x.Begun && !x.Done)) { st.Waiting = true; st.RetryAt = 0; }
            Settle();
            Note($"Undid: {what}");
        });
    }

    /// <summary>After the order changes: a step that was going but is no longer first shows as paused, and starts
    /// again properly (gear, toolbelt) when its turn comes back.</summary>
    void Settle()
    {
        var current = CurrentSteps().ToHashSet();
        foreach (Step st in State.Steps)
        {
            if (st.Done || current.Contains(st)) continue;
            if (st.Begun) { st.Waiting = true; st.RetryAt = 0; st.State = "paused: a step above runs first"; }
            else st.State = "";
        }
    }

    // ---- editing ----

    public void Add(Step s) => Change("add a step", () => State.Steps.Add(s));
    public void AddRange(IEnumerable<Step> steps)
    {
        var list = FreshGroups(steps);
        Change("add steps", () => State.Steps.AddRange(list));
    }

    /// <summary>Steps coming in from a saved queue or a code get group ids of their own, so adding the same ones twice
    /// makes two groups instead of one group split in two.</summary>
    static List<Step> FreshGroups(IEnumerable<Step> steps)
    {
        var list = steps.ToList();
        foreach (string g in list.Select(x => x.Group).Where(g => g.Length > 0).Distinct().ToList())
        {
            string id = Guid.NewGuid().ToString("N")[..8];
            foreach (Step st in list.Where(x => x.Group == g)) st.Group = id;
        }
        return list;
    }
    public void Insert(int at, IEnumerable<Step> steps)
    {
        var list = steps.ToList();
        Change(list.Count == 1 ? "add a step" : $"add {list.Count} steps", () => State.Steps.InsertRange(Snap(State.Steps, Math.Clamp(at, 0, State.Steps.Count), up: false), list));
    }

    /// <summary>Puts steps that join a group (they carry its id) inside it, right where they are wanted.</summary>
    public void InsertInGroup(int at, IEnumerable<Step> steps)
    {
        var list = steps.ToList();
        Change(list.Count == 1 ? "add a step" : $"add {list.Count} steps", () => State.Steps.InsertRange(Math.Clamp(at, 0, State.Steps.Count), list));
    }

    /// <summary>Where a step can go: never between two steps of one group (it goes after the group, or before it).</summary>
    public static int Snap(List<Step> steps, int at, bool up)
    {
        at = Math.Clamp(at, 0, steps.Count);
        while (at > 0 && at < steps.Count && steps[at - 1].Group.Length > 0 && steps[at - 1].Group == steps[at].Group)
            at += up ? -1 : 1;
        return at;
    }

    /// <summary>The rows with every other step of their groups: a group moves, duplicates and starts as one.</summary>
    public List<int> WithGroups(IEnumerable<int> rows)
    {
        var set = rows.Where(i => i >= 0 && i < State.Steps.Count).ToHashSet();
        foreach (string g in set.Select(i => State.Steps[i].Group).Where(g => g.Length > 0).Distinct().ToList())
            for (int j = 0; j < State.Steps.Count; j++)
                if (State.Steps[j].Group == g) set.Add(j);
        return set.OrderBy(i => i).ToList();
    }

    /// <summary>The steps of a group, in order.</summary>
    public List<int> GroupRows(string group) =>
        group.Length == 0 ? new() : Enumerable.Range(0, State.Steps.Count).Where(i => State.Steps[i].Group == group).ToList();

    /// <summary>Takes steps out of their groups: they move and run on their own again.</summary>
    public void Ungroup(IReadOnlyCollection<int> rows) => Change("ungroup steps", () =>
    {
        foreach (string g in rows.Where(i => i >= 0 && i < State.Steps.Count).Select(i => State.Steps[i].Group).Where(g => g.Length > 0).Distinct().ToList())
            foreach (Step st in State.Steps.Where(x => x.Group == g)) { st.Group = ""; st.GroupName = ""; }
    });

    /// <summary>
    /// Makes the steps one group, in their order, where the first of them is (never inside another group), named
    /// <paramref name="name"/> (or for what its last step reaches). A step taken from another group leaves it; the rest
    /// of that group stays together. Returns where they ended up.
    /// </summary>
    public List<int> GroupTogether(IReadOnlyCollection<int> rows, string? name = null)
    {
        var picked = rows.Where(i => i >= 0 && i < State.Steps.Count).Distinct().OrderBy(i => i).ToList();
        var result = new List<int>();
        if (picked.Count < 2) return result;
        Change($"group {picked.Count} steps", () =>
        {
            var steps = picked.Select(i => State.Steps[i]).ToList();
            foreach (int i in Enumerable.Reverse(picked)) State.Steps.RemoveAt(i);
            int at = Snap(State.Steps, picked[0], up: true);
            AsGroup(steps, name is { Length: > 0 } ? name : DefaultGroupName(steps));
            State.Steps.InsertRange(at, steps);
            result.AddRange(Enumerable.Range(at, steps.Count));
        });
        return result;
    }

    /// <summary>What a group is called until you name it: what its last step reaches.</summary>
    public static string DefaultGroupName(IReadOnlyList<Step> steps) => steps.Count == 0 ? "" : $"{Label(steps[^1])}, {steps[^1].GoalText()}";

    /// <summary>Gives a group a new name.</summary>
    public void RenameGroup(string group, string name)
    {
        name = name.Trim();
        if (group.Length == 0 || name.Length == 0 || State.Steps.Where(x => x.Group == group).All(x => x.GroupName == name)) return;
        Change("rename a group", () => { foreach (Step st in State.Steps.Where(x => x.Group == group)) st.GroupName = name; });
    }

    /// <summary>
    /// Puts one step before row <paramref name="to"/> (in the list as it is now), in <paramref name="group"/> (kept
    /// within that group's steps) or, with "", on its own (never between two steps of a group). Returns where it ended up.
    /// </summary>
    public int PlaceStep(int row, int to, string group)
    {
        if (row < 0 || row >= State.Steps.Count) return row;
        Step s = State.Steps[row];
        if (group.Length > 0 && !State.Steps.Any(x => x.Group == group)) return row;
        if (s.Group == group && (to == row || to == row + 1)) return row;
        string name = group.Length == 0 ? "" : State.Steps.First(x => x.Group == group).GroupName;
        string what = group.Length == 0 ? (s.Group.Length > 0 ? "take a step out of its group" : "move a step")
            : s.Group == group ? "move a step in its group" : "put a step in a group";
        int result = row;
        Change(what, () =>
        {
            State.Steps.RemoveAt(row);
            int at = Math.Clamp(to > row ? to - 1 : to, 0, State.Steps.Count);
            if (group.Length > 0)
            {
                var rows = GroupRows(group);
                if (rows.Count > 0) at = Math.Clamp(at, rows[0], rows[^1] + 1);
            }
            else at = Snap(State.Steps, at, up: to <= row);
            s.Group = group;
            s.GroupName = name;
            State.Steps.Insert(at, s);
            result = at;
        });
        return result;
    }

    /// <summary>
    /// Moves one step to another place inside its own group; the group's steps stay together, so a place outside it
    /// becomes its first or last. <paramref name="to"/> is the row to put it before, in the list as it is now. Returns
    /// where it ended up.
    /// </summary>
    public int MoveInGroup(int row, int to)
    {
        if (row < 0 || row >= State.Steps.Count || State.Steps[row].Group is not { Length: > 0 } g) return row;
        var rows = GroupRows(g);
        int at = Math.Clamp(to, rows[0], rows[^1] + 1);
        if (at == row || at == row + 1) return row;
        int result = at > row ? at - 1 : at;
        Change("move a step in its group", () =>
        {
            Step s = State.Steps[row];
            State.Steps.RemoveAt(row);
            State.Steps.Insert(result, s);
        });
        return result;
    }

    /// <summary>
    /// Takes one step out of its group: it stays put when it is the group's first or last step, and goes right after
    /// the group from the middle (a group stays in one piece). Returns where it ended up.
    /// </summary>
    public int TakeOut(int row)
    {
        int result = row;
        if (row < 0 || row >= State.Steps.Count || State.Steps[row].Group.Length == 0) return result;
        Change("take a step out of its group", () =>
        {
            Step s = State.Steps[row];
            string g = s.Group;
            var rows = GroupRows(g);
            s.Group = "";
            s.GroupName = "";
            if (row != rows[0] && row != rows[^1])
            {
                State.Steps.RemoveAt(row);
                int last = State.Steps.FindLastIndex(x => x.Group == g);
                State.Steps.Insert(last + 1, s);
                result = last + 1;
            }
        });
        return result;
    }

    /// <summary>Makes the steps one group, named for what they reach.</summary>
    public static List<Step> AsGroup(IEnumerable<Step> steps, string name)
    {
        var list = steps.ToList();
        if (list.Count < 2) return list;
        string id = Guid.NewGuid().ToString("N")[..8];
        foreach (Step st in list) { st.Group = id; st.GroupName = name; }
        return list;
    }

    public void Remove(int i) => Change("remove a step", () =>
    {
        if (i < 0 || i >= State.Steps.Count) return;
        State.Steps.RemoveAt(i);
        if (State.Steps.Count == 0) State.Running = false;
    });

    public void Move(int i, int by) => Change("move a step", () =>
    {
        int j = i + by;
        if (i < 0 || j < 0 || i >= State.Steps.Count || j >= State.Steps.Count) return;
        (State.Steps[i], State.Steps[j]) = (State.Steps[j], State.Steps[i]);
    });

    /// <summary>Several steps at once, by index.</summary>
    public void RemoveMany(IReadOnlyCollection<int> rows) => Change(rows.Count == 1 ? "remove a step" : $"remove {rows.Count} steps", () =>
    {
        foreach (int i in rows.Where(i => i >= 0 && i < State.Steps.Count).OrderByDescending(i => i)) State.Steps.RemoveAt(i);
        if (State.Steps.Count == 0) State.Running = false;
    });

    /// <summary>Copies of the steps (their settings, not their progress) right after the last of them. Returns the copies' places.</summary>
    public List<int> Duplicate(IReadOnlyCollection<int> rows)
    {
        var picked = WithGroups(rows);
        var result = new List<int>();
        if (picked.Count == 0) return result;
        Change(picked.Count == 1 ? "duplicate a step" : $"duplicate {picked.Count} steps", () =>
        {
            int at = picked[^1] + 1;
            var copies = picked.Select(i => State.Steps[i].Copy()).ToList();
            // The copies are a group of their own.
            foreach (string g in copies.Select(c => c.Group).Where(g => g.Length > 0).Distinct().ToList())
            {
                string id = Guid.NewGuid().ToString("N")[..8];
                foreach (Step c in copies.Where(c => c.Group == g)) c.Group = id;
            }
            State.Steps.InsertRange(at, copies);
            result.AddRange(Enumerable.Range(at, picked.Count));
        });
        return result;
    }

    public void RemoveDone() => Change("remove finished steps", () => State.Steps.RemoveAll(x => x.Done && !x.PassedOver));

    /// <summary>Moves the steps (kept in their order) so the first lands at <paramref name="to"/> in the list without them.
    /// Returns where they ended up.</summary>
    public List<int> MoveManyTo(IReadOnlyCollection<int> rows, int to, bool up = false)
    {
        var picked = WithGroups(rows);
        var result = new List<int>();
        if (picked.Count == 0) return result;
        Change(picked.Count == 1 ? "move a step" : $"move {picked.Count} steps", () =>
        {
            var steps = picked.Select(i => State.Steps[i]).ToList();
            foreach (int i in Enumerable.Reverse(picked)) State.Steps.RemoveAt(i);
            int at = Snap(State.Steps, to, up);
            State.Steps.InsertRange(at, steps);
            result.AddRange(Enumerable.Range(at, steps.Count));
        });
        return result;
    }

    /// <summary>Up (-1) or down (+1) one place, as a block.</summary>
    public List<int> MoveMany(IReadOnlyCollection<int> rows, int by)
    {
        var picked = WithGroups(rows);
        if (picked.Count == 0) return picked;
        int first = picked[0];
        int to = Math.Clamp(first + by, 0, State.Steps.Count - picked.Count);
        if (to == first && picked[^1] - first == picked.Count - 1) return picked;
        return MoveManyTo(picked, to, up: by < 0);
    }

    public void MoveTo(int from, int to) => Change("move a step", () =>
    {
        if (from < 0 || from >= State.Steps.Count) return;
        Step s = State.Steps[from];
        State.Steps.RemoveAt(from);
        State.Steps.Insert(Math.Clamp(to, 0, State.Steps.Count), s);
    });

    public void Replace(int i, Step s) => Change("edit a step", () =>
    {
        if (i < 0 || i >= State.Steps.Count) return;
        KeepProgress(State.Steps[i], s, _game == null ? null : (Func<StepGoal, int>)(g => Count(_game, s, g)));
        State.Steps[i] = s;
    });

    /// <summary>
    /// An edited step that still does the same action keeps what it has done: begun, timer, start count, deaths,
    /// self-funded stock, and the Times count when it still has a Times goal. Each goal keeps its own count when it
    /// still counts the same thing; one that counts something new starts from here (<paramref name="count"/> gives what
    /// there is now), not from the old goal's count. Done stays as it was: an edit doesn't
    /// reopen a finished step (Run from here does). A different action starts fresh.
    /// </summary>
    internal static void KeepProgress(Step was, Step now, Func<StepGoal, int>? count = null)
    {
        now.Recovers = was.Recovers;
        if (!was.Begun && !was.Done) return;
        if (was.Action.Entity != now.Action.Entity || was.Action.Target != now.Action.Target || was.Action.Area != now.Action.Area) return;
        now.Begun = was.Begun;
        now.Done = was.Done;
        now.Finished = was.Finished;
        now.PassedOver = was.PassedOver;
        now.PassedAfterStart = was.PassedAfterStart;
        now.StartedUtc = was.StartedUtc;
        now.Cleared = was.Cleared;
        foreach (StepGoal g in now.Goals)
        {
            if (was.Goals.FirstOrDefault(g.SameCount) is { } same) { g.StartCount = same.StartCount; g.Held = same.Held; continue; }
            g.StartCount = count?.Invoke(g) ?? 0;
            // Nothing gained yet: its next turn (or Resume) counts from what the bank holds then.
            g.Held = g.Goal == Goal.MoreItems ? 0 : null;
        }
        now.Deaths = was.Deaths;
        now.DeathsNoted = was.DeathsNoted;
        if (was.Has(Goal.Times) && now.Has(Goal.Times)) now.TimesDone = was.TimesDone;
        foreach (var kv in was.Reserve) now.Reserve[kv.Key] = kv.Value;
        now.Resolved = was.Resolved;
        now.MasteryTask = was.MasteryTask;
        if (was.Done) now.State = was.State;
    }

    public void SetOption(Action<QueueState> set) => Edit(() => set(State));
    /// <summary>The food choices changed: pick the bonus food again on the next check.</summary>
    public void FoodChanged() => _buffAt = 0;


    public void Clear() => Change("remove all steps", () => { State.Steps.Clear(); State.Running = false; State.Name = ""; Status = "Not running"; });
    public void SetLoop(bool on) => Edit(() => State.Loop = on);
    public void SetIdle(ActionRef? a) => Edit(() => State.Idle = a);

    /// <summary>Starts the queue; with <paramref name="from"/>, steps above it are passed over (finished ones stay done).</summary>
    public void Start(int from = -1) => Edit(() =>
    {
        if (State.Steps.Count == 0) return;
        // Inside a group: from its first step (steps already reached finish at once).
        if (from > 0 && from < State.Steps.Count && State.Steps[from].Group is { Length: > 0 } g)
            from = State.Steps.FindIndex(x => x.Group == g);
        for (int i = 0; i < State.Steps.Count; i++)
        {
            Step s = State.Steps[i];
            bool finished = s.Done && !s.PassedOver;                   // reached its goal (or was skipped) earlier: stays done
            bool started = s.Begun && !s.Done || s.PassedAfterStart;   // running now, or stopped early by an earlier "Run from here"
            string ended = s.State;
            s.Reset();
            if (from >= 0 && i < from)
            {
                s.Done = true;
                s.PassedOver = !finished;
                s.PassedAfterStart = !finished && started;
                if (finished) s.State = ended;   // still "skipped" or "passed by", not a plain "done"
            }
        }
        State.Running = true;
        State.PausedUtc = null;
        Status = "Starting";
        Note(from > 0 ? $"Queue started from step {from + 1}" : "Queue started");
    });

    public void Pause() => Edit(() => { PauseNow("Paused"); Note("Queue paused"); _pausedByFight = PauseFight(true); });

    /// <summary>Ends the step the queue is on, and the action it runs: the queue moves on (or stays paused) without it.
    /// It counts as done this time round, or comes off the list. Undo brings it back as it was.</summary>
    public void StopStep(bool remove)
    {
        if (CurrentSteps().FirstOrDefault() is not { } step) return;
        Change("stop a step", () =>
        {
            Note($"Step {State.Steps.IndexOf(step) + 1}, {Label(step)}: stopped by you" + (remove ? " and taken off the list" : ""));
            if (_game is { } game && step.Begun && Starter.IsRunning(game, step.Effective)) Starter.Component(game, step.Effective)?.TryStop(true);
            if (remove) { State.Steps.Remove(step); return; }
            step.Done = true;
            step.Waiting = false;
            step.State = "stopped";
        });
    }

    // ---- the fight's own pause, kept in step with the queue's ----

    bool _ownFightPause;     // a pause or unpause of the fight that Course made itself (not the player)
    double _lightCheckAt;    // next look at the light during a fight in a dark area
    readonly HashSet<Step> _lightWarned = new();   // steps already warned about light during their run
    double _prayerCheckAt;   // next look at prayer points during a fight
    readonly HashSet<Step> _prayerWarned = new();  // steps already warned about prayer points during their run
    Step? _prayersDropped;   // the step whose prayers were turned off when the points ran out
    readonly HashSet<Step> _hitWarned = new();     // steps already warned about a monster that hits too hard
    double _hitCheckAt;
    readonly HashSet<Step> _foodWarned = new();    // steps already warned that their food won't last
    bool _pausedByFight;     // queue and fight paused together: unpausing the fight in the game resumes the queue

    static GamesByMalcs.Melvor2.Entities.Combat.CombatActionComponent? Fight(Game game) =>
        game.Entities.GetAllObjects().OfType<GamesByMalcs.Melvor2.Entities.Combat.CombatEntity>().FirstOrDefault()?.Action;

    bool OnCombatStep(Game game) => CurrentSteps().FirstOrDefault() is Step cur && Gear.IsCombat(game, cur.Effective.Entity);

    /// <summary>Pauses or unpauses the running fight when the queue's step is a combat step. True when it did.</summary>
    bool PauseFight(bool pause)
    {
        if (_game is not Game game || Fight(game) is not { IsStarted: true } fight || !OnCombatStep(game) || fight.IsPaused == pause) return false;
        _ownFightPause = true;
        try { if (pause) fight.Pause(); else fight.Unpause(); }
        finally { _ownFightPause = false; }
        return fight.IsPaused == pause;
    }

    /// <summary>The player paused or unpaused the fight in the game: the queue does the same while it is on a combat step.</summary>
    void FightPausedChanged(bool paused)
    {
        if (_ownFightPause || GameAccess.IsComputingOffline || _game is not Game game) return;
        if (paused && State.Running && OnCombatStep(game))
        {
            Edit(() => { PauseNow("Paused with the fight"); Note("Queue paused: the fight was paused"); });
            _pausedByFight = true;
        }
        else if (!paused && _pausedByFight)
        {
            _pausedByFight = false;
            if (CanResume) Resume();
        }
    }

    /// <summary>Paused with a step part done, or between steps (the next one still waiting for its turn, its materials
    /// or its conditions): Resume carries on from there instead of starting the queue over.</summary>
    public bool CanResume => !State.Running && State.PausedUtc != null && State.Steps.Any(x => !x.Done) && State.Steps.Any(x => x.Begun || x.Done);

    /// <summary>
    /// Stops the queue where it is, keeping each started step's progress: the count so far, and for a more-items goal
    /// what it had gained (items that come in while paused don't count). The action the game is doing carries on.
    /// </summary>
    void PauseNow(string status)
    {
        State.Running = false;
        State.PausedUtc = UtcNow;
        Status = status;
        Step? cur = CurrentSteps().FirstOrDefault();
        foreach (Step s in State.Steps)
        {
            s.Waiting = false;
            if (!s.Begun || s.Done) continue;
            if (_game != null)
                foreach (StepGoal g in s.Goals.Where(x => x.Goal == Goal.MoreItems)) g.Held ??= BankCount(_game, g.Item) - g.StartCount;
            if (s == cur) s.State = "paused";
        }
    }

    /// <summary>
    /// Carries on after a pause: the step it was on starts its action again (with its gear and toolbelt) and keeps
    /// its progress. A timed step's clock leaves out the time it was paused.
    /// </summary>
    public void Resume() => Edit(() =>
    {
        if (State.PausedUtc is not DateTime at) return;
        TimeSpan away = UtcNow - at;
        if (away < TimeSpan.Zero) away = TimeSpan.Zero;
        foreach (Step s in State.Steps)
        {
            if (!s.Begun || s.Done) continue;
            s.StartedUtc += away;
            s.Waiting = true;
            s.RetryAt = 0;
            if (s.State == "paused") s.State = "";
        }
        State.PausedUtc = null;
        State.Running = true;
        Status = "Resuming";
        Note("Queue resumed");
        _pausedByFight = false;
        PauseFight(false);
        Settle();
    });

    // ---- reading the game ----

    public static int Level(Game game, string skillId)
    {
        if (!game.Entities.TryGetObjectById(skillId, out GameEntity? e) || e == null) return 0;
        return e.Components.Values.OfType<ExperienceComponent>().FirstOrDefault()?.Level ?? 0;
    }

    public static int LevelCap(Game game, string skillId)
    {
        if (!game.Entities.TryGetObjectById(skillId, out GameEntity? e) || e == null) return 120;
        int cap = e.Components.Values.OfType<ExperienceComponent>().FirstOrDefault()?.LevelCap ?? 120;
        return cap > 0 ? cap : 120;
    }

    /// <summary>Everything the rest of a step with an item or Times goal uses (<see cref="Recovery.Needs"/>), with how
    /// many the bank holds. Empty for a step that picks its own actions, or uses nothing.</summary>
    static List<(Recovery.Need Need, int Have)> Needs(Game game, PlanData data, Step s)
    {
        var list = new List<(Recovery.Need, int)>();
        if (s.IsErrand || s.IsBest || s.IsSlayer || !(s.CountsItems || s.Has(Goal.Times))) return list;
        if (Starter.RateFor(game, data, s.Action) is not { In.Count: > 0 } rate) return list;
        var goals = s.Goals.Where(g => g.Goal is Goal.BankCount or Goal.MoreItems or Goal.Times).Select(g => g.Goal switch
        {
            Goal.Times => ((string?)null, (double)(g.Amount - (s.Begun ? s.TimesDone : 0))),
            Goal.BankCount => (Catalog.Local(g.Item), g.Amount - BankCount(game, g.Item)),
            _ => (Catalog.Local(g.Item), g.Amount - (s.Begun ? Gained(game, g) : 0)),
        });
        foreach (Recovery.Need need in Recovery.Needs(rate, goals))
        {
            string? full = Catalog.Items(game).Select(i => i.Id).FirstOrDefault(id => Catalog.Local(id) == need.Item);
            list.Add((need, full == null ? 0 : BankCount(game, full)));
        }
        return list;
    }

    /// <summary>
    /// A step's shortfall: each ingredient (planner id) with how many the rest of the step uses and how many the bank
    /// holds, only where the bank holds too few. Empty for a step without an item or Times goal.
    /// </summary>
    public static List<(string Item, string Name, int Need, int Have)> Shortfall(Game game, PlanData data, Step s) =>
        Needs(game, data, s).Where(n => n.Need.Amount > n.Have).Select(n => (n.Need.Item, ItemName(data, n.Need.Item), n.Need.Amount, n.Have)).ToList();

    static string ItemName(PlanData data, string item) => data.Items.TryGetValue(item, out string? name) ? name : item;

    /// <summary>A plan for everything a step needs, and its steps. All of it goes in, so making one ingredient doesn't
    /// use up the bank's stock of another.</summary>
    (List<PlanLine> Lines, List<Step> Steps) PlanNeeds(Game game, PlanData data, List<(Recovery.Need Need, int Have)> needs)
    {
        var planner = new Planner(data, game, avoid: State.RecoverAvoid);
        List<PlanLine> lines = planner.PlanMany(needs.Select(n => (n.Need.Item, n.Need.Amount)));
        planner.ResolveIds(lines);
        return (lines, planner.ToSteps(lines));
    }

    /// <summary>
    /// Plans a step's shortfall (<see cref="Shortfall"/>) and puts those steps right before it, in its
    /// group. Returns how many steps went in (0: nothing missing, or the planner has no way).
    /// </summary>
    public int MakeNeedsFirst(Game game, Step s)
    {
        PlanData? data = PlanData.Get(Folder, Log);
        if (data == null) return 0;
        var shortfall = Shortfall(game, data, s);
        if (shortfall.Count == 0) return 0;
        List<Step> steps = PlanNeeds(game, data, Needs(game, data, s)).Steps;
        if (steps.Count == 0) return 0;
        Change("plan what a step needs", () =>
        {
            int i = State.Steps.IndexOf(s);
            if (i < 0) return;
            if (s.Group.Length == 0) AsGroup(steps.Append(s), $"{Label(s)}, {s.GoalText()}");
            else foreach (Step n in steps) { n.Group = s.Group; n.GroupName = s.GroupName; }
            State.Steps.InsertRange(i, steps);
        });
        Note($"{Label(s)}: planned what it needs first ({string.Join(", ", shortfall.Select(x => $"{x.Need - x.Have:N0} {x.Name}"))}), {steps.Count} step{(steps.Count == 1 ? "" : "s")}");
        return steps.Count;
    }

    /// <summary>The journal level of the animal a hunting step hunts (0 when it isn't one).</summary>
    public static int JournalLevel(Game game, Step s) => Hunting.Animal(game, s.Action)?.JournalEntry.Experience.Level ?? 0;

    /// <summary>"45 min", "12 h", "12 h 5 min".</summary>
    public static string Minutes(int minutes) =>
        minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

    public static int BankCount(Game game, string itemId)
    {
        ActionComponent? any = Catalog.AnyAction(game);
        if (any == null) return 0;
        Item? item = Catalog.FindItem(game, itemId);
        if (item != null) return any.Inventory.GetQuantity(item);
        foreach (var stack in any.Inventory.Stacks)
            if (stack.Item.Id == itemId) return any.Inventory.GetQuantity(stack.Item);
        return 0;
    }

    /// <summary>The bank's count of an item plus what is worn of it as ammo: arrows on the bow are arrows you have left.</summary>
    public static int Owned(Game game, string itemId) => BankCount(game, itemId) + CombatSetup.AmmoWorn(game, itemId);

    /// <summary>The Times goal's count key for a finished run, followed by the dungeon's id (kills inside a dungeon don't
    /// count).</summary>
    public const string DungeonRunKey = "*dungeonruns:";

    bool _countDirty;
    double _countSaveAt;
    double _wearAt;

    /// <summary>One action done (a kill, a finished dungeon run, a finished slayer task): counts for the Times goal of
    /// the step the queue is on, when it is that step's kind of action. Not while paused, and not for a step waiting
    /// under a refill above it. Raised by the game, also on the thread that catches up on time away.</summary>
    void Counted(string key)
    {
        lock (_gate)
        {
            if (!State.Running) return;
            Step? s = State.Steps.FirstOrDefault(x => !x.Done);
            if (s is not { Begun: true, Waiting: false } || !s.Has(Goal.Times) || s.CountKey != key) return;
            s.TimesDone++;
            _countDirty = true;
        }
    }

    /// <summary>One action performed, whatever a Times goal counts (a trap that caught nothing too): the step the queue
    /// is on got going, so its recoveries count from none again. Raised as <see cref="Counted"/> is.</summary>
    void Performed(string entity)
    {
        lock (_gate)
        {
            if (State.Running && State.Steps.FirstOrDefault(x => !x.Done) is { } s && Recovery.Performed(s, entity)) _countDirty = true;
        }
    }

    /// <summary>You died (combat, thieving or agility): counted on the step the queue is on. Raised by the game, also
    /// on the thread that catches up on time away; the step acts on it in its next turn.</summary>
    void Died(GamesByMalcs.Melvor2.Data.Items.ItemQuantity? lost)
    {
        lock (_gate)
        {
            if (!State.Running) return;
            Step? s = State.Steps.FirstOrDefault(x => !x.Done);
            if (s is not { Begun: true }) return;
            s.Deaths++;
            s.LastLoss = lost?.Item is { } li ? $", lost {lost.Quantity:N0} {li.DisplayName.GetPluralText(lost.Quantity)}" : "";
            _countDirty = true;
        }
    }

    /// <summary>A dungeon run finished: ends a dungeon step "until it stops by itself", since the game starts the next
    /// run by itself and only a death or no food would stop it.</summary>
    void DungeonRunEnded(string dungeon)
    {
        lock (_gate)
        {
            if (!State.Running) return;
            Step? s = State.Steps.FirstOrDefault(x => !x.Done);
            if (s is { Begun: true, Waiting: false, IsDungeon: true } && s.Has(Goal.UntilStops) && s.Action.Area == dungeon) s.RunEnded = true;
        }
    }

    /// <summary>
    /// Whether one of the game's "action performed" reports from a <paramref name="component"/> is a time done for a
    /// Times goal: a success only. Not a sub-step (hunting's tracking, one agility obstacle, cleared or not) or a hit on
    /// a rock that breaks nothing. A swing at a tree, one strike of a smithed item, a hunting trap (caught or not) or a
    /// steal (one stage of a heist) is not one either: trees, artisan recipes, hunting, thieving and agility count on
    /// their own events, when the tree falls, the item is made, the animal is trapped, the target's last stage is done
    /// or the course (or arena) is finished.
    /// </summary>
    internal static bool CountsAsDone(Type component, ActionPerformedEventArgs e)
    {
        if (e.IsSubAction) return false;
        if (OwnCounts.Any(o => o.Component.IsAssignableFrom(component))) return false;
        return e switch
        {
            GamesByMalcs.Melvor2.Entities.Mining.RockMinedEventArgs rock => rock.WasBroken,
            _ => true,
        };
    }

    /// <summary>Hours for <paramref name="left"/> more times done at <paramref name="rate"/>: its seconds are for one
    /// action (a hit, an attempt), and only its <see cref="PlanData.Rate.Done"/> share of one counts. Null without a
    /// rate to go by.</summary>
    internal static double? TimesHours(PlanData.Rate? rate, double left) =>
        rate is { Sec: > 0, Done: > 0 } ? left * rate.Sec / rate.Done / 3600 : null;

    /// <summary>
    /// The skills a Times goal counts on their own event, not on "action performed" (see <see cref="CountsAsDone"/>),
    /// and how to join that event: a tree felled, an artisan item made, an animal trapped, a thieving target's last
    /// stage done, an agility course (or arena) finished. One list, so a skill is counted one way, never both or none.
    /// </summary>
    internal static readonly (Type Component, Action<object, Action> Join)[] OwnCounts =
    {
        (typeof(GamesByMalcs.Melvor2.Entities.Woodcutting.WoodcuttingActionComponent),
            (c, done) => ((GamesByMalcs.Melvor2.Entities.Woodcutting.WoodcuttingActionComponent)c).TreeCut += (_, _) => done()),
        (typeof(GamesByMalcs.Melvor2.Components.ArtisanAction.ArtisanActionComponent),
            (c, done) => ((GamesByMalcs.Melvor2.Components.ArtisanAction.ArtisanActionComponent)c).RecipeCreated += (_, _) => done()),
        (typeof(GamesByMalcs.Melvor2.Entities.Hunting.HuntingActionComponent),
            (c, done) => ((GamesByMalcs.Melvor2.Entities.Hunting.HuntingActionComponent)c).AnimalTrapped += (_, _) => done()),
        (typeof(GamesByMalcs.Melvor2.Entities.Thieving.ThievingActionComponent),
            (c, done) => ((GamesByMalcs.Melvor2.Entities.Thieving.ThievingActionComponent)c).ThievingActionComplete += (_, _) => done()),
        (typeof(GamesByMalcs.Melvor2.Entities.Agility.AgilityActionComponent),
            (c, done) => ((GamesByMalcs.Melvor2.Entities.Agility.AgilityActionComponent)c).CourseCompleted += (_, _) => done()),
    };

    void Hook(Game game)
    {
        // The game's tick list is read by the offline worker, so only join it while the game is running normally.
        if (_tickerFor != game && !GameAccess.IsComputingOffline) { _tickerFor = game; OfflineTicker.Register(game, this, _log); }
        if (_game == game) return;
        _game = game;
        // What was worked out for another character isn't this one's.
        Catalog.Fresh(game);
        Mastery.Forget();
        Opener.Forget();
        try
        {
            var bus = typeof(Game).GetProperty("EventBus", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(game) as GameEventBus;
            bus?.ActionPerformed.Subscribe((sender, e) =>
            {
                // Raised for every finished action (also on the offline thread).
                if (sender is not ActionComponent c || c.Entity is GamesByMalcs.Melvor2.Entities.Combat.CombatEntity) return;
                if (!e.IsSubAction) Performed(c.Entity.Id);
                if (CountsAsDone(c.GetType(), e)) Counted(c.Entity.Id);
            });
            foreach (GameEntity ent in game.Entities.GetAllObjects())
                foreach (var comp in ent.Components.Values)
                {
                    string id = ent.Id;
                    foreach (var own in OwnCounts)
                        if (own.Component.IsInstanceOfType(comp)) own.Join(comp, () => Counted(id));
                    if (comp is GamesByMalcs.Melvor2.Entities.Combat.CombatActionComponent cbt)
                    {
                        cbt.PlayerDied += (_, e) => Died(e.LostItem);
                        cbt.IsPausedChanged += (_, e) => FightPausedChanged(e.NewValue);
                    }
                    else if (comp is GamesByMalcs.Melvor2.Entities.Thieving.ThievingActionComponent thv) thv.Died += (_, e) => Died(e.LostItem);
                    else if (comp is GamesByMalcs.Melvor2.Entities.Agility.AgilityActionComponent agl) agl.Died += (_, e) => Died(e.LostItem);
                }
            // Combat does not report "action performed"; a kill is its action.
            var combat = game.Entities.GetAllObjects().OfType<GamesByMalcs.Melvor2.Entities.Combat.CombatEntity>().FirstOrDefault();
            if (combat != null)
            {
                combat.Enemy.Killed += (_, _) => Counted(combat.Id);
                // A dungeon step counts its finished runs instead. The game reports a run when it rolls the next run's
                // first monster, the tick after the last kill (the run's loot comes then too); a death ends the run
                // without it.
                combat.Areas.DungeonCompleted += (_, run) => { Counted(DungeonRunKey + run.Dungeon.Id); DungeonRunEnded(run.Dungeon.Id); };
            }
            // Finished slayer tasks, for "Slayer tasks: N tasks done".
            var tasks = Slayer.Component(game);
            if (tasks != null)
                tasks.TaskCompleted += (_, _) => Counted(Slayer.DoneKey);
        }
        catch (Exception ex) { _log("Times goal unavailable: " + ex.Message); }
    }

    /// <summary>What a goal counts, as it is now (0 for goals that need no start count).</summary>
    static int Count(Game game, Step s, StepGoal g) => g.Goal switch
    {
        Goal.BankCount or Goal.MoreItems => BankCount(game, g.Item),
        Goal.ItemLeft => Owned(game, g.Item),
        Goal.Currency => (int)Math.Clamp(Money.Have(game, g.Item), 0, int.MaxValue),
        Goal.Knowledge or Goal.MinorNodes => (int)Math.Max(0, Knowledge(game, s)),
        _ => 0,
    };

    /// <summary>More-items goal: gained since the step began (frozen while paused).</summary>
    static int Gained(Game game, StepGoal g) => g.Held ?? BankCount(game, g.Item) - g.StartCount;

    /// <summary>How long the step has run: up to Pause while the queue is paused (Resume moves the start on by the pause).</summary>
    TimeSpan Elapsed(Step s) => (!State.Running && State.PausedUtc is DateTime p ? p : UtcNow) - s.StartedUtc;

    // ---- Astrology ----

    /// <summary>The constellation an Astrology action studies, with its knowledge and minor nodes (null: not a study action).</summary>
    public static GamesByMalcs.Melvor2.Entities.Astrology.ActiveAstrologyConstellation? Constellation(Game game, ActionRef a) =>
        (Starter.Component(game, a) as GamesByMalcs.Melvor2.Entities.Astrology.AstrologyActionComponent)?
            .ActiveConstellations.FirstOrDefault(kv => kv.Key.Id == a.Target).Value;

    static GamesByMalcs.Melvor2.Entities.Astrology.ActiveAstrologyConstellation? Constellation(Game game, Step s) => Constellation(game, s.Action);

    static double Knowledge(Game game, Step s) => Constellation(game, s)?.Knowledge ?? 0;

    /// <summary>Knowledge that opens minor node <paramref name="n"/> (1 = the first), or -1 past the last one.</summary>
    public static int NodeKnowledge(GamesByMalcs.Melvor2.Entities.Astrology.AstrologyConstellation c, int n) =>
        n >= 1 && n <= c.MinorNodeUnlockKnowledge.Count ? c.MinorNodeUnlockKnowledge[n - 1] : -1;

    /// <summary>Knowledge the step is aiming for: its amount, or what opens its minor node.</summary>
    static double KnowledgeGoal(Game game, Step s, StepGoal g) =>
        g.Goal == Goal.MinorNodes ? (Constellation(game, s) is { } c ? NodeKnowledge(c.Constellation, g.Amount) : -1) : g.Amount;

    /// <summary>How far the step is, e.g. "312 / 1,006"; with several goals, the one closest to being met.</summary>
    public string Progress(Game? game, Step s)
    {
        if (game == null || s.IsSell) return "";
        if (s.IsOpen) return $"{BankCount(game, s.Item):N0} in the bank";
        if (s.IsBury) return $"{PrayerCare.Points(game):N0} prayer points";
        return Progress(game, s, s.Or.Count == 0 ? s.First : s.Goals.OrderByDescending(g => Share(game, s, g)).First());
    }

    /// <summary>About how much of a goal is done, 0 to 1 (0 where that means nothing).</summary>
    double Share(Game game, Step s, StepGoal g)
    {
        double part = g.Goal switch
        {
            Goal.Level => Level(game, g.Skill) / Math.Max(1.0, g.Amount),
            Goal.BankCount => BankCount(game, g.Item) / Math.Max(1.0, g.Amount),
            Goal.MoreItems => s.Begun ? Gained(game, g) / Math.Max(1.0, g.Amount) : 0,
            Goal.Gold => ShopSource.Gp(game) / Math.Max(1.0, g.Amount),
            Goal.Currency => Money.Have(game, g.Item) / Math.Max(1.0, g.Amount),
            Goal.Times => s.Begun ? s.TimesDone / Math.Max(1.0, g.Amount) : 0,
            Goal.Minutes => s.Begun ? Elapsed(s).TotalMinutes / Math.Max(1.0, g.Amount) : 0,
            Goal.JournalLevel => JournalLevel(game, s) / Math.Max(1.0, g.Amount),
            Goal.ItemLeft => s.Begun && g.StartCount > g.Amount ? (g.StartCount - Owned(game, g.Item)) / (double)(g.StartCount - g.Amount) : 0,
            _ => 0,
        };
        return Math.Clamp(part, 0, 1);
    }

    string Progress(Game game, Step s, StepGoal g)
    {
        switch (g.Goal)
        {
            case Goal.Level: return $"level {Level(game, g.Skill)} / {g.Amount}";
            case Goal.BankCount:
                {
                    int n = BankCount(game, g.Item);
                    return $"{n:N0} / {g.Amount:N0}{Eta(s, n - g.StartCount, g.Amount - n)}";
                }
            case Goal.MoreItems:
                {
                    int got = s.Begun ? Gained(game, g) : 0;
                    return $"{got:N0} / {g.Amount:N0}{Eta(s, got, g.Amount - got)}";
                }
            case Goal.Knowledge:
                {
                    double k = Knowledge(game, s);
                    return $"{k:N0} / {g.Amount:N0} knowledge{Eta(s, (int)k - g.StartCount, (int)Math.Ceiling(g.Amount - k))}";
                }
            case Goal.MinorNodes:
                {
                    var c = Constellation(game, s);
                    if (c == null) return "";
                    double k = c.Knowledge, need = NodeKnowledge(c.Constellation, g.Amount);
                    if (need < 0) return $"it has {c.Constellation.MinorNodeUnlockKnowledge.Count} minor nodes";
                    return $"{Math.Min(c.AvailableMinorNodeCount, g.Amount)} / {g.Amount} open, {k:N0} / {need:N0} knowledge{Eta(s, (int)k - g.StartCount, (int)Math.Ceiling(need - k))}";
                }
            case Goal.Technique:
                return $"level {Finesse.Technique(game, g.Item)?.Experience.Level ?? 0} / {g.Amount}";
            case Goal.JournalLevel:
                return $"journal level {JournalLevel(game, s)} / {g.Amount}";
            case Goal.Observed:
                return Observed(game, s, g) ? "observed" : "watching for it (random)";
            case Goal.Gold:
                {
                    long gp = ShopSource.Gp(game);
                    return $"{gp:N0} / {g.Amount:N0} GP";
                }
            case Goal.ItemLeft:
                {
                    int n = Owned(game, g.Item);
                    return $"{n:N0} left, down to {g.Amount:N0}{Eta(s, g.StartCount - n, n - g.Amount)}";
                }
            case Goal.Currency:
                {
                    long have = Money.Have(game, g.Item);
                    return $"{have:N0} / {g.Amount:N0} {g.ItemName}{Eta(s, (int)Math.Clamp(have - g.StartCount, 0, int.MaxValue), (int)Math.Clamp(g.Amount - have, 0, int.MaxValue))}";
                }
            case Goal.Times:
                {
                    long done = s.Begun ? s.TimesDone : 0;
                    return $"{done:N0} / {g.Amount:N0}{Eta(s, (int)Math.Min(done, int.MaxValue), (int)Math.Min(g.Amount - done, int.MaxValue))}";
                }
            case Goal.MasteryRank: return Mastery.Progress(game, s.Action.Entity, g.Item, s.Resolved);
            case Goal.Minutes:
                if (!s.Begun) return Minutes(g.Amount);
                double left = g.Amount - Elapsed(s).TotalMinutes;
                return left > 0 ? $"{Minutes((int)Math.Ceiling(left))} left" : "done";
            default: return "";
        }
    }

    // "  ~12 min left", from the pace since the step began (shown after a minute, once the pace means something).
    string Eta(Step s, int gained, int left)
    {
        if (!s.Begun || s.Done || gained <= 0 || left <= 0) return "";
        double minutes = Elapsed(s).TotalMinutes;
        if (minutes < 1) return "";
        double eta = left / (gained / minutes);
        return eta < 1 ? "  ~1 min left" : eta < 120 ? $"  ~{Math.Ceiling(eta)} min left"
            : eta < 48 * 60 ? $"  ~{eta / 60:0.#} h left" : $"  ~{eta / 1440:0.#} days left";
    }

    /// <summary>
    /// About how many hours the steps still to do take, and how many of them can't be timed (a gold goal, combat or
    /// thieving by level, a fight before it has run a minute, an observation). The running step goes by its pace so far once it has a minute of it; the rest
    /// by the planner's rates (the game's base speeds, or your own from Astrolabe Tools). Levels and bank counts carry
    /// from step to step, so a second step to a higher level only counts the XP past the first.
    /// </summary>
    public (double Hours, int Untimed) TimeLeft(Game game)
    {
        PlanData? data = PlanData.Loaded;
        var xpAt = new Dictionary<string, double>();
        var bankAt = new Dictionary<string, int>();
        double hours = 0;
        int untimed = 0;
        foreach (Step s in State.Steps)
        {
            if (s.Done || s.PassedOver) continue;
            double? h = null;
            try { h = StepHours(game, data, s, xpAt, bankAt); } catch { }
            if (h is double v && v >= 0 && !double.IsInfinity(v)) hours += v;
            else untimed++;
        }
        return (hours, untimed);
    }

    double? StepHours(Game game, PlanData? data, Step s, Dictionary<string, double> xpAt, Dictionary<string, int> bankAt)
    {
        if (s.IsErrand) return 0;   // done in a moment
        ActionRef act = s.Resolved ?? s.Action;
        PlanData.Rate? rate = data == null || s.IsBest && s.Resolved == null ? null : Starter.RateFor(game, data, act);
        if (s.Or.Count == 0) return GoalHours(game, s, s.First, act, rate, xpAt, bankAt);

        // The goal met first ends the step. Only its target carries on to later steps; the others get what comes in
        // meanwhile.
        double? best = null;
        StepGoal? ends = null;
        Dictionary<string, double> xpEnd = xpAt;
        Dictionary<string, int> bankEnd = bankAt;
        foreach (StepGoal g in s.Goals)
        {
            var xp = new Dictionary<string, double>(xpAt);
            var bank = new Dictionary<string, int>(bankAt);
            if (GoalHours(game, s, g, act, rate, xp, bank) is not double h || h < 0 || double.IsInfinity(h) || h >= best) continue;
            (best, ends, xpEnd, bankEnd) = (h, g, xp, bank);
        }
        if (best is not double hours) return null;
        foreach (StepGoal g in s.Goals)
        {
            if (g == ends || rate == null) continue;
            if (g.Goal == Goal.Level && g.Skill == act.Entity && game.Entities.TryGetObjectById(g.Skill, out GameEntity? e)
                && e?.Components.Values.OfType<ExperienceComponent>().FirstOrDefault() is { } xc)
                xpEnd[g.Skill] = (xpAt.TryGetValue(g.Skill, out double x) ? x : xc.Xp) + rate.Xp * hours;
            else if (g.Goal is Goal.BankCount or Goal.MoreItems && g.Item != ends?.Item)
            {
                string item = Catalog.Local(g.Item);
                double per = rate.Out.Where(o => Catalog.Local(o.Item) == item).Sum(o => o.PerHour);
                bankEnd[g.Item] = (bankAt.TryGetValue(g.Item, out int n) ? n : BankCount(game, g.Item)) + (int)Math.Min(per * hours, int.MaxValue / 2);
            }
        }
        foreach (var kv in xpEnd) xpAt[kv.Key] = kv.Value;
        foreach (var kv in bankEnd) bankAt[kv.Key] = kv.Value;
        return hours;
    }

    /// <summary>
    /// Hours of making plus the gathering they take, for a Fastest XP or Most GP step that gathers its ingredients.
    /// Before it has picked an action its rate counts the gathering already.
    /// </summary>
    double WithGathering(Game game, Step s, ActionRef act, double hours, Dictionary<string, int> bankAt)
    {
        if (!s.IsBest || s.IsMastery || s.IsTech || s.Resolved == null || s.Funding is not (Funding.Self or Funding.BankThenSelf)) return hours;
        int Count(string id)
        {
            // With what the gathering steps in front of it bring in.
            int have = bankAt.TryGetValue(id, out int n) ? n : BankCount(game, id);
            if (s.Funding == Funding.BankThenSelf) return have;
            return s.Reserve.TryGetValue(id, out int keep) ? Math.Max(0, have - keep) : 0;
        }
        double gather = Starter.Gathering(game, s.Funding, Count)(act, hours);
        return double.IsInfinity(gather) ? hours : hours + gather;
    }

    /// <summary>Hours of making left until the first of the step's goals that can be timed; NaN when none can.</summary>
    double MakingLeft(Game game, Step s, ActionRef act, PlanData.Rate rate)
    {
        double left = double.NaN;
        foreach (StepGoal g in s.Goals)
            if (GoalHours(game, s, g, act, rate, new(), new(), making: true) is double h && h >= 0 && !(left <= h)) left = h;
        return left;
    }

    /// <summary>Hours until one of a step's goals is met (null: it can't be timed), carrying levels and bank counts.</summary>
    /// <param name="making">Only the time spent on the action itself: no gathering its ingredients counted in.</param>
    double? GoalHours(Game game, Step s, StepGoal g, ActionRef act, PlanData.Rate? rate, Dictionary<string, double> xpAt, Dictionary<string, int> bankAt, bool making = false)
    {
        switch (g.Goal)
        {
            case Goal.Minutes:
                return Math.Max(0, g.Amount - (s.Begun ? Elapsed(s).TotalMinutes : 0)) / 60;
            case Goal.Level:
                {
                    string skill = g.Skill.Length > 0 ? g.Skill : s.Action.Entity;
                    if (!game.Entities.TryGetObjectById(skill, out GameEntity? e) || e == null) return null;
                    ExperienceComponent? xc = e.Components.Values.OfType<ExperienceComponent>().FirstOrDefault();
                    if (xc == null) return null;
                    double from = xpAt.TryGetValue(skill, out double x) ? x : xc.Xp;
                    double to = xc.Table.GetXpForLevel(Math.Min(g.Amount, LevelCap(game, skill)));
                    xpAt[skill] = Math.Max(from, to);
                    if (to <= from) return 0;
                    double perHour = rate?.Xp ?? 0;
                    if (s.IsBest && s.Resolved == null)
                        foreach (var (_, v) in Starter.BestScored(game, s.Action.Entity, s.Funding, s.UseRewardMode))
                            if (!double.IsNaN(v) && v > perHour) perHour = v;
                    return perHour > 0 ? making ? (to - from) / perHour : WithGathering(game, s, act, (to - from) / perHour, bankAt) : null;
                }
            case Goal.BankCount:
            case Goal.MoreItems:
                {
                    int have = bankAt.TryGetValue(g.Item, out int b) ? b : BankCount(game, g.Item);
                    int got = g.Goal == Goal.MoreItems && s.Begun ? Gained(game, g) : 0;
                    int left = g.Goal == Goal.BankCount ? g.Amount - have : g.Amount - got;
                    bankAt[g.Item] = have + Math.Max(0, left);
                    if (left <= 0) return 0;
                    // The running step's own pace, once it has a minute of it.
                    if (s.Begun && Pace(s, g.Goal == Goal.BankCount ? BankCount(game, g.Item) - g.StartCount : got) is double pace)
                        return left / pace;
                    string item = Catalog.Local(g.Item);
                    double per = rate?.Out.Where(o => Catalog.Local(o.Item) == item).Sum(o => o.PerHour) ?? 0;
                    return per > 0 ? left / per : null;
                }
            case Goal.ItemLeft:
                {
                    int have = bankAt.TryGetValue(g.Item, out int b) ? b : Owned(game, g.Item);
                    int left = have - g.Amount;
                    if (left <= 0) return 0;
                    bankAt[g.Item] = g.Amount;
                    if (s.Begun && Pace(s, g.StartCount - Owned(game, g.Item)) is double pace) return left / pace;
                    string item = Catalog.Local(g.Item);
                    double per = rate?.In.Where(o => Catalog.Local(o.Item) == item).Sum(o => o.PerHour) ?? 0;
                    return per > 0 ? left / per : null;
                }
            case Goal.Currency:
                {
                    long have = Money.Have(game, g.Item);
                    if (have >= g.Amount) return 0;
                    return s.Begun && Pace(s, (int)Math.Clamp(have - g.StartCount, 0, int.MaxValue)) is double pace ? (g.Amount - have) / pace : null;
                }
            case Goal.Times:
                {
                    long done = s.Begun ? s.TimesDone : 0;
                    long left = g.Amount - done;
                    if (left <= 0) return 0;
                    // The running step's own pace, once it has a minute of it (combat has no planner rates, so a kill or
                    // dungeon run step is only timed this way).
                    if (s.Begun && Pace(s, (int)Math.Min(done, int.MaxValue)) is double pace) return left / pace;
                    return TimesHours(rate, left) is not double times ? null : making ? times : WithGathering(game, s, act, times, bankAt);
                }
            case Goal.JournalLevel:
                {
                    if (Hunting.Animal(game, act) is not { } animal) return null;
                    var jx = animal.JournalEntry.Experience;
                    double left = jx.Table.GetXpForLevel(Math.Min(g.Amount, jx.LevelCap)) - jx.Xp;
                    if (left <= 0) return 0;
                    double perHour = Hunting.JournalXpPerHour(game, animal);
                    return perHour > 0 ? left / perHour : null;
                }
            case Goal.Technique:
                {
                    var tech = Finesse.Technique(game, g.Item);
                    if (tech == null) return null;
                    double to = tech.Experience.Table.GetXpForLevel(Math.Min(g.Amount, tech.Experience.LevelCap));
                    double left = to - tech.Experience.Xp;
                    if (left <= 0) return 0;
                    double perHour = Finesse.TechXpHourFor(game, act, tech);
                    return perHour > 0 ? left / perHour : null;
                }
            case Goal.MasteryRank:
                return Mastery.HoursTo(game, s.Action.Entity, g.Item, s.Funding);
            case Goal.Knowledge:
            case Goal.MinorNodes:
                {
                    // Knowledge only grows on the constellation studied: its pace so far, else knowledge per study over the study time.
                    var c = Constellation(game, s);
                    if (c == null) return null;
                    double left = KnowledgeGoal(game, s, g) - c.Knowledge;
                    if (KnowledgeGoal(game, s, g) < 0) return null;
                    if (left <= 0) return 0;
                    if (s.Begun && Pace(s, (int)c.Knowledge - g.StartCount) is double pace) return left / pace;
                    double per = c.Stats.Knowledge.Value, ms = c.Stats.Interval.Value;
                    return per > 0 && ms > 0 ? left / per * ms / 3_600_000 : null;
                }
            default:
                return null;
        }
    }

    /// <summary>Items an hour since the step began, once it has run a minute (null before).</summary>
    double? Pace(Step s, int gained)
    {
        double hours = Elapsed(s).TotalHours;
        return hours >= 1.0 / 60 && gained > 0 ? gained / hours : null;
    }

    /// <summary>
    /// The observation the step waits for has been seen: the requirement it meets on the action it opens is met. If
    /// that requirement can't be found any more (the game changed), there is nothing left to wait for.
    /// </summary>
    static bool Observed(Game game, Step s, StepGoal goal)
    {
        if (s.Opens == null) return true;
        try
        {
            foreach (var g in Catalog.Groups(game, s.Opens))
                foreach (var c in g.Conditions)
                    if (c is GamesByMalcs.Melvor2.Entities.Astrology.Statistics.AstrologyEventStatisticCondition ae && ae.Event.Id == goal.Item)
                        return ae.IsMet;
        }
        catch { }
        return true;
    }

    /// <summary>The first of the step's goals that is met, or null. Before the step begins only goals about how things
    /// stand (a level, a bank count) can be; the ones counted from its start can't.</summary>
    public StepGoal? Met(Game game, Step s) => s.Goals.FirstOrDefault(g => Reached(game, s, g));

    bool Reached(Game game, Step s, StepGoal g) => g.Goal switch
    {
        Goal.Level => Level(game, g.Skill) >= g.Amount,
        Goal.BankCount => BankCount(game, g.Item) >= g.Amount,
        Goal.MoreItems => s.Begun && Gained(game, g) >= g.Amount,
        Goal.Minutes => s.Begun && Elapsed(s).TotalMinutes >= g.Amount,
        Goal.Times => s.Begun && s.TimesDone >= g.Amount,
        Goal.Gold => ShopSource.Gp(game) >= g.Amount,
        Goal.Technique => (Finesse.Technique(game, g.Item)?.Experience.Level ?? 0) >= g.Amount,
        Goal.JournalLevel => JournalLevel(game, s) >= g.Amount,
        Goal.Observed => Observed(game, s, g),
        Goal.Knowledge => Knowledge(game, s) >= g.Amount,
        Goal.MasteryRank => Mastery.Reached(game, s.Action.Entity, g.Item),
        // Past the last node there is nothing to wait for.
        Goal.MinorNodes => Constellation(game, s) is { } c && (c.AvailableMinorNodeCount >= g.Amount || NodeKnowledge(c.Constellation, g.Amount) < 0),
        Goal.ItemLeft => Owned(game, g.Item) <= g.Amount,
        Goal.Currency => Money.Have(game, g.Item) >= g.Amount,
        _ => false,
    };

    // ---- running ----

    bool _bankFullNoted;
    double _nextSlayer, _nextFeed, _buffAt, _nextOfflineFeed, _nextFightFeed;
    string _buffFor = "", _foodNote = "";
    GamesByMalcs.Melvor2.Data.Items.Item? _buff;
    readonly Dictionary<string, int> _offlineAte = new();

    void Feed(Game game, double now)
    {
        ActionRef? cur = Starter.Current(game);
        if (cur == null || !Finesse.Handles(game, cur.Entity)) return;
        // The best buff food for what is running, worked out again every few minutes (levels and gear change it).
        string key = cur.Entity + "|" + cur.Target;
        // Used up: look for another right away.
        if (key != _buffFor || now >= _buffAt || (_buff != null && BankCount(game, _buff.Id) <= 0))
        {
            _buffFor = key;
            _buffAt = now + 180;
            if (game.Entities.TryGetObjectById(cur.Entity, out GamesByMalcs.Melvor2.Entities.GameEntity? e) && e is GamesByMalcs.Melvor2.Components.CombatFood.IFoodEntity fe)
                _buff = Finesse.BuffFood(game, fe, cur, State.FoodRules);
        }
        string did = Finesse.Feed(game, cur, _buff, State.FinesseFloor, State.FoodRules);
        // During time away every heal would be its own history line; count them and say it once when the game is back.
        if (_offline && System.Text.RegularExpressions.Regex.Match(did, @"^ate (\d+) (.+?) \(") is { Success: true } m)
        {
            _offlineAte.TryGetValue(m.Groups[2].Value, out int n);
            _offlineAte[m.Groups[2].Value] = n + int.Parse(m.Groups[1].Value);
            return;
        }
        if (did.Length > 0 && did != _foodNote)
        {
            // Nothing left to eat: worth an alert, unless the queue does something about it itself (Options: when a step runs out).
            if (!did.StartsWith(Finesse.NoFood)) Note($"{cur.Label}: {did}");
            else if (!State.Running || State.FoodOut == FoodOut.KeepGoing) Raise($"{cur.Label}: {did}");
        }
        _foodNote = did.StartsWith("ate") ? "" : did;   // repeat "ate" notes, not "no healing food" ones
    }

    /// <summary>
    /// The game screen was just created for a character, before any frame: get ready now, because the game may
    /// start catching up on time away straight after (frames are paused while it does).
    /// </summary>
    public void Attach(Game game)
    {
        lock (_gate)
        {
            _mainThread = Environment.CurrentManagedThreadId;
            _lastOnlineUtc = default;   // a game just loaded: time away counts from its save
            Hook(game);
            if (game.CharacterName != _character) LoadFor(game.CharacterName);
        }
    }

    /// <summary>Once per game tick, from <see cref="OfflineTicker"/>: online ticks only note the time; offline ticks
    /// run the queue every two game seconds.</summary>
    public void GameTick(Game game)
    {
        if (_mainThread == -1 || Environment.CurrentManagedThreadId == _mainThread)
        {
            _lastOnlineUtc = DateTime.UtcNow;
            return;
        }
        bool feeding = State.FinesseFood;
        if (!(State.Running || feeding) || !HasCharacter || game.CharacterName != _character || _game != game) return;
        if (!_wasOffline)
        {
            _wasOffline = _hadOffline = true;
            _simSeconds = _nextOfflineRun = _nextOfflineFeed = 0;
            _offlineSteps = State.Steps.Count(x => x.Done);
            // Time away starts when the game last ran: the last frame, or for a game just loaded, its save time.
            _virtualBase = _lastOnlineUtc != default ? _lastOnlineUtc : game.LoadedSaveTimestamp.ToUniversalTime();
        }
        _simSeconds += GamesByMalcs.Melvor2.Core.Constants.TickInterval / 1000.0;
        // Thieving and agility food during time away too: without this the game auto-eats the sushi all night.
        if (feeding && _simSeconds >= _nextOfflineFeed)
        {
            _nextOfflineFeed = _simSeconds + 1;
            lock (_gate)
            {
                _offline = true;
                _virtualUtc = _virtualBase.AddSeconds(_simSeconds);
                try { Feed(game, _lastNow + _simSeconds); }
                catch (Exception e) { _log("Food while the game was closed: " + e.Message); _nextOfflineFeed = double.MaxValue; }
                finally { _offline = false; }
            }
        }
        if (!State.Running || _simSeconds < _nextOfflineRun) return;
        _nextOfflineRun = _simSeconds + 2;
        lock (_gate)
        {
            _offline = true;
            _virtualUtc = _virtualBase.AddSeconds(_simSeconds);
            try { RunQueue(game, _lastNow + _simSeconds); }
            catch (Exception e) { _log("While the game was closed: " + e.Message); _nextOfflineRun = double.MaxValue; }
            finally { _offline = false; }
        }
    }

    /// <summary>
    /// A rare event bonus (an Aurora: faster actions and more XP in one skill) waits for "Activate Now" in that skill's
    /// Rare Events panel. Turns it on once a step is training that skill. Its time only runs down while that skill is
    /// trained, so nothing needs pausing when the queue moves on to another skill.
    /// </summary>
    void UseRareEvents(Game game, IEnumerable<Step> steps)
    {
        if (!State.RareEvents) return;
        foreach (Step s in steps)
        {
            if (!s.Begun || s.Done) continue;
            string ent = s.Effective.Entity;
            if (ent.Length == 0 || !game.Entities.TryGetObjectById(ent, out GameEntity? e) || e == null) continue;
            foreach (var r in e.Components.Values.OfType<GamesByMalcs.Melvor2.Components.RareEvents.RareEventsComponent>())
            {
                if (r.ActiveBonuses is not { IsActivated: false } waiting || waiting.ChargesLeft <= 0) continue;
                waiting.Activate();
                Note($"{Label(s)}: turned on the {waiting.Event.DisplayName.Singular} rare event in {e.DisplayName.Text} ({waiting.ChargesLeft:N0} min left)");
            }
        }
    }

    // Back from time away: the step timers ran on game time, so start them fresh; then the alerts and the window.
    void AfterOffline()
    {
        _wasOffline = false;
        if (_hadOffline)
        {
            _hadOffline = false;
            _nextCheck = _nextSlayer = _nextFeed = _buffAt = _nextFightFeed = 0;
            foreach (Step x in State.Steps) x.ClockChanged();
            int moved = State.Steps.Count(x => x.Done) - _offlineSteps;
            if (moved > 0) Note($"While the game was closed, the queue finished {moved} step{(moved == 1 ? "" : "s")}.");
            if (_offlineAte.Count > 0)
            {
                Note("While the game was closed, healed with " + string.Join(", ", _offlineAte.Select(kv => $"{kv.Value:N0} {kv.Key}")) + " to keep the buff food for its bonus.");
                _offlineAte.Clear();
            }
            foreach (string a in _pendingAlerts)
            {
                if (State.Alerts) Alert?.Invoke(a);
                Messages.Publish("course.alert", a);
            }
            _pendingAlerts.Clear();
            _pendingChanged = true;
        }
        if (!_pendingChanged) return;
        _pendingChanged = false;
        Save();
        Changed?.Invoke();
    }

    public void Tick(Game? game, double now)
    {
        if (game == null) { _character = ""; return; }
        lock (_gate) TickOnline(game, now);
    }

    /// <summary>Milliseconds each part of this frame's work took (the frame's slow parts get logged by CourseMod).</summary>
    internal readonly Dictionary<string, double> Spent = new();
    void Took(string what, long start) => Spent[what] = Spent.GetValueOrDefault(what) + System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    void TickOnline(Game game, double now)
    {
        if (GameAccess.IsComputingOffline) return; // a loader whose frames keep running during time away
        _mainThread = Environment.CurrentManagedThreadId;
        _lastNow = now;
        _lastOnlineUtc = DateTime.UtcNow;
        Hook(game);
        if (game.CharacterName != _character) LoadFor(game.CharacterName);
        if (_wasOffline || _hadOffline || _pendingChanged) AfterOffline();

        // Slayer rules all the time (Options), unless a Slayer tasks step is applying them already.
        if (State.SlayerAlways && now >= _nextSlayer && !GameAccess.IsComputingOffline
            && !(State.Running && CurrentSteps().Any(x => x.IsSlayer)))
        {
            _nextSlayer = now + 5;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { string did = Slayer.ApplyRules(game, State); if (did.Length > 0) Note("Slayer: " + did); } catch { }
            Took("slayer rules", t0);
        }

        // Thieving and agility food, whatever started the action: buff food on, heal before a failure can hurt.
        if (State.FinesseFood && now >= _nextFeed && !GameAccess.IsComputingOffline)
        {
            _nextFeed = now + 0.5;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Feed(game, now); } catch (Exception e) { Log("Food: " + e.Message); }
            Took("thieving/agility food", t0);
        }

        // Combat food, whatever started the fight: heal before the monster's hits can get past the game's auto-eat.
        // During time away the game's own auto-eat is left to it.
        if (State.FightHeal && now >= _nextFightFeed && !GameAccess.IsComputingOffline)
        {
            _nextFightFeed = now + 0.25;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                string ate = Finesse.FeedFight(game, State.FightHealBelow, State.FightFloor, State.FightKeepBonus, State.FoodRules);
                if (ate.Length > 0)
                {
                    Step? fighting = State.Running ? CurrentSteps().FirstOrDefault(x => !x.Done && Gear.IsCombat(game, x.Effective.Entity)) : null;
                    Note($"{(fighting != null ? Label(fighting) : "Combat")}: {ate}");
                }
            }
            catch (Exception e) { Log("Fight food: " + e.Message); }
            Took("fight food", t0);
        }

        RunQueue(game, now);
    }

    // The steps' turn: twice a second while playing, every two game seconds while the game catches up on time away.
    void RunQueue(Game game, double now)
    {
        if (!State.Running || now < _nextCheck) return;
        _nextCheck = now + 0.5;

        if (State.BankGuard && BankFull(game))
        {
            if (!_bankFullNoted)
            {
                _bankFullNoted = true;
                PauseNow("Paused: the bank is full");
                Raise("Paused: the bank is full. Make room (or add a Sell step) and press Resume.");
                Save();
                Notify();
            }
            return;
        }
        _bankFullNoted = false;

        bool changed = false;
        List<Step> spent = Recovery.Spent(State.Steps);
        if (spent.Count > 0) changed = State.Steps.RemoveAll(spent.Contains) > 0;
        List<Step> current = CurrentSteps().ToList();
        if (current.Count == 0) { Finish(game, now); return; }
        _loopAt = 0;

        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (Step s in current) changed |= Run(game, s, now);
        Took("steps", t0);
        t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        UseRareEvents(game, CurrentSteps());
        Took("rare events", t0);
        // Mastery Guild "equip this item" tasks: put the item on for a moment, then your own gear back.
        if (State.MasteryEquip && now >= _wearAt)
        {
            _wearAt = now + 30;
            t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            string worn = Mastery.WearTasks(game, null, State.KeepUpgrades ? Note : null);
            Took("Mastery equip tasks", t0);
            if (worn.Length > 0) { Note("Mastery Guild: " + worn); changed = true; }
        }
        // Traps, trapless and bait the queue changed go back once no step is hunting.
        if (State.HuntRestore.Count > 0 && !CurrentSteps().Any(x => !x.Done && Hunting.Animal(game, x.Effective) != null))
        {
            string huntBack = Hunting.Restore(game, State);
            if (huntBack.Length > 0) Note("Put back " + huntBack);
            changed = true;
        }
        // The priority fish and bait a Mastery step picked go back once no Mastery step is fishing.
        if (State.FishRestore.Count > 0 && !CurrentSteps().Any(x => !x.Done && x.IsMastery && x.Resolved != null && Mastery.FishSpot(game, x.Resolved) != null))
        {
            string back = Mastery.RestoreFishing(game, State);
            if (back.Length > 0) Note("Put back " + back);
            changed = true;
        }
        if (State.RemovesFinished && !State.Loop && State.Steps.RemoveAll(x => x.Finished) > 0) changed = true;
        // Recipes a finished (or switched-away) step changed to the Sacrificial Anvil or Astral Offerings go back.
        if (State.RewardRestore.Count > 0)
        {
            int had = State.RewardRestore.Count;
            RewardModes.Restore(game, State, CurrentSteps().Where(x => !x.Done).Select(x => x.Effective));
            changed |= State.RewardRestore.Count != had;
        }

        // While the step waits for materials, the idle action uses the free time.
        List<Step> after = CurrentSteps().ToList();
        if (after.Count > 0 && after.All(s => s.Waiting) && State.Idle != null && !Starter.IsRunning(game, State.Idle))
            { WearIdle(game); Starter.Start(game, State.Idle); }

        Status = string.Join("  +  ", after.Select(s => $"{Label(s)}: {(s.State.Length > 0 ? s.State : "starting")}"));
        t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (changed) { Save(); Notify(); }
        // A Times goal's count changes without anything else changing: save it now and then, so closing the game keeps it.
        else if (_countDirty && now >= _countSaveAt) { _countSaveAt = now + 30; Save(); }
        Took("save", t0);
    }

    /// <summary>History for a Mastery step moving on: the task it finished, and the one it starts.</summary>
    void NoteMastery(Game game, Step s, ActionRef top)
    {
        Mastery.Pick? was = s.MasteryTask, next = Mastery.On(game, s.Action.Entity, top);
        if (next != null && (next.Task.IsComplete || next.Task == was?.Task)) next = null;
        s.MasteryTask = next;
        string done = was != null && was.Task.IsComplete ? $"finished {Mastery.Describe(was.Task)} (+{was.Points} point{(was.Points == 1 ? "" : "s")}); " : "";
        if (next != null) Note($"{s.Action.Label}: {done}next, {Mastery.Describe(next.Task)}");
        else if (done.Length > 0) Note($"{s.Action.Label}: {done.TrimEnd(' ', ';')}");
    }

    /// <summary>"Woodcutting: Mahogany Tree", or for a train-a-skill step "Train Woodcutting (Mahogany Tree)".</summary>
    public static string Label(Step s) =>
        (s.IsBest || s.IsSlayer ? s.Resolved != null ? $"{s.Action.Label} ({Short(s.Resolved.Label)})" : s.Action.Label : s.Action.Label)
        + (!s.IsBest ? "" : s.Funding == Funding.None ? ", nothing from the bank" : s.Funding == Funding.Self ? ", self-funded" : s.Funding == Funding.BankThenSelf ? ", bank then gathered" : "");

    // "Agility: Jump 3 (best path) (Simple Path)" -> "Jump 3: Simple Path"
    static string Short(string label)
    {
        string t = label[(label.IndexOf(':') + 1)..].Replace(" (best path)", "").Trim();
        int p = t.LastIndexOf(" (", StringComparison.Ordinal);
        return p > 0 && t.EndsWith(')') ? t[..p] + ": " + t[(p + 2)..^1] : t;
    }

    void WearIdle(Game game)
    {
        if (!State.AutoGear || State.Idle == null || !Gear.IsCombat(game, State.Idle.Entity)) return;
        if (State.SkillGear.TryGetValue(State.Idle.Entity, out string? id) && id.Length > 0) Gear.Swap(game, id);
    }

    static bool BankFull(Game game)
    {
        ActionComponent? any = Catalog.AnyAction(game);
        return any != null && any.Inventory.MaxStacks > 0 && any.Inventory.StackCount >= any.Inventory.MaxStacks;
    }

    // One step's turn. Returns true when something visible changed.
    bool Run(Game game, Step s, double now)
    {
        int index = State.Steps.IndexOf(s);
        string StartIt(ActionRef r)
        {
            // Hunting: the best trap (or trapless), and bait for a guild task that counts only baited catches.
            if (State.HuntTune && Hunting.Animal(game, r) is { } hAnimal)
            {
                var (hDid, hProblem) = Hunting.Prepare(game, State, hAnimal, s.IsMastery && Mastery.NeedsBait(s.MasteryTask ?? Mastery.On(game, s.Action.Entity, r)));
                if (hDid.Length > 0) Note($"{Label(s)}: {hDid}");
                if (hProblem.Length > 0) return hProblem;
            }
            string started = Starter.Start(game, r);
            if (started.Length == 0 && State.FollowView) ShowCurrentSkill();
            return started;
        }

        // "Only if": looked at once, when the step's turn comes. A step whose goal is met already needs no look.
        if (!s.Begun && !s.Cleared && s.OnlyIf.Count > 0)
        {
            if (now < s.RetryAt) return false;
            if (!s.IsErrand && Met(game, s) != null) return Done(s, $"{s.Action.Label}: goal already met", "already met");
            if (s.OnlyIf.FirstOrDefault(c => !c.Holds(game)) is { } fails)
            {
                if (s.IfNot == IfNot.Skip) return PassBy(s, $"Step {index + 1}, {Label(s)}: passed by, it runs only if {fails.Text()}");
                s.RetryAt = now + 5;
                s.Waiting = true;
                string until = $"waiting until {fails.Text()}";
                if (s.State == until) return false;
                if (s.State.Length == 0) Note($"Step {index + 1}, {Label(s)}: {until}");
                s.State = until;
                return true;
            }
            s.Cleared = true;
            s.Waiting = false;
            s.RetryAt = 0;
            s.State = "";
        }

        if (s.IsSell)
        {
            string sold = Starter.Sell(game, s.Item, s.Amount);
            if (sold.Length == 0) return Done(s, $"Sold {s.ItemName} down to {s.Amount:N0}", "done");
            return Skip(s, $"Sell {s.ItemName}: {sold}");
        }

        if (s.IsBury)
        {
            long had = PrayerCare.Points(game);
            if (had >= s.Amount) return Done(s, $"{s.Action.Label}: {had:N0} prayer points already", "done");
            string buried = PrayerCare.Bury(game, s.Amount - had, PrayerCare.Needed(game, CurrentSteps()), out _,
                s.Item == PrayerCare.AnyBones ? "" : s.Item);
            if (buried.Length > 0) Note($"{Label(s)}: {buried}");
            long have = PrayerCare.Points(game);
            if (have >= s.Amount) return Done(s, $"{s.Action.Label}: {have:N0} prayer points", "done");
            return Skip(s, $"{Label(s)}: not enough bones in the bank, {have:N0} of {s.Amount:N0} prayer points");
        }

        if (s.IsOpen)
        {
            if (now < s.RetryAt) return false;
            string why = Starter.Open(game, s.Item, s.Amount, out int opened);
            if (why.Length == 0) return Done(s, opened > 0 ? $"Opened {opened:N0} {s.ItemName}" : $"{s.Action.Label}: nothing to open", "done");
            s.RetryAt = now + 10;
            string state = "waiting: " + why;
            if (s.State == state) return false;
            s.State = state;
            s.Waiting = true;
            return true;
        }

        if (s.IsShop)
        {
            if (now < s.RetryAt) return false;
            string why = ShopSource.Buy(game, s);
            if (why.Length == 0) return Done(s, $"{s.Action.Label}: {s.Amount:N0} {s.ItemName} in the bank", "done");
            if (ShopSource.Locked(game, s.Action.Target) && MakeInstead(game, s, why)) return true;
            s.RetryAt = now + 10;
            string state = "waiting: " + why;
            if (s.State == state) return false;
            s.State = state;
            s.Waiting = true;
            return true;
        }

        if (!s.Begun && Met(game, s) != null)
            return Done(s, $"{s.Action.Label}: goal already met", "already met");

        bool switched = false;
        // Slayer tasks: every few seconds apply the reroll/extend rules and fight the top task (a finished task moves on).
        if (s.IsSlayer && now >= s.BestCheckAt)
        {
            s.BestCheckAt = now + 3;
            string did = Slayer.ApplyRules(game, State);
            if (did.Length > 0) Note("Slayer: " + did);
            ActionRef? top = Slayer.Pick(game, State, s.FailedUntil, now);
            if (top != null && (s.Resolved == null || s.Resolved.Target != top.Target || s.Resolved.Area != top.Area))
            {
                if (s.Resolved != null) Note($"Slayer tasks: next, {top.Label}");
                s.Resolved = top;
                switched = true;
                if (s.Begun) { s.Waiting = true; s.RetryAt = 0; }
            }
            if (top == null)
            {
                if (s.Resolved != null) Starter.Component(game, s.Resolved)?.TryStop(true);
                s.Resolved = null;
                s.Waiting = true;
                s.State = "waiting: no slayer task you can fight (locked areas or monsters you skip)";
            }
        }

        // Train a skill: every 10 seconds, look for a better action than the one running (new unlocks as you level).
        if (s.IsBest && now >= s.BestCheckAt)
        {
            s.BestCheckAt = now + 10;
            // Most GP and Fastest XP rank actions by the planner's rates. The Course window starts loading them, but
            // a queue that runs from the start of a session may never have had the window open.
            PlanData.Get(Folder, Log);
            bool CanTry(ActionRef c) => !s.FailedUntil.TryGetValue(c.Target, out double until) || now >= until;
            ActionRef? top = s.Funding == Funding.BankThenSelf && !s.IsMastery && !s.IsTech
                ? Ingredients.Pick((s.IsGold ? Starter.GoldScored(game, s.Action.Entity, s.Funding) : Starter.BestScored(game, s.Action.Entity, s.Funding, s.UseRewardMode))
                    .Where(x => CanTry(x.Ref)).ToList(), s.Resolved)
                : Starter.BestFor(game, s.Action.Entity, s.Action.Target, s.Funding, s.UseRewardMode).FirstOrDefault(CanTry);
            if (top != null && (s.Resolved == null || s.Resolved.Target != top.Target || s.Resolved.Area != top.Area))
            {
                if (s.IsMastery) NoteMastery(game, s, top);
                else if (s.Resolved != null) Note($"{s.Action.Label}: switching to {top.Label}");
                s.Resolved = top;
                switched = true;
                if (s.Begun) { s.Waiting = true; s.RetryAt = 0; }
            }
            // Same action, but its task finished (the next tier of it is now the quickest): note it.
            else if (s.IsMastery && top != null)
            {
                if (s.MasteryTask is { } mDone && mDone.Task.IsComplete) NoteMastery(game, s, top);
                else if (s.MasteryTask == null && Mastery.On(game, s.Action.Entity, top) is { } mOn && !mOn.Task.IsComplete) s.MasteryTask = mOn;
            }
            // Hunting for a task: bait on when the task counts only baited catches, and the best trap.
            if (s.IsMastery && State.HuntTune && s.Resolved != null && Hunting.Animal(game, s.Resolved) is { } mAnimal)
            {
                var (mDid, _) = Hunting.Prepare(game, State, mAnimal, Mastery.NeedsBait(s.MasteryTask ?? Mastery.On(game, s.Action.Entity, s.Resolved)));
                if (mDid.Length > 0) { Note($"{s.Action.Label}: {mDid}"); switched = true; }
            }
            // Fishing for a task: the priority fish and bait that help it.
            if (s.IsMastery && State.MasteryTune && s.Resolved != null)
            {
                string tuned = Mastery.TuneFishing(game, State, s.Resolved, s.MasteryTask ?? Mastery.On(game, s.Action.Entity, s.Resolved));
                if (tuned.Length > 0) { Note($"{s.Action.Label}: {tuned}"); switched = true; }
            }
            if (top == null && s.Resolved == null)
            {
                s.Waiting = true;
                s.State = PlanData.Loaded == null && (s.IsGold || s.Funding != Funding.Bank) ? "waiting for the planner data (" + PlanData.State + ")"
                    : s.Funding == Funding.None ? "waiting: everything here uses something from the bank"
                    : s.Funding == Funding.Self ? "waiting: nothing here can be gathered for at your levels"
                    : s.Funding == Funding.BankThenSelf && !s.IsMastery ? "waiting: nothing here has its ingredients in the bank or can be gathered for at your levels"
                    : s.IsMastery && s.Funding == Funding.Bank ? "waiting: no Mastery Guild task left that Course can work on with what's in the bank"
                    : s.IsMastery ? "waiting: no Mastery Guild task left that Course can work on (the rest are yours to do)"
                    : s.IsGold ? "waiting: nothing makes GP with what you have"
                    : Opener.IsShut(game, s.Action) ? "waiting: nothing to train yet"
                    : "waiting: nothing to train with what's in the bank (Materials: gather the ingredients itself would get them)";
            }
            // Most GP: turn what it made into GP.
            if (s.IsGold && s.SellOutput && s.Resolved != null)
                foreach (Item it in Catalog.Outputs(game, s.Resolved))
                    if (Queue.BankCount(game, it.Id) > 0) Starter.Sell(game, it.Id, 0);
        }
        ActionRef act = s.Effective;
        if ((s.IsBest || s.IsSlayer) && s.Resolved == null) return switched;

        // Steps that gather their own ingredients: out of what they may use, so gather more before making again.
        if (s.IsBest && (s.Funding is Funding.Self or Funding.BankThenSelf) && SelfFund(game, s, act, index, now)) return true;

        // Back from a pause: items gained from here count again, on top of what it had.
        if (s.Begun)
            foreach (StepGoal g in s.Goals)
                if (g.Held is int held) { g.StartCount = BankCount(game, g.Item) - held; g.Held = null; }

        // Too little in the bank for its next action: get the rest of what it needs first.
        if (Recover(game, s, act, now)) return true;

        if (!s.Begun || s.Waiting)
        {
            if (now < s.RetryAt) return switched;
            // Waiting for healing food (the idle action runs meanwhile).
            if (s.FoodWait)
            {
                bool none = Finesse.Handles(game, act.Entity) ? Finesse.OutOfHealing(game, State.FoodRules)
                    : Gear.IsCombat(game, act.Entity) && CombatSetup.NextFood(game) == null;
                if (none)
                {
                    s.RetryAt = now + RetryWait;
                    return switched;
                }
                s.FoodWait = false;
                Note($"{Label(s)}: there's healing food again; back to it");
            }
            // Combat loadout first, so the fight starts with the right gear. Only one combat step runs at a time.
            if (State.AutoGear && Gear.Wanted(game, State, s) is string gear)
            {
                string? before = Gear.CurrentId(game);
                string gerr = Gear.Swap(game, gear);
                if (gerr.Length > 0) Note($"{Label(s)}: gear not changed, {gerr}");
                else if (before != gear) Note($"{Label(s)}: wearing {Gear.Name(game, gear)}");
            }
            if (State.AutoGear && Gear.IsCombat(game, s.Action.Entity))
            {
                string setup = CombatSetup.Apply(game, State, s);
                if (setup.Length > 0) Note($"{Label(s)}: {setup}");
                string fed = ApplyFood(game, s);
                if (fed.Length > 0) Note($"{Label(s)}: {fed}");
                // Prayers before light, so light prayers fill the slots left free.
                _prayersDropped = null;
                _prayerCheckAt = 0;
                string prayed = ApplyPrayers(game, s);
                if (prayed.Length > 0) Note($"{Label(s)}: {prayed}");
                // Dark areas: light from what you own, and a warning when it falls short.
                string lit = CombatSetup.BringLight(game, State, s, out string? dark);
                if (lit.Length > 0) Note($"{Label(s)}: {lit}");
                if (dark != null && s.Tries == 0 && _lightWarned.Add(s))
                {
                    Note($"{Label(s)}: {dark}");
                    Raise($"{Label(s)} {dark}");
                }
            }
            // Thieving and Agility: the best path, and the gear you own that gives the most XP for this target.
            if (Finesse.Handles(game, act.Entity))
            {
                Finesse.PickPath(game, act);
                if (State.FinesseGear && SetOf(s) == null)
                {
                    string worn = Finesse.BestGear(game, act);
                    if (worn.Length > 0) Note($"{Label(s)}: {worn}");
                }
                _buffAt = 0;   // choose the buff food again with the new gear
            }
            // The step's toolbelt set (refilled stock goes back on when a step resumes after a refill).
            if (State.AutoGear && SetOf(s) is BeltSet set)
            {
                string put = Belts.Apply(game, set);
                if (put.Length > 0 && (s.Tries == 0 || put.Contains("put on") || put.Contains("topped"))) Note($"{Label(s)}: {set.Name}: {put}");
            }
            // Toolbelt items the action needs (Warped Cacti: a Filtered Vial; the Mage Tower: the Fire Wizard Hat and Robes),
            // last, so neither the step's set nor the best-XP gear takes them back off.
            string belt = Toolbelt.Prepare(game, act);
            if (belt.Length > 0 && (s.Tries == 0 || belt.StartsWith("put"))) Note($"{Label(s)}: {belt}");
            // Smithing and Beastcrafting: the recipe's other mode on or off as the step wants (put back afterwards).
            try
            {
                if (RewardModes.For(game, act, out _) != null)
                {
                    string rm = RewardModes.Set(game, State, act, WantsRewardMode(s));
                    if (rm.Length > 0) Note($"{Label(s)}: {rm}");
                }
            }
            catch (Exception e) { Log("Reward mode: " + e.Message); }
            string why = StartIt(act);
            if (why.Length > 0)
            {
                if (s.IsSlayer)
                {
                    // That task can't be fought now; try another master's task for a couple of minutes.
                    s.FailedUntil[act.Target] = now + 120;
                    s.Resolved = null;
                    s.BestCheckAt = 0;
                    if (Slayer.Pick(game, State, s.FailedUntil, now) != null) return true;
                }
                if (s.IsBest)
                {
                    // That action cannot run (usually materials); try the next best one right away.
                    s.FailedUntil[act.Target] = now + 120;
                    s.Resolved = null;
                    s.BestCheckAt = 0;
                    if (Starter.BestFor(game, s.Action.Entity, s.Action.Target, s.Funding, s.UseRewardMode).Any(c => !s.FailedUntil.TryGetValue(c.Target, out double u) || now >= u)) return true;
                }
                // Locked for you: the game wouldn't let you start it by hand, so the step doesn't wait for it.
                if (why.StartsWith("locked: ")) return Skip(s, $"{Label(s)}: not started, {why[8..]}");
                // Cannot start (usually missing materials or a level). Wait and retry; give up after about 10 minutes,
                // or after a minute when nothing else could use the time.
                if (s.ShortWhy.Length > 0) why = s.ShortWhy;
                s.Tries++;
                if (s.Tries > 30 || (State.Idle == null && s.Tries > 3))
                    return Skip(s, $"{Label(s)}: {why}");
                s.Waiting = true;
                s.State = $"waiting: {why}";
                s.RetryAt = now + RetryWait;
                return true;
            }
            if (!s.Begun)
            {
                s.Begun = true;
                s.StartedUtc = UtcNow;
                foreach (StepGoal g in s.Goals) { g.StartCount = Count(game, s, g); g.Held = null; }
                s.TimesDone = 0;
                Note($"Step {index + 1}: {Label(s)}, {s.GoalText()}");
            }
            s.Waiting = false;
            s.Restarts = s.Tries = 0;
            s.State = "running";
            return true;
        }

        if (Met(game, s) is { } met) return Done(s, $"{Label(s)}: done ({met.Text(s)})", "done");

        // A dungeon "until it stops by itself": done after the run, not when a death or no food ends it.
        if (s.RunEnded)
        {
            Starter.Component(game, act)?.TryStop(true);
            return Done(s, $"{Label(s)}: the run is done", "done");
        }

        // Deaths: each one costs an item, so a step that keeps killing you is skipped, or the queue pauses (Options).
        if (s.Deaths > s.DeathsNoted)
        {
            s.DeathsNoted = s.Deaths;
            string limit = State.DeathLimit > 0 ? $" ({s.Deaths} of {State.DeathLimit})" : "";
            Note($"{Label(s)}: you died{limit}{s.LastLoss}");
        }
        if (State.DeathLimit > 0 && s.Deaths >= State.DeathLimit)
        {
            Starter.Component(game, act)?.TryStop(true);
            string died = $"you died {s.Deaths} time{(s.Deaths == 1 ? "" : "s")}";
            if (!State.DeathPause) return Skip(s, $"{Label(s)}: stopped, {died}");
            s.Deaths = s.DeathsNoted = 0;   // Resume gives it a fresh count
            PauseNow($"Paused: {died} on step {index + 1}");
            Raise($"Paused: {Label(s)}, {died}. Change its gear or food and press Resume.");
            Save();
            Notify();
            return true;
        }

        // Never keep going an action the game wouldn't let you start (Course 0.14.2 and older could start locked ones).
        if (now >= s.ShutCheckAt && !s.IsErrand)
        {
            s.ShutCheckAt = now + 10;
            string shut = Catalog.Shut(game, act);
            if (shut.Length > 0)
            {
                Starter.Component(game, act)?.TryStop(true);
                return Skip(s, $"{Label(s)}: stopped, {shut}");
            }
        }

        // The state text is not saved: after a game restart a step that is already going has none yet.
        if (s.State != "running" && Starter.IsRunning(game, act)) { s.State = "running"; return true; }

        // A consumable in the step's toolbelt set ran out: refill it, then carry on.
        if (State.AutoGear && now >= s.BeltCheckAt && SetOf(s) is BeltSet bset)
        {
            s.BeltCheckAt = now + 2;
            if (Refill(game, s, bset, index, now)) return true;
        }

        // Thieving and Agility: out of the healing food it may use. What happens is up to Options.
        if (State.FinesseFood && State.FoodOut != FoodOut.KeepGoing && Finesse.Handles(game, act.Entity)
            && Finesse.OutOfHealing(game, State.FoodRules))
            return OutOfHealingFood(game, s, act, index, now);

        // Combat: the fight's food ran out. Other food from the bank goes on; with none left, Options decide (a fight
        // never carries on with nothing to eat).
        if (State.FoodGuard && OutOfFood(game, act))
        {
            string ate = CombatSetup.SwapFood(game);
            if (ate.Length > 0) { Note($"{Label(s)}: out of food, {ate}"); return true; }
            return OutOfCombatFood(game, s, act, index, now);
        }

        // Combat in a dark area: lanterns are used up as you are hit and jars as fights start, so every 15 seconds the
        // light is checked again and the next source goes on when it has dropped below the darkness. Warned once.
        if (State.AutoGear && State.Light && s.Light != CombatSetup.NoLight && now >= _lightCheckAt && Gear.IsCombat(game, act.Entity))
        {
            _lightCheckAt = now + 15;
            int need = CombatSetup.LightNeeded(game, s.Effective);
            if (need > 0 && CombatSetup.LightNow(game) < need)
            {
                string lit = CombatSetup.BringLight(game, State, s, out string? dark);
                if (lit.Length > 0) Note($"{Label(s)}: light ran low, {lit}");
                if (dark != null && _lightWarned.Add(s))
                {
                    Note($"{Label(s)}: {dark}");
                    Raise($"{Label(s)} {dark}");
                }
            }
        }

        // Combat with prayers on: every 15 seconds bury bones when the points run low, turn the prayers off when points
        // and bones are gone (and back on when bones turn up), and warn once when they won't last.
        if (State.AutoGear && State.BuryBones && now >= _prayerCheckAt && Gear.IsCombat(game, act.Entity))
        {
            _prayerCheckAt = now + 15;
            CheckPrayerPoints(game, s);
        }

        // A monster that can knock you out from full HP (or with two hits in a row): say so once per step.
        if (now >= _hitCheckAt && Gear.IsCombat(game, act.Entity) && !_hitWarned.Contains(s) && (_hitCheckAt = now + 5) > 0 && Finesse.HitWarning(game) is { } hits)
        {
            _hitWarned.Add(s);
            Note($"{Label(s)}: {hits}");
            Raise($"{Label(s)}: {hits}");
        }

        // Combat: out of arrows, bolts or runes, so the game stops attacking but the fight goes on. More ammo from the
        // bank, the strongest first (an option); with none, or no runes for the spell, the step ends.
        if (Gear.IsCombat(game, act.Entity))
        {
            string lacks = "";
            if (CombatSetup.OutOfAmmo(game))
            {
                string ammo = State.AmmoSwap ? CombatSetup.MoreAmmo(game, act) : "";
                if (ammo.Length > 0) { Note($"{Label(s)}: out of ammo, {ammo}"); return true; }
                lacks = "ammo";
            }
            else lacks = CombatSetup.RunesShort(game);
            if (lacks.Length > 0)
            {
                Starter.Component(game, act)?.TryStop(true);
                string stopped = $"{Label(s)}: stopped, out of {lacks}";
                return s.Has(Goal.UntilStops) ? Done(s, stopped, "done") : Skip(s, stopped);
            }
        }

        if (!Starter.IsRunning(game, act))
        {
            if (s.Has(Goal.UntilStops)) return Done(s, $"{Label(s)}: stopped by itself", "done");

            // It ended early (out of materials, or something else took over). Restart a few times, then wait.
            if (now - s.LastRestart > 60) s.Restarts = 0;
            s.LastRestart = now;
            string why = ++s.Restarts <= 3 ? StartIt(act) : "stopped too often";
            if (why.Length > 0) { s.Waiting = true; s.RetryAt = 0; s.Tries = 0; s.State = $"waiting: {why}"; return true; }
        }
        return switched;
    }

    /// <summary>The step's toolbelt set: its own, else its skill's default set (none when it says leave it).</summary>
    public BeltSet? SetOf(Step s)
    {
        if (s.Belt == Belts.Leave) return null;
        if (s.Belt.Length > 0) return State.Belts.FirstOrDefault(b => b.Id == s.Belt);
        string skill = (s.Resolved ?? s.Action).Entity;
        return State.Belts.FirstOrDefault(b => b.Default && b.Skill == skill);
    }

    /// <summary>
    /// Whether a step runs its recipe in the skill's other mode: Most GP always with the Sacrificial Anvil (it pays
    /// in GP straight away, a little more than selling); steps that count items never (the mode would destroy or
    /// replace them); anything else when the step asks for it.
    /// </summary>
    static bool WantsRewardMode(Step s) =>
        s.IsGold || (!s.CountsItems && s.UseRewardMode);

    /// <summary>The bank has none of the healing food a thieving or agility step may use: Options decide what next.</summary>
    bool OutOfHealingFood(Game game, Step s, ActionRef act, int index, double now)
    {
        Starter.Component(game, act)?.TryStop(true);
        switch (State.FoodOut)
        {
            case FoodOut.NextStep:
                return Skip(s, $"{Label(s)}: stopped, out of healing food");
            case FoodOut.Idle:
                s.FoodWait = true;
                s.Waiting = true;
                s.RetryAt = now + RetryWait;
                s.State = "waiting: out of healing food";
                Note($"{Label(s)}: out of healing food; " + (State.Idle != null ? $"doing {State.Idle.Label}" : "waiting") + " until there's some, then back to this");
                return true;
            case FoodOut.MakeMore:
                if (now - s.FoodWindowStart > 1800) { s.FoodWindowStart = now; s.FoodRuns = 0; }
                if (++s.FoodRuns <= 3 && MakeFood(game, s, index)) return true;
                return Skip(s, $"{Label(s)}: stopped, out of healing food and none it can make");
        }
        return false;
    }

    /// <summary>A combat step's food ran out and the bank has no other: make more or wait, as Options say for thieving
    /// and agility; otherwise stop the step.</summary>
    bool OutOfCombatFood(Game game, Step s, ActionRef act, int index, double now)
    {
        if (State.FoodOut is FoodOut.MakeMore or FoodOut.Idle) return OutOfHealingFood(game, s, act, index, now);
        Starter.Component(game, act)?.TryStop(true);
        return Skip(s, $"{Label(s)}: stopped, out of food");
    }

    /// <summary>Healing food planned the way Options say: what to make, how many, and its steps.</summary>
    internal sealed record FoodPlan(Item Food, int Amount, List<PlanLine> Lines, List<Step> Steps, double Hours);

    /// <summary>
    /// Plans the healing food from Options: the food picked there, or else the cheapest per HP you can make (food you
    /// keep out is passed over). Ingredients in the bank are used first unless Options say to gather them all.
    /// Null when nothing can be planned; <paramref name="why"/> says why for the first food tried.
    /// </summary>
    internal FoodPlan? PlanFood(Game game, out string why)
    {
        why = "";
        PlanData? data = PlanData.Get(Folder, Log);
        if (data == null) { why = "no rates to plan with"; return null; }
        IEnumerable<Item> foods = State.FoodMake.Length > 0
            ? new[] { Catalog.FindItem(game, State.FoodMake) }.OfType<Item>()
            : Finesse.AllFoods(game).Where(f => f.Kind == Finesse.FoodKind.Plain && !State.FoodSkip.Contains(f.Item.Id))
                .OrderBy(f => f.PerHp).ThenByDescending(f => f.Heal).Select(f => f.Item);
        int amount = Math.Max(1, State.FoodMakeAmount);
        var planner = new Planner(data, game, selfFunded: State.FoodSelfFund);
        foreach (Item food in foods)
        {
            List<PlanLine> lines = planner.Plan(Catalog.Local(food.Id), amount, more: true);
            PlanLine? bad = lines.FirstOrDefault(l => l.Problem.Length > 0);
            if (bad != null) { if (why.Length == 0) why = $"{food.DisplayName}: {bad.Problem}"; continue; }
            if (lines.Count == 0) continue;
            planner.ResolveIds(lines);
            List<Step> steps = planner.ToSteps(lines);
            if (steps.Count == 0) continue;
            return new FoodPlan(food, amount, lines, steps, lines.Where(l => !double.IsInfinity(l.Hours)).Sum(l => l.Hours));
        }
        return null;
    }

    /// <summary>Puts the planned healing food in steps before this one, which waits and carries on after them.</summary>
    bool MakeFood(Game game, Step s, int index)
    {
        if (PlanFood(game, out _) is not FoodPlan p) return false;
        Edit(() => State.Steps.InsertRange(index, p.Steps));
        s.Waiting = true;
        s.RetryAt = 0;
        s.State = $"waiting: making {p.Amount:N0} {p.Food.DisplayName}";
        Note($"{Label(s)}: out of healing food; making {p.Amount:N0} {p.Food.DisplayName} first ({p.Steps.Count} step{(p.Steps.Count == 1 ? "" : "s")}), then back to this");
        return true;
    }

    /// <summary>
    /// Refills a used-up consumable from the step's toolbelt set: straight from the bank when it has some, otherwise
    /// by planning the item (making or gathering what it needs) up to the set amount, in steps put before this one.
    /// This step waits and resumes after them with its progress kept, putting the new stock on as it starts again.
    /// </summary>
    bool Refill(Game game, Step s, BeltSet set, int index, double now)
    {
        // Some in the bank: put it straight back.
        foreach (BeltSlot bs in set.Slots.Where(b => b.Refill > 0))
        {
            if (Queue.BankCount(game, bs.Item) <= 0) continue;
            var only = new BeltSet { Skill = set.Skill, Slots = new() { bs } };
            if (Belts.OutOf(game, only) != null) { Note($"{Label(s)}: {Belts.Apply(game, only)}"); return true; }
        }
        BeltSlot? need = Belts.OutOf(game, set);
        if (need == null || Queue.BankCount(game, need.Item) > 0) return false;

        if (now - s.RefillWindowStart > 600) { s.RefillWindowStart = now; s.Refills = 0; }
        if (s.Refills >= 3) return false;   // keeps failing: leave the step running without it
        s.Refills++;
        string name = Catalog.FindItem(game, need.Item)?.DisplayName.ToString() ?? need.Item;

        PlanData? data = PlanData.Get(Folder, Log);
        var steps = new List<Step>();
        if (data != null)
        {
            var planner = new Planner(data, game);
            List<PlanLine> lines = planner.Plan(need.Item, need.Refill, more: false);
            planner.ResolveIds(lines);
            steps = planner.ToSteps(lines);
        }
        if (steps.Count == 0)
        {
            Note($"{Label(s)}: out of {name}, and the planner has no way to make it; carrying on without it");
            s.Refills = 3;
            return true;
        }
        Edit(() => State.Steps.InsertRange(index, steps));
        s.Waiting = true;
        s.RetryAt = 0;
        s.State = $"waiting: making {need.Refill:N0} {name}";
        Note($"{Label(s)}: out of {name}; making {need.Refill:N0} first ({steps.Count} step{(steps.Count == 1 ? "" : "s")}), then back to this");
        return true;
    }

    /// <summary>How much making each round of gathering is for, in hours.</summary>
    const double GatherHours = 0.25;

    /// <summary>
    /// Most GP, Fastest XP and Mastery steps that gather the ingredients of the picked action. Self-funded ones never
    /// use what was already in the bank: the bank count of each ingredient when the step first uses it is kept aside.
    /// Bank-then-gather ones use the bank's too, and keep nothing aside. When what the step may use runs out
    /// (<see cref="Ingredients.Short"/>), making stops and steps that gather about <see cref="GatherHours"/> of
    /// making's worth are put in front of this one. Returns true when it did something this tick.
    /// </summary>
    bool SelfFund(Game game, Step s, ActionRef act, int index, double now)
    {
        PlanData? data = PlanData.Loaded;
        if (data == null || Starter.RateFor(game, data, act) is not { } rate || rate.In.Count == 0) return false;
        var ids = Catalog.Items(game).Select(i => i.Id).ToList();
        var wants = new List<(string Local, string Full, double PerHour, int Start)>();
        foreach (var (local, perHour) in rate.In)
        {
            string? full = ids.FirstOrDefault(id => Catalog.Local(id) == local);
            if (full == null) return false;
            wants.Add((local, full, perHour, rate.Uses.FirstOrDefault(u => u.Item == local)?.Start ?? 1));
        }
        bool low = false, self = s.Funding == Funding.Self, running = Starter.IsRunning(game, act);
        bool underway = Ingredients.Underway(running, (Starter.Component(game, act) as HerbloreActionComponent)?.CreatingRecipe?.State);
        foreach (var w in wants)
        {
            int have = BankCount(game, w.Full), keep = 0;
            if (self && !s.Reserve.TryGetValue(w.Full, out keep)) s.Reserve[w.Full] = keep = have;   // what you had stays yours
            if (Ingredients.Short(have, keep, w.Start, underway)) low = true;
        }
        if (!low) return false;

        if (running) Starter.Component(game, act)?.TryStop(true);
        // A Mastery task, a level or a time with little left needs little: no quarter of an hour's worth for two more cowls.
        Mastery.Pick? task = s.IsMastery ? Mastery.Current(game, s.Action.Entity, act, s.MasteryTask) : null;
        double batch = Ingredients.Batch(GatherHours, s.IsMastery ? task?.Hours ?? double.NaN : MakingLeft(game, s, act, rate));
        string what = $"{act.Target}@{act.Area}@{task?.Task.Task.Id}";
        // Fastest XP may buy what no skill makes (Sushi Base); Most GP never spends GP on its own ingredients.
        var planner = new Planner(data, game, selfFunded: self, buy: !s.IsGold && State.SelfBuys);
        List<PlanLine> lines = planner.PlanMany(wants.Select(w => (w.Local, (self ? s.Reserve[w.Full] : 0) + Math.Max(w.Start, (int)Math.Ceiling(w.PerHour * batch)))));
        planner.ResolveIds(lines);
        List<Step> steps = lines.Any(l => l.Problem.Length > 0) ? new() : planner.ToSteps(lines);
        // No way to gather it, or rounds of gathering that don't last (a gather step keeps being skipped): pick
        // another action for a while.
        if (steps.Count == 0 || Ingredients.TooMany(s.GatherRounds, what, now))
        {
            Note($"{Label(s)}: can't keep {act.Label} supplied by gathering; trying something else");
            s.FailedUntil[act.Target] = now + 1800;
            s.Resolved = null;
            s.BestCheckAt = 0;
            s.GatherRounds.Remove(what);
            s.Waiting = true;
            s.RetryAt = 0;
            return true;
        }
        foreach (Step g in steps) g.Gather = true;
        Edit(() =>
        {
            // Last round's gathering steps are done: take them out so the queue doesn't fill up with them.
            var old = State.Steps.Take(State.Steps.IndexOf(s)).Where(x => x.Gather && x.Done).ToHashSet();
            State.Steps.RemoveAll(old.Contains);
            State.Steps.InsertRange(State.Steps.IndexOf(s), steps);
        });
        s.Waiting = true;
        s.RetryAt = 0;
        s.State = "waiting: gathering the ingredients first";
        Note($"{Label(s)}: gathering the ingredients for {act.Label} ({steps.Count} step{(steps.Count == 1 ? "" : "s")}), then making");
        return true;
    }

    /// <summary>
    /// A step whose next action can't start because the bank has too few of an ingredient: plans everything the rest of
    /// it needs, in steps put before this one, which waits and resumes after them with its progress kept. With no plan
    /// that works now, or when that didn't get it going (<see cref="Recovery.GivenUp"/>), the step goes on as if this
    /// were off, saying what it is out of. Returns true when steps went in.
    /// </summary>
    bool Recover(Game game, Step s, ActionRef act, double now)
    {
        if (!Recovery.On(s, State.Recover)) { s.ShortWhy = ""; return false; }
        if (now < s.RecoverAt || (s.Waiting && now < s.RetryAt)) return false;
        // An action underway stops by itself when there is too little for the next.
        bool running = Starter.IsRunning(game, act);
        if (Ingredients.Underway(running, (Starter.Component(game, act) as HerbloreActionComponent)?.CreatingRecipe?.State)) return false;
        if (Met(game, s) != null || Catalog.Shut(game, act).Length > 0) return false;
        // A hunt's rate can still name a trap that has run out while another, or going trapless, will do.
        if (Hunting.Animal(game, act) is { } animal && Hunting.CanStart(game, animal, State.HuntTune)) { s.ShortWhy = ""; return false; }
        PlanData? data = PlanData.Get(Folder, Log);
        if (data == null) return false;
        var needs = Needs(game, data, s);
        var lacks = needs.Where(n => Ingredients.Short(n.Have, keep: 0, n.Need.Start, underway: false)).Select(n => n.Need.Item).ToList();
        s.ShortWhy = "";
        if (lacks.Count == 0) return false;

        string outOf = "out of " + string.Join(" and ", lacks.Select(i => ItemName(data, i)));
        string why = "making more didn't get it going";
        var steps = new List<Step>();
        if (!Recovery.GivenUp(s.Recoveries))
        {
            var (lines, planned) = PlanNeeds(game, data, needs);
            why = Recovery.Refusal(lines, needs.Where(n => n.Need.Amount > n.Have).Select(n => n.Need.Item));
            if (why.Length == 0) steps = planned;
        }
        if (steps.Count == 0)
        {
            s.ShortWhy = $"{outOf} ({why})";
            s.RecoverAt = now + RetryWait;
            return false;
        }

        if (running) Starter.Component(game, act)?.TryStop(true);
        s.Recoveries++;
        Edit(() => State.Steps.InsertRange(State.Steps.IndexOf(s), Recovery.MarkFor(s, steps)));
        s.Waiting = true;
        s.RetryAt = 0;
        s.Tries = 0;
        s.State = "waiting: making what it needs first";
        Note($"{Label(s)}: {outOf}; making what the rest needs first ({steps.Count} step{(steps.Count == 1 ? "" : "s")}), then back to this");
        return true;
    }

    /// <summary>
    /// A shop step you can't buy from yet (Sushi Base before Skilled Chef): when a skill makes the item, the step
    /// becomes the planner's steps to make what's still missing (ingredients first), in the same group.
    /// </summary>
    bool MakeInstead(Game game, Step s, string why)
    {
        PlanData? data = PlanData.Loaded;
        if (data == null) return false;
        int missing = s.Amount - BankCount(game, s.Item);
        if (missing <= 0) return false;
        var planner = new Planner(data, game);
        List<PlanLine> lines = planner.Plan(Catalog.Local(s.Item), missing, more: true);
        // Only if it is really made: not bought from the same locked purchase again, and nothing in the way.
        if (lines.Count == 0 || lines.Any(l => l.Problem.Length > 0 || l.Shop == s.Action.Target)) return false;
        planner.ResolveIds(lines);
        List<Step> steps = planner.ToSteps(lines);
        if (steps.Count == 0) return false;
        foreach (Step n in steps) { n.Group = s.Group; n.GroupName = s.GroupName; }
        Edit(() =>
        {
            int i = State.Steps.IndexOf(s);
            if (i < 0) return;
            State.Steps.RemoveAt(i);
            State.Steps.InsertRange(i, steps);
        });
        Note($"{s.ItemName}: can't buy it yet ({why}), so making {missing:N0} instead ({steps.Count} step{(steps.Count == 1 ? "" : "s")})");
        return true;
    }

    static bool OutOfFood(Game game, ActionRef act)
    {
        ActionComponent? comp = Starter.Component(game, act);
        if (comp is not GamesByMalcs.Melvor2.Entities.Combat.CombatActionComponent) return false;
        var food = comp.Entity.Components.Values.OfType<GamesByMalcs.Melvor2.Components.CombatFood.FoodComponent>().FirstOrDefault();
        if (food == null) return false;
        var selected = food.SelectedFood;
        return selected == null || food.Inventory.GetQuantity(selected.Item) <= 0;
    }

    /// <summary>
    /// A combat step's prayers: "*off" empties the slots, "*best" puts on the best for the fight (the rule of thumb now,
    /// Chart's answer when it comes), "" leaves the loadout's own (and puts back any a step before it changed). Light
    /// prayers Course turned on stay. Then prayer points are topped up from bones in the bank.
    /// </summary>
    string ApplyPrayers(Game game, Step s)
    {
        string said = "";
        if (s.Prayers == PrayerCare.None) said = PrayerCare.Set(game, State, new(), true);
        else if (s.Prayers == PrayerCare.Best)
        {
            var (pick, from) = PrayerCare.BestFor(game, s.Effective, (better, why) =>
            {
                if (KitGame.Current is not { } g || !State.Running || s.Done || !CurrentSteps().Contains(s)) return;
                string changed = PrayerCare.Set(g, State, better, true);
                Note($"{Label(s)}: Chart's best prayers, " + (changed.Length > 0 ? changed : "no change") + (why.Length > 0 ? $" ({why})" : ""));
            });
            string put = PrayerCare.Set(game, State, pick, true);
            if (put.Length > 0) said = $"{put} ({from})";
        }
        else said = PrayerCare.Restore(game, State);
        if (State.BuryBones && PrayerCare.Selected(game).Count > 0)
        {
            string buried = PrayerCare.KeepPoints(game, PrayerCare.Needed(game, CurrentSteps()), out string? low);
            if (buried.Length > 0) said += (said.Length > 0 ? ", " : "") + buried;
            if (low != null && s.Tries == 0 && _prayerWarned.Add(s))
            {
                Note($"{Label(s)}: {low}");
                Raise($"{Label(s)} {low}");
            }
        }
        return said;
    }

    /// <summary>
    /// A combat step's food: "*heal" or "*cheap" puts on that food from Heals with, "*best" asks Chart for the best food
    /// you have (put on when the answer comes, if the step still runs). Then, with Chart installed, it asks how much food
    /// the fight eats an hour and warns once when the bank's food won't last an hour.
    /// </summary>
    string ApplyFood(Game game, Step s)
    {
        if (game.Entities.GetAllObjects().OfType<GamesByMalcs.Melvor2.Entities.Combat.CombatEntity>().FirstOrDefault() is not { } ce) return "";
        string said = "";
        if (s.Food is "*heal" or "*cheap" && Finesse.FightFood(game, State.FoodRules, s.Food == "*heal") is { } f && ce.Food.SelectedFood?.Item != f)
        {
            ce.Food.SelectFood(f);
            if (ce.Food.SelectedFood?.Item == f) said = $"food {f.DisplayName}";
        }
        if (!Messages.HasListener("chart.food") || s.Tries > 0) return said;
        Messages.Publish("chart.food", (PrayerCare.FightKey(s.Effective), s.Food == "*best", (Action<string, double, string>)((food, perHour, why) =>
        {
            if (KitGame.Current is not { } g || !State.Running || s.Done || !CurrentSteps().Contains(s)) return;
            if (g.Entities.GetAllObjects().OfType<GamesByMalcs.Melvor2.Entities.Combat.CombatEntity>().FirstOrDefault() is not { } c) return;
            if (s.Food == "*best" && food.Length > 0 && Catalog.FindItem(g, food) is { } best && c.Food.SelectedFood?.Item != best)
            {
                c.Food.SelectFood(best);
                Note($"{Label(s)}: Chart's best food, {best.DisplayName} ({why})");
            }
            if (double.IsNaN(perHour) || perHour <= 0.5 || !_foodWarned.Add(s)) return;
            long have = c.Food.SelectedFood is { } sel ? BankCount(g, sel.Item.Id) : 0;
            if (State.FoodGuard) have += Finesse.BankFoods(g).Where(x => State.FoodRules.Heals(x.Food) && x.Food.Item != c.Food.SelectedFood?.Item).Sum(x => (long)x.Count);
            double hours = have / perHour;
            if (hours >= 1) return;
            string then = State.FoodOut switch
            {
                FoodOut.MakeMore => "then it makes more (Options: Food)",
                FoodOut.Idle => "then it waits on the idle action",
                FoodOut.NextStep => "then the step stops",
                _ => "then the step stops",
            };
            string msg = $"eats about {perHour:N0} food an hour (Chart); your food lasts about {hours * 60:0} minutes, {then}";
            Note($"{Label(s)}: {msg}");
            Raise($"{Label(s)} {msg}");
        })));
        return said;
    }

    /// <summary>The 15-second prayer point check during a fight (see <see cref="PrayerCare.KeepPoints"/>).</summary>
    void CheckPrayerPoints(Game game, Step s)
    {
        var keep = PrayerCare.Needed(game, CurrentSteps());
        if (_prayersDropped == s)
        {
            // Bones turned up (a drop, or the bank): bury some and put the prayers back on.
            string back = PrayerCare.Bury(game, 50, keep, out long got);
            if (got <= 0) return;
            _prayersDropped = null;
            PrayerCare.Restore(game, State);
            string again = ApplyPrayers(game, s);
            Note($"{Label(s)}: {back}, prayers back on" + (again.Length > 0 ? $" ({again})" : ""));
            return;
        }
        if (PrayerCare.Selected(game).Count == 0) return;
        string buried = PrayerCare.KeepPoints(game, keep, out string? low);
        if (buried.Length > 0) Note($"{Label(s)}: prayer points low, {buried}");
        if (PrayerCare.Points(game) <= 0)
        {
            string off = PrayerCare.Set(game, State, new(), true, keepLight: false);
            _prayersDropped = s;
            Note($"{Label(s)}: out of prayer points and bones, " + (off.Length > 0 ? off : "prayers off"));
            Raise($"{Label(s)} is out of prayer points and bones; prayers are off until bones turn up");
            return;
        }
        if (low != null && _prayerWarned.Add(s))
        {
            Note($"{Label(s)}: {low}");
            Raise($"{Label(s)} {low}");
        }
    }

    bool Done(Step s, string note, string how)
    {
        Note(note);
        s.Done = true;
        s.Finished = true;
        s.Waiting = false;
        s.State = how;
        return true;
    }

    /// <summary>A step whose conditions don't hold: nothing went wrong, so a plain History line and no alert.</summary>
    bool PassBy(Step s, string note)
    {
        Note(note);
        s.Done = true;
        s.Waiting = false;
        s.State = "passed by: condition not met";
        return true;
    }

    bool Skip(Step s, string note)
    {
        Raise("Skipped " + note);
        s.Done = true;
        s.Waiting = false;
        s.State = "skipped";
        return true;
    }

    readonly List<DateTime> _handovers = new();

    /// <summary>
    /// Shows the page of the skill the game's current action belongs to: what the sidebar's current-action button does.
    /// On the main thread at the end of the frame, and never while the game catches up on time away.
    /// </summary>
    static void ShowCurrentSkill()
    {
        if (GameAccess.IsComputingOffline) return;
        Godot.Callable.From(() =>
        {
            try
            {
                if (KitGame.View() is not { } view) return;
                object? bar = typeof(GamesByMalcs.Melvor2.GameMenus.GameView).GetProperty("Sidebar", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(view);
                bar?.GetType().GetMethod("ActiveActionButtonPressedHandler", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(bar, null);
            }
            catch { }
        }).CallDeferred();
    }

    // Looping: when the last pass started (game seconds), and when a pass that did nothing may start over (0: no wait).
    double _passAt = double.NegativeInfinity, _loopAt;

    void Finish(Game game, double now)
    {
        if (State.Loop && State.Steps.Count > 0)
        {
            if (now < _loopAt) return;
            // Every step met at once (bank goals already reached, say) would start over twice a second, with a
            // History line and a save each time: a pass that took under 5 seconds waits a minute before the next.
            if (_loopAt == 0 && now - _passAt is >= 0 and < 5)
            {
                _loopAt = now + 60;
                Status = "Every step is already done; starting over in a minute";
                Note("Queue finished with nothing to do; starting over in a minute");
                Notify();
                return;
            }
            _loopAt = 0;
            _passAt = now;
            foreach (Step x in State.Steps) x.Reset();
            Status = "Starting over";
            Note("Queue finished; starting over");
            Save();
            Notify();
            return;
        }
        State.Running = false;
        Status = "Finished";
        RewardModes.Restore(game, State, Array.Empty<ActionRef>());
        if (Mastery.RestoreFishing(game, State) is { Length: > 0 } fishBack) Note($"Queue finished: put back {fishBack}");
        if (Hunting.Restore(game, State) is { Length: > 0 } huntBack) Note($"Queue finished: put back {huntBack}");
        if (State.AutoGear && CombatSetup.Restore(game, State) is { Length: > 0 } back) Note($"Queue finished: {back}");
        if (PrayerCare.Restore(game, State) is { Length: > 0 } prayBack) Note($"Queue finished: {prayBack}");
        // Then another saved queue: load it and start it (not when queues keep handing over within a minute: they
        // have nothing left to do, and would flip back and forth).
        if (State.Then.Length > 0 && SavedExists(State.Then))
        {
            DateTime nowUtc = DateTime.UtcNow;
            _handovers.RemoveAll(t => (nowUtc - t).TotalSeconds > 60);
            if (_handovers.Count < 3)
            {
                _handovers.Add(nowUtc);
                string next = State.Then, was = State.Name;
                Note($"Queue \"{(was.Length > 0 ? was : "unsaved")}\" finished; loading \"{next}\"");
                LoadSaved(next);
                if (State.Steps.Count > 0) { Start(); return; }
            }
            else Note($"Not loading \"{State.Then}\": queues handed over 3 times in a minute with nothing to do");
        }
        if (State.Idle != null) { { WearIdle(game); Starter.Start(game, State.Idle); } Status += $"; now {State.Idle.Label}"; }
        Raise("Queue finished" + (State.Idle != null ? $"; now {State.Idle.Label}" : ""));
        Save();
        Notify();
    }
}
