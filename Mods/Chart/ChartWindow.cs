// Item.Capabilities.TryGet has no nullability attributes; every out value below is checked by its bool.
#pragma warning disable CS8600, CS8601
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2.Components.Equipment;
using GamesByMalcs.Melvor2.Components.MagicSpells;
using GamesByMalcs.Melvor2.Components.Prayers;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Combat;
using Godot;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Chart;

/// <summary>F2: simulate fights, compare setups, and find the best setup for a fight.</summary>
sealed class ChartWindow
{
    readonly ChartService _s;
    readonly KitWindow _win;
    readonly Button[] _tabButtons = new Button[3];
    readonly PanelContainer[] _panels = new PanelContainer[3];
    static readonly string[] s_pages = { "fights", "setups", "best" };
    int _tab;

    // progress, shared by every tab
    readonly HBoxContainer _progressRow;
    readonly ProgressBar _bar;
    readonly Label _barText;

    // fights
    readonly LineEdit _find;
    readonly Tree _pick, _table;
    readonly OptionButton _accuracy, _show;
    readonly Label _showLabel;
    readonly SpinBox _workers;
    readonly CheckBox _compare, _asTask;
    readonly HBoxContainer _compareWith;
    readonly Button _run, _runCurrent;
    readonly Label _status, _sortedBy;
    readonly RichTextLabel _details;
    readonly Button _fightNow, _toCourse, _toBest;
    string? _selected;
    bool _filling;

    // setups
    readonly GridContainer _slots, _prayerSlots, _beltSlots;
    readonly OptionButton _stance;
    readonly SearchPicker _spell, _food, _statTarget;
    readonly Dictionary<string, SpinBox> _levels = new();
    readonly Dictionary<string, int> _yourLevels = new();
    readonly CheckBox _unlimited;
    readonly OptionButton _saved;
    readonly LineEdit _saveName;
    readonly Label _setupNote;
    readonly Tree _stats;
    readonly Label _statsNote;
    List<AttackStance> _stanceList = new();

    // best setup
    readonly SearchPicker _bestTarget, _dropItem;
    readonly OptionButton _goal, _items, _from, _upgradePick;
    readonly CheckBox _safe, _withPrayers, _withPotions, _withSpell;
    readonly Button _find2, _equipOwned, _bestToB, _ownedToB, _saferToB, _upgradeNow;
    readonly Label _bestStatus, _step;
    readonly Tree _bestTable;
    readonly RichTextLabel _bestText;

    static readonly Metric[] s_columns = { Metric.StyleXp, Metric.Kills, Metric.Gold, Metric.Profit, Metric.SlayerCoins, Metric.Deaths, Metric.Eaten };
    static readonly Metric[] s_goals = { Metric.StyleXp, Metric.CombatXp, Metric.Kills, Metric.Gold, Metric.Profit, Metric.SlayerCoins };
    static readonly string[] s_skills = { "Attack", "Strength", "Defence", "Hitpoints", "Ranged", "Magic", "Prayer", "Slayer" };

    public ChartWindow(ChartService s)
    {
        _s = s;
        _win = new KitWindow("Chart", "fights simulated with the game's own combat", new Vector2(1240, 0));
        _win.SetPage(s_pages[0]);
        _win.SetHelp(Help.Text);

        var tabRow = new HBoxContainer();
        string[] names = { "Fights", "Setups", "Best setup" };
        string[] tips =
        {
            "Simulate fights and rank them per hour; compare your setup with others",
            "Make setups to compare: any gear, prayers, potions, spell, food and levels, with the game's numbers side by side",
            "The best gear for one fight, the best of what you own, and what is worth getting or upgrading",
        };
        for (int i = 0; i < names.Length; i++)
        {
            int at = i;
            _tabButtons[i] = Kit.Btn(names[i], () => Show(at));
            _tabButtons[i].ThemeTypeVariation = "Tab";
            _tabButtons[i].ToggleMode = true;
            _tabButtons[i].TooltipText = tips[i];
            tabRow.AddChild(_tabButtons[i]);
        }
        tabRow.AddChild(Kit.Spacer());
        _workers = Kit.Spin(new SpinBox { MinValue = 1, MaxValue = 8, Value = _s.Settings.Workers, Prefix = "Speed:", Suffix = "cores", CustomMinimumSize = new Vector2(190, 0) });
        _workers.ValueChanged += v => { _s.Settings.Workers = (int)v; _s.Save(); };
        _workers.TooltipText = "How many fights run at once. Each uses a processor core and a few hundred MB of memory; the game keeps running smoothly on the rest.";
        tabRow.AddChild(_workers);
        _win.Body.AddChild(tabRow);

        // ---- progress ----
        _bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(360, 18), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        _bar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = Kit.Field, BorderColor = Kit.Line, BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1, CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3, CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3 });
        _bar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = Kit.Gold, CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3, CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3 });
        _barText = Kit.Label("", Kit.Text, 14);
        _barText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _barText.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _progressRow = Kit.Row(_bar, _barText, Kit.Btn("Cancel", () => _s.Cancel()));
        _progressRow.Visible = false;
        _win.Body.AddChild(_progressRow);

        // ---- fights ----
        var fights = Panel(0);
        var cols = new HBoxContainer();
        cols.AddThemeConstantOverride("separation", 12);
        fights.AddChild(cols);

        var left = new VBoxContainer { CustomMinimumSize = new Vector2(280, 0) };
        cols.AddChild(left);
        left.AddChild(Kit.Heading("Fights to simulate"));
        _find = new LineEdit { PlaceholderText = "Find an enemy or area", ClearButtonEnabled = true };
        _find.TextChanged += _ => FillPick();
        left.AddChild(_find);
        var tickAll = Kit.Btn("All", () => TickAll(_ => true));
        tickAll.TooltipText = "Tick every fight in the list (what the search box shows)";
        var tickOpen = Kit.Btn("Unlocked", () => TickAll(t => !t.Locked));
        tickOpen.TooltipText = "Tick every fight you can go to now";
        var tickSlayer = Kit.Btn("Slayer", () => TickAll(t => t.Slayer && !t.Locked));
        tickSlayer.TooltipText = "Tick every enemy a slayer master can give you as a task";
        var tickNone = Kit.Btn("Clear", () => TickAll(_ => false));
        tickNone.TooltipText = "Untick everything";
        left.AddChild(Kit.Row(Kit.Label("Tick:", Kit.Dim, 14), tickAll, tickOpen, tickSlayer, tickNone));
        _pick = new Tree { Columns = 1, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(280, 420), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _pick.ItemEdited += OnPickEdited;
        left.AddChild(_pick);
        left.AddChild(Kit.Check("Show locked areas", _s.Settings.LockedToo, v => { _s.Settings.LockedToo = v; _s.Save(); RefreshTargets(); },
            "Areas you can't go to yet. Simulating them is fair: nothing is fought for real."));
        left.AddChild(Kit.Check("Show areas you haven't found", _s.Settings.Spoilers, v => { _s.Settings.Spoilers = v; _s.Save(); RefreshTargets(); },
            "Off: areas and enemies the game still hides from you stay hidden here too"));
        _asTask = Kit.Check("Fight as if on a slayer task", _s.Settings.AsTask, v => { _s.Settings.AsTask = v; _s.Save(); },
            "Every enemy a slayer master gives is fought as if it were your task, for the whole fight: slayer coins and XP for every kill. Tick Slayer above, simulate, and sort by Slayer/h to see which tasks pay best. Your real task is always fought this way.");
        left.AddChild(_asTask);

        var mid = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        cols.AddChild(mid);
        _accuracy = new OptionButton { CustomMinimumSize = new Vector2(200, 0) };
        foreach (Accuracy a in ChartService.Accuracies) _accuracy.AddItem(a.Name);
        _accuracy.Select(_s.Settings.Accuracy);
        _accuracy.ItemSelected += i => { _s.Settings.Accuracy = (int)i; _s.Save(); _accuracy.TooltipText = ChartService.Accuracies[(int)i].Tip; };
        _accuracy.TooltipText = ChartService.Accuracies[_s.Settings.Accuracy].Tip;
        _run = Kit.Btn("Simulate ticked", Run, action: true);
        _run.TooltipText = "Simulate every fight ticked on the left";
        _runCurrent = Kit.Btn("Simulate current fight", RunCurrent);
        mid.AddChild(Kit.Row(Kit.Label("Accuracy"), _accuracy, Kit.Spacer(), _runCurrent, _run));
        _compare = Kit.Check("Compare with:", false, _ => Fill(), "Each fight once with what you wear (A) and once with each setup ticked here, on the same dice");
        _compareWith = new HBoxContainer();
        _show = new OptionButton();
        _show.ItemSelected += _ => Fill();
        _show.TooltipText = "Which compared setup the table shows (each cell: its value, and the difference from A)";
        _showLabel = Kit.Label("Table shows", Kit.Dim, 13);
        _show.Visible = _showLabel.Visible = false;
        mid.AddChild(Kit.Row(_compare, _compareWith, Kit.Spacer(), _showLabel, _show));
        _status = Kit.Label("", Kit.Dim, 13);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        mid.AddChild(_status);
        _sortedBy = Kit.Label("", Kit.Dim, 13);
        mid.AddChild(Kit.Row(Kit.Label("Results, per hour of fighting"), Kit.Spacer(), _sortedBy));
        _table = new Tree { Columns = s_columns.Length + 2, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(0, 430), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _table.SetColumnTitle(0, "Fight");
        _table.SetColumnExpand(0, true);
        _table.SetColumnCustomMinimumWidth(0, 180);
        _table.SetColumnClipContent(0, true);
        for (int c = 0; c < s_columns.Length; c++)
        {
            _table.SetColumnTitle(c + 1, ChartService.MetricShort(s_columns[c]));
            _table.SetColumnExpand(c + 1, false);
            _table.SetColumnCustomMinimumWidth(c + 1, 76);
        }
        _table.SetColumnTitle(s_columns.Length + 1, "Safe");
        _table.SetColumnExpand(s_columns.Length + 1, false);
        _table.SetColumnCustomMinimumWidth(s_columns.Length + 1, 56);
        _table.ColumnTitleClicked += (col, _) =>
        {
            int c = (int)col - 1;
            if (c < 0 || c >= s_columns.Length) return;
            _s.Settings.Sort = s_columns[c];
            _s.Save();
            Fill();
        };
        _table.ItemSelected += () => { if (!_filling) { _selected = _table.GetSelected()?.GetMetadata(0).AsString(); ShowDetails(); } };
        mid.AddChild(_table);

        var right = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        cols.AddChild(right);
        right.AddChild(Kit.Heading("Details"));
        _details = new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new Vector2(320, 420), SizeFlagsVertical = Control.SizeFlags.ExpandFill, SelectionEnabled = true };
        _details.AddThemeFontSizeOverride("normal_font_size", 13);
        _details.AddThemeFontSizeOverride("bold_font_size", 14);
        right.AddChild(_details);
        _fightNow = Kit.Btn("Fight it", FightNow);
        _toCourse = Kit.Btn("Add to Course", ToCourse);
        _toBest = Kit.Btn("Find best gear", () => { if (Selected() is { } t) { Show(2); _bestTarget!.Select(t.Key); FillDrops(); } });
        right.AddChild(Kit.Row(_fightNow, _toCourse, _toBest));

        // ---- setups ----
        var setup = Panel(1);
        setup.AddChild(Kit.Hint("You are editing setup B. \"As you are\" keeps what your character has now. Gear you don't own is fine: it goes on a copy of your character, never on you. Tick B (or saved setups) next to \"Compare with\" on Fights to compare.", 1180));
        var setupCols = new HBoxContainer();
        setupCols.AddThemeConstantOverride("separation", 16);
        setup.AddChild(setupCols);
        var setupLeft = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        setupCols.AddChild(setupLeft);
        setupLeft.AddChild(Kit.Heading("Equipment"));
        _slots = new GridContainer { Columns = 4 };
        _slots.AddThemeConstantOverride("h_separation", 10);
        _slots.AddThemeConstantOverride("v_separation", 4);
        setupLeft.AddChild(_slots);
        setupLeft.AddChild(Kit.Heading("Prayers and potions"));
        _prayerSlots = new GridContainer { Columns = 4 };
        _prayerSlots.AddThemeConstantOverride("h_separation", 10);
        setupLeft.AddChild(_prayerSlots);
        _beltSlots = new GridContainer { Columns = 4 };
        _beltSlots.AddThemeConstantOverride("h_separation", 10);
        setupLeft.AddChild(_beltSlots);
        _stance = new OptionButton { CustomMinimumSize = new Vector2(220, 0) };
        _stance.ItemSelected += i => { _s.Settings.B.Stance = i <= 0 ? "" : _stanceList[(int)i - 1].Id; _s.Save(); };
        _spell = new SearchPicker(220) { Placeholder = "As you are" };
        _spell.Picked += p => { _s.Settings.B.Spell = p.Id == "*" ? "" : p.Id; _s.Save(); };
        _food = new SearchPicker(220) { Placeholder = "As you are" };
        _food.Picked += p => { _s.Settings.B.Food = p.Id == "*" ? "" : p.Id; _s.Save(); };
        setupLeft.AddChild(Kit.Row(Kit.Label("Stance"), _stance, Kit.Label("Spell"), _spell.Button, Kit.Label("Food"), _food.Button));
        setupLeft.AddChild(Kit.Heading("Levels"));
        var levels = new GridContainer { Columns = 4 };
        levels.AddThemeConstantOverride("h_separation", 10);
        foreach (string sk in s_skills)
        {
            string id = "MelvorBase:" + sk;
            var spin = Kit.Spin(new SpinBox { MinValue = 1, MaxValue = 120, CustomMinimumSize = new Vector2(120, 0) });
            spin.TooltipText = $"{sk} level for setup B. It starts at yours; change it for \"what if I had...\". Gear that needs a higher level goes on once this is high enough.";
            spin.ValueChanged += v =>
            {
                int lv = (int)v;
                if (_yourLevels.TryGetValue(id, out int yours) && lv == yours) _s.Settings.B.Levels.Remove(id);
                else _s.Settings.B.Levels[id] = lv;
                _s.Save();
                SetupNote();
            };
            _levels[id] = spin;
            levels.AddChild(Kit.Label(sk, null, 14));
            levels.AddChild(spin);
        }
        setupLeft.AddChild(levels);
        _unlimited = Kit.Check("Unlimited supplies", _s.Settings.B.Unlimited, v => { _s.Settings.B.Unlimited = v; _s.Save(); },
            "On: food, runes, ammo, potions and prayer points never run out (what is used still counts against profit). Off: fights use your bank as it is and stop when something runs out. Applies to A and B.");
        setupLeft.AddChild(_unlimited);
        _saved = new OptionButton { CustomMinimumSize = new Vector2(200, 0) };
        _saveName = new LineEdit { PlaceholderText = "Name", CustomMinimumSize = new Vector2(160, 0) };
        var fromWorn = Kit.Btn("Copy what you wear", FromWorn);
        fromWorn.TooltipText = "Fill setup B with the gear, prayers and potions you have on now, to change from there";
        var clear = Kit.Btn("Reset to as you are", () => { _s.Settings.B = new Setup { Name = "B", Unlimited = _s.Settings.B.Unlimited }; _s.Save(); FillSetup(); });
        clear.TooltipText = "Every slot back to \"as you are\"";
        var load = Kit.Btn("Load", LoadSaved);
        load.TooltipText = "Load the chosen saved setup into B";
        var del = Kit.Btn("Delete", DeleteSaved);
        del.TooltipText = "Delete the chosen saved setup";
        var save = Kit.Btn("Save B as", SaveSetup);
        save.TooltipText = "Save setup B under the name typed; saved setups can be compared on Fights";
        setupLeft.AddChild(Kit.Row(fromWorn, clear));
        setupLeft.AddChild(Kit.Row(Kit.Label("Saved", Kit.Dim, 14), _saved, load, del, Kit.Spacer(), _saveName, save));
        _setupNote = Kit.Label("", Kit.Dim, 13);
        _setupNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        setupLeft.AddChild(_setupNote);

        var setupRight = new VBoxContainer { CustomMinimumSize = new Vector2(400, 0) };
        setupCols.AddChild(setupRight);
        setupRight.AddChild(Kit.Heading("The game's numbers, A and B"));
        _statTarget = new SearchPicker(260) { Placeholder = "Against..." };
        var measure = Kit.Btn("Measure", Measure, action: true);
        measure.TooltipText = "Read the game's own numbers for A and B against this enemy, without fighting (a second or so)";
        setupRight.AddChild(Kit.Row(Kit.Label("Against", Kit.Dim, 14), _statTarget.Button, measure));
        _stats = new Tree { Columns = 4, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(400, 330) };
        string[] st = { "", "A (you)", "B", "Change" };
        for (int c = 0; c < st.Length; c++) { _stats.SetColumnTitle(c, st[c]); _stats.SetColumnExpand(c, c == 0); if (c > 0) _stats.SetColumnCustomMinimumWidth(c, 90); }
        setupRight.AddChild(_stats);
        _statsNote = Kit.Label("", Kit.Dim, 13);
        _statsNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        setupRight.AddChild(_statsNote);

        // ---- best setup ----
        var best = Panel(2);
        _bestTarget = new SearchPicker(300) { Placeholder = "Choose a fight" };
        _goal = new OptionButton();
        foreach (Metric m in s_goals) _goal.AddItem("Most " + ChartService.MetricName(m));
        _goal.AddItem("Fastest drop of...");
        _goal.Select(_s.Settings.DropItem.Length > 0 ? s_goals.Length : Math.Max(0, Array.IndexOf(s_goals, _s.Settings.Goal)));
        _dropItem = new SearchPicker(240) { Placeholder = "Choose a drop" };
        _dropItem.Button.Visible = _s.Settings.DropItem.Length > 0;
        _goal.ItemSelected += i =>
        {
            if (i < s_goals.Length) { _s.Settings.Goal = s_goals[(int)i]; _s.Settings.DropItem = ""; _dropItem.Button.Visible = false; }
            else { _dropItem.Button.Visible = true; FillDrops(); }
            _s.Save();
        };
        _dropItem.Picked += p => { _s.Settings.DropItem = p.Id; _s.Save(); };
        _bestTarget.Picked += _ => FillDrops();
        best.AddChild(Kit.Row(Kit.Label("Fight"), _bestTarget.Button, Kit.Label("Goal"), _goal, _dropItem.Button));
        _items = new OptionButton();
        _items.AddItem("Only what you own");
        _items.AddItem("Anything you can wear, and upgrades");
        _items.Select(_s.Settings.Items == ItemPool.Owned ? 0 : 1);
        _items.ItemSelected += i => { _s.Settings.Items = i == 0 ? ItemPool.Owned : ItemPool.Wearable; _s.Save(); };
        _items.TooltipText = "The second also tries gear you don't own and upgrades of what you do, so you see what is worth getting; you also get the best of what you own";
        _withPrayers = Kit.Check("Prayers", _s.Settings.SearchPrayers, v => { _s.Settings.SearchPrayers = v; _s.Save(); }, "Also find the best prayer for each prayer slot");
        _withPotions = Kit.Check("Potions", _s.Settings.SearchPotions, v => { _s.Settings.SearchPotions = v; _s.Save(); }, "Also find the best potion (from what you have) for each combat toolbelt slot");
        _withSpell = Kit.Check("Spell", _s.Settings.SearchSpell, v => { _s.Settings.SearchSpell = v; _s.Save(); }, "Also find the best spell (matters with a magic weapon)");
        _safe = Kit.Check("Never dies", _s.Settings.SafeOnly, v => { _s.Settings.SafeOnly = v; _s.Save(); }, "Only setups that never died in the simulation can win");
        _from = new OptionButton();
        _from.AddItem("What you wear");
        _from.AddItem("Setup B");
        _from.TooltipText = "The setup the search starts from and compares against";
        best.AddChild(Kit.Row(Kit.Label("Try"), _items, _withPrayers, _withPotions, _withSpell, _safe, Kit.Spacer(), Kit.Label("Start from", Kit.Dim, 14), _from));
        _find2 = Kit.Btn("Find best setup", FindBest, action: true);
        _bestStatus = Kit.Label("", Kit.Dim, 13);
        _bestStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _bestStatus.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        best.AddChild(Kit.Row(_find2, _bestStatus));
        _step = Kit.Label("", Kit.Gold, 14);
        _step.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        best.AddChild(_step);
        var bestCols = new HBoxContainer();
        bestCols.AddThemeConstantOverride("separation", 12);
        best.AddChild(bestCols);
        _bestTable = new Tree { Columns = 5, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(760, 440), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.5f };
        string[] bt = { "Slot", "Now", "Best", "Adds/h", "Best you own" };
        for (int c = 0; c < bt.Length; c++)
        {
            _bestTable.SetColumnTitle(c, bt[c]);
            _bestTable.SetColumnExpand(c, c is 1 or 2 or 4);
            _bestTable.SetColumnClipContent(c, true);
            _bestTable.SetColumnCustomMinimumWidth(c, c switch { 0 => 120, 3 => 80, _ => 180 });
        }
        bestCols.AddChild(_bestTable);
        var bestRight = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        bestCols.AddChild(bestRight);
        _bestText = new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new Vector2(400, 330), SizeFlagsVertical = Control.SizeFlags.ExpandFill, SelectionEnabled = true };
        _bestText.AddThemeFontSizeOverride("normal_font_size", 13);
        _bestText.AddThemeFontSizeOverride("bold_font_size", 14);
        bestRight.AddChild(_bestText);
        _equipOwned = Kit.Btn("Equip the best you own", EquipOwned);
        _equipOwned.TooltipText = "Put on the best setup's items that are in your bank, as the equipment screen would";
        _bestToB = Kit.Btn("Best to B", () => ToB(_s.Answer?.Best));
        _bestToB.TooltipText = "Copy the best setup into setup B";
        _ownedToB = Kit.Btn("Best you own to B", () => ToB(_s.Answer?.Owned));
        _saferToB = Kit.Btn("Safer to B", () => ToB(_s.Answer?.Safer));
        bestRight.AddChild(Kit.Row(_equipOwned, _bestToB, _ownedToB, _saferToB));
        _upgradePick = new OptionButton { CustomMinimumSize = new Vector2(280, 0) };
        _upgradeNow = Kit.Btn("Upgrade now", UpgradeNow);
        _upgradeNow.TooltipText = "Do this item upgrade from your bank, as the bank's Upgrade Item button does";
        bestRight.AddChild(Kit.Row(_upgradePick, _upgradeNow));

        _s.Changed += () => { if (_win.Visible) Refresh(); };
        _win.Opened += () =>
        {
            if (KitGame.Current is Game g) _s.Refresh(g);
            FillPick();
            FillCompare();
            FillSetup();
            Refresh();
        };
        Show(0);
    }

    public void Toggle() => _win.Toggle();
    public void Open() => _win.Open();
    public bool Visible => _win.Visible;
    public void SetKeyLabel(string key) => _win.CloseText = key.Length > 0 ? $"Close ({key})" : "Close";

    public void OpenOn(string targetKey)
    {
        _win.Open();
        _selected = targetKey;
        Show(0);
    }

    VBoxContainer Panel(int index)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", Visible = index == 0, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        card.AddChild(box);
        _panels[index] = card;
        _win.Body.AddChild(card);
        return box;
    }

    void Show(int which)
    {
        _tab = which;
        for (int i = 0; i < _panels.Length; i++)
        {
            _panels[i].Visible = i == which;
            _tabButtons[i].SetPressedNoSignal(i == which);
        }
        _win.SetPage(s_pages[which]);
        if (which == 0) FillCompare();
        if (which == 1) { FillSetup(); FillStatTargets(); }
        if (which == 2) { FillBestTargets(); FillDrops(); }
        Refresh();
    }

    void Refresh()
    {
        bool busy = _s.Busy;
        _run.Disabled = busy;
        _runCurrent.Disabled = busy || _s.CurrentTarget == null;
        _runCurrent.TooltipText = _s.CurrentTarget == null ? "You aren't fighting anything right now" : $"Simulate {_s.CurrentTarget.Name}, what you are fighting now";
        _find2.Disabled = busy;
        _status.Text = _s.Status + (_s.Pool.ReuseWorks != null ? "  " + _s.SpeedNote() : "");
        _bestStatus.Text = _s.SearchStatus;
        UpdateProgress();
        if (_tab == 0) Fill();
        if (_tab == 1) FillStats();
        if (_tab == 2) FillBest();
    }

    /// <summary>The bar under the tabs: fights done, time left, and fast or slow mode; the search's step.</summary>
    void UpdateProgress()
    {
        bool show = _s.Scanning || _s.Searching;
        _progressRow.Visible = show;
        _step.Text = "";
        if (!show) return;
        Pool p = _s.Pool;
        string mode = p.ReuseWorks switch { true => "fast mode", false => "slow mode (a fresh copy per fight)", _ => "checking fast mode" };
        if (_s.Searching && _s.Progress is { } sp)
        {
            _bar.Value = sp.Fraction;
            string round = sp.Stage switch
            {
                "measuring" => $"measuring {sp.Field} choices with the game's numbers (no fighting)",
                "fighting" => "fighting in your setup now, as the starting point",
                _ => $"racing round {sp.Round + 1} of {sp.Rounds}, {sp.Field} left",
            };
            string lead = sp.Leader.Length > 0 ? $", leading: {sp.Leader} ({ChartService.Num(sp.LeaderValue)}/h)" : "";
            _barText.Text = $"Pass {sp.Pass + 1}: {sp.SlotName} ({sp.Slot + 1} of {sp.Slots}). {mode}. {ChartService.Duration((DateTime.UtcNow - p.Started).TotalSeconds)} so far.";
            _step.Text = $"{sp.SlotName}: {round}{lead}. This round: {p.Done} of {p.Total} fights.";
        }
        else
        {
            _bar.Value = p.Total > 0 ? (double)p.Done / p.Total : 0;
            string left = double.IsNaN(p.SecondsLeft) ? "" : $", about {ChartService.Duration(p.SecondsLeft)} left";
            _barText.Text = $"{p.Done} of {p.Total} fights{left}. {mode}. {ChartService.Duration((DateTime.UtcNow - p.Started).TotalSeconds)} so far.";
        }
    }

    // ---- picking fights ----

    void RefreshTargets()
    {
        if (KitGame.Current is Game g) _s.Refresh(g);
        FillPick();
    }

    IEnumerable<Target> Pickable => _s.Targets.Where(t => _s.Settings.LockedToo || !t.Locked);

    IEnumerable<Target> Shown
    {
        get
        {
            string f = _find.Text.Trim();
            return f.Length == 0 ? Pickable : Pickable.Where(t => t.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || t.Group.Contains(f, StringComparison.OrdinalIgnoreCase));
        }
    }

    void FillPick()
    {
        _pick.Clear();
        TreeItem root = _pick.CreateItem();
        var picked = new HashSet<string>(_s.Settings.Picked);
        bool searching = _find.Text.Trim().Length > 0;
        Game? game = KitGame.Current;
        foreach (var group in Shown.GroupBy(t => t.Group))
        {
            TreeItem g = _pick.CreateItem(root);
            g.SetCellMode(0, TreeItem.TreeCellMode.Check);
            g.SetEditable(0, true);
            g.SetText(0, group.Key);
            g.SetMetadata(0, "");
            g.SetChecked(0, group.All(t => picked.Contains(t.Key)));
            g.Collapsed = !searching && !group.Any(t => picked.Contains(t.Key) || t.Task || t.Key == _s.CurrentTarget?.Key);
            foreach (Target t in group)
            {
                TreeItem it = _pick.CreateItem(g);
                it.SetCellMode(0, TreeItem.TreeCellMode.Check);
                it.SetEditable(0, true);
                it.SetText(0, t.Name + (t.Task ? "  (task)" : "") + (t.Key == _s.CurrentTarget?.Key ? "  (now)" : ""));
                it.SetMetadata(0, t.Key);
                it.SetChecked(0, picked.Contains(t.Key));
                if (Icon(game, t) is { } icon) it.SetIcon(0, icon);
                if (t.Locked) { it.SetCustomColor(0, Kit.Dim); it.SetTooltipText(0, "Locked: you can't go here yet"); }
                else if (t.Task) it.SetCustomColor(0, Kit.Gold);
            }
        }
    }

    static readonly Dictionary<string, Texture2D?> s_icons = new();

    static Texture2D? Icon(Game? g, Target t)
    {
        if (s_icons.TryGetValue(t.Key, out Texture2D? had)) return had;
        Texture2D? tex = null;
        try
        {
            if (g != null && Targets.Combat(g) is { } c && c.Areas.ActiveAreas.Keys.FirstOrDefault(a => a.Id == t.Area) is { } area)
                tex = t.Kind == TargetKind.Dungeon ? area.Icon : (area as CombatArea)?.Enemies.FirstOrDefault(e => e.Id == t.Enemy)?.Sprite;
        }
        catch { }
        return s_icons[t.Key] = Kit.Icon(tex, 22);
    }

    void OnPickEdited()
    {
        TreeItem? it = _pick.GetEdited();
        if (it == null) return;
        string key = it.GetMetadata(0).AsString();
        bool on = it.IsChecked(0);
        var picked = new HashSet<string>(_s.Settings.Picked);
        if (key.Length == 0)
            foreach (TreeItem child in it.GetChildren())
            {
                child.SetChecked(0, on);
                string k = child.GetMetadata(0).AsString();
                if (on) picked.Add(k); else picked.Remove(k);
            }
        else if (on) picked.Add(key);
        else picked.Remove(key);
        _s.Settings.Picked = picked.ToList();
        _s.Save();
    }

    void TickAll(Func<Target, bool> which)
    {
        var picked = new HashSet<string>(_s.Settings.Picked);
        // The buttons work on what the search box shows: tick within it, keep the rest.
        foreach (Target t in Shown) { if (which(t)) picked.Add(t.Key); else picked.Remove(t.Key); }
        _s.Settings.Picked = picked.ToList();
        _s.Save();
        FillPick();
    }

    void FillCompare()
    {
        foreach (Node n in _compareWith.GetChildren()) { _compareWith.RemoveChild(n); n.QueueFree(); }
        var names = new List<string> { "B" };
        names.AddRange(_s.Settings.Saved.Keys.OrderBy(x => x).Take(5));
        _s.Settings.Compare.RemoveAll(n => !names.Contains(n));
        foreach (string n in names)
        {
            string name = n;
            var box = Kit.Check(n == "B" ? "Setup B" : n, _s.Settings.Compare.Contains(n), v =>
            {
                if (v) { if (!_s.Settings.Compare.Contains(name)) _s.Settings.Compare.Add(name); }
                else _s.Settings.Compare.Remove(name);
                _s.Save();
            }, n == "B" ? "Setup B from the Setups tab" : "A saved setup");
            _compareWith.AddChild(box);
        }
    }

    void Run()
    {
        if (KitGame.Current is not Game g) return;
        _s.Refresh(g);
        var picked = new HashSet<string>(_s.Settings.Picked);
        _s.Scan(g, Pickable.Where(t => picked.Contains(t.Key)).ToList(), _compare.ButtonPressed && _s.Settings.Compare.Count > 0);
        FillShow();
        Refresh();
    }

    void RunCurrent()
    {
        if (KitGame.Current is not Game g) return;
        _s.Refresh(g);
        if (_s.CurrentTarget is { } t)
        {
            _selected = t.Key;
            _s.Scan(g, new List<Target> { t }, _compare.ButtonPressed && _s.Settings.Compare.Count > 0);
        }
        FillShow();
        Refresh();
    }

    void FillShow()
    {
        _show.Clear();
        foreach (Setup side in _s.Sides.Skip(1)) _show.AddItem(side.Name == "B" ? "Setup B" : side.Name);
        _show.Visible = _showLabel.Visible = _s.Sides.Count > 2;
        if (_show.ItemCount > 0) _show.Select(0);
    }

    string? ShownSide => _s.Sides.Count > 1 && _show.Selected >= 0 && _show.Selected + 1 < _s.Sides.Count ? _s.Sides[_show.Selected + 1].Name : null;

    // ---- results ----

    static bool LowIsGood(Metric m) => m is Metric.Deaths or Metric.Eaten or Metric.DamageTaken;

    void Fill()
    {
        _filling = true;
        try
        {
            Metric sort = _s.Settings.Sort;
            _sortedBy.Text = $"Sorted by {ChartService.MetricName(sort)}. Click a column title to sort by it.";
            string? side = ShownSide;
            Dictionary<string, FightResult>? other = side != null && _s.Results.TryGetValue(side, out var o) ? o : null;
            var keyed = _s.A.Values.Where(r => r.Target != null)
                .Select(r => (A: r, B: other != null && other.TryGetValue(r.Target.Key, out FightResult? b) ? b : null)).ToList();
            double SortKey((FightResult A, FightResult? B) x)
            {
                FightResult r = x.B ?? x.A;
                if (r.Failed) return double.NegativeInfinity;
                double v = r.RateOf(sort).Value;
                return LowIsGood(sort) ? -v : v;
            }
            keyed = keyed.OrderByDescending(SortKey).ThenBy(x => x.A.Target.Order).ToList();
            // The best value of each column, to mark.
            var bestOf = new double[s_columns.Length];
            for (int c = 0; c < s_columns.Length; c++)
            {
                var vals = keyed.Where(k => !(k.B ?? k.A).Failed).Select(k => (k.B ?? k.A).RateOf(s_columns[c]).Value).ToList();
                bestOf[c] = vals.Count == 0 ? double.NaN : LowIsGood(s_columns[c]) ? vals.Min() : vals.Max();
            }
            TreeItem[] items = Kit.Rows(_table, keyed.Count);
            TreeItem? select = null;
            Game? game = KitGame.Current;
            for (int i = 0; i < keyed.Count; i++)
            {
                var (a, b) = keyed[i];
                TreeItem it = items[i];
                it.SetMetadata(0, a.Target.Key);
                it.SetText(0, a.Target.Name + (a.Target.Task ? " (task)" : ""));
                if (Icon(game, a.Target) is { } icon) it.SetIcon(0, icon);
                it.SetTooltipText(0, a.Target.Name + "\n" + a.Target.Group + (a.Target.Locked ? "\nLocked: you can't go here yet" : ""));
                it.SetCustomColor(0, a.Target.Locked ? Kit.Dim : Kit.Text);
                for (int c = 0; c < s_columns.Length; c++)
                {
                    Metric m = s_columns[c];
                    it.SetCustomColor(c + 1, Kit.Text);
                    if (a.Failed) { it.SetText(c + 1, c == 0 ? "failed" : ""); it.SetTooltipText(c + 1, a.Note); continue; }
                    Rate ra = a.RateOf(m);
                    if (b == null || b.Failed)
                    {
                        it.SetText(c + 1, ChartService.Num(ra.Value));
                        it.SetTooltipText(c + 1, RangeText(m, ra));
                        if (m == Metric.Deaths && ra.Value > 0) it.SetCustomColor(c + 1, Kit.Bad);
                        else if (keyed.Count > 1 && Math.Abs(ra.Value - bestOf[c]) < 1e-9 && ra.Value != 0) it.SetCustomColor(c + 1, Kit.Gold);
                        continue;
                    }
                    Difference d = Difference.Of(a, b, m);
                    string sign = d.Value >= 0 ? "+" : "";
                    it.SetText(c + 1, $"{ChartService.Num(d.B)} {sign}{ChartService.Num(d.Value)}");
                    it.SetTooltipText(c + 1, $"A {ChartService.Num(d.A)}, {side} {ChartService.Num(d.B)} an hour.\nDifference {sign}{ChartService.Num(d.Value)}, 95% range {ChartService.Num(d.Low)} to {ChartService.Num(d.High)}." + (d.Clear ? "" : "\nCould be luck: the range includes no difference."));
                    bool better = LowIsGood(m) ? d.Value < 0 : d.Value > 0;
                    it.SetCustomColor(c + 1, d.Clear ? (better ? Kit.Good : Kit.Bad) : Kit.Dim);
                }
                FightResult main = b ?? a;
                int last = s_columns.Length + 1;
                it.SetText(last, main.Failed ? "" : main.Safe ? "Safe" : main.Total.Deaths > 0 ? "Dies" : "Risky");
                it.SetCustomColor(last, main.Safe ? Kit.Good : Kit.Bad);
                it.SetTooltipText(last, main.Safe ? "No deaths, and hitpoints never under 20%" : $"Lowest hitpoints {main.LowestHp:P0}; deaths {main.Total.Deaths:0}");
                if (a.Target.Key == _selected) select = it;
            }
            if (select != null) select.Select(0);
            else if (items.Length > 0 && _selected == null) { _selected = items[0].GetMetadata(0).AsString(); items[0].Select(0); }
        }
        finally { _filling = false; }
        ShowDetails();
    }

    static string RangeText(Metric m, Rate r)
    {
        if (r.Low == r.High) return $"{ChartService.MetricName(m)}: {ChartService.Num(r.Value)} an hour";
        string rel = double.IsInfinity(r.Relative) || r.Relative > 0.5 ? $"{ChartService.Num(r.Low)} to {ChartService.Num(r.High)}" : $"± {r.Relative:P0}";
        return $"{ChartService.MetricName(m)}: {ChartService.Num(r.Value)} an hour ({rel}, 95% range)";
    }

    Target? Selected() => _s.Targets.FirstOrDefault(t => t.Key == _selected) ?? _s.A.Values.FirstOrDefault(r => r.Target.Key == _selected)?.Target;

    void ShowDetails()
    {
        Target? t = Selected();
        _fightNow.Disabled = t == null || t.Locked;
        _fightNow.TooltipText = t == null ? "Click a fight in the results first" : t.Locked ? "You can't go here yet" : "Start this fight in the game, as if you picked it in the combat areas";
        bool course = Messages.HasListener("course.fight");
        _toCourse.Disabled = t == null || !course;
        _toCourse.TooltipText = !course ? "Needs the Course mod" : t == null ? "Click a fight in the results first" : "Add this fight to Course's queue (an hour, in the gear you wear)";
        _toBest.Disabled = t == null;
        _toBest.TooltipText = t == null ? "Click a fight in the results first" : "Open Best setup for this fight";
        if (t == null || !_s.A.TryGetValue(t.Key, out FightResult? a)) { _details.Text = t == null ? "Simulate some fights, then click one for everything about it." : $"[b]{t.Name}[/b]\nNot simulated yet."; return; }
        Game? game = KitGame.Current;
        var sb = new StringBuilder();
        sb.Append($"[b]{t.Name}[/b]\n[color=#a7a49b]{t.Group}{(t.Task ? ", your slayer task" : "")}[/color]\n");
        var sides = _s.Sides.Skip(1).Select(x => (x.Name, R: _s.Results.TryGetValue(x.Name, out var d) && d.TryGetValue(t.Key, out FightResult? r) ? r : null)).Where(x => x.R != null).ToList();
        Describe(sb, a, sides.Count == 0 ? "" : "A, as you are", game);
        foreach (var (name, r) in sides) { sb.Append('\n'); Describe(sb, r!, name == "B" ? "Setup B" : name, game); }
        if (game != null && !a.Failed)
        {
            var drops = ChartService.Drops(game, t);
            double per = t.Kind == TargetKind.Dungeon ? a.RateOf(Metric.Runs).Value : a.RateOf(Metric.Kills).Value;
            var rare = drops.Where(x => x.Chance < 0.05).Take(8).ToList();
            if (rare.Count > 0 && per > 0)
            {
                sb.Append($"\n[b]Rare drops[/b] (time to each at {ChartService.Num(per)} {(t.Kind == TargetKind.Dungeon ? "runs" : "kills")}/h)\n");
                foreach (var (_, name, chance) in rare)
                    sb.Append($"{name}: 1 in {ChartService.Num(1 / chance)}, about every {ChartService.Duration(3600 / (per * chance))}\n");
            }
        }
        _details.Text = sb.ToString();
    }

    void Describe(StringBuilder sb, FightResult r, string title, Game? game)
    {
        if (title.Length > 0) sb.Append($"\n[b]{title}[/b]\n");
        if (r.Failed) { sb.Append($"[color=#ec7f6c]{r.Note}[/color]\n"); return; }
        if (r.Note.Length > 0) sb.Append($"[color=#f0c348]{r.Note}[/color]\n");
        if (r.Stopped.Length > 0) sb.Append($"[color=#ec7f6c]Stopped after {Hours(r.Hours)}: {r.Stopped}[/color]\n");
        sb.Append($"[color=#a7a49b]{Hours(r.Hours)} of fighting simulated in {r.RealSeconds:0.0} s.[/color]\n");
        foreach (Metric m in new[] { Metric.StyleXp, Metric.Xp, Metric.Kills, Metric.Gold, Metric.Profit, Metric.SlayerCoins, Metric.Deaths, Metric.Eaten, Metric.DamageTaken })
        {
            Rate rate = r.RateOf(m);
            if (rate.Value == 0 && m is Metric.SlayerCoins or Metric.Eaten or Metric.Deaths) continue;
            string range = rate.Low == rate.High ? "" : $" [color=#a7a49b]({ChartService.Num(rate.Low)} to {ChartService.Num(rate.High)})[/color]";
            sb.Append($"{ChartService.MetricName(m)}: [b]{ChartService.Num(rate.Value)}[/b]/h{range}\n");
        }
        sb.Append($"Lowest hitpoints {r.LowestHp:P0}, biggest hit taken {r.BiggestHit}");
        sb.Append(double.IsNaN(r.FirstDeath) ? "\n" : $", first death after {Hours(r.FirstDeath)}\n");
        if (r.Total.Runs > 0)
        {
            double runs = r.RateOf(Metric.Runs).Value;
            sb.Append($"Dungeon: {runs:0.##} runs/h, {ChartService.Duration(3600 / runs)} a run, {r.Total.Deaths / r.Total.Runs:0.##} deaths and {r.Total.Eaten / r.Total.Runs:0.#} food a run\n");
        }
        if (r.XpBySkill.Count > 0)
            sb.Append("XP/h: " + string.Join(", ", r.XpBySkill.OrderByDescending(x => x.Value).Take(6).Select(x => $"{Short(x.Key)} {ChartService.Num(x.Value / r.Hours)}")) + "\n");
        if (r.ItemsGained.Count > 0)
            sb.Append("Loot/h: " + string.Join(", ", r.ItemsGained.OrderByDescending(x => x.Value * Price(game, x.Key)).Take(8).Select(x => $"{ChartService.ItemName(game, x.Key)} {Per(x.Value, r.Hours)}")) + "\n");
        if (r.ItemsUsed.Count > 0)
            sb.Append("Used/h: " + string.Join(", ", r.ItemsUsed.OrderByDescending(x => x.Value).Take(6).Select(x => $"{ChartService.ItemName(game, x.Key)} {Per(x.Value, r.Hours)}")) + "\n");
    }

    static string Per(double total, double hours)
    {
        double v = total / Math.Max(1e-9, hours);
        return v >= 1 ? ChartService.Num(v) : $"1 per {Hours(1 / Math.Max(1e-12, v))}";
    }

    static string Hours(double h) => h >= 1 ? $"{h:0.#} h" : $"{h * 60:0} min";
    static string Short(string id) => id.Contains(':') ? id[(id.IndexOf(':') + 1)..] : id;

    static double Price(Game? g, string id) =>
        g != null && g.Data.TryGetObject<Item>(id, out Item? it) && it.SellsFor != null ? it.SellsFor.Quantity : 0;

    void FightNow()
    {
        if (KitGame.Current is not Game g || Selected() is not { } t || t.Locked) return;
        if (GameAccess.IsComputingOffline) return;
        CombatEntity? combat = Targets.Combat(g);
        BaseCombatArea? area = combat?.Areas.ActiveAreas.Keys.FirstOrDefault(a => a.Id == t.Area);
        if (combat == null || area == null) return;
        // The same as picking it in the combat areas: only fights the game lets you pick.
        if (!area.UnlockRequirements.AreMet) return;
        if (area is Dungeon d) combat.Areas.SelectDungeon(d);
        else if (area is CombatArea ca && ca.Enemies.FirstOrDefault(e => e.Id == t.Enemy) is Enemy en && en.Requirements?.AreMet != false) combat.Areas.SelectEnemy(ca, en);
    }

    void ToCourse()
    {
        if (Selected() is not { } t) return;
        Messages.Publish("course.fight", (t.Area, t.Kind == TargetKind.Dungeon ? "" : t.Enemy, t.Name));
    }

    // ---- setups ----

    void FillSetup()
    {
        foreach (GridContainer grid in new[] { _slots, _prayerSlots, _beltSlots })
            foreach (Node n in grid.GetChildren()) { grid.RemoveChild(n); n.QueueFree(); }
        if (KitGame.Current is not Game g || Targets.Combat(g) is not { } combat) { _setupNote.Text = "Load a character first."; return; }
        EquipmentComponent eq = combat.Equipment;
        BankEntity? bank = g.Entities.GetAllObjects().OfType<BankEntity>().FirstOrDefault();
        var owned = new HashSet<string>(StringComparer.Ordinal);
        if (bank != null) foreach (var st in bank.Inventory.Stacks) if (st.Quantity > 0) owned.Add(st.Item.Id);
        foreach (Item it in eq.EquippedItems) owned.Add(it.Id);
        List<Item> all;
        try { all = g.Data.GetDataRegistryOutput<Item>().GetAllObjects().ToList(); }
        catch { all = new(); }
        Setup b = _s.Settings.B;

        string Note(bool met, bool own) => (own ? "owned" : "") + (met ? "" : (own ? ", " : "") + "can't wear yet");
        bool Met(GamesByMalcs.Melvor2.Conditions.ConditionGroup? c) { try { return c?.AreMet ?? true; } catch { return false; } }

        var gear = all.Select(it => (it, cap: it.Capabilities.TryGet<EquipmentCapability>(out EquipmentCapability c) ? c : null)).Where(x => x.cap != null).ToList();
        foreach (EquipmentSlot slot in eq.Config.EquipmentSlots)
        {
            if (!eq.TryGetActiveSlot(slot, out IActiveEquipmentSlot? active)) continue;
            Item? wornItem = !active.IsEmpty && !active.IsOccupied ? active.Equipped.Item : null;
            string worn = wornItem?.DisplayName.ToString() ?? "nothing";
            var picker = new SearchPicker(240) { Placeholder = $"As you are ({worn})" };
            var list = new List<PickItem> { new("*", $"As you are ({worn})", Kit.Icon(wornItem?.Icon, 18)), new("", "Nothing") };
            foreach (var (it, cap) in gear.Where(x => x.cap!.Type == slot.FitsType).OrderByDescending(x => owned.Contains(x.it.Id)).ThenBy(x => x.it.DisplayName.ToString()))
                list.Add(new PickItem(it.Id, it.DisplayName.ToString(), Kit.Icon(it.Icon, 18), !Met(cap!.Requirements), Note(Met(cap!.Requirements), owned.Contains(it.Id))));
            string slotId = slot.Id;
            picker.SetItems(list, b.Gear.TryGetValue(slotId, out string? have) ? have : "*");
            picker.Picked += p =>
            {
                if (p.Id == "*") _s.Settings.B.Gear.Remove(slotId); else _s.Settings.B.Gear[slotId] = p.Id;
                _s.Save();
                FillStances();
                SetupNote();
            };
            _slots.AddChild(Kit.Label(slot.DisplayName.ToString(), null, 14));
            _slots.AddChild(picker.Button);
        }

        List<Prayer> prayers;
        try { prayers = g.Data.GetDataRegistryOutput<Prayer>().GetAllObjects().ToList(); }
        catch { prayers = new(); }
        int pn = 0;
        foreach (var (slot, active) in combat.Prayer.ActiveSlots)
        {
            if (!Met(active.UnlockRequirements)) continue;
            string now = active.Selected?.Data.DisplayName.ToString() ?? "none";
            var picker = new SearchPicker(240) { Placeholder = $"As you are ({now})" };
            var list = new List<PickItem> { new("*", $"As you are ({now})"), new("", "No prayer") };
            foreach (Prayer p in prayers.Where(q => q.FitsInSlot == active.FitsType))
                list.Add(new PickItem(p.Id, p.DisplayName.ToString(), Kit.Icon(p.Icon, 18), !Met(p.UnlockRequirements), Met(p.UnlockRequirements) ? "" : "locked"));
            string slotId = slot.Id;
            picker.SetItems(list, b.Prayers.TryGetValue(slotId, out string? have) ? have : "*");
            picker.Picked += p => { if (p.Id == "*") _s.Settings.B.Prayers.Remove(slotId); else _s.Settings.B.Prayers[slotId] = p.Id; _s.Save(); SetupNote(); };
            _prayerSlots.AddChild(Kit.Label($"Prayer {++pn}", null, 14));
            _prayerSlots.AddChild(picker.Button);
        }
        var beltItems = all.Select(it => (it, cap: it.Capabilities.TryGet<ToolbeltCapability>(out ToolbeltCapability c) ? c : null)).Where(x => x.cap != null).ToList();
        foreach (ToolbeltSlot slot in combat.Toolbelt.Config.ToolbeltSlots)
        {
            if (!combat.Toolbelt.TryGetActiveSlot(slot, out IActiveToolbeltSlot? active)) continue;
            string now = active.Equipped?.Item.DisplayName.ToString() ?? "nothing";
            var picker = new SearchPicker(240) { Placeholder = $"As you are ({now})" };
            var list = new List<PickItem> { new("*", $"As you are ({now})", Kit.Icon(active.Equipped?.Item.Icon, 18)), new("", "Nothing") };
            foreach (var (it, cap) in beltItems.Where(x => x.cap!.FitsInSlot == slot.FitsType).OrderByDescending(x => owned.Contains(x.it.Id)))
                list.Add(new PickItem(it.Id, it.DisplayName.ToString(), Kit.Icon(it.Icon, 18), !owned.Contains(it.Id), owned.Contains(it.Id) ? "owned" : ""));
            string slotId = slot.Id;
            picker.SetItems(list, b.Belt.TryGetValue(slotId, out string? have) ? have : "*");
            picker.Picked += p => { if (p.Id == "*") _s.Settings.B.Belt.Remove(slotId); else _s.Settings.B.Belt[slotId] = p.Id; _s.Save(); SetupNote(); };
            _beltSlots.AddChild(Kit.Label(slot.DisplayName.ToString(), null, 14));
            _beltSlots.AddChild(picker.Button);
        }

        FillStances();
        var spells = new List<PickItem> { new("*", "As you are") };
        try
        {
            foreach (MagicSpell sp in g.Data.GetDataRegistryOutput<MagicSpell>().GetAllObjects())
                spells.Add(new PickItem(sp.Id, sp.DisplayName.ToString(), Kit.Icon(sp.Icon, 18), !Met(sp.UnlockRequirements), Met(sp.UnlockRequirements) ? "" : "locked"));
        }
        catch { }
        _spell.SetItems(spells, b.Spell.Length > 0 ? b.Spell : "*");
        var foods = new List<PickItem> { new("*", "As you are") };
        foreach (Item it in all)
            if (it.Capabilities.TryGet<FoodCapability>(out FoodCapability? _))
                foods.Add(new PickItem(it.Id, it.DisplayName.ToString(), Kit.Icon(it.Icon, 18), false, owned.Contains(it.Id) ? "owned" : ""));
        _food.SetItems(foods, b.Food.Length > 0 ? b.Food : "*");
        _yourLevels.Clear();
        foreach (var e in g.LeveledEntities) _yourLevels[e.Id] = e.Experience.Level;
        foreach (var (id, spin) in _levels)
            spin.SetValueNoSignal(b.Levels.TryGetValue(id, out int lv) ? lv : _yourLevels.GetValueOrDefault(id, 1));
        _unlimited.SetPressedNoSignal(b.Unlimited);
        _saved.Clear();
        foreach (string n in _s.Settings.Saved.Keys.OrderBy(x => x)) _saved.AddItem(n);
        SetupNote();
    }

    void SetupNote()
    {
        Setup b = _s.Settings.B;
        _setupNote.Text = b.IsBlank ? "Setup B is the same as you are now." : $"Setup B changes: {Changes(KitGame.Current, b)}.";
    }

    void FillStances()
    {
        _stance.Clear();
        _stanceList.Clear();
        _stance.AddItem("As you are");
        if (KitGame.Current is not Game g || Targets.Combat(g) is not { } combat) return;
        // B's weapon: the one B puts on, else the one you hold.
        WeaponCapability? weapon = combat.Equipment.CurrentWeapon.Weapon;
        foreach (var (_, itemId) in _s.Settings.B.Gear)
            if (itemId.Length > 0 && g.Data.TryGetObject<Item>(itemId, out Item? it) && it.Capabilities.TryGet<WeaponCapability>(out WeaponCapability w)) weapon = w;
        if (weapon == null) return;
        _stanceList = weapon.Type.Stances.ToList();
        foreach (AttackStance st in _stanceList) _stance.AddItem(st.DisplayName.ToString());
        _stance.Select(_stanceList.FindIndex(x => x.Id == _s.Settings.B.Stance) + 1);
    }

    static string Changes(Game? g, Setup b)
    {
        var parts = new List<string>();
        foreach (var (_, item) in b.Gear) parts.Add(item.Length == 0 ? "an empty slot" : ChartService.ItemName(g, item));
        foreach (var (_, p) in b.Prayers) parts.Add(p.Length == 0 ? "no prayer" : "prayer " + Short(p));
        foreach (var (_, item) in b.Belt) parts.Add(item.Length == 0 ? "an empty toolbelt slot" : ChartService.ItemName(g, item));
        if (b.Stance.Length > 0) parts.Add("stance " + Short(b.Stance));
        if (b.Spell.Length > 0) parts.Add("spell " + Short(b.Spell));
        if (b.Food.Length > 0) parts.Add("food " + ChartService.ItemName(g, b.Food));
        foreach (var (skill, lv) in b.Levels) parts.Add($"{Short(skill)} {lv}");
        return string.Join(", ", parts);
    }

    void FromWorn()
    {
        if (KitGame.Current is not Game g) return;
        Setup now = ChartService.Explicit(g);
        _s.Settings.B.Gear = now.Gear;
        _s.Settings.B.Prayers = now.Prayers;
        _s.Settings.B.Belt = now.Belt;
        _s.Save();
        FillSetup();
    }

    void SaveSetup()
    {
        string name = _saveName.Text.Trim();
        if (name.Length == 0 || name == "A" || name == "B") { _setupNote.Text = "Type a name for it (not A or B) first."; return; }
        Setup c = _s.Settings.B.Copy();
        c.Name = name;
        _s.Settings.Saved[name] = c;
        _s.Save();
        FillSetup();
        FillCompare();
        _setupNote.Text = $"Saved as \"{name}\". Tick it next to \"Compare with\" on Fights to compare it too.";
    }

    void LoadSaved()
    {
        if (_saved.Selected < 0) return;
        string name = _saved.GetItemText(_saved.Selected);
        if (!_s.Settings.Saved.TryGetValue(name, out Setup? saved)) return;
        _s.Settings.B = saved.Copy();
        _s.Settings.B.Name = "B";
        _s.Save();
        FillSetup();
    }

    void DeleteSaved()
    {
        if (_saved.Selected < 0) return;
        _s.Settings.Saved.Remove(_saved.GetItemText(_saved.Selected));
        _s.Save();
        FillSetup();
        FillCompare();
    }

    void ToB(Setup? s)
    {
        if (s == null) return;
        Setup c = s.Copy();
        c.Name = "B";
        c.Unlimited = _s.Settings.B.Unlimited;
        _s.Settings.B = c;
        _s.Save();
        Show(1);
    }

    void FillStatTargets()
    {
        if (KitGame.Current is Game g && _s.Targets.Count == 0) _s.Refresh(g);
        string? keep = _statTarget.SelectedId ?? _s.CurrentTarget?.Key ?? _selected;
        _statTarget.SetItems(_s.Targets.Where(t => t.Kind == TargetKind.Enemy).Select(t => new PickItem(t.Key, t.Name, Icon(KitGame.Current, t), t.Locked, t.Group)), keep);
    }

    void Measure()
    {
        if (KitGame.Current is not Game g) return;
        Target? t = _s.Targets.FirstOrDefault(x => x.Key == _statTarget.SelectedId);
        if (t == null) { _statsNote.Text = "Choose an enemy to measure against."; return; }
        if (!_s.StartPreview(g, t)) _statsNote.Text = "Chart is busy; try again when it's done.";
    }

    void FillStats()
    {
        _statsNote.Text = _s.PreviewNote.Length > 0 ? _s.PreviewNote : _s.Preview.Count == 0 ? "Choose an enemy and press Measure." : "From the game itself, without fighting. Hit chances are against the enemy chosen.";
        var l = _s.Preview;
        if (l.Count < 2) { _stats.Clear(); return; }
        StatLine a = l[0], b = l[1];
        var rows = new (string Name, double A, double B, bool HighGood, string Fmt)[]
        {
            ("Damage a second", a.Dps, b.Dps, true, "0.#"),
            ("Your hit chance", Pct(a.HitChance), Pct(b.HitChance), true, "P1"),
            ("Max hit", a.MaxHit, b.MaxHit, true, "0"),
            ("Min hit", a.MinHit, b.MinHit, true, "0"),
            ("Attack interval (s)", Sec(a.Interval), Sec(b.Interval), false, "0.00"),
            ("Accuracy rating", a.Accuracy, b.Accuracy, true, "N0"),
            ("Its hit chance on you", Pct(a.EnemyHitChance), Pct(b.EnemyHitChance), false, "P1"),
            ("Evasion rating", a.Evasion, b.Evasion, true, "N0"),
            ("Max hitpoints", a.MaxHp, b.MaxHp, true, "N0"),
            ("Armour", a.Armour, b.Armour, true, "N0"),
            ("Lifesteal", a.Lifesteal, b.Lifesteal, true, "0.##"),
            ("Critical chance", a.Crit, b.Crit, true, "0.##"),
        };
        TreeItem[] items = Kit.Rows(_stats, rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            var (name, va, vb, high, fmt) = rows[i];
            items[i].SetText(0, name);
            items[i].SetText(1, va.ToString(fmt));
            items[i].SetText(2, vb.ToString(fmt));
            double d = vb - va;
            items[i].SetText(3, Math.Abs(d) < 1e-9 ? "" : (d > 0 ? "+" : "") + d.ToString(fmt));
            items[i].SetCustomColor(3, Math.Abs(d) < 1e-9 ? Kit.Dim : (d > 0) == high ? Kit.Good : Kit.Bad);
        }
        static double Pct(double v) => v > 1 ? v / 100 : v;
        static double Sec(double v) => v > 50 ? v / 1000 : v;
    }

    // ---- best setup ----

    void FillBestTargets()
    {
        if (KitGame.Current is Game g && _s.Targets.Count == 0) _s.Refresh(g);
        string? keep = _bestTarget.SelectedId ?? _selected ?? _s.CurrentTarget?.Key;
        _bestTarget.SetItems(_s.Targets.Select(t => new PickItem(t.Key, t.Name, Icon(KitGame.Current, t), t.Locked, t.Group)), keep);
    }

    void FillDrops()
    {
        if (KitGame.Current is not Game g) return;
        Target? t = _s.Targets.FirstOrDefault(x => x.Key == _bestTarget.SelectedId);
        var items = t == null ? new List<PickItem>() : ChartService.Drops(g, t).Select(d => new PickItem(d.Id, d.Name, null, false, $"1 in {ChartService.Num(1 / d.Chance)}")).ToList();
        _dropItem.SetItems(items, _s.Settings.DropItem.Length > 0 ? _s.Settings.DropItem : null);
    }

    void FindBest()
    {
        if (KitGame.Current is not Game g) return;
        Target? t = _s.Targets.FirstOrDefault(x => x.Key == _bestTarget.SelectedId);
        if (t == null) { _bestStatus.Text = "Choose a fight first."; return; }
        if (_goal.Selected == s_goals.Length && _s.Settings.DropItem.Length == 0) { _bestStatus.Text = "Choose the drop you want first."; return; }
        Setup start = _from.Selected == 1 ? _s.Settings.B : new Setup { Name = "As you are", Unlimited = _s.Settings.B.Unlimited };
        _s.StartSearch(g, t, start);
        Refresh();
    }

    void FillBest()
    {
        // A cancelled or failed search has no setup to show or act on, only what it found before it stopped.
        SearchAnswer? a = _s.Answer is { Problem.Length: 0 } done ? done : null;
        string problem = _s.Answer?.Problem ?? "";
        SearchRequest? q = _s.Asked;
        Game? g = KitGame.Current;
        _equipOwned.Disabled = a == null || (a.Owned ?? (a.Upgrades.Count == 0 ? a.Best : null)) == null;
        _bestToB.Disabled = a?.BestResult == null;
        _ownedToB.Disabled = a?.Owned == null;
        _ownedToB.TooltipText = a?.Owned == null ? "Shown when the best setup needs something you don't own" : "Copy the best setup of only what you own into setup B";
        _saferToB.Disabled = a?.Safer == null;
        _saferToB.TooltipText = a?.Safer == null ? "Shown when the best setup died or got low on hitpoints" : "Copy the safer setup into setup B";
        if (q == null) { _bestTable.Clear(); _bestText.Text = "Choose a fight and a goal, then Find best setup. Every choice for each slot is first measured with the game's own numbers (no fighting); the ones beaten on every number are dropped, and the rest race on the same dice, short fights first. A slot only changes when the gain is more than luck."; FillUpgrades(null); return; }
        Setup shown = a?.Best ?? _s.LiveBest ?? q.Base;
        TreeItem[] rows = Kit.Rows(_bestTable, q.Slots.Count);
        for (int i = 0; i < q.Slots.Count; i++)
        {
            SlotChoices sl = q.Slots[i];
            rows[i].SetText(0, sl.SlotName);
            rows[i].SetTooltipText(0, sl.SlotName);
            SetChoice(rows[i], 1, g, q.Base, sl);
            SetChoice(rows[i], 2, g, shown, sl);
            bool changed = Value(q.Base, sl) != Value(shown, sl) || (sl.IsWeapon && q.Base.Stance != shown.Stance);
            rows[i].SetCustomColor(2, changed ? Kit.Gold : Kit.Text);
            if (a != null && a.SlotGain.TryGetValue(sl.SlotId, out double gain) && Math.Abs(gain) > 1e-9)
            {
                rows[i].SetText(3, (gain > 0 ? "+" : "") + ChartService.Num(gain));
                rows[i].SetCustomColor(3, gain > 0 ? Kit.Good : Kit.Bad);
            }
            else rows[i].SetText(3, "");
            if (a?.Owned != null) SetChoice(rows[i], 4, g, a.Owned, sl); else rows[i].SetText(4, "");
            string id = Value(shown, sl);
            SlotOption? opt = sl.Options.FirstOrDefault(o => o.ItemId == id);
            rows[i].SetTooltipText(2, opt == null ? "" : opt.UpgradeId.Length > 0 ? $"Upgrade {opt.UpgradeFrom}: {opt.Cost}" : opt.Owned ? "" : "You don't own this yet");
        }

        var sb = new StringBuilder();
        sb.Append($"[b]{q.Target.Name}[/b], most {q.GoalName}{(q.MaxDeaths <= 0 ? ", never dying" : "")}\n");
        if (a == null)
        {
            if (_s.Searching) sb.Append("Searching. The best so far shows in the table, in gold where it differs from now.\n");
            else if (problem.Length > 0) sb.Append($"[color=#ec7f6c]{(problem == "Cancelled" ? "Cancelled. The table shows the best found before it stopped; press Find best setup to search again." : problem)}[/color]\n");
            _bestText.Text = sb.ToString();
            FillUpgrades(null);
            return;
        }
        Line(sb, "Now", a.Current, null, q.Goal);
        Line(sb, "Best", a.BestResult, a.Current, q.Goal);
        if (a.Owned != null) Line(sb, "Best you own", a.OwnedResult, a.Current, q.Goal);
        if (a.Safer != null) Line(sb, "Safer", a.SaferResult, a.Current, q.Goal);
        if (_s.Settings.DropItem.Length > 0 && a.BestResult != null && g != null)
        {
            var drop = ChartService.Drops(g, q.Target).FirstOrDefault(d => d.Id == _s.Settings.DropItem);
            double per = q.Goal == Metric.Runs ? a.BestResult.RateOf(Metric.Runs).Value : a.BestResult.RateOf(Metric.Kills).Value;
            if (drop.Chance > 0 && per > 0) sb.Append($"{drop.Name}: about one every {ChartService.Duration(3600 / (per * drop.Chance))} with the best setup.\n");
        }
        if (a.Upgrades.Count > 0)
        {
            sb.Append("\n[b]Worth getting[/b] (over the best you own, per hour)\n");
            foreach (Upgrade u in a.Upgrades.Take(10))
            {
                sb.Append($"{u.Name} ({u.SlotName}): +{ChartService.Num(u.Gain)} [color=#a7a49b](at least +{ChartService.Num(u.GainLow)})[/color]");
                if (u.UpgradeId.Length > 0) sb.Append($"\n  [color=#a7a49b]upgrade {u.UpgradeFrom}: {u.Cost}{(u.CanAfford ? "" : " (not enough yet)")}[/color]");
                sb.Append('\n');
            }
        }
        if (a.CloseCalls.Count > 0)
        {
            sb.Append("\n[b]Too close to call[/b] (either is as good, within luck)\n");
            foreach (string c in a.CloseCalls) sb.Append(c + "\n");
        }
        _bestText.Text = sb.ToString();
        FillUpgrades(a);
    }

    void FillUpgrades(SearchAnswer? a)
    {
        string? keep = _upgradePick.Selected >= 0 && _upgradePick.Selected < _upgradePick.ItemCount ? _upgradePick.GetItemMetadata(_upgradePick.Selected).AsString() : null;
        _upgradePick.Clear();
        var ups = a?.Upgrades.Where(u => u.UpgradeId.Length > 0).ToList() ?? new();
        foreach (Upgrade u in ups)
        {
            _upgradePick.AddItem($"{u.Name}{(u.CanAfford ? "" : " (not enough yet)")}");
            _upgradePick.SetItemMetadata(_upgradePick.ItemCount - 1, u.UpgradeId);
            if (u.UpgradeId == keep) _upgradePick.Select(_upgradePick.ItemCount - 1);
        }
        _upgradePick.Visible = _upgradeNow.Visible = ups.Count > 0;
    }

    static string Value(Setup s, SlotChoices sl) => sl.Kind switch
    {
        SlotKind.Gear => s.Gear.TryGetValue(sl.SlotId, out string? g) ? g : "",
        SlotKind.Prayer => s.Prayers.TryGetValue(sl.SlotId, out string? p) ? p : "",
        SlotKind.Belt => s.Belt.TryGetValue(sl.SlotId, out string? b) ? b : "",
        SlotKind.Spell => s.Spell,
        _ => "",
    };

    static void SetChoice(TreeItem row, int col, Game? g, Setup s, SlotChoices sl)
    {
        string id = Value(s, sl);
        SlotOption? opt = sl.Options.FirstOrDefault(o => o.ItemId == id && (!sl.IsWeapon || o.Stance == s.Stance))
                          ?? sl.Options.FirstOrDefault(o => o.ItemId == id);
        string text = id.Length == 0 ? "nothing" : opt?.Name ?? ChartService.ItemName(g, id);
        row.SetText(col, text);
        Texture2D? icon = null;
        if (g != null && id.Length > 0 && sl.Kind is SlotKind.Gear or SlotKind.Belt && g.Data.TryGetObject<Item>(id, out Item? it)) icon = Kit.Icon(it.Icon, 20);
        else if (g != null && id.Length > 0 && sl.Kind == SlotKind.Prayer && g.Data.TryGetObject<Prayer>(id, out Prayer? pr)) icon = Kit.Icon(pr.Icon, 20);
        row.SetIcon(col, icon!);
    }

    static void Line(StringBuilder sb, string name, FightResult? r, FightResult? now, Metric goal)
    {
        if (r == null) return;
        if (r.Failed) { sb.Append($"{name}: [color=#ec7f6c]{r.Note}[/color]\n"); return; }
        Rate g = r.RateOf(goal);
        sb.Append($"{name}: [b]{ChartService.Num(g.Value)}[/b] {ChartService.MetricName(goal)}/h");
        if (now != null && !now.Failed)
        {
            double was = now.RateOf(goal).Value;
            if (was > 0) sb.Append($" ({(g.Value - was) / was:+0%;-0%;0%})");
        }
        sb.Append($", {ChartService.Num(r.RateOf(Metric.Kills).Value)} kills, {r.RateOf(Metric.Deaths).Value:0.##} deaths, lowest HP {r.LowestHp:P0}\n");
    }

    void EquipOwned()
    {
        if (KitGame.Current is not Game g || _s.Answer is not { Problem.Length: 0 } a) return;
        Setup? s = a.Owned ?? (a.Upgrades.Count == 0 ? a.Best : null) ?? a.Best;
        _bestStatus.Text = ChartService.Equip(g, s);
    }

    void UpgradeNow()
    {
        if (KitGame.Current is not Game g || _upgradePick.Selected < 0) return;
        string id = _upgradePick.GetItemMetadata(_upgradePick.Selected).AsString();
        _bestStatus.Text = ChartService.UpgradeNow(g, id);
    }
}
