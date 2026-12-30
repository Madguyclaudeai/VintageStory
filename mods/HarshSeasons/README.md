# Harsh Seasons

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.0.

For Vintage Story 1.23.0-pre.5. Works on its own.

**Deep snow.** Where midwinter averages below -15 °C, snow piles up past the usual three layers, up to two blocks deep
at -28 °C. It buries doors, so you may have to dig your way out. Grass and flowers under it come back in the thaw.
Milder places keep vanilla snow.

**Fireplaces that heat rooms.** Build a fireplace, stack flues on it up through the roof, and fuel it (a load of eight
firewood is about a day). The fire heats the whole room it opens into, and the rooms next to it a little. How warm it
gets and how long that lasts depends on the walls, roof, floor, openings and size: a stone or cob house is still warm
the morning after, a plank shack is cold in an hour or two. An open door lets the heat out. Food spoils faster in a
warm room, so keep it in a cellar.

**Smoke.** A fire in a closed room with no way out for the smoke fills it. Thick smoke hurts, and then puts the fire out.

`/roomtemp` tells you how warm the room is and how well it holds heat. Settings are in `ModConfig/harshseasons.json`.

## For other mods

- `RoomHeatSystem.GetRoomTemperature(pos)` and `GetSmokeLevel(pos)`.
- `config/insulation.json` says how well each block holds heat; add entries with a JSON patch.

## Build and test

`dotnet build -c Release` with `VINTAGE_STORY` set to the game folder writes `bin/HarshSeasons.zip`.
`tools/headless/run.py` runs the test scripts on a server without a window. `/harshtest` has the commands they use.
