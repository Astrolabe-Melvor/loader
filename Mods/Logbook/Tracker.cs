using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.ItemOpening;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.EventBus;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Logbook;

public sealed class SkillLine
{
    public string Name { get; set; } = "";
    public double Xp { get; set; }
    public int StartLevel { get; set; }
    public int Level { get; set; }
    public long Actions { get; set; }
}

public sealed class DropEvent
{
    public DateTime Time { get; set; }
    public string Item { get; set; } = "";
    public long Qty { get; set; }
    public string Why { get; set; } = "";   // "first this session", "very rare: about 1 in 230 kills" or "legendary: 0.17% from Eagle Nest"
    public bool Rare { get; set; }
    /// <summary>The game's word for how rare: "Rare", "Very rare" or "Legendary" (empty in sessions from before 0.4.3).</summary>
    public string Tier { get; set; } = "";
}

/// <summary>
/// One rare drop from one source this session: how often it was rolled (actions, kills or containers opened), how
/// often it came, and how many rolls since it last came. Expected is rolls times the game's base chance.
/// </summary>
public sealed class LuckLine
{
    public string Source { get; set; } = "";   // "Eagle Nest", "Golbin Ambusher", "Craftsman"
    public string Item { get; set; } = "";
    public string Name { get; set; } = "";
    public double P { get; set; }
    public string Unit { get; set; } = "";     // "actions", "kills" or "opened"
    public long Rolls { get; set; }
    public double Drops { get; set; }
    /// <summary>Rolls since it last came, or since the session started when it hasn't.</summary>
    public long Since { get; set; }
    public double Expected() => Rolls * P;
}

/// <summary>What changed while the game caught up on time you were away.</summary>
public sealed class Away
{
    public DateTime EndedUtc { get; set; }
    public Dictionary<string, double> Xp { get; set; } = new();
    public Dictionary<string, long> Items { get; set; } = new();
    public Dictionary<string, long> Currency { get; set; } = new();
    public bool IsEmpty => Xp.Count == 0 && Items.Count == 0 && Currency.Count == 0;
}

public sealed class Session
{
    public string Character { get; set; } = "";
    /// <summary>Why it ended early, when not by closing the game or Start a new session ("a restore to Nov 30 19:56").</summary>
    public string Ended { get; set; } = "";
    public DateTime StartedUtc { get; set; }
    public DateTime LastUtc { get; set; }
    /// <summary>Seconds of play counted (time the game was open; catching up offline time is not counted).</summary>
    public double Seconds { get; set; }
    public Dictionary<string, SkillLine> Skills { get; set; } = new();
    public Dictionary<string, long> Gained { get; set; } = new();
    public Dictionary<string, long> Used { get; set; } = new();
    public Dictionary<string, long> CurrencyGained { get; set; } = new();
    public Dictionary<string, long> CurrencySpent { get; set; } = new();
    /// <summary>How many separate times an item came in (for spotting rare drops).</summary>
    public Dictionary<string, int> Times { get; set; } = new();
    /// <summary>Display names for every id above, so past sessions read well without the game data.</summary>
    public Dictionary<string, string> Names { get; set; } = new();
    /// <summary>Sell price of one of each item (in Gold Pieces), for "worth per hour".</summary>
    public Dictionary<string, long> Values { get; set; } = new();
    public List<DropEvent> Drops { get; set; } = new();
    /// <summary>"source|item" to its luck line: drops of 2.5% a roll or less.</summary>
    public Dictionary<string, LuckLine> Luck { get; set; } = new();
    public Away? LastAway { get; set; }
    /// <summary>XP, bank and currencies at the last save: compared after the next load to show what happened while away.</summary>
    public Snapshot? Snap { get; set; }

    public long ValueOf(string id, long qty) => Values.TryGetValue(id, out long v) ? v * qty : 0;
    public long GainedValue => Gained.Sum(kv => ValueOf(kv.Key, kv.Value));

    public double Hours => Math.Max(Seconds, 1) / 3600.0;
    public string NameOf(string id) => Names.TryGetValue(id, out string? n) ? n : id[(id.LastIndexOf(':') + 1)..];
}

public sealed class Snapshot
{
    public Dictionary<string, double> Xp { get; set; } = new();
    public Dictionary<string, int> Levels { get; set; } = new();
    public Dictionary<string, long> Items { get; set; } = new();
    public Dictionary<string, long> Currency { get; set; } = new();
}

public sealed class Options
{
    public bool Panel { get; set; } = true;
    public float PanelX { get; set; } = -1;
    public float PanelY { get; set; } = -1;
    public bool PanelMin { get; set; }
    public bool RareOnly { get; set; } = true;   // a new session lists every item as "first", so rare only reads better
}

/// <summary>
/// Watches XP, the bank and currencies once a second and adds up what changed. Time spent catching up while you were
/// away is kept apart (as <see cref="Session.LastAway"/>) so it does not inflate the live per-hour rates.
/// </summary>
public sealed class Tracker
{
    // Rare: the game's own odds for what you were doing are 1 in 200 or rarer, or it came from a table the game calls
    // rare (a thieving target's rare loot). Items the game gives no odds for are never called rare.
    public const int RareOneIn = 200;
    // From opening a chest or a nest: what the game itself colors in that item's drop list, 2.5% a roll or less.
    public const double RareOpened = 0.025;

    /// <summary>The game's own rarity tiers for a chance per roll, the ones its drop lists color by.</summary>
    public static string Tier(double p) => p > 0.1 ? "Common" : p > 0.025 ? "Uncommon" : p > 0.01 ? "Rare" : p > 0.002 ? "Very rare" : "Legendary";
    const int MaxDrops = 400;
    const int KeepSessions = 60;

    readonly string _folder;
    readonly Action<string> _log;
    readonly Dictionary<string, Queue<(double T, double Xp)>> _recent = new();
    static readonly object s_lock = new();
    static readonly Dictionary<string, long> s_actions = new();
    // "entity|item" for items an action (not farming, ranching, the mill, opening, shop...) put in the bank since the last look.
    static readonly HashSet<string> s_fromAction = new();
    HashSet<string> _fromAction = new();
    // Items that came out of opening something since the last look: the best (lowest) chance and what was opened.
    static readonly Dictionary<string, (double P, string Box, long Qty)> s_opened = new();
    Dictionary<string, (double P, string Box, long Qty)> _opened = new();
    // Luck: drops the game colors rare or rarer (2.5% a roll or less), and a thieving target's rare loot.
    public const double LuckAt = 0.025;
    sealed class LuckDelta { public LuckLine Meta = new(); public long Rolls, After; public double Drops; public bool Hit; }
    static readonly Dictionary<string, LuckDelta> s_luck = new();
    Snapshot? _snap;
    Game? _hooked;
    volatile bool _offline;
    bool _fromDisk;   // _snap came from the last save, before the game was closed
    double _next, _lastNow, _nextSave, _nextSample, _nextHistory;

    public Session Session { get; private set; } = new();
    public Options Options { get; private set; } = new();
    public event Action? Changed;
    public string CurrentEntity { get; private set; } = "";
    /// <summary>What the current action is on (thieving target, monster, fishing spot...), for the game's drop odds.</summary>
    object? _currentWhat;

    public Tracker(string folder, Action<string> log)
    {
        _folder = folder;
        _log = log;
        Options = ReadJson<Options>(Path.Combine(folder, "options.json")) ?? new Options();
    }

    // ---- snapshots ----


    Snapshot Take(Game game)
    {
        var s = new Snapshot();
        foreach (GameEntity e in game.LeveledEntities.OfType<GameEntity>())
        {
            ExperienceComponent? x = e.Components.Values.OfType<ExperienceComponent>().FirstOrDefault();
            if (x == null) continue;
            s.Xp[e.Id] = x.Xp;
            s.Levels[e.Id] = x.Level;
            Session.Names.TryAdd(e.Id, e.DisplayName.ToString());
        }
        ActionComponent? any = game.ActionManager.ActiveActions.FirstOrDefault()
            ?? game.Entities.GetAllObjects().SelectMany(e => e.Components.Values).OfType<ActionComponent>().FirstOrDefault();
        if (any != null)
        {
            foreach (var st in any.Inventory.Stacks)
            {
                if (st.Quantity <= 0 || s.Items.ContainsKey(st.Item.Id)) continue;
                s.Items[st.Item.Id] = any.Inventory.GetQuantity(st.Item);
                Session.Names.TryAdd(st.Item.Id, st.Item.DisplayName.ToString());
                if (st.Item.SellsFor != null) Session.Values[st.Item.Id] = st.Item.SellsFor.Quantity;
            }
            foreach (var (cur, stack) in any.Wallet.Stacks)
            {
                s.Currency[cur.Id] = stack.Quantity;
                Session.Names.TryAdd(cur.Id, cur.DisplayName.ToString());
            }
        }
        return s;
    }

    // ---- every frame ----

    public void Tick(Game? game, double now)
    {
        if (game == null) { _snap = null; return; }
        if (game.CharacterName != Session.Character) Begin(game);
        Hook(game);

        if (GameAccess.IsComputingOffline) { _offline = true; return; }
        if (_offline)
        {
            // The game just caught up on time away: whatever changed since the last look happened offline.
            _offline = false;
            CatchUp(game, now);
            return;
        }
        if (_fromDisk) { CatchUp(game, now); return; }

        if (now < _next) return;
        _next = now + 1;
        ActionComponent? acting = game.ActionManager.ActiveActions.FirstOrDefault();
        CurrentEntity = acting?.Entity.Id ?? "";
        // In a dungeon the game describes the dungeon, not the monster in front of you: no per-kill odds there.
        _currentWhat = acting is CombatActionComponent && acting.CurrentDescription is not Enemy ? null : acting?.CurrentDescription;

        Snapshot cur = Take(game);
        if (_snap == null) { _snap = cur; _lastNow = now; return; }
        // Only time the game was really running counts (a stall or a breakpoint does not).
        Session.Seconds += Math.Clamp(now - _lastNow, 0, 5);
        _lastNow = now;
        Session.LastUtc = DateTime.UtcNow;

        foreach (var (id, x) in cur.Xp)
        {
            int level = cur.Levels.TryGetValue(id, out int lv) ? lv : 0;
            SkillLine line = Line(id, level);
            line.Level = level;
            if (_snap.Xp.TryGetValue(id, out double before) && x > before) line.Xp += x - before;
        }
        lock (s_lock)
        {
            _fromAction = new HashSet<string>(s_fromAction); s_fromAction.Clear();
            _opened = new Dictionary<string, (double, string, long)>(s_opened); s_opened.Clear();
            foreach (var (key, d) in s_luck)
            {
                if (!Session.Luck.TryGetValue(key, out LuckLine? l)) Session.Luck[key] = l = d.Meta;
                else { l.P = d.Meta.P; l.Source = d.Meta.Source; l.Name = d.Meta.Name; }
                l.Rolls += d.Rolls;
                l.Drops += d.Drops;
                l.Since = d.Hit ? d.After : l.Since + d.Rolls;
            }
            s_luck.Clear();
        }
        foreach (var (id, q) in cur.Items)
        {
            long d = q - (_snap.Items.TryGetValue(id, out long b) ? b : 0);
            if (d > 0) Gained(id, d);
            else if (d < 0) Add(Session.Used, id, -d);
        }
        foreach (var (id, b) in _snap.Items)
            if (!cur.Items.ContainsKey(id) && b > 0) Add(Session.Used, id, b);   // the whole stack went
        foreach (var (id, q) in cur.Currency)
        {
            long d = q - (_snap.Currency.TryGetValue(id, out long b) ? b : 0);
            if (d > 0) Add(Session.CurrencyGained, id, d);
            else if (d < 0) Add(Session.CurrencySpent, id, -d);
        }
        lock (s_lock)
        {
            foreach (var (id, n) in s_actions)
            {
                if (!Session.Names.ContainsKey(id) && game.Entities.TryGetObjectById(id, out GameEntity? ent) && ent != null)
                    Session.Names[id] = ent.DisplayName.ToString();
                Line(id, 0).Actions += n;
            }
            s_actions.Clear();
        }
        _snap = cur;
        if (now >= _nextHistory) { _nextHistory = now + HistoryMinutes * 60; History(cur); }

        if (now >= _nextSample)
        {
            _nextSample = now + 15;
            foreach (var (id, line) in Session.Skills)
            {
                if (!_recent.TryGetValue(id, out var q)) _recent[id] = q = new();
                q.Enqueue((now, line.Xp));
                while (q.Count > 41) q.Dequeue();   // 10 minutes of samples
            }
        }
        if (now >= _nextSave) { _nextSave = now + 30; Save(); }
        Changed?.Invoke();
    }

    /// <summary>Whatever changed since the last look happened while away (offline catch-up, or the game was closed).</summary>
    void CatchUp(Game game, double now)
    {
        _fromDisk = false;
        Snapshot after = Take(game);
        if (_snap != null)
        {
            var away = new Away { EndedUtc = DateTime.UtcNow };
            foreach (var (id, x) in after.Xp)
                if (_snap.Xp.TryGetValue(id, out double b) && x > b) away.Xp[id] = x - b;
            foreach (var (id, q) in after.Items)
            {
                long d = q - (_snap.Items.TryGetValue(id, out long b) ? b : 0);
                if (d != 0) away.Items[id] = d;
            }
            foreach (var (id, q) in after.Currency)
            {
                long d = q - (_snap.Currency.TryGetValue(id, out long b) ? b : 0);
                if (d != 0) away.Currency[id] = d;
            }
            if (!away.IsEmpty) Session.LastAway = away;
        }
        _snap = after;
        _lastNow = now;
        _nextHistory = 0;   // record where the time away left things
        Save();
        Changed?.Invoke();
    }

    SkillLine Line(string id, int level)
    {
        if (!Session.Skills.TryGetValue(id, out SkillLine? line))
            Session.Skills[id] = line = new SkillLine { Name = Session.NameOf(id), StartLevel = level, Level = level };
        return line;
    }

    static void Add(Dictionary<string, long> d, string id, long n) => d[id] = (d.TryGetValue(id, out long v) ? v : 0) + n;

    void Gained(string id, long qty)
    {
        bool first = !Session.Gained.ContainsKey(id);
        Add(Session.Gained, id, qty);
        Session.Times[id] = (Session.Times.TryGetValue(id, out int t) ? t : 0) + 1;
        // Rare from what the current action itself gave, by the game's own odds for that action, or from opening a chest
        // or a nest, by its drop list. A farm harvest, the mill, ranching or a shop purchase is never rare.
        string tier = "", odds = "";
        long shown = qty;
        if (_opened.TryGetValue(id, out var box) && box.P <= RareOpened)
        {
            tier = Tier(box.P);
            odds = $"{box.P * 100:0.00}% from {box.Box}";
            shown = Math.Min(qty, box.Qty);
        }
        else if (_currentWhat != null && _fromAction.Contains(CurrentEntity + "|" + id)
                 && Odds.Of(_currentWhat).TryGetValue(id, out Odds.Odd odd) && (odd.P <= 1.0 / RareOneIn || odd.RareTable))
        {
            tier = Tier(odd.P);
            if (tier is "Common" or "Uncommon") tier = "Rare";   // a rare table the game rolls often
            string per = Session.NameOf(CurrentEntity) == "Combat" ? "kills" : "actions";
            odds = $"about 1 in {Math.Max(1, Math.Round(1 / odd.P)):N0} {per}";
        }
        bool rare = tier.Length > 0;
        if (!rare && !first) return;
        Session.Drops.Add(new DropEvent
        {
            Time = DateTime.Now, Item = id, Qty = shown, Rare = rare, Tier = tier,
            Why = rare ? $"{tier.ToLowerInvariant()}: {odds}" : "first this session",
        });
        if (Session.Drops.Count > MaxDrops) Session.Drops.RemoveRange(0, Session.Drops.Count - MaxDrops);
        // Beacon can alert on these; once per item per session so a lucky streak doesn't spam.
        if (rare && s_rareSent.Add(Session.Character + "|" + id))
            Messages.Publish("logbook.rare", $"{tier} drop: {Session.NameOf(id)} x{shown:N0} ({odds})");
    }

    static readonly HashSet<string> s_rareSent = new();

    // ---- luck (called under s_lock, on the game's thread) ----

    static LuckDelta Delta(string source, string sourceName, string item, string name, double p, string unit)
    {
        string key = source + "|" + item;
        if (!s_luck.TryGetValue(key, out LuckDelta? d)) s_luck[key] = d = new LuckDelta();
        d.Meta = new LuckLine { Source = sourceName, Item = item, Name = name, P = p, Unit = unit };
        return d;
    }

    static void Rolled(LuckDelta d, long n) { d.Rolls += n; d.After += n; }
    static void Came(LuckDelta d, double drops) { d.Drops += drops; d.Hit = true; d.After = 0; }
    static bool Counts(Odds.Odd o) => o.P <= LuckAt || o.RareTable;

    static string KeyOf(object what) => what is GamesByMalcs.Melvor2.Data.INamespacedObject n ? n.Id : what.GetType().Name + ":" + NameOf(what);

    /// <summary>A game object's display name (a thieving target, a monster).</summary>
    static string NameOf(object what)
    {
        object? v = null;
        try { v = what is GamesByMalcs.Melvor2.Data.INamedObject n ? n.DisplayName : what.GetType().GetProperty("DisplayName")?.GetValue(what); }
        catch { }
        return v switch
        {
            GamesByMalcs.Melvor2.Localization.PluralString ps => ps.Singular,
            GamesByMalcs.Melvor2.Localization.ILocalizedString l => l.Text,
            null => what.GetType().Name,
            _ => v.ToString() ?? "",
        };
    }

    /// <summary>One roll of every rare drop <paramref name="what"/> has (one action or kill).</summary>
    static void RollAll(object? what, string unit)
    {
        if (what == null) return;
        string key = KeyOf(what), name = NameOf(what);
        foreach (var (id, o) in Odds.Of(what))
            if (Counts(o)) Rolled(Delta(key, name, id, Odds.NameOf(id), o.P, unit), 1);
    }

    static void CameFrom(object? what, Item item, string unit)
    {
        if (what == null || !Odds.Of(what).TryGetValue(item.Id, out Odds.Odd o) || !Counts(o)) return;
        Came(Delta(KeyOf(what), NameOf(what), item.Id, item.DisplayName.Singular, o.P, unit), 1);
    }

    void Hook(Game game)
    {
        if (_hooked == game) return;
        _hooked = game;
        try
        {
            var bus = typeof(Game).GetProperty("EventBus", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(game) as GameEventBus;
            bus?.ActionPerformed.Subscribe((sender, e) =>
            {
                // Also raised on the offline thread; those are not part of the live session.
                if (e.IsSubAction || sender is not ActionComponent c || _offline || c.Entity is CombatEntity) return;
                lock (s_lock)
                {
                    s_actions[c.Entity.Id] = (s_actions.TryGetValue(c.Entity.Id, out long n) ? n : 0) + 1;
                    // A failed pickpocket rolls no loot.
                    if (e is not GamesByMalcs.Melvor2.Entities.Thieving.ThievingActionPerformedEventArgs { WasSuccessful: false }) RollAll(c.CurrentDescription, "actions");
                }
            });
            // Which items each action puts in the bank (passive skills, opening and the shop use other inventories).
            foreach (IInventoryWalletComponent c in game.Entities.GetAllObjects().SelectMany(e => e.Components.Values).OfType<IInventoryWalletComponent>())
            {
                if (c is not ActionComponent && c is not GamesByMalcs.Melvor2.Components.CombatLoot.CombatLootComponent) continue;
                string ent = c.Entity.Id;
                ActionComponent? skill = c is ActionComponent a && a.Entity is not CombatEntity ? a : null;
                c.Inventory.ItemAdded += (_, e) =>
                {
                    if (e.Quantity <= 0 || _offline) return;
                    lock (s_lock)
                    {
                        s_fromAction.Add(ent + "|" + e.Item.Id);
                        if (skill != null) CameFrom(skill.CurrentDescription, e.Item, "actions");
                    }
                };
            }
            // What opening a chest or a nest gave, with the game's chance for each (from its drop list).
            foreach (ItemOpeningComponent o in game.Entities.GetAllObjects().SelectMany(e => e.Components.Values).OfType<ItemOpeningComponent>())
                o.ItemsOpened += (_, e) =>
                {
                    if (_offline || e.Count <= 0) return;
                    string from = e.Item.DisplayName.Singular;
                    lock (s_lock)
                    {
                        foreach (ItemOpenResult d in e.Drops)
                        {
                            if (d.Quantity <= 0 || !(d.Chance < 1)) continue;   // what always comes out is not rare
                            string id = d.Item.Id;
                            s_opened[id] = s_opened.TryGetValue(id, out var was)
                                ? (Math.Min(was.P, d.Chance), d.Chance < was.P ? from : was.Box, was.Qty + d.Quantity)
                                : (d.Chance, from, (long)d.Quantity);
                        }
                        // Luck: every opening rolls the whole drop list once. The game reports what came in total, so the
                        // number of times an item came is its amount over its average amount.
                        if (e.Item.Capabilities.TryGet<OpenableCapability>(out OpenableCapability? cap) && cap != null)
                        {
                            var table = cap.DropTable;
                            foreach (var g in table.Items.GroupBy(w => w.Item.Id))
                            {
                                double p = g.Sum(w => table.GetItemChance(w));
                                if (!(p > 0 && p <= LuckAt)) continue;
                                var first = g.First();
                                LuckDelta d = Delta(e.Item.Id, from, g.Key, first.Item.DisplayName.Singular, p, "opened");
                                Rolled(d, e.Count);
                                long got = e.Drops.Where(x => x.Item.Id == g.Key).Sum(x => (long)x.Quantity);
                                double avg = g.Average(w => (w.MinQuantity + w.MaxQuantity) / 2.0);
                                if (got > 0) Came(d, Math.Max(1, got / Math.Max(1, avg)));
                            }
                        }
                    }
                };
            // Combat does not report "action performed"; count kills instead.
            CombatEntity? combat = game.Entities.GetAllObjects().OfType<CombatEntity>().FirstOrDefault();
            if (combat != null)
            {
                combat.Enemy.Killed += (_, _) =>
                {
                    if (_offline) return;
                    lock (s_lock) s_actions[combat.Id] = (s_actions.TryGetValue(combat.Id, out long n) ? n : 0) + 1;
                };
                // Luck: each kill where monsters drop loot rolls that monster's tables once.
                combat.Loot.EnemyLooted += (_, e) =>
                {
                    if (_offline) return;
                    lock (s_lock)
                    {
                        RollAll(e.Enemy, "kills");
                        foreach (ItemQuantity q in e.Items) CameFrom(e.Enemy, q.Item, "kills");
                    }
                };
            }
        }
        catch (Exception ex) { _log("Action counts unavailable: " + ex.Message); }
    }

    // ---- rates ----

    /// <summary>XP per hour over the last 10 minutes (or the session so far when shorter).</summary>
    public double RecentXpPerHour(string id)
    {
        if (!Session.Skills.TryGetValue(id, out SkillLine? line)) return 0;
        if (_recent.TryGetValue(id, out var q) && q.Count >= 3)
        {
            var (t0, x0) = q.Peek();
            double secs = Time() - t0;
            if (secs > 30) return (line.Xp - x0) / secs * 3600;
        }
        return line.Xp / Session.Hours;
    }

    static double Time() => Godot.Time.GetTicksMsec() / 1000.0;

    /// <summary>Hours to the next level at the recent pace, or null when not leveling.</summary>
    public double? HoursToLevel(Game? game, string id)
    {
        if (game == null || !game.Entities.TryGetObjectById(id, out GameEntity? e) || e == null) return null;
        ExperienceComponent? x = e.Components.Values.OfType<ExperienceComponent>().FirstOrDefault();
        double rate = RecentXpPerHour(id);
        if (x == null || x.IsAtLevelCap || rate <= 0) return null;
        return x.XpToNextLevel / rate;
    }

    // ---- long-term history ----

    const int HistoryMinutes = 30;
    static string Local(string id) => id[(id.LastIndexOf(':') + 1)..];

    /// <summary>
    /// One line per half hour of play in history\&lt;character&gt;.jsonl: XP and level per skill, currencies, and the bank's sell value.
    /// Astrolabe Tools charts these (History) and uses them for goal estimates.
    /// </summary>
    void History(Snapshot s)
    {
        if (Session.Character.Length == 0) return;
        try
        {
            long bank = s.Items.Sum(kv => Session.Values.TryGetValue(kv.Key, out long v) ? v * kv.Value : 0);
            var line = new Dictionary<string, object>
            {
                ["t"] = DateTime.UtcNow.ToString("o"),
                ["xp"] = s.Xp.ToDictionary(kv => Local(kv.Key), kv => Math.Round(kv.Value)),
                ["lv"] = s.Levels.ToDictionary(kv => Local(kv.Key), kv => kv.Value),
                ["cur"] = s.Currency.ToDictionary(kv => Local(kv.Key), kv => kv.Value),
                ["bank"] = bank,
                ["items"] = s.Items.Values.Sum(),
            };
            string dir = Path.Combine(_folder, "history");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, Safe(Session.Character) + ".jsonl"), JsonSerializer.Serialize(line) + "\n");
        }
        catch (Exception e) { _log("History: " + e.Message); }
    }

    // ---- sessions on disk ----

    string Safe(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Trim();
    }

    string CurrentFile => Path.Combine(_folder, "current", Safe(Session.Character) + ".json");
    string PastFolder(string character) => Path.Combine(_folder, "sessions", Safe(character));

    /// <summary>A character was loaded: the last session file for it ended when the game closed; keep it and start fresh.</summary>
    void Begin(Game game)
    {
        s_rareSent.Clear();
        if (Session.Character.Length > 0) { Save(); Archive(Session); }
        Session = new Session { Character = game.CharacterName, StartedUtc = DateTime.UtcNow, LastUtc = DateTime.UtcNow };
        Session? last = ReadJson<Session>(CurrentFile);
        _snap = last?.Snap;
        if (last != null) Archive(last);
        _fromDisk = _snap != null;
        _recent.Clear();
        lock (s_lock) s_actions.Clear();
        Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// Anchor restored a backup of <paramref name="character"/>: its save went back in time, so what this session saw
    /// since then (a sale, levels) is undone. The session ends (kept under Past sessions, marked) and the next look
    /// starts fresh from the restored save, without counting the difference as gained or lost.
    /// </summary>
    public void Restored(string character, DateTime to)
    {
        if (character.Length == 0) return;
        string why = $"a restore to {to:MMM d HH:mm}";
        if (character == Session.Character)
        {
            Save();
            Session.Ended = why;
            Archive(Session);
            Session = new Session { Character = character, StartedUtc = DateTime.UtcNow, LastUtc = DateTime.UtcNow };
            _snap = null;
            _fromDisk = false;
            _recent.Clear();
            lock (s_lock) { s_actions.Clear(); s_fromAction.Clear(); s_opened.Clear(); s_luck.Clear(); }
            Save();
        }
        else
        {
            // Another character: its last session on disk would count the restore as time away.
            string file = Path.Combine(_folder, "current", Safe(character) + ".json");
            if (ReadJson<Session>(file) is Session old)
            {
                old.Ended = why;
                Archive(old);
                try { File.Delete(file); } catch { }
            }
        }
        _log($"Session for {character} ended by {why}");
        Changed?.Invoke();
    }

    /// <summary>Ends this session (keeps it under Past sessions) and starts a new one.</summary>
    public void Restart()
    {
        Game? game = KitGame.Current;
        Save();
        Archive(Session);
        Session = new Session { Character = Session.Character, StartedUtc = DateTime.UtcNow, LastUtc = DateTime.UtcNow };
        _snap = game == null ? null : Take(game);
        _recent.Clear();
        Save();
        Changed?.Invoke();
    }

    void Archive(Session s)
    {
        if (s.Seconds < 60 && s.LastAway == null) return;   // too short to be worth keeping
        try
        {
            string dir = PastFolder(s.Character);
            Directory.CreateDirectory(dir);
            Snapshot? snap = s.Snap;
            s.Snap = null;   // only the live session needs it
            File.WriteAllText(Path.Combine(dir, s.StartedUtc.ToString("yyyyMMdd-HHmmss") + ".json"), JsonSerializer.Serialize(s));
            s.Snap = snap;
            foreach (string old in Directory.GetFiles(dir, "*.json").OrderByDescending(f => f).Skip(KeepSessions)) File.Delete(old);
        }
        catch (Exception e) { _log("Could not keep the session: " + e.Message); }
    }

    public List<Session> Past()
    {
        var list = new List<Session>();
        string dir = PastFolder(Session.Character);
        if (!Directory.Exists(dir)) return list;
        foreach (string f in Directory.GetFiles(dir, "*.json").OrderByDescending(f => f))
            if (ReadJson<Session>(f) is Session s) list.Add(s);
        return list;
    }

    public void Save()
    {
        if (Session.Character.Length == 0) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CurrentFile)!);
            if (_snap != null && !_offline) Session.Snap = _snap;
            File.WriteAllText(CurrentFile, JsonSerializer.Serialize(Session));
        }
        catch (Exception e) { _log("Could not save the session: " + e.Message); }
    }

    public void SetOption(Action<Options> set)
    {
        set(Options);
        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "options.json"), JsonSerializer.Serialize(Options));
        }
        catch { }
        Changed?.Invoke();
    }

    static T? ReadJson<T>(string file) where T : class
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : null; }
        catch { return null; }
    }
}
