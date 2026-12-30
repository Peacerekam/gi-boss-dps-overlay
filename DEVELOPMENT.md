# Building GI Boss DPS Overlay, and how it works

The [README](README.md) is the page for players.

Shows DPS against the boss in Genshin's Stygian Onslaught, and any other boss with an HP bar at the top of the screen, using
only screenshots.
It does not open the game process, inject anything or look at network traffic.

## Run

Needs the .NET 11 SDK on Windows.

    dotnet publish -p:PublishProfile=standalone

This makes `bin/publish/GiBossDps.exe`, a single file that runs on 64-bit Windows 10 (2004) or later without .NET. Copy it into a folder of its own
and start it there: it keeps its data next to itself. It updates itself from the GitHub releases when you click Update now (`Updater`), or you can close it and replace the exe. On the first start of each version it unpacks itself to a
temporary folder (about 170 MB).

Start it before or during a fight. Run the game in **borderless / windowed** mode.

It is a normal window that can be resized, or minimized to the taskbar or the tray, and it keeps working while minimized.
To get it back from the tray, double-click the icon or start the app again.

- **Live**: DPS of the current fight, and the in-game overlay: show or hide it, or move it by dragging. The
  Panel look fades away when the DPS has not changed for 30 seconds (can be changed in Settings) and comes back with the next fight.
  Three looks to choose from, with a preview:
  - *Panel* (default): a box with everything, including a graph. Can be moved, resized and made see-through.
  - *In-game*: continues the game's own HUD in its font and colours. DPS and estimated clear time sit next to the countdown, boss
    HP next to the bar, and two more lines below the objectives. It dims and disappears together with the game's HUD, and adds the
    average DPS to the results screen. Outside Stygian there is no results screen, so there the DPS and the fight time stay for
    another 10 seconds (can be changed in Settings), or until a menu is opened. Its place and size are fixed. The font comes from the installed game; if that is not found,
    a similar Windows font is used.
  - *In-game + Graph*: the same, with a graph of the DPS in the last 10 s below those lines, and a larger one of the whole fight on the
    results screen. The dashed line is the average.
- **Runs**: past attempts from `runs.csv`. Click one to see its DPS chart (average of the last 5, 10, 20 or any other number of seconds; point at it for the
  exact numbers) and the DPS and damage of each rotation.
  Text in the tables can be selected and copied; a double click selects a whole cell. Clear runs moves all of it to the Recycle Bin.
- **Settings**: overlay size, opacity, how long it stays, hiding from recordings, boss max HP, screenshots per second, game language, game window title.

Closing the window closes the app. The fight is still read while you click around in another window, as long as nothing is in
front of the boss HP bar.

Optional shortcuts (can be switched off in Settings): Ctrl+Alt+M move the overlay, Ctrl+Alt+H show / hide it, Ctrl+Alt+Q close the app.

In the folder `data` next to the exe (or `%LOCALAPPDATA%\GiBossDps` if the app may not write there): `config.json` (all settings), `runs.csv` (one row per attempt), `runs/` (boss HP and active character
over time, one file per attempt), `cache/` (boss HP, and a copy of the game's font).

## How it works

1. `BarReader`: length of the red fill = current HP. The yellow "recent damage" trail is ignored, and small things that cover a part of the fill are skipped.
2. `HudOcr`: Windows' built-in OCR reads the timer (10x/s), boss name and `Lv.`.
   Numbers are always read with the English engine, names and titles with that of the `GameLanguage`. English is good enough for languages with Latin letters, since
   accents and lookalikes (ı/l, ç/q) are ignored. `src/names.json` turns the translated names into the English ones, which everything else uses.
   The language comes from the game's settings in the registry (`GameLanguage.OfGame`), unless one is chosen in Settings.
3. `BossDb`: name + level -> max HP, from lunaris.moe. One download per 42-day season, then cached.
   For Menacing (Lv. 100), lunaris.moe leaves out the extra HP of that difficulty, so those values are a list in `BossDb`. It needs new ones every season; without them
   DPS on Menacing is shown in % of boss HP, unless you enter the max HP in Settings.
   All other bosses: `MonsterTable`, from the game's own data (`src/bosses.json`).
4. `FightTracker`: DPS = HP lost / in-game time, so results match the clear time the game shows.
   How a fight ended comes from the game: "Battle Complete" / "Challenge Completed" / "Battle Failed" title, or the
   dimmed Continue / Retry / Abandon menu. That menu pauses the clock.

5. `GameView` (from `Pipeline`): whether the game shows a fight, the pause menu or the results screen, for the in-game look. After other fights it is `Summary` for a
   while. The party list (`PartyReader`) tells a kill from a burst cutscene, which hides the boss HP bar as well.
   `Overlay` shows either `DpsPanel` or the pieces of `GameHud`, each in a small window of its own. `DpsGraph` is the graph in both. `Readout` has the numbers for both.
6. `Rotations`: a rotation starts when the main damage dealer (whoever is on the field longest) leaves for a while so the supports can
   set up again, and the DPS drops. `PartyReader` sees who is on the field from the key numbers next to the party. Among all
   possible starts, the most evenly spaced ones win, with a mild preference for about 20 s.

## Other bosses

- Open world, weekly and Spiral Abyss bosses and local legends work without any setup. "DPS needed" is only shown in Stygian.
- The fight lasts from the first damage until the bar goes away. Without a countdown, real time is used.
- One name can have several HP values, and the Abyss multiplies them (Floor 12 by 4,75 since version 7.1). `HitReader` and `HpEstimator` compare
  the damage numbers on screen with how far the bar moves to find out which one it is. Until enough hits agree, numbers start
  with `~`. Once found, it is remembered in `cache/measured.json`.
- Local legends: the game data has their HP but not which name it belongs to. That list is in `tools/update_bosses.py`, from the
  Genshin Fandom wiki, so new legends have to be added there. Lower world levels only lower the boss level, which is read from the screen.
- Outside fights with a countdown, a boss with only one possible HP value (e.g. local legends) has no `~` from the start.
- Open-world bosses: the boss list of the Adventurer Handbook says which of several values is the one in the open world, so there is no `~` either.
- Weekly bosses: the value of the weekly domain comes first, the one of the story quest after it. There is no `~` either, unless another phase
  or enemy of the same fight may have the same name on its HP bar (`OTHER_PHASES` in `tools/update_bosses.py`). Hits can still correct it.
- Co-op raises boss HP. The app only finds out from hits, and in a short fight it may not, so DPS can read too low there.
- After a game update with new bosses: `python tools/update_bosses.py <GenshinData folder>`, then rebuild.

## Test on a recording (needs ffmpeg in PATH)

    dotnet build -c Release -o bin/test
    bin/test/GiBossDps.exe --replay "C:\path\to\recording.mp4" | Out-Host   # results per attempt (Git Bash: | cat)
    bin/test/GiBossDps.exe --window "Some Player Title"                        # live overlay on any window

`--save` adds the attempts to the Runs tab of that build. `--rotations bin/out/data/runs/*.csv` prints the rotations of saved runs, with and without
the help of character swaps. `--csv out.csv` writes every reading, `--start 280` skips ahead, `--height 1080` simulates a lower resolution, `--language DE` reads a recording in another game language (codes in `GameLanguage`).

## Limits

- 1 bar pixel is 0,185 % of boss HP at 1440p, so single small hits are invisible; totals are not affected.
- Other game languages were only tested with the English texts of recordings replaced by the translated ones, not in the real game. Where the level
  sits next to the bar, and whether long texts are shrunk, is assumed to be as in English. Russian could not be tested without its Windows language.
- Thai cannot be read by Windows. Names in Latin letters work; a clear is recognized by the time next to the boss.
- Don't place the overlay over the boss name, `Lv.`, HP bar or timer: it reads the same screen you see.
  It turns red and says what it is in the way of. Not needed with `HideFromRecordings`, which also hides it from itself.
- The in-game look was only checked on 16:9. On wider windows it expects the objectives at the left edge. Quests with long texts can
  reach into its lines in the open world.
- Outside Stygian there is no results screen to read, so "cleared" is a guess: the bar went away below 15 % HP and no menu (e.g. the map) was opened just then. Otherwise it says "ended".
- Rotations are an estimate. The first one includes any wait before the boss can be hit, and the last one is cut off by the end of the fight.
  Without a readable party list (fewer than four characters, a controller, something in front of it) only the DPS is left to go by,
  starts can be about 5 s off, and irregular damage without any real rotation can look like one. Teams without one clear main damage dealer have not been checked.
- Damage into shields does not move the HP bar, so it is not counted.
- Time limits of 120 s and 600 s are recognised, from the timer itself. If the overlay is started with under 2 minutes left
  on a 600 s fight, it will assume 120 s.
- After a kill, the result appears once the game shows its results screen (1-2 s). The clear time is then taken from that
  screen; if you skip it quickly, the time comes from the countdown and can be 1 s off.
