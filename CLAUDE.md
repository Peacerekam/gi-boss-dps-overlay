# Genshin Impact Boss DPS Overlay

C#/WPF overlay that shows DPS in Genshin's Stygian Onslaught (the main focus) and against any other boss with an HP bar at the top, by reading the screen. See README.md (for players) for usage, and DEVELOPMENT.md for how each class fits in and known limits.

## Hard limits

- Screenshots only. Never inject DLLs, read packets, or open the game process or its memory.
- The overlay stays click-through and never takes focus. Everything it can do must also be possible from the app window, without keyboard shortcuts.
- Fetch lunaris.moe at most once per season (cached in `data/cache` next to the exe), with the generic user agent and no user data.

## Data flow

`Program` starts `Live` (screenshots) or `Replay` (ffmpeg frames). Both feed `Pipeline`, which runs `BarReader` and `HudOcr` and passes the readings to `FightTracker`. `Live` publishes a `Snapshot` from its capture thread, and the UI thread polls it: `MainWindow` (the app window, with all settings) and `Overlay` (optional, in-game) each show it in a `DpsPanel`. With `Config.Look` set to `Game` or `GameGraph` (the same plus a `DpsGraph`), `Overlay` shows the pieces of `GameHud` instead, and `MainWindow` adds a `GamePreview` of them.

A Stygian fight has a countdown and a name + level from the current season (`BossDb`). `tools/update_bosses.py` makes `bosses.json` (HP) and `names.json` (translations). Anything else is an "other" fight (`Boss.Other`, `FightTracker.Other`): max HP from `MonsterTable`, picked or estimated by `HpEstimator` from damage numbers.

A finished fight goes to `RunLog` (row in `runs.csv`, `Timeline` in `runs/`). The Runs tab shows it in `RunDetails` and `RunChart`, with `Rotations` worked out when a run is opened, so changes to that also apply to old runs.

## Build and test

Needs the .NET 11 SDK, ffmpeg in PATH (replay only) and Windows' English OCR language.

    dotnet build -c Release -o bin/test
    bin/test/GiBossDps.exe --replay "<recording.mp4>" | Out-Host   # PowerShell; in Git Bash use | cat

- It is a windowed app, so without a pipe it prints nothing.
- `bin/out` is the user's own copy: `GiBossDps.exe` and `data` (settings, runs, boss HP). Never delete `data`, and don't build there. Copy `bin/out/data/cache/season-*.json` to `bin/test/data/cache` so that tests don't download it again.
- To install: `dotnet publish -p:PublishProfile=standalone`, then copy `bin/publish/GiBossDps.exe` to `bin/out`. A running overlay locks it: ask the user to quit it, don't kill it.
- To release: raise `Version` in the csproj, publish, test, then `gh release create v<version> bin/publish/GiBossDps.exe -R Peacerekam/gi-boss-dps-overlay`. `Updater` needs that tag format and file name, and offers the release to every user at their next start. Only when the user asks.
- This repository is public, as is everything in it, including this file: no personal data, no recordings, no files from the game. Commit with the GitHub no-reply address. Push `main` when the user asks.
- To test `Updater`: publish two copies with `-p:DefineConstants=UPDATE_TEST` and different `-p:Version`, and set `GIBOSSDPS_TEST_FEED` to a local server with `latest.json` (like GitHub's API) and `v<version>/GiBossDps.exe`.
- Get folders from `DataFolder`, not `AppContext.BaseDirectory`, which is a temporary folder in the standalone exe.
- Replay runs the same pipeline as live, so there are no other tests: replay several recordings after any change to reading or tracking code, and compare clear times with the game's results screen. Replay with `--language` reads other game languages; without it, English.
- To debug a misread, add `--csv out.csv` (every reading, per frame) and compare it with frames extracted by ffmpeg. GPU decoding (`-hwaccel cuda`) needs `-threads 1` before `-i`.
- After changes to `Rotations`: replay with `--save` into a test build, then `--rotations <files>` shows the starts found with and without character swaps. The two should roughly agree.
- Replay does not cover screen capture or the overlay window. `--window "<title>"` runs the live path on any window, such as a video player.

## Reading the HUD

- The game can be in any of its 15 languages (`GameLanguage`), but bosses have their English name everywhere in the code, in `runs.csv` and in the settings. Only `HudOcr` and `GameLanguage` deal with translated text.
- There are no real recordings in other languages. To test one, burn the texts from the datamine's TextMap into an English recording (game font, same size) and replay it with `--language <code>`. CJK and Russian need that language in Windows; `--language` says so if it is missing.
- If two names fit equally well, `BossDb.Closest` finds none: no DPS is better than a wrong one.
- Must work at any resolution. Coordinates are 2560x1440 reference pixels scaled through `Region` / `Frame.Scale`; never use raw screen pixels. Check with `--height 1080` and `--height 720`.
- Only 16:9 has been checked. 4K, 16:10 and ultrawide positions are assumptions.
- Never base a rule on one frame. Recordings can contain generated frames (e.g. NVIDIA Smooth Motion) with a smeared or half-dissolved HUD, and OCR can misread the same digit several times in a row.
- Third-party overlays (e.g. the RTSS stats box) may be on screen. They are not part of the game.
- Our own overlay is in the screenshots too. If it covers the boss name, level, bar or timer, that part can't be read.

- The game's font (HYWenHei 85W) is commercial: never add it to the repository or the exe. `GameFont` copies it from the installed game to `data/cache/game-font.ttf`, else uses Candara. To test the fallback, replace that copy with a broken file of the same size.
- The pieces of `GameHud` have fixed places that must not overlap `Region.Needed`. After moving one, burn it into a recording with ffmpeg and check that the replay results stay the same.
- The left edge below the objectives and the gap between the menu icons and the party (top right) are free in Stygian, the Abyss, local legends and the open world. The custom training stage in some recordings fills the left side with its own DPS meter.
- `--csv` also logs `GameView` (`Summary`: after a fight without a results screen). It must not flicker during a fight, because the in-game look appears and disappears with it.

## Game behaviour that is easy to get wrong

- The yellow part of the HP bar is damage already dealt, not HP.
- The bar hides during burst cutscenes while the timer stays visible. That is not the end of a fight.
- A dimmed HUD is the Continue / Retry / Abandon menu, and the countdown is paused. A red arena fading out after a kill has the same colours, so compare the bar with its surroundings.
- After a kill the HUD vanishes at full brightness, sometimes from high HP in one hit. Low HP is not proof of a kill.
- The last timer digit can change at the moment of the kill, so the official time comes from the results screen. It lists the best time so far, though: after a slower run the row has an older, faster time.
- Time limits differ by difficulty: 120 s seen on Dire, 600 s on Hard.

- Menacing (Lv. 100) multiplies boss HP by a factor that differs per boss (1,16 to 3,98 in season 5269014). lunaris.moe only has the value without it: exactly the Lv. 90 HP x 1,49487, for all six bosses of seasons 5269013 and 5269014, on the website as well. Hard, Fearless and Dire are right there (checked against damage numbers). `BossDb.Menacing` needs new values every season.
- Stygian bosses also exist elsewhere under the same name with different HP, so a name alone never identifies them.
- The same boss name can have several HP values in the datamine. The Spiral Abyss multiplies it, by floor and game version (`MonsterTable.Multipliers`, from the wiki page Enemy/Level_Scaling). Floor 12 was 2,5 in January and May 2024 (measured on two bosses), 3,75 from December 2024 at the latest until 7.1 (measured on several bosses) and is 4,75 since (measured on one boss, Chimeric Winged Lion Lv. 95: 4 704 134). If the version used there is not the first in `bosses.json`, add it to `MonsterTable.InAbyss`.
- Local legends have affix 2101 in the datamine but no link to their name. The names are in `tools/update_bosses.py`, from the wiki.
- Which name the HP bar shows on top is in the datamine: the title, or the special name if the title has `isInverted` (e.g. "Stormterror Dvalin"). It fits every bar seen in recordings. `tools/update_bosses.py` uses it for the weekly (monster IDs 29xxxxxx) and open-world bosses.
- `InvestigationMonsterConfigData` (category Boss) has the monster IDs of the open-world bosses, so it says which HP is theirs. It says nothing about the Abyss.
- Weekly domains: `DungeonPassExcelConfigData` has the monster to kill. `previewMonsterList` can name an older version (La Signora). Earlier phases have other HP and no name in the datamine.
- The Abyss countdown pauses between the two halves and is shared by several bosses.
- A drop of the bar often includes hits that were not read, so damage / drop is on average too low as an estimate of max HP. `HpEstimator` allows for that. Check changes to it against Stygian fights, where max HP is known.
- With some characters the game shows the Moonsign below the party list, which moves the whole list up by 19 reference pixels (`PartyReader`).
- After a kill in the Abyss, "On the other side..." or "Challenge Completed" replaces the HUD almost at once. In the open world and against weekly bosses the HUD stays.
- Damage numbers can cover the HP bar for a second or two. Bar readings that jump down and back are not healing.
- Boss shields have a thin bar of their own below the HP bar, drawn differently per shield, with sparkles that can cover a few pixels of the HP bar. HP does not move until the shield is gone.
- The Stellar and Lunar reactions show slanted damage numbers that fade between white and a colour of their own (`HitReader.Fading`). They can be most of a team's damage, so without them the max HP is guessed wrong. A new reaction needs its colour there.
- There are two kinds of HP bar: the normal one (Stygian, Abyss, weekly bosses, local legends) and a wider one with the level further left (seen on the open-world boss Tenebrous Papilla). `BarReader` tries both, and `Pipeline` keeps one per boss.
- The HUD of 2022 recordings has yet another bar, longer and orange, and is not supported.

## Conventions

- Numbers shown to the user or written to `runs.csv` use `Num`: space for thousands, comma for decimals.
- Commit simple changes (docs, small fixes) straight to `main`. Use a branch only for larger or risky work, and merge it once checked on recordings and, where it matters, in the live game.
