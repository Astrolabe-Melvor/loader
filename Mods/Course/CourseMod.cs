using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Course;

/// <summary>Astrolabe Course: chains actions with goals so the game moves on by itself.</summary>
public sealed class CourseMod : IMod
{
    Queue? _queue;
    QueueWindow? _window;
    QueueHud? _hud;
    Inbox? _inbox;
    PageButton? _pageButton;
    ModWindow? _entry;

    public void OnLoad(ModContext ctx)
    {
        Messages.Subscribe("course.plan", OnPlan);
        // Spyglass's tooltip asks which ways to get an item you can do now, and their rates.
        Messages.Subscribe("course.sources", data =>
        {
            if (data is not ValueTuple<string, string[], Action<Dictionary<string, (bool, string, double)>>> (string item, string[] keys, var reply)) return;
            if (PlanData.Loaded == null) PlanData.Get(ctx.Directory, ctx.Log);
            reply(SourceInfo.For(item, keys));
        });
        // Hold asks whether a skill makes a shop item: ("item id", reply(skill, per hour)); no reply when none does.
        Messages.Subscribe("course.makes", data =>
        {
            if (data is not ValueTuple<string, Action<string, double>> (string item, var reply)) return;
            if (PlanData.Loaded == null) PlanData.Get(ctx.Directory, ctx.Log);
            if (SourceInfo.Maker(item) is { } m) reply(m.Skill, m.PerHour);
        });
        MoveOldData(ctx);
        _queue = new Queue(ctx.Directory, ctx.Log);
        // Chart adds a fight it simulated: ("area id", "enemy id" or "" for a dungeon, "name"). An hour, gear left as is.
        Messages.Subscribe("course.fight", data =>
        {
            if (data is not ValueTuple<string, string, string> (string area, string enemy, string name)) return;
            if (KitGame.Current is not GamesByMalcs.Melvor2.Game g || _queue == null) return;
            var combat = System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.OfType<GamesByMalcs.Melvor2.Entities.Combat.CombatEntity>(g.Entities.GetAllObjects()));
            if (combat == null) return;
            _queue.Add(new Step
            {
                Action = new ActionRef { Entity = combat.Id, Target = enemy.Length > 0 ? enemy : area, Area = area, Label = $"{combat.DisplayName}: {name}" },
                Goal = Goal.Minutes, Amount = 60, Gear = "*keep",
            });
            _queue.Raise($"Added {name} from Chart: an hour, in the gear you wear (edit the step to change it)");
        });
        _inbox = new Inbox(ctx.Directory, _queue, ctx.Log);
        _entry = ctx.AddWindow("Course", Toggle, Key.F6);
        _entry.Changed += () => _window?.SetKeyLabel(_entry.KeyLabel);

        _hud = new QueueHud(_queue);
        _hud.Clicked += () => { EnsureWindow(); _window!.Open(); };
        _queue.Alert += text => _hud.Alert(KitGame.Current, text);
        _pageButton = new PageButton(r => { EnsureWindow(); _window!.AddFrom(r); });

        // A loaded character may start catching up on time away before the first frame; get the queue ready as
        // soon as its game screen appears.
        ctx.Tree.NodeAdded += node =>
        {
            if (node is not GamesByMalcs.Melvor2.GameMenus.GameView view) return;
            KitGame.SetView(view);
            try { if (KitGame.Of(view) is GamesByMalcs.Melvor2.Game g) _queue?.Attach(g); }
            catch (Exception e) { ctx.Log("Couldn't get ready for time away: " + e.Message); }
        };

        double slowLoggedAt = 0;
        ctx.Frame += () =>
        {
            double now = Time.GetTicksMsec() / 1000.0;
            var game = KitGame.Current;
            _queue.Spent.Clear();
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            double Lap() { double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds; t = System.Diagnostics.Stopwatch.GetTimestamp(); return ms; }
            _queue.Tick(game, now);
            double queue = Lap();
            _inbox.Tick(game, now);
            double inbox = Lap();
            _window?.Tick();
            double window = Lap();
            _hud.Update(game);
            double hud = Lap();
            if (_queue.State.PageButton) _pageButton.Tick(game, now); else _pageButton.Clear();
            double page = Lap();
            // A slow frame says which part took the time, so a hitch can be traced (at most every 5 s).
            double total = queue + inbox + window + hud + page;
            if (total >= 15 && now - slowLoggedAt >= 5)
            {
                slowLoggedAt = now;
                string parts = string.Join(", ", _queue.Spent.Where(x => x.Value >= 1).OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value:0}"));
                ctx.Log($"Slow frame: {total:0} ms: queue {queue:0}" + (parts.Length > 0 ? $" ({parts})" : "") + $", inbox {inbox:0}, window {window:0}, panel {hud:0}, page button {page:0}.");
            }
        };
        ctx.Log("Ready. F6 opens the queue.");
    }

    /// <summary>This mod was called Action Queue before 0.6; bring its queues, history and plan cache over once.</summary>
    static void MoveOldData(ModContext ctx)
    {
        try
        {
            string old = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(ctx.Directory.TrimEnd('\\', '/'))!, "ActionQueue");
            if (!System.IO.Directory.Exists(old)) return;
            // Only our own old folder: falorfrozen's Action Queue uses the same folder name and must be left alone.
            string dll = System.IO.Path.Combine(old, "ActionQueue.dll");
            var info = System.IO.File.Exists(dll) ? System.Diagnostics.FileVersionInfo.GetVersionInfo(dll) : null;
            if (info == null || (info.CompanyName != "Elocrypt" && info.ProductName?.Contains("Astrolabe") != true)) return;
            foreach (string f in System.IO.Directory.GetFiles(old, "*", System.IO.SearchOption.AllDirectories))
            {
                string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                if (ext is ".dll" or ".pdb" or ".deps" || f.EndsWith(".deps.json")) continue;
                string to = System.IO.Path.Combine(ctx.Directory, System.IO.Path.GetRelativePath(old, f));
                if (System.IO.File.Exists(to)) continue;
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
                System.IO.File.Copy(f, to);
            }
            System.IO.Directory.Delete(old, true);
            ctx.Log("Moved queues and history over from the old Action Queue folder.");
        }
        catch (System.Exception e) { ctx.Log("Could not move the old Action Queue data: " + e.Message); }
    }

    /// <summary>Other mods ask Course to plan an item: Messages.Publish("course.plan", ("item id", amount)).</summary>
    void OnPlan(object? data)
    {
        if (data is not ValueTuple<string, int> (string item, int amount)) return;
        EnsureWindow();
        _window!.PlanFor(item, amount);
    }

    void EnsureWindow()
    {
        if (_window != null) return;
        _window = new QueueWindow(_queue!);
        _window.SetKeyLabel(_entry!.KeyLabel);
    }

    void Toggle()
    {
        EnsureWindow();
        _window!.Toggle();
    }
}
