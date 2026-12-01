namespace Astrolabe.Anchor;

static class Help
{
    public const string Text = """
[b]Anchor[/b] keeps backups of your saves, so a mistake (or a bad mod) can be undone.

[b]Automatic[/b]: every character when the game starts, and the open character on a timer (30 minutes unless you change it). A save that has not changed is not backed up again. Anchor keeps the newest automatic backups and one a day for the last few days (marked "kept for the day"); older automatic ones are deleted.
[b]Before big changes[/b]: the first time the game starts after an update, each character's last save from the old version is kept ("before a game update"; never deleted for you). Hold asks for a backup just before it sells by hand (a whole stack, ticked Cleanup items, or Sell by my rules now), once a minute at most; the last 10 are kept ("before a sale", with what was sold in the note).
[b]Back up now[/b]: a backup you make yourself, with an optional note ("before spending marks"). These are never deleted for you.
[b]The list[/b]: newest first, by day (days fold). [i]Since last[/i] shows the change in total level and GP since the backup before it, to find the backup you want. The newest starts picked; click a picked backup's note to change it.
[b]Restore[/b]: from the title screen only (an open character would save over it). Pick a backup, click [i]Restore this backup[/i], read what it says you would lose (levels and GP since then), and click again within 10 seconds. The current save is backed up first, so a restore can be undone. It goes through the game's own save code, so Steam Cloud gets the restored save too.
[b]Copy as export string[/b]: the same text as the game's own Export; its Import on the title screen accepts it.
A character deleted from the game still shows its backups here; restoring one brings it back.

Backups are in mods\Anchor\backups, one folder per character.
""";
}
