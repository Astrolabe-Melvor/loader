using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Agility;
using Godot;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Course;

/// <summary>
/// The queue window. Tabs on top (add a step, plan an item, saved and shared queues, history, options), the steps
/// table in the middle (drag to reorder, double-click to edit), then the selected-step buttons, the idle action
/// and the status line.
/// </summary>
sealed partial class QueueWindow
{
    static readonly string[] s_tabNames = { "Add a step", "Plan an item", "Saved and shared", "History", "Options", "Toolbelts", "Slayer", "Mastery" };
    static readonly Color s_currentRow = new(0.18f, 0.43f, 0.18f, 0.35f);

    readonly Queue _queue;
    readonly KitWindow _win;
    readonly OptionButton _queuePick;
    readonly Button _run, _stop;
    readonly Button[] _tabs = new Button[8];
    readonly Control[] _panels = new Control[8];
    SlayerPanel _slayer = null!;
    MasteryPanel _mastery = null!;
    readonly BeltEditor _beltEditor;
    readonly OptionButton _belt;
    readonly HBoxContainer _beltRow, _goldRow, _fundRow, _shortRow, _rewardRow;
    readonly CheckBox _sellOut, _reward;
    readonly OptionButton _funding, _whenShort;
    int _tab;
    bool _tabPinned;   // the player opened a tab while the queue runs (otherwise tabs fold away to give the table room)

    // add a step
    readonly ActionPicker _do;
    readonly OptionButton _goal;
    readonly SpinBox _amount;
    // "time passes" as hours and minutes; _amount still holds the total in minutes.
    readonly SpinBox _hours, _minutes;
    bool _syncingTime;
    readonly SearchPicker _target;
    readonly Button _add, _cancelEdit;
    // The step is locked: what opens it goes in first (null when it isn't locked, or what's earlier opens it).
    List<Step>? _addOpens;
    bool _addBlocked;
    readonly Label _now, _keep, _untilLabel, _summary;
    readonly HBoxContainer _goalRow;
    HBoxContainer _addRow = null!;
    OptionButton _where = null!;
    Label _rewardHint = null!, _beltNone = null!;
    Button _beltEdit = null!, _beltMake = null!;
    // The step being edited, kept as the step itself (see _selected): Save changes goes to it wherever it is now.
    Step? _editStep;
    int _editing
    {
        get => _editStep == null ? -1 : _queue.State.Steps.IndexOf(_editStep);
        set => _editStep = value >= 0 && value < _queue.State.Steps.Count ? _queue.State.Steps[value] : null;
    }
    bool _loading;   // filling the form from a step: keep its values instead of suggesting new ones

    // plan an item
    readonly OptionButton _planMode;
    readonly SpinBox _planAmount;
    readonly SearchPicker _planItem;
    readonly Tree _planTable;
    readonly Label _planNote;
    readonly LinkButton _toolsLink;
    Label _planTotal = null!, _planKey = null!;
    OptionButton _planFrom = null!, _planWhere = null!;
    readonly Button _planAdd;
    Planner? _planner;
    List<PlanLine> _plan = new();


    // history and options
    readonly Tree _history;
    OptionButton _historyShow = null!, _historyKeep = null!;
    Button _historyClear = null!, _historySeeAll = null!, _historyFlags = null!;
    PopupMenu? _clearMenu, _flagMenu;
    readonly List<HistoryEntry> _historyRows = new();
    (int Count, DateTime Last, int Seen, int Flags) _badgeFor = (-1, default, 0, 0);
    readonly Dictionary<string, bool> _historyOpen = new();
    (int Count, DateTime Last, int Show) _historyShown;
    HistoryEntry? _historyNewest;   // the newest entry when the history list was last filled
    static readonly int[] s_historyKeep = { 500, 2000, 10000 };
    CheckBox _optGear = null!, _optGauntlet = null!, _optLight = null!, _optPrayers = null!, _optFinesseFood = null!;
    readonly OptionButton _gear, _weapon, _stance;
    readonly MenuButton _light;
    readonly HBoxContainer _gearRow, _lightRow, _prayerRow, _foodRow;
    readonly OptionButton _prayers, _food;
    readonly Label _combatNote;
    GridContainer _gearGrid = null!;
    Label _gearNote = null!;

    // table and below
    readonly Tree _table;
    readonly ActionPicker _idle;
    readonly Label _idleNote, _status, _finish;
    double _finishAt;
    // The selected and ticked steps are kept as the steps themselves, not row numbers, so they stay on the same
    // steps when the running queue takes finished ones off or puts refill, food or gather steps in. The row numbers
    // below are read from where those steps are now.
    Step? _selStep;
    int _selected
    {
        get => _selStep == null ? -1 : _queue.State.Steps.IndexOf(_selStep);
        set => _selStep = value >= 0 && value < _queue.State.Steps.Count ? _queue.State.Steps[value] : null;
    }
    /// <summary>Ticked rows: Up, Down, Remove and dragging work on all of them at once.</summary>
    readonly TickSet _ticked;

    public QueueWindow(Queue queue)
    {
        _queue = queue;
        _ticked = new TickSet(() => _queue.State.Steps);
        _win = new KitWindow("Course", "queue your actions: this, then that, then that", new Vector2(940, 0));
        _win.SetPage("tab0");   // each tab has its own size
        _win.SetHelp(Help.Text);

        // ---- header ----
        _queuePick = new OptionButton { CustomMinimumSize = new Vector2(190, 0), TooltipText = "Load a saved queue" };
        _queuePick.ItemSelected += OnQueuePicked;
        _run = Kit.Btn("Start", () =>
        {
            if (_queue.State.Running) _queue.Pause();
            else if (_queue.CanResume) { _tabPinned = false; _queue.Resume(); }
            else { _tabPinned = false; _queue.Start(); }
        }, action: true);
        _run.CustomMinimumSize = new Vector2(100, 0);
        _win.HeaderExtras.AddChild(_queuePick);
        _stop = WithTip(Kit.Btn("Stop step", () => _queue.StopStep(remove: false)), "End the step it's on, and its action, and move on to the next. Undo brings it back. To take it off the list too, right-click it.");
        _stop.Visible = false;
        _win.HeaderExtras.AddChild(_stop);
        _win.HeaderExtras.AddChild(_run);

        // ---- tabs ----
        var tabRow = new HBoxContainer();
        for (int i = 0; i < _tabs.Length; i++)
        {
            int at = i;
            _tabs[i] = Kit.Btn(s_tabNames[i], () => { _tabPinned = true; ShowTab(at == _tab && _panels[at].Visible ? -1 : at); });
            _tabs[i].ThemeTypeVariation = "Tab";
            _tabs[i].ToggleMode = true;
            tabRow.AddChild(_tabs[i]);
        }
        tabRow.MoveChild(_tabs[5], 3);   // Toolbelts, Slayer and Mastery sit before History
        tabRow.MoveChild(_tabs[6], 4);
        tabRow.MoveChild(_tabs[7], 5);
        _foldTabs = WithTip(Kit.Btn("Fold", () => { _tabPinned = true; ShowTab(-1); }), "Fold this tab away to see more of the list. Click any tab to open it again (clicking the open tab folds it too).");
        tabRow.AddChild(Kit.Spacer());
        tabRow.AddChild(_foldTabs);
        _win.Body.AddChild(tabRow);

        // ---- add a step ----
        var addBox = Panel(0);
        _do = new ActionPicker(allowSell: true, allowBest: true);
        _do.Changed += OnActionPicked;
        var copyNow = Kit.Btn("Copy what I'm doing", () => _do.UseCurrent());
        copyNow.TooltipText = "Fill in the action your character is doing right now";
        HBoxContainer doRow = Kit.Row(Field("Do"), _do.SkillBox, _do.ActionPick.Button, copyNow);
        addBox.AddChild(doRow);

        _untilLabel = Field("Until");
        _goal = new OptionButton { CustomMinimumSize = new Vector2(230, 0) };
        _goal.ItemSelected += _ => { RefreshTargets(); Suggest(); };
        _keep = Kit.Label("keep", null, 13, "Dim");
        _amount = Kit.Spin(new SpinBox { MinValue = 1, MaxValue = 10_000_000, Value = 100, CustomMinimumSize = new Vector2(130, 0) });
        // Typing "20" goes through "2" first. With the minimum at the next level (6), each first digit would become 6,
        // so the box takes lower numbers while you type and goes up to the minimum when you leave it or press Enter.
        _amount.AllowLesser = true;
        _amount.GetLineEdit().FocusExited += RaiseAmountToMin;
        _amount.GetLineEdit().TextSubmitted += _ => RaiseAmountToMin();
        _amount.ValueChanged += _ =>
        {
            if (!_amount.GetLineEdit().HasFocus()) RaiseAmountToMin();   // the arrows or the mouse wheel
            SyncTimeFromAmount();
            UpdateSummary();
        };
        _hours = Kit.Spin(new SpinBox { MinValue = 0, MaxValue = 1666, Format = Kit.SpinText(suffix: "h"), CustomMinimumSize = new Vector2(100, 0), Visible = false });
        _minutes = Kit.Spin(new SpinBox { MinValue = 0, MaxValue = 59, Format = Kit.SpinText(suffix: "min"), CustomMinimumSize = new Vector2(110, 0), Visible = false });
        _hours.ValueChanged += _ => SyncAmountFromTime();
        _minutes.ValueChanged += _ => SyncAmountFromTime();
        _target = new SearchPicker(240) { Placeholder = "Choose an item" };
        _target.Button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _target.Picked += _ => { Suggest(); };
        _add = Kit.Btn("Add step", AddStep, action: true);
        _add.CustomMinimumSize = new Vector2(150, 0);
        _cancelEdit = Kit.Btn("Cancel", StopEditing);
        _cancelEdit.Visible = false;
        _goalRow = Kit.Row(_untilLabel, _goal, _keep, _amount, _hours, _minutes, _target.Button);
        addBox.AddChild(_goalRow);
        BuildMore(addBox, _goalRow);
        _gear = new OptionButton { CustomMinimumSize = new Vector2(230, 0), TooltipText = "Which combat loadout to wear for this step. Set up loadouts in the game's equipment screen." };
        _gear.ItemSelected += _ => RefreshCombat();
        _weapon = new OptionButton { CustomMinimumSize = new Vector2(260, 0), TooltipText = "The weapon decides which stances you can use. \"Best\" compares every weapon you own in the loadout's style against this monster." };
        _weapon.ItemSelected += _ => RefreshCombat();
        _stance = new OptionButton { CustomMinimumSize = new Vector2(190, 0), TooltipText = "Stab, Slash, Crush and the rest each hit a different defence bonus on the monster. Lower defence means more hits." };
        _stance.ItemSelected += _ => UpdateSummary();
        _gearRow = Kit.Row(Field("Wearing"), _gear, Kit.Label("weapon", null, 13, "Dim"), _weapon, Kit.Label("stance", null, 13, "Dim"), _stance);
        addBox.AddChild(_gearRow);
        _light = new MenuButton { Flat = false, CustomMinimumSize = new Vector2(260, 0), TooltipText = "Light in dark areas. Automatic puts on the light you own until the darkness is matched: light that is never used up first, then the cheapest per fight, and no more than needed. Tick any number of items to always use them together (automatic still fills any gap, unless you tick Only the ticked ones), or pick None." };
        _light.GetPopup().HideOnCheckableItemSelection = false;
        _light.GetPopup().IdPressed += LightPicked;
        _lightRow = Kit.Row(Field("Light"), _light);
        addBox.AddChild(_lightRow);
        _prayers = new OptionButton { CustomMinimumSize = new Vector2(260, 0), TooltipText = "Prayers for the fight. Loadout's own leaves what the loadout has. Best for the fight asks Astrolabe Chart to try each prayer you have unlocked against this monster and keeps the ones that help most (without Chart, the strongest prayer for your combat style plus the strongest general one). None turns prayers off, which saves bones. Prayer points are kept up from bones in the bank (Options)." };
        _prayers.AddItem("Loadout's own"); _prayers.SetItemMetadata(0, "");
        _prayers.AddItem("Best for the fight"); _prayers.SetItemMetadata(1, PrayerCare.Best);
        _prayers.AddItem("None"); _prayers.SetItemMetadata(2, PrayerCare.None);
        _prayers.ItemSelected += _ => UpdateSummary();
        _prayerRow = Kit.Row(Field("Prayers"), _prayers);
        addBox.AddChild(_prayerRow);
        _food = new OptionButton { CustomMinimumSize = new Vector2(260, 0), TooltipText = "Food for the fight. As it is leaves the loadout's food. The biggest heal and the cheapest per HP pick from the food under Heals with (Options: Food). Best for the fight asks Astrolabe Chart to try your combat bonus foods and biggest heals against this monster. With Chart installed, a step also warns when your food won't last an hour." };
        _food.AddItem("As it is"); _food.SetItemMetadata(0, "");
        _food.AddItem("The biggest heal"); _food.SetItemMetadata(1, "*heal");
        _food.AddItem("The cheapest per HP"); _food.SetItemMetadata(2, "*cheap");
        _food.AddItem("Best for the fight"); _food.SetItemMetadata(3, "*best");
        _food.ItemSelected += _ => UpdateSummary();
        _foodRow = Kit.Row(Field("Food"), _food);
        addBox.AddChild(_foodRow);
        _belt = new OptionButton { CustomMinimumSize = new Vector2(300, 0), TooltipText = "A toolbelt set to put on when this step starts. Make sets in the Toolbelts tab." };
        _belt.ItemSelected += _ => UpdateSummary();
        _sellOut = new CheckBox { Text = "Sell what it makes as it comes in (never locked bank stacks)", ButtonPressed = true };
        _sellOut.Toggled += _ => UpdateSummary();
        _goldRow = Kit.Row(Field("Gold"), _sellOut);
        addBox.AddChild(_goldRow);
        _funding = new OptionButton { CustomMinimumSize = new Vector2(460, 0),
            TooltipText = "What Most GP and Fastest XP may use. Gathering keeps what you had: it stops making when only your old stock is left and gathers more first." };
        _funding.AddItem("Use what's in the bank");
        _funding.AddItem("Only actions that use nothing from the bank");
        _funding.AddItem("Gather the ingredients itself (your bank stock is left alone)");
        _funding.AddItem("Use what's in the bank, then gather more");
        _funding.ItemSelected += _ => UpdateSummary();
        _fundRow = Kit.Row(Field("Materials"), _funding);
        addBox.AddChild(_fundRow);
        _whenShort = new OptionButton { CustomMinimumSize = new Vector2(300, 0),
            TooltipText = "When the bank has too little left for its next action. Make more puts steps before this one that get the rest of what it needs, then carries on where it was. Waiting gives it a while (longer with an idle action), then skips it." };
        _whenShort.AddItem("the default");
        _whenShort.AddItem("make more, then come back");
        _whenShort.AddItem("wait, then skip it");
        _whenShort.ItemSelected += _ => UpdateSummary();
        _shortRow = Kit.Row(Field("If it runs out"), _whenShort);
        addBox.AddChild(_shortRow);
        _reward = new CheckBox { Text = "Use the Sacrificial Anvil" };
        _reward.Toggled += _ => UpdateSummary();
        _rewardHint = Kit.Label("", null, 12, "Dim");
        _rewardRow = Kit.Row(Field("Mode"), _reward, _rewardHint);
        addBox.AddChild(_rewardRow);
        _beltEdit = WithTip(Kit.Btn("Edit sets", () => OpenBelts()), "Open the Toolbelts tab on this skill");
        _beltNone = Kit.Label("", null, 13, "Dim");
        _beltMake = WithTip(Kit.Btn("Make a set", () => OpenBelts()), "Open the Toolbelts tab on this skill to make one");
        _beltRow = Kit.Row(Field("Toolbelt"), _belt, _beltEdit, _beltNone, _beltMake);
        addBox.AddChild(_beltRow);
        _combatNote = Wrapped("");
        addBox.AddChild(_combatNote);
        _summary = Wrapped("");
        _summary.AddThemeFontSizeOverride("font_size", 14);
        addBox.AddChild(_summary);
        _now = Kit.Label("", null, 12, "Dim");
        _where = new OptionButton { CustomMinimumSize = new Vector2(230, 0), TooltipText = "Where the new step goes. After the selected step goes at the end when no step is selected." };
        _where.AddItem("at the end of the list");
        _where.AddItem("after the selected step");
        _where.AddItem("at the top of the list");
        // Where it goes decides what's before it, and so whether a locked step needs what opens it.
        _where.ItemSelected += _ => UpdateSummary();
        _addRow = Kit.Row(_now, Kit.Spacer(), _where, _cancelEdit, _add);
        addBox.AddChild(_addRow);

        // ---- plan an item ----
        var planBox = Panel(1);
        _planMode = new OptionButton { CustomMinimumSize = new Vector2(150, 0) };
        _planMode.AddItem("Get this many more");
        _planMode.AddItem("Have this many in total");
        _planMode.ItemSelected += _ => MakePlan();
        _planAmount = Kit.Spin(new SpinBox { MinValue = 1, MaxValue = 10_000_000, Value = 100, CustomMinimumSize = new Vector2(110, 0) });
        _planAmount.ValueChanged += _ => MakePlan();
        _planItem = new SearchPicker(260) { Placeholder = "Choose an item to plan", AutoSelect = false };
        _planItem.Picked += _ => MakePlan();
        _planAdd = Kit.Btn("Add these steps to the queue", AddPlan, action: true);
        Control planWhat = Kit.Row(Field("Plan"), _planMode, _planAmount, Kit.Label("of", null, 13, "Dim"), _planItem.Button);
        planBox.AddChild(planWhat);
        _planFrom = new OptionButton { CustomMinimumSize = new Vector2(380, 0),
            TooltipText = "Gathering them all leaves what you already have in the bank: each step gathers on top of your stock." };
        _planFrom.AddItem("Use what's in the bank first");
        _planFrom.AddItem("Gather them all (leave my bank stock alone)");
        _planFrom.ItemSelected += _ => MakePlan();
        Control planFrom = Kit.Row(Field("Ingredients"), _planFrom);
        planBox.AddChild(planFrom);
        // Ways the plan doesn't use: Apple Pie by Cooking, not by thieving it from a chef.
        var avoidRow = Kit.Row(Field("Avoid"));
        foreach (var (key, label) in Planner.AvoidKinds)
        {
            string k = key;
            avoidRow.AddChild(Kit.Check(label, _queue.State.PlanAvoid.Contains(k), on =>
            {
                _queue.SetOption(qs => { if (on) qs.PlanAvoid.Add(k); else qs.PlanAvoid.Remove(k); });
                MakePlan();
            }, k switch
            {
                "Thieving" => "Never thieve for an ingredient: make or gather it another way",
                "Combat" => "Never fight for a monster drop",
                "Shops" => "Never buy from the shop (no \"Most GP for the shop\" step either)",
                _ => "Never get an ingredient by opening chests, packs or clumps",
            }));
        }
        avoidRow.AddChild(Kit.Label("for this plan only: steps that run out have their own list (Options, Queue)", null, 12, "Dim"));
        planBox.AddChild(avoidRow);
        _planTable = MakeTable(new[] { "Step", "Until the bank holds", "In the bank", "Takes about" }, new[] { 340, 210, 100, 130 }, 2, 150,
            expandCols: new[] { 0, 1 }, ratios: new[] { 3, 2, 0, 0 });
        planBox.AddChild(_planTable);
        _planTotal = Kit.Label("", null, 14);
        _planKey = Kit.Label("", null, 12, "Dim");
        _planKey.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _planKey.CustomMinimumSize = new Vector2(860, 0);
        _planNote = Wrapped("");
        planBox.AddChild(_planTotal);
        planBox.AddChild(_planKey);
        _planWhere = new OptionButton { CustomMinimumSize = new Vector2(230, 0), TooltipText = "Where the steps go. After the selected step goes at the end when no step is selected." };
        _planWhere.AddItem("at the end of the list");
        _planWhere.AddItem("after the selected step");
        _planWhere.AddItem("at the top of the list");
        // Astrolabe Tools is the separate desktop app that reads the save for your own rates: say so with a link.
        _toolsLink = new LinkButton { Text = "Get Astrolabe Tools", Uri = ToolsPage, Visible = false, TooltipText = "The free desktop app (not a mod): it reads your save so the planner uses your own rates instead of the base game's." };
        _toolsLink.AddThemeColorOverride("font_color", Kit.Gold);
        // The note wraps over several lines; the link and buttons keep their own height, at the row's foot.
        _toolsLink.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        _planWhere.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        _planAdd.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        Control planAddRow = Kit.Row(_planNote, _toolsLink, Kit.Spacer(), _planWhere, _planAdd);
        planBox.AddChild(planAddRow);
        _planNote.CustomMinimumSize = new Vector2(420, 0);

        // ---- saved and shared ----
        BuildSaved(Panel(2));

        // ---- history ----
        _beltEditor = new BeltEditor(_queue, Panel(5));
        _slayer = new SlayerPanel(_queue, Panel(6));
        _mastery = new MasteryPanel(_queue, Panel(7));

        var historyBox = Panel(3);
        _history = new Tree
        {
            Columns = 2, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, 220), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _history.SetColumnExpand(0, false);
        _history.SetColumnCustomMinimumWidth(0, 96);
        _history.SetColumnExpand(1, true);
        // Days fold: click the day (or its arrow). Today and yesterday start open, older days folded.
        // Click a day to fold it; click a yellow line to mark it seen.
        _history.ItemSelected += () =>
        {
            TreeItem? it = _history.GetSelected();
            if (it == null) return;
            if (it.GetMetadata(0).VariantType == Variant.Type.String)
            {
                it.Collapsed = !it.Collapsed;
                Callable.From(() => _history.DeselectAll()).CallDeferred();
            }
            else if (it.GetMetadata(0).VariantType == Variant.Type.Int) SeeLine(it);
        };
        _history.ItemCollapsed += it =>
        {
            if (it.GetMetadata(0).VariantType == Variant.Type.String) _historyOpen[it.GetMetadata(0).AsString()] = !it.Collapsed;
        };
        _historyShow = new OptionButton { CustomMinimumSize = new Vector2(260, 0) };
        _historyShow.AddItem("Everything");
        _historyShow.AddItem("Only highlighted lines");
        _historyShow.ItemSelected += _ => RefreshHistory(force: true);
        Control historyTop = Kit.Row(Kit.Label("Show", null, 13, "Dim"), _historyShow, Kit.Spacer(),
            _historySeeAll = WithTip(Kit.Btn("Mark all seen", () => { _queue.MarkSeen(_queue.History); RefreshHistory(force: true); }), "Stop counting every highlighted line"),
            _historyFlags = WithTip(Kit.Btn("Highlight", HighlightMenu), "Pick what History highlights in yellow"),
            WithTip(Kit.Btn("Open all", () => FoldHistory(false)), "Open every day"),
            WithTip(Kit.Btn("Fold all", () => FoldHistory(true)), "Fold every day"),
            WithTip(Kit.Btn("Copy", CopyHistory), "Copy what's shown, to paste in a bug report or a message"));
        historyBox.AddChild(historyTop);
        historyBox.AddChild(_history);
        _historyKeep = new OptionButton { CustomMinimumSize = new Vector2(150, 0),
            TooltipText = "How much history to keep for this character. Older lines are dropped, in the tab and on disk." };
        foreach (int n in s_historyKeep) _historyKeep.AddItem($"{n:N0} lines");
        _historyKeep.ItemSelected += i => _queue.SetHistoryLimit(s_historyKeep[(int)i]);
        _historyClear = WithTip(Kit.Btn("Clear", HistoryClearMenu), "Clear older days, or everything");
        historyBox.AddChild(Kit.Row(Kit.Label("Yellow lines need a look: click one to mark it seen. Keep the last", null, 12, "Dim"), _historyKeep, Kit.Spacer(), _historyClear));

        // ---- options ----
        BuildOptions(Panel(4));

        // ---- the steps ----
        // State grows with the window too (it holds the time left), so widening the window shows all of it.
        _table = MakeTable(new[] { "#", "Do", "Until", "State" }, new[] { 62, 280, 260, 340 }, 1, 230, expandCols: new[] { 1, 2, 3 }, ratios: new[] { 1, 4, 4, 3 });
        _table.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _table.ItemSelected += () =>
        {
            TreeItem? it = _table.GetSelected();
            _selectedGroup = GroupOf(it);
            _selected = _selectedGroup.Length > 0 ? _queue.GroupRows(_selectedGroup).FirstOrDefault(-1) : it?.GetMetadata(0).AsInt32() ?? -1;
            if (_where.Selected == 1) UpdateSummary();   // "after the selected step" moved
        };
        // A click on a group's heading (its arrow or its line) folds or opens it.
        _table.GuiInput += OnTableInput;
        _table.ItemEdited += () =>
        {
            TreeItem? it = _table.GetEdited();
            if (it == null || it.GetMetadata(0).VariantType == Variant.Type.Nil) return;
            int i = it.GetMetadata(0).AsInt32();
            if (it.IsChecked(0)) _ticked.Add(i); else _ticked.Remove(i);
            UpdateTickHint();
        };
        _table.ItemActivated += () =>
        {
            TreeItem? it = _table.GetSelected();
            if (GroupOf(it).Length > 0) return;
            int i = it?.GetMetadata(0).AsInt32() ?? -1;
            if (i >= 0) Edit(i);
        };
        _table.AllowRmbSelect = true;
        _table.ItemMouseSelected += (at, button) => { if (button == (long)MouseButton.Right) RowMenu(); };
        SetUpDragging();
        _win.Body.AddChild(_table);

        _win.Body.AddChild(Kit.Row(
            WithTip(Kit.Btn("Edit", () => { if (_selectedGroup.Length == 0) WithStep(Edit); }), "Change the selected step (or double-click it)"),
            WithTip(Kit.Btn("Up", () => MoveRows(-1)), "Move the ticked steps (or the selected one) up one place. A step in a group moves inside it, and out past its first or last step; select the group's line to move the whole group"),
            WithTip(Kit.Btn("Down", () => MoveRows(1)), "Move the ticked steps (or the selected one) down one place. A step in a group moves inside it, and out past its first or last step; select the group's line to move the whole group"),
            WithTip(Kit.Btn("Remove", RemoveRows), "Remove the ticked steps (or the selected one)"),
            WithTip(Kit.Btn("Duplicate", DuplicateRows), "Put a copy of the ticked steps (or the selected one) right after them"),
            WithTip(Kit.Btn("Run from here", () => WithStep(i => { _tabPinned = false; _queue.Start(i); })), "Start the queue at the selected step; steps above it are passed over (not run, not marked done)"),
            _undo = Kit.Btn("Undo", () => _queue.Undo()),
            Kit.Spacer(),
            _stepHint = Kit.Label("", null, 12, "Dim"),
            WithTip(Kit.Btn("Tick all", ToggleTicks), "Tick every step, or clear the ticks"),
            WithTip(Kit.Btn("Remove finished", _queue.RemoveDone), "Take every finished or skipped step off the list"),
            WithTip(Ask("Remove all", "Press again to remove all", _queue.Clear), "Empty the queue (Undo brings it back)")));
        var stepRow = (Control)_win.Body.GetChild(_win.Body.GetChildCount() - 1);

        // Naming a group (making one, or renaming): a line under the list, shown only while you type the name.
        _groupName = new LineEdit { CustomMinimumSize = new Vector2(420, 0), PlaceholderText = "Group name" };
        _groupName.TextChanged += t => _groupNameOk.Disabled = t.Trim().Length == 0;
        _groupName.TextSubmitted += _ => GroupNameOk();
        _groupNameAsk = Kit.Label("", null, 13, "Dim");
        _groupNameOk = Kit.Btn("Save", GroupNameOk, action: true);
        _groupNameRow = Kit.Row(_groupNameAsk, _groupName, _groupNameOk, Kit.Btn("Cancel", () => { _groupNameRow.Visible = false; _groupNameDone = null; }));
        _groupNameRow.Visible = false;
        _win.Body.AddChild(_groupNameRow);

        _idle = new ActionPicker(allowNone: true);
        _idle.Changed += () => _queue.SetIdle(_idle.Selected);
        _win.Body.AddChild(Kit.Row(Kit.Label("When the queue waits or ends, do", null, 13, "Dim"), _idle.SkillBox, _idle.ActionPick.Button,
            WithTip(Kit.Btn("Copy what I'm doing", () => _idle.UseCurrent()), "Set the idle action to what your character is doing right now")));
        var idleRow = (Control)_win.Body.GetChild(_win.Body.GetChildCount() - 1);
        _idleNote = Kit.Label("", null, 12, "Dim");
        _win.Body.AddChild(_idleNote);
        _status = Kit.Label("", Kit.Good, 14);
        _status.ClipText = true;
        _win.Body.AddChild(_status);
        _finish = Kit.Label("", null, 13, "Dim");
        _finish.TooltipText = "The running step goes by its pace so far; the rest by the planner's rates (your own for the making skills, the rest the game's base speeds or your own from Astrolabe Tools), "
            + "with levels and bank counts carried from step to step. Where base speeds are used, your bonuses make it quicker.";
        _finish.MouseFilter = Control.MouseFilterEnum.Pass;
        _win.Body.AddChild(_finish);

        _win.Opened += OnOpened;
        _queue.Changed += () => { if (_win.Visible) Rebuild(); };

        void Tab(int i) { _tabPinned = true; ShowTab(i); }
        void Opt(int i) { Tab(4); ShowOptPage(i); }
        Control addBoxCard = _panels[0];
        _win.SetTours(
            ("The basics (start here)", new[]
            {
                new TourStep("What Course does", "Course runs your actions one after another: cut 500 logs, then burn them, then fight until level 40. Build the list, press [b]Start[/b], and it keeps going while you play, idle or are away."),
                new TourStep("Tabs", "Each tab opens above the list. [b]Add a step[/b] and [b]Plan an item[/b] make steps, [b]Saved and shared[/b] keeps queues, [b]Toolbelts[/b] and [b]Slayer[/b] set up gear and tasks, [b]History[/b] shows what happened, [b]Options[/b] changes how it behaves. Every tab has its own tour under the [b]Tour[/b] button.", () => tabRow, () => Tab(0)),
                new TourStep("Fold", "Folds the open tab away so the list gets the room. Click any tab to open it again; clicking the open tab folds it too. While the queue runs, tabs fold by themselves until you open one.", () => _foldTabs, () => Tab(0)),
                new TourStep("Make a step", "Pick a skill and an action, say when it ends, then [b]Add step[/b]. The [b]Add a step[/b] tour covers every choice.", () => addBoxCard, () => Tab(0)),
                new TourStep("The list", "Steps run top to bottom. [b]State[/b] shows progress and time left. Drag rows to reorder, double-click to edit, right-click for Edit, Duplicate, Run from here, Move and Remove. Tick boxes to work on several at once.", () => _table),
                new TourStep("Edit the list", "These work on the ticked steps, or the selected one if none are ticked. [b]Undo[/b] takes back the last change, even [b]Remove all[/b] or loading a saved queue. [b]Remove all[/b] asks for a second press.", () => stepRow),
                new TourStep("Start", "Runs the queue. While it runs this button pauses it; [b]Resume[/b] then carries on with the same step, keeping its count and timer. [b]Stop step[/b] (beside it while a step is on) ends that step and moves on. [b]Run from here[/b] starts at the selected step (on step 1, the queue starts over).", () => _run),
                new TourStep("When it waits or ends", "What your character does while the queue waits (for food, a refill) or after the last step, so it's never idle.", () => idleRow),
                new TourStep("Your queues", "Shows the queue's name, with * when it changed since you saved it. Pick Save changes here, or pick a saved queue to load it.", () => _queuePick),
                new TourStep("That's it", "Open Course with its key from anywhere (the Mods menu shows and changes keys). [b]Help[/b] has the details, and [b]Tour[/b] has a walk through each tab.", null, () => Tab(0)),
            }),
            ("Add a step", new[]
            {
                new TourStep("Do", "Pick the skill, then the action. Besides single actions there are [b]Fastest XP[/b] and [b]Most GP[/b] (they pick the best action and switch as you level), [b]Sell from bank[/b], and for Agility each path or \"(best path)\". [b]Copy what I'm doing[/b] fills in your character's current action.", () => doRow, () => Tab(0)),
                new TourStep("Until", "When the step ends: a skill reaches a level, the bank holds some of an item, you gain some, it's done N times, time passes, until only so many of an item are left, or until it stops by itself. The amount starts from where you are now. [b]+ or[/b] adds another goal: the first one reached ends the step. [b]+ only if[/b] adds a condition (a level, a bank count, a currency): when it doesn't hold as the step's turn comes, the step is skipped or waits.", () => _goalRow, () => Tab(0)),
                new TourStep("Extra choices", "Rows appear for the action you pick: [b]Wearing[/b], weapon and stance for combat; [b]Materials[/b] for Fastest XP and Most GP (use the bank, use nothing, gather it all, or use the bank and then gather); [b]Mode[/b] for the Sacrificial Anvil or Astral Offerings; [b]If it runs out[/b] for what a step does when the bank has too few ingredients; [b]Toolbelt[/b] for a set from the Toolbelts tab.", () => addBoxCard, () => Tab(0)),
                new TourStep("The summary", "Says exactly what the step will do and about how fast. Yellow means something needs a look first: a level you don't have, a bank that already holds enough, a missing toolbelt item.", () => _summary, () => Tab(0)),
                new TourStep("Add it", "Pick where it goes (the end, after the selected step, or the top), then [b]Add step[/b]. Editing a step (double-click it) shows [b]Save changes[/b] and [b]Cancel[/b] here instead.", () => _addRow, () => Tab(0)),
            }),
            ("Plan an item", new[]
            {
                new TourStep("What to plan", "Get N more of an item, or have N in total. Course works out every step to get it: the cheapest way to make it with your levels, then the same for each ingredient.", () => planWhat, () => Tab(1)),
                new TourStep("Ingredients", "[b]Use what's in the bank first[/b] only gathers what's missing. [b]Gather them all[/b] leaves your stock alone and gathers on top of it.", () => planFrom, () => Tab(1)),
                new TourStep("The plan", "One line per step, ingredients first: what it does, until the bank holds how many, what you have now, and about how long. Blue lines come by themselves (Farming, Ranching, the mill); yellow ones need you, hover them for why.", () => _planTable, () => Tab(1)),
                new TourStep("Add the steps", "Puts every step in the queue at once, where you pick. Each counts \"until the bank holds\", so steps already done are skipped quickly.", () => planAddRow, () => Tab(1)),
            }),
            ("Saved and shared", new[]
            {
                new TourStep("Now", "The queue you have now: its name, and \"changed since you saved it\" when it differs from the saved copy. [b]Save[/b] writes over that copy; [b]Save as new[/b] keeps it under another name.", () => _curName.GetParent() as Control, () => Tab(2)),
                new TourStep("Your saved queues", "Every saved queue, with its step count and when it was saved. They're shared by all your characters. Click one to see its steps on the right; double-click loads it.", () => _savedTable, () => Tab(2)),
                new TourStep("What to do with it", "[b]Load[/b] replaces your queue (and stops it; Undo brings yours back). [b]Add to my queue[/b] keeps yours and puts its steps after them. [b]Copy code[/b] makes a share code. Rename and Delete (which asks twice) are here too.", () => _savedButtons, () => Tab(2)),
                new TourStep("Share codes", "Paste a code (from a friend, or the wiki's planner) and Course shows what's in it before anything changes. Then add it to your queue, replace your queue with it, or save it as a new queue. [b]Copy my queue as a code[/b] makes one to share.", () => _codeEdit.GetParent() as Control, () => Tab(2)),
            }),
            ("Toolbelts", new[]
            {
                new TourStep("Sets", "A toolbelt set is the tools, clothes and consumables a skill should have on. Pick the skill, then a set, or start one empty or from what's on now.", () => _beltEditor.Top, () => Tab(5)),
                new TourStep("Name and save", "Name it and [b]Save set[/b] (a * means unsaved changes). It shows how many steps use it. [b]Put it on now[/b] equips it straight away.", () => _beltEditor.NameRow, () => Tab(5)),
                new TourStep("Slots", "For each slot: what to put in (or leave as is), what's on now (yellow where the set would change it), how many you have, and for consumables a refill amount. When a refilled item runs out mid-step, the queue takes more from the bank or makes it first, then carries on.", () => _beltEditor.Grid, () => Tab(5)),
                new TourStep("Use it", "On Add a step, pick the set on the [b]Toolbelt[/b] row. It goes on when the step starts. Options has the switch for putting gear on.", null, () => Tab(5)),
            }),
            ("Slayer", new[]
            {
                new TourStep("Masters", "Every slayer master's current task, kills so far, and what extending or rerolling costs. Click a master to work with their task.", () => _slayer.Table, () => Tab(6)),
                new TourStep("The picked master", "Extend or reroll the task now, fight it outside the queue, have Course extend this master's tasks by rule, or switch the game's own Auto Slayer.", () => _slayer.Buttons, () => Tab(6)),
                new TourStep("Rules", "What a [b]Slayer tasks[/b] step does by itself: never spend coins below the reserve, always reroll monsters you list, reroll tasks in areas you can't enter, and (if you tick it) follow these rules even outside a Slayer tasks step.", () => _slayer.Rules, () => Tab(6)),
                new TourStep("Slayer tasks step", "On Add a step pick Combat, then Slayer tasks. It fights the highest master's task it can, moves to the next when one is done, and stops after the number of tasks you set. With the gauntlet option on (Options, Gear and combat) it wears your slayer gauntlet.", null, () => Tab(6)),
            }),
            ("History", new[]
            {
                new TourStep("What happened", "Every step started, finished or skipped, food eaten, gear changed, newest first. Each day folds: click it. Today and yesterday start open. Yellow lines need a look: click one to mark it seen. The tab shows how many are left.", () => _history, () => Tab(3)),
                new TourStep("Filter and copy", "[b]Highlight[/b] picks what turns yellow (skips, pauses, things that didn't work, running out, the queue finishing). [b]Mark all seen[/b] clears the count. Show only highlighted lines, open or fold every day, and copy what's shown for a bug report.", () => historyTop, () => Tab(3)),
                new TourStep("How much to keep", "Each character keeps the last 500, 2,000 or 10,000 lines. [b]Clear[/b] clears days before today, days older than a week, or all of it.", () => _historyClear.GetParent() as Control, () => Tab(3)),
            }),
            ("Options", new[]
            {
                new TourStep("Sections", "Options are in five sections. Pick one on the left. Settings that depend on another sit under it and dim when it's off.", () => _optNav[0].GetParent() as Control, () => Opt(0)),
                new TourStep("Queue", "Start over when it ends, take finished steps off, pause when the bank is full, make more when a step runs out of ingredients, and a sound and taskbar flash when it needs you.", () => _optPages[0], () => Opt(0)),
                new TourStep("Gear and combat", "Put on each step's gear when it starts. Under it: the default combat loadout, the slayer gauntlet, light for dark areas and prayer points. And more ammo when it runs out.", () => _optPages[1], () => Opt(1)),
                new TourStep("Thieving and agility", "Best XP gear, and food: keeps the bonus food (sushi, soup) on and heals with plain food before a failure could knock you out, at the HP you set.", () => _optPages[2], () => Opt(2)),
                new TourStep("Food", "In fights: keep the fight's bonus food on and heal with plain food, heal when a hit could knock you out (or only below an HP %), and switch food when it runs out. Then what fights, thieving and agility share: the eating order, what a step does when healing food runs out (Make more shows what it would make and how), and your food list, which folds by group; untick a food to keep it out.", () => _optPages[3], () => Opt(3)),
                new TourStep("Display", "The small panel that shows the current step while the queue runs, and the Queue button on the game's skill and combat pages.", () => _optPages[4], () => Opt(4)),
            }));
    }

    public void SetKeyLabel(string key) => _win.CloseText = key.Length > 0 ? $"Close ({key})" : "Close";
    public void Toggle() => _win.Toggle();
    public void Open() => _win.Open();

    /// <summary>The goal of the step last added here, for <see cref="QuickAdd"/>.</summary>
    StepGoal? _lastGoal;

    /// <summary>
    /// Adds a step for this action to the end of the queue without opening the window (Shift+click on the game pages'
    /// Queue button): the last added step's goal where it fits, with an amount from where you are now. Returns what it
    /// added; "" when the action needs a look first (nothing picked, locked, a step being edited) and the form opened.
    /// </summary>
    public string QuickAdd(ActionRef r)
    {
        if (KitGame.Current is not Game game || _editing >= 0 || r.Target.Length == 0) { AddFrom(r); return ""; }
        _do.Fill(game);
        _do.Show(r);
        ClearMore();
        OnActionPicked();
        if (_do.Selected is not { } picked || picked.Entity != r.Entity || picked.Target != r.Target) { AddFrom(r); return ""; }
        if (_lastGoal is { } last && _goal.GetItemIndex((int)last.Goal) >= 0)
        {
            if (SelectedGoal != last.Goal) { SelectGoal(last.Goal); RefreshTargets(); Suggest(); }
            // These amounts mean the same for any action; a level or a bank count starts from yours.
            if (last.Goal is Goal.MoreItems or Goal.Times or Goal.Minutes) _amount.Value = last.Amount;
        }
        UpdateSummary();
        if (_addBlocked || _addOpens != null || BuildStep() is not { } step)
        {
            _win.Open();
            _tabPinned = true;
            ShowTab(0);
            return "";
        }
        int where = _where.Selected;
        _where.Select(0);   // the end
        try { AddStep(); }
        finally { _where.Select(where); }
        return $"Added {Queue.Label(step)}, {step.GoalText()}";
    }

    /// <summary>Opens the Add a step tab with this action picked (the Queue button on the game's skill pages).</summary>
    public void AddFrom(ActionRef r)
    {
        _win.Open();
        if (_editing >= 0) StopEditing();
        _tabPinned = true;
        ShowTab(0);
        if (KitGame.Current is not Game game) return;
        _do.Fill(game);
        _do.Show(r);
        OnActionPicked();
    }

    /// <summary>Opens the planner on an item (sent by another mod, such as Spyglass). Item id: local or full.</summary>
    public void PlanFor(string item, int amount)
    {
        _win.Open();
        _tabPinned = true;
        ShowTab(1);
        if (_planItem.SelectedId == null || _planItem.SelectedId != Catalog.Local(item)) FillPlanItems();
        _planItem.Select(Catalog.Local(item));
        _planMode.Select(0);
        _planAmount.Value = Math.Max(1, amount);
        MakePlan();
    }

    // ---- building blocks ----

    VBoxContainer Panel(int index)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", Visible = index == 0 };
        var box = new VBoxContainer();
        card.AddChild(box);
        _panels[index] = card;
        _win.Body.AddChild(card);
        return box;
    }

    static Label Field(string text)
    {
        var l = Kit.Label(text, null, 13, "Dim");
        l.CustomMinimumSize = new Vector2(82, 0);
        return l;
    }

    static Label Wrapped(string text)
    {
        var l = Kit.Label(text, null, 12, "Dim");
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(860, 0);
        return l;
    }

    static VBoxContainer Column(params Control[] items)
    {
        var v = new VBoxContainer();
        foreach (Control c in items) v.AddChild(c);
        return v;
    }

    CheckBox Option(string text, Func<QueueState, bool> get, Action<QueueState, bool> set)
    {
        var c = new CheckBox { Text = text };
        c.Toggled += on => _queue.SetOption(s => set(s, on));
        c.SetMeta("opt", text);
        _options.Add((c, get));
        return c;
    }
    readonly List<(CheckBox Box, Func<QueueState, bool> Get)> _options = new();

    static Tree MakeTable(string[] titles, int[] widths, int iconCol, int minHeight, int[]? expandCols = null, int[]? ratios = null)
    {
        var t = new Tree
        {
            Columns = titles.Length,
            ColumnTitlesVisible = true,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, minHeight),
        };
        for (int c = 0; c < titles.Length; c++)
        {
            t.SetColumnTitle(c, titles[c]);
            t.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
            t.SetColumnCustomMinimumWidth(c, widths[c]);
            t.SetColumnExpand(c, expandCols?.Contains(c) ?? c < 2);
            if (ratios != null) t.SetColumnExpandRatio(c, ratios[c]);
        }
        return t;
    }

    void ShowTab(int which)
    {
        _tab = which < 0 ? _tab : which;
        for (int i = 0; i < _panels.Length; i++)
        {
            _panels[i].Visible = i == which;
            _tabs[i].SetPressedNoSignal(i == which);
        }
        _foldTabs.Visible = which >= 0;
        _win.SetPage(which < 0 ? "list" : which == 4 ? $"tab4.{_optPage}" : $"tab{which}");
        if (which == 1) { if (_planItem.SelectedId == null) FillPlanItems(); else MakePlan(); }
        if (which == 2) RefreshSaved();
        if (which == 3) RefreshHistory(force: true);
        if (which == 4) RefreshOptions();
        if (which == 5) _beltEditor.Refresh();
        if (which == 6) _slayer.Refresh();
        if (which == 7) _mastery.Refresh();
        if (which == 0) RefreshTargets();   // picks up gear and option changes made on other tabs
    }

    Button _undo = null!, _foldTabs = null!;
    PopupMenu? _rowMenu;
    Label _stepHint = null!;

    void WithStep(Action<int> act)
    {
        if (_selected >= 0 && _selected < _queue.State.Steps.Count) act(_selected);
    }

    void OnOpened()
    {
        Game? game = KitGame.Current;
        if (game != null)
        {
            _do.Fill(game);
            _idle.Fill(game);
            _idle.Show(_queue.State.Idle);
            PlanData.Get(_queue.Folder, _queue.Log);   // start loading the planner data early
        }
        ShowTab(_queue.State.Running && !_tabPinned ? -1 : _tab);
        if (game != null && _editing < 0 && _goal.ItemCount == 0) OnActionPicked(); else RefreshTargets();
        Rebuild();
    }

    // ---- add or edit a step ----
    //
    // Every choice narrows the next: the action decides which goals make sense, the goal decides what the
    // picker lists (only that action's products and drops, or only the skills it trains), and the amount
    // starts from where you are now. The line under the form says what the step will do before it is added.

    Goal SelectedGoal => _do.IsBank ? Goal.BankCount : _goal.Selected < 0 ? Goal.Minutes : (Goal)_goal.GetItemId(_goal.Selected);

    void SelectGoal(Goal g)
    {
        int i = _goal.GetItemIndex((int)g);
        if (i >= 0) _goal.Select(i);
    }

    static bool IsDungeon(Game game, ActionRef a) =>
        a.Area.Length > 0 && a.Area == a.Target && Catalog.Skills(game).Any(s => s.Id == a.Entity);

    /// <summary>The goals that make sense for the picked action, most useful first.</summary>
    List<(Goal Goal, string Text)> GoalsFor(Game game, ActionRef? a)
    {
        var list = OwnGoalsFor(game, a);
        if (a == null) return list;
        // Goals about what you have fit any action (Slayer Coins while fighting, GP while thieving).
        if (Uses(game, a) is not { Count: 0 }) list.Add((Goal.ItemLeft, GoalName(Goal.ItemLeft)));   // not for one that uses nothing up
        if (list.All(x => x.Goal != Goal.Gold)) list.Add((Goal.Gold, GoalName(Goal.Gold)));
        list.Add((Goal.Currency, GoalName(Goal.Currency)));
        return list;
    }

    List<(Goal Goal, string Text)> OwnGoalsFor(Game game, ActionRef? a)
    {
        var list = new List<(Goal Goal, string Text)>();
        if (a == null) return list;
        // A planned "until you observe" step keeps its goal while edited (it can't be made by hand).
        if (EditingStep is { Goal: Goal.Observed } obs && obs.Action.Target == a.Target)
            list.Add((Goal.Observed, $"I observe {obs.ItemName}"));
        if (_do.IsSlayer)
        {
            list.Add((Goal.Times, "this many tasks are done"));
            list.Add((Goal.Level, "a skill reaches"));
            list.Add((Goal.Minutes, "time passes"));
            return list;
        }
        if (_do.IsTech)
        {
            list.Add((Goal.Technique, "the technique reaches level"));
            list.Add((Goal.Level, "a skill reaches"));
            list.Add((Goal.Minutes, "time passes"));
            return list;
        }
        if (_do.IsMastery)
        {
            list.Add((Goal.MasteryRank, "the guild reaches rank"));
            list.Add((Goal.Minutes, "time passes"));
            return list;
        }
        if (_do.IsBest)
        {
            if (_do.IsGold) list.Add((Goal.Gold, "I have this much GP"));
            if (!_do.IsAny) list.Add((Goal.Level, "a skill reaches"));
            list.Add((Goal.Minutes, "time passes"));
            return list;
        }
        if (Catalog.Outputs(game, a).Count > 0)
        {
            list.Add((Goal.BankCount, "the bank holds"));
            list.Add((Goal.MoreItems, "I gain"));
        }
        list.Add((Goal.Level, "a skill reaches"));
        // An agility course: the technique its paths train (Evade trains Evading).
        if (Finesse.CourseTechniques(game, a).Count > 0) list.Add((Goal.Technique, "a technique reaches"));
        // Hunting an animal: its own journal level.
        if (Hunting.Animal(game, a) != null) list.Add((Goal.JournalLevel, "its journal reaches"));
        // Studying a constellation: its knowledge, or enough of it for the next minor node.
        if (Queue.Constellation(game, a) != null)
        {
            list.Add((Goal.MinorNodes, "it can unlock minor node"));
            list.Add((Goal.Knowledge, "it has this much knowledge"));
        }
        list.Add((Goal.Times, Step.TimesGoalLabel(IsDungeon(game, a), Gear.IsCombat(game, a.Entity))));
        list.Add((Goal.Minutes, "time passes"));
        if (IsDungeon(game, a)) list.Add((Goal.UntilStops, "the dungeon run ends"));
        else if (Catalog.NeedsInput(game, a)) list.Add((Goal.UntilStops, "materials run out"));
        return list;
    }

    void FillGoals(Game game, Goal? want = null)
    {
        Goal? keep = want ?? (_goal.ItemCount > 0 ? SelectedGoal : null);
        var goals = GoalsFor(game, _do.Selected);
        _goal.Clear();
        foreach (var (g, text) in goals) _goal.AddItem(text, (int)g);
        if (_goal.ItemCount == 0) return;
        // Editing a step with a goal its action isn't offered (from a pasted code): it keeps it.
        if (_loading && want is Goal own && _goal.GetItemIndex((int)own) < 0) _goal.AddItem(GoalName(own), (int)own);
        if (keep is Goal k && _goal.GetItemIndex((int)k) >= 0) SelectGoal(k);
        else _goal.Select(0);
    }

    void OnActionPicked()
    {
        Game? game = KitGame.Current;
        if (game != null && !_do.IsBank) FillGoals(game, _do.IsTech ? Goal.Technique : _do.IsBest ? Goal.Level : null);
        if (game != null) ActionChanged(game);
        RefreshTargets();
        DropRepeats();
        Suggest();
    }

    /// <summary>Fills the target picker and shows only the fields the goal uses, in an order that reads as a sentence.</summary>
    void RefreshTargets(string? select = null)
    {
        // Sell and Open from bank read "sell/open [item] keep [n]".
        bool sell = _do.IsBank;
        Goal g = SelectedGoal;
        Game? game = KitGame.Current;
        ActionRef? a = _do.Selected;

        // "Only N left" starts from what the action uses; when it uses nothing, the item is yours to choose.
        _target.AutoSelect = sell || g != Goal.ItemLeft;
        string? leftWas = _leftFor;
        _leftFor = !sell && g == Goal.ItemLeft && a != null ? ActionKey(a) : null;

        _goal.Visible = !sell && _goal.ItemCount > 0;
        _untilLabel.Text = _do.IsOpen ? "Open" : _do.IsBury ? "Bury" : sell ? "Sell" : "Until";
        _keep.Visible = sell;
        _keep.Text = _do.IsBury ? "until" : "keep";
        bool timed = !sell && g == Goal.Minutes;
        _amount.Visible = !timed && (sell || g is not (Goal.UntilStops or Goal.Observed or Goal.MasteryRank));
        _hours.Visible = _minutes.Visible = timed;
        bool courseTech = !sell && g == Goal.Technique && !_do.IsTech;
        _target.Visible = sell || g is Goal.BankCount or Goal.MoreItems or Goal.Level or Goal.MasteryRank or Goal.ItemLeft or Goal.Currency || courseTech;
        string unit = _do.IsBury ? "points" : sell ? "" : g switch { Goal.Minutes => "min", Goal.Times => Step.TimesUnit(_do.IsSlayer, a != null && game != null && IsDungeon(game, a)), Goal.Gold => "GP", Goal.Knowledge => "knowledge", _ => "" };
        _amount.Format = Kit.SpinText(g is Goal.Level or Goal.Technique or Goal.JournalLevel && !sell ? "level" : "", unit);
        // Room for the number beside a long unit ("12,500 points", "400 knowledge").
        _amount.CustomMinimumSize = new Vector2(unit.Length > 5 ? 200 : 130, 0);
        // "sell [item] keep [n]", "a skill reaches [skill] [level n]", "a technique reaches [technique] [level n]", "the bank holds [n] [item]"
        bool targetFirst = sell || g is Goal.Level or Goal.MasteryRank || courseTech;
        _goalRow.MoveChild(_target.Button, targetFirst ? 2 : 6);

        if (game != null && sell)
        {
            string? cur = select ?? _target.SelectedId;
            _target.Placeholder = _do.IsOpen ? "Choose a chest or pack in the bank" : _do.IsBury ? "Choose bones in the bank" : "Choose an item in the bank";
            _target.SetItems(_do.IsBury ? BonePicks(game) : BankPicks(game, _do.IsOpen), _do.IsBury ? cur ?? PrayerCare.AnyBones : cur);
        }
        else if (game != null && a != null && g == Goal.Level)
        {
            string? cur = select ?? _target.SelectedId;
            var skills = Catalog.LevelSkills(game, a.Entity)
                .Select(e => new PickItem(e.Id, e.DisplayName.ToString(), e.Icon, Note: $"level {Queue.Level(game, e.Id)}")).ToList();
            _target.Placeholder = "Choose a skill";
            _target.SetItems(skills, skills.Any(x => x.Id == cur) ? cur : skills.FirstOrDefault()?.Id);
            _target.Disabled = skills.Count <= 1;
        }
        else if (game != null && a != null && g == Goal.MasteryRank && Mastery.Guild(game, a.Entity) is { } guild)
        {
            // The ranks still to reach, with the points each needs.
            string? cur = select ?? _target.SelectedId;
            var ranks = Mastery.Ranks(guild).Where(r => guild.GetPointsForRank(r) > guild.CurrentPoints)
                .Select(r => new PickItem(r.Id, r.DisplayName.ToString(), null, Note: $"{guild.GetPointsForRank(r):N0} points")).ToList();
            _target.Placeholder = ranks.Count == 0 ? "Every rank reached" : "Choose a rank";
            _target.SetItems(ranks, ranks.Any(x => x.Id == cur) ? cur : ranks.FirstOrDefault()?.Id);
        }
        else if (game != null && a != null && courseTech)
        {
            string? cur = select ?? _target.SelectedId;
            var techs = Finesse.CourseTechniques(game, a)
                .Select(t => new PickItem(t.Technique.Id, t.Technique.DisplayName.ToString(), t.Technique.Icon, Note: $"level {t.Experience.Level}")).ToList();
            _target.Placeholder = "Choose a technique";
            _target.SetItems(techs, techs.Any(x => x.Id == cur) ? cur : techs.FirstOrDefault()?.Id);
        }
        else if (game != null && a != null && g is Goal.BankCount or Goal.MoreItems)
        {
            string? cur = select ?? _target.SelectedId;
            var picks = Catalog.Outputs(game, a)
                .Select(i => new PickItem(i.Id, i.DisplayName.ToString(), Catalog.ItemIcon(game, i.Id), Note: $"have {Queue.BankCount(game, i.Id):N0}")).ToList();
            // A step saved before this list existed may point at something else; keep it so editing does not lose it.
            // A new step starts from what the action makes instead of carrying over the last pick.
            if (cur != null && IsEdited(a!, cur) && picks.All(x => x.Id != cur) && Catalog.FindItem(game, cur) is { } old)
                picks.Add(new PickItem(old.Id, old.DisplayName.ToString(), old.Icon, true, "not made by this action"));
            _target.Placeholder = "Choose what it makes";
            _target.SetItems(picks, picks.Any(x => x.Id == cur) ? cur : picks.FirstOrDefault()?.Id);
        }
        else if (game != null && a != null && g is Goal.ItemLeft or Goal.Currency)
        {
            string? cur = select ?? _target.SelectedId;
            _target.Placeholder = g == Goal.Currency ? "Choose a currency" : "Choose an item";
            var picks = g == Goal.Currency ? CurrencyPicks(game!, gp: false) : LeftPicks(game!, a!);
            // Another action or goal than before: the last pick was about that one, so start from what this action uses.
            if (g == Goal.ItemLeft && select == null && leftWas != _leftFor && !IsEdited(a!, cur))
            {
                var used = LeftUsed(game!, a!);
                if (used.All(i => i.Id != cur)) cur = used.FirstOrDefault()?.Id;
            }
            if (IsEdited(a!, cur) && EditingStep!.Goal == g) Offer(game!, _target, picks, cur, EditingStep!.ItemName);
            else _target.SetItems(picks, cur);
        }
        if (!(g == Goal.Level && !sell)) _target.Disabled = false;

        bool combat = !sell && game != null && a != null && Gear.IsCombat(game, a.Entity);
        _gearRow.Visible = _combatNote.Visible = combat;
        _lightRow.Visible = combat && game != null && a != null && CombatSetup.LightNeeded(game, a) > 0;
        _prayerRow.Visible = combat;
        _foodRow.Visible = combat;
        bool belted = !sell && !combat && game != null && a != null && !_do.IsBest && Belts.HasToolbelt(game, a.Entity);
        _beltRow.Visible = belted;
        _goldRow.Visible = !sell && _do.IsGold;
        _fundRow.Visible = !sell && _do.IsBest && !_do.IsTech;
        _shortRow.Visible = !sell && game != null && a != null && !_do.IsBest && !_do.IsSlayer
            && Recovery.SetAmount(_ors.Select(o => o.Goal).Prepend(g)) && UsesIngredients(game, a);
        _whenShort.SetItemText(0, $"the default ({(_queue.State.Recover ? "make more" : "wait")})");
        _rewardRow.Visible = false;
        // Sacrificial Anvil, Astral Offerings: a choice for steps that don't count items; Most GP uses the anvil anyway.
        if (!sell && game != null && a != null && !_do.IsGold && !_do.IsTech && !_do.IsMastery && g is not (Goal.BankCount or Goal.MoreItems) && !OrCountsItems)
        {
            var mode = _do.IsBest ? RewardModes.OfSkill(game, a.Entity) : RewardModes.Unlocked(game, a);
            if (mode != null && mode.UnlockRequirements.AreMet)
            {
                _rewardRow.Visible = true;
                _reward.Text = $"Use {RewardModes.Name(mode)}{(_do.IsBest ? " where it applies" : "")}";
                _rewardHint.Text = RewardModes.What(mode);
            }
        }
        if (belted) FillBelt(a!.Entity, _belt.ItemCount > 0 ? SelectedBelt : "");
        if (combat)
        {
            FillGear(game!, _gear.ItemCount > 0 ? SelectedGear : Gear.SkillDefault);
            FillWeapons(game!, _weapon.ItemCount > 0 ? SelectedWeapon : "");
            FillStances(game!, _stance.ItemCount > 0 ? SelectedStance : "");
            FillLight(game!, SelectedLight);
            UpdateCombatNote(game!);
        }

        RefreshMore(game);

        _add.Text = _editing >= 0 ? "Save changes" : "Add step";
        _cancelEdit.Visible = _editing >= 0;
        if (_where is not null) _where.Visible = _editing < 0;

        ActionRef? now = game == null ? null : Starter.Current(game);
        _now.Text = game == null ? "Load a character to pick actions." : "Doing now: " + (now?.Label ?? "nothing");
        UpdateSummary();
    }

    /// <summary>Whether the action uses items it can run out of: a recipe's, an entry cost, a hunt's traps.</summary>
    static bool UsesIngredients(Game game, ActionRef a) =>
        Catalog.NeedsInput(game, a) || (PlanData.Loaded is { } data && Starter.RateFor(game, data, a) is { In.Count: > 0 });

    /// <summary>Starts the amount from where you are now. Skipped while a step is being loaded for editing.</summary>
    void Suggest()
    {
        Game? game = KitGame.Current;
        if (_loading || game == null) { UpdateSummary(); return; }
        Goal g = SelectedGoal;
        string? id = _target.SelectedId;
        if (_do.IsBury) { SetAmount(1, 10_000_000, (int)Math.Min(10_000_000, PrayerCare.Points(game) + 500)); return; }
        if (_do.IsBank) { SetAmount(0, 10_000_000, 0); return; }
        switch (g)
        {
            case Goal.Level or Goal.BankCount or Goal.ItemLeft or Goal.Currency when id == null: UpdateSummary(); break;
            case Goal.Level or Goal.BankCount or Goal.MoreItems or Goal.Times or Goal.Minutes or Goal.Gold or Goal.JournalLevel or Goal.ItemLeft or Goal.Currency:
                var (min, max, value) = AmountFor(game, g, id);
                SetAmount(min, max, value);
                break;
            case Goal.Technique when (_do.SelectedTech ?? (id != null ? Finesse.Technique(game, id) : null)) is { } tech:
                int tl = tech.Experience.Level, tc = tech.Experience.LevelCap;
                SetAmount(Math.Min(tl + 1, tc), tc, Math.Min(tl + 1, tc));
                break;
            case Goal.MinorNodes when _do.Selected is ActionRef sa && Queue.Constellation(game, sa) is { } con:
                int nodes = con.Constellation.MinorNodeUnlockKnowledge.Count;
                SetAmount(1, Math.Max(1, nodes), Math.Min(con.AvailableMinorNodeCount + 1, Math.Max(1, nodes)));
                break;
            case Goal.Knowledge when _do.Selected is ActionRef ka && Queue.Constellation(game, ka) is { } kc:
                // The knowledge that opens the next minor node, or a little more than now past the last one.
                int next = Queue.NodeKnowledge(kc.Constellation, kc.AvailableMinorNodeCount + 1);
                SetAmount(1, 100_000_000, next > 0 ? next : Math.Ceiling(kc.Knowledge) + 1000);
                break;
            default: UpdateSummary(); break;
        }
    }

    /// <summary>A goal's lowest and highest amount and where to start it, from where you are now.</summary>
    (double Min, double Max, double Value) AmountFor(Game game, Goal g, string? id)
    {
        switch (g)
        {
            case Goal.Level when id != null:
                int cur = Queue.Level(game, id), cap = Queue.LevelCap(game, id);
                return (Math.Min(cur + 1, cap), cap, Math.Min(cur + 1, cap));
            case Goal.BankCount when id != null: return (1, 10_000_000, Queue.BankCount(game, id) + 100);
            case Goal.Times when _do.IsSlayer: return (1, 10_000, 5);
            case Goal.Times when _do.Selected is ActionRef run && IsDungeon(game, run): return (1, 10_000_000, 10);
            case Goal.Minutes: return (1, 100_000, 60);
            case Goal.Gold: return (1, 2_000_000_000, Math.Min(2_000_000_000, ShopSource.Gp(game) + 100_000));
            case Goal.Currency when id != null: return (1, 2_000_000_000, Math.Min(2_000_000_000, Money.Have(game, id) + 100));
            // Never more than there is: that would be met at once.
            case Goal.ItemLeft when id != null: return (0, 10_000_000, Math.Min(100, Queue.Owned(game, id) / 2));
            case Goal.JournalLevel when _do.Selected is ActionRef ja && Hunting.Animal(game, ja) is { } jan:
                int jl = jan.JournalEntry.Experience.Level, jc = jan.JournalEntry.Experience.LevelCap;
                return (Math.Min(jl + 1, jc), jc, Math.Min(jl + 1, jc));
            default: return (1, 10_000_000, 100);
        }
    }

    void SyncTimeFromAmount()
    {
        if (_syncingTime) return;
        _syncingTime = true;
        int total = (int)_amount.Value;
        _hours.Value = total / 60;
        _minutes.Value = total % 60;
        _syncingTime = false;
    }

    void SyncAmountFromTime()
    {
        if (_syncingTime) return;
        _syncingTime = true;
        _amount.Value = (int)_hours.Value * 60 + (int)_minutes.Value;
        _syncingTime = false;
        SyncTimeFromAmount();   // 0 h 0 min goes back up to the 1 minute minimum
        UpdateSummary();
    }

    void RaiseAmountToMin()
    {
        if (_amount.Value < _amount.MinValue) _amount.Value = _amount.MinValue;
    }

    /// <summary>The goal amount, never under the box's minimum (it can be while you're still typing).</summary>
    int AmountValue() => (int)Math.Max(_amount.Value, _amount.MinValue);

    void SetAmount(double min, double max, double value)
    {
        _amount.MinValue = min;
        _amount.MaxValue = max;
        _amount.Value = Math.Clamp(value, min, max);
        UpdateSummary();
    }

    /// <summary>Bones in the bank that give prayer points, after "Any bones" (the cheapest per point first).</summary>
    static List<PickItem> BonePicks(Game game)
    {
        var bones = PrayerCare.Bones(game);
        var list = new List<PickItem> { new(PrayerCare.AnyBones, "Any bones, cheapest per point first", null,
            Note: $"{bones.Sum(b => b.Have * b.PointsEach):N0} points in the bank") };
        list.AddRange(bones.Select(b => new PickItem(b.Item.Id, b.Item.DisplayName.ToString(), b.Item.Icon,
            Note: $"have {b.Have:N0}, {b.PointsEach:N0} point{(b.PointsEach == 1 ? "" : "s")} each")));
        return list;
    }

    /// <summary>Bank stacks to sell, or with openable only the chests and packs.</summary>
    List<PickItem> BankPicks(Game game, bool openable = false)
    {
        var list = new List<PickItem>();
        ActionComponent? any = Catalog.AnyAction(game);
        if (any == null) return list;
        foreach (var st in any.Inventory.Stacks)
        {
            if (st.Quantity <= 0 || (openable && !Starter.Openable(st.Item))) continue;
            int n = any.Inventory.GetQuantity(st.Item);
            list.Add(new PickItem(st.Item.Id, st.Item.DisplayName.ToString(), st.Item.Icon, st.IsLocked,
                st.IsLocked ? (openable ? "locked, never opened" : "locked, never sold") : $"have {n:N0}"));
        }
        return list.DistinctBy(x => x.Id).OrderBy(x => x.Text).ToList();
    }

    /// <summary>Says in plain words what the step will do, and anything that will stop it working.</summary>
    void UpdateSummary()
    {
        if (_summary is null || _gearRow is null) return;   // still building the window
        Game? game = KitGame.Current;
        _incomplete = null;
        Step? s = game == null ? null : BuildStep();
        _addOpens = null;
        _addBlocked = false;
        _add.Disabled = s == null;
        _add.Text = _editing >= 0 ? "Save changes" : "Add step";
        if (game == null) { _summary.Text = ""; return; }
        if (s == null)
        {
            _summary.Text = _incomplete ?? (_do.IsOpen ? "Choose a chest or pack to open." : _do.IsBury ? "Choose bones to bury." : _do.IsSell ? "Choose an item to sell." : _do.Selected == null ? "Choose what to do." : "Choose " + (SelectedGoal == Goal.Level ? "a skill." : SelectedGoal == Goal.Technique ? "a technique." : SelectedGoal == Goal.Currency ? "a currency." : "an item."));
            _summary.AddThemeColorOverride("font_color", Kit.Dim);
            return;
        }
        var warn = new List<string>();
        string text = $"{Queue.Label(s)}, {s.GoalText()}";
        if (!s.IsSell && !s.IsOpen && !s.IsBury && !s.IsBest && Finesse.RateNote(game, s.Action) is { Length: > 0 } rate) text += $" ({rate})";
        if (s.IsBury)
        {
            long have = PrayerCare.Points(game);
            var keep = PrayerCare.Needed(game, _queue.State.Steps);
            long inBones = s.Item == PrayerCare.AnyBones ? PrayerCare.PointsInBones(game, keep)
                : PrayerCare.Bones(game, keep).Where(b => b.Item.Id == s.Item).Sum(b => b.Have * b.PointsEach);
            text = have >= s.Amount ? $"You have {have:N0} prayer points already, so it buries nothing."
                : $"Buries {(s.Item == PrayerCare.AnyBones ? "bones, the cheapest per point first," : s.ItemName)} from the bank when it runs until you have {s.Amount:N0} prayer points (you have {have:N0}). Never locked stacks, or bones a step in the queue needs.";
            if (have < s.Amount && have + inBones < s.Amount) warn.Add($"The bones in the bank give {inBones:N0} points, {s.Amount - have - inBones:N0} short, so the step will be skipped.");
        }
        else if (s.IsOpen)
        {
            int have = Queue.BankCount(game, s.Item);
            text = $"Opens {Math.Max(0, have - s.Amount):N0} {s.ItemName} when it runs" + (s.Amount > 0 ? $" and keeps {s.Amount:N0}" : "")
                + ", or what's there by then. Stops when the bank is full.";
            if (_target.Selected?.Dim == true) warn.Add("That bank stack is locked, so nothing will be opened.");
        }
        else if (s.IsSell)
        {
            int have = Queue.BankCount(game, s.Item);
            text = $"Sells {Math.Max(0, have - s.Amount):N0} {s.ItemName} now and keeps {Math.Min(have, s.Amount):N0}.";
            if (_target.Selected?.Dim == true) warn.Add("That bank stack is locked, so nothing will be sold.");
        }
        else
        {
            var belt = _do.Selected is ActionRef sel ? Toolbelt.Missing(game, sel) : new List<Toolbelt.Need>();
            foreach (var n in belt)
            {
                string what = $"{n.Condition.Item.DisplayName} in the {n.Skill} toolbelt";
                if (n.Have > 0) text += $". Puts {what} first (you have {n.Have:N0})";
                else warn.Add($"Needs {what}, and there is none in the bank: get one first.");
            }
            if (_do.Selected is ActionRef need && _queue.SetOf(s) is not null)
            {
                var keep = Toolbelt.Needs(game, need).Where(nb => nb.IsMet).ToList();
                if (keep.Count > 0)
                    text += $". Needs {string.Join(", ", keep.Select(nb => nb.Item.DisplayName.ToString()))} in the {keep[0].Component.Entity.DisplayName} toolbelt: they go back on after the set, so the set can't take them off";
            }
            // Locked only by a toolbelt item the step will put in place is not really locked.
            bool lockedByBeltOnly = belt.Count > 0 && belt.All(n => n.Have > 0) && _do.SelectedChoice?.Key is object key && Toolbelt.OnlyBelt(key);
            if (s.IsGold)
            {
                text += ". Picks what makes the most GP per hour " + s.Funding switch
                {
                    Funding.None => "from actions that use nothing from the bank",
                    Funding.Self => "counting the time to gather the ingredients, gathers them first and never touches your bank stock of them",
                    Funding.BankThenSelf => "using the ingredients in the bank first (counted at their sale value) and gathering more when they run out (counted as time)",
                    _ => "from what you can do with what is in the bank",
                } + ", and switches as you level" + (s.SellOutput ? "; sells what it makes" : "; keeps what it makes (sell it with Hold or by hand)");
                if (RewardModes.AnvilUnlocked(game, s.Action.Entity)) text += "; smithing uses the Sacrificial Anvil (GP straight away, a little more than selling)";
                if (PlanData.Get(_queue.Folder, _queue.Log) == null) warn.Add("The planner's data is not loaded yet, so it cannot rank actions by GP.");
            }
            else if (s.IsBest && !s.IsTech && !s.IsMastery && s.Funding == Funding.Bank)
                text += ". Only what the bank has the ingredients for";
            else if (s.IsBest && !s.IsTech && !s.IsMastery && s.Funding != Funding.Bank)
            {
                text += s.Funding == Funding.None ? ". Only actions that use nothing from the bank"
                    : s.Funding == Funding.BankThenSelf ? ". Uses the ingredients in the bank first and gathers more when they run out; ranks by XP per hour counting the time to gather"
                      + (_queue.State.SelfBuys ? "; buys what no skill makes from the shop" : "")
                    : ". Ranks by XP per hour counting the time to gather the ingredients, gathers them first and never touches your bank stock of them"
                      + (_queue.State.SelfBuys ? "; buys what no skill makes from the shop" : "");
                if (PlanData.Get(_queue.Folder, _queue.Log) == null) warn.Add("The planner's data is not loaded yet, so it cannot rank actions.");
            }
            if (s.IsBest && !s.IsTech && !s.IsMastery) text += TopPicks(game, s);
            if (s.UseRewardMode) text += _do.IsBest ? ". Uses the skill's other mode where it applies (put back after)" : ". " + _reward.Text.Split(':')[0] + " (put back after)";
            else if (!s.IsGold && _do.Selected is ActionRef ra && RewardModes.For(game, ra, out var rr) is { } rm && rr?.CurrentRewardMode != null)
                text += s.CountsItems
                    ? $". Turns {RewardModes.Name(rm)} off while it runs: it would use up what this step counts"
                    : $". Turns {RewardModes.Name(rm)} off while it runs (tick it above to keep it)";
            // Locked for you: never queued without what opens it. Steps before it in the queue count (a training
            // step to the level, a study step for the observation).
            if (EditingStep is { Group.Length: > 0 } ge)
                text += $". Part of \"{ge.GroupName}\": its action and place stay, so change its amounts, goal or gear";
            else if ((!s.IsBest || s.Action.Target == Starter.BestTarget) && !s.IsSlayer && !lockedByBeltOnly && Opener.IsShut(game, s.Action))
            {
                int at = _editing >= 0 ? _editing : InsertAt();
                string left = Opener.Uncovered(game, s.Action, _queue.State.Steps.Take(at));
                if (left.Length > 0)
                {
                    List<Step>? open = Opener.Steps(game, s.Action);
                    if (open is { Count: > 0 })
                    {
                        _addOpens = open;
                        _add.Text = (_editing >= 0 ? "Save" : "Add") + $" with {open.Count} step{(open.Count == 1 ? "" : "s")} that open it";
                        warn.Add($"Locked: {left}. It goes in after {string.Join(", ", open.Select(o => $"{Queue.Label(o)} {o.GoalText()}"))}.");
                    }
                    else
                    {
                        _addBlocked = true;
                        _add.Disabled = true;
                        warn.Add($"Locked: {left}. Course can't plan the way there (a quest, or an item you need), so it can't be added until it opens.");
                    }
                }
            }
            if (s.Goal == Goal.Level && Queue.Level(game, s.Skill) >= s.Amount)
                warn.Add($"{s.SkillName} is already level {Queue.Level(game, s.Skill)}, so this step would be skipped.");
            if (s.Goal == Goal.BankCount && Queue.BankCount(game, s.Item) >= s.Amount)
                warn.Add($"The bank already holds {Queue.BankCount(game, s.Item):N0} {s.ItemName}, so this step would be skipped.");
            foreach (StepGoal bank in s.Goals.Where(x => x.Goal == Goal.BankCount))
            {
                // Right behind the item it counts, as other goals can follow.
                string counted = $"{bank.Amount:N0} {bank.ItemName} in the bank";
                int after = text.IndexOf(counted, StringComparison.Ordinal);
                if (after >= 0) text = text.Insert(after + counted.Length, $" (have {Queue.BankCount(game, bank.Item):N0})");
            }
            if (PlanData.Loaded is { } sd && Queue.Shortfall(game, sd, s) is { Count: > 0 } sf)
                warn.Add($"Not enough {string.Join(" or ", sf.Select(x => x.Name))} in the bank for all of it (it needs {string.Join(", ", sf.Select(x => $"{x.Need:N0} {x.Name}, you have {x.Have:N0}"))}), "
                    + (Recovery.On(s, _queue.State.Recover) ? "so it makes more when it runs out." : "so the step stops when it runs out. Once it's added, right-click it and pick Make what it needs first."));
            if (s.Goal == Goal.JournalLevel && Hunting.Animal(game, s.Action) is { } shunt)
            {
                var jx = shunt.JournalEntry.Experience;
                text += $" (journal level {jx.Level} now)";
                double jrate = Hunting.JournalXpPerHour(game, shunt);
                if (jx.Level >= s.Amount) warn.Add($"Its journal is already level {jx.Level}, so this step would be skipped.");
                else if (jrate > 0)
                    text += $". About {Duration(Math.Max(0, jx.Table.GetXpForLevel(Math.Min(s.Amount, jx.LevelCap)) - jx.Xp) / jrate)} at {jrate:N0} journal XP an hour";
            }
            if (s.Goal == Goal.Technique && Finesse.Technique(game, s.Item) is { } stech && stech.Experience.Level >= s.Amount)
                warn.Add($"{s.ItemName} is already level {stech.Experience.Level}, so this step would be skipped.");
            if (s.Goal is Goal.Knowledge or Goal.MinorNodes && Queue.Constellation(game, s.Action) is { } scon)
            {
                int knowNeed = s.Goal == Goal.Knowledge ? s.Amount : Queue.NodeKnowledge(scon.Constellation, s.Amount);
                text += $" ({scon.Knowledge:N0} knowledge now" + (s.Goal == Goal.MinorNodes && knowNeed > 0 ? $", node {s.Amount} opens at {knowNeed:N0}" : "") + ")";
                if (knowNeed < 0) warn.Add($"{s.ItemName} has {scon.Constellation.MinorNodeUnlockKnowledge.Count} minor nodes, so this step would be skipped.");
                else if (scon.Knowledge >= knowNeed) warn.Add($"{s.ItemName} has that much knowledge already, so this step would be skipped.");
                if (s.Goal == Goal.MinorNodes) text += ". You unlock the node yourself on the Astrology page; the step stops once you can";
            }
            if (s.IsMastery && Mastery.Guild(game, s.Action.Entity) is { } mg)
            {
                // Points now and the time to the rank, the first few tasks it will do, and the ones that need the player.
                string mEnt = s.Action.Entity;
                text += $" ({mg.CurrentPoints:N0} points now";
                if (s.Goal == Goal.MasteryRank)
                {
                    if (Mastery.HoursTo(game, mEnt, s.Item, s.Funding) is double mHours)
                    {
                        double mGather = Mastery.GatherTo(game, mEnt, s.Item, s.Funding);
                        if (mHours > 0) text += $", about {Duration(mHours)} of tasks to go" + (mGather * 60 >= 1 ? $", {Duration(mGather)} of it gathering" : "");
                    }
                    else if (Mastery.ShortOf(game, mEnt, s.Item, s.Funding) is double mShort && mShort > 0)
                        text += $"; the tasks Course can time fall {mShort:N0} point{(mShort == 1 ? "" : "s")} short of it, the rest are yours or untimed";
                }
                text += ")";
                text += s.Funding switch
                {
                    Funding.None => ". Only tasks whose action uses nothing from the bank",
                    Funding.Self => ". Gathers the ingredients itself and never touches your bank stock of them",
                    Funding.BankThenSelf => ". Uses the ingredients in the bank first and gathers more when they run out",
                    _ => ". Only tasks whose action the bank has the ingredients for",
                };
                var mPlan = Mastery.Plan(game, mEnt, s.Funding);
                if (mPlan.Count > 0)
                    text += ". Quickest points first: " + string.Join(", ", mPlan.Take(3).Select((mp, mi) =>
                        $"{mi + 1}. {Mastery.Describe(mp.Task)} ({mp.Points} pt{(mp.Points == 1 ? "" : "s")}" + (Mastery.TimeText(mp) is { Length: > 0 } mTime ? ", " + mTime : "") + ")"));
                else warn.Add("No open task Course can work on with these settings.");
                if (_queue.State.MasteryTune && Catalog.Skills(game).FirstOrDefault(msk => msk.Id == mEnt)?.Actions.Any(mac => Mastery.FishSpot(game, mac.Ref) != null) == true)
                    text += ". Picks the priority fish and bait that help each task (put back after)";
                if (_queue.State.HuntTune && Catalog.Skills(game).FirstOrDefault(msk => msk.Id == mEnt)?.Actions.Any(mac => Hunting.Animal(game, mac.Ref) != null) == true)
                    text += ". Goes trapless or puts on the best trap, and bait for tasks that count only baited catches (put back after)";
                var mYours = Mastery.Yours(game, mEnt);
                if (mYours.Count > 0)
                    text += $". Yours to do ({mYours.Count}): " + string.Join(", ", mYours.Take(4).Select(Mastery.YoursText))
                            + (mYours.Count > 4 ? $" and {mYours.Count - 4} more" : "");
            }
            // Hunting one animal: how it will trap it, the chance, and about how many an hour.
            if (!s.IsBest && _do.Selected is ActionRef hRef && Hunting.Animal(game, hRef) is { } hAnimal)
            {
                if (Hunting.Best(game, hAnimal) is not { } hSet) warn.Add($"No trap for {hAnimal.Animal.DisplayName} in the bank, and trapless isn't unlocked for it: make some in Crafting first.");
                else
                {
                    double hPer = 1 / Math.Max(1e-9, Hunting.Pace(hAnimal, hSet.Chance).Hours);
                    string how = hSet.Trapless ? "trapless" : $"with {hSet.Trap!.DisplayName}";
                    text += _queue.State.HuntTune
                        ? $". Hunts {how} ({hSet.Chance:P0} to trap, about {hPer:N0} an hour; put back after)"
                        : $". About {1 / Math.Max(1e-9, Hunting.Pace(hAnimal, hAnimal.Stats.TrappingSuccessChance.Value).Hours):N0} an hour with the trap it has on";
                }
            }
            if (_beltRow.Visible && _queue.SetOf(s) is BeltSet bset)
            {
                text += $". Puts on toolbelt set {bset.Name}";
                var refills = bset.Slots.Where(b => b.Refill > 0).Select(b => $"{Catalog.FindItem(game, b.Item)?.DisplayName} up to {b.Refill:N0}").ToList();
                if (refills.Count > 0) text += $" (refills {string.Join(", ", refills)} when they run out)";
                if (!_queue.State.AutoGear) warn.Add("Gear and toolbelt swapping is off in Options, so the set will not be put on.");
            }
            if (_gearRow.Visible)
            {
                string? g = Gear.Wanted(game, _queue.State, s);
                if (!_queue.State.AutoGear) text += ". Loadout swapping is off in Options, so gear stays as it is";
                else if (g == null) text += ". Gear stays as it is";
                else
                {
                    Gear.Choice? c = Gear.Loadouts(game).FirstOrDefault(l => l.Id == g);
                    text += $". Wears {c?.Name ?? g}";
                    if (c is { Unlocked: false }) warn.Add($"Loadout {c.Name} is locked, so gear will not change.");
                }
                if (_queue.State.AutoGear)
                {
                    if (s.Weapon == CombatSetup.Best) text += ", with the best weapon and stance you own for it";
                    else if (s.Weapon.Length > 0) text += $", holding {_weapon.GetItemText(_weapon.Selected)}";
                    if (s.Stance.Length > 0 && s.Weapon != CombatSetup.Best) text += $", {_stance.GetItemText(_stance.Selected)} stance";
                    if (s.Prayers == PrayerCare.Best) text += Messages.HasListener("chart.prayers") ? ", and the prayers Chart finds best" : ", and the strongest prayers for your style (install Chart to try them all)";
                    if (s.Food == "*heal") text += ", eating the biggest heal"; else if (s.Food == "*cheap") text += ", eating the cheapest food per HP"; else if (s.Food == "*best") text += Messages.HasListener("chart.food") ? ", eating the food Chart finds best" : ", food as it is (install Chart for the best food)";
                    if (s.Prayers == PrayerCare.None) text += ", no prayers";
                }
            }
            DescribeMore(game, s, ref text, warn);
            text += ".";
        }
        if (s.IsErrand && s.OnlyIf.Count > 0)
        {
            text = text.TrimEnd('.');
            DescribeMore(game, s, ref text, warn);
            text += ".";
        }
        _summary.Text = warn.Count == 0 ? text : text + "  " + string.Join("  ", warn);
        _summary.AddThemeColorOverride("font_color", warn.Count == 0 ? Kit.Good : Kit.Gold);
    }

    Step? EditingStep => _editing >= 0 && _editing < _queue.State.Steps.Count ? _queue.State.Steps[_editing] : null;

    Step? BuildStep()
    {
        if (_do.IsBank)
        {
            PickItem? item = _target.Selected;
            if (item == null) return null;
            return WithMore(new Step
            {
                Action = _do.IsOpen
                    ? new ActionRef { Entity = Starter.OpenEntity, Label = $"Open from bank: {item.Text}" }
                    : _do.IsBury ? new ActionRef { Entity = PrayerCare.Entity, Label = item.Id == PrayerCare.AnyBones ? "Bury bones" : $"Bury {item.Text}" }
                    : new ActionRef { Entity = Starter.SellEntity, Label = $"Sell from bank: {item.Text}" },
                Goal = Goal.BankCount, Amount = AmountValue(), Item = item.Id, ItemName = item.Text,
            });
        }
        ActionRef? a = _do.Selected;
        if (a == null || _goal.ItemCount == 0) return null;
        bool fight = _gearRow.Visible;
        var s = new Step
        {
            Action = a, Goal = SelectedGoal, Amount = AmountValue(),
            Gear = fight ? SelectedGear : Gear.SkillDefault, Weapon = fight ? SelectedWeapon : "", Stance = fight ? SelectedStance : "", Light = fight && _lightRow.Visible ? SelectedLight : "", Prayers = fight ? SelectedPrayers : "", Food = fight ? SelectedFood : "",
            Belt = _beltRow.Visible ? SelectedBelt : "",
            SellOutput = !_goldRow.Visible || _sellOut.ButtonPressed,
            Funding = _fundRow.Visible ? (Funding)Math.Max(0, _funding.Selected) : Funding.Bank,
            UseRewardMode = _rewardRow.Visible && _reward.ButtonPressed,
            WhenShort = _shortRow.Visible ? (WhenShort)Math.Max(0, _whenShort.Selected) : WhenShort.Default,
        };
        if (s.Goal is Goal.Level or Goal.BankCount or Goal.MoreItems or Goal.MasteryRank or Goal.ItemLeft or Goal.Currency)
        {
            PickItem? t = _target.Selected;
            if (t == null) return null;
            if (s.Goal == Goal.Level) { s.Skill = t.Id; s.SkillName = t.Text; }
            else { s.Item = t.Id; s.ItemName = t.Text; }
        }
        if (s.Goal == Goal.Observed && EditingStep is { } was)
        {
            s.Item = was.Item;
            s.ItemName = was.ItemName;
            s.Opens = was.Opens;
            s.Amount = was.Amount;
        }
        if (s.Goal == Goal.Technique)
        {
            if (_do.SelectedTech is { } tech)
            {
                s.Item = tech.Technique.Id;
                s.ItemName = tech.Technique.DisplayName.ToString();
            }
            else if (_target.Selected is PickItem t)
            {
                s.Item = t.Id;
                s.ItemName = t.Text;
            }
            else return null;
        }
        if (s.Goal is Goal.Knowledge or Goal.MinorNodes)
        {
            if (KitGame.Current is not Game bg || Queue.Constellation(bg, a) is not { } con) return null;
            s.Item = a.Target;
            s.ItemName = con.Constellation.DisplayName.ToString();
        }
        return WithMore(s);
    }

    void AddStep()
    {
        // Check again against the queue as it is now: steps may have moved or finished since the line was written.
        var shown = (_addOpens?.Count ?? 0, _addBlocked);
        UpdateSummary();
        if ((_addOpens?.Count ?? 0, _addBlocked) != shown) return;   // the button and the line now say what it will do
        Step? s = BuildStep();
        if (s == null || _addBlocked) return;
        List<Step> opens = _addOpens?.Select(o => o.Copy()).ToList() ?? new();
        if (_editing >= 0 && _editing < _queue.State.Steps.Count)
        {
            int at = _editing;
            Step was = _queue.State.Steps[at];
            if (was.Group.Length > 0)
            {
                // In a group the action and its place stay; amounts, goal and gear can change.
                s.Action = was.Action;
                s.Group = was.Group;
                s.GroupName = was.GroupName;
                opens.Clear();
            }
            else if (opens.Count > 0) Queue.AsGroup(opens.Append(s), $"{Queue.Label(s)}, {s.GoalText()}");
            StopEditing();
            _queue.Replace(at, s);
            if (opens.Count > 0) _queue.Insert(at, opens);
            _selStep = s;
            return;
        }
        _lastGoal = s.First.Copy();
        int to = InsertAt();
        _queue.Insert(to, Queue.AsGroup(opens.Append(s), $"{Queue.Label(s)}, {s.GoalText()}"));
        _selStep = s;
        ClearMore();
        RefreshTargets();
    }

    void Edit(int i)
    {
        Game? game = KitGame.Current;
        if (game == null || i < 0 || i >= _queue.State.Steps.Count) return;
        Step s = _queue.State.Steps[i];
        if (s.IsShop) { _stepHint.Text = "Shop steps can't be edited: remove it and plan the item again."; return; }
        _stepHint.Text = "drag rows to reorder, double-click to edit";
        _editing = i;
        _tabPinned = true;
        ShowTab(0);
        _loading = true;
        try
        {
            _do.Fill(game);
            _do.Show(s.Action);
            if (!s.IsSell && !s.IsOpen && !s.IsBury) FillGoals(game, s.Goal);
            LoadMore(s);
            FillGear(game, s.Gear);
            for (int p = 0; p < _prayers.ItemCount; p++) if (_prayers.GetItemMetadata(p).AsString() == s.Prayers) _prayers.Select(p);
            for (int p = 0; p < _food.ItemCount; p++) if (_food.GetItemMetadata(p).AsString() == s.Food) _food.Select(p);
            FillWeapons(game, s.Weapon);
            FillStances(game, s.Stance);
            FillLight(game, s.Light);
            if (!s.IsSell && !s.IsOpen && !s.IsBury) FillBelt(s.Action.Entity, s.Belt);
            _sellOut.ButtonPressed = s.SellOutput;
            _funding.Select((int)s.Funding);
            _whenShort.Select((int)s.WhenShort);
            _reward.ButtonPressed = s.UseRewardMode;
            RefreshTargets(s.Goal == Goal.Level ? s.Skill : s.Item);
            _amount.MinValue = 0;
            _amount.MaxValue = Math.Max(10_000_000, s.Amount);   // a GP goal can be over 10 million
            _amount.Value = s.Amount;
        }
        finally { _loading = false; }
        RefreshTargets();
    }

    /// <summary>Where a new step goes: the end, after the selected step, or the top (Add a step's choice, or Plan's).</summary>
    int InsertAt(OptionButton? pick = null)
    {
        int n = _queue.State.Steps.Count;
        int at = (pick ?? _where).Selected switch
        {
            1 when _selectedGroup.Length > 0 => _queue.GroupRows(_selectedGroup).LastOrDefault(n - 1) + 1,
            1 when _selected >= 0 && _selected < n => _selected + 1,
            2 => 0,
            _ => n,
        };
        return Queue.Snap(_queue.State.Steps, at, up: false);   // never inside a group
    }

    void StopEditing()
    {
        _editing = -1;
        ClearMore();
        RefreshTargets();
    }

    // ---- plan an item ----

    void FillPlanItems()
    {
        Game? game = KitGame.Current;
        PlanData? data = PlanData.Get(_queue.Folder, _queue.Log);
        if (game == null) return;
        if (data == null) { _planNote.Text = $"Planner data: {PlanData.State}. It comes from {PlanData.Url} and is kept for offline use."; return; }
        // Every item: made by a skill, dropped by a monster, from Farming or Ranching, or (dimmed) none of those.
        var makeable = new HashSet<string>(data.Rates.SelectMany(r => r.Out.Select(o => o.Item)));
        // Short id to the game's id, once (it searched every item for every item).
        var fullOf = Catalog.Items(game).GroupBy(i => Catalog.Local(i.Id)).ToDictionary(g => g.Key, g => g.First().Id);
        var picks = data.Items.OrderBy(kv => kv.Value)
            .Select(kv =>
            {
                string? full = fullOf.TryGetValue(kv.Key, out string? f) ? f : null;
                string? note = makeable.Contains(kv.Key) ? null
                    : Catalog.MonsterFor(game, kv.Key) != null ? "monster drop"
                    : full != null && Catalog.PassiveSource(game, full) is string p ? p.Replace("the ", "")
                    : "quest, shop or chest only";
                return new PickItem(kv.Key, kv.Value, full == null ? null : Catalog.ItemIcon(game, full), note == "quest, shop or chest only", note ?? "");
            }).ToList();
        _planItem.SetItems(picks);
        MakePlan();
    }

    void MakePlan()
    {
        _planTable.Clear();
        _plan = new();
        _planAdd.Disabled = true;
        _planAdd.Text = "Add these steps to the queue";
        _planTotal.Text = _planKey.Text = "";
        _planNote.AddThemeColorOverride("font_color", Kit.Dim);
        Game? game = KitGame.Current;
        PlanData? data = PlanData.Get(_queue.Folder, _queue.Log);
        if (game == null || data == null || _planItem.SelectedId == null)
        {
            TreeItem empty = _planTable.CreateItem(_planTable.CreateItem());
            empty.SetText(0, game == null ? "Load a character to plan."
                : data == null ? "The planner's data is still loading. It downloads once a day; try again in a moment."
                : "Choose an item above to see every step that gets it, ingredients first.");
            empty.SetCustomColor(0, Kit.Dim);
            for (int c = 0; c < 4; c++) empty.SetSelectable(c, false);
            if (data != null) _planNote.Text = "";
            _toolsLink.Visible = false;
            _planKey.Visible = false;
            return;
        }

        _planner = new Planner(data, game, selfFunded: _planFrom.Selected == 1, avoid: _queue.State.PlanAvoid);
        bool more = _planMode.Selected == 0;
        int amount = (int)_planAmount.Value;
        _plan = _planner.Plan(_planItem.SelectedId, amount, more);
        _planner.ResolveIds(_plan);
        List<Step> steps = _planner.ToSteps(_plan);

        TreeItem root = _planTable.CreateItem();
        double hours = 0;
        int n = 0;
        bool bring = false, passive = false, shopProblem = false;
        foreach (Step train in steps.Where(s => s.IsBest && s.Goal == Goal.Level))
        {
            TreeItem row = _planTable.CreateItem(root);
            row.SetText(0, $"{++n}. {train.Action.Label} to level {train.Amount}");
            row.SetIcon(0, Kit.Icon(Catalog.ActionIcon(game, train.Action)));
            row.SetText(1, "(levels up first)");
            row.SetCustomColor(0, Kit.Link);
        }
        foreach (Step watch in steps.Where(s => s.Goal == Goal.Observed))
        {
            TreeItem row = _planTable.CreateItem(root);
            row.SetText(0, $"{++n}. {watch.Action.Label} until you observe {watch.ItemName}");
            row.SetIcon(0, Kit.Icon(Catalog.ActionIcon(game, watch.Action)));
            row.SetText(1, watch.Opens != null ? $"(opens {watch.Opens.Label})" : "");
            row.SetText(3, "depends on luck");
            row.SetTooltipText(0, "Observations come at random while you study the constellation. The step ends once you have seen it.");
            row.SetCustomColor(0, Kit.Link);
        }
        foreach (PlanLine l in _plan)
        {
            TreeItem row = _planTable.CreateItem(root);
            if (l.Box.Length > 0)
            {
                row.SetText(0, $"{++n}. Open {l.BoxName} from the bank");
                row.SetIcon(0, Kit.Icon(Catalog.ItemIcon(game, l.Box)));
                row.SetText(1, $"{l.Target:N0} {l.ItemName}");
                row.SetText(2, l.Have.ToString("N0"));
                row.SetText(3, "instant");
                continue;
            }
            if (l.Gold || l.Shop.Length > 0)
            {
                // Earn GP for the shop, then buy: both are queue steps.
                row.SetText(0, l.Gold ? $"{++n}. Most GP: any skill (for the shop)" : $"{++n}. {l.Action!.Label} ({l.Cost})");
                row.SetIcon(0, Kit.Icon(l.Gold ? null : Catalog.ItemIcon(game, Planner.FullIdOf(l))));
                row.SetText(1, l.Gold ? $"{l.Target:N0} GP" : $"{l.Target:N0} {l.ItemName}");
                row.SetText(2, l.Have.ToString("N0"));
                row.SetText(3, l.Gold ? (l.Have >= l.Target ? "ready" : "until you have it") : "instant");
                if (l.Problem.Length > 0) { for (int c = 0; c < 4; c++) row.SetCustomColor(c, Kit.Gold); row.SetTooltipText(0, l.Problem); shopProblem = true; }
                continue;
            }
            string? from = l.Rate == null && !l.Drop ? Catalog.PassiveSource(game, l.Item) : null;
            if (l.Rate == null && from == null && !l.Drop) bring = true;
            if (from != null) passive = true;
            string what = from != null ? $"From {from} (passive): {l.ItemName}"
                : l.Drop && l.Action != null ? $"{++n}. {l.Action.Label} (drops it)"
                : l.Rate == null ? $"Bring {l.ItemName} yourself" + (l.Problem.Contains("avoid") || l.Problem.StartsWith("only ") ? $" ({l.Problem})" : "") : $"{++n}. {l.Rate.Skill}: {l.Rate.Name}";
            row.SetText(0, l.Rate != null && l.Unlock is { Count: > 0 } ? $"{what}  (after opening it)"
                : l.Rate != null && l.LevelNeeded > 0 ? $"{what}  (after training to {l.LevelNeeded})" : what);
            if (l.Problem.Length > 0) row.SetTooltipText(0, l.Problem);
            if (l.Action != null) row.SetIcon(0, Kit.Icon(Catalog.ActionIcon(game, l.Action)));
            else if (l.Rate == null) row.SetIcon(0, Kit.Icon(Catalog.ItemIcon(game, l.Item)));
            row.SetText(1, $"{l.Target:N0} {l.ItemName}");
            row.SetText(2, l.Have.ToString("N0"));
            row.SetText(3, from != null ? (l.Have >= l.Target ? "ready" : "while you play") : l.Drop ? "depends on luck" : l.Rate == null ? "" : Duration(l.Hours));
            if (from != null) for (int c = 0; c < 4; c++) row.SetCustomColor(c, Kit.Link);
            else if (l.Drop) { if (l.Problem.Length > 0) for (int c = 0; c < 4; c++) row.SetCustomColor(c, Kit.Gold); }
            else if (l.Rate == null || (l.Action == null && l.LevelNeeded == 0)) for (int c = 0; c < 4; c++) row.SetCustomColor(c, Kit.Gold);
            hours += l.Hours;
        }
        string mode = more ? $"To get {amount:N0} more" : $"To have {amount:N0}";
        _planTotal.Text = _plan.Count == 0
            ? "You already have enough."
            : $"{mode}: {steps.Count} step{(steps.Count == 1 ? "" : "s")}, about {Duration(hours)} of actions"
              + (steps.Any(x => x.IsBest && x.Goal == Goal.Level) ? ", plus leveling first" : "")
              + (steps.Any(x => x.Goal == Goal.Observed) ? ", plus Astrology until the observation shows up" : "") + ".";
        var key = new List<string>();
        if (passive) key.Add("Blue: comes from Farming, Ranching or the mill while you play; not a queue step.");
        if (bring) key.Add("Yellow: no action makes it, so bring it yourself.");
        if (shopProblem) key.Add("Yellow shop line: can't buy yet; hover it to see why.");
        foreach (PlanLine b in _plan.Where(x => x.PerBatch > 0))
            key.Add($"{b.Rate!.Skill} makes whole batches: once a batch has brewed, all {b.Rate.Batch} of its bottles are worth filling, so {b.ItemName} is planned {b.PerBatch:N0} at a time (a batch with no doubles).");
        if (_planFrom.Selected == 1) key.Add("Gathers everything; your bank stock stays as it is.");
        _planKey.Text = string.Join("  ", key);
        _planKey.Visible = key.Count > 0;
        bool baseRates = !PlanData.Source.StartsWith("your");
        _planNote.Text = LiveRates.Count == 0
            ? $"Using {PlanData.Source}." + (baseRates ? " For your own rates, run the Astrolabe Tools desktop app:" : "")
            : $"Using your own rates for {LiveRates.Skills}, from the game; {PlanData.Source} for the other skills."
              + (baseRates ? " For your own rates there too, run the Astrolabe Tools desktop app:" : "");
        _toolsLink.Visible = baseRates;
        _planAdd.Disabled = steps.Count == 0;
        if (steps.Count > 0) _planAdd.Text = $"Add {steps.Count} step{(steps.Count == 1 ? "" : "s")} to the queue";
    }

    const string ToolsPage = "https://github.com/Astrolabe-Melvor/tools/releases/latest";

    internal static string Duration(double h) =>
        double.IsInfinity(h) || double.IsNaN(h) ? "?" : h < 1.0 / 60 ? "< 1 min" : h < 1 ? $"{Math.Round(h * 60)} min" : h < 48 ? $"{(int)Math.Round(h * 60) / 60} h {(int)Math.Round(h * 60) % 60} min" : $"{h / 24:0.#} days";

    void AddPlan()
    {
        if (_planner == null) return;
        var steps = _planner.ToSteps(_plan);
        if (steps.Count == 0) return;
        int to = InsertAt(_planWhere);
        string item = _planItem.Selected?.Text ?? "the item";
        _queue.Insert(to, Queue.AsGroup(steps, (_planMode.Selected == 0 ? $"Get {(int)_planAmount.Value:N0} more " : $"Have {(int)_planAmount.Value:N0} ") + item));
        _selStep = steps[^1];
        _planNote.Text = $"Added {steps.Count} step{(steps.Count == 1 ? "" : "s")} to the queue.";
        _toolsLink.Visible = false;
        _planNote.AddThemeColorOverride("font_color", Kit.Good);
    }

    // ---- saved and shared ----

    // ---- history and options ----

    IEnumerable<HistoryEntry> ShownHistory() =>
        Enumerable.Reverse(_queue.History).Where(e => _historyShow.Selected != 1 || _queue.Flagged(e));

    void RefreshHistory(bool force = false)
    {
        var shown = (_queue.History.Count, _queue.History.Count > 0 ? _queue.History[^1].Time : default, _historyShow.Selected);
        if (!force && shown == _historyShown && _history.GetRoot() != null) return;   // nothing new: keep the scroll
        // Only new lines since the last look (the usual case while the queue runs): put them in at the top of the list
        // instead of building the whole tree again for every line.
        if (!force && shown.Item3 == _historyShown.Item3 && _history.GetRoot() is { } hroot && _historyRows.Count > 0 && _historyNewest != null)
        {
            int at = _queue.History.FindLastIndex(x => ReferenceEquals(x, _historyNewest));
            if (at >= 0 && at < _queue.History.Count - 1)
            {
                foreach (HistoryEntry e in _queue.History.Skip(at + 1).Where(x => _historyShow.Selected != 1 || _queue.Flagged(x)))
                {
                    string key = e.Time.Date.ToString("yyyy-MM-dd");
                    TreeItem? day = hroot.GetFirstChild();
                    if (day == null || day.GetMetadata(0).AsString() != key)
                    {
                        day = _history.CreateItem(hroot, 0);
                        day.SetMetadata(0, key);
                        day.SetSelectable(0, false);
                        day.Collapsed = _historyOpen.TryGetValue(key, out bool open) && !open;
                    }
                    TreeItem r = _history.CreateItem(day, 0);
                    r.SetMetadata(0, _historyRows.Count);
                    _historyRows.Add(e);
                    r.SetText(0, e.Time.ToString("HH:mm"));
                    r.SetCustomColor(0, Kit.Dim);
                    r.SetText(1, e.Text);
                    LineLook(r, e);
                    DayLook(day);
                }
                _historyShown = shown;
                _historyNewest = _queue.History[^1];
                return;
            }
        }
        _historyShown = shown;
        _historyNewest = _queue.History.Count > 0 ? _queue.History[^1] : null;
        int keep = Array.IndexOf(s_historyKeep, _queue.State.HistoryLimit);
        _historyKeep.Select(keep >= 0 ? keep : 1);

        _history.Clear();
        _historyRows.Clear();
        TreeItem root = _history.CreateItem();
        var days = ShownHistory().GroupBy(e => e.Time.Date).ToList();
        foreach (var day in days)
        {
            string key = day.Key.ToString("yyyy-MM-dd");
            TreeItem d = _history.CreateItem(root);
            d.SetMetadata(0, key);
            d.SetSelectable(0, false);
            foreach (HistoryEntry e in day)
            {
                TreeItem r = _history.CreateItem(d);
                r.SetMetadata(0, _historyRows.Count);
                _historyRows.Add(e);
                r.SetText(0, e.Time.ToString("HH:mm"));
                r.SetCustomColor(0, Kit.Dim);
                r.SetText(1, e.Text);
                LineLook(r, e);
            }
            DayLook(d);
            d.Collapsed = !(_historyOpen.TryGetValue(key, out bool open) ? open : day.Key >= DateTime.Today.AddDays(-1));
        }
        if (days.Count == 0)
        {
            TreeItem r = _history.CreateItem(root);
            r.SetText(1, _historyShow.Selected == 1 ? "Nothing highlighted. Switch Show to Everything to see the rest, or change what Highlight picks." : "Nothing yet. Start the queue and what it does shows up here.");
            r.SetCustomColor(1, Kit.Dim);
        }
    }

    static readonly Color s_seenGold = new(Kit.Gold, 0.5f);

    /// <summary>A line's colour and tooltip: yellow when it needs a look, faded once seen.</summary>
    void LineLook(TreeItem r, HistoryEntry e)
    {
        bool flagged = _queue.Flagged(e), seen = flagged && _queue.Seen(e);
        r.SetCustomColor(1, flagged ? (seen ? s_seenGold : Kit.Gold) : e.Text.StartsWith("Queue") ? Kit.Link : Kit.Text);
        r.SetTooltipText(1, flagged && !seen ? e.Text + "\n(click to mark it seen)" : e.Text);
    }

    /// <summary>A day's line: how many lines, and how many still need a look.</summary>
    void DayLook(TreeItem d)
    {
        var lines = d.GetChildren().Select(c => c.GetMetadata(0).AsInt32()).Where(i => i < _historyRows.Count).Select(i => _historyRows[i]).ToList();
        int look = lines.Count(_queue.NeedsLook);
        DateTime day = lines.Count > 0 ? lines[0].Time.Date : DateTime.Today;
        string name = day == DateTime.Today ? "Today" : day == DateTime.Today.AddDays(-1) ? "Yesterday" : day.ToString("dddd, MMM d");
        d.SetText(1, $"{name}  ({lines.Count:N0} line{(lines.Count == 1 ? "" : "s")}{(look > 0 ? $", {look} need a look" : "")})");
        d.SetCustomColor(1, look > 0 ? Kit.Gold : Kit.Parchment);
    }

    void SeeLine(TreeItem it)
    {
        int i = it.GetMetadata(0).AsInt32();
        if (i < 0 || i >= _historyRows.Count || !_queue.NeedsLook(_historyRows[i])) return;
        _queue.MarkSeen(new[] { _historyRows[i] });
        LineLook(it, _historyRows[i]);
        if (it.GetParent() is TreeItem d) DayLook(d);
        UpdateHistoryBadge();
    }

    /// <summary>The History tab says how many lines need a look: "History (2)".</summary>
    void UpdateHistoryBadge()
    {
        var h = _queue.History;
        var key = (h.Count, h.Count > 0 ? h[^1].Time : default(DateTime), _queue.State.HistorySeen.Count, string.Join(",", _queue.State.HistoryFlags.OrderBy(f => f)).GetHashCode());
        if (key == _badgeFor) return;
        _badgeFor = key;
        int n = h.Count(_queue.NeedsLook);
        _tabs[3].Text = n > 0 ? $"{s_tabNames[3]} ({n})" : s_tabNames[3];
        _tabs[3].TooltipText = n > 0 ? $"{n} highlighted line{(n == 1 ? "" : "s")} you haven't looked at yet" : "";
        _historySeeAll.Disabled = n == 0;
    }

    void HighlightMenu()
    {
        if (_flagMenu == null)
        {
            _flagMenu = new PopupMenu { Theme = Kit.Theme, HideOnCheckableItemSelection = false };
            _flagMenu.IdPressed += id =>
            {
                int i = (int)id;
                if (i < 0 || i >= Queue.HistoryKinds.Length) return;
                bool on = !_flagMenu.IsItemChecked(i);
                _flagMenu.SetItemChecked(i, on);
                _queue.SetHistoryFlag(Queue.HistoryKinds[i].Id, on);
                RefreshHistory(force: true);
            };
            _historyFlags.AddChild(_flagMenu);
        }
        _flagMenu.Clear();
        for (int i = 0; i < Queue.HistoryKinds.Length; i++)
        {
            _flagMenu.AddCheckItem(Queue.HistoryKinds[i].Name, i);
            _flagMenu.SetItemChecked(i, _queue.State.HistoryFlags.Contains(Queue.HistoryKinds[i].Id));
        }
        _flagMenu.Position = (Vector2I)(_historyFlags.GetScreenPosition() + new Vector2(0, _historyFlags.Size.Y * _historyFlags.GetGlobalTransformWithCanvas().Scale.Y));
        _flagMenu.Popup();
    }

    void FoldHistory(bool fold)
    {
        TreeItem? root = _history.GetRoot();
        if (root == null) return;
        foreach (TreeItem d in root.GetChildren())
            if (d.GetMetadata(0).VariantType == Variant.Type.String) d.Collapsed = fold;
    }

    void HistoryClearMenu()
    {
        if (_clearMenu == null)
        {
            _clearMenu = new PopupMenu { Theme = Kit.Theme };
            _clearMenu.IdPressed += id =>
            {
                DateTime? before = id switch { 0 => DateTime.Today, 1 => DateTime.Today.AddDays(-6), _ => null };
                _queue.ClearHistory(before);
                RefreshHistory(force: true);
            };
            _historyClear.AddChild(_clearMenu);
        }
        _clearMenu.Clear();
        _clearMenu.AddItem("Everything before today", 0);
        _clearMenu.AddItem("Everything older than a week", 1);
        _clearMenu.AddSeparator();
        _clearMenu.AddItem("All of it", 2);
        _clearMenu.Position = (Vector2I)(_historyClear.GetScreenPosition() + new Vector2(0, _historyClear.Size.Y * _historyClear.GetGlobalTransformWithCanvas().Scale.Y));
        _clearMenu.Popup();
    }

    void CopyHistory()
    {
        var lines = ShownHistory().Select(e => $"{e.Time:yyyy-MM-dd HH:mm}  {e.Text}").ToList();
        DisplayServer.ClipboardSet(string.Join("\n", lines));
        _status.Text = $"Copied {lines.Count} history line{(lines.Count == 1 ? "" : "s")}.";
    }

    // ---- options ----
    // Four sections picked from a list on the left; only the picked one shows.

    static readonly string[] s_optNames = { "Queue", "Gear and combat", "Thieving and agility", "Food", "Display" };
    readonly Button[] _optNav = new Button[5];
    readonly VBoxContainer[] _optPages = new VBoxContainer[5];
    int _optPage;
    Control _gearKids = null!, _foodBox = null!, _makeBox = null!;

    void BuildOptions(VBoxContainer panel)
    {
        var split = new HBoxContainer();
        split.AddThemeConstantOverride("separation", 18);
        panel.AddChild(split);
        var nav = new VBoxContainer { CustomMinimumSize = new Vector2(170, 0) };
        split.AddChild(nav);
        var pages = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        split.AddChild(pages);
        for (int i = 0; i < s_optNames.Length; i++)
        {
            int at = i;
            Button b = Kit.Btn(s_optNames[i], () => ShowOptPage(at));
            b.ThemeTypeVariation = "Tab";
            b.ToggleMode = true;
            b.Alignment = HorizontalAlignment.Left;
            b.SetPressedNoSignal(i == 0);
            nav.AddChild(b);
            _optNav[i] = b;
            var page = new VBoxContainer { Visible = i == 0, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            page.AddThemeConstantOverride("separation", 10);
            page.AddChild(Kit.Label(s_optNames[i], null, 15, "Heading"));
            pages.AddChild(page);
            _optPages[i] = page;
        }

        // Queue
        VBoxContainer q = _optPages[0];
        Setting(q, "Start over when this queue ends", "Saved with the queue, so each saved queue has its own.", s => s.Loop, (s, v) => s.Loop = v);
        // Taking finished steps off: this queue's own choice (saved with it), or the default for every queue.
        _removeHere = new OptionButton { CustomMinimumSize = new Vector2(260, 0) };
        _removeHere.AddItem("the default");
        _removeHere.AddItem("yes");
        _removeHere.AddItem("no");
        _removeHere.ItemSelected += i => _queue.SetOption(st => st.RemoveHere = i == 1 ? true : i == 2 ? false : null);
        q.AddChild(Kit.Row(Kit.Label("This queue takes finished steps off the list:", null, 14), _removeHere));
        Setting(q, "Default: take finished steps off the list", "For queues that don't choose (above). Kept while a queue loops. Skipped steps stay so you can see them.", s => s.RemoveFinished, (s, v) => s.RemoveFinished = v);
        // Then another saved queue (a maintenance queue after a to-do queue, say), before the idle action.
        _thenPick = new OptionButton { CustomMinimumSize = new Vector2(260, 0) };
        _thenPick.ItemSelected += i => _queue.SetOption(st => st.Then = i <= 0 ? "" : _thenPick.GetItemText((int)i));
        var thenBox = new VBoxContainer();
        thenBox.AddThemeConstantOverride("separation", 0);
        thenBox.AddChild(Kit.Row(Kit.Label("When this queue ends, load and start:", null, 14), _thenPick));
        thenBox.AddChild(Indent(Hint("A saved queue. Saved with this queue; the idle action waits until the last queue in the chain ends. Start over (above) wins over this."), 0));
        q.AddChild(thenBox);
        Setting(q, "Pause when the bank is full", "", s => s.BankGuard, (s, v) => s.BankGuard = v);
        // Deaths: each one loses an equipped item (or 10% of a stack), so a step that keeps killing you is stopped.
        _deathLimit = Kit.Spin(new SpinBox { MinValue = 0, MaxValue = 20, Value = _queue.State.DeathLimit, CustomMinimumSize = new Vector2(80, 0),
            TooltipText = "Deaths on one step, in combat, thieving or agility. 0: never act on deaths." });
        _deathLimit.ValueChanged += v => _queue.SetOption(st => st.DeathLimit = (int)v);
        _deathDo = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
        _deathDo.AddItem("skip the step");
        _deathDo.AddItem("pause the queue");
        _deathDo.ItemSelected += i => _queue.SetOption(st => st.DeathPause = i == 1);
        var deathBox = new VBoxContainer();
        deathBox.AddThemeConstantOverride("separation", 0);
        deathBox.AddChild(Kit.Row(Kit.Label("After", null, 14), _deathLimit, Kit.Label("deaths on one step,", null, 14), _deathDo));
        deathBox.AddChild(Indent(Hint("Each death loses an equipped item or part of a stack. Skipping goes on to the next step; pausing waits for you to change gear or food, then Resume gives the step a fresh count. 0: never."), 0));
        q.AddChild(deathBox);
        Setting(q, "Show the skill a step starts", "When the queue starts a step's action, the game switches to that skill's page, as if you clicked the current-action button in the sidebar. Off: you stay on whatever page you're looking at.", s => s.FollowView, (s, v) => s.FollowView = v);
        // Getting more of what a step runs out of, and the ways that doesn't use.
        Setting(q, "Make more when a step runs out of ingredients", "For steps to make items or do something a number of times: gets the rest of what the step needs in steps before it, then carries on. Only with what you can do now; else the step waits, then is skipped. A step can choose for itself.", s => s.Recover, (s, v) => s.Recover = v);
        var never = Kit.Row(Kit.Label("Never by:", null, 13, "Dim"));
        foreach (var (key, label) in Planner.AvoidKinds)
        {
            string k = key;
            never.AddChild(Option(label, s => s.RecoverAvoid?.Contains(k) == true, (s, on) => { s.RecoverAvoid ??= new(); if (on) s.RecoverAvoid.Add(k); else s.RecoverAvoid.Remove(k); }));
        }
        never.AddChild(Kit.Label("also for \"Make what it needs first\"", null, 12, "Dim"));
        q.AddChild(Indent(never, 28));
        Setting(q, "Fastest XP may buy ingredients no skill makes", "When it gathers its own ingredients: buys them from the shop (Sushi Base), earning the GP first. Most GP never does.", s => s.SelfBuys, (s, v) => s.SelfBuys = v);
        Setting(q, "Turn on rare events for the skill being trained", "An Aurora and the like wait for Activate Now in the skill's Rare Events panel; this turns one on when a step trains that skill. Its time only runs down while you train that skill.", s => s.RareEvents, (s, v) => s.RareEvents = v);
        Setting(q, "Sound and taskbar flash", "When the queue finishes, skips a step or pauses.", s => s.Alerts, (s, v) => s.Alerts = v);
        Setting(q, "Mastery steps pick the priority fish and bait", "Fishing for a guild task: the most common fish as priority (more catches) or the fish the task asks for, and the bait from the bank that helps most. Put back when the step ends.", s => s.MasteryTune, (s, v) => s.MasteryTune = v);
        Setting(q, "Hunting steps pick the best trap", "Going trapless where it's unlocked and gives the better trapping chance (it uses no traps), else the best trap for the animal in the bank; bait goes on for a guild task that counts only baited catches. Put back when the step ends.", s => s.HuntTune, (s, v) => s.HuntTune = v);
        Setting(q, "Do Mastery Guild equip tasks", "While the queue runs: an open \"equip this item\" task whose item is in the bank gets done by putting it on for a moment, then your own gear goes straight back.", s => s.MasteryEquip, (s, v) => s.MasteryEquip = v);
        Setting(q, "Keep an equipped item on when Chart finds it's an upgrade", "Needs Chart. After an equip task, Chart simulates the fight you're in with the item and without; when the item is better by more than luck, it goes back on. Only while you're fighting.", s => s.KeepUpgrades, (s, v) => s.KeepUpgrades = v);

        // Gear and combat: the gear switch, with what depends on it under it.
        VBoxContainer g = _optPages[1];
        _optGear = Setting(g, "Put on each step's gear when it starts", "Combat loadouts, weapons and stances, and skill toolbelt sets with refills.", s => s.AutoGear, (s, v) => s.AutoGear = v);
        _optGear.Toggled += _ => RefreshGearGrid();
        var kids = new VBoxContainer();
        kids.AddThemeConstantOverride("separation", 8);
        kids.AddChild(Kit.Label("Default combat loadout", null, 13));
        _gearNote = Hint("");
        kids.AddChild(_gearNote);
        _gearGrid = new GridContainer { Columns = 4 };
        _gearGrid.AddThemeConstantOverride("h_separation", 10);
        kids.AddChild(_gearGrid);
        _optGauntlet = Setting(kids, "Wear a slayer gauntlet on slayer tasks", "When a combat step's monster is one of your slayer tasks. Your gloves go back on after.", s => s.SlayerGauntlet, (s, v) => s.SlayerGauntlet = v);
        _optLight = Setting(kids, "Bring light to dark areas", "Light you own goes on until a dark area's darkness is matched (each point short costs 5% accuracy and evasion), and comes off after.", s => s.Light, (s, v) => s.Light = v, "In a dark area every point of light you are short takes 5% off your accuracy and evasion (all of it at 20 short). Before the fight, light you own goes on until the darkness is matched, no more than needed: first light that is never used up in a free slot (Miner's Helmet, Glowstone Ring, Will-o'-Wisp Lantern), then light that is used up in a free slot (Fireflies in a Jar, a lit lantern), cheapest per fight first, then glowing food, then the Radiance prayer while you have points, then gear in place of what a slot holds (never an offhand next to a two-handed weapon). What it took off goes back after. Every 15 seconds of the fight it checks again, so the next source goes on when lanterns or jars run out. History and an alert say when you can't reach it or when what it uses will run out soon. Each combat step can also tick light items to always use together (with or without automatic light for the rest), or use none.");
        _optPrayers = Setting(kids, "Keep prayer points up with bones", "Buries bones from the bank when prayer points run low in a fight, cheapest per point first.", s => s.BuryBones, (s, v) => s.BuryBones = v, "While prayers are on in a fight, bones from the bank are buried when your prayer points fall below about a quarter of an hour's use, up to half an hour's worth: the cheapest bones per point first (by sell value), never a locked stack or bones a step in the queue needs. With no points or bones left the prayers go off, and back on when bones turn up. History and an alert say when your points and bones won't last an hour. Each combat step also picks its prayers: the loadout's own, the best for the fight (Chart tries them when installed), or none.");
        _gearKids = Indent(kids, 28);
        g.AddChild(_gearKids);
        Setting(g, "Put on more ammo when it runs out", "Arrows or bolts from the bank that the weapon fires, the strongest against the monster first. Off, or with none left, the step stops.", s => s.AmmoSwap, (s, v) => s.AmmoSwap = v);

        BuildFinesseOptions(_optPages[2], _optPages[3]);

        // Display
        VBoxContainer d = _optPages[4];
        Setting(d, "Show the current step in a small panel", "While the queue runs. Drag it anywhere; \"–\" folds it.", s => s.Hud, (s, v) => s.Hud = v);
        d.AddChild(Indent(Kit.Row(Kit.Btn("Put the panel back in its first spot", () => _queue.SetOption(s => { s.HudX = s.HudY = s.HudFx = s.HudFy = -1; s.HudMin = false; }))), 28));
        Setting(d, "Queue button on skill and combat pages", "Top right of the page. It opens Add a step with that page's action picked; Shift+click adds the step straight away, with your last goal.", s => s.PageButton, (s, v) => s.PageButton = v);
    }

    void BuildFinesseOptions(VBoxContainer t, VBoxContainer food)
    {
        Setting(t, "Wear the best gear for XP", "The gear you own that gives the most XP for the target, then the best loot (thieving) or least damage (agility). Not for steps with their own toolbelt set.", s => s.FinesseGear, (s, v) => s.FinesseGear = v);
        _optFinesseFood = Setting(t, "Look after food", "Keeps the skill's bonus food (sushi, soup) selected, and heals before a failure could knock you out.", s => s.FinesseFood, (s, v) => s.FinesseFood = v);
        _optFinesseFood.Toggled += on => { _foodBox.Modulate = on ? Colors.White : new Color(1, 1, 1, 0.45f); RefreshFood(); };

        var floor = Kit.Spin(new SpinBox { MinValue = 0, MaxValue = 90, Format = Kit.SpinText(suffix: "%"), Value = _queue.State.FinesseFloor, CustomMinimumSize = new Vector2(100, 0) });
        floor.ValueChanged += v => _queue.SetOption(s => s.FinesseFloor = (int)v);
        floor.TooltipText = "Heal at this HP percent or below, as well as whenever two failures could reach the game's auto-eat point.";
        _foodBox = Indent(Kit.Row(Kit.Label("Also heal below", null, 13, "Dim"), floor, Kit.Label("HP", null, 13, "Dim")), 28);
        t.AddChild(_foodBox);
        t.AddChild(Indent(Hint("Healing food, eating order and what happens when it runs out are under Food."), 28));

        // Food: fights first, then what fights, thieving and agility share (the food list, eating order, running out).
        food.AddChild(Kit.Label("In fights", null, 13));
        Setting(food, "Keep the fight's bonus food on, heal with plain food", "Like thieving: the fight's bonus food (glowing food for light, damage food) stays selected, and healing uses food from Heals with below.", s => s.FightKeepBonus, (s, v) => s.FightKeepBonus = v,
            "When Course heals you in a fight and the selected food has a combat bonus, it puts on the first food under Heals with (in the Eat first order), eats up, and puts the bonus food back. The game's own auto-eat still eats whatever is selected, which Course's earlier healing rarely lets it reach. With no plain food left it eats the bonus food rather than let you fall.");
        Setting(food, "Heal in fights", "Eats your fight food when it's needed, not after every hit: eating by hand restarts your attack.", s => s.FightHeal, (s, v) => s.FightHeal = v, "The game auto-eats only once your HP is at its auto-eat point, so a monster whose biggest hit is more than that can knock you out first. Eating by hand restarts your attack, so Course eats as seldom as is safe: up to near full, either when one of the monster's biggest hits could knock you out before the game's auto-eat (never above half HP; a monster that hits harder is warned about instead), or only below the HP percent you pick. Off: the game's own auto-eat only. It eats the food you picked for the fight; Switch food (below) keeps it stocked.");
        var fightWhen = new OptionButton { CustomMinimumSize = new Vector2(330, 0), TooltipText = "When Course eats in a fight. Before a hit could knock you out: only when one big hit could take your HP to 0 before the game's auto-eat. Below an HP %: only at or below the percent you set." };
        fightWhen.AddItem("before a hit could knock me out");
        fightWhen.AddItem("only below this HP %");
        fightWhen.Select(_queue.State.FightHealBelow ? 1 : 0);
        var fightFloor = Kit.Spin(new SpinBox { MinValue = 1, MaxValue = 95, Format = Kit.SpinText(suffix: "%"), Value = _queue.State.FightFloor > 0 ? _queue.State.FightFloor : 50, CustomMinimumSize = new Vector2(100, 0), TooltipText = "Heal in fights at this HP percent or below." });
        fightFloor.Editable = _queue.State.FightHealBelow;
        fightWhen.ItemSelected += i => { _queue.SetOption(s => s.FightHealBelow = i == 1); fightFloor.Editable = i == 1; };
        fightFloor.ValueChanged += v => _queue.SetOption(s => s.FightFloor = (int)v);
        food.AddChild(Indent(Kit.Row(Kit.Label("Eat", null, 13, "Dim"), fightWhen, fightFloor), 28));
        Setting(food, "Switch food when a fight's food runs out", "Other food from the bank goes on: the fight's bonus food first, then the biggest heal.", s => s.FoodGuard, (s, v) => s.FoodGuard = v, "Other food from the bank goes on: the fight's bonus food first, then the biggest heal (never thieving or agility bonus food, or food hidden in the game's food list). With none left, When a step runs out under Thieving and agility decides; Keep going stops the step.");
        food.AddChild(Kit.Label("Food list, eating order and running out", null, 13));
        food.AddChild(Hint("For fights, thieving and agility."));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        food.AddChild(Indent(box, 28));
        _foodSummary = Hint("");
        box.AddChild(_foodSummary);

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 6);
        _eatOrder = new OptionButton { CustomMinimumSize = new Vector2(400, 0) };
        _eatOrder.AddItem("The cheapest per HP (gives up the least gold)");
        _eatOrder.AddItem("The biggest heal");
        _eatOrder.ItemSelected += i => { _queue.SetOption(s => s.HealBiggestFirst = i == 1); _queue.FoodChanged(); RefreshFood(); };
        grid.AddChild(Kit.Label("Eat first", null, 13, "Dim"));
        grid.AddChild(_eatOrder);
        _foodOut = new OptionButton { CustomMinimumSize = new Vector2(400, 0),
            TooltipText = "For steps in the queue, and combat steps once no other food is left. Healing food is the food under Heals with." };
        _foodOut.AddItem("Keep going (the game eats the bonus food)");
        _foodOut.AddItem("Stop the step and go on to the next one");
        _foodOut.AddItem("Make more healing food, then come back");
        _foodOut.AddItem("Do the idle action until there's healing food, then come back");
        _foodOut.ItemSelected += i => { _queue.SetOption(s => s.FoodOut = (FoodOut)(int)i); RefreshMake(); };
        grid.AddChild(Kit.Label("When a step runs out", null, 13, "Dim"));
        grid.AddChild(_foodOut);
        box.AddChild(grid);

        // Make more: what, how many, where the ingredients come from, and what that means next time.
        var make = new GridContainer { Columns = 2 };
        make.AddThemeConstantOverride("h_separation", 12);
        make.AddThemeConstantOverride("v_separation", 6);
        _makeAmount = Kit.Spin(new SpinBox { MinValue = 1, MaxValue = 100_000, Value = _queue.State.FoodMakeAmount, CustomMinimumSize = new Vector2(110, 0) });
        _makeAmount.ValueChanged += v => { _queue.SetOption(s => s.FoodMakeAmount = (int)v); RefreshMakePreviewLater(); };
        _makeFood = new OptionButton { CustomMinimumSize = new Vector2(330, 0) };
        _makeFood.ItemSelected += i => { _queue.SetOption(s => s.FoodMake = _makeFood.GetItemMetadata((int)i).AsString()); RefreshMakePreview(); };
        make.AddChild(Kit.Label("Make", null, 13, "Dim"));
        make.AddChild(Kit.Row(_makeAmount, _makeFood));
        _makeFrom = new OptionButton { CustomMinimumSize = new Vector2(330, 0) };
        _makeFrom.AddItem("Use what's in the bank first");
        _makeFrom.AddItem("Gather them all (leave my bank stock alone)");
        _makeFrom.ItemSelected += i => { _queue.SetOption(s => s.FoodSelfFund = i == 1); RefreshMakePreview(); };
        make.AddChild(Kit.Label("Ingredients", null, 13, "Dim"));
        make.AddChild(_makeFrom);
        var makeBox = new VBoxContainer();
        makeBox.AddThemeConstantOverride("separation", 6);
        makeBox.AddChild(make);
        _makePreview = Hint("");
        makeBox.AddChild(_makePreview);
        _makeBox = Indent(makeBox, 28);
        box.AddChild(_makeBox);

        // The food list: groups fold (click the group), and unticked food folds away under Kept out.
        box.AddChild(Kit.Label("Your food", null, 13));
        box.AddChild(Hint("Untick a food to keep it out; it moves to Kept out at the bottom. Click a group to fold it."));
        _foodTable = MakeTable(new[] { "Use", "Food", "Heals", "In bank", "GP per HP", "Notes" }, new[] { 70, 180, 60, 70, 80, 170 }, 1, 150,
            expandCols: new[] { 1, 5 }, ratios: new[] { 0, 2, 0, 0, 0, 3 });
        _foodTable.ItemEdited += () =>
        {
            TreeItem? it = _foodTable.GetEdited();
            if (it == null || it.GetMetadata(0).VariantType == Variant.Type.Nil) return;
            string[] m = it.GetMetadata(0).AsString().Split('|');
            if (m.Length != 2) return;
            string id = m[0];
            bool on = it.IsChecked(0), other = m[1] == nameof(Finesse.FoodKind.Other);
            _queue.SetOption(s =>
            {
                if (other) { if (on) s.FoodAllow.Add(id); else s.FoodAllow.Remove(id); }
                else if (on) s.FoodSkip.Remove(id); else s.FoodSkip.Add(id);
            });
            _queue.FoodChanged();
            _foodFocus = id;
            Callable.From(() => RefreshFood()).CallDeferred();   // not while the table is mid-edit
        };
        _foodTable.ItemSelected += () =>
        {
            TreeItem? it = _foodTable.GetSelected();
            if (it == null || !it.GetMetadata(0).AsString().StartsWith('#')) return;
            it.Collapsed = !it.Collapsed;
            Callable.From(() => _foodTable.DeselectAll()).CallDeferred();
        };
        _foodTable.ItemCollapsed += it =>
        {
            string key = it.GetMetadata(0).AsString();
            if (!key.StartsWith('#')) return;
            _foodFolded[key] = it.Collapsed;
            SizeFoodTable();
        };
        box.AddChild(_foodTable);
    }

    void ShowOptPage(int at)
    {
        _optPage = at;
        if (_panels[4].Visible) _win.SetPage($"tab4.{at}");
        for (int i = 0; i < _optPages.Length; i++)
        {
            _optPages[i].Visible = i == at;
            _optNav[i].SetPressedNoSignal(i == at);
        }
        if (at == 2) RefreshFood();
    }

    /// <summary>A checkbox as wide as its text, with a short dim line under it.</summary>
    /// <summary>A ticked option with a one-line hint under it; <paramref name="more"/> (the full story) shows on hover.</summary>
    CheckBox Setting(VBoxContainer to, string text, string hint, Func<QueueState, bool> get, Action<QueueState, bool> set, string more = "")
    {
        CheckBox c = Option(text, get, set);
        c.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        if (more.Length > 0) c.TooltipText = more;
        if (hint.Length == 0) { to.AddChild(c); return c; }
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 0);
        box.AddChild(c);
        Label h = Hint(more.Length > 0 ? hint + " Hover for more." : hint);
        if (more.Length > 0) { h.TooltipText = more; h.MouseFilter = Control.MouseFilterEnum.Pass; }
        box.AddChild(Indent(h, 28));
        to.AddChild(box);
        return c;
    }

    // Kit has both; these short names stay for the many calls in this window.
    static Label Hint(string text) => Kit.Hint(text);
    static Control Indent(Control c, int px) => Kit.Indent(c, px);

    OptionButton _removeHere = null!, _thenPick = null!, _deathDo = null!;
    SpinBox _deathLimit = null!;

    void RefreshOptions()
    {
        foreach (var (box, get) in _options) box.SetPressedNoSignal(get(_queue.State));
        QueueState qs = _queue.State;
        _removeHere.Select(qs.RemoveHere == true ? 1 : qs.RemoveHere == false ? 2 : 0);
        _removeHere.SetItemText(0, $"the default ({(qs.RemoveFinished ? "yes" : "no")})");
        _deathLimit.SetValueNoSignal(qs.DeathLimit);
        _deathDo.Select(qs.DeathPause ? 1 : 0);
        _thenPick.Clear();
        _thenPick.AddItem("no queue (the idle action)");
        foreach (string n in _queue.SavedNames().Where(x => x != qs.Name)) _thenPick.AddItem(n);
        if (qs.Then.Length > 0 && !_queue.SavedNames().Contains(qs.Then)) _thenPick.AddItem(qs.Then);
        int at = 0;
        for (int i = 1; i < _thenPick.ItemCount; i++) if (_thenPick.GetItemText(i) == qs.Then) at = i;
        _thenPick.Select(at);
        ShowOptPage(_optPage);
        RefreshGearGrid();
        if (_optPage != 2) RefreshFood();
    }

    OptionButton _foodOut = null!, _makeFood = null!, _eatOrder = null!, _makeFrom = null!;
    SpinBox _makeAmount = null!;
    Label _foodSummary = null!, _makePreview = null!;
    Tree _foodTable = null!;
    string _foodFocus = "";
    bool _previewQueued;
    /// <summary>Which food groups are folded; Saved for combat and Kept out start folded.</summary>
    readonly Dictionary<string, bool> _foodFolded = new() { ["#heal"] = false, ["#here"] = false, ["#combat"] = true, ["#out"] = true };

    /// <summary>The thieving and agility section: summary line, choices, the make-more panel and the food list.</summary>
    void RefreshFood()
    {
        QueueState st = _queue.State;
        Finesse.FoodRules rules = st.FoodRules;
        _foodBox.Modulate = st.FinesseFood ? Colors.White : new Color(1, 1, 1, 0.45f);
        _eatOrder.Select(st.HealBiggestFirst ? 1 : 0);
        _foodOut.Select((int)st.FoodOut);
        _makeAmount.SetValueNoSignal(st.FoodMakeAmount);
        _makeFrom.Select(st.FoodSelfFund ? 1 : 0);
        Game? game = KitGame.Current;
        _makeFood.Clear();
        _makeFood.AddItem("The cheapest per HP I can make");
        _makeFood.SetItemMetadata(0, "");
        if (game == null) { _makeFood.Select(0); _foodSummary.Text = "Load a character to choose food."; _foodTable.Clear(); RefreshMake(); return; }

        List<Finesse.FoodInfo> all = Finesse.AllFoods(game);
        foreach (var f in all.Where(f => f.Kind == Finesse.FoodKind.Plain).OrderBy(f => f.PerHp))
        {
            _makeFood.AddItem($"{f.Item.DisplayName} (heals {f.Heal}, {f.PerHp:0.00} GP per HP)");
            _makeFood.SetItemMetadata(_makeFood.ItemCount - 1, f.Item.Id);
        }
        int at = 0;
        for (int i = 0; i < _makeFood.ItemCount; i++) if (_makeFood.GetItemMetadata(i).AsString() == st.FoodMake) at = i;
        _makeFood.Select(at);
        RefreshMake();

        // What's in the bank, plus food you changed from its default and have none of now (so it can be changed back).
        var rows = Finesse.BankFoods(game).ToList();
        foreach (var f in all)
            if ((st.FoodSkip.Contains(f.Item.Id) || st.FoodAllow.Contains(f.Item.Id)) && rows.All(r => r.Food.Item.Id != f.Item.Id))
                rows.Add((f, 0));
        int BankOf(Finesse.FoodInfo f) => rows.First(r => r.Food.Item.Id == f.Item.Id).Count;
        var heals = rules.Order(rows.Where(r => r.Count > 0).Select(r => r.Food).Where(rules.Heals)).ToList();
        var here = rows.Where(r => r.Count > 0 && r.Food.Kind == Finesse.FoodKind.Here && !st.FoodSkip.Contains(r.Food.Item.Id)).Select(r => r.Food).ToList();
        int saved = rows.Count(r => r.Count > 0 && r.Food.Kind == Finesse.FoodKind.Other && !st.FoodAllow.Contains(r.Food.Item.Id));

        // One line that says what it will do.
        var parts = new List<string>();
        parts.Add(heals.Count == 0 ? "No food it may heal with in the bank."
            : "Heals with " + string.Join(", then ", heals.Take(3).Select(f => f.Item.DisplayName.ToString())) + (heals.Count > 3 ? $", and {heals.Count - 3} more." : "."));
        if (here.Count > 0) parts.Add("Keeps " + string.Join(", ", here.Select(f => $"{f.Item.DisplayName} on for {f.Skill.ToLowerInvariant()}")) + ".");
        if (saved > 0) parts.Add($"{saved} food{(saved == 1 ? "" : "s")} saved for combat.");
        _foodSummary.Text = st.FinesseFood ? string.Join(" ", parts) : "Off: Course leaves thieving and agility food to you.";
        _foodSummary.AddThemeColorOverride("font_color", heals.Count == 0 && st.FinesseFood ? Kit.Gold : Kit.Dim);

        // Groups: what it heals with (plain food and any combat food you ticked), bonus food kept on here,
        // combat food saved for combat, and the food you unticked.
        Game gm = game;
        Tree table = _foodTable;
        table.Clear();
        TreeItem root = table.CreateItem();
        TreeItem? focus = null;
        TreeItem Group(string key, string title, int count)
        {
            TreeItem g = table.CreateItem(root);
            g.SetMetadata(0, key);
            g.SetText(1, $"{title} ({count})");
            g.SetCustomColor(1, Kit.Gold);
            for (int c = 0; c < 6; c++) g.SetSelectable(c, c == 1);
            g.Collapsed = _foodFolded[key];
            return g;
        }
        void Row(TreeItem g, Finesse.FoodInfo f, bool on, string note, bool best)
        {
            TreeItem r = table.CreateItem(g);
            r.SetMetadata(0, f.Item.Id + "|" + f.Kind);
            r.SetCellMode(0, TreeItem.TreeCellMode.Check);
            r.SetEditable(0, true);
            r.SetChecked(0, on);
            r.SetIcon(1, Kit.Icon(Catalog.ItemIcon(gm, f.Item.Id)));
            r.SetText(1, f.Item.DisplayName.ToString());
            r.SetText(2, f.Heal.ToString());
            r.SetText(3, BankOf(f).ToString("N0"));
            r.SetText(4, f.PerHp == double.MaxValue ? "" : f.PerHp.ToString("0.00"));
            for (int c = 2; c <= 4; c++) r.SetTextAlignment(c, HorizontalAlignment.Right);
            r.SetText(5, note);
            r.SetTooltipText(5, note);
            Color text = on ? Kit.Text : Kit.Dim;
            for (int c = 1; c <= 5; c++) r.SetCustomColor(c, text);
            if (best) r.SetCustomColor(4, Kit.Good);
            if (f.Item.Id == _foodFocus) focus = g.Collapsed ? g : r;
        }

        Finesse.FoodInfo? first = heals.FirstOrDefault();
        var healRows = rules.Order(rows.Select(r => r.Food).Where(rules.Heals)).ToList();
        var hereRows = rows.Select(r => r.Food).Where(f => f.Kind == Finesse.FoodKind.Here && !st.FoodSkip.Contains(f.Item.Id))
            .OrderBy(f => f.Skill).ThenByDescending(f => f.Heal).ToList();
        var combatRows = rows.Select(r => r.Food).Where(f => f.Kind == Finesse.FoodKind.Other && !st.FoodAllow.Contains(f.Item.Id)).OrderBy(f => f.PerHp).ToList();
        var outRows = rows.Select(r => r.Food).Where(f => f.Kind != Finesse.FoodKind.Other && st.FoodSkip.Contains(f.Item.Id))
            .OrderBy(f => f.Kind).ThenBy(f => f.PerHp).ToList();

        TreeItem hg = Group("#heal", st.HealBiggestFirst ? "Heals with, biggest heal first" : "Heals with, cheapest per HP first", healRows.Count);
        foreach (var f in healRows)
            Row(hg, f, true, (f == first ? "Eaten first. " : "") + (f.Kind == Finesse.FoodKind.Other ? "Combat food: " + f.Bonus : ""), f == first);
        if (hereRows.Count > 0)
        {
            TreeItem g = Group("#here", "Bonus food here, kept on for its bonus and never eaten to heal", hereRows.Count);
            foreach (var f in hereRows) Row(g, f, true, f.Bonus, false);
        }
        if (combatRows.Count > 0)
        {
            TreeItem g = Group("#combat", "Saved for combat, tick to heal with it too", combatRows.Count);
            foreach (var f in combatRows) Row(g, f, false, f.Bonus, false);
        }
        if (outRows.Count > 0)
        {
            TreeItem g = Group("#out", "Kept out, tick to use again", outRows.Count);
            foreach (var f in outRows) Row(g, f, false, f.Kind == Finesse.FoodKind.Here ? f.Bonus : "", false);
        }
        SizeFoodTable();
        if (focus != null) { TreeItem to = focus; Callable.From(() => table.ScrollToItem(to)).CallDeferred(); }
        _foodFocus = "";
    }

    /// <summary>The food list as tall as its open rows, up to a point (it scrolls past that).</summary>
    void SizeFoodTable()
    {
        TreeItem? root = _foodTable.GetRoot();
        int rows = 0;
        if (root != null)
            foreach (TreeItem g in root.GetChildren()) rows += 1 + (g.Collapsed ? 0 : g.GetChildCount());
        _foodTable.CustomMinimumSize = new Vector2(0, Math.Clamp(34 + rows * 28, 120, 400));
    }

    void RefreshMake()
    {
        _makeBox.Visible = _queue.State.FoodOut == FoodOut.MakeMore;
        RefreshMakePreview();
    }

    /// <summary>Typing an amount changes it on every key: plan once, after the last one.</summary>
    void RefreshMakePreviewLater()
    {
        if (_previewQueued) return;
        _previewQueued = true;
        Callable.From(() => { _previewQueued = false; RefreshMakePreview(); }).CallDeferred();
    }

    /// <summary>What making more would do if a step ran out now, planned the same way the queue will plan it.</summary>
    void RefreshMakePreview()
    {
        if (!_makeBox.Visible) return;
        Game? game = KitGame.Current;
        if (game == null) { _makePreview.Text = ""; return; }
        Queue.FoodPlan? p = _queue.PlanFood(game, out string why);
        if (p == null)
        {
            _makePreview.Text = "Nothing it can make right now" + (why.Length > 0 ? $" ({why})" : "") + ", so the step would stop and the queue go on.";
            _makePreview.AddThemeColorOverride("font_color", Kit.Gold);
            return;
        }
        var what = new List<string>();
        foreach (PlanLine l in p.Lines)
            what.Add(l.Gold ? "earn GP for the shop"
                : l.Shop.Length > 0 ? $"buy {l.ItemName}"
                : l.Box.Length > 0 ? $"open {l.BoxName}"
                : l.Drop && l.Action != null ? $"{l.Action.Label} for {l.ItemName}"
                : l.Rate == null ? $"wait for {l.ItemName}"
                : $"{l.Rate.Skill}: {l.Rate.Name}");
        string from = _queue.State.FoodSelfFund ? "Gathers every ingredient; your bank stock stays as it is." : "Ingredients in the bank are used first.";
        _makePreview.Text = $"If a step ran out now: {p.Amount:N0} {p.Food.DisplayName}, by {string.Join(", then ", what)}. "
            + $"About {Duration(p.Hours)}, then back to the step. {from} Up to 3 times in 30 minutes; after that the step stops.";
        _makePreview.AddThemeColorOverride("font_color", Kit.Dim);
    }

    // ---- gear ----

    string SelectedGear => _gear.Selected < 0 ? Gear.SkillDefault : _gear.GetItemMetadata(_gear.Selected).AsString();

    void FillGear(Game game, string select)
    {
        _gear.Clear();
        void Add(string text, string id) { _gear.AddItem(text); _gear.SetItemMetadata(_gear.ItemCount - 1, id); }
        List<Gear.Choice> loadouts = Gear.Loadouts(game);
        string? def = Gear.CombatId(game) is string cid && _queue.State.SkillGear.TryGetValue(cid, out string? d) ? d : null;
        string defName = def == null ? "leave as is" : loadouts.FirstOrDefault(l => l.Id == def)?.Name ?? "leave as is";
        Add($"combat default ({defName})", Gear.SkillDefault);
        Add("leave as is", Gear.Keep);
        foreach (Gear.Choice l in loadouts)
        {
            Add(l.Unlocked ? l.Name : l.Name + " (locked)", l.Id);
            _gear.SetItemDisabled(_gear.ItemCount - 1, !l.Unlocked);
        }
        int at = 0;
        for (int i = 0; i < _gear.ItemCount; i++) if (_gear.GetItemMetadata(i).AsString() == select && !_gear.IsItemDisabled(i)) at = i;
        _gear.Select(at);
        _gear.Disabled = !_queue.State.AutoGear;
        _gear.TooltipText = _queue.State.AutoGear
            ? "Which combat loadout to wear for this step. Set up and name loadouts in the game's equipment screen."
            : "Loadout swapping is off. Turn it on under Options.";
    }

    string SelectedWeapon => _weapon.Selected < 0 ? "" : _weapon.GetItemMetadata(_weapon.Selected).AsString();
    string SelectedStance => _stance.Selected < 0 ? "" : _stance.GetItemMetadata(_stance.Selected).AsString();
    string SelectedLight => _lightValue;
    string SelectedPrayers => _prayers.Selected < 0 ? "" : _prayers.GetItemMetadata(_prayers.Selected).AsString();
    string SelectedFood => _food.Selected < 0 ? "" : _food.GetItemMetadata(_food.Selected).AsString();

    /// <summary>The step's light choice: automatic, none, or one of the light items (and prayers) you have.</summary>
    // The step's light: "" automatic, "*off" none, else the ticked items (comma separated), "*only:" first when
    // nothing is to be added automatically.
    string _lightValue = "";
    List<(string Name, string Id)> _lightChoices = new();
    const int LightAuto = 0, LightNone = 1, LightOnly = 2, LightItem = 100;

    void FillLight(Game game, string select)
    {
        _lightValue = select;
        _lightChoices = CombatSetup.LightChoices(game);
        var (ids, _) = CombatSetup.LightSetting(select);
        foreach (string id in ids)
            if (_lightChoices.All(x => x.Id != id))
                _lightChoices.Add(((Catalog.FindItem(game, id)?.DisplayName.ToString() ?? id) + " (none left)", id));
        ShowLight();
    }

    // The menu's ticks and the button's text, from _lightValue.
    void ShowLight()
    {
        var (ids, only) = CombatSetup.LightSetting(_lightValue);
        bool off = _lightValue == CombatSetup.NoLight;
        PopupMenu pop = _light.GetPopup();
        pop.Clear();
        pop.AddRadioCheckItem("Automatic: just enough light, cheapest first", LightAuto);
        pop.AddRadioCheckItem("None", LightNone);
        pop.AddSeparator("Always use");
        for (int i = 0; i < _lightChoices.Count; i++) pop.AddCheckItem(_lightChoices[i].Name, LightItem + i);
        pop.AddSeparator();
        pop.AddCheckItem("Only the ticked ones (add nothing else)", LightOnly);
        pop.SetItemChecked(pop.GetItemIndex(LightAuto), !off && !only);
        pop.SetItemChecked(pop.GetItemIndex(LightNone), off);
        for (int i = 0; i < _lightChoices.Count; i++) pop.SetItemChecked(pop.GetItemIndex(LightItem + i), ids.Contains(_lightChoices[i].Id));
        pop.SetItemChecked(pop.GetItemIndex(LightOnly), only);
        pop.SetItemDisabled(pop.GetItemIndex(LightOnly), ids.Count == 0);
        var names = _lightChoices.Where(x => ids.Contains(x.Id)).Select(x => x.Name).ToList();
        _light.Text = off ? "none"
            : names.Count == 0 ? "automatic"
            : string.Join(" + ", names) + (only ? "" : ", then automatic");
    }

    void LightPicked(long id)
    {
        var (ids, only) = CombatSetup.LightSetting(_lightValue);
        if (id == LightAuto) { ids.Clear(); only = false; }
        else if (id == LightNone) { _lightValue = CombatSetup.NoLight; ShowLight(); LightChanged(); return; }
        else if (id == LightOnly) only = !only && ids.Count > 0;
        else if (id >= LightItem && id - LightItem < _lightChoices.Count)
        {
            string pick = _lightChoices[(int)(id - LightItem)].Id;
            if (!ids.Remove(pick)) ids.Add(pick);
            if (ids.Count == 0) only = false;
        }
        _lightValue = CombatSetup.LightValue(ids, only);
        ShowLight();
        LightChanged();
    }

    void LightChanged()
    {
        if (KitGame.Current is { } g) UpdateCombatNote(g);
        UpdateSummary();
    }

    /// <summary>The loadout this step would wear, as a loadout id ("" = whatever is on now).</summary>
    string LoadoutInEffect(Game game)
    {
        string g = SelectedGear;
        if (!_queue.State.AutoGear || g == Gear.Keep) return "";
        if (g == Gear.SkillDefault)
            return Gear.CombatId(game) is string cid && _queue.State.SkillGear.TryGetValue(cid, out string? d) ? d : "";
        return g;
    }

    void FillWeapons(Game game, string select)
    {
        _weapon.Clear();
        void Add(string text, string id, bool off = false)
        {
            _weapon.AddItem(text);
            _weapon.SetItemMetadata(_weapon.ItemCount - 1, id);
            _weapon.SetItemDisabled(_weapon.ItemCount - 1, off);
        }
        CombatSetup.LoadoutWeapon(game, LoadoutInEffect(game), out string own);
        Add($"loadout's own ({own})", "");
        Add("best I own against it", CombatSetup.Best);
        foreach (CombatSetup.Weapon w in CombatSetup.Owned(game))
            Add($"{w.Item.DisplayName} ({(w.Usable ? w.Stances : w.Why)})", w.Item.Id, !w.Usable);
        int at = 0;
        for (int i = 0; i < _weapon.ItemCount; i++) if (_weapon.GetItemMetadata(i).AsString() == select && !_weapon.IsItemDisabled(i)) at = i;
        _weapon.Select(at);
        _weapon.Disabled = !_queue.State.AutoGear;
    }

    void FillStances(Game game, string select)
    {
        _stance.Clear();
        void Add(string text, string id) { _stance.AddItem(text); _stance.SetItemMetadata(_stance.ItemCount - 1, id); }
        string w = SelectedWeapon;
        if (w == CombatSetup.Best)
        {
            Add("picked with the weapon", "");
            _stance.Select(0);
            _stance.Disabled = true;
            return;
        }
        Add("leave as is", "");
        Add("best for this weapon", CombatSetup.Best);
        var type = w.Length > 0
            ? CombatSetup.Owned(game).FirstOrDefault(x => x.Item.Id == w)?.W.Type
            : CombatSetup.LoadoutWeapon(game, LoadoutInEffect(game), out _)?.Type;
        if (type != null) foreach (var st in type.Stances) Add(st.DisplayName.ToString(), st.Id);
        int at = 0;
        for (int i = 0; i < _stance.ItemCount; i++) if (_stance.GetItemMetadata(i).AsString() == select) at = i;
        _stance.Select(at);
        _stance.Disabled = !_queue.State.AutoGear;
    }

    /// <summary>After the loadout or weapon changes: the other lists depend on it.</summary>
    void RefreshCombat()
    {
        Game? game = KitGame.Current;
        if (game == null || !_gearRow.Visible) { UpdateSummary(); return; }
        FillWeapons(game, SelectedWeapon);
        FillStances(game, SelectedStance);
        UpdateCombatNote(game);
        UpdateSummary();
    }

    /// <summary>The monster's defence per stance and the best weapon and stance you own for it.</summary>
    void UpdateCombatNote(Game game)
    {
        ActionRef? a = _do.Selected;
        _combatNote.TooltipText = "";
        if (a?.Target == Slayer.Target)
        {
            _combatNote.Text = Slayer.Summary(game) + " The step fights the highest master's task it can, moves on when one is done, and follows the Slayer tab's reroll and extend rules. Weapon and stance are picked per monster.";
            return;
        }
        var enemies = a == null ? new List<GamesByMalcs.Melvor2.Entities.Combat.Enemy>() : CombatSetup.Enemies(game, a);
        if (enemies.Count == 0) { _combatNote.Text = ""; return; }
        _combatNote.TooltipText = CombatSetup.DefenceText(game, enemies);
        _combatNote.MouseFilter = Control.MouseFilterEnum.Pass;
        string text = CombatSetup.WeakestText(game, enemies);
        string task = Slayer.TaskNote(game, enemies);
        if (task.Length > 0) text = task + " " + text;
        if (a != null && CombatSetup.LightText(game, a, SelectedLight) is { Length: > 0 } dark) text += "\n" + dark;
        var lw = CombatSetup.LoadoutWeapon(game, LoadoutInEffect(game), out string own);
        if (lw != null)
        {
            var style = lw.Type.Stances[0].CombatStyle;
            var best = CombatSetup.BestWeapon(game, enemies, style);
            if (best?.Weapon != null)
                text += $"\nBest {style.DisplayName} with your current gear: {best.Weapon.Item.DisplayName}"
                    + (best.Offhand != null ? $" with {best.Offhand.DisplayName}" : "")
                    + $", {best.Stance.DisplayName} stance, about {best.Dps:0.#} damage a second.";
            else if (style.MaxHitFormula is not GamesByMalcs.Melvor2.Entities.Combat.StrengthBonusMaxHitFormula)
                text += "\nMagic damage comes from the spell, so weapons are not ranked for it.";
        }
        _combatNote.Text = text;
    }

    void RefreshGearGrid()
    {
        foreach (Node n in _gearGrid.GetChildren()) { _gearGrid.RemoveChild(n); n.QueueFree(); }
        bool on = _queue.State.AutoGear;
        _gearKids.Modulate = on ? Colors.White : new Color(1, 1, 1, 0.45f);
        _optGauntlet.Disabled = !on;
        _optLight.Disabled = !on;
        _optPrayers.Disabled = !on;
        Game? game = KitGame.Current;
        if (game == null) return;
        List<Gear.Choice> loadouts = Gear.Loadouts(game);
        string? combatId = Gear.CombatId(game);
        _gearNote.Text = loadouts.Count == 0
            ? "This character has no loadouts yet."
            : "Combat steps wear this unless the step picks its own loadout (Melee for one monster, Magic for the next).";
        foreach (SkillChoice sk in Catalog.Skills(game).Where(k => k.Id == combatId))
        {
            var name = Kit.Label(sk.Name, null, 13);
            var pick = new OptionButton { CustomMinimumSize = new Vector2(190, 0) };
            pick.AddItem("leave as is");
            pick.SetItemMetadata(0, "");
            foreach (Gear.Choice l in loadouts)
            {
                pick.AddItem(l.Unlocked ? l.Name : l.Name + " (locked)");
                pick.SetItemMetadata(pick.ItemCount - 1, l.Id);
                pick.SetItemDisabled(pick.ItemCount - 1, !l.Unlocked);
            }
            pick.Disabled = !_queue.State.AutoGear;
            string cur = _queue.State.SkillGear.TryGetValue(sk.Id, out string? id) ? id : "";
            for (int i = 0; i < pick.ItemCount; i++) if (pick.GetItemMetadata(i).AsString() == cur) pick.Select(i);
            string skill = sk.Id;
            pick.ItemSelected += i =>
            {
                string chosen = pick.GetItemMetadata((int)i).AsString();
                _queue.SetOption(st => { if (chosen.Length == 0) st.SkillGear.Remove(skill); else st.SkillGear[skill] = chosen; });
            };
            if (sk.Icon != null) _gearGrid.AddChild(new TextureRect { Texture = Kit.Icon(sk.Icon), StretchMode = TextureRect.StretchModeEnum.KeepCentered });
            else _gearGrid.AddChild(new Control());
            _gearGrid.AddChild(name);
            _gearGrid.AddChild(pick);
            _gearGrid.AddChild(new Control { CustomMinimumSize = new Vector2(16, 0) });
        }
    }

    // ---- the table ----

    // Ticked rows if any, else the selected one.
    List<int> Rows() => _ticked.Count > 0 ? _ticked.Where(i => i < _queue.State.Steps.Count).OrderBy(i => i).ToList()
        : _selectedGroup.Length > 0 ? _queue.GroupRows(_selectedGroup)
        : _selected >= 0 && _selected < _queue.State.Steps.Count ? new List<int> { _selected } : new List<int>();

    // ---- groups ----

    string _selectedGroup = "";
    string _pressedGroup = "";
    readonly GroupFold _groups = new();
    QueueState? _groupsFor;

    HBoxContainer _groupNameRow = null!;
    Label _groupNameAsk = null!;
    LineEdit _groupName = null!;
    Button _groupNameOk = null!;
    Action<string>? _groupNameDone;

    /// <summary>Shows the name line under the list, filled with <paramref name="start"/> and selected to type over.</summary>
    void AskGroupName(string ask, string ok, string start, Action<string> done)
    {
        _groupNameAsk.Text = ask;
        _groupNameOk.Text = ok;
        _groupName.Text = start;
        _groupNameOk.Disabled = start.Trim().Length == 0;
        _groupNameDone = done;
        _groupNameRow.Visible = true;
        _groupName.GrabFocus();
        _groupName.SelectAll();
    }

    void GroupNameOk()
    {
        string n = _groupName.Text.Trim();
        if (n.Length == 0 || _groupNameDone == null) return;
        Action<string> done = _groupNameDone;
        _groupNameDone = null;
        _groupNameRow.Visible = false;
        done(n);
    }

    /// <summary>The group a list row heads ("" for a step row).</summary>
    static string GroupOf(TreeItem? it) =>
        it != null && it.GetMetadata(0).VariantType == Variant.Type.Nil && it.GetMetadata(1).VariantType == Variant.Type.String ? it.GetMetadata(1).AsString() : "";

    void ToggleFold(string g)
    {
        _groups.Toggle(g);
        Rebuild();
    }

    /// <summary>
    /// A plain left-click released on the heading it was pressed on folds or opens the group. Handled on release so a
    /// drag (which clears the press) still moves the group; the second press of a double-click is ignored, so a
    /// double-click folds or opens once, as it used to.
    /// </summary>
    void OnTableInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } mb) { if (e is InputEventMouseButton { Pressed: true }) _pressedGroup = ""; return; }
        bool plain = !mb.ShiftPressed && !mb.CtrlPressed && !mb.AltPressed && !mb.MetaPressed;
        if (mb.Pressed)
        {
            _pressedGroup = plain && !mb.DoubleClick ? GroupOf(_table.GetItemAtPosition(mb.Position)) : "";
            return;
        }
        string pressed = _pressedGroup;
        _pressedGroup = "";
        if (pressed.Length > 0 && GroupOf(_table.GetItemAtPosition(mb.Position)) == pressed)
            Callable.From(() => ClickGroup(pressed)).CallDeferred();
    }

    void ClickGroup(string g)
    {
        var rows = _queue.GroupRows(g);
        if (rows.Count == 0) return;
        _selectedGroup = g;
        _selected = rows[0];
        if (_where.Selected == 1) UpdateSummary();
        ToggleFold(g);
    }

    /// <summary>A group's heading row: its name, how far it is, and the arrow that shows whether it is folded.</summary>
    void GroupRow(TreeItem row, string g, Game? game, HashSet<Step> current)
    {
        var steps = _queue.State.Steps.Where(x => x.Group == g).ToList();
        bool folded = _groups.IsFolded(g);
        row.SetCellMode(0, TreeItem.TreeCellMode.String);
        row.SetEditable(0, false);
        row.SetText(0, "");
        row.SetMetadata(0, default(Variant));
        row.SetMetadata(1, g);
        Texture2D arrow = _table.GetThemeIcon(folded ? "arrow_collapsed" : "arrow", "Tree");
        if (row.GetButtonCount(0) == 0) row.AddButton(0, arrow, 0, false, "Click to fold or show its steps");
        else row.SetButton(0, 0, arrow);
        row.SetText(1, steps.FirstOrDefault()?.GroupName is { Length: > 0 } n ? n : "Steps added together");
        row.SetCustomColor(1, Kit.Parchment);
        row.SetTooltipText(1, "Steps kept together, in order. Click to show or fold its steps (folded at first; the running step's group opens by itself). Drag this line, or select it and use Up and Down, to move them all. Drag a step onto this line or among the steps to add it, or outside to take it out. Run from here inside them starts at the first. Right-click to rename or ungroup.");
        int done = steps.Count(x => x.Done && !x.PassedOver);
        row.SetTooltipText(2, "");
        row.SetText(2, $"{steps.Count} step{(steps.Count == 1 ? "" : "s")}, {done} done");
        row.SetCustomColor(2, Kit.Dim);
        Step? now = steps.FirstOrDefault(current.Contains);
        string state = now != null ? $"step {_queue.State.Steps.IndexOf(now) + 1}: {StateText(game, now, true)}" : done == steps.Count ? "done" : "";
        row.SetText(3, state);
        row.SetTooltipText(3, state);
        row.SetCustomColor(3, now != null ? StateColor(now) : Kit.Dim);
        if (g == _selectedGroup) row.Select(0); else row.Deselect(0);
    }

    void MoveRows(int by)
    {
        var rows = Rows();
        if (rows.Count == 0) return;
        bool ticked = _ticked.Count > 0;
        // One step of a group (not its heading): it moves inside the group. The heading moves the whole group.
        if (!ticked && rows.Count == 1 && _selectedGroup.Length == 0 && _queue.State.Steps[rows[0]].Group is { Length: > 0 } mg)
        {
            // At the group's top (Up) or bottom (Down) it steps out of the group, just past its edge.
            int row = rows[0];
            var gr = _queue.GroupRows(mg);
            int at = by < 0 && row == gr[0] ? _queue.PlaceStep(row, gr[0], "")
                : by > 0 && row == gr[^1] ? _queue.PlaceStep(row, gr[^1] + 1, "")
                : _queue.MoveInGroup(row, by < 0 ? row - 1 : row + 2);
            AfterMove(new List<int> { at }, false);
            return;
        }
        var moved = _queue.MoveMany(rows, by);
        AfterMove(moved, ticked);
    }

    void AfterMove(List<int> moved, bool ticked)
    {
        if (moved.Count == 0) return;
        _selected = moved[0];
        string g = _queue.State.Steps[moved[0]].Group;
        _selectedGroup = !ticked && g.Length > 0 && _queue.GroupRows(g).SequenceEqual(moved) ? g : "";
        if (ticked) _ticked.Set(moved); else _ticked.Clear();
        Rebuild();
    }

    void DuplicateRows()
    {
        var rows = Rows();
        if (rows.Count == 0) return;
        bool ticked = _ticked.Count > 0;
        AfterMove(_queue.Duplicate(rows), ticked);
    }

    /// <summary>Right-click a step: what the buttons below do, for that step (or every ticked one).</summary>
    void RowMenu()
    {
        if (_selected < 0 || _selected >= _queue.State.Steps.Count) return;
        if (_ticked.Count > 0 && !_ticked.Contains(_selected)) _ticked.Clear();
        int n = Rows().Count;
        string them = n > 1 ? (_ticked.Count > 0 ? $" ({n} ticked)" : $" (all {n} steps)") : "";
        if (_rowMenu == null)
        {
            _rowMenu = new PopupMenu { Theme = Kit.Theme };
            _rowMenu.IdPressed += id =>
            {
                switch (id)
                {
                    case 0: WithStep(Edit); break;
                    case 1: DuplicateRows(); break;
                    case 2: WithStep(i => { _tabPinned = false; _queue.Start(i); }); break;
                    case 3: AfterMove(_queue.MoveManyTo(Rows(), 0), _ticked.Count > 0); break;
                    case 4: { var r = Rows(); AfterMove(_queue.MoveManyTo(r, _queue.State.Steps.Count - r.Count), _ticked.Count > 0); break; }
                    case 5: RemoveRows(); break;
                    case 16: _queue.StopStep(remove: false); break;
                    case 17: _queue.StopStep(remove: true); break;
                    case 6: WithStep(MoveAfterOpeners); break;
                    case 7: WithStep(AddOpeners); break;
                    case 15: WithStep(MakeNeedsFirst); break;
                    case 8: _queue.Ungroup(Rows()); _selectedGroup = ""; break;
                    case 9: if (_queue.State.Steps[_selected].Group is { Length: > 0 } fg) ToggleFold(fg); break;
                    case 10:
                        {
                            // Kept as steps, not rows: the list can change while you type (a finished step taken off).
                            var picked = Rows().Select(r => _queue.State.Steps[r]).ToList();
                            AskGroupName($"Name the group of {picked.Count} steps", "Make the group", Queue.DefaultGroupName(picked), name =>
                            {
                                var still = picked.Select(st => _queue.State.Steps.IndexOf(st)).Where(r => r >= 0).ToList();
                                if (still.Count >= 2) AfterMove(_queue.GroupTogether(still, name), false);
                            });
                            break;
                        }
                    case 12:
                        {
                            string g = _queue.State.Steps[_selected].Group;
                            if (g.Length > 0) AskGroupName("Rename the group", "Rename", _queue.State.Steps[_selected].GroupName, name => _queue.RenameGroup(g, name));
                            break;
                        }
                    case 11: { int at = _queue.TakeOut(_selected); _selectedGroup = ""; AfterMove(new List<int> { at }, false); break; }
                    case 13:
                        {
                            // Into the group right above: at its end.
                            string ga = _selected > 0 ? _queue.State.Steps[_selected - 1].Group : "";
                            if (ga.Length > 0) AfterMove(new List<int> { _queue.PlaceStep(_selected, _selected, ga) }, false);
                            break;
                        }
                    case 14:
                        {
                            // Into the group right below: at its start.
                            string gb = _selected + 1 < _queue.State.Steps.Count ? _queue.State.Steps[_selected + 1].Group : "";
                            if (gb.Length > 0) AfterMove(new List<int> { _queue.PlaceStep(_selected, _selected + 1, gb) }, false);
                            break;
                        }
                }
            };
            _table.AddChild(_rowMenu);
            _groupMenu = new PopupMenu { Theme = Kit.Theme };
            _groupMenu.IdPressed += id =>
            {
                // Into a group anywhere in the list: at its end.
                int k = (int)id - MoveIntoBase;
                if (k >= 0 && k < _menuGroups.Count && _selected >= 0 && _queue.GroupRows(_menuGroups[k]) is { Count: > 0 } gr)
                    AfterMove(new List<int> { _queue.PlaceStep(_selected, gr[^1] + 1, _menuGroups[k]) }, false);
            };
            _rowMenu.AddChild(_groupMenu);
        }
        _rowMenu.Clear();
        _rowMenu.AddItem("Edit", 0);
        _rowMenu.SetItemDisabled(0, n > 1 || _selectedGroup.Length > 0);
        _rowMenu.AddItem("Duplicate" + them, 1);
        _rowMenu.AddItem("Run from here", 2);
        _rowMenu.SetItemDisabled(_rowMenu.GetItemIndex(2), n > 1);
        if (n == 1 && CanStop && _queue.CurrentSteps().First() == _queue.State.Steps[_selected])
        {
            _rowMenu.AddItem("Stop this step", 16);
            _rowMenu.AddItem("Stop this step and remove it", 17);
        }
        _rowMenu.AddSeparator();
        _rowMenu.AddItem("Move to the top" + them, 3);
        _rowMenu.AddItem("Move to the bottom" + them, 4);
        string grp = _queue.State.Steps[_selected].Group;
        var rows = Rows();
        // Ticked steps that aren't already exactly one group can become one.
        bool oneGroup = rows.Count > 1 && _queue.State.Steps[rows[0]].Group is { Length: > 0 } rg && _queue.GroupRows(rg).SequenceEqual(rows);
        // A step on its own next to a group can join it.
        var steps = _queue.State.Steps;
        string above = n == 1 && grp.Length == 0 && _selected > 0 ? steps[_selected - 1].Group : "";
        string below = n == 1 && grp.Length == 0 && _selected + 1 < steps.Count ? steps[_selected + 1].Group : "";
        if (grp.Length > 0 || (_ticked.Count > 1 && !oneGroup) || above.Length > 0 || below.Length > 0) _rowMenu.AddSeparator();
        if (_ticked.Count > 1 && !oneGroup) _rowMenu.AddItem($"Make the {_ticked.Count} ticked steps a group", 10);
        if (above.Length > 0) _rowMenu.AddItem($"Put it in the group above ({Clip(steps[_selected - 1].GroupName)})", 13);
        if (below.Length > 0) _rowMenu.AddItem($"Put it in the group below ({Clip(steps[_selected + 1].GroupName)})", 14);
        // One step: put it in any group, wherever that group is (at its end), with no dragging.
        _menuGroups.Clear();
        if (n == 1 && _selectedGroup.Length == 0)
            foreach (Step s in steps)
                if (s.Group.Length > 0 && s.Group != grp && !_menuGroups.Contains(s.Group)) _menuGroups.Add(s.Group);
        if (_menuGroups.Count > 0)
        {
            if (grp.Length == 0 && _ticked.Count <= 1 && above.Length == 0 && below.Length == 0) _rowMenu.AddSeparator();
            _groupMenu.Clear();
            for (int k = 0; k < _menuGroups.Count; k++) _groupMenu.AddItem(Clip(GroupTitle(_menuGroups[k])), MoveIntoBase + k);
            _rowMenu.AddSubmenuNodeItem("Move into a group", _groupMenu);
        }
        if (grp.Length > 0)
        {
            _rowMenu.AddItem("Rename the group", 12);
            _rowMenu.AddItem(_groups.IsFolded(grp) ? "Show the group's steps" : "Fold the group", 9);
            if (n == 1 && _selectedGroup.Length == 0) _rowMenu.AddItem("Take this step out of the group", 11);
            _rowMenu.AddItem("Ungroup (the steps move on their own again)", 8);
        }
        if (n == 1 && KitGame.Current is Game mg && PlanData.Loaded is { } md && Queue.Shortfall(mg, md, _queue.State.Steps[_selected]) is { Count: > 0 } shortfall)
        {
            _rowMenu.AddSeparator();
            _rowMenu.AddItem("Make what it needs first (" + string.Join(", ", shortfall.Select(x => $"{x.Need - x.Have:N0} {x.Name}")) + ")", 15);
        }
        if (n == 1 && _outOfOrder.TryGetValue(_queue.State.Steps[_selected], out var lk))
        {
            _rowMenu.AddSeparator();
            if (lk.After >= 0) _rowMenu.AddItem($"Move after step {lk.After + 1}, which opens it", 6);
            else if (lk.CanOpen) _rowMenu.AddItem("Put what opens it before it", 7);
        }
        _rowMenu.AddSeparator();
        _rowMenu.AddItem("Remove" + them, 5);
        _rowMenu.Position = (Vector2I)(_table.GetScreenTransform() * _table.GetLocalMousePosition());
        _rowMenu.Popup();
    }

    const int MoveIntoBase = 1000;   // "Move into a group" ids: MoveIntoBase + index in _menuGroups
    readonly List<string> _menuGroups = new();
    PopupMenu _groupMenu = null!;

    static string Clip(string t) => t.Length > 40 ? t[..39].TrimEnd() + "..." : t;

    void RemoveRows()
    {
        var rows = Rows();
        if (rows.Count == 0) return;
        _selected = -1;
        _ticked.Clear();
        _queue.RemoveMany(rows);
    }

    void ToggleTicks()
    {
        int n = _queue.State.Steps.Count;
        if (_ticked.Count == n) _ticked.Clear(); else _ticked.Set(Enumerable.Range(0, n));
        Rebuild();
    }

    ActionRef? _idleShownFor;

    static bool SameAction(ActionRef? a, ActionRef? b) =>
        a == null || b == null ? a == b : a.Entity == b.Entity && a.Target == b.Target && a.Area == b.Area;

    void UpdateTickHint() =>
        _stepHint.Text = _ticked.Count > 0 ? $"{_ticked.Count} ticked: Up, Down, Remove and dragging move them together" : "tick steps to move or remove several; drag to reorder; double-click to edit";

    bool _dragOne;   // one step dragged on its own (not ticked, not a heading): it can join or leave a group

    void SetUpDragging()
    {
        _table.SetDragForwarding(
            Callable.From((Vector2 at) =>
            {
                _pressedGroup = "";
                TreeItem? item = _table.GetItemAtPosition(at);
                if (item == null) return default(Variant);
                string g = GroupOf(item);
                if (g.Length == 0 && item.GetMetadata(0).VariantType == Variant.Type.Nil) return default(Variant);
                int i = g.Length > 0 ? -1 : item.GetMetadata(0).AsInt32();
                // A ticked row drags every ticked row with it, and a group's heading drags the group. One step on its own
                // goes where it's dropped: into a group when dropped among its steps or on its heading, out of one when
                // dropped outside it.
                _dragOne = g.Length == 0 && !_ticked.Contains(i) && i >= 0 && i < _queue.State.Steps.Count;
                IEnumerable<int> picked = g.Length > 0 ? _queue.GroupRows(g) : _ticked.Contains(i) ? _ticked.ToArray() : new[] { i };
                int[] rows = _dragOne ? new[] { i } : _queue.WithGroups(picked).ToArray();
                if (rows.Length == 0) return default(Variant);
                string group = _queue.State.Steps[rows[0]].Group;
                // The preview names what's dragged, and its second line says where the drop would put it (updated as
                // the mouse moves), since the list's own line can't show "into this group" apart from "below it".
                var lines = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                var preview = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                preview.AddThemeStyleboxOverride("panel", new StyleBoxFlat
                {
                    BgColor = new Color(0.07f, 0.07f, 0.08f, 0.95f),
                    BorderColor = new Color(Kit.Gold.R, Kit.Gold.G, Kit.Gold.B, 0.6f),
                    BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
                    CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
                    ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 4, ContentMarginBottom = 4,
                });
                preview.AddChild(lines);
                lines.AddChild(Kit.Label(!_dragOne && group.Length > 0 && rows.All(r => _queue.State.Steps[r].Group == group) ? _queue.State.Steps[rows[0]].GroupName
                    : rows.Length > 1 ? $"{rows.Length} steps" : item.GetText(1).Trim(), Kit.Text));
                _dragNote = Kit.Label("", Kit.Gold);
                lines.AddChild(_dragNote);
                _table.SetDragPreview(preview);
                _table.DropModeFlags = (int)Tree.DropModeFlagsEnum.Inbetween | (_dragOne ? (int)Tree.DropModeFlagsEnum.OnItem : 0);
                return Variant.From(rows);
            }),
            Callable.From((Vector2 at, Variant data) =>
            {
                if (data.VariantType != Variant.Type.PackedInt32Array) return false;
                ShowDropPlace(at, data.AsInt32Array());
                return true;
            }),
            Callable.From((Vector2 at, Variant data) =>
            {
                // Which part of the row it landed on is read while the drop mode is still set: with the mode cleared
                // first, every drop read as the row's top edge (onto a heading went above the group, below a group's
                // first step went to its top, under a folded group did nothing).
                TreeItem? item = _table.GetItemAtPosition(at);
                int section = _table.GetDropSectionAtPosition(at);
                _table.DropModeFlags = 0;
                int[] rows = data.AsInt32Array();
                if (rows.Length == 0) { EndDrag(""); return; }
                if (_dragOne && rows.Length == 1)
                {
                    _dragOne = false;
                    var (place, joins) = DropPlace(item, section);
                    EndDrag(joins);   // groups opened by hovering fold again, except the one it joined
                    AfterMove(new List<int> { _queue.PlaceStep(rows[0], place, joins) }, false);
                    return;
                }
                // Where the drop lands in the list, then without the moved rows above it.
                int to = ManyPlace(item, section);
                EndDrag("");
                bool up = to < rows[0];
                to -= rows.Count(r => r < to);
                bool ticked = _ticked.Count > 0 && rows.All(_ticked.Contains);
                AfterMove(_queue.MoveManyTo(rows, to, up), ticked);
            }));
    }

    Label? _dragNote;    // the drag preview's second line: where the drop would go; set while a drag is on
    TreeItem? _tinted;   // the group heading a drop would put the step into, tinted while dragging

    // Holding a dragged step on a folded group's heading opens the group after a second, so it can be dropped at an
    // exact place inside. Groups opened that way fold again when the drag ends, except the one the step went into.
    const double HoverOpenSeconds = 1.0;
    string _hoverGroup = "";
    double _hoverSince;
    readonly HashSet<string> _hoverOpened = new();
    VScrollBar? _tableScroll;
    ulong _scrollAt;

    /// <summary>Ends a drag's extras: the tint, the preview line, and groups opened by hovering (all but
    /// <paramref name="keepOpen"/>). Returns true when a group was folded again.</summary>
    bool EndDrag(string keepOpen)
    {
        Tint(null);
        _dragNote = null;
        _hoverGroup = "";
        _scrollAt = 0;
        bool folded = false;
        foreach (string g in _hoverOpened)
            if (g != keepOpen && _groups.IsOpen(g)) { _groups.Fold(g); folded = true; }
        _hoverOpened.Clear();
        return folded;
    }

    /// <summary>While dragging, every frame: opens a folded group held on long enough, and scrolls the list when the
    /// pointer is near its top or bottom edge (faster the closer it gets).</summary>
    void DragFrame()
    {
        if (_dragNote == null) return;
        if (!_table.GetViewport().GuiIsDragging())
        {
            if (EndDrag("")) Rebuild();   // a drag let go outside the list, or cancelled
            return;
        }
        double now = Time.GetTicksMsec() / 1000.0;
        if (_hoverGroup.Length > 0 && now - _hoverSince >= HoverOpenSeconds && _groups.IsFolded(_hoverGroup))
        {
            _groups.Open(_hoverGroup);
            _hoverOpened.Add(_hoverGroup);
            _hoverGroup = "";
            _tinted = null;   // the rows are refilled, which clears the tint
            Rebuild();
        }
        ulong ms = Time.GetTicksMsec();
        double dt = _scrollAt == 0 ? 0 : Math.Min(0.1, (ms - _scrollAt) / 1000.0);
        _scrollAt = ms;
        Vector2 m = _table.GetLocalMousePosition();
        if (m.X < 0 || m.X > _table.Size.X || dt <= 0) return;
        const float edge = 48;
        float push = m.Y < edge ? -(edge - Math.Max(m.Y, -edge)) : m.Y > _table.Size.Y - edge ? Math.Min(m.Y - (_table.Size.Y - edge), 2 * edge) : 0;
        if (push == 0) return;
        _tableScroll ??= _table.GetChildren(true).OfType<VScrollBar>().FirstOrDefault();
        if (_tableScroll is not { Visible: true }) return;
        _tableScroll.Value += push * 12 * dt;   // up to about 1,150 px a second at the very edge
    }

    /// <summary>Where ticked steps or a group land: the row to put them before (below the last row: the end).</summary>
    int ManyPlace(TreeItem? item, int section)
    {
        int to = _queue.State.Steps.Count;
        bool below = section > 0;
        if (item != null && GroupOf(item) is { Length: > 0 } dg)
        {
            var gr = _queue.GroupRows(dg);
            if (gr.Count > 0) to = below ? gr[^1] + 1 : gr[0];
        }
        else if (item != null && item.GetMetadata(0).VariantType != Variant.Type.Nil)
            to = item.GetMetadata(0).AsInt32() + (below ? 1 : 0);
        return to;
    }

    string GroupTitle(string g) =>
        _queue.State.Steps.FirstOrDefault(x => x.Group == g)?.GroupName is { Length: > 0 } n ? n : "Steps added together";

    /// <summary>"before X" for the row a move puts things in front of, naming a group by its heading.</summary>
    string BeforeText(int to)
    {
        var steps = _queue.State.Steps;
        if (to >= steps.Count) return "at the end of the list";
        Step n = steps[to];
        return n.Group.Length > 0 && (to == 0 || steps[to - 1].Group != n.Group) ? $"before group {GroupTitle(n.Group)}" : $"before {Queue.Label(n)}";
    }

    /// <summary>While dragging: says in the preview where the drop would go, and tints the heading of a group it would join.</summary>
    void ShowDropPlace(Vector2 at, int[] rows)
    {
        if (_dragNote == null) return;
        var steps = _queue.State.Steps;
        TreeItem? item = _table.GetItemAtPosition(at);
        // One step: over a heading the row has three parts (above it, into the group, below it); over a step only two
        // (before it, after it), so the line is always where it lands and each part is half a row, not a quarter.
        if (_dragOne)
            _table.DropModeFlags = (int)Tree.DropModeFlagsEnum.Inbetween | (GroupOf(item).Length > 0 ? (int)Tree.DropModeFlagsEnum.OnItem : 0);
        int section = _table.GetDropSectionAtPosition(at);
        string text, into = "";
        if (_dragOne && rows.Length == 1 && rows[0] >= 0 && rows[0] < steps.Count)
        {
            int row = rows[0];
            Step s = steps[row];
            var (to, g) = DropPlace(item, section);
            into = g;
            if (s.Group == g && (to == row || to == row + 1)) text = "stays where it is";
            else if (g.Length > 0)
            {
                var gr = _queue.GroupRows(g).Where(r => r != row).ToList();
                string where = gr.Count == 0 || to <= gr[0] ? ", at the top" : to > gr[^1] ? ", at the end" : $", {BeforeText(to)}";
                text = $"into group {GroupTitle(g)}{where}";
            }
            else if (s.Group.Length > 0)
            {
                var gr = _queue.GroupRows(s.Group);
                text = to <= gr[0] ? $"out of group {GroupTitle(s.Group)}, above it"
                    : to > gr[^1] ? $"out of group {GroupTitle(s.Group)}, {BeforeText(to)}" : $"out of group {GroupTitle(s.Group)}";
            }
            else text = BeforeText(to);
        }
        else
        {
            int to = ManyPlace(item, section);
            bool together = rows.Length > 0 && rows[^1] - rows[0] == rows.Length - 1;
            text = together && to >= rows[0] && to <= rows[^1] + 1 ? "stays where it is" : BeforeText(Queue.Snap(steps, to, to < rows[0]));
        }
        // Held on a folded heading's middle: say it will open, and time the hold (DragFrame opens it).
        string held = item != null && GroupOf(item) is { Length: > 0 } hh && section == 0 && _groups.IsFolded(hh) ? hh : "";
        if (held != _hoverGroup) { _hoverGroup = held; _hoverSince = Time.GetTicksMsec() / 1000.0; }
        if (held.Length > 0) text += " (hold here to open it)";
        _dragNote.Text = "\u2192 " + text;
        TreeItem? heading = null;
        if (into.Length > 0)
            for (TreeItem? it = _table.GetRoot()?.GetFirstChild(); it != null && heading == null; it = it.GetNext())
                if (GroupOf(it) == into) heading = it;
        Tint(heading);
    }

    void Tint(TreeItem? heading)
    {
        if (heading == _tinted) return;
        if (_tinted != null && GodotObject.IsInstanceValid(_tinted)) for (int c = 0; c < _table.Columns; c++) _tinted.ClearCustomBgColor(c);
        _tinted = heading;
        if (heading != null) for (int c = 0; c < _table.Columns; c++) heading.SetCustomBgColor(c, new Color(Kit.Gold.R, Kit.Gold.G, Kit.Gold.B, 0.22f));
    }

    /// <summary>
    /// Where one dragged step lands: the row to put it before (in the list as it is now) and the group it joins ("" for
    /// none). Inside a group means on its heading (to the end), just under its heading, or among its steps; above the
    /// heading or below its last step is outside it.
    /// </summary>
    (int To, string Group) DropPlace(TreeItem? item, int section)
    {
        var steps = _queue.State.Steps;
        if (item == null) return (steps.Count, "");
        if (GroupOf(item) is { Length: > 0 } hg)
        {
            var gr = _queue.GroupRows(hg);
            if (gr.Count == 0) return (steps.Count, "");
            // Above the heading: before the group. On it: into the group, at its end. Below it: at the group's top
            // when its steps show; when it's folded, the line under it means after the group.
            if (section < 0) return (gr[0], "");
            if (section == 0) return (gr[^1] + 1, hg);
            return _groups.IsFolded(hg) ? (gr[^1] + 1, "") : (gr[0], hg);
        }
        if (item.GetMetadata(0).VariantType == Variant.Type.Nil) return (steps.Count, "");
        int t = item.GetMetadata(0).AsInt32();
        if (t < 0 || t >= steps.Count) return (steps.Count, "");
        string g = steps[t].Group;
        if (section < 0) return (t, g);
        // Below a step: inside its group, except below the group's last step, which is outside it.
        bool last = g.Length > 0 && (t + 1 >= steps.Count || steps[t + 1].Group != g);
        return (t + 1, last ? "" : g);
    }

    // Steps whose action is locked with nothing before them that opens it: the queue would skip them where they are.
    // After: the step that, once run, opens it (to move it below), or -1. CanOpen: Course can plan what opens it.
    readonly Dictionary<Step, (string Left, int After, bool CanOpen)> _outOfOrder = new();
    double _orderAt;
    int _orderSig;   // the steps the order was last checked for

    void CheckOrder(Game? game)
    {
        _outOfOrder.Clear();
        _orderAt = Time.GetTicksMsec() / 1000.0 + 5;
        if (game == null) return;
        var steps = _queue.State.Steps;
        for (int i = 0; i < steps.Count; i++)
        {
            Step s = steps[i];
            if (s.Done || s.PassedOver || (s.IsBest && s.Action.Target != Starter.BestTarget) || s.IsSlayer || s.IsSell || s.IsShop || s.IsOpen || s.IsBury) continue;
            if (!Opener.IsShut(game, s.Action)) continue;
            string left = Opener.Uncovered(game, s.Action, steps.Take(i));
            if (left.Length == 0) continue;
            int after = -1;
            for (int j = i + 1; j < steps.Count && after < 0; j++)
                if (Opener.Uncovered(game, s.Action, steps.Take(j + 1).Where(x => x != s)).Length == 0) after = j;
            _outOfOrder[s] = (left, after, after < 0 && Opener.Steps(game, s.Action) is { Count: > 0 });
        }
    }

    /// <summary>Moves a locked step to just after the step that opens it.</summary>
    void MoveAfterOpeners(int i)
    {
        if (!_outOfOrder.TryGetValue(_queue.State.Steps[i], out var lk) || lk.After < 0) return;
        // Taken out first, the opener moves up one: its old index is the place right after it.
        AfterMove(_queue.MoveManyTo(new[] { i }, lk.After), false);
    }

    /// <summary>Puts the steps that open a locked step right before it.</summary>
    void MakeNeedsFirst(int i)
    {
        if (KitGame.Current is not Game game) return;
        Step step = _queue.State.Steps[i];
        int added = _queue.MakeNeedsFirst(game, step);
        if (added == 0) return;
        _selected = _queue.State.Steps.IndexOf(step);
        Rebuild();
    }

    void AddOpeners(int i)
    {
        Game? game = KitGame.Current;
        if (game == null) return;
        Step step = _queue.State.Steps[i];
        List<Step>? open = Opener.Steps(game, step.Action);
        if (open is not { Count: > 0 }) return;
        if (step.Group.Length > 0)
        {
            // Inside its group, right before it (a plain insert would land after the group).
            foreach (Step o in open) { o.Group = step.Group; o.GroupName = step.GroupName; }
            _queue.InsertInGroup(i, open);
            _selStep = step;
        }
        else
        {
            Step grouped = step.Copy();
            Queue.AsGroup(open.Append(grouped), $"{Queue.Label(step)}, {step.GoalText()}");
            _queue.Replace(i, grouped);
            _queue.Insert(i, open);
            _selStep = grouped;
        }
        Rebuild();
    }

    /// <summary>The queue is on a step (running, or paused part way), so there is one to stop.</summary>
    bool CanStop => (_queue.State.Running || _queue.CanResume) && _queue.CurrentSteps().Any();

    void Rebuild()
    {
        var st = _queue.State;
        _run.Text = st.Running ? "Pause" : _queue.CanResume ? "Resume" : "Start";
        _run.TooltipText = st.Running ? "Stop where it is. Resume carries on with the same step, keeping its count and timer."
            : _queue.CanResume ? "Carry on from where it paused. To start over from the top, use Run from here on step 1."
            : "Run the steps from the top.";
        _stop.Visible = CanStop;
        _undo.Disabled = _queue.UndoWhat.Length == 0;
        _undo.TooltipText = _queue.UndoWhat.Length == 0 ? "Nothing to undo" : "Undo: " + _queue.UndoWhat;
        RefreshQueuePick();
        // Loading a queue or Undo can change the idle action: show it.
        if (KitGame.Current is Game ig && !SameAction(_idleShownFor, st.Idle))
        {
            _idleShownFor = st.Idle;
            if (!SameAction(_idle.Selected, st.Idle)) { _idle.Fill(ig); _idle.Show(st.Idle); }
        }
        if (st.Running && !_tabPinned && _panels.Any(p => p.Visible)) ShowTab(-1);
        if (_tab == 3 && _panels[3].Visible) RefreshHistory();
        UpdateHistoryBadge();
        if (_tab == 2 && _panels[2].Visible) RefreshCurrent();

        // Rows are updated in place (Kit.Rows), so the list keeps its scroll position while the queue runs.
        // A group gets a heading row above its steps; groups start folded, showing only the heading.
        if (!ReferenceEquals(_groupsFor, st)) { _groupsFor = st; _groups.Clear(); }
        else _groups.Prune(st.Steps);
        // The running step stays in sight: its group opens when the queue reaches it.
        var running = new HashSet<Step>(st.Running ? _queue.CurrentSteps() : Enumerable.Empty<Step>());
        _groups.FollowRunning(running.FirstOrDefault(x => x.Group.Length > 0)?.Group ?? "");
        var shown = new List<(int Step, string Group)>();
        for (int i = 0; i < st.Steps.Count; i++)
        {
            string g = st.Steps[i].Group;
            if (g.Length > 0 && (i == 0 || st.Steps[i - 1].Group != g)) shown.Add((-1, g));
            if (g.Length == 0 || !_groups.IsFolded(g)) shown.Add((i, ""));
        }
        if (_selectedGroup.Length > 0 && !st.Steps.Any(x => x.Group == _selectedGroup)) _selectedGroup = "";
        // One blank row after the last: dropping on it puts steps at the very end, even when the list fills the table
        // (a folded group last has no "below it" of its own, and a full list leaves no empty space under the rows).
        TreeItem[] rows = Kit.Rows(_table, shown.Count + 1);
        Game? game = KitGame.Current;
        // The order check is the slow part (every locked step against every step before it). It runs when the steps
        // themselves change (added, removed, moved, edited, finished), and every 5 s for levels and unlocks gained;
        // not on every progress tick.
        int orderSig = 17;
        foreach (Step s in st.Steps)
            orderSig = unchecked(orderSig * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s) * 4 + (s.Done ? 1 : 0) + (s.PassedOver ? 2 : 0));
        if (orderSig != _orderSig || Time.GetTicksMsec() / 1000.0 >= _orderAt) { _orderSig = orderSig; CheckOrder(game); }
        var current = running;
        int sel = _selected;
        for (int d = 0; d < shown.Count; d++)
        {
            TreeItem row = rows[d];
            while (row.GetButtonCount(0) > 0) row.EraseButton(0, 0);
            row.SetMetadata(1, default(Variant));
            if (shown[d].Step < 0) { GroupRow(row, shown[d].Group, game, current); continue; }
            int i = shown[d].Step;
            Step s = st.Steps[i];
            row.SetMetadata(0, i);
            row.SetCellMode(0, TreeItem.TreeCellMode.Check);
            row.SetEditable(0, true);
            row.SetChecked(0, _ticked.Contains(i));
            row.SetText(0, (i + 1).ToString());
            if (game != null)
            {
                Texture2D? icon = (s.IsSell || s.IsShop || s.IsOpen || s.IsBury) && s.Item.Length > 0 && s.Item != PrayerCare.AnyBones ? Catalog.ItemIcon(game, s.Item) : s.IsBury ? null : Catalog.ActionIcon(game, s.Effective);
                row.SetIcon(1, Kit.Icon(icon));
            }
            string extra = DoExtra(game, s);
            string indent = s.Group.Length > 0 ? "      " : "";
            row.SetText(1, indent + Queue.Label(s) + extra);
            if (extra.Length > 0) row.SetTooltipText(1, "Set up when this step starts:" + extra.TrimStart(','));
            string ends = s.GoalText() + (s.OnlyIf.Count > 0 ? $" ({s.ConditionText()})" : "");
            row.SetText(2, ends);
            row.SetTooltipText(2, s.Or.Count > 0 || s.OnlyIf.Count > 0
                ? string.Join("\n", s.Goals.Select((g, n) => (n == 0 ? "Runs " : "or ") + g.Text(s)).Concat(s.OnlyIf.Select((c, n) => (n == 0 ? "Only if " : "and ") + c.Text())))
                  + (s.OnlyIf.Count > 0 ? s.IfNot == IfNot.Wait ? "\nElse it waits" : "\nElse it is skipped" : "")
                : "");
            string state = StateText(game, s, current.Contains(s));
            row.SetText(3, state);
            row.SetTooltipText(3, StateTip(s, state));
            row.SetCustomColor(0, Kit.Dim);
            row.SetCustomColor(3, StateColor(s));
            if (s.Done) { row.SetCustomColor(1, Kit.Dim); row.SetCustomColor(2, Kit.Dim); }
            if (current.Contains(s)) for (int col = 0; col < 4; col++) row.SetCustomBgColor(col, s_currentRow);
            if (i == sel && _selectedGroup.Length == 0) row.Select(0); else row.Deselect(0);
        }
        if (shown.Count > 0)
        {
            TreeItem end = rows[shown.Count];
            while (end.GetButtonCount(0) > 0) end.EraseButton(0, 0);
            end.SetCellMode(0, TreeItem.TreeCellMode.String);
            end.SetEditable(0, false);
            end.SetMetadata(0, default(Variant));
            end.SetMetadata(1, default(Variant));
            for (int col = 0; col < 4; col++) { end.SetText(col, ""); end.SetSelectable(col, false); }
            end.Deselect(0);
            end.SetTooltipText(2, "");
            end.SetTooltipText(1, "Drop steps here to put them at the end of the list");
        }
        UpdateTickHint();
        if (st.Steps.Count == 0)
        {
            TreeItem hint = rows[0];
            while (hint.GetButtonCount(0) > 0) hint.EraseButton(0, 0);
            hint.SetCellMode(0, TreeItem.TreeCellMode.String);
            hint.SetEditable(0, false);
            hint.SetMetadata(0, default(Variant));
            hint.SetMetadata(1, default(Variant));
            for (int col = 0; col < 4; col++) hint.SetText(col, "");
            hint.SetText(1, game == null ? "Load a character to pick actions." : "No steps yet. Add a step or plan an item above.");
            hint.SetCustomColor(1, Kit.Dim);
            for (int col = 0; col < 4; col++) hint.SetSelectable(col, false);
        }
        _finishAt = 0;   // the steps changed
        UpdateStatus();
    }

    /// <summary>For combat steps: the loadout, weapon and stance the step sets up.</summary>
    string DoExtra(Game? game, Step s)
    {
        var st = _queue.State;
        if (game == null || !st.AutoGear) return "";
        if (_queue.SetOf(s) is BeltSet bs) return $", toolbelt {bs.Name}";
        if (!Gear.IsCombat(game, s.Action.Entity)) return "";
        string? g = Gear.Wanted(game, st, s);
        return (g != null ? $", wearing {Gear.Name(game, g)}" : "") + CombatText(game, s);
    }

    static Button WithTip(Button b, string tip) { b.TooltipText = tip; return b; }

    string SelectedBelt => _belt.Selected < 0 ? "" : _belt.GetItemMetadata(_belt.Selected).AsString();

    string _beltSkill = "";

    void OpenBelts()
    {
        _tabPinned = true;
        ShowTab(5);
        if (_beltSkill.Length > 0) _beltEditor.ShowSkill(_beltSkill);
    }

    void FillBelt(string skill, string select)
    {
        _belt.Clear();
        BeltSet? def = _queue.State.Belts.FirstOrDefault(b => b.Skill == skill && b.Default);
        if (def != null)
        {
            // No set of its own: the skill's default goes on.
            _belt.AddItem($"the skill's default set ({def.Name})");
            _belt.SetItemMetadata(0, "");
            _belt.AddItem("leave the toolbelt as it is");
            _belt.SetItemMetadata(1, Belts.Leave);
            _belt.Select(select == Belts.Leave ? 1 : 0);
        }
        else
        {
            _belt.AddItem("leave the toolbelt as it is");
            _belt.SetItemMetadata(0, "");
        }
        foreach (BeltSet b in _queue.State.Belts.Where(b => b.Skill == skill))
        {
            _belt.AddItem(b.Name + (b.Slots.Any(x => x.Refill > 0) ? " (refills)" : ""));
            _belt.SetItemMetadata(_belt.ItemCount - 1, b.Id);
            if (b.Id == select) _belt.Select(_belt.ItemCount - 1);
        }
        if (_belt.Selected < 0) _belt.Select(0);
        bool none = _queue.State.Belts.All(b => b.Skill != skill);
        _belt.Visible = _beltEdit.Visible = !none;
        _beltNone.Visible = _beltMake.Visible = none;
        _beltSkill = skill;
        _beltNone.Text = $"No {Catalog.Skills(KitGame.Current!).FirstOrDefault(k => k.Id == skill)?.Name ?? "toolbelt"} sets yet, so the toolbelt stays as it is.";
        _belt.TooltipText = "A toolbelt set to put on when this step starts. Make sets in the Toolbelts tab; a set marked as the skill's default goes on for every step without its own.";
    }

    static string CombatText(Game game, Step s)
    {
        string w = s.Weapon == CombatSetup.Best ? ", best weapon" : s.Weapon.Length > 0 ? ", " + (Catalog.FindItem(game, s.Weapon)?.DisplayName.ToString() ?? "a weapon") : "";
        string st = s.Stance == CombatSetup.Best ? ", best stance"
            : s.Stance.Length > 0 ? ", " + (CombatSetup.AllStances(game).FirstOrDefault(x => x.Id == s.Stance)?.DisplayName.ToString() ?? s.Stance) : "";
        var (lightIds, lightOnly) = CombatSetup.LightSetting(s.Light);
        string lit = s.Light == CombatSetup.NoLight ? ", no light"
            : lightIds.Count > 0 ? ", with " + string.Join(" + ", lightIds.Select(id => Catalog.FindItem(game, id)?.DisplayName.ToString() ?? "a light")) + (lightOnly ? " only" : "")
            : "";
        return (s.Weapon == CombatSetup.Best ? w + " and stance" : w + st) + lit;
    }

    /// <summary>What Most GP or Fastest XP would pick now, best first, with its rate: so you can see why.</summary>
    // The summary is written again on every keystroke and pick in the form; the ranking behind "Top picks" (every action
    // of the skill scored) is kept for 2 seconds per skill and setting.
    static (string Key, double At, string Text) s_topPicks;

    static string TopPicks(Game game, Step s)
    {
        if (PlanData.Loaded == null) return "";
        string key = $"{game.CharacterName}|{s.Action.Entity}|{s.IsGold}|{s.Funding}|{s.UseRewardMode}";
        double now = Time.GetTicksMsec() / 1000.0;
        if (s_topPicks.Key == key && now - s_topPicks.At < 2) return s_topPicks.Text;
        string text = RankPicks(game, s);
        s_topPicks = (key, now, text);
        return text;
    }

    static string RankPicks(Game game, Step s)
    {
        var picks = s.IsGold
            ? Starter.GoldScored(game, s.Action.Entity, s.Funding).Take(5).Select(x => (x.Ref, Value: x.Gp, Unit: "GP")).ToList()
            : Starter.BestScored(game, s.Action.Entity, s.Funding, s.UseRewardMode).Take(5).Select(x => (x.Ref, Value: x.Xp, Unit: "XP")).ToList();
        if (picks.Count == 0)
            return s.Funding == Funding.Bank && !Opener.IsShut(game, s.Action)
                ? ". Nothing fits right now: the bank has no ingredients for it (Gather the ingredients itself gets them)"
                : ". Nothing fits right now";
        return ". Top picks now: " + string.Join(", ", picks.Select((x, i) =>
            $"{i + 1}. {x.Ref.Label}" + (double.IsNaN(x.Value) ? "" : $" ({x.Value:N0} {x.Unit}/h)")));
    }

    string StateText(Game? game, Step s, bool current)
    {
        if (!current && !s.Done && _outOfOrder.TryGetValue(s, out var lk))
            return lk.After >= 0 ? $"locked until step {lk.After + 1}" : "locked, nothing before it opens it";
        string progress = _queue.Progress(game, s);
        string state = s.PassedOver ? (s.PassedAfterStart ? "stopped early (queue started below)" : "not run (queue started below)") : s.State.Length > 0 ? s.State : s.Done ? "done" : current ? "starting" : "";
        return state.Length == 0 ? progress : progress.Length == 0 ? state : $"{state}  {progress}";
    }

    string StateTip(Step s, string state) =>
        !s.Done && _outOfOrder.TryGetValue(s, out var lk) && state.StartsWith("locked")
            ? $"Needs {lk.Left}. " + (lk.After >= 0
                ? $"Step {lk.After + 1} opens it, so as it stands the queue would skip this step. Right-click it and pick Move after step {lk.After + 1}, or drag it below."
                : lk.CanOpen ? "Nothing before it opens it, so the queue would skip it. Right-click it and pick Put what opens it before it."
                : "Course can't plan what opens it (a quest, or an item you need), so the queue will skip it until it opens.")
            : state;

    Color StateColor(Step s) =>
        !s.Done && !s.State.StartsWith("running") && _outOfOrder.ContainsKey(s) ? Kit.Gold :
        s.State.StartsWith("running") ? Kit.Good : s.State.StartsWith("waiting") ? Kit.Gold : s.State == "skipped" ? Kit.Bad : s.Done ? Kit.Dim : Kit.Text;

    void UpdateStatus()
    {
        var st = _queue.State;
        int done = st.Steps.Count(x => x.Done && !x.PassedOver);
        _status.Text = st.Running ? $"{done}/{st.Steps.Count} done. {_queue.Status}"
            : st.Steps.Count == 0 ? "Add steps, then Start." : _queue.Status;
        int locked = _outOfOrder.Count(kv => !kv.Key.Done);
        if (locked > 0)
            _status.Text += (_status.Text.Length > 0 ? "  " : "") + $"{locked} step{(locked == 1 ? " is" : "s are")} locked where {(locked == 1 ? "it is" : "they are")} (gold): right-click to fix.";
        UpdateFinish();
        _idleNote.Text = st.Idle == null ? "None set: when the queue waits or ends, your character keeps doing whatever it was doing." : "";
        _idleNote.Visible = st.Idle == null;
    }

    /// <summary>When the whole queue should be done, every few seconds (it reads the planner's rates for each step).</summary>
    void UpdateFinish()
    {
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _finishAt) return;
        _finishAt = now + 5;
        var st = _queue.State;
        int left = st.Steps.Count(x => !x.Done && !x.PassedOver);
        if (KitGame.Current is not Game game || left == 0) { _finish.Visible = false; return; }
        var (hours, untimed) = _queue.TimeLeft(game);
        // Whether a condition will hold by then can't be known, so those steps are counted in.
        int maybe = st.Steps.Count(x => !x.Done && !x.PassedOver && !x.Begun && x.OnlyIf.Count > 0);
        string again = (maybe == 0 ? "" : maybe == 1 ? " Counts 1 step with a condition as if it runs." : $" Counts {maybe} steps with conditions as if they run.")
            + (st.Loop ? " Then it starts over." : "");
        string why = untimed == 0 ? "" : $"{untimed} step{(untimed == 1 ? "" : "s")} can't be timed (a gold goal, combat or thieving by level, a fight before it has run a minute, waiting to observe)";
        DateTime at = DateTime.Now.AddHours(hours);
        string when = at.Date == DateTime.Today ? at.ToString("HH:mm") : at.ToString("ddd HH:mm");
        _finish.Text = untimed == 0
            ? $"Whole queue: about {Duration(hours)}, done around {when}.{again}"
            : hours > 0 ? $"Whole queue: at least {Duration(hours)} (not before {when}); {why}.{again}"
            : $"Whole queue: {why}.{again}";
        _finish.Visible = true;
    }

    double _nextTick;

    /// <summary>Called every frame; refreshes the live columns a few times a second while open.</summary>
    public void Tick()
    {
        if (!_win.Visible) return;
        DragFrame();
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _nextTick) return;
        _nextTick = now + 0.3;

        Game? game = KitGame.Current;
        if (game != null && _do.IsEmpty) { OnOpened(); return; }   // a character was loaded while the window was open
        if (_tab == 1 && _panels[1].Visible && _planItem.SelectedId == null && PlanData.Loaded != null) FillPlanItems();

        if (now >= _orderAt) CheckOrder(game);   // levels and unlocks change while you play
        TreeItem? row = _table.GetRoot()?.GetFirstChild();
        var current = new HashSet<Step>(_queue.State.Running ? _queue.CurrentSteps() : Enumerable.Empty<Step>());
        while (row != null)
        {
            Variant meta = row.GetMetadata(0);
            int i = meta.VariantType == Variant.Type.Nil ? -1 : meta.AsInt32();
            if (GroupOf(row) is { Length: > 0 } g) GroupRow(row, g, game, current);
            else if (i >= 0 && i < _queue.State.Steps.Count)
            {
                Step s = _queue.State.Steps[i];
                row.SetText(1, (s.Group.Length > 0 ? "      " : "") + Queue.Label(s) + DoExtra(game, s));
                string state = StateText(game, s, current.Contains(s));
                row.SetText(3, state);
                row.SetTooltipText(3, StateTip(s, state));
                row.SetCustomColor(3, StateColor(s));
            }
            row = row.GetNext();
        }
        UpdateStatus();
    }
}

/// <summary>Skill dropdown (with icons) and a searchable action list, filled from the running game.</summary>
sealed class ActionPicker
{
    const string SellId = "*sell", OpenId = "*open", BuryId = PrayerCare.Entity, NoneId = "*none", AnyId = Starter.AnyEntity;
    readonly bool _allowNone, _allowSell, _allowBest;
    List<SkillChoice> _skills = new();
    readonly List<string> _skillIds = new();

    public OptionButton SkillBox { get; } = new() { CustomMinimumSize = new Vector2(170, 0) };
    public SearchPicker ActionPick { get; } = new(240) { Placeholder = "Choose an action" };
    public event Action? Changed;

    public ActionPicker(bool allowNone = false, bool allowSell = false, bool allowBest = false)
    {
        _allowNone = allowNone;
        _allowSell = allowSell;
        _allowBest = allowBest;
        SkillBox.ItemSelected += _ => { FillActions(); Changed?.Invoke(); };
        ActionPick.Picked += _ => Changed?.Invoke();
    }

    string? SkillId => SkillBox.Selected >= 0 && SkillBox.Selected < _skillIds.Count ? _skillIds[SkillBox.Selected] : null;
    SkillChoice? Skill => _skills.FirstOrDefault(s => s.Id == SkillId);

    public bool IsSell => SkillId == SellId;
    public bool IsOpen => SkillId == OpenId;
    public bool IsBury => SkillId == BuryId;
    /// <summary>Sell, Open or Bury from bank: an item in the bank, no action.</summary>
    public bool IsBank => IsSell || IsOpen || IsBury;
    public bool IsBest => IsAny || IsTech || IsMastery || ActionPick.SelectedId == Starter.BestTarget || ActionPick.SelectedId == Starter.GoldTarget;
    public bool IsMastery => ActionPick.SelectedId == Mastery.Target;
    public bool IsTech => ActionPick.SelectedId?.StartsWith(Finesse.TechPrefix) == true;
    public ActiveAgilityTechnique? SelectedTech =>
        IsTech && KitGame.Current is { } g ? Finesse.Technique(g, ActionPick.SelectedId![Finesse.TechPrefix.Length..]) : null;
    public bool IsGold => IsAny || ActionPick.SelectedId == Starter.GoldTarget;
    public bool IsAny => SkillId == AnyId;
    public bool IsSlayer => ActionPick.SelectedId == Slayer.Target;
    public bool IsEmpty => _skills.Count == 0;

    public ActionChoice? SelectedChoice => Skill?.Actions.FirstOrDefault(a => Key(a.Ref) == ActionPick.SelectedId);

    public ActionRef? Selected
    {
        get
        {
            if (IsAny) return new ActionRef { Entity = Starter.AnyEntity, Target = Starter.GoldTarget, Label = "Most GP: any skill" };
            SkillChoice? s = Skill;
            if (s == null) return null;
            if (IsGold) return new ActionRef { Entity = s.Id, Target = Starter.GoldTarget, Label = $"Most GP: {s.Name}" };
            if (SelectedTech is { } tech) return Finesse.TechRef(s.Id, tech);
            if (IsMastery) return new ActionRef { Entity = s.Id, Target = Mastery.Target, Label = $"{s.Name}: Mastery Guild tasks" };
            if (IsBest) return new ActionRef { Entity = s.Id, Target = Starter.BestTarget, Label = $"Train {s.Name}" };
            if (IsSlayer) return new ActionRef { Entity = s.Id, Target = Slayer.Target, Label = "Slayer tasks" };
            return SelectedChoice?.Ref;
        }
    }

    static string Key(ActionRef r) => r.Area.Length > 0 && r.Area != r.Target ? r.Target + "@" + r.Area : r.Target;

    /// <summary>Fills the lists once per character: another character (or a reloaded save) gets its own skills, locks,
    /// "needs" notes and Mastery ranks, keeping the selected skill when it has it.</summary>
    public void Fill(Game game)
    {
        List<SkillChoice> skills = Catalog.Skills(game);
        if (ReferenceEquals(skills, _skills)) return;
        string? keep = _skills.Count > 0 ? SkillId : null;
        _skills = skills;
        SkillBox.Clear();
        _skillIds.Clear();
        if (_allowNone) { SkillBox.AddItem("Nothing"); _skillIds.Add(NoneId); }
        if (_allowSell) { SkillBox.AddItem("Sell from bank"); _skillIds.Add(SellId); SkillBox.AddItem("Open from bank"); _skillIds.Add(OpenId); SkillBox.AddItem("Bury bones for prayer points"); _skillIds.Add(BuryId); }
        if (_allowBest) { SkillBox.AddItem("Any skill (most GP)"); _skillIds.Add(AnyId); }
        foreach (var s in _skills)
        {
            Texture2D? icon = Kit.Icon(s.Icon, 18);
            if (icon != null) SkillBox.AddIconItem(icon, s.Name); else SkillBox.AddItem(s.Name);
            _skillIds.Add(s.Id);
        }
        int first = _allowSell ? 2 : 0;
        int kept = keep != null ? _skillIds.IndexOf(keep) : -1;
        if (kept >= 0) SkillBox.Select(kept);
        else if (SkillBox.ItemCount > first) SkillBox.Select(first);
        FillActions();
    }

    void FillActions()
    {
        SkillChoice? s = Skill;
        ActionPick.Visible = !IsBank && SkillId != NoneId && !IsAny;
        if (s == null) { ActionPick.SetItems(Enumerable.Empty<PickItem>()); return; }
        var picks = new List<PickItem>();
        if (_allowBest) picks.Add(new PickItem(Starter.BestTarget, "Fastest XP (switches as you level)", s.Icon, Note: "train"));
        if (_allowBest && !Gear.IsCombat(KitGame.Current!, s.Id)) picks.Add(new PickItem(Starter.GoldTarget, "Most GP (switches as you level)", s.Icon, Note: "gold"));
        if (_allowBest && Gear.IsCombat(KitGame.Current!, s.Id)) picks.Add(new PickItem(Slayer.Target, "Slayer tasks (follows your tasks)", s.Icon, Note: "slayer"));
        if (_allowBest && Mastery.Guild(KitGame.Current!, s.Id) is { } guild)
            picks.Add(new PickItem(Mastery.Target, "Mastery Guild tasks (quickest points first)", s.Icon, Note: guild.CurrentRank.DisplayName.ToString()));
        if (_allowBest && Finesse.Agility(KitGame.Current!)?.Entity.Id == s.Id)
            foreach (var t in Finesse.Techniques(KitGame.Current!))
                picks.Add(new PickItem(Finesse.TechPrefix + t.Technique.Id, $"Train {t.Technique.DisplayName} technique (level {t.Experience.Level}/{t.Experience.LevelCap})", s.Icon, Note: "technique"));
        Game? game = KitGame.Current;
        picks.AddRange(s.Actions.Select(a => Pick(game, a)));
        // Default to the best action you can do now.
        string? best = s.Actions.LastOrDefault(a => !a.LockedNow || (game != null && Toolbelt.Usable(game, a))) is ActionChoice open ? Key(open.Ref) : null;
        ActionPick.SetItems(picks, best);
    }

    /// <summary>
    /// An action in the list: open; open once the step puts toolbelt items from the bank in place ("puts on Fire Wizard
    /// Hat"); or dimmed with what it needs ("needs Thieving Level 36") instead of a bare "locked".
    /// </summary>
    PickItem Pick(Game? game, ActionChoice a)
    {
        string id = Key(a.Ref);
        if (!a.LockedNow) return new PickItem(id, a.Name, a.Icon);
        if (a.Key != null && Catalog.QuestOnly(a.Key)) return new PickItem(id, a.Name, a.Icon, true, "needs its quest");
        if (game == null) return new PickItem(id, a.Name, a.Icon, true, "locked");
        if (Toolbelt.Usable(game, a))
            return new PickItem(id, a.Name, a.Icon, false, "puts on " + string.Join(", ", Toolbelt.Missing(game, a.Ref).Select(n => n.Condition.Item.DisplayName.ToString())));
        string why = Catalog.Shut(game, a.Ref);
        return new PickItem(id, a.Name, a.Icon, true, why.StartsWith("needs ") && why.Length <= 70 ? why : "locked");
    }

    /// <summary>Selects an action in the pickers, or "Nothing".</summary>
    public void Show(ActionRef? r)
    {
        if (r == null) { if (_allowNone && SkillBox.ItemCount > 0) { SkillBox.Select(0); FillActions(); } return; }
        int si = _skillIds.IndexOf(r.Entity == Starter.SellEntity ? SellId : r.Entity == Starter.OpenEntity ? OpenId : r.Entity == PrayerCare.Entity ? BuryId : r.Entity);
        if (si < 0) return;
        SkillBox.Select(si);
        FillActions();
        ActionPick.Select(r.Target is Starter.BestTarget or Starter.GoldTarget or Slayer.Target or Mastery.Target || r.Target.StartsWith(Finesse.TechPrefix) ? r.Target : Key(r));
    }

    public void UseCurrent()
    {
        Game? game = KitGame.Current;
        if (game == null) return;
        Fill(game);
        Show(Starter.Current(game));
        Changed?.Invoke();
    }
}

/// <summary>
/// Ticked steps, kept as the steps themselves and read as row numbers of where they are now. A step that leaves the
/// queue drops out of the ticks.
/// </summary>
sealed class TickSet : IEnumerable<int>
{
    readonly Func<List<Step>> _steps;
    readonly HashSet<Step> _set = new(ReferenceEqualityComparer.Instance);

    public TickSet(Func<List<Step>> steps) => _steps = steps;

    public int Count => _steps().Count(_set.Contains);

    public bool Contains(int row)
    {
        List<Step> list = _steps();
        return row >= 0 && row < list.Count && _set.Contains(list[row]);
    }

    public void Add(int row)
    {
        List<Step> list = _steps();
        if (row >= 0 && row < list.Count) _set.Add(list[row]);
    }

    public void Remove(int row)
    {
        List<Step> list = _steps();
        if (row >= 0 && row < list.Count) _set.Remove(list[row]);
    }

    public void Clear() => _set.Clear();

    /// <summary>Ticks exactly these rows.</summary>
    public void Set(IEnumerable<int> rows)
    {
        _set.Clear();
        foreach (int row in rows) Add(row);
    }

    public IEnumerator<int> GetEnumerator()
    {
        List<Step> list = _steps();
        for (int row = 0; row < list.Count; row++)
            if (_set.Contains(list[row])) yield return row;
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
