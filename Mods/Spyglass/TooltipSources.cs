using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.Equipment.Triggers;
using GamesByMalcs.Melvor2.Components.Inventories;
using GamesByMalcs.Melvor2.Components.MasteryGuild;
using GamesByMalcs.Melvor2.Components.Statistics;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Tooltips;
using GamesByMalcs.Melvor2.UIServices;
using Godot;
using Astrolabe.UI;

namespace Astrolabe.Spyglass;

/// <summary>
/// Adds "How to get it" under the game's item tooltips, and finds the item under the mouse for the Spyglass key.
/// Nothing in the game's tooltip is moved or changed: the lines are a panel of our own, in the tooltip's own frame,
/// joined to its bottom edge while it shows. Tooltips are found as the game adds them (no searching the scene every
/// so often), and the panel only runs while one is showing. If the game changes how its tooltip holds the item, this
/// turns itself off and says so once in the log.
/// </summary>
sealed class TooltipSources
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly PropertyInfo? s_panel = typeof(ItemInfoTooltip).GetProperty("ItemInfo", Hidden);
    static readonly PropertyInfo? s_item = typeof(ItemInfoPanel).GetProperty("Item", Hidden);
    static readonly PropertyInfo? s_stack = typeof(ItemInfoPanel).GetProperty("ItemStack", Hidden);
    static readonly PropertyInfo? s_stats = typeof(ItemInfoTooltip).GetProperty("ItemStatsContainer", Hidden);
    // 0.11.8: "Hold Shift to show Item Stats" under gear that isn't showing its stats.
    static readonly PropertyInfo? s_hint = typeof(ItemInfoTooltip).GetProperty("ItemStatsHint", Hidden);
    const int MaxLines = 5, IconSize = 18;

    /// <summary>When the lines show: "always", "shift" (only while Shift is held) or "off".</summary>
    public string Mode { get; set; } = "always";

    readonly Action<string> _log;
    readonly Func<string> _key;
    readonly CanvasLayer _layer;
    readonly PanelContainer _box;
    readonly Label _title, _more;
    readonly RichTextLabel _lines;
    readonly HashSet<ulong> _hooked = new();
    readonly Dictionary<string, Texture2D?> _skillIcons = new();
    Game? _iconsFor;
    ItemInfoTooltip? _shown;
    bool _following, _broken, _styled;

    public TooltipSources(Action<string> log, Func<string> key)
    {
        _log = log;
        _key = key;
        // Above the game's tooltips; it never takes the mouse.
        _layer = new CanvasLayer { Layer = 127, Visible = false, Name = "SpyglassTooltipSources" };
        _box = new PanelContainer { Theme = Kit.Theme, ThemeTypeVariation = "Card", MouseFilter = Control.MouseFilterEnum.Ignore };
        var col = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        col.AddThemeConstantOverride("separation", 4);
        _title = Kit.Label("How to get it", Kit.Gold, 15);
        _lines = new RichTextLabel
        {
            FitContent = true, ScrollActive = false, BbcodeEnabled = false, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _lines.AddThemeFontSizeOverride("normal_font_size", 14);
        _lines.AddThemeConstantOverride("line_separation", 3);
        _more = Kit.Label("", Kit.Dim, 12);
        foreach (Control c in new Control[] { _title, new HSeparator { MouseFilter = Control.MouseFilterEnum.Ignore }, _lines, _more })
        {
            c.MouseFilter = Control.MouseFilterEnum.Ignore;
            col.AddChild(c);
        }
        _box.AddChild(col);
        _layer.AddChild(_box);

        var tree = (SceneTree)Engine.GetMainLoop();
        Callable.From(() =>
        {
            tree.Root.AddChild(_layer);
            Walk(tree.Root);   // tooltips made before Spyglass loaded; after this the game tells us
        }).CallDeferred();
        tree.NodeAdded += n => { if (n is ItemInfoTooltip t) Hook(t); };
    }

    void Walk(Node n)
    {
        if (n is ItemInfoTooltip t) Hook(t);
        foreach (Node c in n.GetChildren()) Walk(c);
    }

    void Hook(ItemInfoTooltip t)
    {
        if (_broken || !_hooked.Add(t.GetInstanceId())) return;
        ulong id = t.GetInstanceId();
        // The game binds the item before it shows the tooltip; read it once the frame is done.
        t.ShownForTarget += (_, _) => Callable.From(() => Shown(t)).CallDeferred();
        t.TooltipHidden += (_, _) => { if (_shown == t) Hide(); };
        // The game moves its tooltip after the frame starts; follow it the moment it moves, not a frame late.
        t.ContentRepositioned += (_, _) => { if (_shown == t && _following) Follow(); };
        t.TreeExiting += () => { _hooked.Remove(id); if (_shown == t) Hide(); };
    }

    /// <summary>The item a tooltip is showing, from the game's own binding.</summary>
    static Item? Bound(ItemInfoTooltip t)
    {
        if (s_panel?.GetValue(t) is not ItemInfoPanel p) return null;
        return (s_stack?.GetValue(p) as IReadonlyItemStack)?.Item ?? s_item?.GetValue(p) as Item;
    }

    void Shown(ItemInfoTooltip t)
    {
        if (Mode == "off" || _broken || !GodotObject.IsInstanceValid(t) || !t.IsVisibleInTree()) return;
        try
        {
            if (s_panel == null || s_item == null || s_stack == null) throw new InvalidOperationException("the game's item tooltip no longer holds its item where Spyglass looks");
            if (!Fill(Bound(t))) { Hide(); return; }
            _shown = t;
            _layer.Visible = true;
            _box.Visible = false;   // placed on the next frame, once its size is known
            if (!_following) { _following = true; ((SceneTree)Engine.GetMainLoop()).ProcessFrame += Follow; }
        }
        catch (Exception e)
        {
            _broken = true;
            Hide();
            _log("Item tooltips: turned off, " + e.Message);
        }
    }

    void Hide()
    {
        _shown = null;
        _layer.Visible = false;
        if (_following) { _following = false; ((SceneTree)Engine.GetMainLoop()).ProcessFrame -= Follow; }
    }

    /// <summary>
    /// Keeps the panel joined to the bottom of the item's own box in the tooltip (it moves with the mouse), the same
    /// width. The stats the game adds beside it (Shift on gear) are left alone: the panel goes under the item box, or
    /// under the whole tooltip if that would cover them, or on top when there is no room below. In "shift" mode it shows
    /// only while Shift is held.
    /// </summary>
    void Follow()
    {
        ItemInfoTooltip? t = _shown;
        if (t == null || !GodotObject.IsInstanceValid(t) || !t.IsVisibleInTree()) { Hide(); return; }
        // The tooltip is a full-screen container; what you see is its first visible child.
        Control? content = t.GetChildren().OfType<Control>().FirstOrDefault(c => c.Visible && !c.TopLevel);
        if (content == null) return;
        if (!_styled)
        {
            // The game's own tooltip frame, so the two read as one piece.
            _styled = true;
            if (content is PanelContainer && content.GetThemeStylebox("panel") is StyleBox frame) _box.AddThemeStyleboxOverride("panel", frame);
        }
        bool show = Mode == "always" || Mode == "shift" && Input.IsKeyPressed(Key.Shift);
        Control? stats = s_stats?.GetValue(t) as Control;
        if (stats != null && !stats.IsVisibleInTree()) stats = null;
        Control anchor = Anchor(t, content, stats);
        Rect2 item = Global(anchor), whole = Global(content);
        Vector2 scale = anchor.GetGlobalTransformWithCanvas().Scale;
        _box.Scale = scale;
        if (Math.Abs(_box.Size.X - anchor.Size.X) > 0.5f) { _box.CustomMinimumSize = new Vector2(anchor.Size.X, 0); _box.Size = new Vector2(anchor.Size.X, 0); }
        _box.ResetSize();
        Vector2 box = _box.Size * scale;
        Vector2 screen = _box.GetViewportRect().Size;
        Rect2? beside = stats != null ? (Rect2?)Global(stats) : null;
        Rect2? hint = s_hint?.GetValue(t) is Control h && h.IsVisibleInTree() && !anchor.IsAncestorOf(h) ? (Rect2?)Global(h) : null;
        float y = Mathf.Clamp(item.End.Y, 0, Mathf.Max(0, screen.Y - box.Y));
        foreach (float at in new[] { item.End.Y, whole.End.Y, item.Position.Y - box.Y, whole.Position.Y - box.Y })
        {
            if (at < 0 || at + box.Y > screen.Y) continue;
            var here = new Rect2(item.Position.X, at, box);
            if (beside is Rect2 b && here.Intersects(b) || hint is Rect2 hr && here.Intersects(hr)) continue;
            y = at;
            break;
        }
        _box.Position = new Vector2(item.Position.X, y).Round();
        _box.Visible = show;
    }

    static Rect2 Global(Control c)
    {
        Transform2D xf = c.GetGlobalTransformWithCanvas();
        return new Rect2(xf.Origin, c.Size * xf.Scale);
    }

    /// <summary>The box holding the item's own details: the largest part of the tooltip around it that leaves out the stats.</summary>
    static Control Anchor(ItemInfoTooltip t, Control content, Control? stats)
    {
        if (s_panel?.GetValue(t) is not Control a || !a.IsVisibleInTree() || (a != content && !content.IsAncestorOf(a))) return content;
        while (a != content && a.GetParent() is Control p && !(stats != null && p.IsAncestorOf(stats))) a = p;
        return a;
    }

    // ---- the lines ----

    /// <summary>Writes the panel for an item; false when there is nothing to say.</summary>
    bool Fill(Item? item)
    {
        if (item == null) return false;
        // Spyglass's data covers the base game; another namespace's item is never matched to a base one.
        if (!item.Id.StartsWith("MelvorBase:", StringComparison.Ordinal)) return false;
        string local = item.Id["MelvorBase:".Length..];
        Lookup? data = Lookup.Loaded;
        if (data == null || !data.Items.TryGetValue(local, out Entry? e) || e.Sources.Count == 0) return false;
        Game? game = KitGame.Current;

        // Course knows which you can do now, what the rest need, and about how many an hour each gives.
        Dictionary<string, (bool Open, string Needs, double PerHour)>? info = null;
        string[] keys = e.Sources.Select(r => r.Id).Distinct().ToArray();
        Messages.Publish("course.sources", (local, keys, (Action<Dictionary<string, (bool, string, double)>>)(r => info = r)));

        var rows = e.Sources.Select((r, i) =>
        {
            (bool Open, string Needs, double PerHour) x = info != null && info.TryGetValue(r.Id, out var v) ? v : (true, "", 0);
            return (Ref: r, x.Open, x.Needs, x.PerHour, Order: i);
        })
            // What you can do now first, the fastest of those first; locked ones last.
            .OrderBy(x => x.Open ? 0 : 1).ThenByDescending(x => x.PerHour).ThenBy(x => x.Order).ToList();

        _lines.Clear();
        bool first = true;
        foreach (var x in rows.Take(MaxLines))
        {
            if (!first) _lines.Newline();
            first = false;
            if (Icon(game, x.Ref) is Texture2D icon)
            {
                _lines.AddImage(Kit.Icon(icon, IconSize) ?? icon, IconSize, IconSize);
                _lines.AddText("  ");
            }
            var (text, odds) = Line(x.Ref);
            _lines.PushColor(x.Open ? Kit.Text : Kit.Dim);
            _lines.AddText(text);
            if (odds.Length > 0)
            {
                // The chance in the game's own rarity color, as in its drop lists (locked ways stay dim).
                _lines.AddText(", ");
                _lines.PushColor(x.Open ? Kit.Rarity(x.Ref.Chance) ?? Kit.Text : Kit.Dim);
                _lines.AddText(odds);
                _lines.Pop();
            }
            _lines.Pop();
            if (!x.Open && x.Needs.Length > 0)
            {
                _lines.PushColor(Kit.Dim);
                _lines.AddText($"  (needs {x.Needs.Split(", ")[0]})");
                _lines.Pop();
            }
            else if (x.PerHour > 0)
            {
                _lines.PushColor(Kit.Good);
                _lines.AddText(x.PerHour >= 0.95 ? $"  about {Rate(x.PerHour)} an hour" : $"  about 1 every {Every(1 / x.PerHour)}");
                _lines.Pop();
            }
        }

        // Open Mastery Guild tasks this item counts toward ("Fishing guild, 8 points: Find 1 Lost Fishing Ring").
        if (game != null)
            foreach (string task in GuildTasks(game, item).Take(MaxTasks))
            {
                _lines.Newline();
                _lines.PushColor(Kit.Gold);
                _lines.AddText(task);
                _lines.Pop();
            }

        string key = _key();
        bool plan = Messages.HasListener("course.plan");
        var foot = new List<string>();
        if (rows.Count > MaxLines) foot.Add($"{rows.Count - MaxLines} more");
        if (key.Length > 0 && !key.Contains('+'))
        {
            foot.Add($"{key} looks it up");
            if (plan) foot.Add($"Shift+{key} plans it in Course");
        }
        _more.Text = string.Join(", ", foot);
        _more.Visible = foot.Count > 0;
        return true;
    }

    const int MaxTasks = 3;

    /// <summary>
    /// The open Mastery Guild tasks an item counts toward: gain it, gain it worth an amount, or equip it. Open means not
    /// done and not waiting on the tier before it.
    /// </summary>
    static List<string> GuildTasks(Game game, Item item)
    {
        var found = new List<string>();
        try
        {
            foreach (GameEntity e in game.Entities.GetAllObjects())
            {
                if (e.Components.Values.OfType<MasteryGuildComponent>().FirstOrDefault() is not { } guild) continue;
                foreach (ActiveMasteryGuildTask t in guild.ActiveTasks.Values)
                {
                    if (t.IsComplete) continue;
                    if (t.Task.LinkedTask is { } before && guild.ActiveTasks.TryGetValue(before, out var b) && !b.IsComplete) continue;
                    bool hit = t.Task.ConditionGoal is ItemStatisticCondition ic && ic.Item == item
                               || t.Task.Goal is GainItemGoal gi && gi.Item == item
                               || t.Task.Goal is GainItemValueGoal gv && gv.Item == item
                               || t.Task.TriggerGoal is ItemEquippedTrigger eq && eq.Item == item;
                    if (!hit) continue;
                    int pts = t.Task.Category.BasePoints;
                    found.Add($"{e.DisplayName} guild task, {pts} point{(pts == 1 ? "" : "s")}: {TaskText(t)}");
                }
            }
        }
        catch { }
        return found;
    }

    /// <summary>A task's own words as plain text (the game's carry rich-text tags).</summary>
    static string TaskText(ActiveMasteryGuildTask t)
    {
        string text = "";
        try
        {
            if (t.ActiveGoal is { } g) text = g.GetBaseDescription();
            else if (t.Task.ConditionGoal is { } c) text = c.GetDescription(false, false);
            else if (t.TriggerGoal is { } tr) text = tr.GetDescription();
        }
        catch { }
        if (text.Length == 0) text = t.Task.CustomDescription?.ToString() ?? t.Task.Id;
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\[img[^\]]*\].*?\[/img\]", "");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\[[^\]]*\]", "");
        return System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
    }

    /// <summary>"3 hours", "2.5 days": the wait for one of something rare.</summary>
    static string Every(double hours) => hours < 1.5 ? "hour" : hours < 48 ? $"{Math.Round(hours):N0} hours" : $"{hours / 24:N1} days";

    static string Rate(double perHour) => perHour >= 100 ? $"{perHour:N0}" : perHour >= 10 ? $"{perHour:0}" : $"{perHour:0.#}";

    /// <summary>One way to get it, short: the place, the monster, or the skill and how many it makes; and its chance.</summary>
    static (string Text, string Odds) Line(Ref r)
    {
        string chance = SpyglassWindow.Chance(r.Chance);
        string odds = chance.Length > 0 && chance != "always" ? chance : "";
        string amount = r.Min is double lo ? (r.Max is double hi && hi > lo ? $"{lo:0} to {hi:0}" : $"{lo:0}") : "";
        return r.Type switch
        {
            "ShopPurchase" => ("Shop" + (amount.Length > 0 && amount != "1" ? $", {amount} at a time" : ""), ""),
            "Quest" => ($"Quest: {r.Name}", ""),
            "Item" => ($"Opened from {r.Name}", odds),
            "Dungeon" => ($"{r.Name} (dungeon)", odds),
            "Enemy" => (r.Name, odds),
            _ when Lookup.Kind(r).StartsWith("Made with") => ((r.Skill.Length > 0 ? r.Skill : "Made") + (amount.Length > 0 ? $", makes {amount}" : ""), ""),
            _ => (r.Name, odds),
        };
    }

    /// <summary>The icon the game uses for that kind of source: its skill, combat for monsters, or the container item.</summary>
    Texture2D? Icon(Game? game, Ref r)
    {
        if (game == null) return null;
        if (_iconsFor != game)
        {
            _iconsFor = game;
            _skillIcons.Clear();
            try
            {
                foreach (GameEntity en in game.Entities.GetAllObjects())
                {
                    _skillIcons[en.DisplayName.ToString()] = en.Icon;
                    if (en.Components.Values.Any(c => c is CombatActionComponent)) _skillIcons["*combat"] = en.Icon;
                }
            }
            catch { }
        }
        try
        {
            if (r.Type is "Enemy" or "Dungeon") return _skillIcons.GetValueOrDefault("*combat");
            if (r.Type == "Item") return game.Data.GetDataRegistryOutput<Item>().GetAllObjects().FirstOrDefault(i => i.Id.EndsWith(":" + r.Id))?.Icon;
            return r.Skill.Length > 0 ? _skillIcons.GetValueOrDefault(r.Skill) : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// The item under the mouse: a bank or inventory slot, anything the game has an item tooltip for, or the item
    /// the showing tooltip is about while the mouse is still on what it belongs to. Null when there is none.
    /// </summary>
    public Item? Hovered()
    {
        try
        {
            Control? h = ((SceneTree)Engine.GetMainLoop()).Root.GetViewport().GuiGetHoveredControl();
            for (Node? n = h; n != null; n = n.GetParent())
            {
                if (n is ItemStackButton b && b.Stack?.Item is { } held) return held;   // an empty placeholder slot still names its item
                foreach (Node c in n.GetChildren())
                    if (c is ServiceLocatedItemTooltip bind && bind.Labelling == n && (bind.ItemStack?.Item ?? bind.Item) is Item it)
                        return it;
            }
            if (_shown != null && GodotObject.IsInstanceValid(_shown) && _shown.IsVisibleInTree() && _shown.CurrentTarget is Control target)
                for (Node? n = h; n != null; n = n.GetParent())
                    if (n == target) return Bound(_shown);
        }
        catch (Exception e) { _log("Could not read the item under the mouse: " + e.Message); }
        return null;
    }
}
