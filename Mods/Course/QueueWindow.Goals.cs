using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using Godot;
using Astrolabe.UI;

namespace Astrolabe.Course;

/// <summary>The step form's extra rows: more goals ("or") and conditions ("only if").</summary>
sealed partial class QueueWindow
{
    readonly List<GoalRow> _ors = new();
    readonly List<ConditionRow> _ifs = new();
    VBoxContainer _orBox = null!, _ifBox = null!;
    HBoxContainer _ifNotRow = null!;
    OptionButton _ifNot = null!;
    Button _orAdd = null!, _ifAdd = null!;
    /// <summary>What the form still needs before it makes a step, when that is one of these rows; else null.</summary>
    string? _incomplete;

    /// <summary>The two boxes under the Until row and the buttons at its end.</summary>
    void BuildMore(VBoxContainer form, HBoxContainer goalRow)
    {
        _orAdd = WithTip(Kit.Btn("+ or", () => AddGoal(null)), "Add another goal. The step ends when any one of its goals is met.");
        _ifAdd = WithTip(Kit.Btn("+ only if", () => AddCondition(null)), "Add a condition. It is looked at once, when the step's turn comes: when it doesn't hold, the step is skipped or waits.");
        goalRow.AddChild(_orAdd);
        goalRow.AddChild(_ifAdd);
        _orBox = new VBoxContainer { Visible = false };
        form.AddChild(_orBox);
        _ifBox = new VBoxContainer { Visible = false };
        form.AddChild(_ifBox);
        _ifNot = new OptionButton { CustomMinimumSize = new Vector2(170, 0) };
        _ifNot.AddItem("skip the step", (int)IfNot.Skip);
        _ifNot.AddItem("wait for it", (int)IfNot.Wait);
        _ifNot.TooltipText = "Skip goes on to the next step. Wait holds the queue here, so the steps below wait too; your character does the idle action, or carries on with what it was doing when none is set.";
        _ifNot.ItemSelected += _ => UpdateSummary();
        _ifNotRow = Kit.Row(Field("If not"), _ifNot, Kit.Label("Looked at once, when the step's turn comes.", null, 12, "Dim"));
        _ifNotRow.Visible = false;
        form.AddChild(_ifNotRow);
    }

    void AddGoal(StepGoal? from)
    {
        Game? game = KitGame.Current;
        if (game == null || _ors.Count >= Step.MaxGoals - 1) return;
        var row = new GoalRow(this);
        if (!row.Fill(game, from)) { row.Root.QueueFree(); return; }
        _ors.Add(row);
        _orBox.AddChild(row.Root);
        if (from == null) RefreshTargets(); else ShowMore();
    }

    void AddCondition(StepCondition? from)
    {
        Game? game = KitGame.Current;
        if (game == null || _ifs.Count >= Step.MaxConditions) return;
        var row = new ConditionRow(this);
        _ifs.Add(row);
        _ifBox.AddChild(row.Root);
        row.Fill(game, from);
        ShowMore();
        UpdateSummary();
    }

    void Remove(GoalRow row)
    {
        _ors.Remove(row);
        row.Root.QueueFree();
        RefreshTargets();
    }

    void Remove(ConditionRow row)
    {
        _ifs.Remove(row);
        row.Root.QueueFree();
        ShowMore();
        UpdateSummary();
    }

    /// <summary>Empties both: a condition left over from the last step would be easy to miss on the next.</summary>
    void ClearMore()
    {
        foreach (GoalRow r in _ors) r.Root.QueueFree();
        foreach (ConditionRow r in _ifs) r.Root.QueueFree();
        _ors.Clear();
        _ifs.Clear();
        _ifNot.Select(0);
        _whenShort.Select(0);
        ShowMore();
    }

    void LoadMore(Step s)
    {
        ClearMore();
        foreach (StepGoal g in s.Or) AddGoal(g);
        foreach (StepCondition c in s.OnlyIf) AddCondition(c);
        _ifNot.Select(_ifNot.GetItemIndex((int)s.IfNot));
    }

    /// <summary>Another action was picked: each goal row offers what fits it, and a goal it can't have goes.</summary>
    void ActionChanged(Game game)
    {
        if (_orBox is null || _do.IsBank || _do.Selected == null) return;
        foreach (GoalRow r in _ors.ToList())
            if (!r.ActionChanged(game)) { _ors.Remove(r); r.Root.QueueFree(); }
    }

    /// <summary>After another action was picked, rows that now count the same thing as one above them go.</summary>
    void DropRepeats()
    {
        if (_orBox is null || _loading || _do.IsBank || _ors.Count == 0) return;
        Goal first = SelectedGoal;
        string id = _target.SelectedId ?? "";
        var seen = new List<StepGoal>
        {
            new()
            {
                Goal = first, Skill = first == Goal.Level ? id : "",
                Item = first is Goal.BankCount or Goal.MoreItems or Goal.ItemLeft or Goal.Currency ? id : "",
            },
        };
        foreach (GoalRow r in _ors.ToList())
        {
            if (r.Build() is not { } goal) continue;
            if (!seen.Any(goal.SameCount)) { seen.Add(goal); continue; }
            _ors.Remove(r);
            r.Root.QueueFree();
        }
        ShowMore();
    }

    /// <summary>The action (<see cref="ActionKey"/>) the Until row's "only this many are left" was last shown for.</summary>
    string? _leftFor;

    static string ActionKey(ActionRef a) => $"{a.Entity}|{a.Target}|{a.Area}";

    /// <summary>Whether this is the item of the step being edited, with its action still the one picked.</summary>
    bool IsEdited(ActionRef a, string? id) => id != null && EditingStep is { } step && step.Item == id && ActionKey(step.Action) == ActionKey(a);

    /// <summary>The counts beside the picks as they are now; what is chosen stays.</summary>
    void RefreshMore(Game? game)
    {
        if (_orBox is null) return;   // still building the window
        if (game != null && !_loading && !_do.IsBank && _do.Selected != null)
            foreach (GoalRow r in _ors) r.Refresh(game);
        ShowMore();
    }

    /// <summary>A goal's name for a step that has one its action isn't offered (a pasted code can).</summary>
    static string GoalName(Goal g) => g switch
    {
        Goal.UntilStops => "it stops by itself",
        Goal.BankCount => "the bank holds",
        Goal.MoreItems => "I gain",
        Goal.Level => "a skill reaches",
        Goal.Times => "it is done",
        Goal.JournalLevel => "its journal reaches",
        Goal.ItemLeft => "only this many are left",
        Goal.Gold => "I have this much GP",
        Goal.Currency => "I have this much of",
        _ => "time passes",
    };

    void ShowMore()
    {
        bool goals = !_do.IsBank && _goal.ItemCount > 0;
        _orBox.Visible = goals && _ors.Count > 0;
        _orAdd.Visible = goals && _ors.Count < Step.MaxGoals - 1;
        _ifBox.Visible = _ifNotRow.Visible = _ifs.Count > 0;
        _ifAdd.Visible = _ifs.Count < Step.MaxConditions;
        for (int i = 0; i < _ifs.Count; i++) _ifs[i].Lead.Text = i == 0 ? "Only if" : "and";
    }

    /// <summary>Whether a shown goal row counts items coming into the bank.</summary>
    bool OrCountsItems => !_do.IsBank && _ors.Any(r => r.Goal is Goal.BankCount or Goal.MoreItems);

    /// <summary>Puts the rows on the step; null when one of them isn't filled in.</summary>
    Step? WithMore(Step s)
    {
        if (!_do.IsBank)
            foreach (GoalRow r in _ors)
            {
                if (r.Build() is not { } g) { _incomplete = "Choose what each goal counts."; return null; }
                s.Or.Add(g);
            }
        foreach (ConditionRow r in _ifs)
        {
            if (r.Build() is not { } c) { _incomplete = "Choose what each condition looks at."; return null; }
            s.OnlyIf.Add(c);
        }
        if (_ifs.Count > 0) s.IfNot = (IfNot)_ifNot.GetSelectedId();
        return s;
    }

    /// <summary>What the rows add to the line under the form.</summary>
    void DescribeMore(Game game, Step s, ref string text, List<string> warn)
    {
        if (s.OnlyIf.Count > 0)
        {
            text += $". Runs {s.ConditionText()}";
            var no = s.OnlyIf.Where(c => !c.Holds(game)).Select(c => c.Text()).ToList();
            text += no.Count == 0 ? " (all true now)" : $" (not true now: {string.Join("; ", no)})";
            if (s.OnlyIf.Any(c => c.Kind == ConditionKind.ItemVsItem && c.Id == c.Other)) warn.Add("One condition compares an item with itself.");
        }
        if (s.IsErrand) return;
        // The single goals the form has always had are checked below it, each in its own words.
        if (_queue.Met(game, s) is { } met && (met != s.First || met.Goal is Goal.ItemLeft or Goal.Currency or Goal.Gold))
            warn.Add($"It is already met: {met.Text(s)}, so this step would be skipped.");
        var goals = s.Goals.ToList();
        if (goals.Where((g, i) => goals.Take(i).Any(g.SameCount)).Any()) warn.Add("Two of its goals count the same thing, so only the one reached first matters.");
        if (!s.IsBest && !s.IsGold && !s.IsSlayer && !s.IsMastery)
        {
            List<Item> used = LeftUsed(game, s.Action);
            foreach (StepGoal left in goals.Where(x => x.Goal == Goal.ItemLeft && used.All(i => i.Id != x.Item)))
                if (Catalog.Outputs(game, s.Action).Any(i => i.Id == left.Item))
                    warn.Add($"This action gives {left.ItemName}, so the count goes up, not down, unless something else uses it.");
                else if (Catalog.Inputs(game, s.Action).Count > 0)
                    warn.Add($"The recipe doesn't use {left.ItemName}, so that goal is only reached if something else does.");
        }
        if (!s.Has(Goal.UntilStops))
            foreach (StepGoal g in goals.Where(x => x.Goal == Goal.ItemLeft))
                foreach (var (item, uses) in Catalog.Inputs(game, s.Action))
                    if (item.Id == g.Item && uses - 1 > g.Amount)
                        warn.Add($"It uses {uses:N0} {g.ItemName} at a time, so it can run short with up to {uses - 1:N0} left and wait for more. Use {uses - 1:N0} here, or add \"or materials run out\".");
    }

    // ---- what the pickers list ----

    static List<PickItem> SkillPicks(IEnumerable<GamesByMalcs.Melvor2.Entities.GameEntity> skills, Game game) =>
        skills.Select(e => new PickItem(e.Id, e.DisplayName.ToString(), e.Icon, Note: $"level {Queue.Level(game, e.Id)}")).ToList();

    static List<PickItem> CurrencyPicks(Game game, bool gp) =>
        Money.All(game).Where(c => gp || c.Id != ShopSource.Gold)
            .Select(c => new PickItem(c.Id, c.DisplayName.ToString(), c.Icon, Note: $"have {Money.Have(game, c.Id):N0}")).ToList();

    /// <summary>"Only N left": what the action, or any action of a skill whose step picks its own, uses up. Where that
    /// can be anything (food, runes, ammo): what's known first, then the rest of the bank.</summary>
    List<PickItem> LeftPicks(Game game, ActionRef a)
    {
        if (Uses(game, a) is { } all)
            return all.Select(i => (Item: i, Have: Queue.Owned(game, i.Id)))
                .OrderBy(x => x.Have == 0).ThenBy(x => a.Target.StartsWith('*') ? x.Item.DisplayName.ToString() : "")
                .Select(x => new PickItem(x.Item.Id, x.Item.DisplayName.ToString(), x.Item.Icon, x.Have == 0, x.Have == 0 ? "none" : $"have {x.Have:N0}")).ToList();
        var first = LeftUsed(game, a).Select(i => new PickItem(i.Id, i.DisplayName.ToString(), i.Icon, Note: $"used here, have {Queue.Owned(game, i.Id):N0}"));
        return first.Concat(BankPicks(game).Select(p => p with { Dim = false, Note = $"have {Queue.Owned(game, p.Id):N0}" })).DistinctBy(p => p.Id).ToList();
    }

    /// <summary>
    /// Everything a step of this action can use up: its recipe's items (every recipe's of the skill, when the step picks
    /// its own), traps and bait, and used-up items in the skill's toolbelt. Empty when it uses nothing; null when it
    /// can be anything (fights, thieving and agility eat food).
    /// </summary>
    static List<Item>? Uses(Game game, ActionRef a)
    {
        if (Gear.IsCombat(game, a.Entity) || Finesse.Handles(game, a.Entity)) return null;
        if (Catalog.Skills(game).FirstOrDefault(s => s.Id == a.Entity) is not { } skill) return null;
        List<Item> used;
        if (!a.Target.StartsWith('*')) used = Of(a).ToList();
        else if (!Catalog.SkillInputs.TryGetValue(a.Entity, out used!)) Catalog.SkillInputs[a.Entity] = used = skill.Actions.SelectMany(x => Of(x.Ref)).Distinct().ToList();
        var more = new List<Item>();
        if (Catalog.AnyAction(game) is { } any && skill.Actions.Any(x => Mastery.FishSpot(game, x.Ref) != null))
            more.AddRange(any.Inventory.Stacks.Where(st => st.Quantity > 0).Select(st => st.Item)
                .Where(i => i.Capabilities.TryGet<FishingBaitCapability>(out FishingBaitCapability? bait) && bait != null));
        foreach (var slot in Belts.Slots(game, a.Entity))
            if (slot.Item is { } worn && Belts.IsConsumable(worn)) more.Add(worn);
        return used.Concat(more).Distinct().ToList();

        IEnumerable<Item> Of(ActionRef r)
        {
            var items = Catalog.Inputs(game, r).Select(x => x.Item);
            if (Hunting.Animal(game, r) is not { } hunted) return items;
            items = items.Concat(hunted.CompatibleTraps);
            return hunted.Animal.PreferredBait is { } lure ? items.Append(lure) : items;
        }
    }

    /// <summary>What the action uses up: the recipe's items, or the ammo worn for a fight.</summary>
    static List<Item> LeftUsed(Game game, ActionRef a)
    {
        var used = Catalog.Inputs(game, a).Select(x => x.Item).ToList();
        if (Gear.IsCombat(game, a.Entity) && CombatSetup.WornAmmo(game, out _) is { } ammo) used.Add(ammo);
        return used;
    }

    List<PickItem>? _itemPicks;
    Game? _itemPicksFor;
    ulong _itemPicksAt;

    /// <summary>Every item in the game with what the bank holds, for conditions. Kept for a few seconds: a form with
    /// several of them asks for it once each.</summary>
    List<PickItem> ItemPicks(Game game)
    {
        if (_itemPicks != null && _itemPicksFor == game && Time.GetTicksMsec() - _itemPicksAt < 5000) return _itemPicks;
        var have = new Dictionary<string, int>();
        if (Catalog.AnyAction(game) is { } any)
            foreach (var st in any.Inventory.Stacks)
                if (st.Quantity > 0) have[st.Item.Id] = any.Inventory.GetQuantity(st.Item);
        // What you have first, then the rest.
        _itemPicks = Catalog.Items(game)
            .Select(i => new PickItem(i.Id, i.Name, Catalog.ItemIcon(game, i.Id), !have.ContainsKey(i.Id), have.TryGetValue(i.Id, out int n) ? $"have {n:N0}" : "none"))
            .OrderBy(p => p.Dim).ThenBy(p => p.Text).ToList();
        _itemPicksFor = game;
        _itemPicksAt = Time.GetTicksMsec();
        return _itemPicks;
    }

    /// <summary>Lists the items and selects one, kept in the list even when it isn't one of them.</summary>
    static void Offer(Game game, SearchPicker to, List<PickItem> picks, string? id, string name = "")
    {
        if (!string.IsNullOrEmpty(id) && picks.All(p => p.Id != id))
        {
            Item? item = Catalog.FindItem(game, id);
            if (item != null || name.Length > 0) picks = picks.Append(new PickItem(id, item?.DisplayName.ToString() ?? name, item?.Icon, true, "not from this action")).ToList();
        }
        to.SetItems(picks, id);
    }

    static SearchPicker Picker(float width, string placeholder, Action picked)
    {
        var p = new SearchPicker(width) { Placeholder = placeholder };
        p.Button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        p.Picked += _ => picked();
        return p;
    }

    /// <summary>A number box that takes lower numbers while you type and goes up to its minimum when you leave it.</summary>
    static SpinBox Number(float width, Action changed)
    {
        SpinBox box = Kit.Spin(new SpinBox { MinValue = 1, MaxValue = 10_000_000, Value = 100, CustomMinimumSize = new Vector2(width, 0) });
        void Raise() { if (box.Value < box.MinValue) box.Value = box.MinValue; }
        box.AllowLesser = true;
        box.GetLineEdit().FocusExited += Raise;
        box.GetLineEdit().TextSubmitted += _ => Raise();
        box.ValueChanged += _ =>
        {
            if (!box.GetLineEdit().HasFocus()) Raise();
            changed();
        };
        return box;
    }

    static void SetNumber(SpinBox box, double min, double max, double value)
    {
        box.MinValue = min;
        box.MaxValue = max;
        box.Value = Math.Clamp(value, min, max);
    }

    static int NumberOf(SpinBox box) => (int)Math.Max(box.Value, box.MinValue);

    /// <summary>One "or" goal: the goal, its amount and what it counts, in the Until row's order.</summary>
    sealed class GoalRow
    {
        readonly QueueWindow _w;
        readonly OptionButton _kind = new() { CustomMinimumSize = new Vector2(230, 0) };
        readonly SpinBox _n, _h, _m;
        readonly SearchPicker _what;
        bool _filling, _clock;
        public HBoxContainer Root { get; }
        public Goal Goal => _kind.Selected < 0 ? Goal.Minutes : (Goal)_kind.GetSelectedId();

        public GoalRow(QueueWindow w)
        {
            _w = w;
            _kind.ItemSelected += _ => { Show(KitGame.Current, null); w.RefreshTargets(); };
            _n = Number(130, () => { ToClock(); Changed(); });
            _h = Kit.Spin(new SpinBox { MinValue = 0, MaxValue = 1666, Format = Kit.SpinText(suffix: "h"), CustomMinimumSize = new Vector2(100, 0) });
            _m = Kit.Spin(new SpinBox { MinValue = 0, MaxValue = 59, Format = Kit.SpinText(suffix: "min"), CustomMinimumSize = new Vector2(110, 0) });
            _h.ValueChanged += _ => FromClock();
            _m.ValueChanged += _ => FromClock();
            _what = Picker(240, "Choose", () => { if (KitGame.Current is { } game) Suggest(game); Changed(); });
            Root = Kit.Row(Field("or"), _kind, _n, _h, _m, _what.Button, WithTip(Kit.Btn("x", () => w.Remove(this)), "Take this goal off"));
        }

        void Changed() { if (!_filling) _w.UpdateSummary(); }

        // Time shows as hours and minutes; the number box keeps the minutes.
        void ToClock()
        {
            if (_clock) return;
            _clock = true;
            _h.Value = (int)_n.Value / 60;
            _m.Value = (int)_n.Value % 60;
            _clock = false;
        }

        void FromClock()
        {
            if (_clock) return;
            _clock = true;
            _n.Value = Math.Max(_n.MinValue, (int)_h.Value * 60 + (int)_m.Value);
            _clock = false;
            ToClock();
            Changed();
        }

        /// <summary>Offers the goals that fit the picked action and shows <paramref name="from"/> (null: a new one).
        /// False when the action can't have a second goal.</summary>
        public bool Fill(Game game, StepGoal? from)
        {
            var goals = _w.GoalsFor(game, _w._do.Selected).Where(x => StepGoal.CanBeExtra(x.Goal)).ToList();
            if (from != null && goals.All(x => x.Goal != from.Goal)) goals.Add((from.Goal, GoalName(from.Goal)));
            if (goals.Count == 0) return false;
            _filling = true;
            try
            {
                _kind.Clear();
                foreach (var (g, text) in goals) _kind.AddItem(text, (int)g);
                // A new row starts on a goal the step doesn't have yet.
                Goal want = from?.Goal ?? goals.Select(x => x.Goal).Where(x => x != _w.SelectedGoal && _w._ors.All(o => o.Goal != x)).DefaultIfEmpty(goals[0].Goal).First();
                _kind.Select(_kind.GetItemIndex((int)want));
                Show(game, from);
            }
            finally { _filling = false; }
            return true;
        }

        /// <summary>False when the newly picked action can't have this goal. One that counts what the old action made
        /// or trained starts over from the new one.</summary>
        public bool ActionChanged(Game game)
        {
            Goal now = Goal;
            if (_w.GoalsFor(game, _w._do.Selected).All(x => x.Goal != now)) return false;
            StepGoal? g = Build();
            bool own = now is Goal.Level or Goal.BankCount or Goal.MoreItems
                || (now == Goal.ItemLeft && _w._do.Selected is { } a && LeftUsed(game, a).All(i => i.Id != g?.Item));
            Fill(game, g ?? new StepGoal { Goal = now });
            if (own || g == null) Show(game, null);
            return true;
        }

        public void Refresh(Game game)
        {
            if (Build() is { } g) Fill(game, g); else Show(game, null);
        }

        void Show(Game? game, StepGoal? from)
        {
            if (game == null || _w._do.Selected is not { } a) return;
            bool was = _filling;
            _filling = true;
            try
            {
                Goal g = Goal;
                bool timed = g == Goal.Minutes, picks = g is Goal.Level or Goal.BankCount or Goal.MoreItems or Goal.ItemLeft or Goal.Currency;
                _h.Visible = _m.Visible = timed;
                _n.Visible = !timed && g != Goal.UntilStops;
                _what.Visible = picks;
                string unit = g switch { Goal.Times => Step.TimesUnit(_w._do.IsSlayer, IsDungeon(game, a)), Goal.Gold => "GP", _ => "" };
                _n.Format = Kit.SpinText(g is Goal.Level or Goal.JournalLevel ? "level" : "", unit);
                Root.MoveChild(_what.Button, g == Goal.Level ? 2 : 5);
                _what.AutoSelect = g != Goal.ItemLeft;
                string? id = g == Goal.Level ? from?.Skill : from?.Item;
                if (g == Goal.ItemLeft && from == null) id = LeftUsed(game, a).FirstOrDefault()?.Id;
                if (g == Goal.Level) Offer(game, _what, SkillPicks(Catalog.LevelSkills(game, a.Entity), game), id, from?.SkillName ?? "");
                else if (g is Goal.BankCount or Goal.MoreItems)
                    Offer(game, _what, Catalog.Outputs(game, a).Select(i => new PickItem(i.Id, i.DisplayName.ToString(), Catalog.ItemIcon(game, i.Id), Note: $"have {Queue.BankCount(game, i.Id):N0}")).ToList(), id, from?.ItemName ?? "");
                else if (g == Goal.ItemLeft) Offer(game, _what, _w.LeftPicks(game, a), id, from?.ItemName ?? "");
                else if (g == Goal.Currency) Offer(game, _what, CurrencyPicks(game, gp: false), id, from?.ItemName ?? "");
                Suggest(game);
                if (from != null)
                {
                    // What it already asks for, even below today's level or count.
                    _n.MinValue = Math.Min(_n.MinValue, from.Amount);
                    _n.MaxValue = Math.Max(_n.MaxValue, from.Amount);
                    _n.Value = from.Amount;
                }
                ToClock();
            }
            finally { _filling = was; }
        }

        void Suggest(Game game)
        {
            var (min, max, value) = _w.AmountFor(game, Goal, _what.SelectedId);
            SetNumber(_n, min, max, value);
        }

        public StepGoal? Build()
        {
            var g = new StepGoal { Goal = Goal, Amount = NumberOf(_n) };
            if (g.Goal == Goal.UntilStops) g.Amount = 1;
            if (!_what.Visible) return g;
            if (_what.Selected is not { } t) return null;
            if (g.Goal == Goal.Level) { g.Skill = t.Id; g.SkillName = t.Text; }
            else { g.Item = t.Id; g.ItemName = t.Text; }
            return g;
        }
    }

    /// <summary>One "only if" condition.</summary>
    sealed class ConditionRow
    {
        readonly QueueWindow _w;
        readonly OptionButton _kind = new() { CustomMinimumSize = new Vector2(140, 0) };
        readonly OptionButton _cmp = new() { CustomMinimumSize = new Vector2(170, 0) };
        readonly SearchPicker _what, _other;
        readonly SpinBox _n;
        bool _filling;
        public Label Lead { get; } = Field("Only if");
        public HBoxContainer Root { get; }

        public ConditionRow(QueueWindow w)
        {
            _w = w;
            _kind.AddItem("skill level", (int)ConditionKind.Level);
            _kind.AddItem("the bank's count", (int)ConditionKind.BankCount);
            _kind.AddItem("item against item", (int)ConditionKind.ItemVsItem);
            _kind.AddItem("currency", (int)ConditionKind.Currency);
            _kind.ItemSelected += _ => { if (KitGame.Current is { } game) Show(game, null); Changed(); };
            _cmp.ItemSelected += _ => Changed();
            _what = Picker(200, "Choose", () => { if (KitGame.Current is { } game) Suggest(game); Changed(); });
            _other = Picker(200, "Choose", Changed);
            _n = Number(130, Changed);
            Root = Kit.Row(Lead, _kind, _what.Button, _cmp, _n, _other.Button, WithTip(Kit.Btn("x", () => w.Remove(this)), "Take this condition off"));
        }

        void Changed() { if (!_filling) _w.UpdateSummary(); }

        ConditionKind Kind => (ConditionKind)_kind.GetSelectedId();

        public void Fill(Game game, StepCondition? from)
        {
            _kind.Select(_kind.GetItemIndex((int)(from?.Kind ?? ConditionKind.Level)));
            Show(game, from);
        }

        void Show(Game game, StepCondition? from)
        {
            _filling = true;
            try
            {
                ConditionKind k = Kind;
                bool pair = k == ConditionKind.ItemVsItem;
                _n.Visible = !pair;
                _other.Visible = pair;
                int below = from != null ? (from.Below ? 1 : 0) : Math.Max(0, _cmp.Selected);
                _cmp.Clear();
                _cmp.AddItem(pair ? "at least as many as" : "at least");
                _cmp.AddItem(pair ? "fewer than" : k == ConditionKind.Level ? "below" : "less than");
                _cmp.Select(below);
                _n.Format = Kit.SpinText(k == ConditionKind.Level ? "level" : "");
                var picks = k switch
                {
                    ConditionKind.Level => SkillPicks(game.LeveledEntities.OfType<GamesByMalcs.Melvor2.Entities.GameEntity>(), game).OrderBy(p => p.Text).ToList(),
                    ConditionKind.Currency => CurrencyPicks(game, gp: true),
                    _ => _w.ItemPicks(game),
                };
                // A new one starts from the picked action's own skill; an item is yours to choose.
                _what.AutoSelect = k is ConditionKind.Level or ConditionKind.Currency;
                _other.AutoSelect = false;
                Offer(game, _what, picks, from?.Id ?? (k == ConditionKind.Level ? _w._do.Selected?.Entity : null), from?.Name ?? "");
                if (pair) Offer(game, _other, _w.ItemPicks(game), from?.Other, from?.OtherName ?? "");
                Suggest(game);
                if (from != null && !pair)
                {
                    _n.MaxValue = Math.Max(_n.MaxValue, from.Amount);
                    _n.Value = from.Amount;
                }
            }
            finally { _filling = false; }
        }

        void Suggest(Game game)
        {
            string id = _what.SelectedId ?? "";
            if (Kind == ConditionKind.Level && id.Length > 0) SetNumber(_n, 1, Queue.LevelCap(game, id), Queue.Level(game, id));
            else if (Kind == ConditionKind.Currency) SetNumber(_n, 1, 2_000_000_000, 1000);
            else SetNumber(_n, 1, 10_000_000, 100);
        }

        public StepCondition? Build()
        {
            if (_what.Selected is not { } a) return null;
            var c = new StepCondition { Kind = Kind, Below = _cmp.Selected == 1, Id = a.Id, Name = a.Text };
            if (Kind != ConditionKind.ItemVsItem) { c.Amount = NumberOf(_n); return c; }
            if (_other.Selected is not { } b) return null;
            c.Other = b.Id;
            c.OtherName = b.Text;
            return c;
        }
    }
}
