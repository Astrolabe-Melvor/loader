# Astrolabe Chart

A combat simulator. Built on Astrolabe Loader (runs on Melvor Mod Loader too). **F2** opens it (rebindable in the F1 Mods menu).

Chart never re-creates the game's combat formulas. It writes a copy of your character straight to memory with the game's own save writer (your save file is never touched), loads it into a hidden second game, and runs the game's own combat there. Everything the game does is in the numbers: levels, gear, bonuses, prayers, potions, auto-eat, special attacks, enemy passives. The copy is never saved.

- **Fights:** tick areas, enemies and dungeons (or All, Unlocked, Slayer), choose the accuracy and simulate. Per hour: style XP, all XP, kills, gold (coins plus what the loot sells for), profit after supplies, slayer coins, deaths, food, each with a 95% range. Sort by any column; the best of each is marked. Details show loot, supplies and XP by skill, lowest hitpoints, biggest hit, first death, dungeon runs, and how long each rare drop takes. "As if on a slayer task" ranks slayer enemies by coins and XP. Fight it starts the fight in the game; Add to Course queues it.
- **Progress:** a bar with fights done, time left and fast or slow mode; Best setup shows the slot, round and current leader as it goes.
- **Compare:** every fight on the same dice as you are (A) and with setup B or saved setups. Differences are coloured only when they are more than luck.
- **Setups:** any gear, owned or not, prayers, potions, stance, spell, food and levels. Measure shows the game's own numbers for A and B against an enemy (hit chances, max hit, damage a second) without fighting.
- **Best setup:** the best gear, prayers, potions and spell for one fight and a goal (a number, or the fastest drop of an item), from what you own or anything you can wear plus item upgrades of what you own, optionally never dying. Choices are measured first with the game's numbers and the ones beaten everywhere dropped, so racing starts small. Also the best of what you own, a safer setup, the items and upgrades worth getting with cost, and close calls. Equip the best you own and Upgrade now use the game's own equip and upgrade.
- **Fast:** a worker reuses one copy, put back after each fight through the game's own calls, after checking that a put-back copy fights exactly like a fresh one. Fights run on background threads, leaving the game smooth.

Other mods can ask Chart: `chart.upgrade` (is this item better for the fight you're in?), `chart.rates` (kills, XP and deaths an hour for a fight). Course uses the first after its equip tasks.

Settings and saved setups are in `mods\Chart\settings.json`.
