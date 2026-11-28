# Astrolabe Spyglass

Look up any item without leaving the game. Built on Astrolabe Loader. **F10** opens it (rebindable in the F1 Mods menu).

- **Search** every item by name.
- **How to get it:** recipes, monster and dungeon drops (with amounts and chances), chests, shops and quest rewards.
- **Used for:** everything that takes it as an ingredient or cost, and how many.
- **Needed to unlock or do:** actions and purchases that require it.
- How many you have and what it sells for.
- **Plan it in Course:** opens Course's planner on the item with the amount you set (needs Astrolabe Course).
- **Open in the wiki** for the full page. Double-click a line to look that item up, or to open it in the wiki; **Back** returns.

The item data comes from Astrolabe Tools when it runs on this PC, otherwise from the wiki's `spyglass.json`. A copy is kept in `mods\Spyglass` for offline use and refreshed once a day.

Other mods can open an item in Spyglass with `Messages.Publish("spyglass.show", "item id")`.

Hover an item to see up to six concrete acquisition sources in the native item-info tooltip. The summary names the monsters, recipes, chests, shops or other indexed sources; longer lists point to Spyglass. Missing entries mean the data did not record a source. The summary omits probabilities because index weights are not necessarily runtime drop chances.

Press **F10** (or your rebound Spyglass key) over a supported item control to open Spyglass with its name prefilled and its details resolved by ID. Outside item hover the key still toggles the window. Bank stack buttons and native service-located item bindings can resolve before the tooltip appears; the visible native item-info tooltip also supplies its bound item. A tooltip retained for interaction does not count as hovering its original source after the mouse leaves it.

Compatibility: bindings and compilation were checked against managed assemblies from the Mac Steam Demo **0.11.2**. The integration reads the native item-info panel's item/stack binding and adds a plain source label beneath its existing content. If that private binding or layout changes, the tooltip extension logs a diagnostic and disables itself. This does not establish coverage of every bank, shop, recipe or drop-list scene. Separate tooltip classes, including equipment-slot tooltips, do not receive the source extension. No game was launched during development, so layout, actual F10/input conflicts, pooled-control transitions, and current full-game compatibility still require in-game verification.

Source-summary checks (no game assemblies needed): `dotnet run --project Tests/Spyglass/Spyglass.Checks.csproj` from the repository root. To compile the mod, build Loader first against your installed game and pass its output directory as `LoaderOut` if it is not in the installed loader directory.
