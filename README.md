# GI Boss DPS Overlay

See your team's DPS live while you fight bosses in Genshin Impact. Made mainly for **Stygian Onslaught**, but it also works on most other bosses with an HP bar at the top of the screen.

**It only reads the screen.** It takes screenshots and reads things like the boss's name, HP bar, timer and damage numbers from them. It doesn't inject anything into the game, read its memory or look at network traffic.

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
2. Run Genshin Impact in **borderless or windowed** mode.
3. Fight a boss. The overlay shows the numbers by itself.

You can change the look of the overlay on the **Live** tab, and its size, opacity and how long it stays in **Settings**.

- **Update:** the app tells you when there is a new version. Click **Update now**, and it downloads it and restarts. Your settings and runs are kept.
- **Remove:** delete the folder.

## How DPS is measured

**DPS comes from the boss's HP bar, not from adding up damage numbers.** The app sees what share of the bar is gone and multiplies it by the boss's max HP:

> DPS = share of HP lost × max HP / fight time

For example, if a boss with 5 000 000 HP loses 40 % in 20 seconds, that is 100 000 DPS. Damage numbers that overlap or are hard to read don't lower your DPS. Damage to shields isn't counted, because it doesn't move the HP bar.

**Damage numbers only help to find the boss's max HP**, and only when it isn't certain:

| Fight | Where max HP comes from | Uses damage numbers? |
|---|---|---|
| Stygian Onslaught | Data of the current season | Never |
| Any boss whose max HP you entered yourself | Your value | Never |
| Other bosses: open world, weekly, Spiral Abyss, local legends | The game's data, checked against your hits | Until your hits confirm it, then it is remembered |
| Bosses the app doesn't know, such as new ones | Estimated from your hits | Always |

Other bosses need this check because the same boss can have different HP in different places, and the Spiral Abyss multiplies it. The app compares your hits with how far the bar drops: if a hit for 280 000 takes away 5 % of the bar, the boss has about 5 600 000 HP. It takes at least three such hits, often more, to be sure. When the max HP is corrected, so is the DPS of the whole fight.

## Requirements

- 64-bit Windows 10 (version 2004) or later
- Windows' English text recognition. If the app says that no OCR language is installed, or doesn't recognise bosses, add English (United States) in the Windows language settings.
- For some game languages, Windows' text recognition for that language too (see below).
- A 16:9 screen. Other shapes may work, but have not been tested.

## Game languages

The app follows the language of the game by itself. You can also choose it in **Settings**. The app itself, and the boss names it shows, are in English.

| Game language | What you need |
|---|---|
| English, German, French, Spanish, Portuguese, Italian, Turkish, Indonesian, Vietnamese | Nothing |
| Japanese, Korean, Chinese, Russian | Add that language in the Windows language settings. Windows itself can stay in your own language. |
| Thai | Windows can't read Thai, so only bosses with an English name are recognised |

Languages other than English were only tested with edited recordings so far. If something isn't recognised in yours, please [open an issue](../../issues) with a screenshot of the fight.

## Good to know

- **Windows warning:** the exe is not signed, so Windows may say that it protected your PC. If you want to run it anyway, click "More info", then "Run anyway".
- **First start:** it takes a little longer, because the app unpacks about 170 MB to your temporary files.
- **Internet:** the app only goes online to download the boss HP of the current Stygian season from lunaris.moe, and to look for new versions here on GitHub (can be switched off in Settings). It doesn't send your runs or settings anywhere.
- **Overlay position:** don't put the panel over the boss's name, level, HP bar or timer, because the app has to see them. It turns red if it is in the way.
- **`~` before a number:** outside Stygian Onslaught, the max HP of a boss is sometimes an estimate. The `~` goes away once enough of your hits confirm it. For bosses the app doesn't know, it stays.
- **Menacing difficulty:** bosses have extra HP there that lunaris.moe doesn't include, so it is added by hand every season. Until there is an update for a new season, DPS is shown in % of boss HP, unless you enter the max HP in Settings.
- **Co-op:** boss HP is higher there, so the DPS shown can be too low.

## Disclaimer

This is an unofficial fan project, not affiliated with or endorsed by HoYoverse. Genshin Impact is a trademark of its owner. HoYoverse has not approved this tool, so use it at your own risk.
