namespace Astrolabe.Logbook;

static class Help
{
    public const string Text = """
[b]Logbook[/b] counts what you gain while you play.

[b]This session[/b]: XP per hour for each skill (last 10 minutes; hover for the whole session), levels gained, time to the next level, actions or kills, every item's net (gained less used: red when you used more) with its worth per hour, and currencies. The tables are as tall as what's in them.
[b]Notable drops[/b]: rare drops; untick [i]Only rare drops[/i] to also list each item the first time it comes in this session. Rare goes by the game's own odds for what you were doing: 1 in 200 or rarer, or from a thieving target's rare loot; the line shows those odds. Opening a chest or a nest counts too: what its drop list colors rare, very rare or legendary (2.5% or less), with that chance. Names take the game's rarity colors. Farm harvests, ranching, the grain mill, shop buys and dungeon rewards are never rare.
[b]Luck[/b]: every drop of 2.5% a roll or less (and a thieving target's rare loot) from what you did this session: how many times it was rolled (each action, kill or container opened), how many came against how many the game's base odds expect, and how long since the last one ("1,900 opened, 3.2× its odds" is a dry streak three times as long as usual). The top line adds it all up. Bonuses that raise drop chances make you look luckier.
[b]Past sessions[/b]: the last 60, kept when you close the game or press [i]Start a new session[/i], by day (days fold; each says its play time and XP). The newest opens by itself.
[b]Last time away[/b]: what changed while the game caught up on offline time. It is kept out of the per-hour rates.
[b]Welcome Back[/b]: when the game's own summary has more skill cards than fit across the screen, Logbook makes the row scroll side to side (the bar, or the mouse wheel over the cards).

The small panel shows your XP and GP per hour: drag it anywhere, "–" folds it, click it to open the Logbook. [b]Tour[/b] has a walk through each tab.
""";
}
