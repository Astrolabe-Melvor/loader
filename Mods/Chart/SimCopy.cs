// Item.Capabilities.TryGet has no nullability attributes; every out value below is checked by its bool.
#pragma warning disable CS8600
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2.Components.CurrencyWallets;
using GamesByMalcs.Melvor2.Components.Equipment;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.Inventories;
using GamesByMalcs.Melvor2.Components.MagicSpells;
using GamesByMalcs.Melvor2.Components.Prayers;
using GamesByMalcs.Melvor2.Components.SlayerTasks;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Core;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Entities.TimeAndWeather;
using GamesByMalcs.Melvor2.Random;
using GamesByMalcs.Melvor2.Saves;

namespace Astrolabe.Chart;

/// <summary>
/// The character as the snapshot took it, loaded into a second, hidden <see cref="Game"/> that nobody sees or saves.
/// Fights run the game's own combat on it: nothing here re-creates a formula. A copy belongs to one worker thread.
///
/// A copy is reused for fight after fight. Before each one it is put back the way it was loaded, through the game's
/// own calls: XP, the bank, the wallet, the gear, the time of day, the dice. <see cref="Pool"/> checks once per
/// snapshot that a reused copy fights exactly like a fresh one, and loads a fresh copy per fight if not.
/// </summary>
sealed class SimCopy : IDisposable
{
    public const string GpId = "MelvorBase:GoldPieces";
    public const string SlayerCoinsId = "MelvorBase:SlayerCoins";
    /// <summary>What an unlimited setup stocks: food and runes in the bank, a pile of ammo in its slot.</summary>
    const int Stock = 1_000, Pile = 100_000;
    /// <summary>Ticks between looks at the fight: a death, supplies to hand back, a cancel.</summary>
    const int CheckEvery = 64;
    /// <summary>A setup that dies within moments of every restart would spin through the whole fight; give up then.</summary>
    const int MaxDeathsInARow = 25;

    static readonly HashSet<string> s_combatSkills = new(StringComparer.Ordinal)
    {
        "MelvorBase:Attack", "MelvorBase:Strength", "MelvorBase:Defence", "MelvorBase:Hitpoints",
        "MelvorBase:Ranged", "MelvorBase:Magic", "MelvorBase:Prayer", "MelvorBase:Slayer",
    };
    /// <summary>The skills a stance trains: combat skills less Hitpoints, Prayer and Slayer, which every fight trains.</summary>
    static readonly HashSet<string> s_styleSkills = new(StringComparer.Ordinal)
    {
        "MelvorBase:Attack", "MelvorBase:Strength", "MelvorBase:Defence", "MelvorBase:Ranged", "MelvorBase:Magic",
    };

    static readonly PropertyInfo? s_rngProp = typeof(Game).GetProperty("RNG", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    static readonly MethodInfo? s_musicHandler = typeof(CombatActionComponent).GetMethod("StateChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic);

    readonly Game _g;
    readonly CombatEntity _combat;
    readonly BankEntity _bank;
    readonly TimeAndWeatherEntity? _weather;
    readonly Xoshiro256StarStarRandom? _rng;

    // The copy as it was loaded, put back before every fight.
    readonly Dictionary<ExperienceComponent, double> _xpBase = new();
    readonly Dictionary<Item, int> _bankBase = new();
    readonly Dictionary<Currency, long> _walletBase = new();
    readonly Dictionary<EquipmentSlot, (Item Item, int Qty)> _gearBase = new();
    readonly Dictionary<string, string> _stanceBase = new();   // weapon type id -> stance id
    readonly Dictionary<ToolbeltSlot, (Item Item, int Qty)> _beltBase = new();
    readonly Dictionary<PrayerSlot, Prayer> _prayerBase = new();
    readonly List<(ActiveSlayerMaster Master, Enemy? Task, int Length, int Progress, bool Extended)> _slayerBase = new();
    static readonly PropertyInfo? s_taskProp = typeof(ActiveSlayerMaster).GetProperty(nameof(ActiveSlayerMaster.CurrentTask));
    static readonly PropertyInfo? s_lengthProp = typeof(ActiveSlayerMaster).GetProperty(nameof(ActiveSlayerMaster.TaskLength));
    static readonly PropertyInfo? s_progressProp = typeof(ActiveSlayerMaster).GetProperty(nameof(ActiveSlayerMaster.TaskProgress));
    static readonly PropertyInfo? s_extendedProp = typeof(ActiveSlayerMaster).GetProperty(nameof(ActiveSlayerMaster.IsTaskExtended));
    Item? _foodBase;
    MagicSpell? _spellBase;
    TimeSpan _timeBase;

    // The fight in progress: the handlers below count into it. Null between fights.
    Tally? _t;
    bool _quiet;   // our own changes to the bank, wallet and XP are not the fight's

    public int Fights { get; private set; }
    /// <summary>
    /// A fight changed something putting the copy back does not undo and that can change later fights: a pet, a
    /// Mastery Guild rank, a quest step, slayer task progress, potion charges. The fight itself is right (it is what
    /// would happen); the copy is let go after it.
    /// </summary>
    public bool Drifted { get; private set; }
    /// <summary>What made the copy drift, for the log.</summary>
    public string DriftedBy { get; private set; } = "";
    public double LoadSeconds { get; private set; }
    /// <summary>Why the copy could not be cut off from the game's music (fights are still right); "" when it was.</summary>
    public string MusicNote { get; private set; } = "";

    SimCopy(Game g)
    {
        _g = g;
        _combat = g.Entities.GetAllObjects().OfType<CombatEntity>().FirstOrDefault() ?? throw new InvalidOperationException("the copy has no combat");
        _bank = g.Entities.GetAllObjects().OfType<BankEntity>().FirstOrDefault() ?? throw new InvalidOperationException("the copy has no bank");
        _weather = g.Entities.GetAllObjects().OfType<TimeAndWeatherEntity>().FirstOrDefault();
        _rng = s_rngProp?.GetValue(g) as Xoshiro256StarStarRandom;
    }

    /// <summary>Loads a copy from the snapshot. Any thread; about a second.</summary>
    public static SimCopy Load(Snapshot snap)
    {
        var clock = Stopwatch.StartNew();
        var g = new Game();
        try
        {
            g.LoadForSave();
            using (var ms = new MemoryStream(snap.Bytes, writable: false))
            using (var reader = new SaveReader(ms, g.Data, g.Entities))
            {
                SaveHeader header = reader.Read<SaveHeader>();
                g.LoadSaveHeader(header);
                reader.ReadState(g);
            }
            var copy = new SimCopy(g);
            copy.Prepare();
            copy.LoadSeconds = clock.Elapsed.TotalSeconds;
            return copy;
        }
        catch
        {
            try { g.Dispose(); } catch { }
            throw;
        }
    }

    // ---- once, after loading ----

    void Prepare()
    {
        CutMusic();
        // The copy does nothing until a fight starts it.
        try { _combat.Action.TryStop(true); } catch { }
        foreach (var e in _g.LeveledEntities) _xpBase[e.Experience] = e.Experience.Xp;
        foreach (var st in _bank.Inventory.Stacks) if (st.Quantity > 0) _bankBase[st.Item] = _bankBase.GetValueOrDefault(st.Item) + st.Quantity;
        foreach (var (cur, stack) in _bank.Wallet.Stacks) _walletBase[cur] = _bank.Wallet.GetQuantity(cur);
        EquipmentComponent eq = _combat.Equipment;
        foreach (EquipmentSlot slot in eq.Config.EquipmentSlots)
            if (eq.TryGetActiveSlot(slot, out IActiveEquipmentSlot? a) && !a.IsEmpty && !a.IsOccupied)
                _gearBase[slot] = (a.Equipped.Item, a.Quantity);
        foreach (var w in Weapons(_g))
        {
            try { _stanceBase[w.Id] = _combat.Player.GetSelectedStance(w).Id; } catch { }
        }
        ToolbeltComponent belt = _combat.Toolbelt;
        foreach (ToolbeltSlot slot in belt.Config.ToolbeltSlots)
            if (belt.TryGetActiveSlot(slot, out IActiveToolbeltSlot? b) && b.Equipped != null)
                _beltBase[slot] = (b.Equipped.Item, b.Quantity);
        foreach (var (slot, active) in _combat.Prayer.ActiveSlots)
            if (active.Selected != null) _prayerBase[slot] = active.Selected.Data;
        if (_combat.SlayerTasks is { } tasks)
            foreach (ActiveSlayerMaster m in tasks.ActiveMasters.Values)
            {
                _slayerBase.Add((m, m.CurrentTask, m.TaskLength, m.TaskProgress, m.IsTaskExtended));
                // A finished task must not move the copy to another enemy in the middle of a fight.
                try { m.AutoSlayerEnabled = false; } catch { }
            }
        _foodBase = _combat.Food.SelectedFood?.Item;
        _spellBase = _combat.MagicSpells.SelectedSpell?.Data;
        if (_weather != null) _timeBase = _weather.TimeOfDay.CurrentTime;
        Hook();
    }

    static IEnumerable<WeaponType> Weapons(Game g)
    {
        try { return g.Data.GetDataRegistryOutput<WeaponType>().GetAllObjects().ToList(); }
        catch { return Array.Empty<WeaponType>(); }
    }

    /// <summary>
    /// The combat action tells the game's one music player which playlist to play whenever its state changes. A copy
    /// changing the music the player hears, from a background thread, would be wrong and can crash: take that
    /// handler off. Its load already set the same playlist the real game has.
    /// </summary>
    void CutMusic()
    {
        try
        {
            if (s_musicHandler == null) { MusicNote = "the game's music handler was not found"; return; }
            var d = (EventHandler<ValueChangedEventArgs<CombatActionState>>)Delegate.CreateDelegate(
                typeof(EventHandler<ValueChangedEventArgs<CombatActionState>>), _combat.Action, s_musicHandler);
            _combat.Action.StateChanged -= d;
        }
        catch (Exception e) { MusicNote = e.Message; }
    }

    // ---- counting ----

    sealed class Tally
    {
        public FightResult R = null!;
        public Slice Now = new();
        public double Hours;          // game hours fought so far, all slices
        public bool Unlimited;
        public bool Died;
        public int DeathsInARow;
        public Item? LostItem;
        public readonly Dictionary<Item, int> TopUp = new();          // used from the bank, to hand back
        public readonly Dictionary<Item, int> TakeBack = new();       // loot, taken out to keep the bank's room
        public readonly Dictionary<Item, int> AmmoBack = new();       // ammo fired, to put back in its slot
        public readonly Dictionary<Item, int> BeltBack = new();       // potions and other toolbelt items used up
        public readonly Dictionary<Currency, long> WalletBack = new(); // prayer points and other currency spent
    }

    void Hook()
    {
        _bank.Inventory.ItemQuantityChanged += (_, e) =>
        {
            if (_t == null || _quiet) return;
            int change = e.QuantityChange;
            if (change < 0)
            {
                Used(e.Item, -change);
                if (_t.Unlimited) _t.TopUp[e.Item] = _t.TopUp.GetValueOrDefault(e.Item) + -change;
            }
            else if (change > 0)
            {
                string id = e.Item.Id;
                _t.R.ItemsGained[id] = _t.R.ItemsGained.GetValueOrDefault(id) + change;
                _t.Now.LootValue += change * GpValue(e.Item);
                if (_t.Unlimited) _t.TakeBack[e.Item] = _t.TakeBack.GetValueOrDefault(e.Item) + change;
            }
        };
        _bank.Wallet.CurrencyQuantityChanged += (_, e) =>
        {
            if (_t == null || _quiet) return;
            long change = e.NewValue - e.OldValue;
            string id = e.Currency.Id;
            _t.R.Currencies[id] = _t.R.Currencies.GetValueOrDefault(id) + change;
            if (change > 0 && id == GpId) _t.Now.Gp += change;
            else if (change > 0 && id == SlayerCoinsId) _t.Now.SlayerCoins += change;
            else if (change < 0 && _t.Unlimited) _t.WalletBack[e.Currency] = _t.WalletBack.GetValueOrDefault(e.Currency) + -change;
        };
        _combat.Equipment.ItemConsumed += (_, e) => EquipmentUsed(e.Item);
        _combat.Equipment.AmmoConsumed += (_, e) => EquipmentUsed(e.Item);
        _combat.Toolbelt.ItemConsumed += (_, e) =>
        {
            if (_t == null || _quiet) return;
            Used(e.Item, 1);
            if (_t.Unlimited) _t.BeltBack[e.Item] = _t.BeltBack.GetValueOrDefault(e.Item) + 1;
        };
        foreach (var e in _g.LeveledEntities)
        {
            string id = e.Id;
            bool combat = s_combatSkills.Contains(id), style = s_styleSkills.Contains(id);
            e.Experience.XpChanged += (_, x) =>
            {
                if (_t == null || _quiet) return;
                double gained = x.NewValue - x.OldValue;
                if (gained <= 0) return;
                _t.R.XpBySkill[id] = _t.R.XpBySkill.GetValueOrDefault(id) + gained;
                _t.Now.Xp += gained;
                if (combat) _t.Now.CombatXp += gained;
                if (style) _t.Now.StyleXp += gained;
            };
        }
        _combat.Enemy.Killed += (_, _) => { if (_t != null) { _t.Now.Kills++; _t.DeathsInARow = 0; } };
        _combat.Areas.DungeonCompleted += (_, _) => { if (_t != null) _t.Now.Runs++; };
        _combat.Food.FoodEaten += (_, e) => { if (_t != null) { _t.Now.Eaten += e.Quantity; _t.Now.Healed += e.Healing; } };
        _combat.Player.Health.Damaged += (_, e) =>
        {
            if (_t == null) return;
            _t.Now.DamageTaken += e.Amount;
            if (e.Amount > _t.R.BiggestHit) _t.R.BiggestHit = e.Amount;
            ICharacterHealth h = _combat.Player.Health;
            if (h.Max > 0) _t.R.LowestHp = Math.Min(_t.R.LowestHp, Math.Max(0, (double)h.Current / h.Max));
        };
        WatchDrift();
        _combat.Action.PlayerDied += (_, e) =>
        {
            if (_t == null) return;
            _t.Now.Deaths++;
            _t.DeathsInARow++;
            if (double.IsNaN(_t.R.FirstDeath)) _t.R.FirstDeath = _t.Hours;
            _t.Died = true;
            _t.LostItem = e.LostItem?.Item;
            _t.R.LowestHp = 0;
        };
    }

    // Component type name, and the events of it that mean the copy no longer matches the snapshot.
    static readonly (string Type, string[] Events)[] s_drift =
    {
        ("MasteryGuildComponent", new[] { "CurrentRankChanged" }),
        ("PetsComponent", new[] { "PetUnlocked" }),
        ("QuestsComponent", new[] { "QuestStepCompleted", "QuestCompleted" }),
    };

    sealed class Thunk(Action act)
    {
        public void Invoke(object? sender, EventArgs e) => act();
    }

    void WatchDrift()
    {
        MethodInfo invoke = typeof(Thunk).GetMethod(nameof(Thunk.Invoke))!;
        foreach (GameEntity ent in _g.Entities.GetAllObjects())
            foreach (GameComponent comp in ent.Components.Values)
            {
                string typeName = comp.GetType().Name;
                foreach (var (type, events) in s_drift)
                {
                    if (type != typeName) continue;
                    foreach (string name in events)
                    {
                        EventInfo? ev = comp.GetType().GetEvent(name, BindingFlags.Instance | BindingFlags.Public);
                        if (ev?.EventHandlerType == null) continue;
                        string what = $"{typeName}.{name}";
                        try
                        {
                            // Bound as (object, EventArgs): a handler may take a base class of the event's own arguments.
                            Delegate d = Delegate.CreateDelegate(ev.EventHandlerType, new Thunk(() => { if (_t != null && !_quiet && !Drifted) { Drifted = true; DriftedBy = what; } }), invoke);
                            ev.AddEventHandler(comp, d);
                        }
                        catch { }
                    }
                }
            }
    }

    void Used(Item item, int qty)
    {
        if (_t == null) return;
        string id = item.Id;
        _t.R.ItemsUsed[id] = _t.R.ItemsUsed.GetValueOrDefault(id) + qty;
        _t.Now.SuppliesValue += qty * GpValue(item);
    }

    void EquipmentUsed(Item item)
    {
        if (_t == null || _quiet) return;
        Used(item, 1);
        if (_t.Unlimited) _t.AmmoBack[item] = _t.AmmoBack.GetValueOrDefault(item) + 1;
    }

    static double GpValue(Item item) =>
        item.SellsFor != null && item.SellsFor.Currency.Id == GpId ? item.SellsFor.Quantity : 0;

    // ---- one fight ----

    /// <summary>
    /// Fights <paramref name="target"/> with <paramref name="setup"/> for the options' time, on dice from
    /// <paramref name="seed"/>. The copy is put back the way it was loaded first, so fights never leak into each other.
    /// </summary>
    public FightResult Fight(Setup setup, Target target, FightOptions o, ulong seed, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        var r = new FightResult { Target = target, SetupKey = setup.Key, SetupName = setup.Name };
        try
        {
            Restore();
            Seed(seed);
            string problem = Apply(setup);
            if (problem.Length > 0) { r.Note = problem; r.SetupIncomplete = true; }
            int tps = Math.Max(1, Constants.TicksPerSecond);
            if (o.AsTask && target.Kind == TargetKind.Enemy)
            {
                _quiet = true;
                try { string no = GiveTask(target); if (no.Length > 0) r.Note = (r.Note + "; " + no).TrimStart(';', ' '); }
                finally { _quiet = false; }
            }
            if (!Start(target, out string why)) { r.Failed = true; r.Note = why; return r; }
            _t = new Tally { R = r, Unlimited = setup.Unlimited };
            StockUp();
            Heal();

            const int slices = 10;
            double sliceHours = Math.Max(1.0 / 60, o.Hours / slices);
            long sliceTicks = Math.Max(CheckEvery, (long)(sliceHours * 3600 * tps));
            int planned = slices;
            for (int i = 0; i < planned && r.Stopped.Length == 0; i++)
            {
                RunSlice(sliceTicks, tps, target, setup, cancel);
                if (i == planned - 1 && o.Precision > 0 && r.Stopped.Length == 0)
                {
                    // Go on until the main numbers are as sure as asked, in slices of the same length.
                    double need = r.HoursFor(o.Precision, new[] { Metric.StyleXp, Metric.Kills, Metric.Gold });
                    double want = Math.Min(o.MaxHours, r.Hours * need);
                    int more = (int)Math.Ceiling((want - r.Hours) / sliceHours - 1e-9);
                    if (more > 0) planned += more;
                }
            }
            Fights++;
        }
        catch (OperationCanceledException) { r.Failed = true; r.Note = "Cancelled"; }
        catch (Exception e) { r.Failed = true; r.Note = "The fight failed: " + e.Message; }
        finally
        {
            _t = null;
            r.RealSeconds = clock.Elapsed.TotalSeconds;
        }
        return r;
    }

    void RunSlice(long ticks, int tps, Target target, Setup setup, CancellationToken cancel)
    {
        Tally t = _t!;
        t.Now = new Slice();
        long done = 0;
        while (done < ticks)
        {
            long n = Math.Min(CheckEvery, ticks - done);
            for (long i = 0; i < n; i++)
            {
                // Only what a fight needs advances: combat, and the time of day (light and darkness). Farming,
                // ranching and the other passive skills stay as they are, so their items never count as the fight's.
                _combat.Tick();
                _weather?.Tick();
            }
            done += n;
            double h = n / (double)tps / 3600;
            t.Now.Hours += h;
            t.Hours += h;
            if (cancel.IsCancellationRequested) throw new OperationCanceledException();
            Housekeeping(target, setup);
            if (t.R.Stopped.Length > 0) break;
        }
        t.R.Slices.Add(t.Now);
        t.R.Total.Add(t.Now);
    }

    /// <summary>Every <see cref="CheckEvery"/> ticks: hand supplies back, take loot out, and start again after a death.</summary>
    void Housekeeping(Target target, Setup setup)
    {
        Tally t = _t!;
        _quiet = true;
        try
        {
            foreach (var (item, qty) in t.TopUp) if (qty > 0) _bank.Inventory.AddQuantity(item, qty);
            t.TopUp.Clear();
            foreach (var (item, qty) in t.TakeBack) if (qty > 0) _bank.Inventory.RemoveQuantity(item, qty);
            t.TakeBack.Clear();
            foreach (var (item, qty) in t.AmmoBack) if (qty > 0) _combat.Equipment.TryAddQuantity(item, qty);
            t.AmmoBack.Clear();
            foreach (var (cur, qty) in t.WalletBack) if (qty > 0) _bank.Wallet.AddQuantity(cur, qty);
            t.WalletBack.Clear();
            foreach (var (item, qty) in t.BeltBack) if (qty > 0) _combat.Toolbelt.TryAddQuantity(item, qty);
            t.BeltBack.Clear();
        }
        finally { _quiet = false; }

        CombatActionComponent action = _combat.Action;
        if (action.IsPaused) action.Unpause();   // some enemies pause the fight when they appear (a boss's words)
        if (t.Died)
        {
            t.Died = false;
            if (t.DeathsInARow >= MaxDeathsInARow) { t.R.Stopped = $"Died {MaxDeathsInARow} times in a row without a kill"; return; }
            // The game takes an item on death and stops the fight. Put the setup back on, heal, and fight on.
            Apply(setup, gearOnly: true);
            Heal();
            if (!Start(target, out string why)) t.R.Stopped = why;
            return;
        }
        if (!action.IsStarted)
        {
            t.R.Stopped = t.Unlimited ? "The fight stopped by itself" : "Out of supplies: the fight stopped";
        }
    }

    // ---- setting up ----

    void Seed(ulong seed)
    {
        if (_rng == null) return;
        _rng.RestoreState(new Xoshiro256StarStarRandom(seed == 0 ? 1 : seed).GetState());
    }

    void Heal()
    {
        ICharacterHealth h = _combat.Player.Health;
        if (h.Current < h.Max) h.Set(h.Max);
    }

    bool Start(Target target, out string why)
    {
        why = "";
        CombatAreasComponent areas = _combat.Areas;
        BaseCombatArea? area = areas.ActiveAreas.Keys.FirstOrDefault(a => a.Id == target.Area);
        if (area == null) { why = "This area is not in the copy (the game changed?)"; return false; }
        if (target.Kind == TargetKind.Dungeon)
        {
            if (area is not Dungeon d) { why = "Not a dungeon"; return false; }
            areas.SelectDungeon(d);
        }
        else
        {
            if (area is not CombatArea ca) { why = "Not a combat area"; return false; }
            Enemy? enemy = ca.Enemies.FirstOrDefault(e => e.Id == target.Enemy);
            if (enemy == null) { why = "This enemy is not in its area in the copy"; return false; }
            areas.SelectEnemy(ca, enemy);
        }
        if (!_combat.Action.IsStarted && !_combat.Action.TryStart()) { why = "The game would not start this fight"; return false; }
        return true;
    }

    /// <summary>Puts the copy back the way it was loaded: combat stopped, XP, bank, wallet, gear, food, spell, time.</summary>
    void Restore()
    {
        _quiet = true;
        try
        {
            if (_combat.Action.IsStarted) _combat.Action.TryStop(true);
            foreach (var (xp, value) in _xpBase) if (xp.Xp != value) xp.SetXp(value);
            // The bank: every item back to its count, and anything new taken out.
            var now = new Dictionary<Item, int>();
            foreach (var st in _bank.Inventory.Stacks) if (st.Quantity > 0) now[st.Item] = now.GetValueOrDefault(st.Item) + st.Quantity;
            foreach (var (item, qty) in now)
            {
                int want = _bankBase.GetValueOrDefault(item);
                if (qty > want) _bank.Inventory.RemoveQuantity(item, qty - want);
            }
            foreach (var (item, want) in _bankBase)
            {
                int have = now.GetValueOrDefault(item);
                if (have < want) _bank.Inventory.AddQuantity(item, want - have, AddItemFlags.None);
            }
            foreach (var (cur, want) in _walletBase)
            {
                long have = _bank.Wallet.GetQuantity(cur);
                if (have > want) _bank.Wallet.RemoveQuantity(cur, have - want);
                else if (have < want) _bank.Wallet.AddQuantity(cur, want - have);
            }
            SetGear(_gearBase.ToDictionary(x => x.Key, x => ((Item?)x.Value.Item, x.Value.Qty)), new List<string>());
            foreach (var w in Weapons(_g))
                if (_stanceBase.TryGetValue(w.Id, out string? sid) && w.Stances.FirstOrDefault(s => s.Id == sid) is AttackStance st)
                    try { if (_combat.Player.GetSelectedStance(w).Id != sid) _combat.Player.SetSelectedStance(w, st); } catch { }
            try
            {
                if (_foodBase != null) { if (_combat.Food.SelectedFood?.Item != _foodBase) _combat.Food.SelectFood(_foodBase); }
                else if (_combat.Food.SelectedFood != null) _combat.Food.UnselectFood();
            }
            catch { }
            try { if (_spellBase != null && _combat.MagicSpells.SelectedSpell?.Data != _spellBase) _combat.MagicSpells.SelectSpell(_spellBase); }
            catch { }
            if (_weather != null) _weather.TimeOfDay.SetCurrentTime(_timeBase);
            SetBelt(_beltBase.ToDictionary(x => x.Key, x => ((Item?)x.Value.Item, x.Value.Qty)), new List<string>());
            SetPrayers(_combat.Prayer.ActiveSlots.Keys.ToDictionary(k => k, k => _prayerBase.GetValueOrDefault(k)), new List<string>());
            foreach (var b in _slayerBase) SetTask(b.Master, b.Task, b.Length, b.Progress, b.Extended);
            Heal();
        }
        finally { _quiet = false; }
    }

    /// <summary>A slayer master's task as given: through the game's own setters, so "on task" follows.</summary>
    static void SetTask(ActiveSlayerMaster m, Enemy? task, int length, int progress, bool extended)
    {
        try
        {
            if (m.CurrentTask != task) s_taskProp?.SetValue(m, task);
            if (m.TaskLength != length) s_lengthProp?.SetValue(m, length);
            if (m.TaskProgress != progress) s_progressProp?.SetValue(m, progress);
            if (m.IsTaskExtended != extended) s_extendedProp?.SetValue(m, extended);
        }
        catch { }
    }

    /// <summary>
    /// Gives the target enemy as a task that never ends, from the first slayer master whose areas have it. Returns
    /// why not, or "".
    /// </summary>
    string GiveTask(Target target)
    {
        if (_combat.SlayerTasks is not { } tasks) return "no slayer in this game";
        foreach (ActiveSlayerMaster m in tasks.ActiveMasters.Values)
            foreach (CombatArea area in m.Data.Areas)
                if (area.Id == target.Area && area.Enemies.FirstOrDefault(e => e.Id == target.Enemy) is Enemy enemy)
                {
                    SetTask(m, enemy, 1_000_000, 0, false);
                    return "";
                }
        return "no slayer master gives this enemy";
    }

    /// <summary>The combat toolbelt (potions and the like) holding exactly <paramref name="want"/>.</summary>
    void SetBelt(Dictionary<ToolbeltSlot, (Item? Item, int Qty)> want, List<string> problems)
    {
        ToolbeltComponent belt = _combat.Toolbelt;
        foreach (ToolbeltSlot slot in belt.Config.ToolbeltSlots)
        {
            if (!belt.TryGetActiveSlot(slot, out IActiveToolbeltSlot? a) || a.Equipped == null) continue;
            Item? w = want.TryGetValue(slot, out var x) ? x.Item : null;
            if (a.Equipped.Item != w) belt.TryUnequipItem(a.Equipped.Item);
        }
        foreach (var (slot, (item, qty)) in want)
        {
            if (item == null) continue;
            if (!belt.TryGetActiveSlot(slot, out IActiveToolbeltSlot? a)) { problems.Add($"{slot.DisplayName} is locked"); continue; }
            if (a.Equipped != null && a.Equipped.Item == item)
            {
                if (a.Quantity < qty) belt.TryAddQuantity(item, qty - a.Quantity);
                continue;
            }
            if (!belt.TryEquipItem(item, Math.Max(1, qty), slot)) problems.Add($"{item.DisplayName} can't go in the toolbelt");
        }
    }

    /// <summary>The prayer slots holding exactly <paramref name="want"/> (null empties a slot).</summary>
    void SetPrayers(Dictionary<PrayerSlot, Prayer?> want, List<string> problems)
    {
        CombatPrayerComponent pc = _combat.Prayer;
        foreach (var (slot, active) in pc.ActiveSlots)
        {
            Prayer? w = want.GetValueOrDefault(slot);
            if (active.Selected?.Data != w && active.Selected != null) active.DeselectPrayer();
        }
        foreach (var (slot, prayer) in want)
        {
            if (prayer == null || !pc.ActiveSlots.TryGetValue(slot, out ActivePrayerSlot? active) || active.Selected?.Data == prayer) continue;
            pc.SelectPrayerInSlot(prayer, slot);
            if (active.Selected?.Data != prayer) problems.Add($"{prayer.DisplayName} can't be used (locked, or its slot is)");
        }
    }

    /// <summary>Puts the setup on the copy (after <see cref="Restore"/>). Returns what could not be done, or "".</summary>
    string Apply(Setup s, bool gearOnly = false)
    {
        var problems = new List<string>();
        _quiet = true;
        try
        {
            if (!gearOnly)
                foreach (var (skill, level) in s.Levels)
                {
                    var e = _g.LeveledEntities.FirstOrDefault(x => x.Id == skill);
                    if (e == null) { problems.Add($"no skill {skill}"); continue; }
                    double xp = e.Experience.Table.GetXpForLevel(Math.Clamp(level, 1, Math.Max(1, e.Experience.LevelCap)));
                    if (Math.Abs(e.Experience.Xp - xp) > 0.5) e.Experience.SetXp(xp);
                }

            var want = _gearBase.ToDictionary(x => x.Key, x => ((Item?)x.Value.Item, x.Value.Qty));
            foreach (var (slotId, itemId) in s.Gear)
            {
                EquipmentSlot? slot = _combat.Equipment.Config.EquipmentSlots.FirstOrDefault(x => x.Id == slotId);
                if (slot == null) { problems.Add($"no slot {slotId}"); continue; }
                if (itemId.Length == 0) { want[slot] = (null, 0); continue; }
                if (!_g.Data.TryGetObject<Item>(itemId, out Item? item)) { problems.Add($"no item {itemId}"); continue; }
                bool same = _gearBase.TryGetValue(slot, out var b) && b.Item == item;
                want[slot] = (item, same ? b.Qty : 1);
            }
            SetGear(want, problems);
            if (gearOnly) return string.Join("; ", problems);

            if (s.Belt is { Count: > 0 })
            {
                var belt = _beltBase.ToDictionary(x => x.Key, x => ((Item?)x.Value.Item, x.Value.Qty));
                foreach (var (slotId, itemId) in s.Belt)
                {
                    ToolbeltSlot? slot = _combat.Toolbelt.Config.ToolbeltSlots.FirstOrDefault(x => x.Id == slotId);
                    if (slot == null) { problems.Add($"no toolbelt slot {slotId}"); continue; }
                    if (itemId.Length == 0) { belt[slot] = (null, 0); continue; }
                    if (!_g.Data.TryGetObject<Item>(itemId, out Item? item)) { problems.Add($"no item {itemId}"); continue; }
                    bool same = _beltBase.TryGetValue(slot, out var bb) && bb.Item == item;
                    belt[slot] = (item, same ? bb.Qty : Math.Max(1, s.Unlimited ? Pile : _bank.Inventory.GetQuantity(item)));
                }
                SetBelt(belt, problems);
            }
            if (s.Prayers is { Count: > 0 })
            {
                var prayers = _combat.Prayer.ActiveSlots.Keys.ToDictionary(k => k, k => _prayerBase.GetValueOrDefault(k));
                foreach (var (slotId, prayerId) in s.Prayers)
                {
                    PrayerSlot? slot = prayers.Keys.FirstOrDefault(x => x.Id == slotId);
                    if (slot == null) { problems.Add($"no prayer slot {slotId}"); continue; }
                    if (prayerId.Length == 0) { prayers[slot] = null; continue; }
                    if (_g.Data.TryGetObject<Prayer>(prayerId, out Prayer? pr)) prayers[slot] = pr;
                    else problems.Add($"no prayer {prayerId}");
                }
                SetPrayers(prayers, problems);
            }

            EquipmentComponent eq = _combat.Equipment;
            if (s.Stance.Length > 0)
            {
                WeaponType type = eq.CurrentWeapon.Weapon.Type;
                AttackStance? st = type.Stances.FirstOrDefault(x => x.Id == s.Stance);
                if (st != null) _combat.Player.SetSelectedStance(type, st);
                else problems.Add($"{type.DisplayName} has no stance {s.Stance}");
            }
            if (s.Spell.Length > 0)
            {
                if (_g.Data.TryGetObject<MagicSpell>(s.Spell, out MagicSpell? spell)) _combat.MagicSpells.SelectSpell(spell);
                else problems.Add($"no spell {s.Spell}");
            }
            if (s.Food.Length > 0)
            {
                if (_g.Data.TryGetObject<Item>(s.Food, out Item? food) && food.Capabilities.TryGet<FoodCapability>(out FoodCapability? _))
                {
                    if (s.Unlimited && _bank.Inventory.GetQuantity(food) < Stock) _bank.Inventory.AddQuantity(food, Stock - _bank.Inventory.GetQuantity(food), AddItemFlags.None);
                    _combat.Food.SelectFood(food);
                }
                else problems.Add($"not a food: {s.Food}");
            }
        }
        catch (Exception e) { problems.Add(e.Message); }
        finally { _quiet = false; }
        return string.Join("; ", problems);
    }

    /// <summary>
    /// Wears exactly <paramref name="want"/>: everything that differs comes off first, so a two-handed weapon and
    /// an offhand never block each other on the way. Gear is put on and taken off the copy directly, owned or not.
    /// </summary>
    void SetGear(Dictionary<EquipmentSlot, (Item? Item, int Qty)> want, List<string> problems)
    {
        EquipmentComponent eq = _combat.Equipment;
        foreach (EquipmentSlot slot in eq.Config.EquipmentSlots)
        {
            if (!eq.TryGetActiveSlot(slot, out IActiveEquipmentSlot? a) || a.IsEmpty || a.IsOccupied) continue;
            Item? w = want.TryGetValue(slot, out var x) ? x.Item : null;
            if (a.Equipped.Item != w) eq.TryUnequipItem(a.Equipped.Item);
        }
        foreach (var (slot, (item, qty)) in want)
        {
            if (item == null) continue;
            if (!eq.TryGetActiveSlot(slot, out IActiveEquipmentSlot? a)) { problems.Add($"{slot.DisplayName} is locked"); continue; }
            if (!a.IsEmpty && a.Equipped.Item == item)
            {
                if (a.Quantity < qty) eq.TryAddQuantity(item, qty - a.Quantity);
                continue;
            }
            if (!eq.TryEquipItem(item, Math.Max(1, qty), slot))
                problems.Add($"{item.DisplayName} can't go on (its requirements, or another item in the way)");
        }
    }

    /// <summary>Unlimited supplies: food and the spell's runes in the bank, a pile of ammo in its slot.</summary>
    void StockUp()
    {
        if (_t is not { Unlimited: true }) return;
        _quiet = true;
        try
        {
            IInventory bank = _bank.Inventory;
            void Ensure(Item item) { int have = bank.GetQuantity(item); if (have < Stock) bank.AddQuantity(item, Stock - have, AddItemFlags.None); }
            if (_combat.Food.SelectedFood is { } f) Ensure(f.Item);
            if (_combat.MagicSpells.SelectedSpell is { } sp) foreach (ItemQuantity rune in sp.RuneCosts) Ensure(rune.Item);
            EquipmentComponent eq = _combat.Equipment;
            foreach (EquipmentSlot slot in eq.Config.EquipmentSlots)
                if (eq.TryGetActiveSlot(slot, out IActiveEquipmentSlot? a) && !a.IsEmpty && !a.IsOccupied
                    && a.Equipped.Equipment.CanEquipQuantity && a.Quantity < Pile)
                    eq.TryAddQuantity(a.Equipped.Item, Pile - a.Quantity);
            ToolbeltComponent belt = _combat.Toolbelt;
            foreach (ToolbeltSlot slot in belt.Config.ToolbeltSlots)
                if (belt.TryGetActiveSlot(slot, out IActiveToolbeltSlot? b) && b.Equipped != null && b.Equipped.Toolbelt.CanEquipQuantity && b.Quantity < Pile)
                    belt.TryAddQuantity(b.Equipped.Item, Pile - b.Quantity);
        }
        finally { _quiet = false; }
    }

    /// <summary>
    /// The game's own numbers for each setup against the target, read without fighting: the copy starts the fight,
    /// waits for the enemy, then puts each setup on and reads hit chances, hits and attack speed. Milliseconds a setup.
    /// </summary>
    public List<StatLine> Probe(IReadOnlyList<Setup> setups, Target target, CancellationToken cancel)
    {
        var lines = new List<StatLine>();
        try
        {
            Restore();
            if (!Start(target, out string why)) { lines.AddRange(setups.Select(s => new StatLine { SetupKey = s.Key, Note = why })); return lines; }
            int tps = Math.Max(1, Constants.TicksPerSecond);
            // Until an enemy is there to be measured against (spawning takes a few seconds).
            for (int i = 0; i < 60 * tps && _combat.Player.TargetStats == null; i++) { _combat.Tick(); if (i % 256 == 0) cancel.ThrowIfCancellationRequested(); }
            foreach (Setup s in setups)
            {
                cancel.ThrowIfCancellationRequested();
                var line = new StatLine { SetupKey = s.Key };
                _quiet = true;
                try { foreach (var (xp, value) in _xpBase) if (xp.Xp != value) xp.SetXp(value); }
                finally { _quiet = false; }
                string problem = Apply(s);
                if (problem.Length > 0) line.Note = problem;
                try
                {
                    var st = _combat.Player.Stats;
                    line.Accuracy = st.AccuracyRating.Value;
                    line.MaxHit = st.MaxHit.Value;
                    line.MinHit = st.MinHit.Value;
                    line.Interval = st.AttackInterval.Value;
                    line.MaxHp = st.MaxHitpoints.Value;
                    line.Armour = st.Armour.Value;
                    line.Crit = st.CriticalHitChance.Value;
                    line.Lifesteal = st.Lifesteal.Value;
                    try { line.Evasion = st.EvasionRatings.Dict.Values.Select(v => (double)v.Value).DefaultIfEmpty(0).Max(); } catch { }
                    line.HitChance = _combat.Player.TargetStats?.HitChance.Value ?? 0;
                    line.EnemyHitChance = _combat.Enemy.TargetStats?.HitChance.Value ?? 0;
                    line.Ok = problem.Length == 0;
                }
                catch (Exception e) { line.Note = e.Message; }
                lines.Add(line);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { lines.AddRange(setups.Skip(lines.Count).Select(s => new StatLine { SetupKey = s.Key, Note = e.Message })); }
        return lines;
    }

    public void Dispose()
    {
        _t = null;
        try { _g.Dispose(); } catch { }
    }
}
