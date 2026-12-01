namespace Astrolabe.Hold;

static class Help
{
    public const string Text = """
[b]Hold[/b] shows what your bank is worth and sells what you do not want to keep. [b]Tour[/b] has a walk through each tab.

[b]Bank[/b]: what the whole bank and each tab sells for (with your sale bonuses). Tab buttons use your tab names from the game and follow when you rename one. Click a tab button to show only that tab; search and filter the table. The top row starts picked; click any row to give it a rule or sell it.
[b]Rules[/b]: pick an item, then [i]Keep some, sell the rest[/i] or [i]Junk: always sell all[/i], and [i]Save rule[/i]. [i]Sell by my rules now[/i] sells what the rules allow (the line beside it says what first); [i]Sell by my rules automatically[/i] does it every 10 seconds. Locked bank stacks are never sold.
[b]Bury all[/b] and [b]Open all[/b] (Bank tab): bury every buryable item for its currency, or open every chest and pack you can open. A line first says what they would use and give; press Bury or Open to go ahead. Locked stacks and what your rules keep are left alone.
[b]Cleanup[/b]: what in your bank is safe to sell. [i]Spare[/i]: copies of gear beyond what you can wear (one, or two rings). [i]Outgrown[/i]: gear another piece you own (in the bank or worn) beats on every stat. [i]Unused[/i]: items nothing in the game needs. Gear that is also an ingredient or upgrade material, gear with bonuses or in a set, and locked stacks are never listed. The groups fold (click a group's name; the line says how many and what they'd sell for). Tick items, then sell them now (the button says for how much) or [i]Give ticked a rule[/i] so your rules sell them from now on. The item data comes from Astrolabe Tools when it runs on this PC, else the wiki, once a day.
[b]Shop[/b]: every purchase the game shows you, with its cost and whether you can buy it (locked ones say what they need). Purchases with the same name (a "+25 Bank Slots" per skill) show what unlocks each. Each row is its own purchase with its own rule; a rule goes away once its upgrade is owned (or its "buy once" item bought); the tab refreshes every few seconds. Pick one to give it a rule:
  [i]Buy as soon as I can[/i] for upgrades with a buy limit (bank slots, stations, permits). [i]Add a buy rule to every upgrade shown[/i] (press it twice) adds it to every upgrade in the table, so filter by category first.
  Items with no buy limit (arena gear, arrows, buckets, charms) get [i]Buy once as soon as I can[/i] (only offered until you have bought it) or [i]Keep ... stocked[/i]: Hold buys until you have that many in the bank. Sell rules never sell below a stocked amount. With Course installed, an item a skill makes (arrows, buckets) shows which skill and [i]Make ... with Course[/i]: Course's planner opens on it with what the stock rule is short of (or what you'd buy), to make them instead of buying.
  Purchases that give no item can only be bought by hand. [i]Never spend below[/i] sets a reserve for each currency; item costs never take an item below its keep amount in Rules. Tick [i]Buy by my shop rules automatically[/i] to check every 10 seconds.
  [i]Buy order[/i]: [i]Cheapest first[/i] buys what takes the smallest share of your money first. [i]In my order[/i] numbers your rules (change it with [i]Earlier[/i] and [i]Later[/i]); one you can't afford yet makes later rules paid with the same currency or item wait, so it gets saved up for. With Beacon installed, you can get alerts when a rule buys something or a purchase with a rule unlocks.
With Anchor installed, selling by hand (a whole stack, ticked Cleanup items, or [i]Sell by my rules now[/i]) backs your save up first, so it can be undone.
[b]History[/b]: every sale and purchase Hold made, by day (days fold; each says what was sold and spent), with today's and the all-time totals. [i]Show[/i] picks sales, purchases or both.
""";
}
