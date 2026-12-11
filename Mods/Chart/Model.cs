using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Astrolabe.Chart;

/// <summary>
/// What to fight with. Every field left empty means "as the character has it now", so a blank setup is the
/// character exactly as the snapshot took it. Ids are the game's own (namespaced) ids.
/// </summary>
public sealed class Setup
{
    public string Name { get; set; } = "As you are";
    /// <summary>Equipment slot id to item id. "" empties the slot. A slot not listed stays as worn.</summary>
    public Dictionary<string, string> Gear { get; set; } = new();
    /// <summary>Attack stance id for the weapon held; "" keeps the one the game remembers for that weapon type.</summary>
    public string Stance { get; set; } = "";
    /// <summary>Spell id; "" keeps the selected spell.</summary>
    public string Spell { get; set; } = "";
    /// <summary>Food item id; "" keeps the selected food.</summary>
    public string Food { get; set; } = "";
    /// <summary>Skill entity id to level, for "what if I had 70 Attack". Only raises or lowers those skills.</summary>
    public Dictionary<string, int> Levels { get; set; } = new();
    /// <summary>Prayer slot id to prayer id ("" empties the slot). A slot not listed stays as it is.</summary>
    public Dictionary<string, string> Prayers { get; set; } = new();
    /// <summary>Combat toolbelt slot id to item id (potions and the like; "" empties it). Not listed: as it is.</summary>
    public Dictionary<string, string> Belt { get; set; } = new();
    /// <summary>True: food, runes, ammo, potions and prayer points never run out (what is used is still counted).
    /// False: the bank as it is.</summary>
    public bool Unlimited { get; set; } = true;

    public Setup Copy() => new()
    {
        Name = Name, Gear = new(Gear), Stance = Stance, Spell = Spell, Food = Food, Levels = new(Levels),
        Prayers = new(Prayers ?? new()), Belt = new(Belt ?? new()), Unlimited = Unlimited,
    };

    /// <summary>Everything that changes a fight, as one string: equal setups give equal keys.</summary>
    public string Key
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var g in Gear.OrderBy(x => x.Key, StringComparer.Ordinal)) sb.Append(g.Key).Append('=').Append(g.Value).Append(';');
            sb.Append("|s=").Append(Stance).Append("|m=").Append(Spell).Append("|f=").Append(Food).Append("|u=").Append(Unlimited ? 1 : 0);
            foreach (var l in Levels.OrderBy(x => x.Key, StringComparer.Ordinal)) sb.Append('|').Append(l.Key).Append('=').Append(l.Value);
            foreach (var g in (Prayers ?? new()).OrderBy(x => x.Key, StringComparer.Ordinal)) sb.Append("|p:").Append(g.Key).Append('=').Append(g.Value);
            foreach (var g in (Belt ?? new()).OrderBy(x => x.Key, StringComparer.Ordinal)) sb.Append("|b:").Append(g.Key).Append('=').Append(g.Value);
            return sb.ToString();
        }
    }

    public bool IsBlank => Gear.Count == 0 && Stance == "" && Spell == "" && Food == "" && Levels.Count == 0
        && (Prayers?.Count ?? 0) == 0 && (Belt?.Count ?? 0) == 0;
}

public enum TargetKind { Enemy, Dungeon }

/// <summary>One fight: an enemy in an area, or a whole dungeon.</summary>
public sealed record Target(TargetKind Kind, string Area, string Enemy, string Name, string Group, int Order, bool Locked)
{
    public string Key => (Kind == TargetKind.Dungeon ? "d:" : "e:") + Area + "/" + Enemy;
    /// <summary>The enemy of the current slayer task, filled in when the list is read.</summary>
    public bool Task { get; init; }
    /// <summary>A slayer master can give this enemy as a task.</summary>
    public bool Slayer { get; init; }
}

/// <summary>How long and how sure a fight is run.</summary>
public sealed class FightOptions
{
    /// <summary>Game hours to fight (game time, not waiting time).</summary>
    public double Hours { get; set; } = 1;
    /// <summary>0: exactly Hours. Otherwise go on (up to MaxHours) until the main numbers are within this share (0.02 = 2%).</summary>
    public double Precision { get; set; }
    public double MaxHours { get; set; } = 12;
    /// <summary>Fight as if a slayer master gave this enemy as a task that never ends (slayer coins and XP for every kill).</summary>
    public bool AsTask { get; set; }
}

/// <summary>
/// The numbers the game itself works out for the player against an enemy, read off a copy without fighting: what
/// the prescreen compares and what the setup panel shows.
/// </summary>
public sealed class StatLine
{
    public string SetupKey { get; init; } = "";
    public bool Ok { get; set; }
    public string Note { get; set; } = "";
    public double Accuracy, MaxHit, MinHit, Interval, HitChance, EnemyHitChance, MaxHp, Armour, Crit, Lifesteal, Evasion;

    static double Share(double v) => v > 1 ? v / 100 : v;
    /// <summary>Damage a second by hits that land, from the game's own hit chance, hit range and attack interval.</summary>
    public double Dps => Interval > 0 ? Share(HitChance) * (MaxHit + MinHit) / 2 / (Interval > 50 ? Interval / 1000 : Interval) : 0;
    /// <summary>The enemy's chance to hit you, 0 to 1.</summary>
    public double Taken => Share(EnemyHitChance);
}

/// <summary>
/// What one stretch of a fight produced. A fight is cut into slices of equal game time; how much the slices differ
/// says how sure the whole is (batch means), with no assumption about the game's dice.
/// </summary>
public sealed class Slice
{
    public double Hours;
    public double Kills, Deaths, Runs, Xp, CombatXp, StyleXp, Gp, LootValue, SlayerCoins, Eaten, Healed, DamageTaken, SuppliesValue;
    /// <summary>Gold pieces picked up plus what the loot sells for.</summary>
    public double Gold => Gp + LootValue;
    /// <summary>Gold less what the food, runes, ammo and other supplies used would sell for.</summary>
    public double Profit => Gold - SuppliesValue;

    public void Add(Slice o)
    {
        Hours += o.Hours; Kills += o.Kills; Deaths += o.Deaths; Runs += o.Runs; Xp += o.Xp; CombatXp += o.CombatXp; StyleXp += o.StyleXp;
        Gp += o.Gp; LootValue += o.LootValue; SlayerCoins += o.SlayerCoins; Eaten += o.Eaten; Healed += o.Healed; DamageTaken += o.DamageTaken;
        SuppliesValue += o.SuppliesValue;
    }

    public double Get(Metric m) => m switch
    {
        Metric.Xp => Xp,
        Metric.CombatXp => CombatXp,
        Metric.StyleXp => StyleXp,
        Metric.Kills => Kills,
        Metric.Gold => Gold,
        Metric.Profit => Profit,
        Metric.SlayerCoins => SlayerCoins,
        Metric.Deaths => Deaths,
        Metric.Runs => Runs,
        Metric.Eaten => Eaten,
        Metric.DamageTaken => DamageTaken,
        _ => 0,
    };
}

/// <summary>The numbers a fight can be ranked by.</summary>
public enum Metric { StyleXp, CombatXp, Xp, Kills, Gold, Profit, SlayerCoins, Deaths, Runs, Eaten, DamageTaken }

/// <summary>A rate with its 95% range.</summary>
public readonly record struct Rate(double Value, double Low, double High)
{
    public double HalfWidth => (High - Low) / 2;
    /// <summary>Half the range as a share of the value (0.02 = ±2%); infinity when the value is 0.</summary>
    public double Relative => Value == 0 ? (HalfWidth == 0 ? 0 : double.PositiveInfinity) : HalfWidth / Math.Abs(Value);
}

public sealed class FightResult
{
    public Target Target { get; init; } = null!;
    public string SetupKey { get; init; } = "";
    public string SetupName { get; init; } = "";
    public bool Failed { get; set; }
    public string Note { get; set; } = "";
    /// <summary>Part of the setup could not be put on (requirements, a two-handed weapon and an offhand): the fight
    /// ran without it, so it is not the setup asked for.</summary>
    public bool SetupIncomplete { get; set; }
    public List<Slice> Slices { get; } = new();
    public Slice Total { get; } = new();
    /// <summary>XP by skill entity id, items gained and used by item id, currency by id: whole fight.</summary>
    public Dictionary<string, double> XpBySkill { get; } = new();
    public Dictionary<string, double> ItemsGained { get; } = new();
    public Dictionary<string, double> ItemsUsed { get; } = new();
    public Dictionary<string, double> Currencies { get; } = new();
    /// <summary>Lowest hitpoints seen, as a share of the maximum (1 = never hurt).</summary>
    public double LowestHp { get; set; } = 1;
    /// <summary>Biggest single hit taken.</summary>
    public int BiggestHit { get; set; }
    /// <summary>Game hours to the first death; NaN when there was none.</summary>
    public double FirstDeath { get; set; } = double.NaN;
    public double RealSeconds { get; set; }
    /// <summary>Stat lines from a stats probe (no fighting), one per setup asked, in order.</summary>
    public List<StatLine> Stats { get; } = new();
    /// <summary>Why the fight stopped early (out of supplies, could not start); "" when it ran its time.</summary>
    public string Stopped { get; set; } = "";
    public double Hours => Total.Hours;

    /// <summary>
    /// The per-hour rate of a metric with a 95% range from the slices (Student t, 9 degrees of freedom for 10 slices).
    /// A metric that came out 0 in every slice has no range. Deaths and other rare counts use an exact Poisson range
    /// when they were rare, since a few events cannot be told to a percent.
    /// </summary>
    public Rate RateOf(Metric m)
    {
        if (Total.Hours <= 0) return new Rate(0, 0, 0);
        double total = Total.Get(m);
        double rate = total / Total.Hours;
        bool counted = m is Metric.Deaths or Metric.Runs or Metric.Kills;
        if (counted && total < 30) return Poisson(total, Total.Hours);
        // The last slice of a fight that stopped early can be short; batch means want equal slices, so short ones are left out.
        double full = Slices.Count > 0 ? Slices.Max(s => s.Hours) : 0;
        var per = Slices.Where(s => s.Hours >= full * 0.999).Select(s => s.Get(m) / s.Hours).ToList();
        if (per.Count < 2) return new Rate(rate, rate, rate);
        double mean = per.Average();
        double variance = per.Sum(v => (v - mean) * (v - mean)) / (per.Count - 1);
        double half = TCritical(per.Count - 1) * Math.Sqrt(variance / per.Count);
        return new Rate(rate, Math.Max(0, rate - half), rate + half);
    }

    /// <summary>Exact 95% range for a count over a time (Garwood).</summary>
    static Rate Poisson(double count, double hours)
    {
        double lo = count <= 0 ? 0 : ChiSquareQuantile(0.025, 2 * count) / 2;
        double hi = ChiSquareQuantile(0.975, 2 * count + 2) / 2;
        return new Rate(count / hours, lo / hours, hi / hours);
    }

    static double TCritical(int df) => df switch
    {
        1 => 12.706, 2 => 4.303, 3 => 3.182, 4 => 2.776, 5 => 2.571, 6 => 2.447, 7 => 2.365, 8 => 2.306, 9 => 2.262,
        10 => 2.228, 11 => 2.201, 12 => 2.179, 13 => 2.160, 14 => 2.145, 15 => 2.131, 19 => 2.093, 29 => 2.045, _ => df < 20 ? 2.12 : df < 30 ? 2.06 : 1.96,
    };

    // Wilson-Hilferty: accurate to well under 1% for the degrees used here.
    static double ChiSquareQuantile(double p, double k)
    {
        if (k <= 0) return 0;
        double z = NormalQuantile(p);
        double a = 2.0 / (9.0 * k);
        double v = 1 - a + z * Math.Sqrt(a);
        return Math.Max(0, k * v * v * v);
    }

    // Acklam's rational approximation.
    static double NormalQuantile(double p)
    {
        double[] a = { -39.69683028665376, 220.9460984245205, -275.9285104469687, 138.3577518672690, -30.66479806614716, 2.506628277459239 };
        double[] b = { -54.47609879822406, 161.5858368580409, -155.6989798598866, 66.80131188771972, -13.28068155288572 };
        double[] c = { -0.007784894002430293, -0.3223964580411365, -2.400758277161838, -2.549732539343734, 4.374664141464968, 2.938163982698783 };
        double[] d = { 0.007784695709041462, 0.3224671290700398, 2.445134137142996, 3.754408661907416 };
        if (p < 0.02425)
        {
            double q = Math.Sqrt(-2 * Math.Log(p));
            return (((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
        }
        if (p > 1 - 0.02425)
        {
            double q = Math.Sqrt(-2 * Math.Log(1 - p));
            return -(((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
        }
        double r = p - 0.5, s = r * r;
        return (((((a[0] * s + a[1]) * s + a[2]) * s + a[3]) * s + a[4]) * s + a[5]) * r / (((((b[0] * s + b[1]) * s + b[2]) * s + b[3]) * s + b[4]) * s + 1);
    }

    /// <summary>Safe: no deaths and hitpoints never went below 20%.</summary>
    public bool Safe => Total.Deaths == 0 && LowestHp >= 0.2;

    /// <summary>The longest any rate shown still needs: how many times the current hours to reach the precision.</summary>
    public double HoursFor(double precision, IEnumerable<Metric> metrics)
    {
        double need = 1;
        foreach (Metric m in metrics)
        {
            Rate r = RateOf(m);
            if (r.Value <= 0 || double.IsInfinity(r.Relative)) continue;
            double factor = (r.Relative / precision) * (r.Relative / precision);
            need = Math.Max(need, factor);
        }
        return need;
    }
}

/// <summary>Two results of the same fight with paired dice: the difference and whether it is more than luck.</summary>
public readonly record struct Difference(double A, double B, double Low, double High)
{
    public double Value => B - A;
    /// <summary>The range of the difference leaves out 0: B is really better (positive) or worse.</summary>
    public bool Clear => Low > 0 || High < 0;

    public static Difference Of(FightResult a, FightResult b, Metric m)
    {
        double ra = a.RateOf(m).Value, rb = b.RateOf(m).Value;
        int n = Math.Min(a.Slices.Count, b.Slices.Count);
        if (n < 2 || a.Hours <= 0 || b.Hours <= 0) return new Difference(ra, rb, rb - ra, rb - ra);
        // Paired slices: the same dice drove both sides, so their per-slice differences are far less noisy than
        // either side alone.
        var diffs = new List<double>();
        for (int i = 0; i < n; i++)
        {
            Slice sa = a.Slices[i], sb = b.Slices[i];
            if (sa.Hours <= 0 || sb.Hours <= 0) continue;
            diffs.Add(sb.Get(m) / sb.Hours - sa.Get(m) / sa.Hours);
        }
        if (diffs.Count < 2) return new Difference(ra, rb, rb - ra, rb - ra);
        double mean = diffs.Average();
        double variance = diffs.Sum(v => (v - mean) * (v - mean)) / (diffs.Count - 1);
        double half = (diffs.Count >= 10 ? 2.262 : 2.776) * Math.Sqrt(variance / diffs.Count);
        double d = rb - ra;
        return new Difference(ra, rb, d - half, d + half);
    }

}
