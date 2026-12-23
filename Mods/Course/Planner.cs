using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.Toolbelt.Conditions;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Entities;

namespace Astrolabe.Course;

/// <summary>
/// Per-hour rates for every action, published by the Astrolabe wiki build (plan.json). Downloaded once a day and
/// cached in the mod folder, so the planner keeps working offline.
/// </summary>
sealed class PlanData
{
    public const string Url = "https://astrolabe-melvor.github.io/plan.json";

    public sealed record Rate(string Id, string Skill, string Name, int Level, double Sec, double Xp,
        List<(string Item, double PerHour)> Out, List<(string Item, double PerHour)> In)
    {
        /// <summary>How much of one action the game counts as done, as a Times goal counts it: a felled tree or a broken
        /// rock per hit, a thieving target got through its last stage per attempt (your live rates); 1 for plan.json's
        /// rates.</summary>
        public double Done { get; init; } = 1;

        /// <summary>What one action of <see cref="In"/>'s items needs and uses, where known. Without it only the
        /// per-hour averages are known, and plans use those.</summary>
        public List<Use> Uses { get; init; } = new();

        /// <summary>The actions one of its actions is, where it is a batch: Herblore's bottles, with
        /// <see cref="Sec"/> and <see cref="Uses"/> a whole batch's (your live rates). 1 elsewhere.</summary>
        public int Batch { get; init; } = 1;

        /// <summary>The doubling chance's factor in <see cref="Out"/> (1.1 for 10%), where it is known: a live
        /// Herblore rate. 1 elsewhere.</summary>
        public double Doubling { get; init; } = 1;

        /// <summary>How many of <paramref name="item"/> one batch makes when nothing doubles (0 when the action is no
        /// batch): what its bottles are sure to make, so a step to whole batches of it ends in its last batch.</summary>
        public double PerBatch(string item) => Batch <= 1 || Doubling <= 0 ? 0
            : Math.Round(Out.Where(x => x.Item == item).Sum(x => x.PerHour) * Sec / 3600 / Doubling, 3);

        /// <summary>
        /// How many of <paramref name="item"/> to make so that <paramref name="make"/> are made in whole batches: once a
        /// batch has brewed, all of its bottles are worth filling, and stopping after the first throws the brewing of
        /// the rest away. <paramref name="make"/> itself when the action is no batch.
        /// </summary>
        public double Whole(string item, double make)
        {
            double perBatch = PerBatch(item);
            if (make <= 0 || perBatch <= 0) return make;
            return Math.Ceiling(make / perBatch - 1e-9) * perBatch;
        }

        /// <summary>
        /// How many of <paramref name="input"/> making <paramref name="make"/> of an output (made at
        /// <paramref name="outPerHour"/>) takes. Every action needs its whole recipe in the bank to start, so this is
        /// one whole recipe and the average use for each action after it, the actions rounded up: a cowl from 5
        /// leather needs 5 though preservation makes the average 4. Without <see cref="Uses"/> for it, the average.
        /// </summary>
        public double Needs(string input, double make, double outPerHour)
        {
            if (make <= 0 || outPerHour <= 0) return 0;
            double average = make * In.Where(x => x.Item == input).Sum(x => x.PerHour) / outPerHour;
            Use? use = Uses.FirstOrDefault(u => u.Item == input);
            if (use == null || use.Start <= 0 || use.PerAction <= 0) return average;
            double actions = Math.Ceiling(average / use.PerAction - 1e-9);
            return use.Start + Math.Max(0, actions - 1) * use.PerAction;
        }
    }

    /// <summary>An ingredient of one action: how many it needs in the bank to start, and how many it uses on average
    /// (fewer with preservation).</summary>
    public sealed record Use(string Item, int Start, double PerAction);

    public string GameVersion { get; private set; } = "";
    public Dictionary<string, string> Items { get; } = new();
    public List<Rate> Rates { get; } = new();

    static PlanData? s_data;
    /// <summary>The data if it has been loaded, without starting a download. Your live rates for the making and gathering skills are
    /// put over it (<see cref="LiveRates"/>).</summary>
    public static PlanData? Loaded => Live(s_data);
    static Task? s_loading;
    public static string State { get; private set; } = "not loaded";

    /// <summary>Astrolabe Tools, when it runs on this PC, serves the same data with your own rates.</summary>
    public const string ToolsUrl = "http://127.0.0.1:5320/api/plan";

    /// <summary>Where the loaded rates came from, for the planner's note.</summary>
    public static string Source { get; private set; } = "";
    static DateTime s_loadedAt;

    static Action<string> s_log = _ => { };

    static PlanData? Live(PlanData? d)
    {
        if (d != null) LiveRates.Apply(d, Astrolabe.UI.KitGame.Current, s_log);
        return d;
    }

    /// <summary>The data if it is ready; starts loading it otherwise. Refreshed in the background. Your live rates for
    /// the making and gathering skills are put over it (<see cref="LiveRates"/>).</summary>
    public static PlanData? Get(string folder, Action<string> log)
    {
        s_log = log;
        return Live(Fetch(folder, log));
    }

    static PlanData? Fetch(string folder, Action<string> log)
    {
        if (s_loading != null && !s_loading.IsCompleted) return s_data;
        string file = Path.Combine(folder, "plan.json");
        if (s_data == null && File.Exists(file)) { s_data = Parse(File.ReadAllText(file), log); Source = "base game rates"; }

        // Your own rates from Astrolabe Tools change as you play: look again every 5 minutes. The wiki copy is
        // refreshed once a day.
        bool fromTools = Source.StartsWith("your");
        // Not loaded yet: try again a minute after a failed attempt, not on every call.
        bool due = DateTime.UtcNow - s_loadedAt > (s_data == null ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(fromTools ? 5 : 30));
        if (!due) return s_data;
        s_loadedAt = DateTime.UtcNow;
        bool wikiStale = !File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(1);
        s_loading = Task.Run(async () =>
        {
            // Set before the first request: HttpClient refuses changes once it has sent one.
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            try
            {
                State = "asking Astrolabe Tools";
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(2));
                string json = await http.GetStringAsync(ToolsUrl, cts.Token);
                PlanData? mine = Parse(json, log);
                if (mine != null)
                {
                    s_data = mine;
                    Source = json.Contains("\"personal\":true") ? "your rates (gear, upgrades, mastery) from Astrolabe Tools" : "base game rates from Astrolabe Tools";
                    State = "ready";
                    return;
                }
            }
            catch { /* Tools not running: fall back to the wiki's data */ }
            // Tools stopped since its rates were loaded: go back to the wiki's copy instead of keeping its (old) rates
            // under the label "your rates" until the game restarts.
            if (Source.Contains("Astrolabe Tools") && File.Exists(file) && Parse(File.ReadAllText(file), log) is { } copy)
            {
                s_data = copy;
                Source = "base game rates";
                log("Astrolabe Tools isn't answering: the planner uses the base game rates again.");
            }
            if (!wikiStale && s_data != null && !Source.Contains("Astrolabe Tools")) { State = "ready"; return; }
            try
            {
                State = "downloading";
                string json = await http.GetStringAsync(Url);
                PlanData? fresh = Parse(json, log);
                if (fresh != null) { File.WriteAllText(file, json); s_data = fresh; Source = "base game rates"; }
                State = s_data != null ? "ready" : "download failed";
            }
            catch (Exception e) { State = s_data != null ? "ready (offline copy)" : "could not download: " + e.Message; log("plan.json: " + e.Message); }
        });
        return s_data;
    }

    /// <summary>Reads plan.json (or Astrolabe Tools' copy); null, with a log line, when it can't.</summary>
    internal static PlanData? Parse(string json, Action<string> log)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            var d = new PlanData();
            JsonElement root = doc.RootElement;
            d.GameVersion = root.TryGetProperty("gameVersion", out var v) ? v.GetString() ?? "" : "";
            bool personal = root.TryGetProperty("personal", out var p0) && p0.ValueKind == JsonValueKind.True;
            foreach (JsonProperty p in root.GetProperty("items").EnumerateObject()) d.Items[p.Name] = p.Value.GetString() ?? p.Name;
            foreach (JsonElement r in root.GetProperty("rates").EnumerateArray())
            {
                static List<(string, double)> Pairs(JsonElement e) =>
                    e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Select(x => (x[0].GetString() ?? "", x[1].GetDouble())).ToList() : new();
                string skill = r.GetProperty("skill").GetString() ?? "";
                var input = Pairs(r.GetProperty("in"));
                // Bait only speeds Fishing and Hunting up; the planner does not make you produce it.
                if (skill is "Fishing" or "Hunting") input.RemoveAll(x => x.Item1.EndsWith("Bait"));
                double seconds = r.TryGetProperty("sec", out var sec) && sec.ValueKind == JsonValueKind.Number ? sec.GetDouble() : 0;
                d.Rates.Add(new Rate(r.GetProperty("id").GetString() ?? "", skill, r.GetProperty("name").GetString() ?? "",
                    r.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetInt32() : 1,
                    seconds,
                    r.TryGetProperty("xp", out var xp) && xp.ValueKind == JsonValueKind.Number ? xp.GetDouble() : 0,
                    Pairs(r.GetProperty("out")), input)
                { Uses = personal ? new() : Recipe(input, seconds) });
            }
            return d;
        }
        catch (Exception e) { log("plan.json unreadable: " + e.Message); return null; }
    }

    /// <summary>
    /// What one action needs, from base rates: per hour x seconds per action, when that is a whole number for every
    /// input (plan.json rounds per-hour numbers, so within 0.01). Base rates have no preservation, so that is the
    /// recipe. Herblore's seconds are a whole batch of bottles, so its recipe is a batch's, and plans make whole
    /// batches: once a batch has brewed, all of its bottles are worth filling. Not a whole number (Hunting's traps,
    /// Agility's arena tickets): an average, not a recipe, so none.
    /// </summary>
    static List<Use> Recipe(List<(string Item, double PerHour)> input, double seconds)
    {
        if (seconds <= 0) return new();
        var uses = new List<Use>();
        foreach (var (item, perHour) in input)
        {
            double each = perHour * seconds / 3600;
            if (Math.Round(each) < 1 || Math.Abs(each - Math.Round(each)) > 0.01) return new();
            uses.Add(new Use(item, (int)Math.Round(each), Math.Round(each)));
        }
        return uses;
    }
}

/// <summary>One line of a plan: gather or make an item, or bring it yourself.</summary>
sealed class PlanLine
{
    public string Item = "", ItemName = "";
    public double Need;              // how many to make for this plan
    public int Have;                 // in the bank now
    public int Target;               // "until the bank holds"
    public double Hours;
    public PlanData.Rate? Rate;      // null: no action makes it (bring it yourself)
    public double PerBatch;          // made in whole batches of this many (Herblore); 0: not a batch
    public ActionRef? Action;
    public int LevelNeeded;          // above your level: level up first
    public List<Step>? Unlock;       // the action isn't open yet: these steps open it (levels, an Astrology observation)
    public string Problem = "";      // why this line can't run as is
    public bool Drop;                // no skill makes it: a monster drops it (Action is that fight)
    public string Shop = "";         // no skill makes it: bought from the shop (purchase id)
    public string Cost = "";         // shop: what the packs cost in all
    public string Box = "", BoxName = "";   // no skill makes it: opened from this chest or pack (full item id)
    public bool Gold;                // the "earn GP for the shop" line (Item is GoldLine)
}

/// <summary>Works out the steps to get an item: the cheapest action for it, then the same for its ingredients.</summary>
sealed class Planner
{
    readonly PlanData _data;
    readonly Game _game;
    readonly Dictionary<string, int> _levels = new();
    readonly Dictionary<string, int> _bank = new();
    Dictionary<string, double> _costNow = new(), _costAny = new();
    readonly Dictionary<string, double> _used = new();   // bank stock this plan already uses
    readonly Dictionary<string, double> _shopHours = new();
    /// <summary>A rough GP rate to turn shop prices into play time when comparing ways to get an item.</summary>
    const double GpPerHour = 100_000;

    /// <summary>Self-funded: gather every ingredient (none taken from the bank).</summary>
    readonly bool _self;
    /// <summary>Items no skill makes can be bought from the shop with GP (the GP earned first).</summary>
    readonly bool _buy;

    /// <summary>Ways to get things the plan must not use (see <see cref="AvoidKinds"/>): a skill's name (Thieving),
    /// Combat (monster drops), Shops, Chests (chests, packs and clumps).</summary>
    readonly HashSet<string> _avoid;

    /// <summary>The "Avoid" choices of Plan an item: (key, label).</summary>
    public static readonly (string Key, string Label)[] AvoidKinds =
    {
        ("Thieving", "Thieving"), ("Combat", "Combat drops"), ("Shops", "Shops"), ("Chests", "Chests and packs"),
    };

    bool Avoided(PlanData.Rate r) => _avoid.Contains(r.Skill) || _avoid.Contains(Local(r.Skill));

    /// <param name="buy">Buy what no skill makes; by default only when not self-funded.</param>
    /// <param name="avoid">Ways not to use (see <see cref="AvoidKinds"/>).</param>
    public Planner(PlanData data, Game game, bool selfFunded = false, bool? buy = null, IEnumerable<string>? avoid = null)
    {
        _data = data;
        _game = game;
        _self = selfFunded;
        _avoid = new HashSet<string>(avoid ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        _buy = (buy ?? !selfFunded) && !_avoid.Contains("Shops");
        foreach (GameEntity e in game.Entities.GetAllObjects())
        {
            ExperienceComponent? xp = e.Components.Values.OfType<ExperienceComponent>().FirstOrDefault();
            if (xp != null) _levels[Local(e.Id)] = xp.Level;
        }
        // Shop items bought with GP count as ingredients worth their price in play time, so actions that use them
        // (arena runs need Arena Entry Tickets) are not dropped as impossible.
        if (_buy) foreach (var (item, gp) in ShopSource.GpPrices(game)) _shopHours[item] = gp / GpPerHour;
        _costNow = Costs(anyLevel: false);
        _costAny = Costs(anyLevel: true);
    }

    static string Local(string id) => id.Contains(':') ? id[(id.LastIndexOf(':') + 1)..] : id;

    int Level(string skill) => _levels.TryGetValue(skill, out int l) ? l : 1;

    readonly Dictionary<string, bool> _closed = new();

    /// <summary>
    /// The rate's action is shut for a reason the plan can't train past: a place not discovered yet (Moonlit Stream
    /// needs an Astrology observation), a quest, another skill's level, a toolbelt item the bank doesn't have. Its own
    /// skill's level doesn't count: the plan adds a "train to level N" step for that.
    /// </summary>
    bool Closed(PlanData.Rate r)
    {
        if (_closed.TryGetValue(r.Id, out bool c)) return c;
        ActionChoice? a = ChoiceOf(r);
        return _closed[r.Id] = a?.Key != null && ClosedBeyondLevel(a, r.Skill);
    }

    bool ClosedBeyondLevel(ActionChoice a, string skill)
    {
        try
        {
            foreach (ConditionGroup g in Catalog.Groups(_game, a.Ref))
                foreach (List<Condition> run in Opener.Runs(g))
                {
                    if (run.Any(c => c.IsMet)) continue;
                    // Its own skill's level is trained by the plan; a toolbelt item the bank has is put on by the step.
                    if (run.Any(c => c is LevelCondition lc && Local(lc.Component.Entity.Id) == skill)) continue;
                    if (run.Any(c => c is ToolbeltItemEquippedCondition t && Queue.BankCount(_game, t.Item.Id) > 0)) continue;
                    return true;
                }
        }
        catch { return true; }
        return false;
    }

    readonly Dictionary<string, List<Step>?> _opens = new();

    /// <summary>The steps that open the rate's action (see <see cref="Opener"/>), or null when that can't be planned.</summary>
    List<Step>? Unlock(PlanData.Rate r)
    {
        if (_opens.TryGetValue(r.Id, out var hit)) return hit;
        return _opens[r.Id] = ToAction(r) is ActionRef a ? Opener.Steps(_game, a) : null;
    }

    int Bank(string item)
    {
        if (_bank.TryGetValue(item, out int n)) return n;
        string? full = Catalog.Items(_game).Select(i => i.Id).FirstOrDefault(id => Local(id) == item);
        return _bank[item] = full == null ? 0 : Queue.BankCount(_game, full);
    }

    // Hours of play per unit of each item (gathering counted in), found by relaxing until nothing improves.
    Dictionary<string, double> Costs(bool anyLevel)
    {
        var cost = new Dictionary<string, double>(_shopHours);
        double InCost(List<(string Item, double PerHour)> ins) =>
            ins.Sum(x => x.PerHour * (cost.TryGetValue(x.Item, out double c) ? c : double.PositiveInfinity));
        for (int pass = 0; pass < 12; pass++)
        {
            bool changed = false;
            foreach (var r in _data.Rates)
            {
                if (!anyLevel && r.Level > Level(r.Skill)) continue;
                // Shut actions count only at "any level", and only when the plan can open them (Moonlight Minnow
                // is cooked from fish caught at a spot found through Astrology).
                if (Closed(r) && (!anyLevel || Unlock(r) == null)) continue;
                if (Avoided(r)) continue;
                double ic = InCost(r.In);
                if (double.IsInfinity(ic)) continue;
                foreach (var (item, perHour) in r.Out)
                {
                    if (perHour <= 0) continue;
                    double h = (1 + ic) / perHour;
                    if (h < (cost.TryGetValue(item, out double old) ? old : double.PositiveInfinity) - 1e-12) { cost[item] = h; changed = true; }
                }
            }
            // Chests, packs and clumps: opening is instant, so an item costs its box's hours over what one open gives.
            if (!_avoid.Contains("Chests"))
            foreach (var (item, box, per) in Containers.All(_game))
                if (cost.TryGetValue(box, out double bh) && bh / per < (cost.TryGetValue(item, out double old) ? old : double.PositiveInfinity) - 1e-12)
                { cost[item] = bh / per; changed = true; }
            if (!changed) break;
        }
        return cost;
    }

    /// <summary>
    /// Hours of play to gather what one hour of <paramref name="r"/> uses, with what you can do now. Infinity when
    /// something it needs can't be made at your levels. 0 for actions that use nothing.
    /// </summary>
    public double InputHours(PlanData.Rate r) =>
        r.In.Sum(x => x.PerHour * GatherHours(x.Item));

    /// <summary>Hours of play to get one of an item with what you can do now; infinity when you can't.</summary>
    public double GatherHours(string item) => _costNow.TryGetValue(item, out double c) ? c : double.PositiveInfinity;

    double UnitCost(string item) =>
        _costNow.TryGetValue(item, out double a) ? a : _costAny.TryGetValue(item, out double b) ? b : double.PositiveInfinity;

    /// <summary>The steps, ingredients first. <paramref name="more"/>: make N more; otherwise own N in total.</summary>
    public const string GoldLine = "*gp";

    /// <summary>A line's amount to make in whole batches where its action is one (<see cref="PlanData.Rate.Whole"/>).</summary>
    static double Whole(PlanLine l, double need) => l.Rate?.Whole(l.Item, need) ?? need;

    public List<PlanLine> Plan(string item, int amount, bool more)
    {
        var lines = new Dictionary<string, PlanLine>();
        var order = new List<string>();
        _used.Clear();
        int have = Bank(item);
        double need = more ? amount : Math.Max(0, amount - have);
        if (need > 0) Expand(item, need, lines, order, new HashSet<string>(), 0, root: true);

        foreach (PlanLine l in lines.Values)
        {
            if (l.Gold) { l.Have = (int)Math.Min(int.MaxValue, ShopSource.Gp(_game)); l.Target = (int)Math.Min(int.MaxValue, Math.Ceiling(l.Need)); continue; }
            l.Have = Bank(l.Item);
            l.PerBatch = l.Rate?.PerBatch(l.Item) ?? 0;
            l.Target = (int)Math.Ceiling(l.Have + Whole(l, l.Need));
            if (l.Item == item) l.Target = (int)Math.Ceiling(have + Whole(l, more ? amount : amount - have));
        }
        return order.Select(k => lines[k]).ToList();
    }

    /// <summary>
    /// Several items at once ("own N in total" each), sharing what they have in common: the steps for all of them,
    /// every line after the lines that make its ingredients.
    /// </summary>
    public List<PlanLine> PlanMany(IEnumerable<(string Item, int Target)> items)
    {
        var wants = items.ToList();
        var lines = new Dictionary<string, PlanLine>();
        var order = new List<string>();
        _used.Clear();
        foreach (var (item, kept) in SetAside(wants, Bank)) _used[item] = kept;
        foreach (var (item, target) in wants)
        {
            double need = Math.Max(0, target - Bank(item));
            if (need > 0) Expand(item, need, lines, order, new HashSet<string>(), 0, root: true);
        }
        foreach (PlanLine l in lines.Values)
        {
            l.Have = Bank(l.Item);
            l.PerBatch = l.Rate?.PerBatch(l.Item) ?? 0;
            l.Target = (int)Math.Ceiling(l.Have + Whole(l, l.Need));
        }
        // Ingredients first. Expanding a second item can move a shared ingredient after the first item's line.
        var sorted = new List<PlanLine>();
        var placed = new HashSet<string>();
        var left = order.Select(k => lines[k]).ToList();
        while (left.Count > 0)
        {
            PlanLine next = left.FirstOrDefault(l => l.Rate == null || l.Rate.In.All(i => !lines.ContainsKey(i.Item) || placed.Contains(i.Item))) ?? left[0];
            sorted.Add(next);
            placed.Add(next.Item);
            left.Remove(next);
        }
        return sorted;
    }

    /// <summary>What the bank holds of the items wanted, up to their targets: not to be used up making one another (an
    /// Ironsteel Spike Shield takes bars, and spikes made from bars).</summary>
    public static Dictionary<string, double> SetAside(IEnumerable<(string Item, int Target)> wants, Func<string, int> bank) =>
        wants.GroupBy(w => w.Item).ToDictionary(g => g.Key, g => (double)Math.Min(g.Max(w => w.Target), bank(g.Key)));

    void Expand(string item, double need, Dictionary<string, PlanLine> lines, List<string> order, HashSet<string> seen, int depth, bool root)
    {
        // Ingredients already in the bank are used first (the item asked for is always made in full). Self-funded
        // plans leave the bank alone and gather everything.
        if (!root && !_self)
        {
            double used = _used.TryGetValue(item, out double u) ? u : 0;
            double take = Math.Min(Math.Max(0, Bank(item) - used), need);
            _used[item] = used + take;
            need -= take;
        }
        if (need <= 0.0001 || depth > 8 || seen.Contains(item)) return;
        seen = new HashSet<string>(seen) { item };

        // Cheapest action you can do now; failing that, the cheapest at any level (flagged).
        PlanData.Rate? best = null, fallback = null;
        double bestH = double.PositiveInfinity, bestOut = 0, fallbackOut = 0;
        foreach (bool anyLevel in new[] { false, true })
        {
            foreach (var r in _data.Rates)
            {
                if (!anyLevel && r.Level > Level(r.Skill)) continue;
                if (Closed(r) || Avoided(r)) continue;
                double o = r.Out.FirstOrDefault(x => x.Item == item).PerHour;
                if (o <= 0) continue;
                double ic = r.In.Sum(x => x.PerHour * UnitCost(x.Item));
                double h = need * (1 + ic) / o;
                if (h < bestH) { best = r; bestH = h; bestOut = o; }
                // Makes it, but something it uses has no timed way to get it (Apples come from trees and drops):
                // still the way to go when nothing timed is left, its ingredients listed to bring or grow.
                else if (fallback == null) { fallback = r; fallbackOut = o; }
            }
            if (best != null) break;
        }

        if (!lines.TryGetValue(item, out PlanLine? line))
        {
            line = new PlanLine { Item = item, ItemName = _data.Items.TryGetValue(item, out string? n) ? n : item };
            lines[item] = line;
        }
        line.Need += need;

        if (best == null && !_avoid.Contains("Chests") && BoxFor(item) is { } opener)
        {
            // No skill makes it, but a chest or pack you can get gives it: get those, then open them.
            line.Box = opener.Box.Id;
            line.BoxName = opener.Box.DisplayName.ToString();
            line.Action ??= Containers.Ref(opener.Box);
            Expand(Local(opener.Box.Id), need / opener.Per, lines, order, seen, depth + 1, root: false);
            order.Remove(item);
            order.Add(item);   // after what gets the boxes
            return;
        }

        if (best == null && _buy && ShopSource.For(_game, item) is { } buy)
        {
            // No skill makes it, but the shop sells it: earn what it costs, then buy it.
            string full = buy.Provides.Items.First(i => Catalog.Local(i.Item.Id) == item).Item.Id;
            int per = Math.Max(1, ShopSource.PerPack(buy, full));
            int packs = (int)Math.Ceiling(need / per);
            line.Shop = buy.Id;
            if (line.ItemName == item) line.ItemName = buy.Provides.Items.First(i => i.Item.Id == full).Item.DisplayName.ToString();
            line.Action ??= ShopSource.Ref(buy);
            s_fullIds[item] = full;
            string needs = ShopSource.Needs(buy);
            if (needs.Length > 0) line.Problem = "the shop needs " + needs;
            var costs = new List<string>();
            foreach (var c in buy.Costs.Currencies)
            {
                long total = c.Quantity * packs;
                if (c.Currency.Id == ShopSource.Gold)
                {
                    costs.Add($"{total:N0} GP");
                    if (!lines.TryGetValue(GoldLine, out PlanLine? gold))
                    {
                        lines[GoldLine] = gold = new PlanLine { Item = GoldLine, ItemName = "GP", Gold = true,
                            Action = new ActionRef { Entity = Starter.AnyEntity, Target = Starter.GoldTarget, Label = "Most GP: any skill" } };
                        order.Add(GoldLine);   // before every shop line, so the GP is there when they buy
                    }
                    gold.Need += total;
                }
                else
                {
                    costs.Add($"{total:N0} {c.Currency.DisplayName}");
                    line.Problem = (line.Problem.Length > 0 ? line.Problem + "; " : "") + $"earn {total:N0} {c.Currency.DisplayName} yourself";
                }
            }
            foreach (var i in buy.Costs.Items)
            {
                costs.Add($"{(long)i.Quantity * packs:N0} {i.Item.DisplayName}");
                Expand(Catalog.Local(i.Item.Id), (double)i.Quantity * packs, lines, order, seen, depth + 1, root: false);
            }
            line.Cost = string.Join(", ", costs);
            order.Remove(item);
            order.Add(item);   // after what pays for it
            return;
        }

        // Only actions you haven't opened yet make it: open the one that makes it fastest (the unlock steps first).
        List<Step>? unlock = null;
        if (best == null)
            foreach (var r in _data.Rates)
            {
                double o = r.Out.FirstOrDefault(x => x.Item == item).PerHour;
                if (o <= 0 || !Closed(r) || Avoided(r)) continue;
                double ic = r.In.Sum(x => x.PerHour * UnitCost(x.Item));
                double h = need * (1 + ic) / o;
                if (h >= bestH || Unlock(r) is not { } way) continue;
                best = r; bestH = h; bestOut = o; unlock = way;
            }

        if (best == null && fallback != null) { best = fallback; bestOut = fallbackOut; }

        if (best == null && !_avoid.Contains("Combat") && Catalog.MonsterFor(_game, item) is ActionChoice monster)
        {
            // No skill makes it, but a monster drops it: fight that monster until the bank holds enough.
            line.Drop = true;
            line.Action ??= monster.Ref;
            if (monster.LockedNow) line.Problem = "that monster is locked for you now";
            if (!order.Contains(item)) order.Add(item);
            return;
        }
        if (best == null && _data.Rates.FirstOrDefault(r => r.Out.Any(x => x.Item == item && x.PerHour > 0) && Closed(r) && !Avoided(r)) is { } shut)
        {
            // Name what keeps it shut ("needs 300 Herblore Potion P1-A gained"), so the line says what to do.
            string why = ChoiceOf(shut) is { } shutChoice ? Catalog.Shut(_game, shutChoice.Ref) : "";
            line.Problem = $"only {shut.Name} makes this, and it isn't open for you yet" + (why.StartsWith("needs ") ? $": it {why}" : "");
            if (!order.Contains(item)) order.Add(item);
            return;
        }
        if (best == null && _avoid.Count > 0)
        {
            // Only a way the plan avoids gets it: say so instead of "bring it yourself".
            PlanData.Rate? skipped = _data.Rates.FirstOrDefault(r => r.Out.Any(x => x.Item == item && x.PerHour > 0) && Avoided(r));
            bool dropOnly = skipped == null && _avoid.Contains("Combat") && Catalog.MonsterFor(_game, item) != null;
            if (skipped != null || dropOnly)
            {
                line.Problem = skipped != null ? $"only {skipped.Skill} gets this, and the plan avoids it" : "only a monster drops this, and the plan avoids combat";
                if (!order.Contains(item)) order.Add(item);
                return;
            }
        }
        if (best == null)
        {
            line.Problem = "no action makes this: bring it yourself";
            if (!order.Contains(item)) order.Add(item);
            return;
        }
        line.Rate = best;
        if (unlock != null) line.Unlock = unlock;
        line.Hours += need / bestOut;
        line.Action ??= ToAction(best);
        if (best.Level > Level(best.Skill)) { line.LevelNeeded = best.Level; line.Problem = $"needs {best.Skill} level {best.Level}"; }
        if (line.Action == null && line.Problem.Length == 0) line.Problem = "action not found in this game version";

        foreach (var (input, _) in best.In)
            Expand(input, best.Needs(input, need, bestOut), lines, order, seen, depth + 1, root: false);

        order.Remove(item);
        order.Add(item);   // after its ingredients
    }

    public ActionRef? ToAction(PlanData.Rate r) => ChoiceOf(r)?.Ref;

    /// <summary>A chest or pack that gives the item and that you have or an open action gets, the most per open first.</summary>
    (GamesByMalcs.Melvor2.Data.Items.Item Box, double Per)? BoxFor(string item)
    {
        foreach (var (box, per) in Containers.For(_game, item))
        {
            string b = Local(box.Id);
            if (Bank(b) > 0 || _data.Rates.Any(r => !Closed(r) && r.Out.Any(o => o.Item == b && o.PerHour > 0))) return (box, per);
        }
        return null;
    }

    ActionChoice? ChoiceOf(PlanData.Rate r)
    {
        string local = r.Id.Contains(':') ? r.Id[(r.Id.IndexOf(':') + 1)..] : r.Id;
        // Most rates are "Skill:Action". Agility runs are "Agility:Course:Path": match the path, then the course.
        var parts = local.Split(':').Select(Local).Where(x => x.Length > 0).Reverse().ToList();
        foreach (SkillChoice s in Catalog.Skills(_game))
        {
            if (Local(s.Id) != r.Skill && s.Name != r.Skill) continue;
            ActionChoice? a = s.Actions.FirstOrDefault(x => Local(x.Ref.Target) == local);
            foreach (string p in parts) a ??= s.Actions.FirstOrDefault(x => Local(x.Ref.Target) == p);
            if (a != null) return a;
        }
        return null;
    }

    /// <summary>
    /// Turns plan lines into queue steps ("until the bank holds N"). A line that needs a higher level gets a
    /// "train the skill" step in front of it, so the queue levels up on the way.
    /// </summary>
    public List<Step> ToSteps(IEnumerable<PlanLine> lines)
    {
        var steps = new List<Step>();
        var trained = new Dictionary<string, Step>();
        // One training step per skill (raised to the highest level wanted), one study step per observation.
        void Add(Step u)
        {
            if (u.IsBest && u.Goal == Goal.Level)
            {
                string key = Local(u.Action.Entity);
                if (trained.TryGetValue(key, out Step? t)) t.Amount = Math.Max(t.Amount, u.Amount);
                else { Step c = u.Copy(); trained[key] = c; steps.Add(c); }
            }
            else if (!steps.Any(x => x.Goal == Goal.Observed && x.Item == u.Item)) steps.Add(u.Copy());
        }
        foreach (PlanLine l in lines)
        {
            if (l.Action == null) continue;
            if (l.Gold)
            {
                steps.Add(new Step { Action = l.Action, Goal = Goal.Gold, Amount = l.Target });
                continue;
            }
            if (l.Box.Length > 0)
            {
                // Open every one in the bank: the steps before it got them.
                steps.Add(new Step { Action = l.Action, Goal = Goal.BankCount, Amount = 0, Item = l.Box, ItemName = l.BoxName });
                continue;
            }
            if (l.Shop.Length > 0)
            {
                steps.Add(new Step { Action = l.Action, Goal = Goal.BankCount, Amount = l.Target, Item = FullId(l), ItemName = l.ItemName });
                continue;
            }
            foreach (Step u in l.Unlock ?? new List<Step>()) Add(u);
            if (l.LevelNeeded > 0 && l.Rate != null)
            {
                // With what opens the skill first, when nothing in it is open yet.
                // With no way found to train it, the make step still goes in: the queue names the level it needs, and
                // passes over it (with a History line) if the level isn't there when its turn comes.
                var train = Opener.Training(_game, l.Rate.Skill, l.LevelNeeded);
                if (train != null) foreach (Step u in train) Add(u);
            }
            steps.Add(new Step { Action = l.Action, Goal = Goal.BankCount, Amount = l.Target, Item = FullId(l), ItemName = l.ItemName });
        }
        return steps;
    }

    /// <summary>A "train this skill the fastest way until level N" step.</summary>
    public Step? TrainStep(string skillName, int level) => Opener.Train(_game, skillName, level);

    public static string FullIdOf(PlanLine l) => FullId(l);
    static string FullId(PlanLine l) => s_fullIds.TryGetValue(l.Item, out string? f) ? f : l.Item;
    static readonly Dictionary<string, string> s_fullIds = new();

    /// <summary>Maps the plan's short item ids to the game's ids (needed by bank goals).</summary>
    public void ResolveIds(IEnumerable<PlanLine> lines)
    {
        var all = Catalog.Items(_game);
        foreach (PlanLine l in lines)
        {
            string? full = all.Select(i => i.Id).FirstOrDefault(id => Local(id) == l.Item);
            if (full != null) s_fullIds[l.Item] = full;
        }
    }
}
