# Astrolabe Logbook

What you gained this session and how fast. Built on Astrolabe Loader. **F7** opens it (rebindable in the F1 Mods menu).

## Tabs

- **This session:** XP gained per skill, XP per hour (last 10 minutes; hover for the whole-session rate), levels gained, time to the next level at the current pace, and actions or kills. Below that, every item's net (gained less used) with a per-hour rate and worth, and each currency (GP, slayer coins) gained and spent.
- **Notable drops:** rare drops (and, if you untick Only rare drops, items you got for the first time this session). Rare: the game's own odds for what you were doing are 1 in 200 or rarer, or the item is from a thieving target's rare loot; the line shows those odds ("about 1 in 238 actions"). Opened chests and nests count too: what the game's drop list colors rare, very rare or legendary (2.5% or less), shown with that chance ("legendary: 0.17% from Eagle Nest"). Names take the game's rarity colors. Items the game gives no odds for (farming, the mill, dungeon rewards) are never called rare. "Only rare drops" hides the rest.
- **Luck:** every drop of 2.5% a roll or less (and a thieving target's rare loot): how many times it was rolled (actions, kills, containers opened), how many came against how many the game's base odds expect, and the dry streak since the last one ("1,900 opened, 3.2× its odds"). One line adds it all up: luckier or unluckier than average.
- **Past sessions:** the last 60 sessions by day, with their XP, levels, currencies, top items and rare drops. The newest opens by itself.
- **Options:** the panel, and putting it back in its first spot.

## History

Every half hour of play (and right after time away) Logbook adds a line to `history\<character>.jsonl`: XP and level per skill, currencies and your bank's sell value. Astrolabe Tools charts it under History and uses it to estimate goals at your real pace.

## Time away

The game's Welcome Back summary scrolls side to side when its skill cards don't fit across the screen, so you don't need to lower the UI scale to see them all.

Offline progress is not counted in the per-hour rates. When the game catches up on time you were away, including after loading the game, what changed shows on its own as **Last time away**.

## Panel

A small panel with the skills you are training (XP per hour, time to the next level) and GP per hour. It starts bottom-left, beside the skill list. Drag it anywhere and it stays there. "–" folds it to one line. Click it to open the Logbook.

A session starts when you load a character and ends when you close the game or press **Start a new session**.
