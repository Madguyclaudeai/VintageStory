# Rooms and Cellars

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.2.
Bigger cellars and greenhouses, doors and shapes that seal the way they look, a "sheltered" state between room and outdoors, and upgrades you build into a room. There are no room types: a room is a room, and each mechanic decides what it does with it.

Needs Overhaul Core 0.4.0, which holds the room check itself (`mods/OverhaulCore/src/Rooms`).

## What changes
- **Size:** a cellar cools fully up to 343 blocks of air (7 by 7 by 7, in any shape) and then fades evenly to nothing at 1,372. The game stops dead beyond 7 blocks. Any room can hold up to 20,000 blocks of air and be 96 long.
- **Walls:** crude doors seal but are drafty (90% of the cooling). Slabs, stairs and chiselled blocks seal wherever their shapes close the gap.
- **Fixed:** changes on the far side of a chunk border are noticed, and a room looked at just as its roof closes no longer keeps its old daylight.
- **Sheltered:** under a roof but not sealed. Being cold costs half as much hunger, things dry a little faster than outdoors, and plants under glass get +2 °C.
- **Finding leaks:** hold a lit torch, and its smoke drifts to the nearest gap. Walls you look at then say whether they seal and cool. Doors always say it, and containers show the cooling of their room and what holds it back. `/room` tells about the place you stand in.

## Upgrades
| Block | Effect |
|---|---|
| Vent pipe, one low and one high, both reaching open air | cellar 2 °C colder |
| Ice pit, filled with ice or snow | cellar 4 °C colder until it melts; filled once in winter it lasts a year |
| Straw ceiling over half the cellar | full cooling up to 600 blocks |
| Water jars | greenhouse +2 °C |
| Hide curtain | seals a doorway you can walk through |

Nothing gets worse than in the game without them.

## Settings
`ModConfig/roomsandcellars.json` on the server; clients follow it. See `src/RoomsConfig.cs` for what each number means.

## For other mods
`RoomText.MayShow(player, topic)` decides whether a player sees the text about a "container", "door" or "wall". It is the only hook Research needs.

## Build
.NET 10 SDK, `VINTAGE_STORY` set to the game folder, then `dotnet build -c Release`. Output: `bin/RoomsAndCellars.zip`. Shapes come from `tools/gen_shapes.py`.

## Tests
`tests/` is a separate server mod. Build it, put its zip next to the two mods on a throwaway server, wait for "Dedicated Server now running" and run `/roomstest` from the console. It builds rooms high above spawn, writes `[roomstest]` lines to server-main.log and ends with `TESTS DONE` after about half a minute.
