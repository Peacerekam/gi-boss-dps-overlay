# Stygian DPS overlay (prototype)

Shows DPS against the boss in Genshin's Stygian Onslaught, using only screenshots of the top HUD strip.
It does not open the game process, inject anything or look at network traffic.

## Run

Quit a running overlay before rebuilding, otherwise its files are locked.

    dotnet build -c Release -o bin/out
    bin/out/StygianDps.exe

Start it before or during a fight. Run the game in **borderless / windowed** mode.

It is a normal window that can be resized, or minimized to the taskbar or the tray, and it keeps working while minimized.
To get it back from the tray, double-click the icon or start the app again.

- **Live**: DPS of the current fight, and the in-game overlay: show or hide it, or move it by dragging. The
  overlay fades away when the DPS has not changed for a minute and comes back with the next fight.
- **Runs**: past attempts from `runs.csv`. Clear runs moves that file to the Recycle Bin.
- **Settings**: overlay size, opacity and hiding from recordings, boss max HP, screenshots per second, game window title.

Closing the window closes the app. The fight is still read while you click around in another window, as long as nothing is in
front of the boss HP bar.

Optional shortcuts (can be switched off in Settings): Ctrl+Alt+M move the overlay, Ctrl+Alt+H show / hide it, Ctrl+Alt+Q close the app.

Next to the exe: `config.json` (all settings), `runs.csv` (one row per attempt), `cache/` (boss HP).

## How it works

1. `BarReader`: length of the red fill = current HP. The yellow "recent damage" trail is ignored.
2. `HudOcr`: Windows' built-in OCR reads the timer (10x/s), boss name and `Lv.`.
3. `BossDb`: name + level -> max HP, from lunaris.moe. One download per 42-day season, then cached.
4. `FightTracker`: DPS = HP lost / in-game time, so results match the clear time the game shows.
   How a fight ended comes from the game: "Battle Complete" / "Challenge Completed" / "Battle Failed" title, or the
   dimmed Continue / Retry / Abandon menu. That menu pauses the clock.

## Test on a recording (needs ffmpeg in PATH)

    bin/out/StygianDps.exe --replay "C:\path\to\recording.mp4" | Out-Host   # results per attempt (Git Bash: | cat)
    bin/out/StygianDps.exe --window "Some Player Title"                        # live overlay on any window

`--csv out.csv` writes every reading, `--start 280` skips ahead, `--height 1080` simulates a lower resolution.

## Limits

- 1 bar pixel is 0,185 % of boss HP at 1440p, so single small hits are invisible; totals are not affected.
- Boss names are matched in English only.
- Don't place the overlay over the boss name, `Lv.`, HP bar or timer: it reads the same screen you see.
  It turns red and says what it is in the way of. Not needed with `HideFromRecordings`, which also hides it from itself.
- Damage into shields does not move the HP bar, so it is not counted.
- Time limits of 120 s and 600 s are recognised, from the timer itself. If the overlay is started with under 2 minutes left
  on a 600 s fight, it will assume 120 s.
- After a kill, the result appears once the game shows its results screen (1-2 s). The clear time is then taken from that
  screen; if you skip it quickly, the time comes from the countdown and can be 1 s off.
