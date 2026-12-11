namespace Astrolabe.Spyglass;

static class Help
{
    public const string Text = """
[b]Spyglass[/b] looks up any item: where it comes from (recipes, monster and dungeon drops with their chances, chests, shops, quests), what uses it, and what it unlocks.

Search on the left, or show only what's in your bank (or isn't). A recipe line names what it takes ("1 Adamant Bar"). Double-click a blue line to look that item up; anything else opens in the wiki. [i]Back[/i] returns. [i]Plan it in Course[/i] opens Course's planner on the item with the amount you set.

Hover an item anywhere in the game (a bank slot, a shop, a drop list) and press the Spyglass key ([i]F10[/i]) to open it here. Press it again, or away from items, to close. [i]Shift+F10[/i] over an item opens Course's planner on it.

The game's item tooltips get a [i]How to get it[/i] panel under them: the first few ways to get the item, with the skill's icon. With Course installed, what you can do now comes first with about how many an hour it gives, and locked ways are dimmed with what they need. Open Mastery Guild tasks the item counts toward (gain it, or equip it) are listed in gold under them. Chances take the game's rarity colors (pale yellow 2.5% or less, cyan 1% or less, magenta 0.2% or less), here and in the window. Under the item list, pick when it shows: always, only while you hold Shift, or never.

The data comes from Astrolabe Tools when it runs on this PC, otherwise from the wiki, and is kept for offline use.
""";
}
