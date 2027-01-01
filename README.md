# Laurel

A Steam achievement manager for Windows.

Pick a game, tick the achievements you want, press Save to Steam. Unticking locks them again.

![Game list](screenshots/library.png)

![A game](screenshots/game.png)

![Modern view](screenshots/modern.png)

## What it does

* Lists your games with their art and your progress
* Search, filters, sorting, favorites and recently opened
* Achievement icons, unlock dates and how many players have each one
* Timed unlock, which gives the ticked achievements one by one over the hours you choose. Queue several games, pause and resume, and leave it in the tray
* Hour farming. Steam counts the games as running so you get hours while you do something else, up to 32 at once
* Optionally shows what you're farming on your Discord profile
* Fake playing, which shows any game you type as what you're playing on Discord
* Recent Activity, which opens a small window under the game's program name so Discord keeps it on your profile. The Discord options use Discord's own entry for the game when there is one, which Discord doesn't really allow, so that's at your own risk
* Finish next sorting, to see which games are quickest to complete
* History of everything Laurel changed, with undo
* Check for updates button that downloads the newest version from here and restarts (it also asks GitHub when it starts)
* Controller support in the modern view
* Stats editor
* Backup and restore
* Dark and light mode
* An optional modern view, like a console menu. Laurel starts in the classic view, press Modern view at the top to switch
* A PlayStation games filter for the ones PlayStation publishes on Steam

## Requirements

* Windows 10 or 11, 64 bit
* Steam installed, running and logged in
* The games have to be on the account you're logged in to

You don't need .NET or any game files. The game doesn't have to be installed.

## Get it

Download `Laurel.exe` from the releases page and run it.

Windows may warn you the first time because the file isn't signed.

## Keys

| Key | |
| --- | --- |
| Ctrl+F | search |
| Ctrl+D | favorite |
| Ctrl+S | save to Steam |
| F5 | reload |
| Esc | back to the list |

## Controller

In the modern view. Left and right pick a game, A opens, B goes back, X marks a favorite, Y changes the sorting, LB and RB change the filter. Inside a game, up and down move, A ticks and Start saves.

## Good to know

Protected achievements are set by the game's server. Steam won't accept changes to them from your PC, so Laurel shows them but can't change them.

PlayStation trophies are separate from Steam achievements. This only changes Steam.

Timed unlock only runs while Laurel is running and the PC is awake. If you quit, it waits for you to resume it. Steam shows you as playing it. Sites that track achievements may still notice.

A backup is made before every save, in `%APPDATA%\Laurel\backups`. Restoring puts achievements back, but ones that get unlocked again will have a new date.

For games Steam has no name for on your PC, Laurel asks the Steam store.

The list comes from what Steam has saved on your PC. If a game is missing, open it once in Steam and press Refresh.

Use it at your own risk, mostly with online games.

## Build

You need the .NET 9 SDK.

    dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true

## License

The source code is public. See LICENSE for what you can do with it.

Steam is a trademark of Valve. Laurel is not made or approved by Valve.
