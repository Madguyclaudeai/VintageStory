# River Currents

River water whose **source blocks carry a current**. The surface visibly moves, swimmers, items and boats drift downstream, and water wheels turn in it. Design and research: `Mods/River currents.md` in the knowledge base vault.

**0.2.x:** river water in three speed tiers, river ice that keeps the current, and ice that catches up when a chunk loads. No worldgen yet.

## What's in it
| Block | Code | Current | Push per axis | flowSpeed | Turns vanilla water wheels |
|---|---|---|---|---|---|
| Slow river water | `rivercurrents:riverslow-{flow}-{height}` | about 0.3 blocks/s; its `still` variant is the still shallows | 0.0003 | 1 | No |
| River water (calm) | `rivercurrents:riverwater-{flow}-{height}` | slow, about 0.7 blocks/s | 0.0007 | 1 | No (needs the water wheel mod to lower its minimum) |
| River rapids | `rivercurrents:riverrapids-{flow}-{height}` | fast | 0.004 (same as rapid water) | 2 | Yes |

- Same variants as vanilla water (`flow` = n, ne, e, se, s, sw, w, nw, d, still; `height` = 1-7) and `liquidCode: "water"`, so river water merges with lakes, and buckets fill with ordinary water.
- A Harmony postfix on `BlockBehaviorFiniteSpreadingLiquid.GetLiquidBlockId` stops vanilla from turning river sources still, and refilled gaps take the current of the river around them.
- Calm river sources spawn no surface particles (a river has thousands of blocks). Rapids keep them.
- Water wheels don't use up river water (unlike vanilla rapid water), because river water keeps `multiplySpread: true`.

- Width sets speed (`RiverTiers.FromWidth`): up to 3 wide rapids, up to 8 calm, wider slow. Shallows run one tier slower than the centre, and a slow river's shallows are still.

## River ice
- `rivercurrents:riverice-{tier}-{flow}` (tier still, slow, calm). Melting or breaking it gives back the river water it froze from, current included.
- Freezing follows accumulated freezing degree-days (AFDD) from the game's own daily temperatures. Ice grows as alpha x sqrt(AFDD) and melts by degree-days above zero. Still water starts after 2 AFDD, slow after 20, calm after 60; rapids never freeze. A block shows ice once the modelled thickness passes 2 cm times a per-block jitter of 0.5 to 1.5, so rivers freeze and thaw in patches.
- Still and slow water freeze out from the banks; calm water only closes over from ice next to it.
- Catch-up: when a chunk column loads, its surface river ice (and, by default, vanilla pond ice) is set to what the model says for today, so no frozen rivers in June or open rivers in December, and early spring loads part-frozen. Config: `ModConfig/rivercurrents.json`, `CatchUpVanillaIce`.
- Needs the world's snow accumulation setting on (same switch as vanilla freezing).
- Commands: `/riverice info` (thickness and AFDD per tier where you stand), `/riverice check [radius]` (re-run the catch-up around you).

## Changes
- 0.2.0: slow river tier, width and depth tiers in `/rivertest`, river ice with the AFDD model and chunk-load catch-up.
- 0.1.2: freshwater fish now spawn in, and can be caught from, calm river water (vanilla only allowed still water). Rapids still have no fish.
- 0.1.1: calm river water gets `flowSpeed: 1` (water wheels read 0 without it and never turned). Calm drift slowed from 0.0015 to 0.0007 per axis, since ~1.75 blocks/s was measured in game.
- 0.1.0: first test build.

## Install
Drop `RiverCurrents.zip` into `%AppData%\VintagestoryData\Mods`. Needed on both client and server. Game 1.22.7.

## Test it (creative world)
1. Make a creative world, or use `/gamemode creative`.
2. Look the way you want the river to flow and run `/rivertest` (tier from width) or `/rivertest slow|calm|rapids`. Optional size: `/rivertest calm 48 7` (length, width). It builds a walled channel in front of you: 2 deep in the middle, with 1-deep shallows one tier slower on each side.
3. Check:
   - [ ] The surface animates in the flow direction and keeps doing so after ~10 seconds.
   - [ ] Swimming or dropping an item, you drift downstream. Rapids push harder.
   - [ ] Take a bucket of water out of the middle. The gap refills and points the same way as its neighbours, not still.
   - [ ] Place and break a block inside the river. The blocks around it keep their current.
   - [ ] Break a bank wall. Water spills out like normal water, and the river blocks stay flowing.
   - [ ] Rapids: put a vanilla water wheel in them. It turns, and the river downstream is not turned into normal water.
   - [ ] Fish: wait or fish in calm river water. Freshwater fish appear (none in rapids).
   - [ ] Pour a bucket into a dry hole. It places vanilla water, not river water.
   - [ ] Ice: `/time set` to midwinter (or `/time add` a season), then `/riverice check`. Slow water and the shallows freeze first, rapids stay open. Break the ice: the water under it still flows. Skip to summer and `/riverice check`: it thaws back to flowing water.
4. River blocks are also in the creative inventory (General and Terrain tabs), one per direction.

## Build
Needs the .NET 10 SDK. Set `VINTAGE_STORY` to your game folder (the one with `VintagestoryAPI.dll`), or copy the game DLLs into `lib/` with the same layout (`VintagestoryAPI.dll`, `Mods/`, `Lib/`). Then run:

```
dotnet build -c Release
```

The build writes `bin/RiverCurrents.zip`, ready to install.
