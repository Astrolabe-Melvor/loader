Astrolabe Loader - mod loader for Melvor Idle 2
==============================================

WHICH ZIP
- Windows: AstrolabeLoader-<version>.zip (or AstrolabeAll-<version>.zip for everything).
- Linux and Steam Deck, native game: the -Linux- zips.
- Linux or Steam Deck with the game running through Proton (Properties > Compatibility): the Windows zips.
The mod zips are the same on every system.

INSTALL
1. Close the game. Open its folder: Steam > right-click Melvor Idle 2 > Manage > Browse local files.
   Steam Deck: do this in Desktop Mode.
2. Extract this zip there, so "override.cfg" sits next to the game's program (Melvor2.exe on Windows) and
   its "data_GamesByMalcs.Melvor2_..." folder.
3. Start the game. A green "Astrolabe Loader" tag shows in the top-left corner; F1 opens the Mods menu.
   On the Deck the mods work in Game Mode too; F1 and the other keys need a keyboard or Steam Input bindings.

MODS
Each mod zip extracts into the game folder the same way and lands in "mods/<ModName>/".
Astrolabe mods also run on Melvor Mod Loader, and Melvor Mod Loader mods run here. Install one loader, not both:
both use the same "data_MelvorModLoader_..." folder so mods made for either load on either.

UNINSTALL
Delete "override.cfg" and the folder "data_MelvorModLoader_windows_x86_64"
(on Linux, "data_MelvorModLoader_linuxbsd_x86_64"). The game then runs untouched. Your "mods" folder can stay.

THE MODS MENU (F1)
- Each mod's version and whether it is working. Hover a status for details.
- Every mod window and its key; click a key to change it.
- Updates: once a day it checks GitHub for newer versions and lists them. Nothing is downloaded by itself.
- Report a bug: copies a report with your versions and the log (AstrolabeLoader.log in the game folder), ready to paste into GitHub or Discord.
Each mod window has Help and a Tour in its title bar.

UPDATING
Close the game, extract the new zips over the old ones. Your settings in "mods" are kept.

AFTER A GAME UPDATE
The loader's tag in the top-left says when the game updated and which mods may be affected.
If the game does not start, delete "override.cfg" and wait for an updated loader.

Not affiliated with Games by Malcs or Jagex. Source: https://github.com/Astrolabe-Melvor/loader
Nexus Mods: https://www.nexusmods.com/melvoridle2/mods/55
