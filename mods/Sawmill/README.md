# Sawmill

> **0.2.0 and later are for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.2.

A sash sawmill for Vintage Story 1.23.0-pre.5, driven by windmills or water wheels. Works on its own; no other mod needed.

- One block. Timber comes out of the front, an axle joins on either side.
- Logs go in by hand, or from a hopper or chute (top, back and sides). Timber goes into a container in front, else into the mill's output slot, else onto the ground in front. What waits in the output slot goes on to a container placed in front, or to a chute or hopper in front or below. If there is no room anywhere the mill stops and keeps the log.
- The front faces the player when placed, unless an axle next to it asks for a quarter turn.
- 12 planks per log, 3 support beams per debarked log, 6 seconds each at network speed 1.
- It loads the axle with 0.15 while cutting and 0.02 when idle.

## Wood from other mods
A log with a hand saw recipe works without any file. Its hand recipe is halved like the game's own, and the mill gives twice that. Other results, such as beams, are the same as by hand.

To set the numbers yourself, or to saw something that isn't a log:

Put a file in `assets/<your mod id>/config/sawcuts/`; see `assets/sawmill/config/sawcuts/wood.json`.

## Building
Set `VINTAGE_STORY` to the game folder (or copy the DLLs into `lib/`), then `dotnet build`. The mod zip lands in `bin/Sawmill.zip`.
`tools/gen_shapes.py` writes the shapes.

## Testing
`tests/SawTest/run.sh` runs 45 checks on the real server. By hand: `/sawmilltest build`, wait two minutes, `/sawmilltest report`. It works from the server console; `tools/headless/` has a script for Debug Export's inbox.
