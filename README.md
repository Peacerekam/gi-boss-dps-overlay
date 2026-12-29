# GI Boss DPS Overlay

See your team's DPS live while you fight bosses in Genshin Impact. Made mainly for **Stygian Onslaught**, but it also works on most other bosses with an HP bar at the top of the screen.

**It only reads the screen.** It takes screenshots and reads the boss's name, HP bar and timer from them. It doesn't inject anything into the game, read its memory or look at network traffic.

![The overlay during a Stygian Onslaught fight, in the game's own style](docs/in-game-graph.jpg)

## Download

**[Download the latest version](../../releases/latest)** and get `GiBossDps.exe` from the list of files.

You only need the exe, not the "Source code" files. To build it yourself or see how it works, read [DEVELOPMENT.md](DEVELOPMENT.md).

## Features

- Average DPS, DPS in the last 10 seconds and estimated clear time
- In Stygian Onslaught: the DPS you need to clear in time
- Three overlay looks: a panel you can move and resize, or one of two styles that blend in with the game's own HUD
- A history of your runs, with a DPS chart and the damage of each rotation

## Pictures

The picture at the top shows the **In-game + Graph** look in Stygian Onslaught. DPS, boss HP, the clear time and the graph look like a part of the game.

**Panel**, which you can put anywhere, here in a fight in the open world:

![The panel next to the minimap during an open-world fight](docs/panel.jpg)

**The app window**, with a preview of the overlay on the left and a past run with its rotations on the right:

<p>
  <img src="docs/live.png" width="49%" alt="The Live tab with a preview of the overlay">
  <img src="docs/runs.png" width="49%" alt="The Runs tab with the DPS chart and rotations of a fight">
</p>

## How to use

1. Put `GiBossDps.exe` in a folder of its own and start it. There is nothing to install.
2. Run Genshin Impact in **borderless or windowed** mode, with the game language set to **English**.
3. Fight a boss. The overlay shows the numbers by itself.

You can change the look of the overlay on the **Live** tab, and its size and opacity in **Settings**.

- **Update:** the app tells you when there is a new version. Click **Update now**, and it downloads it and restarts. Your settings and runs are kept.
- **Remove:** delete the folder.

## Requirements

- 64-bit Windows 10 (version 2004) or later
- Windows' English text recognition. If the app says that no OCR language is installed, or doesn't recognise bosses, add English (United States) in the Windows language settings.
- A 16:9 screen. Other shapes may work, but have not been tested.

## Good to know

- **Windows warning:** the exe is not signed, so Windows may say that it protected your PC. If you want to run it anyway, click "More info", then "Run anyway".
- **First start:** it takes a little longer, because the app unpacks about 170 MB to your temporary files.
- **Internet:** the app only goes online to download the boss HP of the current Stygian season from lunaris.moe, and to look for new versions here on GitHub (can be switched off in Settings). It doesn't send your runs or settings anywhere.
- **Overlay position:** don't put the panel over the boss's name, level, HP bar or timer, because the app has to see them. It turns red if it is in the way.
- **`~` before a number:** outside Stygian Onslaught, the max HP of a boss is sometimes an estimate. The `~` goes away once enough of your hits confirm it.
- **Menacing difficulty:** bosses have extra HP there that lunaris.moe doesn't include, so it is added by hand every season. Until there is an update for a new season, DPS is shown in % of boss HP, unless you enter the max HP in Settings.
- **Co-op:** boss HP is higher there, so the DPS shown can be too low.

## Disclaimer

This is an unofficial fan project, not affiliated with or endorsed by HoYoverse. Genshin Impact is a trademark of its owner. HoYoverse has not approved this tool, so use it at your own risk.
