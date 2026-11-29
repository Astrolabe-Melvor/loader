using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GamesByMalcs.Melvor2.Components.Inventories;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Tooltips;
using GamesByMalcs.Melvor2.UIServices;
using Godot;
using Astrolabe.UI;

namespace Astrolabe.Spyglass;

/// <summary>
/// Adds "How to get it" under the game's item tooltips, and finds the item under the mouse for the Spyglass key.
/// Nothing in the game's tooltip is moved or changed: the lines are a small panel of our own that follows the tooltip
/// while it shows. The tooltips are found as the game adds them (no searching the scene every so often), and the
/// panel only runs while one is showing. If the game changes how its tooltip holds the item, this turns itself off
/// and says so once in the log.
/// </summary>
sealed class TooltipSources
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly PropertyInfo? s_panel = typeof(ItemInfoTooltip).GetProperty("ItemInfo", Hidden);
    static readonly PropertyInfo? s_item = typeof(ItemInfoPanel).GetProperty("Item", Hidden);
    static readonly PropertyInfo? s_stack = typeof(ItemInfoPanel).GetProperty("ItemStack", Hidden);
    const int MaxLines = 5;

    readonly string _folder;
    readonly Action<string> _log;
    readonly Func<string> _key;
    readonly CanvasLayer _layer;
    readonly PanelContainer _box;
    readonly Label _text;
    readonly HashSet<ulong> _hooked = new();
    ItemInfoTooltip? _shown;
    bool _following, _broken;

    /// <summary>Show the lines under item tooltips (Spyglass's own setting).</summary>
    public bool On { get; set; } = true;

    public TooltipSources(string folder, Action<string> log, Func<string> key)
    {
        _folder = folder;
        _log = log;
        _key = key;
        // Above the game's tooltips; it never takes the mouse.
        _layer = new CanvasLayer { Layer = 127, Visible = false, Name = "SpyglassTooltipSources" };
        _box = new PanelContainer { Theme = Kit.Theme, ThemeTypeVariation = "Card", MouseFilter = Control.MouseFilterEnum.Ignore };
        _text = Kit.Label("", null, 13);
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.MouseFilter = Control.MouseFilterEnum.Ignore;
        _box.AddChild(_text);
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
        if (!On || _broken || !GodotObject.IsInstanceValid(t) || !t.IsVisibleInTree()) return;
        try
        {
            if (s_panel == null || s_item == null || s_stack == null) throw new InvalidOperationException("the game's item tooltip no longer holds its item where Spyglass looks");
            string text = Lines(Bound(t));
            if (text.Length == 0) { Hide(); return; }
            _text.Text = text;
            _shown = t;
            _layer.Visible = true;
            Follow();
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

    /// <summary>Keeps the panel under the tooltip (it moves with the mouse), or above it when there is no room below.</summary>
    void Follow()
    {
        ItemInfoTooltip? t = _shown;
        if (t == null || !GodotObject.IsInstanceValid(t) || !t.IsVisibleInTree()) { Hide(); return; }
        // The tooltip is a full-screen container; what you see is its first visible child.
        Control? content = t.GetChildren().OfType<Control>().FirstOrDefault(c => c.Visible && !c.TopLevel);
        if (content == null) return;
        Transform2D xf = content.GetGlobalTransformWithCanvas();
        Vector2 scale = xf.Scale, at = xf.Origin, size = content.Size * scale;
        _box.Scale = scale;
        _text.CustomMinimumSize = new Vector2(Mathf.Max(220, content.Size.X - 24), 0);
        _box.ResetSize();
        Vector2 box = _box.Size * scale;
        Vector2 screen = _box.GetViewportRect().Size;
        float y = at.Y + size.Y + 2;
        if (y + box.Y > screen.Y) y = at.Y - box.Y - 2;
        _box.Position = new Vector2(Mathf.Clamp(at.X, 0, Mathf.Max(0, screen.X - box.X)), Mathf.Max(0, y)).Round();
    }

    /// <summary>"How to get it": the first few ways from Spyglass's data, and the key that shows them all.</summary>
    string Lines(Item? item)
    {
        if (item == null) return "";
        // Spyglass's data covers the base game; another namespace's item is never matched to a base one.
        if (!item.Id.StartsWith("MelvorBase:", StringComparison.Ordinal)) return "";
        Lookup? data = Lookup.Loaded;
        if (data == null || !data.Items.TryGetValue(item.Id["MelvorBase:".Length..], out Entry? e) || e.Sources.Count == 0) return "";
        var lines = new List<string> { "How to get it" };
        foreach (Ref r in e.Sources.Take(MaxLines))
        {
            string chance = r.Type is "Enemy" or "Dungeon" or "Item" ? SpyglassWindow.Chance(r.Chance) : "";
            lines.Add($"{r.Name} ({Lookup.Kind(r)}{(chance.Length > 0 && chance != "always" ? ", " + chance : "")})");
        }
        string key = _key();
        string more = e.Sources.Count > MaxLines ? $"{e.Sources.Count - MaxLines} more" : "";
        if (key.Length > 0) lines.Add(more.Length > 0 ? $"{more}: {key} shows them all" : $"{key}: look it up in Spyglass");
        else if (more.Length > 0) lines.Add(more + " in Spyglass");
        return string.Join("\n", lines);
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
                if (n is ItemStackButton b && b.Stack is { IsPlaceholder: false } st) return st.Item;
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
