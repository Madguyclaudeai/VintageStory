# Sawmill

> **0.2.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.1.2.

A sash sawmill for Vintage Story 1.23.0-pre.5, driven by windmills or water wheels. Works on its own; no other mod needed.

- One block. Timber comes out of the front, an axle joins on either side.
- Logs go in by hand, or from a hopper or chute (top, back and sides). Timber goes into a container in front, else into the mill's output slot, else onto the ground in front. A chute in front or below pulls from the output slot. If there is no room anywhere the mill stops and keeps the log.
- 12 planks per log, 3 support beams per debarked log, 6 seconds each at network speed 1.
- It loads the axle with 0.15 while cutting and 0.02 when idle.

## Adding cuts from another mod
Put a file in `assets/<your mod id>/config/sawcuts/`; see `assets/sawmill/config/sawcuts/wood.json`.

## Building
Set `VINTAGE_STORY` to the game folder (or copy the DLLs into `lib/`), then `dotnet build`. The mod zip lands in `bin/Sawmill.zip`.
`tools/gen_shapes.py` writes the shapes.

## Testing
`/sawmilltest build`, wait two minutes, `/sawmilltest report`. It works from the server console; `tools/headless/` has a script for Debug Export's inbox.
