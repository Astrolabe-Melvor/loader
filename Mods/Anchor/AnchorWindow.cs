using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MelvorModLoader;
using Astrolabe.UI;

namespace Astrolabe.Anchor;

/// <summary>F4: each character's backups, back up now with a note, restore (from the title screen), copy as an export string.</summary>
sealed class AnchorWindow
{
    readonly Vault _v;
    readonly KitWindow _win;
    readonly OptionButton _who;
    readonly Label _summary, _schedule, _msg, _selLabel;
    readonly LineEdit _note;
    readonly Button _backup, _restore, _copy, _delete;
    readonly Tree _table;
    readonly Dictionary<string, bool> _open = new();
    List<Character> _chars = new();
    Backup? _sel;
    double _confirmUntil;

    public AnchorWindow(Vault v)
    {
        _v = v;
        _win = new KitWindow("Anchor", "save backups", new Vector2(900, 0));
        _win.SetHelp(Help.Text);

        _who = new OptionButton { CustomMinimumSize = new Vector2(260, 0) };
        _who.ItemSelected += _ => { _sel = null; Fill(); };
        _summary = Kit.Label("", null, 14);
        _win.Body.AddChild(Kit.Row(Kit.Label("Character", null, 13, "Dim"), _who, _summary));
        _schedule = Kit.Hint("", 820);
        _win.Body.AddChild(_schedule);

        _note = new LineEdit { PlaceholderText = "Note (optional), e.g. before spending marks", CustomMinimumSize = new Vector2(360, 0) };
        _note.TextSubmitted += _ => BackupNow();
        _backup = Kit.Btn("Back up now", BackupNow, action: true);
        _win.Body.AddChild(Kit.Row(_note, _backup));

        _table = new Tree
        {
            Columns = 7, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, 320), SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        string[] cols = { "When", "Why", "Total level", "GP", "Since last", "Note", "Size" };
        int[] widths = { 80, 110, 100, 80, 140, 150, 70 };   // fits the window with room for the day arrows
        for (int c = 0; c < cols.Length; c++)
        {
            _table.SetColumnTitle(c, cols[c]);
            _table.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
            _table.SetColumnCustomMinimumWidth(c, widths[c]);
            _table.SetColumnExpand(c, c == 5);
        }
        Kit.FoldDays(_table, _open);
        _table.ItemSelected += () => { TreeItem? it = _table.GetSelected(); if (it != null && !Kit.IsDay(it)) Select(it.GetMetadata(0).AsString()); };
        // Notes are edited in the table: click the picked backup's note.
        _table.ItemEdited += () =>
        {
            TreeItem? it = _table.GetEdited();
            Character? who = Who;
            if (it == null || who == null || Kit.IsDay(it)) return;
            Backup? b = _v.Backups(who.Id).FirstOrDefault(x => x.File == it.GetMetadata(0).AsString());
            if (b != null && b.Note != it.GetText(5).Trim()) { _v.SetNote(who.Id, b, it.GetText(5).Trim()); Say("Note saved.", Kit.Good); }
        };
        _win.Body.AddChild(_table);

        _selLabel = Kit.Label("", null, 13);
        _selLabel.CustomMinimumSize = new Vector2(220, 0);
        _restore = Kit.Btn("Restore this backup", Restore, action: true);
        _copy = Kit.Btn("Copy as export string", Copy);
        _copy.TooltipText = "The game's own Import (title screen) accepts this text.";
        _delete = Kit.Ask("Delete", "Press again to delete", Delete);
        _win.Body.AddChild(Kit.Row(_selLabel, Kit.Label("Click its note to change it.", null, 12, "Dim"), Kit.Spacer(), _copy, _delete, _restore));

        _msg = Kit.Label("", null, 13);
        _msg.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _msg.CustomMinimumSize = new Vector2(600, 0);
        _win.Body.AddChild(_msg);

        // Options.
        var o = v.Options;
        var every = Kit.Spin(new SpinBox { MinValue = 5, MaxValue = 720, Value = o.EveryMinutes, Suffix = "min", CustomMinimumSize = new Vector2(120, 0) });
        every.ValueChanged += x => { o.EveryMinutes = (int)x; v.SaveOptions(); Fill(); };
        var keep = Kit.Spin(new SpinBox { MinValue = 3, MaxValue = 500, Value = o.KeepAuto, CustomMinimumSize = new Vector2(100, 0) });
        keep.ValueChanged += x => { o.KeepAuto = (int)x; v.SaveOptions(); };
        var days = Kit.Spin(new SpinBox { MinValue = 0, MaxValue = 365, Value = o.KeepDays, Suffix = "days", CustomMinimumSize = new Vector2(120, 0) });
        days.ValueChanged += x => { o.KeepDays = (int)x; v.SaveOptions(); };
        _win.Body.AddChild(Kit.Label("Automatic backups", Kit.Parchment, 15, "Heading"));
        Control settings = Kit.Row(
            Kit.Label("Every", null, 13, "Dim"), every,
            Kit.Label("Keep the newest", null, 13, "Dim"), keep,
            Kit.Label("Plus one a day for", null, 13, "Dim"), days,
            Kit.Spacer(), Kit.Btn("Open backups folder", () => { System.IO.Directory.CreateDirectory(v.Root); OS.ShellOpen(v.Root); }));
        _win.Body.AddChild(settings);
        _win.Body.AddChild(Kit.Hint("Made when the game starts and on the timer while the character is open. Backups you make and the ones from before a restore are never removed.", 820));

        _win.Opened += Refresh;
        _v.Changed += () => { if (_win.Visible) Refresh(); };

        _win.SetTour(
            new TourStep("What Anchor does", "Anchor keeps copies of your save, so a mistake (a bad sale, a wrong unlock) can be undone. It backs up on a timer and when the game starts."),
            new TourStep("Which character", "Backups are kept per character. The one you're playing is picked.", () => _who),
            new TourStep("Back up now", "Makes a backup right away. Add a note so you know which is which later.", () => _backup),
            new TourStep("Your backups", "Newest first, in days that fold (click a day). Total level, GP and what changed since the backup before help you find the one you want; click the picked backup's note to change it. The newest starts picked.", () => _table),
            new TourStep("Restore", "Puts that backup back. Anchor saves the current state first, so a restore can be undone too. [b]Copy as export string[/b] gives text the game's own Import accepts.", () => _restore),
            new TourStep("How often", "How often to back up, and how many to keep. One a day is kept for longer as well; those say \"kept for the day\".", () => settings));
    }

    public void Toggle() => _win.Toggle();
    public void SetKeyLabel(string key) => _win.CloseText = key.Length > 0 ? $"Close ({key})" : "Close";

    Character? Who => _who.Selected >= 0 && _who.Selected < _chars.Count ? _chars[_who.Selected] : null;

    static string Num(double v)
    {
        double a = Math.Abs(v);
        return a >= 1e9 ? $"{v / 1e9:0.##}B" : a >= 1e6 ? $"{v / 1e6:0.##}M" : a >= 1e4 ? $"{v / 1e3:0.#}k" : $"{v:N0}";
    }

    static string Ago(DateTime t)
    {
        TimeSpan d = DateTime.Now - t;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago" : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago" : $"{(int)d.TotalDays} days ago";
    }

    static string Why(Backup b) => b.Kind switch
    {
        "timer" => "timer",
        "launch" => "game start",
        "restore" => "before a restore",
        "update" => "before a game update",
        "before" => "before a sale",
        _ => "by you",
    };

    void Refresh()
    {
        // Default to the open character, else keep the pick.
        Guid? keepId = Who?.Id;
        if (KitGame.Current != null && Vault.ActiveId() is Guid active && keepId == null) keepId = active;
        _chars = _v.Characters();
        _who.Clear();
        foreach (Character c in _chars) _who.AddItem(c.InGame ? c.Name : $"{c.Name} (not in the game now)");
        int at = _chars.FindIndex(c => c.Id == keepId);
        if (_chars.Count > 0) _who.Select(at >= 0 ? at : 0);
        Fill();
    }

    void Fill()
    {
        _table.Clear();
        TreeItem root = _table.CreateItem();
        Character? who = Who;
        bool inGame = KitGame.Current != null;
        if (who == null)
        {
            _summary.Text = "No characters yet.";
            _schedule.Text = "Backups start once the game has read its saves.";
            _backup.Disabled = true;
            Select(null);
            return;
        }
        var list = _v.Backups(who.Id);
        _backup.Disabled = !who.InGame;
        _backup.TooltipText = who.InGame ? "" : "This character is not in the game's save list; restore a backup to bring it back.";
        _summary.Text = list.Count == 0 ? "No backups yet." : $"{list.Count} backup{(list.Count == 1 ? "" : "s")}, newest {Ago(list[0].Time)}.";
        _schedule.Text = $"Automatic: when the game starts, and every {_v.Options.EveryMinutes} min while this character is open. "
            + "Kept apart: the last save before a game update, and one before Hold sells by hand (the last 10)."
            + (inGame ? " Restoring works from the title screen." : "");

        // Automatic backups past the newest few are the ones kept as each day's backup.
        var autos = list.Where(b => b.Auto).ToList();
        var daily = new HashSet<Backup>(autos.Skip(_v.Options.KeepAuto));
        _sel ??= list.FirstOrDefault();
        for (int i = 0; i < list.Count; )
        {
            DateTime day = list[i].Time.Date;
            var dayList = list.Skip(i).TakeWhile(b => b.Time.Date == day).ToList();
            TreeItem d = Kit.Day(_table, root, day, $"{dayList.Count} backup{(dayList.Count == 1 ? "" : "s")}", _open, col: 1);
            foreach (Backup b in dayList)
            {
                Backup? older = i + 1 < list.Count ? list[i + 1] : null;
                i++;
                TreeItem t = _table.CreateItem(d);
                t.SetMetadata(0, b.File);
                t.SetText(0, b.Time.ToString("HH:mm"));
                t.SetTooltipText(0, $"{b.Time:dddd, MMM d, HH:mm} ({Ago(b.Time)})");
                t.SetText(1, Why(b) + (daily.Contains(b) ? ", kept for the day" : ""));
                t.SetTooltipText(1, daily.Contains(b) ? "Past the newest automatic backups you keep, so it stays as this day's backup." : "");
                t.SetCustomColor(1, b.Auto ? Kit.Dim : Kit.Link);
                t.SetText(2, b.TotalLevel.ToString("N0"));
                t.SetText(3, Num(b.Gp));
                t.SetCustomColor(3, Kit.Gold);
                t.SetText(4, older == null ? "" : Change(older, b));
                t.SetCustomColor(4, Kit.Dim);
                t.SetText(5, b.Note);
                t.SetTooltipText(5, b.Note.Length > 0 ? b.Note : "Click to add a note");
                t.SetEditable(5, true);
                t.SetText(6, $"{b.Bytes / 1024.0:0} KB");
                t.SetCustomColor(6, Kit.Dim);
                if (_sel != null && b.File == _sel.File) { d.Collapsed = false; t.Select(0); }
            }
        }
        if (list.Count == 0)
        {
            TreeItem t = _table.CreateItem(root);
            t.SetText(1, "No backups for this character yet. Back up now makes one.");
            t.SetCustomColor(1, Kit.Dim);
        }
        Select(_sel?.File);
    }

    /// <summary>" You'd lose 3 levels and 12.4k GP made since then.": what going back to <paramref name="b"/> undoes.</summary>
    static string Loss((int TotalLevel, long Gp, DateTime Saved)? now, Backup b)
    {
        if (now is not { } c) return "";
        int lv = c.TotalLevel - b.TotalLevel;
        long gp = c.Gp - b.Gp;
        var lose = new List<string>();
        var gain = new List<string>();
        if (lv != 0) (lv > 0 ? lose : gain).Add($"{Math.Abs(lv)} level{(Math.Abs(lv) == 1 ? "" : "s")}");
        if (gp != 0) (gp > 0 ? lose : gain).Add($"{Num(Math.Abs(gp))} GP");
        string saved = $" Its save now: level {c.TotalLevel:N0}, {Num(c.Gp)} GP, from {c.Saved:MMM d, HH:mm}.";
        if (lose.Count == 0 && gain.Count == 0) return saved + " Same level and GP as the backup.";
        string text = saved;
        if (lose.Count > 0) text += $" You'd lose {string.Join(" and ", lose)} made since then.";
        if (gain.Count > 0) text += $" You'd get back {string.Join(" and ", gain)}.";
        return text;
    }

    /// <summary>"+1 level, +600 GP": how far this backup is from the one before it.</summary>
    static string Change(Backup before, Backup b)
    {
        var parts = new List<string>();
        int lv = b.TotalLevel - before.TotalLevel;
        long gp = b.Gp - before.Gp;
        if (lv != 0) parts.Add($"{(lv > 0 ? "+" : "")}{lv} level{(Math.Abs(lv) == 1 ? "" : "s")}");
        if (gp != 0) parts.Add($"{(gp > 0 ? "+" : "-")}{Num(Math.Abs(gp))} GP");
        return parts.Count == 0 ? "no change" : string.Join(", ", parts);
    }

    void Say(string text, Color color)
    {
        _msg.Text = text;
        _msg.Modulate = color;
    }

    void Select(string? file)
    {
        Character? who = Who;
        _sel = who == null || file == null ? null : _v.Backups(who.Id).FirstOrDefault(b => b.File == file);
        bool on = _sel != null;
        _confirmUntil = 0;
        _copy.Disabled = _delete.Disabled = !on;
        bool inGame = KitGame.Current != null;
        _restore.Disabled = !on || inGame;
        _restore.Text = "Restore this backup";
        _restore.TooltipText = inGame ? "Return to the title screen first: the open character would save over a restore within seconds." : "";
        _selLabel.Text = _sel == null ? "" : $"Picked: {_sel.Time:MMM d, HH:mm}, level {_sel.TotalLevel:N0}";
    }

    void BackupNow()
    {
        Character? who = Who;
        if (who == null) return;
        string? why = _v.TakeBackup(who.Id, "manual", _note.Text, out Backup? made);
        if (why != null) { _msg.Text = "Not backed up: " + why; _msg.Modulate = Kit.Bad; return; }
        _note.Text = "";
        _sel = made;
        _msg.Text = $"Backed up {who.Name}.";
        _msg.Modulate = Kit.Good;
        Fill();
    }

    async void Restore()
    {
        Character? who = Who;
        Backup? b = _sel;
        if (who == null || b == null) return;
        // Two clicks: the first arms it for 10 seconds, with what going back would undo.
        double now = Time.GetTicksMsec() / 1000.0;
        if (now > _confirmUntil)
        {
            _confirmUntil = now + 10;
            _restore.Text = "Click again to restore";
            _msg.Text = $"This replaces {who.Name}'s save with the one from {b.Time:MMM d, HH:mm}.{Loss(_v.Current(who.Id), b)} The current save is backed up first, so you can undo it.";
            _msg.Modulate = Kit.Gold;
            return;
        }
        _confirmUntil = 0;
        _restore.Disabled = true;
        _msg.Text = "Restoring...";
        _msg.Modulate = Kit.Text;
        string err = await _v.Restore(who.Id, b);
        _msg.Text = err.Length == 0 ? $"Restored {who.Name} to {b.Time:MMM d, HH:mm}. Load the character to play from there." : err;
        _msg.Modulate = err.Length == 0 ? Kit.Good : Kit.Bad;
        Refresh();
    }

    void Copy()
    {
        Character? who = Who;
        if (who == null || _sel == null) return;
        string? text = _v.Text(who.Id, _sel);
        if (text == null) { _msg.Text = "The backup file is missing."; _msg.Modulate = Kit.Bad; return; }
        DisplayServer.ClipboardSet(text);
        _msg.Text = "Copied. The game's Import on the title screen accepts it (as a new character).";
        _msg.Modulate = Kit.Good;
    }

    void Delete()
    {
        Character? who = Who;
        if (who == null || _sel == null) return;
        _v.Delete(who.Id, _sel);
        _sel = null;
        _msg.Text = "Deleted.";
        _msg.Modulate = Kit.Text;
    }
}
