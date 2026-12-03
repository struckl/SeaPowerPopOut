# Sea Power: R.A.T.S. Pop-Out Windows

Pops the game's windows out into windows of their own that move freely over every monitor, and adds window handling on the main screen: remembered places, snapping, a better Unit Reference.

| | |
| --- | --- |
| Questions | [R.A.T.S. Discord](https://discord.gg/CzuHd4f8Yf): help, ideas, talk; the first place to ask |
| Version | `2.0.1` |
| Game | Sea Power 0.9.3 (build 261116), the current main version |
| Needs | [Keel](https://steamcommunity.com/sharedfiles/filedetails/?id=3835527459), the mod loader, and [R.A.T.S. Rigging](https://steamcommunity.com/sharedfiles/filedetails/?id=3843688859), the part the R.A.T.S. mods share (a copy comes with this mod for now) |
| Get it | [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3826396311) (package about 250 KB) |
| Settings | Options menu > Pop-Out Windows tab; more in the title bar menu > Pop-Out Windows settings |
| Bug reports | [R.A.T.S. feedback board](https://hub.sewerlabs.dev/s/popout) |
| Source | R.A.T.S. Source License, see `LICENSE` |

![The map on the main screen, the popped-out windows on the second monitor](workshop/screenshots/01-two-monitors.jpg)

## Features

- A pop-out mark in the title bar turns a game window into a window of its own: drag it anywhere, across monitors or over the game, like any Windows window.
- Works for the formation manager, message log, camera controls, unit status, sensor and doctrine windows.
- The World View (the 3D inset over the full map) pops out too: a live 3D window you can turn, zoom and click into.
- Popped-out windows snap to each other and to the monitor edges (Shift moves one freely) and resize at their edges, beyond the game's maximum.
- Drag a window out of the game to pop it; double-click its title bar to maximize it on its monitor.
- Layouts: save and load sets of popped-out windows (title bar menu > Layouts).
- Hide / show them all and glass mode (see-through, clicks go through): title bar menu, or Ctrl+Shift+P / Ctrl+Shift+G.
- Popped-out windows come back in the same place in the next mission.
- Wide resize corners on every window, on both screens.
- Remembered window positions, sizes and maximized state; a thin frame, double-click to maximize, a gear settings panel in nine languages.
- A better Unit Reference: sorted by date, loadout variants, search in descriptions, armed only, splitter, remembered choices.
- Unit Status: full unit name, a Reference tab and a Track tab.
- Campaign Task Force Builder fixes: loadouts oldest first, strict loadouts, dismiss damaged ships, hull swap price.
- Optional desktop mode: the minimap key switches between 2 to 5 window layouts.
- Window handling is based on rgreat's [Smart Windows](https://steamcommunity.com/sharedfiles/filedetails/?id=3813683442).

Full detail: [docs/features.md](docs/features.md).

## Install

1. Install Keel, the mod loader: subscribe, switch it on in the Mods menu, copy its one stub file once.
2. Subscribe to [R.A.T.S. Pop-Out Windows](https://steamcommunity.com/sharedfiles/filedetails/?id=3826396311) on the Workshop; its required item [R.A.T.S. Rigging](https://steamcommunity.com/sharedfiles/filedetails/?id=3843688859) comes with it.
3. Already have Pop-Out? Nothing to do: a copy of Rigging is built into the mod for now, and a notice on the main menu offers the Rigging item.
4. In a mission, click the pop-out mark left of the X in a window's title bar and choose "Pop out into a window of its own".

Manual install: put `SeaPowerPopOut.dll` and `_info.ini` into `<Sea Power>\Sea Power_Data\StreamingAssets\SeaPowerPopOut\`.

## Settings

| Setting | Default | What |
| --- | --- | --- |
| 1. General > Enable mod | on | master switch for the whole mod |
| 1. General > Enable window memory | on | master switch for every Smart Windows feature (needs a restart) |
| 2. Pop-out screen > Monitor | 0 | where a window first opens: 0 = first monitor the game does not use; 1 = the game's; 2, 3 = the next ones |
| 2. Pop-out screen > Refresh rate | 15 | new content per second in popped-out windows (5-60) |
| 2. Pop-out screen > World View rate | 30 | frames per second of the popped-out World View (5-60) |
| 2. Pop-out screen > Hide or show key / Glass mode key | Ctrl+Shift+P / G | hotkeys |
| 2. Pop-out screen > Drag out to pop | on | drag a window out of the game to pop it |
| 2. Pop-out screen > Always on top | on | windows stay above other programs while you are in the game |
| 2. Pop-out screen > UI scale | 1.0 | size of the windows there |
| 3. Remembered layout > Popped-out windows | empty | clear it to bring every window back |
| B. Desktop mode > Enabled | off | the minimap key switches window layouts |
| 6. Unit Reference > Armed only | off | leave out units without weapons |

- Many settings need a restart. Every Smart Windows feature has its own switch; all of them: [docs/settings.md](docs/settings.md).

## Needs to know

- Works with one monitor too: popped-out windows then float over the game.
- The World View pops out only with the map on the full screen, without desktop mode, and not while the game puts the World View on another monitor itself.
- Exclusive fullscreen with a second monitor can freeze the world view: use borderless windowed (Options > Graphics).
- No game files are changed. Uninstall by unsubscribing or deleting the folder.

## Building

- Needs the .NET SDK 8, Sea Power installed and the SeaPowerRigging repo (R.A.T.S. Rigging) next to this one.
- One build for the game's current main version.

```bash
dotnet build src/SeaPowerPopOut/SeaPowerPopOut.csproj -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\Sea Power"
```

Details, how it works and the source layout: [docs/building.md](docs/building.md). Releases: [docs/workshop.md](docs/workshop.md).

## Credits and license

- [R.A.T.S. Source License](LICENSE): read it, fork it, send fixes; no re-uploads, no reuse in other projects.
- Window handling is based on rgreat's Smart Windows (link above); thanks to rgreat for the original.
- Not affiliated with Triassic Games or MicroProse. Nothing of the game is included in this repository or in the mod.
