# Changelog

## 0.5.8
- Course 0.15.1: name a group when you make one from ticked steps, and rename any group from its right-click menu. Groups keep their name down to their last step (taking steps out used to dissolve a group left with one).
- Course 0.15.1: steps move into and out of groups. Drag a single step among a group's steps or onto its heading to add it, or outside the group to take it out; right-click a step next to a group to put it in the group above or below. Up and Down move a step inside its group, and out of it past the first or last step. The heading still moves the whole group.
- Course 0.15.1: adding the same saved queue or share code twice makes two groups, instead of one group split across the list.
- Thanks to luosky, whose pull request (loader #3) suggested named groups and moving steps in and out of them.
- Loader 0.5.8: no changes; the version number moves with each release.

## 0.5.7
- Course 0.15.0: Pause keeps your place. Resume carries on with the same step, keeping its count and timer (paused time, and items or actions that come in while paused, don't count). Pausing on a full bank works the same way. It used to start the step over (asked for on Nexus).
- Course 0.15.0: a "done N times" step could show a negative count (-380 / 1000) after the game restarted or went to the title screen mid-step: the count came from a tally that started again at 0. The step now keeps its own count, saved with the queue, and only counts while it is the step being run (reported on Nexus).
- Course 0.15.0: studying a constellation can stop when it has an amount of knowledge, or enough to unlock a minor node (you still pick the node yourself). The State column shows nodes open and knowledge, with time left.
- Course 0.15.0: an agility course step can stop when the technique the course trains reaches a level (Evade trains Evading), not only Train a technique steps (asked for on Nexus).
- Course 0.15.0: when a fight's food runs out, other food from the bank goes on (the fight's bonus food first, then the biggest heal; never thieving or agility bonus food, or food hidden in the game's food list) instead of the step stopping. With none left, it makes more, waits or stops, as the Thieving and agility food option says (asked for on Nexus).
- Course 0.15.0: when arrows or bolts run out, the strongest in the bank that the weapon fires go on, scored against the monster; with none left the step stops. It used to keep fighting without attacking (asked for on Nexus).
- Course 0.15.0: a toolbelt set can take an item out of a slot ("take off"), so a set for easy thieving targets can make sure the stealth potion is off (asked for on Nexus).
- Loader 0.5.7: the Mods menu (F1) has a Support on Ko-fi button at the bottom. Astrolabe stays free.

## 0.5.6
Checked against game 0.11.8: no mod used anything that changed. The wiki, Spyglass and Course's planner pick up the new data (Blessed Cores in Firemaking, the drop rate buffs, Ivory Athenaeum needing its gear) once the wiki is rebuilt.
- Logbook 0.4.4: the game's Welcome Back summary scrolls side to side when its skill cards don't fit across the screen, instead of running off the sides (mouse wheel or the bar).
- Spyglass 0.5.2: the "How to get it" panel stays clear of the game's new "Hold Shift to show Item Stats" line under gear.
- Course 0.14.7: turns on a waiting rare event bonus (an Aurora: -3% interval and +3% XP in one skill for 3 hours of training) once a step trains that skill, instead of it sitting at Activate Now. Its time only runs down while that skill is trained, so it isn't paused when the queue moves on. An option under Options > Queue, on by default.

## 0.5.5
- Course 0.14.6, Hold 0.7.3, Logbook 0.4.3, Spyglass 0.5.1, Beacon 0.5.3: a bank stack with Placeholder ticked counts as the items it holds. The mods took Placeholder to mean an empty slot, but it is the game's "keep the slot when it runs out" toggle, so a full stack with it on was skipped: Course's thieving and agility food didn't see that food (reported on Nexus), nor such weapons, toolbelt items, things to sell or open; Hold's Open all, Bury all and keep-or-sell list left them out; Logbook didn't count what they gained; Spyglass showed no "How to get it" on them; Beacon's new-item alert missed them.
- Logbook 0.4.3: rare drops go by the game's own odds for what you were doing: 1 in 200 or rarer, or from a thieving target's rare loot, and the line shows those odds. It went by how often an item had come in against every action of the skill that session, so common loot came up as rare early on (Rope from a Craftsman, "about 1 in 116 actions", when it is 1 in 67) and an item could be listed again and again with odds that made no sense (Moonlight Minnow "1 in 16,829"). Items the game gives no odds for (farming, the mill, dungeon rewards) are never called rare.
- Logbook 0.4.3: opening a chest or a nest can give rare drops too: what the game's own drop list colors rare, very rare or legendary (2.5% or less), with that chance ("legendary: 0.17% from Eagle Nest"). Rare lines name their tier and show the item in the game's rarity color. Beacon's alert says the tier ("Legendary drop: ...").
- Spyglass 0.5.1: the "How to get it" panel keeps to the item's box: holding Shift on gear no longer stretches it under the stats the game adds beside it. It moves with the tooltip in the same frame instead of a frame behind.
- Course 0.14.6: toolbelt items an action's place needs are put on too. The Mage Tower needs the Fire Wizard Hat and Robes in the Thieving toolbelt; Course only looked at the target, so its NPCs showed as locked and a step was skipped with "needs Fire Wizard Hat is equipped to Thieving toolbelt". They now go on from the bank after the step's set, so a set can't take them off, and Fastest XP and Most GP count those targets.
- Course 0.14.6: the action list says what a locked action needs ("needs Thieving Level 36") instead of a bare "locked", and "puts on Fire Wizard Hat" for one that only needs toolbelt gear you have.
- Course 0.14.6: right-click to make ticked steps a group, or to take one step out of its group (from the middle it goes right after the group).
- Wiki and Spyglass (data from the wiki): a drop's chance is per action, its share of a table times how often the table rolls: a Craftsman's Molten Glass is 1.5%, not the 10% it showed; a monster's table with its own chance and a fishing spot's catch chance count too. The wiki planner's kills-needed and gathering numbers use the same chance.
- Logbook 0.4.3: a Luck tab. Every drop of 2.5% a roll or less (and a thieving target's rare loot) from what you did: how many times it was rolled (each action, kill or container opened; a failed pickpocket rolls nothing), how many came against how many the game's base odds expect, and the dry streak since the last one ("1,900 opened, 3.2× its odds"). One line sums it up ("luckier than average, 1.4×"), and past sessions keep it.
- Spyglass 0.5.1: chances in the tooltip's "How to get it" and the window's Chance column take the game's rarity colors (pale yellow 2.5% or less, cyan 1% or less, magenta 0.2% or less), as in its drop lists.
- Anchor 0.3.2: the first launch after a game update keeps each character's last save from the old version ("before a game update", never deleted for you). Hold asks for a backup just before it sells by hand (a whole stack, ticked Cleanup items, Sell by my rules now), once a minute at most; the last 10 are kept, with what was sold in the note. Restore's first click now says what going back undoes ("You'd lose 3 levels and 12.4k GP made since then") and gives 10 seconds to confirm.
- Logbook 0.4.3, Anchor 0.3.2: restoring a backup ends that character's Logbook session (kept under Past sessions, marked "Ended by a restore to ..."), so the next one starts from the restored save. Logbook kept counting what the restore undid, like a sale of 103 Rabbit Foot Necklaces that the restore brought back.
- Course 0.14.6: under the list, "Whole queue" says about how long the steps left take and when it should be done. The running step goes by its pace so far, the rest by the planner's rates, with levels and bank counts carried from step to step; steps it can't time (a gold goal, combat or thieving by level) make it "at least".
- Hold 0.7.3: a shop item a skill makes (arrows, buckets) says which skill and how many an hour, with "Make N with Course": Course's planner opens on it with what your stock rule is short of (or what you'd buy).
- Loader 0.5.5: no changes; released with the mods above.

## 0.5.4
- Course 0.14.5: a new step, Open from bank (in Add a step, under Sell from bank): opens a chest, pack or clump down to an amount you keep, with the game's own bank action. It waits while the bank is full or the stack is locked, and says what's missing when you can't open it yet.
- Course 0.14.5: Plan an item gets items no skill makes from chests and packs you can get: Seaweed for Sushi Base now plans fishing Seaweed Clumps, then opening them (it said "bring it yourself"). Share codes carry the step ("*open"), so the wiki planner's codes use it too.
- Course 0.14.5: Fastest XP with "Use what's in the bank" ranks only what the bank has the ingredients for (Apple Pancake topped Cooking with no apples, then failed to start). When nothing fits it says so and points to gathering instead of "nothing to train yet".
- Course 0.14.5: gathering its own ingredients (Fastest XP and Most GP) counts chests and clumps (Seaweed from Seaweed Clumps) and opens them on the way. Fastest XP also buys what no skill makes from the shop, earning the GP first (Sushi Base), so sushi can be trained from nothing; an option under Queue in Options, on by default. Most GP never spends GP on its own ingredients.
- Course 0.14.5: a Buy from shop step you can't buy from yet (Sushi Base before the Skilled Chef rank) makes the item instead when a skill can: it turns into the planner's steps for what's still missing, ingredients first, in the same group. It waited on "needs Achieve Skilled Chef". Gathering for Fastest XP no longer counts on purchases you can't make yet.
- Course 0.14.5: a toolbelt set can be the skill's default (a tick box in Toolbelts): every step of that skill without its own set puts it on, so planned, gathering and shared steps get your toolbelt without editing each one. A step can still pick another set or "leave the toolbelt as it is".
- Course 0.14.5: loading a saved queue keeps the "Take finished steps off the list" and "Queue button on skill pages" options (they went back to their defaults).
- Loader 0.5.4, Course 0.14.5, Beacon 0.5.2, Deckhand 0.3.3, Hold 0.7.2 and Logbook 0.4.2: an unticked check box has a light edge (it was dark grey on dark grey and easy to miss). Anchor and Spyglass have no check boxes and stay as they are.

## 0.5.3
- Spyglass 0.5.0: the "How to get it" panel under item tooltips is redone. It sits in the game's own tooltip frame, joined to the bottom of the tooltip at the same width, with a gold heading and a divider. Each way has its skill's icon (combat for monsters, the container for opened items) and reads short: "Quiet Bend", "Golbin Ambusher, 15%", "Crafting, makes 3" instead of "Rope (Made with Crafting)". With Course installed, what you can do now comes first, the fastest first, with about how many an hour; locked ways are dimmed with what they need ("needs Fishing Level 73"). Show it always, only while holding Shift, or never (a choice under the item list; 0.4.0's off stays off). Shift+F10 over an item opens Course's planner on it.
- Course 0.14.4: answers Spyglass's tooltip (which ways you can do now, what the rest need, and their rates per hour).
- Course 0.14.4: training a skill you can't train at all yet plans what opens it first. Astrology's first constellation needs Woodcutting 8 or Farming 6, so a plan through Astrology now trains whichever is quicker before it (it waited on "nothing to train yet"). Where a requirement is one of several, the plan picks the quickest by XP still to go and your best XP per hour (it went by levels to go). A Fastest XP step you add for such a skill comes with what opens it, and one already in the queue shows "locked until" with the right-click fix. A step the queue passed over (started below it) no longer counts as opening the steps after it, and "Put what opens it before it" on a step inside a group puts them right before it in the group (they went after the group).
- Loader 0.5.3: no changes; released with the mods above.

## 0.5.2
- Course 0.14.3: Course never starts anything the game wouldn't let you start by hand. The game's own buttons check requirements but the calls Course used didn't, so a step could run a fishing spot, area or recipe you hadn't unlocked (Moonlit Stream at Fishing 7). Every step now checks the action's requirements (its recipe, place, area, path and constellation) before it starts and every 10 seconds while it runs; a locked step stops and says what it needs. (Issue #2)
- Course 0.14.3: Plan an item, making food and self-funded steps plan what opens a locked action instead of skipping it or sending you there: the levels it needs, and for places found through Astrology, training Astrology and a new "study until you observe it" step (Moonlit Stream: train Fishing to 35 and Astrology to 25, study Ameria until you observe the stream, then fish). What can't be planned (quests) is left out, and the plan says why.
- Course 0.14.3: Plan an item plans through locked ingredients: Moonlight Minnow trains Cooking, opens Moonlit Stream, catches the raw fish, then cooks it (it said "bring it yourself"). Where several ways make an item, the plan takes the quickest by the rates it has (your own with Astrolabe Tools running).
- Course 0.14.3: Add a step never puts a locked action in the queue on its own. The button adds the steps that open it first ("Add with 3 steps that open it"), or stays off and says why when Course can't plan the way (a quest). Steps already before it count: a training step to the level opens it.
- Course 0.14.3: steps added together (a plan, or a locked step with what opens it) are a group under one heading line: they move as one, nothing goes between them, Run from here inside starts at the group's first step, and the heading folds to one line. Amounts, goal and gear stay editable; right-click to ungroup. Groups travel in share codes. A lone step that is locked where it is shows "locked until step N" in gold with a right-click fix.
- Spyglass 0.4.0: hover an item anywhere in the game (a bank slot, a shop, a drop list) and press the Spyglass key to open it; again, or away from items, to close. The game's item tooltips get a short "How to get it" list under them, with a box to turn it off. It only adds a small panel of its own that follows the tooltip, changes nothing in the game's tooltip, and runs only while one is showing. Thanks to luosky for the idea (#1).
- Deckhand 0.3.2: the mill only switches to products you've unlocked.
- Loader 0.5.2: no changes; released with the fixes above.

## 0.5.1
- Loader 0.5.1: Report a bug's Preview shows the whole report as it will be copied (it only showed a character count). The log line no longer says "Windows user name".
- All mods (Anchor 0.3.1, Beacon 0.5.1, Course 0.14.2, Deckhand 0.3.1, Hold 0.7.1, Logbook 0.4.1, Spyglass 0.3.1): windows no longer grow for nothing when a list refreshes (Check now in the Mods menu, opening a window); they measure once the change has settled. Hiding a part (Preview, Help) shrinks the window back. Clicking or double-clicking the corner no longer saves a size; only dragging it does.

## 0.5.0
A look over every mod's window, after the same pass on Course in 0.4.5, and Linux support.
- Linux and Steam Deck: `AstrolabeLoader-Linux` and `AstrolabeAll-Linux` zips for the native game (the loader in `data_MelvorModLoader_linuxbsd_x86_64`). Under Proton, the Windows zips work as before. Mod zips are the same on both. Zips now use `/` paths so Linux tools extract them cleanly. Bug reports hide your Linux home folder and say when the game runs under Proton or on a Steam Deck.
- All mods: windows with tabs size to each tab. Drag the corner to keep a size for that tab; double-click the corner to fit it again. Sizes saved before 0.5.0 no longer apply to tabbed windows, so those open fitted once. "Fit all windows again" in the Mods menu fits every tab and centres every window.
- All mods: check boxes are as wide as their text, with a dim line of detail under the ones that need it (no more full-width green bars). Rows of buttons that waited for a pick now start with the top row picked. Tables that scrolled sideways fit. Logs and histories fold by day (today and yesterday open); Deckhand's log, Beacon's recent alerts and Logbook's tables are as tall as what's in them.
- Hold 0.7.0: bank tab buttons use your tab names from the game and follow when you rename one; the Tab column does too. The top row of the bank and of the shop starts picked. Cleanup groups fold, with a count and total on each, and the sell button says what it sells for. Shop columns fit (Category no longer cuts off the Rule), "1 rules" reads "1 rule", and "Add a buy rule to every upgrade shown" asks twice. History folds by day with what was sold and spent, and shows sales, purchases or both. A tour for each tab.
- Beacon 0.5.0: four sections (Alerts, Sound, Discord, Recent). Alerts are grouped; Sound holds each alert's sound and volume; sound names read as words ("Notification soft 2", "Back 1") in groups, and hovering one in a list plays it. Play and Send a test say what they do. The Discord ticks dim until a webhook is set. Recent alerts by day.
- Logbook 0.4.0: one Net column (gained less used, red when you used more) instead of Gained and Used; the tables fit their rows. Only rare drops is on by default for new installs (a new session listed every item as "first"). Past sessions fold by day with each day's play time and XP, and the newest opens by itself. The XP panel shrinks back to its lines. A tour for each tab.
- Anchor 0.3.0: a short status line with the schedule under it. A "Since last" column (total level and GP since the backup before), backups by day, "kept for the day" on the daily ones, the newest picked to start, notes edited in the table, Delete asks twice, and labelled settings.
- Spyglass 0.3.0: a recipe line names what it takes ("1 Adamant Bar") instead of the item again, and double-click opens the ingredient. All four columns fit. An empty window says what to do instead of showing empty tables. The item list can show only what's in your bank, or what isn't.
- Deckhand 0.3.0: shorter settings with detail lines, each section's status green or yellow, the grain rules dim while the mill isn't kept stocked, and the log by day.
- Course 0.14.1: the corner panel shrinks back to its lines.
- Loader 0.5.0: each mod in the Mods menu says what it's for. "Off" is now "Clear key". The tour button lists every tour when a window has more than one.

## 0.4.5
- Course 0.14.0: Sacrificial Anvil (Smithing) and Astral Offerings (Beastcrafting weapons and armour). Steps that don't count items get a "mode" tick to use them once unlocked; Course turns the recipe's mode on when the step starts and puts it back after. Steps that count items always run with the mode off, since it would destroy or replace what they count. Most GP uses the anvil by itself and ranks smithing by the anvil's pay (about 5% over selling); Fastest XP uses it only when ticked, and ranks with its extra XP.
- Course 0.14.0: thieving and agility food in Options gets its own section: one line saying what it will heal with and keep on, the eating order (cheapest per HP first, the default, or the biggest heal), and a food list with each food's heal, count, GP per HP and bonus, in groups that fold; unticked food moves to its own folded Kept out group. Plain food heals; thieving and agility bonus food is only kept on for its bonus; combat bonus food is saved for combat unless ticked. Pick what a queue step does when the healing food runs out: keep going (as before), stop and go to the next step, make more (a food you pick, or the cheapest per HP you can make; planned like Plan an item, with ingredients from the bank first or all gathered so your stock stays; a preview line says what it would make, how, and about how long) and come back, or do the idle action until there is food again and come back. Eating moves to the next food when one runs out.
- Course 0.14.0: Options are split into four sections picked on the left: Queue, Gear and combat, Thieving and agility, Display. Settings that depend on another sit under it and dim when it's off. Each has a short name with a line of detail under it.
- Course 0.14.0: Saved and shared is redone. The top line shows the queue you have now, its step count, and "changed since you saved it"; Save writes over the saved copy, Save as new keeps another. Saved queues are listed with their step count and save date, and the picked one shows its steps, loop and idle action, with Load (now undoable: Undo puts back your steps, name, loop and idle action), Add to my queue, Copy code, Rename and Delete (asks twice). Saving over another saved queue asks twice. Share codes: paste one and see its steps (and anything left out) before anything changes, then add them to your queue, replace it (undoable), or save them as a new queue; Copy my queue as a code makes one. The title bar's queue list marks a changed queue with * and has Save changes.
- Course 0.14.0: Add a step: labels line up, Add step moves to the bottom after every choice, and new steps can go at the end, after the selected step, or at the top. The target box no longer stretches across the row. Mode is a short tick with its detail beside it. A skill with no toolbelt sets says so with a Make a set button that opens Toolbelts on that skill; Edit sets opens it on the skill too. Combat shows each style's weakest stance on one line (every stance on hover, one style per line) and the best weapon on the next. The idle picker follows the queue when loading or Undo changes it. Fishing spots, agility courses and dungeons show their skill's icon instead of the game's stand-in picture. The agility summary no longer ends in an empty "technique XP/h: )".
- Course 0.14.0: Plan an item: an Ingredients choice (bank first, or gather them all and leave your stock alone), the total on its own line, a short key for blue and yellow lines, a hint while nothing is picked, and steps go where you pick (end, after the selected step, top). The button says how many steps it adds, and the tab stays open after adding.
- Course 0.14.0: the step list: Duplicate (button and right-click), a right-click menu (Edit, Duplicate, Run from here, Move to the top or bottom, Remove), Remove all asks for a second press, a Fold button beside the tabs, and clicking the open tab folds it any time (before, only while running). The idle line only shows when no idle action is set.
- Course 0.14.0: Toolbelts: an On now column (yellow where the set would change a slot), "used by N steps", and Delete set asks twice. Slayer: the master's buttons sit under the table and the first master is picked; the coin reserve, monsters to reroll and the two rule ticks are together under Rules. History: days fold (today and yesterday open), Open all and Fold all. Highlighted lines need a look until you click them (or Mark all seen), and the tab shows how many are left, as History (2). Highlight picks what's highlighted: skipped steps, pauses and things that didn't work (on to start), running out of food or a refill, and the queue finishing. A filter shows only highlighted lines; Copy, and Clear for days before today, older than a week, or everything. History keeps the last 500, 2,000 (default) or 10,000 lines; the file on disk used to grow forever and is now cut back to that.
- Course 0.14.0: Tour has a walk through the basics and one for each tab (Add a step, Plan an item, Saved and shared, Toolbelts, Slayer, History, Options).
- Course 0.14.0: sushi fix. Sushi and other bonus food was still eaten as plain food in two cases: while the game caught up on time away (the food check only ran while the game was open), and when the bank had no plain food (the heal fell back to the sushi itself). The check now runs during time away too, once a game second, and History sums up what it ate when you're back. It never eats bonus food to heal; with no plain food in the bank it says so once. It also heals earlier: when two failures in a row could reach the game's auto-eat point, not one.
- Loader 0.4.5: windows with several tours list them under the Tour button; a first visit still goes straight to the first one.

## 0.4.4
- Course 0.13.0: Most GP and Fastest XP have a Materials choice: use what's in the bank (as before), only actions that use nothing from the bank, or gather the ingredients itself. Self-funded steps rank by GP or XP per hour of your own time with gathering counted in, gather about 15 minutes' worth at a time in steps put in front of them, and never use the stock you already had. Add a step lists the top five picks right now with their GP or XP per hour, so you can see what it will choose. Actions that use up a toolbelt item (meteorite ore and its sightings log) count as using the bank, so the other two choices skip them. With the bank choice, Most GP and Fastest XP now also consider actions that only need a toolbelt item you have in the bank (before, they had to be in the toolbelt already); the step puts it in.
- Planner data: fishing spots, thieving targets, potions and a few hunting animals had the wrong level (their area's, not their own), so Plan an item could plan actions you can't do yet. Fixed in the wiki's data; Course picks it up on its next daily download.
- Loader 0.4.4: no changes; the release number moves with the mods.

## 0.4.3
- Course 0.12.2: the planner data (used by Most GP, Fastest XP and Plan an item) never downloaded unless Astrolabe Tools was running: the download failed with "This instance has already started one or more requests". Fixed. Most GP and Fastest XP steps also load the planner data themselves. Before, a queue that started without the Course window being opened that session waited forever on "planner data not loaded". The waiting message now says why (downloading, or the download error). Steps above a "Run from here" now read "not run" or "stopped early" (if it was running) instead of "done", aren't counted as done, and stay when you click Remove finished.
- Loader 0.4.3: no changes; the release number moves with the mods.

## 0.4.2
- Logbook 0.3.3: farm harvests, ranching, the grain mill, opened items and shop buys no longer show up as rare drops. Only what your current action itself gives can be rare.
- Loader 0.4.2: no changes; the release number moves with the mods.
- Leaves out createdump.exe from the .NET runtime (unused; mod sites quarantine any .exe).

## 0.4.1
- Course 0.12.1: a step whose goal was already met shows "already met" instead of a red "skipped". Agility best-path steps read "Train Agility (Jump 3: Simple Path)". The Add a step form says "Your character is doing" instead of "Right now", which read as the step's pick.
- Hold 0.6.1: "1 rule", "1 stack" instead of "1 rules", "1 stacks".
- Logbook 0.3.2: a skill with no XP in the last 10 minutes shows "idle" in XP per hour instead of 0.
- Loader 0.4.1: no changes; the release number moves with the mods.

## 0.4.0
- Every mod now runs on Astrolabe Loader or on Melvor Mod Loader (falorfrozen's). The window kit is built into each mod instead of the loader, so update the loader and all mods together. Window sizes, positions, scale and tours move to `mods\windows.json`. The loader's log is now `AstrolabeLoader.log` in the game folder.
- Course 0.12.0: the queue keeps going while the game catches up on time away; steps that reach their goal move on, History gets the time each happened, alerts play when you are back. A Queue button on every skill and combat page opens Add a step with that page's action picked (can be turned off in Options). The old Action Queue folder is only moved when it is ours.
- Hold 0.6.0: Bury all and Open all on the Bank tab, with a confirm line listing what goes. Locked stacks and the amounts your rules keep are left alone.
- Logbook 0.3.1, Beacon 0.4.1, Spyglass 0.2.1, Anchor 0.2.1, Deckhand 0.2.1: built with the kit inside.

## 0.3.1
- Hold 0.5.0: Cleanup tab: spare gear, outgrown gear and unused items in your bank, to sell now or give a rule. Same list as Astrolabe Tools' Bank cleanup.
- Loader 0.3.1: the tour is offered by a green "Take the tour" button instead of a bar that pushed every window's content down; tables shrink to fit the screen before a window scrolls; one card per mod in the Mods menu; Check now shows its result; Theme preview hidden (mod makers: put a file named `dev` in the mods folder).

## Loader 0.3.0
- Mods menu shows each mod's version and health: loaded, did not load, paused after errors, or calling game code that a game update removed.
- Daily update check against the newest GitHub release (only the release list is read). Get updates opens the release page.
- Report a bug: versions, mods, errors and the end of the log in one report, copied, saved to `mods\bug-reports\`, or pasted into a GitHub issue. Your Windows user name is taken out of the log.
- Game update check: the top-left tag says when the game updated, and mods are checked for game calls that are gone.
- A frame handler that keeps failing is paused after 5 errors in a minute instead of erroring every frame, with a note on screen.
- Window tours: a Tour button in every mod window's title bar, offered once the first time a window opens.
- Windows remember where you drag them. "Fit all windows again" also centres them.
- Tables refill in place, so scrolling and selection stay put.

## Course 0.11.0
- Agility: each path of a course can be picked ("Jump 3: Advanced Path"), or "(best path)". Before, the Simple Path always ran.
- Tick several steps to move, drag or remove them together. Tick all, Remove finished.
- Option to take steps off the list once they reach their goal.
- The State column grows with the window, long waits show in days, and hovering a state shows all of it.
- Agility steps can run until the bank holds (or you gain) a number of Agility Marks or other obstacle drops.
- Queue alerts go through Beacon when it is installed.
- Tour.

## Logbook 0.3.0
- Tables no longer jump back to the top every refresh. "Only rare drops" applies straight away.
- Rare drops are sent to Beacon.
- Tour.

## Beacon 0.4.0
- New alerts: Course queue (finished, skipped a step, paused) and rare drops from Logbook.
- Tour.

## Hold 0.4.0, Spyglass 0.2.0, Anchor 0.2.0, Deckhand 0.2.0
- Tours. Spyglass downloads fresh item data after a game update.
