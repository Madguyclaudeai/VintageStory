# Sawmill rebuild: what the blueprint left open

Version 0.1.0, mod id `sawmillrebuild`, game 1.23.0-pre.5. Built from `brief.md` alone.

## The gaps that matter most
These could each have gone another way and given a different mod.

1. **"Normal speed" has no number.** I took 48 rpm (speed 1 in the game's code), where the game's quern also runs at its listed time. A windmill's own top speed is 0.6 of that, so without gears a log takes at least 10 seconds, not 6.
2. **How much heavier is "heavier to turn"?** No number. I used 0.12 while sawing and 0.01 when empty. The game's quern is 0.1.
3. **How do other mods add things to saw?** The brief says they can, not how. I made a file format: `assets/<mod>/config/sawing/*.json`.
4. **How does wood from other mods work?** I match the game's naming (`log-placed-<wood>-ud` to `plank-<wood>`) in any mod. For other names I follow that mod's own hand saw recipe and double the planks.
5. **Does the hand saw change apply to other mods' logs?** "12 from the sawmill, 6 with a hand saw" is stated for planks in general, so I halve every "one log and a saw gives planks" recipe, not only the game's.
6. **What is in the crafting grid, and where?** Only the ingredients are given. I chose the layout, and no tools.
7. **"While you are away" when nobody is near.** The mill stops when its part of the world is unloaded, like the game's own machines. It doesn't catch up afterwards.
8. **What game this is for.** Never said.

## Choices, sheet by sheet
**Sawmill (item)**
- Grid: beam, blade, beam / axle, nails, axle / beam, beam, beam. Both nails go in one slot.
- "Bronze or better" is tin, bismuth and black bronze, iron, meteoric iron and steel. Not copper, gold or silver.
- Any metal for the nails, any wood for the beams and axles, and they may be mixed. No very aged or rotten beams.
- The mill always looks the same: oak frame, iron blade. The blade never wears out and doesn't change the speed.
- Mills don't stack. Breaking one gives it back with everything in it, but not the progress of the log.
- It passes power through, so mills can stand in a row on one shaft.

**Planks and support beams**
- "A piece of a big redwood log" is the game's `logsection` block.
- A debarked log only makes beams, with no choice of planks. Every sort takes the same 6 seconds.
- The game has no hand recipe for beams from very aged and rotten debarked logs, so the mill refuses them too.
- Blocks of planks can't be sawn in the mill. By hand they still give 4.

**Behaviour**
- "Faster when the axle is faster" is a straight line: half the speed, twice the time. No upper limit.
- "Chest" means any block that keeps items, not only chests. Chutes and other sawmills don't count.
- "Mill full" means the output slot can't take more. A different kind of wood in it also counts as full.
- One batch may be split over the chest, the mill and the ground.
- "No room anywhere" means the chest and the mill are full and a block stands in front. With open space in front the mill never stops, and keeps dropping planks.
- Planks waiting in the mill move to a chest that is placed later.
- Chute: the mill also pushes, because the game's flat straight chute never pulls by itself. A hopper below works as well.
- The mill looks for room before it saws, so a log that can't be placed isn't started.
- Taking the log out loses its progress. When the axle stops, the progress stays.
- Look-at text, exact words chosen by me: no log, no axle on its left or right side, the axle is not turning, no room.
- Right-click always opens the window, also with a log in hand. In claimed land you need permission to use it.
- Placing: the front faces the player if the axle allows it. Between two axles in different directions the first found wins. A mill that already stands doesn't turn when an axle is added.
- Logs go in at the back, the top and both sides, never the front or below.

**Looks and sound** (the brief has one line)
- The model, how far the blade moves (1/16 block, two strokes a turn), the size of the log and the dust are mine.
- The shaft runs under the log bed, since the game's axles are at half height and the log needs to pass.
- The sawing sound is made by a script. No recording is used.

**Window**
- One square is 51 pixels, so 12 by 7 is 612 by 357. That is large for two slots, but I kept the map as drawn.
- The picture at (6,4) is an arrow over squares 5 to 8. It is centred on the screen.
- `=` on row 1 has no text given. I used "Sawmill".
- One slot in, one slot out, each with a normal stack.

## Taken from the project or the game, not the brief
- The game and its version, that it is a C# mod, the author name, the folder layout and packaging (other mods' project file).
- What a log, axle, chute, hopper, saw blade and support beam are, and their codes (the game's files).
- Known pitfalls and the test server script (our building notes).

## Small things in the brief itself
- "The game gives 12 by hand now" means a game recipe has to change. It sits in a Numbers field and is easy to miss. It deserves its own rule.
- "Hopper or chute" is one square behind the mill, but a chute that takes planks away belongs in front or below. The map shows only the first.
- Setup from above can't show "top" or "below", so those are only in words.
- "Made from" for planks and beams describes sawing, while for the mill it describes the crafting grid.
- "What it does: left blank" for planks and beams needed no answer. They are the game's own items, which the brief doesn't say.

## Tested
44 checks pass on the real 1.23.0-pre.5 server (`tests/SawTest/run.sh`): recipes, all 14 kinds of log, two made-up mod woods, times, chest, chutes, hoppers, full and blocked, two mills on one shaft, placing from every side, breaking.

**Not tested:** anything on a screen (window, model, moving blade and log, dust, sound), saving and loading a world, and playing next to our other mods. It must not run together with the real Sawmill, since both change the hand saw.

## Seen of the original
No code, notes or numbers. I saw that `mods/Sawmill` exists, and its zip's name, version (0.2.0) and size in the project's file list. Mentions of Sawmill in shared notes were filtered out.
