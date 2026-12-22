# A9 Tray

Small tray app for the ATK A9 Air+. Shows the battery level and switches polling rate and
sensor sampling rate when a listed game is running.

## Download

Get the zip from the [latest release](https://github.com/Kriissss/A9-Tray/releases/latest), or pick
an older one from [all versions](https://github.com/Kriissss/A9-Tray/releases). Extract it to a folder
you will keep, then run `A9Tray.exe`. Windows may warn that the publisher is unknown, because the
program is not signed.

To update, exit the app from its tray menu and replace `A9Tray.exe`. Your settings are kept.
The tray menu shows which version you have.

## Using it

- Hover over the tray icon for the battery level; click it for the window.
- Settings are kept in `settings.ini` next to the exe. To uninstall, turn off
  "Start with Windows", exit, and delete the folder.
- Close ATK HUB (app or web page) while using it, or the two may overwrite each other.
- DPI and mouse settings are stored on the mouse itself.

## Building

`build.ps1` uses the C# compiler included with Windows. `test\Tests.exe` checks the encoding;
`Tests.exe live` tries every setting on the mouse and restores it; `Tests.exe engine` tests the
game switching with a stand-in game. Exit the app before running the last two.

## Releasing

1. Change `AssemblyVersion` in `src/Program.cs` and add a section to `CHANGELOG.md`.
2. Commit, then push a matching tag: `git tag v1.0.1`, `git push origin main v1.0.1`.

GitHub then builds the app, runs the offline tests and publishes the zip. It stops if the tag and
the app's version differ.

## Protocol notes

HID usage page FF02, 17-byte reports, settings stored as value + (0x55 - value).
Addresses are in `src/Mouse.cs`. The PAW3955 sensor keeps its real DPI values at 6912
(6 bytes per stage), not at 0x0C like older ATK mice. The app refuses to write to any
model other than CID 1, MID 54.

## License

[MIT](LICENSE). The ATK logo (`src/logo.png`) belongs to ATK and is not covered by it. This is an
unofficial app, not made or endorsed by ATK.
