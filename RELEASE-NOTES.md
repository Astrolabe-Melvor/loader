Extract the zips into the Melvor Idle 2 game folder (next to the game's program): the loader first, then any mods. `AstrolabeAll` has everything. Linux and Steam Deck: the `-Linux-` zips for the native game, the Windows zips under Proton; mod zips are the same on both. Close the game first when updating; your settings are kept.

Already using Melvor Mod Loader? Keep it and extract only the mod zips you want. Astrolabe mods now run on either loader. Update all Astrolabe mods together with this release.

## 0.5.9
- Chart 0.1.0 (new, F2): a combat simulator using the game's own combat on a hidden copy of you. Ranks every fight per hour with 95% ranges (slayer tasks too), compares setups on the same dice, and finds the best gear, prayers, potions and spell for a fight or a drop, the best of what you own, and the items and upgrades worth getting.
- Course 0.16.0: equip tasks keep the item on when Chart finds it's an upgrade for the fight you're in.
- Course 0.16.0: Mastery Guild steps: work through a skill's guild tasks, quickest points first, until a rank ("Fishing until Skilled Angler").
- Course 0.16.0: fishing for guild tasks picks the priority fish and bait that help each task (yours go back after).
- Course 0.16.0: equip tasks done for you: the item goes on for a moment, your gear goes straight back.
- Course 0.16.0: Mastery tab: every guild's rank, the next one, time to it, and queue to it in one click.
- Course 0.16.0: Hunting picks trapless or the best trap, bait for guild tasks that need it, and times every hunting guild task.
- Course 0.16.0: "times" goals count felled trees, mined ores and finished smithed or crafted items, not each swing or strike (#4).
- Course 0.16.0: chain saved queues (load and start another when one ends), and per-queue "take finished steps off".
- Course 0.16.0: optional: the game follows the queue to each skill's page.
- Course 0.16.0: Plan an item can avoid Thieving, Combat drops, Shops or Chests (cook the Apple Pie, don't thieve it).
- Course 0.16.0: right-click a making step and pick "Make what it needs first" to plan the missing ingredients before it.
- Course 0.16.0: "time passes" takes hours and minutes.
- Course 0.16.0: hunting steps can run until the animal's journal reaches a level.
- Course 0.16.0: toolbelt sets top a consumable up to its refill amount and leave the rest in the bank (thanks luosky, #5).
- Beacon 0.5.4: Mastery Guild rank-up alert.
- Spyglass 0.5.3: item tooltips show the guild tasks the item counts toward.

## 0.5.8
- Course 0.15.1: name a group when you make one, and rename any group (right-click).
- Course 0.15.1: drag a step into or out of a group, or right-click it to put it in the group next to it; Up and Down reorder inside a group.
- Course 0.15.1: adding the same saved queue or code twice makes two separate groups.
- Thanks to luosky for the idea (loader #3).

## 0.5.7
- Course 0.15.0: Pause keeps your place: Resume carries on with the same step, count and timer kept.
- Course 0.15.0: fixed "done N times" steps showing a negative count after a restart or the title screen.
- Course 0.15.0: Astrology steps can stop at an amount of knowledge, or when the next minor node can be unlocked.
- Course 0.15.0: agility course steps can stop when the technique the course trains reaches a level.
- Course 0.15.0: combat switches to other food from the bank when the fight's food runs out, and puts on more arrows or bolts when they run out.
- Course 0.15.0: toolbelt sets can take an item off a slot (the stealth potion for easy targets).
- Loader 0.5.7: a Support on Ko-fi button at the bottom of the Mods menu (F1).

## 0.5.6
Works with game 0.11.8.
- Logbook 0.4.4: the Welcome Back summary scrolls side to side when it doesn't fit, no need to lower your UI scale.
- Spyglass 0.5.2: the tooltip panel stays clear of the game's new "Hold Shift" line.
- Course 0.14.7: turns on a waiting rare event bonus (Aurora) when a step trains its skill.

## 0.5.5
- Course 0.14.6, Hold 0.7.3, Logbook 0.4.3, Spyglass 0.5.1, Beacon 0.5.3: bank stacks with Placeholder ticked count again (Course's thieving and agility food, Hold's Open all and Bury all, and more skipped them).
- Course 0.14.6: Mage Tower targets work: the Fire Wizard Hat and Robes go on from the bank (after the step's set), instead of the targets showing as locked and steps being skipped. Locked actions say what they need.
- Course 0.14.6: the whole queue's time left and when it should be done.
- Course 0.14.6: right-click to make ticked steps a group, or take one step out of its group.
- Logbook 0.4.3: rare drops go by the game's own drop odds (1 in 200 or rarer, or a thieving target's rare loot), so common loot no longer shows up as rare. Chests and nests you open count too, by the game's own rarity colors.
- Logbook 0.4.3: a Luck tab: rare drops you got against what the odds expect, and dry streaks.
- Spyglass 0.5.1: the tooltip panel no longer stretches when Shift shows gear stats, and no longer lags behind the tooltip. Chances show in the game's rarity colors.
- Anchor 0.3.2: backs up before a game update and before Hold sells by hand. Restore says what you'd lose before you confirm, and Logbook starts a fresh session from the restored save.
- Hold 0.7.3: shop items a skill makes can be planned in Course instead of bought.
- Wiki and Spyglass: drop chances are per action (a Craftsman's Molten Glass is 1.5%, not 10%).

## 0.5.4
- Course 0.14.5: a new Open from bank step opens chests, packs and clumps (down to an amount you keep). Plan an item uses them: Seaweed plans fishing Seaweed Clumps, then opening them.
- Course 0.14.5: Fastest XP from the bank picks only what the bank can feed. Gathering its own ingredients opens chests and clumps, and Fastest XP buys what no skill makes (Sushi Base), so it can level through sushi from an empty bank.
- Course 0.14.5: default toolbelt sets per skill, put on by every step of that skill without its own set.
- Course 0.14.5: a Buy from shop step you can't buy from yet makes the item instead when a skill can (Sushi Base before Skilled Chef).
- Loader 0.5.4, Course 0.14.5, Beacon 0.5.2, Deckhand 0.3.3, Hold 0.7.2, Logbook 0.4.2: unticked check boxes are easy to see.

## 0.5.3
- Spyglass 0.5.0: the tooltip panel matches the game's tooltip, with skill icons, what you can do now first and its rate per hour (with Course), locked ways dimmed with what they need, and a choice of always, while holding Shift, or never. Shift+F10 over an item plans it in Course.
- Course 0.14.4: training a skill you can't train yet plans what opens it first (Astrology's first constellation needs Woodcutting 8 or Farming 6; the plan trains the quicker one). It waited on "nothing to train yet".

## 0.5.2
- Course 0.14.3: no longer starts actions you haven't unlocked. A step checks the game's requirements first and stops, saying what it needs, if something is still locked. Please update.
- Course 0.14.3: planning a locked item plans its unlock: levels, Astrology training, and studying the constellation until you observe the place.
- Course 0.14.3: Add a step adds what opens a locked action with it, or explains why it can't. Planning goes through locked ingredients too (Moonlight Minnow: train Cooking, open Moonlit Stream, fish, cook).
- Course 0.14.3: planned steps and unlock steps stay together as a foldable group that moves as one.
- Spyglass 0.4.0: hover an item anywhere and press F10 to look it up; item tooltips show how to get the item (can be turned off). Thanks to luosky for the idea.
- Deckhand 0.3.2: the mill only switches to unlocked products.

## 0.5.1
- Loader 0.5.1: Preview in Report a bug shows the whole report before you copy it.
- All mods (Anchor 0.3.1, Beacon 0.5.1, Course 0.14.2, Deckhand 0.3.1, Hold 0.7.1, Logbook 0.4.1, Spyglass 0.3.1): windows no longer grow for nothing when a list refreshes, and shrink back when you hide Preview or Help.

## 0.5.0
A look over every mod's window, like Course got in 0.4.5, and Linux support.
- Linux and Steam Deck: new `AstrolabeLoader-Linux` and `AstrolabeAll-Linux` zips for the native game.
- All mods: tabbed windows size to each tab; drag the corner to keep a size per tab, double-click it to fit again.
- Hold 0.7.0: bank tabs show your own tab names, Cleanup groups fold, Shop columns fit, History by day with a filter, and a tour per tab.
- Beacon 0.5.0: four sections (Alerts, Sound, Discord, Recent), grouped alerts, readable sound names you can hear on hover.
- Logbook 0.4.0: a Net column, tables that fit, rare drops only by default, past sessions by day with the newest open.
- Anchor 0.3.0: what changed since the backup before, backups by day, notes edited in place.
- Spyglass 0.3.0: recipes show what they take, columns fit, a filter for what's in your bank.
- Deckhand 0.3.0: tidier settings, green or yellow status per section, the log by day.
- Course 0.14.1 and Loader 0.5.0: small fixes; the Mods menu says what each mod is for.

## 0.4.5
- Course 0.14.0: Sacrificial Anvil and Astral Offerings. Steps that don't count items can use them (tick "Mode"); Course turns them on for the step and back after. Most GP uses the anvil by itself (about 5% more GP than selling); Fastest XP when ticked.
- Course 0.14.0: thieving and agility food has its own Options section: eats the cheapest per HP first (or the biggest heal), a food table with heals, counts, GP per HP and bonuses, combat food saved for combat unless ticked, and what happens when a step runs out of healing food (keep going, next step, make more and come back, or idle until there's food). Make more can leave your bank stock alone and previews what it will make.
- Course 0.14.0: Options are split into four sections: Queue, Gear and combat, Thieving and agility, Display.
- Course 0.14.0: Saved and shared shows whether your queue changed since you saved it, lists saved queues with their steps, and previews a pasted share code before adding it (or replacing your queue, or saving it as new). Rename, Add to my queue, and undoable Load.
- Course 0.14.0: Add a step and Plan an item tidied up: Add step at the bottom, steps can go after the selected one or at the top, and Plan can gather every ingredient so your bank stock stays.
- Course 0.14.0: right-click a step for Edit, Duplicate, Move and Remove. Toolbelts show what's on now, Slayer groups its rules, History folds by day, highlights what needs a look until you've seen it (you pick what counts), can show only those lines, clears by age, and keeps a set number of lines.
- Course 0.14.0: the Tour button has a walk through each tab.
- Course 0.14.0: thieving and agility no longer eat the sushi as plain food: the food check now also runs while the game catches up on time away, heals a little earlier, and never heals with bonus food. With no plain food in the bank it tells you once.

## 0.4.4
- Course 0.13.0: Most GP and Fastest XP can now use only actions that need nothing from the bank, or gather their own ingredients first (self-funded, ranked by GP or XP per hour of your own time, and your existing stock is left alone). Pick it under "materials" when adding the step. Add a step also shows the top five picks right now, with their GP or XP per hour.

## 0.4.3 fixes
- Course 0.12.2: the planner data now downloads without Astrolabe Tools running. Before, Most GP, Fastest XP and Plan an item waited on "planner data not loaded" for most players. Steps above a "Run from here" no longer show as "done".

## 0.4.2 fixes
- Logbook 0.3.3: farm harvests, ranching, the grain mill, opened items and shop buys no longer show up as rare drops.

## 0.4.1 fixes
- Course 0.12.1: steps whose goal was already met show "already met" instead of a red "skipped"; clearer Agility best-path names.
- Hold 0.6.1 and Logbook 0.3.2: small wording fixes ("1 rule"; "idle" instead of 0 XP per hour).

## Course 0.12.0
- Runs while the game is closed: when the game catches up on time away, steps that reach their goal move on to the next. History shows when each happened; alerts play once you are back.
- A Queue button on every skill and combat page opens Add a step with that page's action already picked. Options can turn it off.

## Hold 0.6.0
- Bury all and Open all on the Bank tab. A confirm line shows what goes first. Locked stacks and the amounts your rules keep are left alone.

## Loader 0.4.0
- The window kit moved into each mod, so the mods no longer need Astrolabe Loader. Window settings now live in `mods\windows.json` (moved over automatically). The log is now `AstrolabeLoader.log` in the game folder.

Tested on game version 0.11.7. Found a bug? Mods menu (F1) > Report a bug.
