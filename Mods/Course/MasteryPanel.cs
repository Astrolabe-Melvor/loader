using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Entities;
using Godot;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Course;

/// <summary>
/// The Mastery tab: every skill's Mastery Guild at a glance (rank, points to the next rank, about how long Course's
/// tasks take to get there, what's left for you), queueing a skill to its next rank, and doing the equip tasks now.
/// </summary>
sealed class MasteryPanel
{
    readonly Queue _q;
    readonly Tree _table;
    readonly Label _sel, _detail;
    readonly Button _queueNext, _wear;
    string? _entity;
    bool _filling;

    /// <summary>For the tour.</summary>
    public Control Table => _table;

    public MasteryPanel(Queue q, VBoxContainer box)
    {
        _q = q;
        _table = new Tree
        {
            Columns = 6, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, 300), SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        string[] cols = { "Skill", "Rank", "Points", "Next rank", "Course's tasks to it", "Yours" };
        int[] widths = { 170, 190, 120, 230, 190, 90 };
        for (int c = 0; c < cols.Length; c++)
        {
            _table.SetColumnTitle(c, cols[c]);
            _table.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
            _table.SetColumnCustomMinimumWidth(c, widths[c]);
            _table.SetColumnExpand(c, c is 3 or 4);
        }
        _table.ItemSelected += () =>
        {
            if (_filling) return;
            _entity = _table.GetSelected()?.GetMetadata(0).AsString();
            Detail();
        };
        box.AddChild(_table);

        _sel = Kit.Label("", null, 14);
        _sel.CustomMinimumSize = new Vector2(160, 0);
        _queueNext = Kit.Btn("Queue to next rank", QueueNext, action: true);
        _queueNext.TooltipText = "Adds a Mastery Guild step for this skill, until its next rank, at the end of the queue.";
        _wear = Kit.Btn("Do equip tasks now", Wear);
        _wear.TooltipText = "Every open \"equip this item\" task whose item is in the bank: Course puts the item on for a moment, then your own gear goes straight back.";
        box.AddChild(Kit.Row(_sel, _queueNext, Kit.Spacer(), _wear));

        _detail = Kit.Label("", null, 13, "Dim");
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.CustomMinimumSize = new Vector2(860, 0);
        box.AddChild(_detail);

        // Points tick up as tasks finish: keep the table current while the tab is open.
        var timer = new Godot.Timer { WaitTime = 5, Autostart = true };
        timer.Timeout += () => { if (box.IsVisibleInTree()) Fill(); };
        box.AddChild(timer);
    }

    public void Refresh() => Fill();

    /// <summary>Skills with a guild, by name.</summary>
    static List<GameEntity> Guilds(Game game) =>
        game.Entities.GetAllObjects().Where(e => Mastery.Guild(game, e.Id) != null).OrderBy(e => e.DisplayName.ToString()).ToList();

    /// <summary>A Mastery step needs a skill Course can run actions for (combat skills come with the combat planner).</summary>
    static bool Runnable(Game game, string entityId) => Catalog.Skills(game).Any(s => s.Id == entityId);

    void Fill()
    {
        Game? game = KitGame.Current;
        if (game == null) return;
        _filling = true;
        try
        {
            var guilds = Guilds(game);
            if (_entity == null || guilds.All(e => e.Id != _entity)) _entity = guilds.FirstOrDefault()?.Id;
            _table.Clear();
            TreeItem root = _table.CreateItem();
            TreeItem? pick = null;
            foreach (GameEntity e in guilds)
            {
                var guild = Mastery.Guild(game, e.Id)!;
                TreeItem r = _table.CreateItem(root);
                r.SetMetadata(0, e.Id);
                r.SetText(0, e.DisplayName.ToString());
                r.SetIcon(0, Kit.Icon(e.Icon, 18));
                r.SetText(1, guild.CurrentRank.DisplayName.ToString());
                r.SetText(2, $"{guild.CurrentPoints:N0}");
                var next = Mastery.Ranks(guild).FirstOrDefault(x => guild.GetPointsForRank(x) > guild.CurrentPoints);
                if (next == null)
                {
                    r.SetText(3, "every rank reached");
                    r.SetCustomColor(3, Kit.Good);
                }
                else
                {
                    int need = guild.GetPointsForRank(next);
                    r.SetText(3, $"{next.DisplayName} ({need - guild.CurrentPoints:N0} more)");
                    double? h = Mastery.HoursTo(game, e.Id, next.Id);
                    double shortBy = h == null ? Mastery.ShortOf(game, e.Id, next.Id) : 0;
                    r.SetText(4, h is double hours ? (hours <= 0 ? "now" : "about " + QueueWindow.Duration(hours)) : shortBy > 0 ? $"{shortBy:N0} points short" : "not timed");
                    r.SetCustomColor(4, h == null ? Kit.Dim : Kit.Text);
                }
                int yours = Mastery.Yours(game, e.Id).Count;
                r.SetText(5, yours > 0 ? $"{yours}" : "");
                if (e.Id == _entity) pick = r;
            }
            if (guilds.Count == 0)
            {
                TreeItem r = _table.CreateItem(root);
                r.SetText(0, "No Mastery Guilds found.");
                r.SetCustomColor(0, Kit.Dim);
            }
            pick?.Select(0);
            int wearable = guilds.Sum(e => Mastery.Wearable(game, e.Id).Count);
            _wear.Text = wearable > 0 ? $"Do equip tasks now ({wearable})" : "Do equip tasks now";
            _wear.Disabled = wearable == 0;
        }
        catch { }
        finally { _filling = false; }
        Detail();
    }

    /// <summary>The picked skill: what Course would do next, and what's left for you.</summary>
    void Detail()
    {
        Game? game = KitGame.Current;
        if (game == null || _entity == null || !game.Entities.TryGetObjectById(_entity, out GameEntity? e) || e == null)
        {
            _sel.Text = "";
            _detail.Text = "";
            _queueNext.Disabled = true;
            return;
        }
        _sel.Text = e.DisplayName.ToString();
        var guild = Mastery.Guild(game, e.Id);
        bool runs = Runnable(game, e.Id);
        bool more = guild != null && Mastery.Ranks(guild).Any(x => guild.GetPointsForRank(x) > guild.CurrentPoints);
        _queueNext.Disabled = !runs || !more;
        _queueNext.TooltipText = !runs ? "Combat skills' guild tasks come with the combat planner; their equip tasks work now (Do equip tasks now)."
            : !more ? "Every rank reached." : "Adds a Mastery Guild step for this skill, until its next rank, at the end of the queue.";
        var parts = new List<string>();
        var plan = runs ? Mastery.Plan(game, e.Id, Funding.Bank) : new List<Mastery.Pick>();
        if (plan.Count > 0)
            parts.Add("Quickest points first: " + string.Join(", ", plan.Take(5).Select((p, i) =>
                $"{i + 1}. {Mastery.Describe(p.Task)} ({p.Points} pt{(p.Points == 1 ? "" : "s")}" + (double.IsNaN(p.Hours) ? "" : ", " + QueueWindow.Duration(p.Hours)) + ")")));
        var wear = Mastery.Wearable(game, e.Id);
        if (wear.Count > 0) parts.Add($"Equip tasks Course can do ({wear.Count}): " + string.Join(", ", wear.Take(4).Select(p => p.Wear!.DisplayName.ToString())));
        var yours = Mastery.Yours(game, e.Id);
        if (yours.Count > 0)
            parts.Add($"Yours to do ({yours.Count}): " + string.Join(", ", yours.Take(6).Select(Mastery.YoursText)) + (yours.Count > 6 ? $" and {yours.Count - 6} more" : ""));
        if (parts.Count == 0) parts.Add(more ? "No open task right now." : "Every rank reached.");
        _detail.Text = string.Join(". ", parts) + ".";
    }

    void QueueNext()
    {
        Game? game = KitGame.Current;
        if (game == null || _entity == null || Mastery.Guild(game, _entity) is not { } guild) return;
        var next = Mastery.Ranks(guild).FirstOrDefault(x => guild.GetPointsForRank(x) > guild.CurrentPoints);
        SkillChoice? skill = Catalog.Skills(game).FirstOrDefault(s => s.Id == _entity);
        if (next == null || skill == null) return;
        _q.Add(new Step
        {
            Action = new ActionRef { Entity = skill.Id, Target = Mastery.Target, Label = $"{skill.Name}: Mastery Guild tasks" },
            Goal = Goal.MasteryRank, Item = next.Id, ItemName = next.DisplayName.ToString(), Funding = Funding.Bank,
        });
        _detail.Text = $"Added: {skill.Name}: Mastery Guild tasks until {next.DisplayName}.";
    }

    void Wear()
    {
        Game? game = KitGame.Current;
        if (game == null) return;
        string did = Mastery.WearTasks(game, null, _q.State.KeepUpgrades ? _q.Note : null);
        if (did.Length > 0) _q.Note("Mastery Guild: " + did);
        Fill();
        _detail.Text = did.Length > 0 ? "Done: " + did + "." : "Nothing to equip: the items aren't in the bank, or you can't wear them yet.";
    }
}
