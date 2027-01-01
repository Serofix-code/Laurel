# Laurel

A small Steam achievement manager for Windows.

Pick a game, tick the achievements you want, press Save to Steam. Unticking locks them again.

* Game art, achievement icons and unlock dates
* Filter and sort your games, with progress on each one
* Stats editor
* Backup and restore. A backup is also made before every save, in `%APPDATA%\Laurel\backups`
* Dark and light mode

Restoring puts achievements back, but ones that get unlocked again will have a new date.

## Need

Windows, the .NET 9 desktop runtime, Steam running and logged in, and at least one installed 64 bit Steam game (Laurel uses its `steam_api64.dll`).

## Build

    dotnet build -c Release

## Good to know

Some achievements are protected. The game's server sets them and Steam won't accept changes from your PC. Laurel shows them but can't change them.

PlayStation trophies are separate from Steam achievements. This only changes Steam.

The list shows installed games and games Steam has already saved achievement data for.

Use it at your own risk, mostly with online games.

## License

The source code is public. See LICENSE for what you can do with it.
