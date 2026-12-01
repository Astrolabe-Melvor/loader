using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using Godot;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Logbook;

/// <summary>F7: this session's XP, items and currencies, notable drops, past sessions, options.</summary>
sealed class LogWindow
{
    static readonly string[] s_tabs = { "This session", "Notable drops", "Luck", "Past sessions", "Options" };
    // Saved window sizes per tab keep their old names, so adding Luck didn't shift them.
    static readonly string[] s_pages = { "tab0", "tab1", "luck", "tab2", "tab3" };
    const int LuckTab = 2, PastTab = 3, OptionsTab = 4;

    readonly Tracker _t;
    readonly KitWindow _win;
    readonly Button[] _tabButtons = new Button[5];
    readonly Control[] _panels = new Control[5];
    int _tab;

    readonly Label _head, _money, _away;
    readonly Tree _skills, _items, _drops, _luck;
    readonly Label _luckHead;
    readonly CheckBox _rareOnly, _panelOn;
    readonly Tree _pastList;
    readonly Label _pastText;
    readonly Dictionary<string, bool> _pastOpen = new();
    Session? _pastShown;
    List<Session> _past = new();
    double _next;

    public LogWindow(Tracker t)
    {
        _t = t;
        _win = new KitWindow("Logbook", "what you gained, and how fast", new Vector2(940, 0));
        _win.SetPage("tab0");   // each tab has its own size
        _win.SetHelp(Help.Text);
        Button restart = Kit.Btn("Start a new session", () => _t.Restart());
        restart.TooltipText = "End this session (it goes to Past sessions) and start counting from now";
        _win.HeaderExtras.AddChild(restart);

        var tabRow = new HBoxContainer();
        for (int i = 0; i < s_tabs.Length; i++)
        {
            int at = i;
            _tabButtons[i] = Kit.Btn(s_tabs[i], () => Show(at));
            _tabButtons[i].ThemeTypeVariation = "Tab";
            _tabButtons[i].ToggleMode = true;
            tabRow.AddChild(_tabButtons[i]);
        }
        _win.Body.AddChild(tabRow);

        // ---- this session ----
        var now = Panel(0);
        _head = Kit.Label("", null, 14);
        now.AddChild(_head);
        _money = Wrapped("");
        now.AddChild(_money);
        _skills = Table(new[] { "Skill", "XP gained", "XP per hour", "Level", "Next level in", "Actions" }, new[] { 200, 110, 110, 90, 120, 100 }, 90);
        now.AddChild(_skills);
        // Net: what came in less what was used (wheat into the mill, logs into the fire), so one column says it.
        _items = Table(new[] { "Item", "Net", "Per hour", "Worth per hour" }, new[] { 300, 120, 110, 140 }, 90);
        now.AddChild(_items);
        _away = Wrapped("");
        now.AddChild(_away);

        // ---- notable drops ----
        var drops = Panel(1);
        _rareOnly = Kit.Check("Only rare drops", false, on => { _t.SetOption(o => o.RareOnly = on); Refresh(); },
            "Untick to also list each item the first time it comes in this session");
        drops.AddChild(Kit.Row(_rareOnly, Kit.Spacer(),
            Kit.Label("Rare: 1 in 200 or rarer by the game's own odds for what you were doing, or 2.5% or less from opening a chest or a nest, in the game's own rarity colors. First: not seen before this session.", null, 12, "Dim")));
        _drops = Table(new[] { "Time", "Item", "Amount", "Why it is here" }, new[] { 120, 300, 90, 330 }, 430);
        drops.AddChild(_drops);

        // ---- luck ----
        var luck = Panel(LuckTab);
        _luckHead = Kit.Label("", null, 14);
        luck.AddChild(_luckHead);
        luck.AddChild(Wrapped("Every drop of 2.5% a roll or less (what the game colors rare, very rare or legendary), and a thieving target's rare loot: "
            + "how many times it was rolled (each action, kill or container opened), how many came, how many were expected at the game's base odds, "
            + "and how long since the last one. Bonuses that raise drop chances make you look luckier than you are."));
        _luck = Table(new[] { "Item", "From", "Chance", "Got", "Expected", "Since the last one" }, new[] { 230, 190, 150, 60, 80, 230 }, 380);
        luck.AddChild(_luck);

        // ---- past sessions ----
        var past = Panel(PastTab);
        _pastList = new Tree { Columns = 2, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(360, 430) };
        _pastList.SetColumnExpand(0, false);
        _pastList.SetColumnCustomMinimumWidth(0, 70);
        Kit.FoldDays(_pastList, _pastOpen);
        _pastList.ItemSelected += () =>
        {
            TreeItem? it = _pastList.GetSelected();
            if (it != null && it.GetMetadata(0).VariantType == Variant.Type.Int) ShowPast(it.GetMetadata(0).AsInt32());
        };
        _pastText = Wrapped("Pick a session.");
        _pastText.CustomMinimumSize = new Vector2(520, 0);
        _pastText.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        past.AddChild(Kit.Row(_pastList, _pastText));

        // ---- options ----
        var opts = Panel(OptionsTab);
        _panelOn = Kit.Check("Show a small panel with your XP and GP per hour", false, on => _t.SetOption(o => o.Panel = on));
        opts.AddChild(Kit.WithHint(_panelOn, "Drag it anywhere; \"–\" folds it, a click opens Logbook."));
        opts.AddChild(Kit.Indent(Kit.Row(Kit.Btn("Put the panel back in its first spot", () => _t.SetOption(o => { o.PanelX = o.PanelY = -1; o.PanelMin = false; }))), 28));
        opts.AddChild(Wrapped("A session starts when you load a character and ends when you close the game or press \"Start a new session\". "
            + "The last 60 are kept under Past sessions. Time the game spends catching up on time away is not counted in the per-hour rates; "
            + "it shows on its own as \"Last time away\"."));

        _win.Opened += () => { Show(_tab); Refresh(); };
        // Tick refreshes every 2 seconds; tables update in place, so scrolling and selection stay put.

        _win.SetTours(
            ("The basics (start here)", new[]
            {
                new TourStep("What Logbook does", "Logbook counts what you gain while you play: XP, items, gold and drops, with rates per hour. It starts counting when you load a character. Each tab has its own tour under [b]Tour[/b]."),
                new TourStep("This session", "Your XP and GP per hour so far, and what you earned while away.", () => _head, () => Show(0)),
                new TourStep("New session", "Starts counting again from now, for timing one activity against another. The old one goes to Past sessions.", () => restart, () => Show(0)),
            }),
            ("This session", new[]
            {
                new TourStep("Money", "Gold and other currencies gained (and spent), and what the items you gained sell for, per hour.", () => _money, () => Show(0)),
                new TourStep("Skills", "XP gained, XP per hour over the last 10 minutes (hover for the whole session), level, and how long until the next level at this rate.", () => _skills, () => Show(0)),
                new TourStep("Items", "What came in less what was used, per hour, and what that is worth. Red means you used more than you got.", () => _items, () => Show(0)),
                new TourStep("Time away", "What came in while the game caught up on time away. It isn't counted in the per-hour rates.", () => _away, () => Show(0)),
            }),
            ("Notable drops", new[]
            {
                new TourStep("Notable drops", "Rare drops: 1 in 200 or rarer by the game's own drop odds for what you were doing, or from a thieving target's rare loot, and what the game colors rare or rarer in a chest or nest you open. Untick Only rare drops to also see each item the first time it comes in this session. Beacon can chime on rare drops.", () => _drops, () => Show(1)),
            }),
            ("Luck", new[]
            {
                new TourStep("Luck", "Your rare drops against what the game's odds say you should have by now, and the dry streaks: how many actions, kills or openings since each last came.", () => _luck, () => Show(LuckTab)),
            }),
            ("Past sessions", new[]
            {
                new TourStep("Sessions by day", "The last 60 sessions, kept between game runs, in days that fold (click one). The day's line has its total XP.", () => _pastList, () => Show(PastTab)),
                new TourStep("What a session earned", "The newest opens by itself; click another to see its XP, gold, most gained items and rare drops.", () => _pastText, () => Show(PastTab)),
            }),
            ("Options", new[]
            {
                new TourStep("The XP panel", "A small panel with your XP and GP per hour while you play. Drag it anywhere; the button puts it back.", () => _panelOn, () => Show(OptionsTab)),
            }));
    }

    public void Toggle() => _win.Toggle();
    public void SetKeyLabel(string key) => _win.CloseText = key.Length > 0 ? $"Close ({key})" : "Close";

    VBoxContainer Panel(int index)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", Visible = index == 0 };
        var box = new VBoxContainer();
        card.AddChild(box);
        _panels[index] = card;
        _win.Body.AddChild(card);
        return box;
    }

    static Label Wrapped(string text)
    {
        var l = Kit.Label(text, null, 13, "Dim");
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(880, 0);
        return l;
    }

    static Tree Table(string[] titles, int[] widths, int height)
    {
        var t = new Tree
        {
            Columns = titles.Length, ColumnTitlesVisible = true, HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(0, height),
        };
        for (int c = 0; c < titles.Length; c++)
        {
            t.SetColumnTitle(c, titles[c]);
            t.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
            t.SetColumnCustomMinimumWidth(c, widths[c]);
            t.SetColumnExpand(c, c == 0);
        }
        return t;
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
        if (which == PastTab) RefreshPast();
        else Refresh();
    }

    public void Tick()
    {
        if (!_win.Visible) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _next) return;
        _next = now + 2;
        if (_tab != PastTab) Refresh();
    }

    // ---- formatting ----

    public static string Num(double v)
    {
        double a = Math.Abs(v);
        return a >= 1e9 ? $"{v / 1e9:0.##}B" : a >= 1e6 ? $"{v / 1e6:0.##}M" : a >= 1e4 ? $"{v / 1e3:0.#}k" : $"{v:N0}";
    }

    public static string Span(double hours)
    {
        if (double.IsInfinity(hours) || double.IsNaN(hours)) return "";
        var t = TimeSpan.FromHours(hours);
        return t.TotalDays >= 1 ? $"{(int)t.TotalDays} d {t.Hours} h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : t.TotalMinutes >= 1 ? $"{t.Minutes} min" : "< 1 min";
    }

    static Texture2D? ItemIcon(Game? game, string id)
    {
        if (game == null) return null;
        try { if (game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(id, out Item? i)) return Kit.Icon(i?.Icon, 18); } catch { }
        return null;
    }

    static Texture2D? SkillIcon(Game? game, string id) =>
        game != null && game.Entities.TryGetObjectById(id, out GameEntity? e) && e != null ? Kit.Icon(e.Icon, 18) : null;

    // ---- this session ----

    void Refresh()
    {
        Session s = _t.Session;
        Game? game = KitGame.Current;
        _rareOnly.SetPressedNoSignal(_t.Options.RareOnly);
        _panelOn.SetPressedNoSignal(_t.Options.Panel);
        if (s.Character.Length == 0) { _head.Text = "Load a character to start a session."; return; }

        _head.Text = $"{s.Character}: {Span(s.Hours)} of play since {s.StartedUtc.ToLocalTime():MMM d HH:mm}";
        _money.Text = MoneyText(s, s.Hours);

        if (_tab == 0) FillSkills(s, game);
        if (_tab == 0) FillItems(s, game);
        if (_tab == 1) FillDrops(s, game);
        if (_tab == LuckTab) FillLuck(s, game);
        _away.Text = s.LastAway == null ? "" : "Last time away: " + AwayText(s, s.LastAway);
    }

    static string MoneyText(Session s, double hours)
    {
        var parts = s.CurrencyGained.Keys.Union(s.CurrencySpent.Keys).Select(id =>
        {
            long g = s.CurrencyGained.TryGetValue(id, out long a) ? a : 0, sp = s.CurrencySpent.TryGetValue(id, out long b) ? b : 0;
            return $"{s.NameOf(id)}: +{Num(g)} ({Num(g / hours)} per hour)" + (sp > 0 ? $", spent {Num(sp)}" : "");
        }).ToList();
        long worth = s.GainedValue;
        if (worth > 0) parts.Add($"Items gained are worth {Num(worth)} GP at sell price ({Num(worth / hours)} per hour)");
        return parts.Count == 0 ? "Nothing gained yet." : string.Join(".  ", parts) + ".";
    }

    void FillSkills(Session s, Game? game)
    {
        var list = s.Skills.Where(kv => kv.Value.Xp > 0 || kv.Value.Actions > 0).OrderByDescending(kv => kv.Value.Xp).ToList();
        TreeItem[] rows = Kit.Rows(_skills, Math.Max(1, list.Count));
        for (int i = 0; i < list.Count; i++)
        {
            var (id, line) = list[i];
            TreeItem r = rows[i];
            r.SetText(0, line.Name.Length > 0 ? line.Name : s.NameOf(id));
            r.SetIcon(0, SkillIcon(game, id));
            r.SetText(1, line.Xp > 0 ? Num(line.Xp) : "");
            double rate = _t.RecentXpPerHour(id);
            r.SetText(2, line.Xp <= 0 ? "" : rate > 0 ? Num(rate) : "idle");
            if (line.Xp > 0 && rate <= 0) r.SetCustomColor(2, Kit.Dim);
            r.SetTooltipText(2, line.Xp > 0 ? $"Last 10 minutes. Whole session: {Num(line.Xp / s.Hours)} per hour." : "");
            r.SetText(3, line.Level == 0 ? "" : line.Level > line.StartLevel ? $"{line.StartLevel} → {line.Level}" : line.Level.ToString());
            if (line.Level > line.StartLevel) r.SetCustomColor(3, Kit.Good);
            double? h = _t.HoursToLevel(game, id);
            r.SetText(4, h == null ? "" : Span(h.Value));
            r.SetText(5, line.Actions > 0 ? Num(line.Actions) : "");
            r.SetCustomColor(0, Kit.Text);
        }
        if (list.Count == 0)
        {
            TreeItem r = rows[0];
            r.SetText(0, "Nothing yet. Rates fill in as you train.");
            for (int c = 1; c < _skills.Columns; c++) r.SetText(c, "");
            r.SetCustomColor(0, Kit.Dim);
        }
        Kit.FitRows(_skills, 90, 300);
    }

    void FillItems(Session s, Game? game)
    {
        long Net(string id) => (s.Gained.TryGetValue(id, out long g) ? g : 0) - (s.Used.TryGetValue(id, out long u) ? u : 0);
        var ids = s.Gained.Keys.Union(s.Used.Keys).Where(id => Net(id) != 0).OrderByDescending(id => Math.Abs(s.ValueOf(id, Math.Abs(Net(id))))).ThenByDescending(id => Math.Abs(Net(id))).Take(200).ToList();
        TreeItem[] rows = Kit.Rows(_items, Math.Max(1, ids.Count));
        for (int i = 0; i < ids.Count; i++)
        {
            string id = ids[i];
            long g = s.Gained.TryGetValue(id, out long a) ? a : 0, u = s.Used.TryGetValue(id, out long b) ? b : 0, net = g - u;
            TreeItem r = rows[i];
            r.SetText(0, s.NameOf(id));
            r.SetIcon(0, ItemIcon(game, id));
            r.SetText(1, (net > 0 ? "+" : "-") + Num(Math.Abs(net)));
            r.SetTooltipText(1, $"Gained {g:N0}, used {u:N0}");
            r.SetText(2, (net > 0 ? "+" : "-") + Num(Math.Abs(net) / s.Hours));
            long worth = s.ValueOf(id, Math.Abs(net));
            r.SetText(3, worth > 0 ? (net > 0 ? "" : "-") + Num(worth / s.Hours) + " GP" : "");
            Color c = net > 0 ? Kit.Text : Kit.Bad;
            for (int col = 1; col <= 3; col++) r.SetCustomColor(col, c);
        }
        if (ids.Count == 0)
        {
            TreeItem r = rows[0];
            for (int c = 0; c < _items.Columns; c++) { r.SetText(c, ""); r.SetIcon(c, null); }
            r.SetText(0, "Nothing yet. Items fill in as they come in or get used.");
            r.SetCustomColor(0, Kit.Dim);
        }
        Kit.FitRows(_items, 90, 330);
    }

    // The colors the game gives item names in its drop lists.
    static Color TierColor(string tier) => tier switch
    {
        "Rare" => Kit.Rare,
        "Very rare" => Kit.VeryRare,
        "Legendary" => Kit.Legendary,
        _ => Kit.Gold,
    };

    void FillDrops(Session s, Game? game)
    {
        var list = Enumerable.Reverse(s.Drops).Where(d => d.Rare || !_t.Options.RareOnly).ToList();
        TreeItem[] rows = Kit.Rows(_drops, Math.Max(1, list.Count));
        for (int i = 0; i < list.Count; i++)
        {
            DropEvent d = list[i];
            TreeItem r = rows[i];
            r.SetText(0, d.Time.ToString("MMM d HH:mm"));
            r.SetText(1, s.NameOf(d.Item));
            r.SetIcon(1, ItemIcon(game, d.Item));
            r.SetText(2, Num(d.Qty));
            r.SetText(3, d.Why);
            r.SetCustomColor(3, d.Rare ? Kit.Gold : Kit.Dim);
            if (d.Rare) r.SetCustomColor(1, TierColor(d.Tier));
        }
        if (list.Count == 0)
        {
            TreeItem r = rows[0];
            for (int c = 0; c < _drops.Columns; c++) r.SetText(c, "");
            r.SetText(1, "Nothing yet.");
            r.SetCustomColor(1, Kit.Dim);
        }
    }

    // ---- luck ----

    /// <summary>One line: rare drops so far against what the odds expect.</summary>
    public static string? LuckText(Session s)
    {
        var lines = s.Luck.Values.Where(l => l.Rolls > 0).ToList();
        if (lines.Count == 0) return null;
        double got = lines.Sum(l => l.Drops), expected = lines.Sum(l => l.Expected());
        if (expected < 0.5) return $"{Num(Math.Round(got))} rare drops so far, {expected:0.##} expected: too few rolls to tell yet.";
        double r = got / expected;
        string word = r >= 1.25 ? "luckier than average" : r <= 0.8 ? "unluckier than average" : "about average";
        return $"{Num(Math.Round(got))} rare drops against {expected:0.#} expected: {word} ({r:0.##}×).";
    }

    static string Chance(double p) =>
        p >= 0.01 ? $"{p * 100:0.##}%" : $"{p * 100:0.###}% (1 in {Math.Round(1 / p):N0})";

    void FillLuck(Session s, Game? game)
    {
        _luckHead.Text = LuckText(s) ?? "No rare drops rolled yet this session.";
        var list = s.Luck.Values.Where(l => l.Rolls > 0)
            .OrderByDescending(l => l.Drops > 0).ThenByDescending(l => l.Expected()).ToList();
        TreeItem[] rows = Kit.Rows(_luck, Math.Max(1, list.Count));
        for (int i = 0; i < list.Count; i++)
        {
            LuckLine l = list[i];
            TreeItem r = rows[i];
            double expected = l.Expected();
            r.SetText(0, l.Name);
            r.SetIcon(0, ItemIcon(game, l.Item));
            r.SetCustomColor(0, TierColor(Tracker.Tier(l.P)));
            r.SetText(1, l.Source);
            r.SetText(2, Chance(l.P));
            double got = Math.Round(l.Drops, 1);
            r.SetText(3, Math.Abs(got - Math.Round(got)) < 0.05 ? $"{got:N0}" : $"~{got:0.#}");
            r.SetCustomColor(3, expected >= 0.5 && l.Drops >= expected * 1.25 ? Kit.Good : expected >= 1 && l.Drops <= expected * 0.8 ? Kit.Bad : Kit.Text);
            r.SetText(4, expected < 10 ? $"{expected:0.##}" : $"{expected:N0}");
            // How many times its odds the dry streak has run: 3 means three times as long as one usually takes.
            double dry = l.Since * l.P;
            string since = l.Drops <= 0 ? $"none in {Num(l.Since)} {l.Unit}" : $"{Num(l.Since)} {l.Unit}";
            if (dry >= 1) since += $", {dry:0.#}× its odds";
            r.SetText(5, since);
            r.SetCustomColor(5, dry >= 3 ? Kit.Bad : dry >= 1 ? Kit.Text : Kit.Dim);
        }
        if (list.Count == 0)
        {
            TreeItem r = rows[0];
            for (int c = 0; c < _luck.Columns; c++) { r.SetText(c, ""); r.SetIcon(c, null); }
            r.SetText(0, "Nothing yet. Thieving, fishing, combat, opening nests and chests all roll rare drops.");
            r.SetCustomColor(0, Kit.Dim);
        }
        Kit.FitRows(_luck, 90, 380);
    }

    static string AwayText(Session s, Away a)
    {
        var parts = new List<string>();
        parts.AddRange(a.Xp.OrderByDescending(kv => kv.Value).Select(kv => $"+{Num(kv.Value)} {s.NameOf(kv.Key)} XP"));
        parts.AddRange(a.Currency.Where(kv => kv.Value > 0).Select(kv => $"+{Num(kv.Value)} {s.NameOf(kv.Key)}"));
        parts.AddRange(a.Items.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"+{Num(kv.Value)} {s.NameOf(kv.Key)}"));
        int more = a.Items.Count(kv => kv.Value > 0) - 12;
        return $"(caught up {a.EndedUtc.ToLocalTime():MMM d HH:mm}) " + string.Join(", ", parts) + (more > 0 ? $", and {more} more items" : "") + ".";
    }

    // ---- past sessions ----

    void RefreshPast()
    {
        _past = _t.Past();
        _pastList.Clear();
        TreeItem root = _pastList.CreateItem();
        var withIndex = _past.Select((p, i) => (p, i)).ToList();
        foreach (var day in withIndex.GroupBy(x => x.p.StartedUtc.ToLocalTime().Date))
        {
            double dayXp = day.Sum(x => x.p.Skills.Values.Sum(l => l.Xp));
            double dayHours = day.Sum(x => x.p.Hours);
            TreeItem d = Kit.Day(_pastList, root, day.Key, $"{Span(dayHours)}, +{Num(dayXp)} XP", _pastOpen, col: 1);
            foreach (var (p, i) in day)
            {
                TreeItem r = _pastList.CreateItem(d);
                r.SetMetadata(0, i);
                r.SetText(0, p.StartedUtc.ToLocalTime().ToString("HH:mm"));
                r.SetCustomColor(0, Kit.Dim);
                r.SetText(1, $"{Span(p.Hours)}, +{Num(p.Skills.Values.Sum(x => x.Xp))} XP");
                if (_pastShown != null ? p.StartedUtc == _pastShown.StartedUtc : i == 0) r.Select(0);
            }
        }
        if (_past.Count == 0)
        {
            _pastText.Text = "No past sessions yet. One is kept each time you close the game or start a new session.";
            return;
        }
        // The newest (or the one you had open) shows straight away.
        int show = _pastShown == null ? 0 : Math.Max(0, _past.FindIndex(p => p.StartedUtc == _pastShown.StartedUtc));
        ShowPast(show);
    }

    void ShowPast(int i)
    {
        if (i < 0 || i >= _past.Count) return;
        Session p = _past[i];
        _pastShown = p;
        var lines = new List<string>
        {
            $"{p.StartedUtc.ToLocalTime():dddd MMM d, HH:mm} to {p.LastUtc.ToLocalTime():HH:mm}: {Span(p.Hours)} of play.",
            "",
        };
        foreach (var (id, l) in p.Skills.Where(kv => kv.Value.Xp > 0).OrderByDescending(kv => kv.Value.Xp))
            lines.Add($"{l.Name}: +{Num(l.Xp)} XP ({Num(l.Xp / p.Hours)} per hour)" + (l.Level > l.StartLevel ? $", level {l.StartLevel} → {l.Level}" : ""));
        lines.Add("");
        lines.Add(MoneyText(p, p.Hours));
        var top = p.Gained.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{p.NameOf(kv.Key)} +{Num(kv.Value)}").ToList();
        if (top.Count > 0) { lines.Add(""); lines.Add("Most gained: " + string.Join(", ", top) + "."); }
        var rare = p.Drops.Where(d => d.Rare).Select(d => p.NameOf(d.Item)).Distinct().ToList();
        if (rare.Count > 0) lines.Add("Rare drops: " + string.Join(", ", rare) + ".");
        if (LuckText(p) is string luckText) lines.Add("Luck: " + luckText);
        if (p.Ended.Length > 0) lines.Add($"Ended by {p.Ended}: the save went back to then, so the next session starts from there.");
        if (p.LastAway != null) { lines.Add(""); lines.Add("Time away caught up during this session: " + AwayText(p, p.LastAway)); }
        _pastText.Text = string.Join("\n", lines);
        _pastText.AddThemeColorOverride("font_color", Kit.Text);
    }
}
