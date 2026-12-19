# Tests

## Loader.Tests: logic that does not need the game

```
dotnet test Tests/Loader.Tests
```

Runs on Windows, Linux and macOS with only the .NET 10 SDK. The game does not
need to be installed.

`MacScriptsTests` runs the Mac scripts (`Install.sh`, `Uninstall.sh`,
`Package.sh`, `Install-Release.sh`, `Tests/Launch.sh`) against a temp game
folder; `Tests/Launch.sh` opens a stand-in `Melvor2.app` there in place of
Steam's game. It runs only on
macOS; the tests that build also need the game in Steam's default folder,
clone its data folders into the temp one (APFS clones, so no time or space),
and are reported as skipped without it.

`Loader.csproj` compiles against the game's `GodotSharp.dll` and
`GamesByMalcs.Melvor2.dll`, so the test project does not reference it. Instead,
logic that touches neither Godot nor the game lives in its own file under
`Loader/`, and `Loader.Tests.csproj` compiles that file directly with
`<Compile Include>`. To test more loader logic, move it into such a file and
add the file to the test project.

The tests use real files in a temp folder, not mocks. For example,
`GameDataFolderTests` lays out a game folder with `data_*` folders and checks
which one the loader picks.

## Course.Tests: Course's logic, built against the game

```
dotnet test Tests/Course.Tests
```

Needs the game and the loader installed: Course's code uses the game's types,
so `Course.Tests.csproj` compiles Course's and the kit's source files against
`GodotSharp.dll`, `GamesByMalcs.Melvor2.dll` and `MelvorModLoader.dll`, found
the way the mod builds find them (`MI2_GAME_DIR`; `-p:LoaderOut=<folder>` for
a loader build that is not installed). It does not reference `Course.csproj`,
which builds into the game's `mods` folder.

The game itself does not run. A `Game` can't be made outside it (its
constructor calls into Godot), so the tests check plain values such as
`Step`. A test that reaches Godot's native code crashes the test run instead
of failing.

## Launching the game: manual checklist

The rest of the loader (starting Godot, loading mods, the Mods menu) only runs
inside the game, so a real launch is how it gets checked. Before a release,
on each platform you changed:

1. Install the loader into the game folder: `Install.cmd` on Windows, the
   Linux zip from `Package.cmd` on Linux, `./Install.sh` on Mac. `Install.sh`
   finds the game in Steam's default folder; set `MI2_GAME_DIR` to the folder
   holding `Melvor2.app` if it is elsewhere.
2. Start the game from Steam. On Mac, with Steam open and the game closed,
   `./Tests/Launch.sh` from the repo does this step and the next: it starts
   the game through Steam, waits for the log, and exits non-zero with the log
   line that failed. It also fails when a mod failed to load or the game quit
   straight after starting. It stops before starting the game when
   `Melvor2.app`'s signature no longer matches its files (macOS would call
   it damaged), and when the game doesn't start in time it says whether
   macOS is holding it at a dialog or has refused it. It finds the game the way `Install.sh` does
   (`MI2_GAME_DIR`), waits up to 60 seconds for each log line
   (`MI2_LAUNCH_TIMEOUT` to change that), and leaves the game running for
   step 4. When it finds the game window it saves a picture of it and prints
   the path, to check the green tag of step 4; that needs Screen Recording
   permission for the terminal.
3. Open `AstrolabeLoader.log`, which is written next to the `mods` folder:
   the game folder on Windows and Linux, the folder holding `Melvor2.app`
   on Mac. Check that:
   - it has `Game started from` followed by the game's data folder for this
     platform and CPU (for example `..._windows_x86_64`, or `..._macos_arm64`
     on Apple Silicon);
   - it has no `Could not start`.
4. In the game, check the green "Astrolabe Loader" tag top-left, then press F1
   (on a Mac, with fn held if the keyboard settings need it) and check that the
   Mods menu opens and lists the installed mods.
5. In the Mods menu, check that "Open mods folder" opens the `mods` folder
   from step 3, and "Open log" opens the log from step 3.
