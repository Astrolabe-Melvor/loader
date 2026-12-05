using System;
using System.Reflection;
using GamesByMalcs.Melvor2.Entities.OfflineProgress;
using GamesByMalcs.Melvor2.Modals;
using Godot;

namespace Astrolabe.Logbook;

/// <summary>
/// The game's Welcome Back summary puts one card per skill in a single row, so after time away in many skills it runs
/// off the sides of the screen. This puts the row in a side-to-side scroll area as wide as the screen allows: drag the
/// bar, or use the mouse wheel over the cards.
/// </summary>
static class WelcomeBack
{
    static readonly PropertyInfo? s_row = typeof(OfflineSnapshotModal).GetProperty("MessageContainer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    public static void Watch(SceneTree tree, Action<string> log)
    {
        if (s_row == null) { log("Welcome Back: this game version has no card row to scroll; left as it is."); return; }
        // Deferred: the modal is still adding its own children when it enters the tree.
        tree.NodeAdded += n => { if (n is OfflineSnapshotModal m) Callable.From(() => Wrap(m, log)).CallDeferred(); };
    }

    static void Wrap(OfflineSnapshotModal m, Action<string> log)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(m) || s_row?.GetValue(m) is not Control row || row.GetParent() is not Node parent || parent is ScrollContainer) return;
            int at = row.GetIndex();
            var scroll = new ScrollContainer
            {
                Name = "AstrolabeScroll",
                HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
                VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
                SizeFlagsHorizontal = row.SizeFlagsHorizontal,
                SizeFlagsVertical = row.SizeFlagsVertical,
            };
            parent.RemoveChild(row);
            parent.AddChild(scroll);
            parent.MoveChild(scroll, at);
            scroll.AddChild(row);
            row.MinimumSizeChanged += () => Fit(m, scroll, row);
            Fit(m, scroll, row);
        }
        catch (Exception e) { log("Welcome Back: " + e.Message); }
    }

    // As wide as the cards, up to most of the screen; then the modal shrinks to fit and centres again.
    static void Fit(OfflineSnapshotModal m, ScrollContainer scroll, Control row)
    {
        if (!GodotObject.IsInstanceValid(m) || !GodotObject.IsInstanceValid(scroll)) return;
        // The screen as the modal sees it (the game sizes modals from the same rectangle).
        float screen = (m.GetEmbedder() ?? m.GetTree().Root).GetVisibleRect().Size.X / Math.Max(1f, m.ContentScaleFactor);
        float wide = Math.Min(row.GetCombinedMinimumSize().X, Math.Max(400f, screen * 0.9f - 80f));
        scroll.CustomMinimumSize = new Vector2(wide, 0);
        m.ChildControlsChanged();
        m.ResetSize();
        m.MoveToCenter();
    }
}
