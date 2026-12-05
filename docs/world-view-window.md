# Plan: the World View as a popped-out window

State: built 2026-12-03; VM round 2 (2026-12-05): 14 GREEN, drag-turn failed (camera axes stay at zero over the floating window), quit error. Round 3 build: the camera turn falls back to the pointer move (`WorldViewTurn`), no unload at quit.

## Why

- A player wants the 3D World View windowed on a second monitor.
- The game can only put it there fullscreen (its own second-monitor option).
- Pop-Out keeps the World View on the main screen since its first version (`PopOutScreen.StayHome`).

## Goal

- The World View pops out like every other game window: title bar pop-out mark, a desktop window of its own, drag, resize, snap, maximize, layouts.
- The 3D world in it stays live and playable: camera turn and zoom, select, order.
- The main screen then shows the map on the whole screen.
- Works on one monitor too (floats over the game), so most of it can be tested in the VM.

## How: reuse what is there

| Piece | Today | Change |
|---|---|---|
| 3D picture | The game draws the 3D world into its own pip image, which `Pip3DView` paints | Nothing to do: the picture moves with the window (found while building; the desktop-mode texture is not needed) |
| Window chrome | The World View is a normal game window (`WorldViewModel`) | Pops out to the pop-out screen like the others: the game's own title bar, frame, menus |
| Desktop window | `FloatingBoard` reads its picture back (`AsyncGPUReadback`) and shows it (`UpdateLayeredWindow`) at Refresh rate (15/s) | The window holding the World View gets its own rate (new setting, default 30/s, up to the game's frame rate); only its rectangle is read back |
| Mouse to the world | `MouseHandedToWorld` / `RemapMouse` use the World View's rectangle on the game screen | Use the floating window's rectangle on the desktop; mouse buttons and wheel go on to the game (see Risks) |
| Main screen | The map is a window in Desktop mode | Map fullscreen while the World View is out; the game's pip image is off |

## Steps

1. **Input spike first** (decides the rest): from a floating window, send button, wheel and move messages on to the game's window with translated points; check the game's camera and selection see them (`Input.GetMouseButton*`, `Input.GetAxis("Mouse ScrollWheel")`, `"Mouse X/Y"`).
2. Let `WorldViewModel` pop out (drop it from `StayHome`); `MapViewModel` stays home.
3. Texture path on while the World View is out (`DesktopPatches.Live` = Desktop mode or World View out); release it when it comes back or the mission ends.
4. Main screen: map to fullscreen while out, back to the player's layout after.
5. Own refresh rate for the World View window: setting `World View rate` (5 to 60, default 30), Options tab row.
6. Mouse: world rectangle from the floating window; a press that began in it stays with the world until released (as today).
7. The game's own "World View on second monitor" on: the pop-out mark on the World View is off, tooltip says why.
8. Exclusive fullscreen: log warning as today; floating windows need borderless windowed.
9. Layouts and window memory: the World View's place and size are saved like any other window.
10. Texts in all nine languages (tooltip, Options row); README, `docs/features.md`, `docs/settings.md`, CHANGELOG `## Unreleased`.

## Risks

| Risk | What then |
|---|---|
| The game's input reads only its own window: forwarded messages may not move the camera or select | Spike step 1. Fallback: Harmony on the game's input reads (`CameraControls`, `MouseControlState`) fed from the floating window; last resort: view-only World View, said in the texts |
| Read-back cost at 30/s (1080p is about 8 MB a frame) | Own rate setting; read back only the World View; measure frame time before/after with `tools/perf-director` |
| Supersampling makes the camera texture big | Already shrunk before showing (`TextureResolve`); read back the shown texture only |
| Photo mode, map fullscreen toggles, game's own second monitor option | Each gets a test row |
| Desktop mode on at the same time | World View out wins; desktops arrange the rest |

## Test (one round, `tests/popout/test-plan-<version>.md`)

- VM, one start, one mission (Intro 01 Red Sea Breakout); a second mission in the same game for "place remembered".
- Rows: pop out and back, live picture, camera turn and zoom, select and order a unit, resize and maximize, rate setting, layouts, photo mode, the game's own second-monitor option, frame time before/after, error count.
- Not run in the VM: dragging onto a real second monitor (one screen there).
