namespace Astrolabe.Chart;

static class Help
{
    public const string Text =
        "[b]What Chart does[/b]\n" +
        "Chart answers \"what does an hour of this fight give me, what does it cost, and will I die?\" without fighting. It takes a copy of your character, loads it into a hidden second game, and runs the game's own combat on it. Nothing is re-created from formulas, so everything the game does is in the numbers: levels, gear, bonuses, prayers, potions, auto-eat, special attacks and the enemy's passives. The copy is never saved and never touches your save file.\n\n" +
        "[b]Fights[/b]\n" +
        "Tick fights on the left (whole areas, single enemies, dungeons). The Tick buttons work on what the search box shows: All, Unlocked, Slayer (every enemy a slayer master gives) or Clear. Press Simulate ticked. Accuracy sets how long each fight runs: game time, not waiting time, so an hour of fighting usually takes well under a second. The bar under the tabs shows fights done and time left.\n" +
        "Click a column title to sort by it; the best value of each column is gold. Hover a number for its 95% range: the fight is cut into ten equal parts, and how much they differ says how far the whole could be off. Click a fight for everything about it: XP per skill, loot, supplies used, dungeon runs, and how long each rare drop takes on average.\n" +
        "Style XP is the XP of the skills your stance trains; Hitpoints, Prayer and Slayer come on top. Gold is gold picked up plus what the loot sells for; Profit takes off what the supplies used would sell for. Safe means no deaths and hitpoints never under 20%.\n" +
        "\"Fight as if on a slayer task\" gives slayer coins and XP for every kill of an enemy a slayer master can give: tick Slayer, simulate, sort by Slayer/h, and you have your tasks ranked.\n\n" +
        "[b]Compare[/b]\n" +
        "Tick \"Compare with\" and the setups to compare (B and saved setups). Every fight then runs once as you are (A) and once with each, on the same dice. The table shows one of them (choose it on the right): its value and the difference from A, green or red when more than luck, grey when the range of the difference includes none.\n\n" +
        "[b]Setups[/b]\n" +
        "Setup B: any gear (owned or not), prayers, potions, stance, spell, food and levels. \"As you are\" keeps what you have. Levels start at yours; raise one for \"what if I had 70 Attack\". Gear you can't wear yet only goes on when B's levels are high enough, as in the game. Unlimited supplies keeps food, runes, ammo, potions and prayer points from running out while still counting what was used. Measure reads the game's own numbers for A and B against an enemy (hit chances, max hit, damage a second, evasion) without fighting.\n\n" +
        "[b]Best setup[/b]\n" +
        "Choose a fight and a goal: a number, or the fastest drop of an item. Every choice for each slot is first measured with the game's own numbers, without fighting, and choices another one beats on every number are dropped. The rest race on the same dice: short fights first, longer ones as the field shrinks. A slot only changes when the new choice is better by more than luck, and passes repeat until one changes nothing. The table fills in as it goes: the best so far in gold, and what each slot adds.\n" +
        "\"Anything you can wear, and upgrades\" also tries gear you don't own and item upgrades of what you do (with their cost), and gives the best of what you own as well. Upgrade now does an upgrade from your bank, the same as the bank's Upgrade Item button. Equip the best you own puts it on, as the equipment screen would.\n\n" +
        "[b]Speed[/b]\n" +
        "The first fights of a run check that a copy put back after a fight fights exactly like a fresh one. When it does (fast mode), each core keeps one copy for all its fights; when not, every fight loads a fresh copy (about a second each). Speed sets how many cores are used; each needs a few hundred MB of memory.\n\n" +
        "[b]With other Astrolabe mods[/b]\n" +
        "Add to Course puts the fight in Course's queue. Course asks Chart whether an item from an equip task is an upgrade for the fight you're in, and keeps it on when it is.";
}
