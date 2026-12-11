using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using Godot;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Beacon;

/// <summary>Short notes at the top of the screen (each fades after a few seconds; click to dismiss), sounds and taskbar flashes.</summary>
sealed class Toasts
{
    readonly VBoxContainer _box;
    public Sounds Sounds { get; }

    public Toasts(string modFolder)
    {
        var layer = new CanvasLayer { Layer = 56, Name = "BeaconToasts" };
        _box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _box.AddThemeConstantOverride("separation", 4);
        layer.AddChild(_box);
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(layer);
        Sounds = new Sounds(modFolder, layer);
    }

    public static string DefaultChime(Kind k, Sounds sounds)
    {
        if (k == Kind.LevelUp) return Sounds.SkillOwn;
        // Different game sounds for different alerts, so they can be told apart by ear.
        var game = sounds.All().Where(c => c.Id.StartsWith("res://")).ToList();
        var plain = game.Where(c => !c.Id.Contains("SkillLevelUps")).ToList();
        var pool = plain.Count >= 4 ? plain : game;
        return pool.Count == 0 ? Sounds.None : pool[((int)k - 1 + pool.Count) % pool.Count].Id;
    }

    public void Show(Alert a, Rule r, Options o, Game? game)
    {
        if (r.Show)
        {
            var card = new PanelContainer { Theme = Kit.Theme, ThemeTypeVariation = "Card", MouseFilter = Control.MouseFilterEnum.Stop };
            card.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
            card.TooltipText = "Click to dismiss";
            Color c = a.Kind is Kind.LevelUp or Kind.MasteryRank or Kind.Pet or Kind.NewItem ? Kit.Good : Kit.Gold;
            var label = Kit.Label(a.Text, c, 15);
            label.MouseFilter = Control.MouseFilterEnum.Ignore;
            card.AddChild(label);
            card.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) card.QueueFree(); };
            _box.AddChild(card);
            // Remove right away: QueueFree only takes effect next frame, so counting children after it would never drop.
            while (_box.GetChildCount() > 4)
            {
                Node old = _box.GetChild(0);
                _box.RemoveChild(old);
                old.QueueFree();
            }
            card.GetTree().CreateTimer(8).Timeout += () => { if (GodotObject.IsInstanceValid(card)) card.QueueFree(); };
            Callable.From(Place).CallDeferred();
        }
        try
        {
            string chime = r.Chime ?? DefaultChime(a.Kind, Sounds);
            AudioStream? skill = SkillSound(game, a.Skill);
            // A real level up with the skill's own sound: while the game is focused and not muted it plays that itself.
            int master = AudioServer.GetBusIndex("Master");
            bool gameHeard = DisplayServer.WindowIsFocused() && master >= 0 && !AudioServer.IsBusMute(master);
            if (!(chime == Sounds.SkillOwn && !a.Test && gameHeard)) Sounds.Play(chime, skill, o.Volume * r.Volume, o.EvenWhenMuted);
            if (r.Flash && !DisplayServer.WindowIsFocused()) DisplayServer.WindowRequestAttention();
        }
        catch { }
    }

    static AudioStream? SkillSound(Game? game, string id)
    {
        if (game == null) return null;
        var skills = game.LeveledEntities;
        var hit = id.Length > 0 ? skills.FirstOrDefault(e => e is GamesByMalcs.Melvor2.Entities.GameEntity g && g.Id == id) : null;
        return (hit ?? skills.FirstOrDefault())?.LevelUpNotificationSound;
    }

    // Top centre, under the game's top bar.
    void Place()
    {
        _box.ResetSize();
        Vector2 screen = _box.GetViewportRect().Size;
        _box.Position = new Vector2((screen.X - _box.Size.X) / 2, 96);
    }
}

/// <summary>
/// F8, in four sections picked on the left: Alerts (which alerts, and where each one shows), Sound (each alert's
/// sound and volume), Discord (the webhook) and Recent (what Beacon told you, by day).
/// </summary>
sealed class BeaconWindow
{
    readonly Watcher _w;
    readonly Toasts _toasts;
    readonly KitWindow _win;
    readonly Tree _recent;
    readonly Dictionary<string, bool> _recentOpen = new();
    readonly List<(Kind Kind, OptionButton Pick)> _picks = new();
    readonly List<CheckBox> _discordChecks = new();
    readonly Label _discordOff;
    readonly Button[] _nav = new Button[4];
    readonly VBoxContainer[] _pages = new VBoxContainer[4];
    static readonly string[] s_pages = { "Alerts", "Sound", "Discord", "Recent" };
    int _page;

    /// <summary>Alerts in groups, so the list reads in parts.</summary>
    static readonly (string Name, Kind[] Kinds)[] s_groups =
    {
        ("Skills and drops", new[] { Kind.LevelUp, Kind.MasteryRank, Kind.Pet, Kind.NewItem, Kind.RareDrop }),
        ("Combat and food", new[] { Kind.LowFood, Kind.NoFood }),
        ("Bank and shop", new[] { Kind.BankFull, Kind.ShopBought, Kind.ShopUnlocked }),
        ("Your character and the other mods", new[] { Kind.Idle, Kind.Farming, Kind.Queue }),
    };

    /// <summary>Short names for the rows; the long ones (Watcher.Names) are the tooltips and the test notes.</summary>
    static readonly Dictionary<Kind, string> s_short = new()
    {
        [Kind.LevelUp] = "A skill levels up",
        [Kind.MasteryRank] = "A Mastery Guild ranks up",
        [Kind.Pet] = "You find a pet",
        [Kind.NewItem] = "A new item enters your bank",
        [Kind.RareDrop] = "A rare drop comes in",
        [Kind.LowFood] = "Combat food is running low",
        [Kind.NoFood] = "Combat food runs out",
        [Kind.BankFull] = "The bank is nearly full",
        [Kind.ShopBought] = "Hold buys by your shop rules",
        [Kind.ShopUnlocked] = "A purchase with a rule unlocks",
        [Kind.Idle] = "Nothing is running",
        [Kind.Farming] = "Farming or ranching needs you",
        [Kind.Queue] = "Course finishes, skips or pauses",
    };

    const int NameWidth = 330;

    public BeaconWindow(Watcher w, Toasts toasts)
    {
        _w = w;
        _toasts = toasts;
        _win = new KitWindow("Beacon", "tells you when something needs you", new Vector2(980, 0));
        _win.SetPage("section0");   // each tab has its own size
        _win.SetHelp(Help.Text);

        var card = new PanelContainer { ThemeTypeVariation = "Card" };
        var split = new HBoxContainer();
        split.AddThemeConstantOverride("separation", 18);
        card.AddChild(split);
        _win.Body.AddChild(card);
        var nav = new VBoxContainer { CustomMinimumSize = new Vector2(150, 0) };
        split.AddChild(nav);
        var pages = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        split.AddChild(pages);
        for (int i = 0; i < s_pages.Length; i++)
        {
            int at = i;
            _nav[i] = Kit.Btn(s_pages[i], () => ShowPage(at));
            _nav[i].ThemeTypeVariation = "Tab";
            _nav[i].ToggleMode = true;
            _nav[i].Alignment = HorizontalAlignment.Left;
            _nav[i].SetPressedNoSignal(i == 0);
            nav.AddChild(_nav[i]);
            _pages[i] = new VBoxContainer { Visible = i == 0, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            _pages[i].AddThemeConstantOverride("separation", 8);
            pages.AddChild(_pages[i]);
        }

        // ---- alerts: where each one shows ----
        VBoxContainer alerts = _pages[0];
        _discordOff = Kit.Label("Discord is off until you add a webhook (Discord section).", Kit.Gold, 12);
        alerts.AddChild(_discordOff);
        Control? firstGrid = null, threshold = null;
        foreach (var (name, kinds) in s_groups)
        {
            alerts.AddChild(Kit.Label(name, Kit.Parchment, 15, "Heading"));
            var grid = new GridContainer { Columns = 6 };
            grid.AddThemeConstantOverride("h_separation", 14);
            if (firstGrid == null)
            {
                foreach (var (h, tip) in new[] { ("", ""), ("On screen", "A note at the top of the screen"), ("Taskbar", "Flash the game's taskbar button while you're in another window"),
                             ("Discord", "Post it to your Discord channel"), ("At", "When it fires"), ("", "") })
                {
                    var l = Kit.Label(h, Kit.Dim, 12);
                    l.TooltipText = tip;
                    l.MouseFilter = Control.MouseFilterEnum.Pass;
                    grid.AddChild(l);
                }
                firstGrid = grid;
            }
            foreach (Kind k in kinds)
            {
                Rule r = w.Options.Of(k);
                Kind kind = k;
                var label = Kit.Label(s_short[k], null, 13);
                label.CustomMinimumSize = new Vector2(NameWidth, 0);
                label.TooltipText = Watcher.Names[k];
                label.MouseFilter = Control.MouseFilterEnum.Pass;
                grid.AddChild(label);
                grid.AddChild(Cell(Check(r.Show, v => r.Show = v), 80));
                grid.AddChild(Cell(Check(r.Flash, v => r.Flash = v), 70));
                CheckBox dc = Check(r.Discord, v => r.Discord = v);
                _discordChecks.Add(dc);
                grid.AddChild(Cell(dc, 70));
                Control at = k switch
                {
                    Kind.LowFood => Spin(w.Options.LowFood, 1, 10000, "left", v => w.Options.LowFood = v),
                    Kind.BankFull => Spin(w.Options.BankSlots, 0, 100, "slots left", v => w.Options.BankSlots = v),
                    Kind.Idle => Spin(w.Options.IdleSeconds, 10, 3600, "s", v => w.Options.IdleSeconds = v),
                    _ => new Control(),
                };
                at.CustomMinimumSize = new Vector2(140, at.CustomMinimumSize.Y);
                if (k == Kind.LowFood) threshold = at;
                grid.AddChild(at);
                grid.AddChild(WithTip(Kit.Btn("Send a test", () => _w.Test(kind)), "Show, play, flash and post this alert as if it happened"));
            }
            alerts.AddChild(grid);
        }

        // ---- sound: each alert's sound and its share of the volume ----
        VBoxContainer sound = _pages[1];
        var vol = new HSlider { MinValue = 0, MaxValue = 100, Step = 1, Value = w.Options.Volume * 100, CustomMinimumSize = new Vector2(220, 0), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        var volText = Kit.Label($"{w.Options.Volume * 100:0}%", null, 13);
        vol.ValueChanged += v => { _w.Options.Volume = v / 100; volText.Text = $"{v:0}%"; _w.SaveOptions(); };
        vol.DragEnded += _ => Preview(Kind.Pet);
        var volRow = Kit.Row(Kit.Label("Beacon volume", null, 13), vol, volText);
        sound.AddChild(Kit.WithHint(volRow, "Beacon's own, apart from the game's sound settings. Each alert's slider below is a share of it."));
        sound.AddChild(Kit.WithHint(Kit.Check("Play alert sounds even while the game is muted in the background", w.Options.EvenWhenMuted, v => { _w.Options.EvenWhenMuted = v; _w.SaveOptions(); }),
            "Only Beacon's sounds; the game stays muted."));
        sound.AddChild(Kit.Label("Each alert", Kit.Parchment, 15, "Heading"));
        var sgrid = new GridContainer { Columns = 4 };
        sgrid.AddThemeConstantOverride("h_separation", 12);
        foreach (var (_, kinds) in s_groups)
            foreach (Kind k in kinds)
            {
                Rule r = w.Options.Of(k);
                Kind kind = k;
                var label = Kit.Label(s_short[k], null, 13);
                label.CustomMinimumSize = new Vector2(NameWidth - 60, 0);
                sgrid.AddChild(label);
                var pick = new OptionButton { CustomMinimumSize = new Vector2(250, 0), FitToLongestItem = false };
                pick.ItemSelected += i => { r.Chime = pick.GetItemMetadata((int)i).AsString(); _w.SaveOptions(); Preview(kind); };
                // Hovering a sound in the open list plays it.
                pick.GetPopup().IdFocused += id =>
                {
                    int i = pick.GetItemIndex((int)id);
                    if (i >= 0 && !pick.IsItemSeparator(i)) PlayId(kind, pick.GetItemMetadata(i).AsString());
                };
                _picks.Add((k, pick));
                sgrid.AddChild(pick);
                sgrid.AddChild(WithTip(Kit.Btn("Play", () => Preview(kind)), "Play this alert's sound at its volume"));
                var rv = new HSlider { MinValue = 0, MaxValue = 100, Step = 5, Value = r.Volume * 100, CustomMinimumSize = new Vector2(120, 0), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
                rv.TooltipText = $"{r.Volume * 100:0}% of the Beacon volume";
                rv.ValueChanged += v => { r.Volume = v / 100; rv.TooltipText = $"{v:0}% of the Beacon volume"; _w.SaveOptions(); };
                rv.DragEnded += _ => Preview(kind);
                sgrid.AddChild(rv);
            }
        sound.AddChild(sgrid);
        var find = Kit.Btn("Find new sounds", () => { _toasts.Sounds.Rescan(); FillPicks(); });
        sound.AddChild(Kit.WithHint(Kit.Row(find), "Add your own: put .ogg, .wav or .mp3 files in mods\\Beacon\\sounds, then press Find new sounds. Hover a sound in a list to hear it."));

        // ---- discord ----
        VBoxContainer discord = _pages[2];
        var hook = new LineEdit { Text = w.Options.Webhook, PlaceholderText = "Webhook URL (Server settings > Integrations > Webhooks > Copy URL)", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Secret = true };
        hook.TextChanged += t => { _w.Options.Webhook = t.Trim(); _w.SaveOptions(); RefreshDiscord(); };
        discord.AddChild(Kit.Row(hook, Kit.Btn("Send a test message", () => _w.Post("Test from Astrolabe Beacon"))));
        discord.AddChild(Kit.Hint("Alerts with Discord ticked (Alerts section) are posted to that channel. The URL is kept on this computer only, in mods\\Beacon\\options.json.", 700));

        // ---- recent ----
        VBoxContainer recent = _pages[3];
        _recent = new Tree { Columns = 2, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, CustomMinimumSize = new Vector2(0, 120) };
        _recent.SetColumnExpand(0, false);
        _recent.SetColumnCustomMinimumWidth(0, 90);
        Kit.FoldDays(_recent, _recentOpen);
        recent.AddChild(Kit.Hint("What Beacon told you lately, newest first. Each day folds: click it.", 700));
        recent.AddChild(_recent);

        _win.Opened += () => { FillPicks(); Refresh(); RefreshDiscord(); };
        _w.Raised += (_, _) => { if (_win.Visible) Refresh(); };
        _win.SetTour(
            new TourStep("What Beacon does", "Beacon tells you when the game needs you: a level up, a pet, food running low, the bank filling up, your character standing idle, Course finishing its queue, a rare drop."),
            new TourStep("Sections", "Four sections: [b]Alerts[/b] (which alerts and where they show), [b]Sound[/b], [b]Discord[/b] and [b]Recent[/b].", () => nav, () => ShowPage(0)),
            new TourStep("Each alert", "Tick [b]On screen[/b] for a note at the top, [b]Taskbar[/b] to flash the game's button while you're in another window, [b]Discord[/b] to post it. Hover an alert's name for exactly when it fires.", () => firstGrid, () => ShowPage(0)),
            new TourStep("Thresholds and tests", "[b]At[/b] sets when some alerts fire: how much food is left, how many bank slots, how long idle. [b]Send a test[/b] fires the alert so you can see and hear it.", () => threshold, () => ShowPage(0)),
            new TourStep("Sounds", "Beacon's own volume, then each alert's sound and its share of the volume. Hover a sound in a list to hear it; [b]Play[/b] plays the one picked.", () => sgrid, () => ShowPage(1)),
            new TourStep("Discord", "Paste a channel webhook URL to get alerts on your phone. It stays on this computer.", () => hook, () => ShowPage(2)),
            new TourStep("Recent alerts", "What Beacon told you lately, by day.", () => _recent, () => ShowPage(3)));
    }

    void ShowPage(int at)
    {
        _page = at;
        _win.SetPage("section" + at);
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == at;
            _nav[i].SetPressedNoSignal(i == at);
        }
        if (at == 3) Refresh();
    }

    static Control Cell(Control c, int width)
    {
        var box = new CenterContainer { CustomMinimumSize = new Vector2(width, 0) };
        box.AddChild(c);
        return box;
    }

    CheckBox Check(bool on, Action<bool> set)
    {
        var c = new CheckBox { ButtonPressed = on, FocusMode = Control.FocusModeEnum.None };
        c.Toggled += v => { set(v); _w.SaveOptions(); };
        return c;
    }

    SpinBox Spin(int value, int min, int max, string suffix, Action<int> set)
    {
        var s = Kit.Spin(new SpinBox { MinValue = min, MaxValue = max, Value = value, Suffix = suffix, CustomMinimumSize = new Vector2(140, 0) });
        s.ValueChanged += v => { set((int)v); _w.SaveOptions(); };
        return s;
    }

    static T WithTip<T>(T c, string tip) where T : Control { c.TooltipText = tip; return c; }

    /// <summary>Discord ticks only mean something with a webhook: dim them until there is one.</summary>
    void RefreshDiscord()
    {
        bool on = _w.Options.Webhook.Length > 0;
        _discordOff.Visible = !on;
        foreach (CheckBox c in _discordChecks)
        {
            c.Disabled = !on;
            c.TooltipText = on ? "Post this alert to your Discord channel" : "Add a webhook in the Discord section first";
        }
    }

    void Preview(Kind k)
    {
        Rule r = _w.Options.Of(k);
        PlayId(k, r.Chime ?? Toasts.DefaultChime(k, _toasts.Sounds));
    }

    void PlayId(Kind k, string id)
    {
        Game? game = KitGame.Current;
        AudioStream? skill = game?.LeveledEntities.FirstOrDefault()?.LevelUpNotificationSound;
        _toasts.Sounds.Play(id, skill, _w.Options.Volume * _w.Options.Of(k).Volume, false);
    }

    void FillPicks()
    {
        var all = _toasts.Sounds.All();
        foreach (var (k, pick) in _picks)
        {
            Rule r = _w.Options.Of(k);
            string current = r.Chime ?? Toasts.DefaultChime(k, _toasts.Sounds);
            pick.Clear();
            void Add(string text, string id) { pick.AddItem(text); pick.SetItemMetadata(pick.ItemCount - 1, id); if (id == current) pick.Select(pick.ItemCount - 1); }
            Add("No sound", Sounds.None);
            if (k == Kind.LevelUp) Add("The skill's own level-up sound", Sounds.SkillOwn);
            string group = "";
            foreach (Sounds.Choice c in all)
            {
                if (c.Group != group) { group = c.Group; pick.AddSeparator(group); }
                Add(c.Name, c.Id);
            }
            pick.TooltipText = _toasts.Sounds.NameOf(current);
        }
    }

    void Refresh()
    {
        _recent.Clear();
        TreeItem root = _recent.CreateItem();
        foreach (var day in _w.Recent.GroupBy(a => a.Time.Date))
        {
            TreeItem d = Kit.Day(_recent, root, day.Key, $"{day.Count()} alert{(day.Count() == 1 ? "" : "s")}", _recentOpen, col: 1);
            foreach (Alert a in day)
            {
                TreeItem t = _recent.CreateItem(d);
                t.SetText(0, a.Time.ToString("HH:mm"));
                t.SetCustomColor(0, Kit.Dim);
                t.SetText(1, a.Text);
                t.SetTooltipText(1, a.Text);
            }
        }
        if (_w.Recent.Count == 0)
        {
            TreeItem t = _recent.CreateItem(root);
            t.SetText(1, "Nothing yet. Alerts show up here as they happen; Send a test (Alerts section) adds one.");
            t.SetCustomColor(1, Kit.Dim);
        }
        Kit.FitRows(_recent, 120, 460);
    }

    public void Toggle() => _win.Toggle();
    public void SetKeyLabel(string key) => _win.CloseText = key.Length > 0 ? $"Close ({key})" : "Close";
}
