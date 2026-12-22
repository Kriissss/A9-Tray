# A9 Tray

Small tray app for the ATK A9 Air+. Shows the battery level and switches polling rate and
sensor sampling rate when a listed game is running.

- Run `build.ps1` once to create `A9Tray.exe`, then run it. Hover over the tray icon for the battery level; click it for the window.
- Settings are kept in `settings.ini` next to the exe. To uninstall, turn off
  "Start with Windows", exit, and delete the folder.
- Close ATK HUB (app or web page) while using it, or the two may overwrite each other.
- DPI and mouse settings are stored on the mouse itself.

## Building

`build.ps1` uses the C# compiler included with Windows. `test\Tests.exe` checks the encoding;
`Tests.exe live` tries every setting on the mouse and restores it; `Tests.exe engine` tests the
game switching with a stand-in game. Exit the app before running the last two.

## Protocol notes

HID usage page FF02, 17-byte reports, settings stored as value + (0x55 - value).
Addresses are in `src/Mouse.cs`. The PAW3955 sensor keeps its real DPI values at 6912
(6 bytes per stage), not at 0x0C like older ATK mice. The app refuses to write to any
model other than CID 1, MID 54.
