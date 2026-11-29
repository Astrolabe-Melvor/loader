namespace Astrolabe.Logbook;

static class Help
{
    public const string Text = """
[b]Logbook[/b] counts what you gain while you play.

[b]This session[/b]: XP per hour for each skill (last 10 minutes; hover for the whole session), levels gained, time to the next level, actions or kills, every item's net (gained less used: red when you used more) with its worth per hour, and currencies. The tables are as tall as what's in them.
[b]Notable drops[/b]: rare drops; untick [i]Only rare drops[/i] to also list each item the first time it comes in this session. Rare means at most once per 40 actions of what you were doing. Only what that action itself gave can be rare: farm harvests, ranching, the grain mill, opened items and shop buys never are.
[b]Past sessions[/b]: the last 60, kept when you close the game or press [i]Start a new session[/i], by day (days fold; each says its play time and XP). The newest opens by itself.
[b]Last time away[/b]: what changed while the game caught up on offline time. It is kept out of the per-hour rates.

The small panel shows your XP and GP per hour: drag it anywhere, "–" folds it, click it to open the Logbook. [b]Tour[/b] has a walk through each tab.
""";
}
