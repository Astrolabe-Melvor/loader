// Item.Capabilities.TryGet has no nullability attributes; every out value below is checked by its bool.
#pragma warning disable CS8600
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Components.Equipment;
using GamesByMalcs.Melvor2.Components.ItemUpgrading;
using GamesByMalcs.Melvor2.Components.MagicSpells;
using GamesByMalcs.Melvor2.Components.Prayers;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Combat;
using MelvorModLoader;

namespace Astrolabe.Chart;

/// <summary>How long and how sure each fight of a scan is.</summary>
public sealed record Accuracy(string Name, double Hours, double Precision, string Tip);

/// <summary>Chart's settings and setups, kept in mods\Chart\settings.json.</summary>
public sealed class ChartSettings
{
    public Setup B { get; set; } = new() { Name = "B" };
    public int Accuracy { get; set; } = 1;
    public int Workers { get; set; } = Pool.DefaultWorkers;
    public bool Spoilers { get; set; }
    public bool LockedToo { get; set; }
    /// <summary>Every enemy a slayer master gives is fought as if on that task: slayer coins and XP for each kill.</summary>
    public bool AsTask { get; set; }
    public Metric Sort { get; set; } = Metric.StyleXp;
    public Metric Goal { get; set; } = Metric.StyleXp;
    /// <summary>Best setup for a drop: the item id ("" = a number goal).</summary>
    public string DropItem { get; set; } = "";
    /// <summary>What a search may try: what you own, or anything you can wear now (and upgrades of what you own).</summary>
    public ItemPool Items { get; set; } = ItemPool.Wearable;
    public bool SafeOnly { get; set; } = true;
    public bool SearchPrayers { get; set; } = true;
    public bool SearchPotions { get; set; } = true;
    public bool SearchSpell { get; set; } = true;
    public List<string> Picked { get; set; } = new();   // target keys ticked for a scan
    /// <summary>Setups compared with A: "B" and names of saved setups.</summary>
    public List<string> Compare { get; set; } = new() { "B" };
    public Dictionary<string, Setup> Saved { get; set; } = new();
}

/// <summary>
/// Everything Chart does, on the game's main thread: takes snapshots, starts runs, collects results, and answers
/// other mods. The window only shows what is here.
/// </summary>
sealed class ChartService
{
    readonly string _folder;
    readonly Action<string> _log;
    public readonly Pool Pool;
    public ChartSettings Settings { get; private set; } = new();

    public static readonly Accuracy[] Accuracies =
    {
        new("Quick (1 hour)", 1, 0, "Each fight simulated for an hour of game time. Fast; gold from drops is rough."),
        new("Good (4 hours)", 4, 0, "Four hours of game time each: drops average out better."),
        new("Within ±5%", 1, 0.05, "Keeps fighting (up to 12 hours) until XP, kills and gold are known within 5%, 95 times in 100."),
        new("Within ±2%", 2, 0.02, "Keeps fighting (up to 12 hours) until XP, kills and gold are known within 2%."),
        new("Long (12 hours)", 12, 0, "Twelve hours each, for rare drops."),
    };

    public List<Target> Targets { get; private set; } = new();
    public Target? CurrentTarget { get; private set; }
    /// <summary>Results of the last scan by setup name ("A" = as you are) then target key.</summary>
    public Dictionary<string, Dictionary<string, FightResult>> Results { get; } = new();
    public Dictionary<string, FightResult> A => Results.TryGetValue("A", out var a) ? a : (Results["A"] = new());
    /// <summary>The setups of the last scan, in order (A first).</summary>
    public List<Setup> Sides { get; } = new();
    public string Status { get; private set; } = "";
    public SearchAnswer? Answer { get; private set; }
    public SearchRequest? Asked { get; private set; }
    public SearchProgress? Progress { get; private set; }
    public Setup? LiveBest { get; private set; }
    public string SearchStatus { get; private set; } = "";
    /// <summary>The game's numbers (no fighting) for the last stats preview: A, then B.</summary>
    public List<StatLine> Preview { get; private set; } = new();
    public string PreviewNote { get; private set; } = "";
    public event Action? Changed;

    enum Mode { Idle, Scan, Search, Ask, Preview }
    Mode _mode;
    volatile SearchAnswer? _searchDone;
    volatile SearchProgress? _progress;
    volatile Setup? _liveBest;
    readonly Queue<Ask> _asks = new();
    Ask? _asking;

    /// <summary>A question from another mod, answered when the pool is free.</summary>
    sealed class Ask
    {
        public string What = "";
        public Func<Game, (Target? Target, List<Setup> Setups, string Why)> Plan = null!;
        public Action<List<FightResult>?, string> Reply = null!;
        public readonly Dictionary<int, FightResult> Got = new();   // by the setup's place in the plan
        public int Expected;
    }

    public ChartService(string folder, Action<string> log)
    {
        _folder = folder;
        _log = log;
        Pool = new Pool(log);
        Load();
    }

    string SettingsFile => Path.Combine(_folder, "settings.json");
    static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    void Load()
    {
        try { if (File.Exists(SettingsFile)) Settings = JsonSerializer.Deserialize<ChartSettings>(File.ReadAllText(SettingsFile)) ?? new(); }
        catch (Exception e) { _log("Settings could not be read, starting fresh: " + e.Message); Settings = new(); }
        Settings.Accuracy = Math.Clamp(Settings.Accuracy, 0, Accuracies.Length - 1);
        Settings.B.Prayers ??= new();
        Settings.B.Belt ??= new();
    }

    public void Save()
    {
        try { Directory.CreateDirectory(_folder); File.WriteAllText(SettingsFile, JsonSerializer.Serialize(Settings, s_json)); }
        catch (Exception e) { _log("Settings could not be saved: " + e.Message); }
    }

    public bool Busy => _mode != Mode.Idle || Pool.Running;
    public bool Searching => _mode == Mode.Search;
    public bool Scanning => _mode == Mode.Scan;

    /// <summary>Reads the list of fights from the game (cheap; called when the window opens and after a run).</summary>
    public void Refresh(Game game)
    {
        Targets = Chart.Targets.All(game, Settings.Spoilers);
        CurrentTarget = Chart.Targets.Current(game, Targets);
    }

    /// <summary>A setup by its name in the compare list: "B" or a saved one.</summary>
    public Setup? SetupNamed(string name) => name == "B" ? Settings.B : Settings.Saved.TryGetValue(name, out Setup? s) ? s : null;

    // ---- scans ----

    public bool Scan(Game game, IReadOnlyList<Target> which, bool compare)
    {
        if (Busy) { Status = "Chart is busy; cancel first."; return false; }
        if (GameAccess.IsComputingOffline) { Status = "Wait until the game has caught up on time away."; return false; }
        if (which.Count == 0) { Status = "Tick at least one fight on the left."; return false; }
        Snapshot snap;
        try { snap = Snapshot.Take(game); }
        catch (Exception e) { Status = "Could not take a snapshot of the character: " + e.Message; _log(e.ToString()); return false; }
        Results.Clear();
        Sides.Clear();
        Sides.Add(new Setup { Name = "A", Unlimited = Settings.B.Unlimited });
        if (compare)
            foreach (string n in Settings.Compare.Distinct())
                if (SetupNamed(n) is { } s) { Setup c = s.Copy(); c.Name = n; Sides.Add(c); }
        Accuracy acc = Accuracies[Settings.Accuracy];
        var jobs = new List<Job>();
        foreach (Target t in which)
        {
            ulong seed = Pool.SeedFor(t.Key);
            var o = new FightOptions { Hours = acc.Hours, Precision = acc.Precision, AsTask = t.Task || (Settings.AsTask && t.Slayer) };
            foreach (Setup side in Sides)
                jobs.Add(new Job { Setup = side, Target = t, Options = o, Seed = seed, Tag = side.Name });
        }
        if (!Pool.Begin(snap, Settings.Workers)) { Status = "Chart is busy."; return false; }
        _mode = Mode.Scan;
        Pool.Submit(jobs);
        Pool.End();
        Status = $"Simulating {which.Count} fight{(which.Count == 1 ? "" : "s")}{(Sides.Count > 1 ? $", {Sides.Count} setups each" : "")}...";
        Changed?.Invoke();
        return true;
    }

    public void Cancel()
    {
        Pool.Cancel();
        Status = "Cancelling...";
        SearchStatus = "Cancelling...";
    }

    /// <summary>Once a frame: collects results and moves runs along.</summary>
    public void Tick(Game? game)
    {
        bool changed = false;
        while (Pool.Finished.TryDequeue(out var f))
        {
            changed = true;
            if (_mode == Mode.Scan)
            {
                string side = f.Job.Tag as string ?? "A";
                if (!Results.TryGetValue(side, out var d)) Results[side] = d = new();
                d[f.Job.Target.Key] = f.Result;
            }
            else if (_mode == Mode.Ask && _asking != null && f.Job.Tag is int at) _asking.Got[at] = f.Result;
            else if (_mode == Mode.Preview) { Preview = f.Result.Stats.ToList(); PreviewNote = f.Result.Stats.FirstOrDefault(x => !x.Ok)?.Note ?? ""; }
        }
        if (_mode == Mode.Scan)
        {
            if (Pool.Running) { if (changed) Status = "Simulating..."; }
            else
            {
                _mode = Mode.Idle;
                Status = Pool.Cancelled ? $"Stopped: {Pool.Done} of {Pool.Total} fights done." : $"Done: {Pool.Done} fights in {(DateTime.UtcNow - Pool.Started).TotalSeconds:0.0} s.";
                if (Pool.Problem.Length > 0) Status += " Problem: " + Pool.Problem;
                changed = true;
            }
        }
        else if (_mode == Mode.Search)
        {
            if (_progress is { } p && !ReferenceEquals(p, Progress)) { Progress = p; changed = true; }
            if (_liveBest is { } lb && !ReferenceEquals(lb, LiveBest)) { LiveBest = lb; changed = true; }
            if (_searchDone is { } done)
            {
                _searchDone = null;
                Answer = done;
                _mode = Mode.Idle;
                Pool.End();
                Progress = null;
                SearchStatus = done.Problem.Length > 0 ? done.Problem
                    : $"Done in {done.Seconds:0} s: {done.Fights} fights, {done.Screened} choices measured first.";
                changed = true;
            }
        }
        else if (_mode == Mode.Preview && !Pool.Running) { _mode = Mode.Idle; changed = true; }
        else if (_mode == Mode.Ask && _asking is { } ask && !Pool.Running)
        {
            _mode = Mode.Idle;
            _asking = null;
            try { ask.Reply(ask.Got.Count == ask.Expected ? ask.Got.OrderBy(x => x.Key).Select(x => x.Value).ToList() : null, Pool.Cancelled ? "cancelled" : ""); }
            catch (Exception e) { _log($"Answering \"{ask.What}\" failed: {e.Message}"); }
        }
        if (_mode == Mode.Idle && !Pool.Running && _asks.Count > 0 && game != null && !GameAccess.IsComputingOffline) StartAsk(game, _asks.Dequeue());
        // Workers stop a moment after a run ends or is cancelled; the buttons come back then. While busy, the bar's
        // clock moves once a second even when no fight has finished.
        bool busy = Busy;
        if (busy != _wasBusy || (busy && (DateTime.UtcNow - _lastBeat).TotalSeconds >= 1)) { _wasBusy = busy; _lastBeat = DateTime.UtcNow; changed = true; }
        if (changed) Changed?.Invoke();
    }

    bool _wasBusy;
    DateTime _lastBeat;

    /// <summary>Fast mode and speed, in words.</summary>
    public string SpeedNote()
    {
        string reuse = Pool.ReuseWorks switch
        {
            true => "Fast mode: copies reused.",
            false => "Slow mode: a fresh copy per fight" + (Pool.ReuseNote.Length > 0 ? $" ({Pool.ReuseNote})." : "."),
            _ => "",
        };
        string speed = Pool.SecondsPerGameHour > 0 ? $" An hour of fighting takes {Pool.SecondsPerGameHour:0.00} s." : "";
        return (reuse + speed).Trim();
    }

    // ---- setups ----

    /// <summary>
    /// What the character has now, every slot named: gear, stance, spell, prayers and toolbelt. A search starts from
    /// this so "nothing" and "as it is" never mix.
    /// </summary>
    public static Setup Explicit(Game game, Setup? over = null)
    {
        var s = new Setup { Name = "As you are" };
        if (Chart.Targets.Combat(game) is not { } c) return s;
        EquipmentComponent eq = c.Equipment;
        foreach (EquipmentSlot slot in eq.Config.EquipmentSlots)
            if (eq.TryGetActiveSlot(slot, out IActiveEquipmentSlot? a) && !a.IsOccupied)
                s.Gear[slot.Id] = a.IsEmpty ? "" : a.Equipped.Item.Id;
        try { s.Stance = c.Player.GetSelectedStance(eq.CurrentWeapon.Weapon.Type).Id; } catch { }
        s.Spell = c.MagicSpells.SelectedSpell?.Data.Id ?? "";
        foreach (var (slot, active) in c.Prayer.ActiveSlots) s.Prayers[slot.Id] = active.Selected?.Data.Id ?? "";
        foreach (ToolbeltSlot slot in c.Toolbelt.Config.ToolbeltSlots)
            if (c.Toolbelt.TryGetActiveSlot(slot, out IActiveToolbeltSlot? b)) s.Belt[slot.Id] = b.Equipped?.Item.Id ?? "";
        if (over != null)
        {
            foreach (var (k, v) in over.Gear) s.Gear[k] = v;
            foreach (var (k, v) in over.Prayers) s.Prayers[k] = v;
            foreach (var (k, v) in over.Belt) s.Belt[k] = v;
            if (over.Stance.Length > 0) s.Stance = over.Stance;
            if (over.Spell.Length > 0) s.Spell = over.Spell;
            s.Food = over.Food;
            s.Levels = new(over.Levels);
            s.Unlimited = over.Unlimited;
        }
        return s;
    }

    /// <summary>What each slot can hold, for a search: from the running game, owned or wearable (and upgrades).</summary>
    public List<SlotChoices> Choices(Game game, ItemPool pool)
    {
        var list = new List<SlotChoices>();
        CombatEntity? combat = Chart.Targets.Combat(game);
        BankEntity? bank = game.Entities.GetAllObjects().OfType<BankEntity>().FirstOrDefault();
        if (combat == null || bank == null) return list;
        EquipmentComponent eq = combat.Equipment;
        var owned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var st in bank.Inventory.Stacks) if (st.Quantity > 0) owned.Add(st.Item.Id);
        foreach (Item it in eq.EquippedItems) owned.Add(it.Id);
        List<Item> all;
        try { all = game.Data.GetDataRegistryOutput<Item>().GetAllObjects().ToList(); }
        catch { all = new(); }
        // Upgrades of what you own: the upgraded item, the upgrade, and whether the bank pays for it now.
        var upgrades = new Dictionary<string, (ItemUpgrade Up, Item From)>();
        if (pool == ItemPool.Wearable)
            foreach (Item it in all.Where(i => owned.Contains(i.Id)))
                try
                {
                    foreach (ItemUpgrade u in bank.ItemUpgrading.GetUpgradesForItem(it))
                        if (Met(u.Requirements) && !owned.Contains(u.UpgradedItem.Id)) upgrades.TryAdd(u.UpgradedItem.Id, (u, it));
                }
                catch { }
        SlotOption Opt(Item it, string name, string stance)
        {
            bool own = owned.Contains(it.Id);
            if (!own && upgrades.TryGetValue(it.Id, out var up))
            {
                bool afford;
                try { afford = bank.ItemUpgrading.CanAfford(up.Up, 1); } catch { afford = false; }
                return new SlotOption(it.Id, name + " (upgrade)", stance, false) { UpgradeId = up.Up.Id, UpgradeFrom = up.From.DisplayName.ToString(), Cost = CostText(up.Up), CanAfford = afford };
            }
            return new SlotOption(it.Id, name, stance, own);
        }

        var gear = new List<(Item Item, EquipmentCapability Eq)>();
        foreach (Item it in all)
            if (it.Capabilities.TryGet<EquipmentCapability>(out EquipmentCapability cap)) gear.Add((it, cap));
        foreach (EquipmentSlot slot in eq.Config.EquipmentSlots)
        {
            if (!eq.TryGetActiveSlot(slot, out _)) continue;   // a slot not unlocked yet
            var options = new List<SlotOption> { new("", "Nothing", "", true) };
            bool weapon = false;
            foreach (var (it, cap) in gear)
            {
                if (cap.Type != slot.FitsType || !Met(cap.Requirements)) continue;
                bool own = owned.Contains(it.Id);
                if (!own && pool == ItemPool.Owned) continue;
                if (it.Capabilities.TryGet<WeaponCapability>(out WeaponCapability w))
                {
                    weapon = true;
                    foreach (var stance in w.Type.Stances) options.Add(Opt(it, $"{it.DisplayName} ({stance.DisplayName})", stance.Id));
                }
                else options.Add(Opt(it, it.DisplayName.ToString(), ""));
            }
            if (options.Count > 1) list.Add(new SlotChoices { SlotId = slot.Id, SlotName = slot.DisplayName.ToString(), Kind = SlotKind.Gear, IsWeapon = weapon, Options = options });
        }
        // The weapon first: it decides the style, and with it which armour and ammo are best.
        list = list.OrderByDescending(x => x.IsWeapon).ToList();

        if (Settings.SearchPrayers)
        {
            List<Prayer> prayers;
            try { prayers = game.Data.GetDataRegistryOutput<Prayer>().GetAllObjects().Where(p => Met(p.UnlockRequirements)).ToList(); }
            catch { prayers = new(); }
            foreach (var (slot, active) in combat.Prayer.ActiveSlots)
            {
                if (!Met(active.UnlockRequirements)) continue;
                var options = new List<SlotOption> { new("", "No prayer", "", true) };
                foreach (Prayer p in prayers.Where(q => q.FitsInSlot == active.FitsType))
                    options.Add(new SlotOption(p.Id, p.DisplayName.ToString(), "", true));
                if (options.Count > 1) list.Add(new SlotChoices { SlotId = slot.Id, SlotName = "Prayer " + (list.Count(x => x.Kind == SlotKind.Prayer) + 1), Kind = SlotKind.Prayer, Options = options });
            }
        }
        if (Settings.SearchPotions)
        {
            var beltItems = new List<(Item Item, ToolbeltCapability Cap)>();
            foreach (Item it in all)
                if (it.Capabilities.TryGet<ToolbeltCapability>(out ToolbeltCapability tc) && Met(tc.Requirements)) beltItems.Add((it, tc));
            foreach (ToolbeltSlot slot in combat.Toolbelt.Config.ToolbeltSlots)
            {
                if (!combat.Toolbelt.TryGetActiveSlot(slot, out _)) continue;
                var options = new List<SlotOption> { new("", "Nothing", "", true) };
                // Potions and the like are bought or brewed, so only what you have counts here.
                foreach (var (it, tc) in beltItems)
                    if (tc.FitsInSlot == slot.FitsType && owned.Contains(it.Id)) options.Add(new SlotOption(it.Id, it.DisplayName.ToString(), "", true));
                if (options.Count > 1) list.Add(new SlotChoices { SlotId = slot.Id, SlotName = slot.DisplayName.ToString(), Kind = SlotKind.Belt, Options = options });
            }
        }
        if (Settings.SearchSpell)
        {
            var options = new List<SlotOption>();
            try
            {
                foreach (MagicSpell sp in game.Data.GetDataRegistryOutput<MagicSpell>().GetAllObjects())
                    if (Met(sp.UnlockRequirements)) options.Add(new SlotOption(sp.Id, sp.DisplayName.ToString(), "", true));
            }
            catch { }
            if (options.Count > 1) list.Add(new SlotChoices { SlotId = "spell", SlotName = "Spell", Kind = SlotKind.Spell, Options = options });
        }
        return list;
    }

    static bool Met(GamesByMalcs.Melvor2.Conditions.ConditionGroup? g)
    {
        if (g == null) return true;
        try { return g.AreMet; } catch { return false; }
    }

    static string CostText(ItemUpgrade u)
    {
        var parts = new List<string>();
        foreach (ItemQuantity q in u.Costs.Items) parts.Add($"{q.Quantity:N0} {q.Item.DisplayName}");
        foreach (CurrencyQuantity q in u.Costs.Currencies) parts.Add($"{Num(q.Quantity)} {q.Currency.DisplayName}");
        return string.Join(", ", parts);
    }

    public bool StartSearch(Game game, Target target, Setup start)
    {
        if (Busy) { SearchStatus = "Chart is busy; cancel first."; return false; }
        if (GameAccess.IsComputingOffline) { SearchStatus = "Wait until the game has caught up on time away."; return false; }
        var slots = Choices(game, Settings.Items);
        if (slots.Count == 0) { SearchStatus = "No gear to try."; return false; }
        Snapshot snap;
        try { snap = Snapshot.Take(game); }
        catch (Exception e) { SearchStatus = "Could not take a snapshot of the character: " + e.Message; return false; }
        Metric goal = Settings.Goal;
        string goalName = MetricName(goal);
        if (Settings.DropItem.Length > 0)
        {
            // A drop comes with each kill (or each run of a dungeon) at the same odds whatever you wear: most kills wins.
            goal = target.Kind == TargetKind.Dungeon ? Metric.Runs : Metric.Kills;
            goalName = $"{goalName} (for {ItemName(game, Settings.DropItem)})";
        }
        var q = new SearchRequest
        {
            Target = target, Base = Explicit(game, start), Goal = goal, MaxDeaths = Settings.SafeOnly ? 0 : 1e9,
            Slots = slots, GoalName = goalName,
        };
        q.Base.Name = start.IsBlank ? "As you are" : start.Name;
        if (!Pool.Begin(snap, Settings.Workers)) { SearchStatus = "Chart is busy."; return false; }
        Asked = q;
        Answer = null;
        LiveBest = null;
        _liveBest = null;
        Progress = null;
        _progress = null;
        _mode = Mode.Search;
        SearchStatus = $"Searching {slots.Sum(s => s.Options.Count)} choices over {slots.Count} slots...";
        var thread = new Thread(() =>
        {
            SearchAnswer a;
            try { a = new Search(Pool, q, p => _progress = p, b => _liveBest = b).Run(); }
            catch (Exception e) { a = new SearchAnswer { Problem = e.Message }; _log("Search failed: " + e); }
            _searchDone = a;
        })
        { IsBackground = true, Name = "Chart search" };
        thread.Start();
        Changed?.Invoke();
        return true;
    }

    /// <summary>The game's numbers (no fighting) for A and B against a fight. One worker; a second or so.</summary>
    public bool StartPreview(Game game, Target target)
    {
        if (Busy || GameAccess.IsComputingOffline) return false;
        Snapshot snap;
        try { snap = Snapshot.Take(game); }
        catch { return false; }
        if (!Pool.Begin(snap, 1)) return false;
        _mode = Mode.Preview;
        var setups = new List<Setup> { new() { Name = "A" }, Settings.B };
        Pool.Submit(new[] { new Job { Setup = setups[0], Target = target, Probe = setups } });
        Pool.End();
        PreviewNote = "Measuring...";
        Changed?.Invoke();
        return true;
    }

    // ---- doing it in the game (only what you could click yourself) ----

    /// <summary>
    /// Puts on a setup's gear, stance and prayers from your bank, the way the equipment screen does. Items you don't
    /// have are skipped. Returns what happened.
    /// </summary>
    public static string Equip(Game game, Setup s)
    {
        if (GameAccess.IsComputingOffline) return "Wait until the game has caught up on time away.";
        if (Chart.Targets.Combat(game) is not { } c) return "No combat.";
        var done = new List<string>();
        var skipped = new List<string>();
        EquipmentComponent eq = c.Equipment;
        foreach (var (slotId, itemId) in s.Gear)
        {
            if (itemId.Length == 0) continue;
            EquipmentSlot? slot = eq.Config.EquipmentSlots.FirstOrDefault(x => x.Id == slotId);
            if (slot == null || !game.Data.TryGetObject<Item>(itemId, out Item? item)) continue;
            if (eq.IsItemEquipped(item)) continue;
            BankEntity? bank = game.Entities.GetAllObjects().OfType<BankEntity>().FirstOrDefault();
            int have = bank?.Inventory.GetQuantity(item) ?? 0;
            if (have <= 0) { skipped.Add(item.DisplayName.ToString()); continue; }
            try
            {
                bool stack = item.Capabilities.TryGet<EquipmentCapability>(out EquipmentCapability cap) && cap.CanEquipQuantity;
                c.ItemEquipping.EquipItem(item, stack ? have : 1, slot);
                if (eq.IsItemEquipped(item)) done.Add(item.DisplayName.ToString()); else skipped.Add(item.DisplayName.ToString());
            }
            catch { skipped.Add(item.DisplayName.ToString()); }
        }
        if (s.Stance.Length > 0)
            try
            {
                WeaponType type = eq.CurrentWeapon.Weapon.Type;
                if (type.Stances.FirstOrDefault(x => x.Id == s.Stance) is AttackStance st) { c.Player.SetSelectedStance(type, st); done.Add("stance " + st.DisplayName); }
            }
            catch { }
        foreach (var (slotId, prayerId) in s.Prayers)
        {
            var slot = c.Prayer.ActiveSlots.Keys.FirstOrDefault(x => x.Id == slotId);
            if (slot == null || !c.Prayer.ActiveSlots.TryGetValue(slot, out var active) || active.Selected?.Data.Id == prayerId) continue;
            try
            {
                if (active.Selected != null) active.DeselectPrayer();
                if (prayerId.Length > 0 && game.Data.TryGetObject<Prayer>(prayerId, out Prayer? pr)) { c.Prayer.SelectPrayerInSlot(pr, slot); done.Add(pr.DisplayName.ToString()); }
            }
            catch { }
        }
        if (s.Spell.Length > 0 && game.Data.TryGetObject<MagicSpell>(s.Spell, out MagicSpell? spell) && c.MagicSpells.SelectedSpell?.Data != spell)
            try { c.MagicSpells.SelectSpell(spell); done.Add(spell.DisplayName.ToString()); } catch { }
        string text = done.Count > 0 ? "Put on: " + string.Join(", ", done) + "." : "Nothing to change.";
        if (skipped.Count > 0) text += " Not in your bank: " + string.Join(", ", skipped) + ".";
        return text;
    }

    /// <summary>Upgrades one item, as the bank's Upgrade Item button does. Returns what happened.</summary>
    public static string UpgradeNow(Game game, string upgradeId)
    {
        if (GameAccess.IsComputingOffline) return "Wait until the game has caught up on time away.";
        BankEntity? bank = game.Entities.GetAllObjects().OfType<BankEntity>().FirstOrDefault();
        if (bank == null || !game.Data.TryGetObject<ItemUpgrade>(upgradeId, out ItemUpgrade? up)) return "Upgrade not found.";
        if (!Met(up.Requirements)) return "You can't do this upgrade yet.";
        if (!bank.ItemUpgrading.CanAfford(up, 1)) return $"Not enough for {up.UpgradedItem.DisplayName}: {CostText(up)}.";
        return bank.ItemUpgrading.ExecuteUpgrade(up, 1) ? $"Made {up.UpgradedItem.DisplayName}." : "The game would not do the upgrade.";
    }

    // ---- drops ----

    /// <summary>What a fight can drop and the chance per kill (or per run), rarest first.</summary>
    public static List<(string Id, string Name, double Chance)> Drops(Game game, Target t)
    {
        object? what = null;
        if (Chart.Targets.Combat(game) is { } c && c.Areas.ActiveAreas.Keys.FirstOrDefault(a => a.Id == t.Area) is { } area)
            what = t.Kind == TargetKind.Dungeon ? area : (area as CombatArea)?.Enemies.FirstOrDefault(e => e.Id == t.Enemy);
        if (what == null) return new();
        return Odds.Of(what).Select(x => (x.Key, Odds.NameOf(x.Key), x.Value.P)).OrderBy(x => x.P).ToList();
    }

    // ---- other mods ----

    /// <summary>Queues a question from another mod; it runs when Chart is free, and replies on the main thread.</summary>
    void Enqueue(Ask a)
    {
        if (_asks.Count > 20) { a.Reply(null, "too many questions waiting"); return; }
        _asks.Enqueue(a);
    }

    void StartAsk(Game game, Ask a)
    {
        (Target? Target, List<Setup> Setups, string Why) plan;
        try { plan = a.Plan(game); }
        catch (Exception e) { a.Reply(null, e.Message); return; }
        if (plan.Target == null || plan.Setups.Count == 0) { a.Reply(null, plan.Why.Length > 0 ? plan.Why : "nothing to simulate"); return; }
        Snapshot snap;
        try { snap = Snapshot.Take(game); }
        catch (Exception e) { a.Reply(null, e.Message); return; }
        if (!Pool.Begin(snap, Settings.Workers)) { _asks.Enqueue(a); return; }
        ulong seed = Pool.SeedFor(plan.Target.Key, "ask");
        a.Expected = plan.Setups.Count;
        _asking = a;
        _mode = Mode.Ask;
        // Two hours each: enough to tell a real upgrade from luck for most gear.
        var o = new FightOptions { Hours = 2, AsTask = plan.Target.Task };
        Pool.Submit(plan.Setups.Select((s, i) => new Job { Setup = s, Target = plan.Target, Options = o, Seed = seed, Tag = i }));
        Pool.End();
    }

    /// <summary>
    /// "chart.upgrade": is wearing this item better than what you wear now, for the fight you are in (or the target
    /// given)? Replies (yes, the slot it is best in, words for the player). An item that fits more than one slot
    /// (rings) is tried in each.
    /// </summary>
    public void AskUpgrade(string itemId, string targetKey, Action<bool, string, string> reply)
    {
        Enqueue(new Ask
        {
            What = "upgrade " + itemId,
            Plan = game =>
            {
                Refresh(game);
                Target? t = targetKey.Length > 0 ? Targets.FirstOrDefault(x => x.Key == targetKey) : CurrentTarget;
                if (t == null) return (null, new List<Setup>(), "not fighting anything to compare on");
                var setups = new List<Setup> { new() { Name = "now" } };
                CombatEntity? combat = Chart.Targets.Combat(game);
                if (combat == null || !game.Data.TryGetObject<Item>(itemId, out Item? item) || !item.Capabilities.TryGet<EquipmentCapability>(out EquipmentCapability cap))
                    return (null, setups, "not an item that can be worn");
                foreach (EquipmentSlot slot in combat.Equipment.Config.EquipmentSlots)
                    if (slot.FitsType == cap.Type && combat.Equipment.TryGetActiveSlot(slot, out _))
                    {
                        var s = new Setup { Name = slot.Id };
                        s.Gear[slot.Id] = itemId;
                        setups.Add(s);
                    }
                return (t, setups, setups.Count > 1 ? "" : "no slot for it");
            },
            Reply = (results, why) =>
            {
                if (results == null || results.Count < 2) { reply(false, "", why.Length > 0 ? why : "could not simulate"); return; }
                FightResult now = results[0];
                Metric goal = Settings.Goal;
                FightResult? best = null;
                foreach (FightResult r in results.Skip(1))
                {
                    if (r.Failed || r.SetupIncomplete) continue;
                    if (r.Total.Deaths > now.Total.Deaths) continue;
                    Difference d = Difference.Of(now, r, goal);
                    if (d.Clear && d.Value > 0 && (best == null || r.RateOf(goal).Value > best.RateOf(goal).Value)) best = r;
                }
                if (best == null) reply(false, "", $"not an upgrade on {now.Target.Name} ({MetricName(goal)} {Num(now.RateOf(goal).Value)}/h)");
                else reply(true, best.SetupName, $"an upgrade on {now.Target.Name}: {MetricName(goal)} {Num(now.RateOf(goal).Value)} to {Num(best.RateOf(goal).Value)} an hour");
            },
        });
    }

    /// <summary>
    /// "chart.rates": kills, XP and deaths an hour for a fight with the gear worn now. Target key "e:area/enemy" or
    /// "d:dungeon/"; "" = the current fight. Replies (kills/h, style XP/h, deaths/h, words) or NaNs and why.
    /// </summary>
    public void AskRates(string targetKey, Action<double, double, double, string> reply)
    {
        Enqueue(new Ask
        {
            What = "rates " + targetKey,
            Plan = game =>
            {
                Refresh(game);
                Target? t = targetKey.Length > 0 ? Targets.FirstOrDefault(x => x.Key == targetKey) : CurrentTarget;
                return t == null ? (null, new List<Setup>(), "no such fight") : (t, new List<Setup> { new() }, "");
            },
            Reply = (results, why) =>
            {
                if (results is not { Count: 1 } || results[0].Failed) { reply(double.NaN, double.NaN, double.NaN, why.Length > 0 ? why : results?.FirstOrDefault()?.Note ?? "could not simulate"); return; }
                FightResult r = results[0];
                reply(r.RateOf(Metric.Kills).Value, r.RateOf(Metric.StyleXp).Value, r.RateOf(Metric.Deaths).Value, r.Safe ? "safe" : "risky");
            },
        });
    }

    // ---- words ----

    public static string ItemName(Game? g, string id) =>
        g != null && g.Data.TryGetObject<Item>(id, out Item? it) ? it.DisplayName.ToString() : (id.Contains(':') ? id[(id.IndexOf(':') + 1)..] : id);

    public static string MetricName(Metric m) => m switch
    {
        Metric.StyleXp => "Style XP",
        Metric.CombatXp => "Combat XP",
        Metric.Xp => "All XP",
        Metric.Kills => "Kills",
        Metric.Gold => "Gold",
        Metric.Profit => "Profit",
        Metric.SlayerCoins => "Slayer coins",
        Metric.Deaths => "Deaths",
        Metric.Runs => "Runs",
        Metric.Eaten => "Food eaten",
        Metric.DamageTaken => "Damage taken",
        _ => m.ToString(),
    };

    /// <summary>Short column titles.</summary>
    public static string MetricShort(Metric m) => m switch
    {
        Metric.StyleXp => "XP/h",
        Metric.CombatXp => "Combat XP/h",
        Metric.Xp => "All XP/h",
        Metric.Kills => "Kills/h",
        Metric.Gold => "GP/h",
        Metric.Profit => "Profit/h",
        Metric.SlayerCoins => "Slayer/h",
        Metric.Deaths => "Deaths/h",
        Metric.Runs => "Runs/h",
        Metric.Eaten => "Food/h",
        Metric.DamageTaken => "Damage/h",
        _ => m.ToString(),
    };

    public static string Num(double v)
    {
        double a = Math.Abs(v);
        if (a >= 1e9) return (v / 1e9).ToString("0.##") + "B";
        if (a >= 1e6) return (v / 1e6).ToString("0.##") + "M";
        if (a >= 1e4) return (v / 1e3).ToString("0.#") + "k";
        if (a >= 100) return v.ToString("N0");
        if (a >= 10) return v.ToString("0.#");
        return v.ToString("0.##");
    }

    public static string Duration(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds)) return "?";
        if (seconds < 60) return $"{seconds:0} s";
        if (seconds < 3600) return $"{seconds / 60:0} min";
        if (seconds < 86400 * 2) return $"{seconds / 3600:0.#} h";
        return $"{seconds / 86400:0.#} days";
    }
}
