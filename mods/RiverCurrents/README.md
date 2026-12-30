# River Currents

> **0.9.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.8.3.

River water whose **source blocks carry a current**. The surface visibly moves, swimmers, items and boats drift downstream, and water wheels turn in it. Design and research: `Mods/River currents.md` in the knowledge base vault.

**0.4.x:** a river generator for new worlds, river water in three speed tiers (fresh and salt), river ice that keeps the current (with chunk-load catch-up), and fed rivers that players can dam, gate and lead into canals.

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

## Fed rivers, canals and gates
- **Feed:** a river source stays full only while water reaches it from upstream: from one of the three cells behind it (straight back or the back diagonals), from a full source or a fall above, or from a head (a `rivercurrents:riverspring` block, a lake/pond/sea source of the same liquid, or a waterfall). Ice counts as water (rivers run on under it), and cells in unloaded chunks count as fed.
- **Dams:** only a barrier across the whole channel and its full depth starves the reach below. That reach then drains row by row (capped at `MaxDrainsPerSecond`, default 200). A single block, a gap, or a wall that leaves the bottom layer open is flowed round, over or under. Removing the dam lets the bed refill as moving river water.
- **Canals:** river water spreading into a channel (a floor under it, banks on both sides within `MaxChannelHalfWidth`, default 16) becomes a river source that carries the current on; where water turns out of a river or round a corner it flows away from the water feeding it. Open land with no banks gets plain vanilla spill water.
- **Speed follows the channel:** up to 3 wide rapids, up to 8 calm, wider slow; one tier slower where the water is only 1 deep in a channel at least 3 wide; rapids for 3 blocks below a fall (a weir or a step in a canal). Existing river blocks retune when something next to them changes.
- **Sluice gate** (`sluicegate`, recipe: planks and sticks): placed open, lined up across the current. Right-click closes or opens it and every gate stacked above and below. Closed it is watertight.
- **Flume** (`flume`, recipe: 5 planks make 3): a wooden trough with a floor and walls; water in it is a 1-wide race, so it runs as rapids.
- Config `ModConfig/rivercurrents.json`: `FedRivers`, `WidthTiers`, `MaxChannelHalfWidth`, `MaxDrainsPerSecond`.
- Test tools: `/rivertest build [speed] [length] [width] [fresh|salt]`, `/rivertest dam|undam|gate <row>`, `/rivertest gates open|closed`, `/rivertest canal <row> [length] [width] [step]`, `/rivertest report` (row-by-row map of the water, also written to the server log).

## River generator (new chunks, standard worlds)
- Planned on a 64-block grid from the region maps GenTerra uses (landform height curves, oceanicity, upheaval), so every chunk agrees on where rivers run without generating its neighbours (`Worldgen/TerrainEstimate.cs`, `Worldgen/RiverPlanner.cs`).
- Springs are a sprinkling of high, rainy grid nodes (`WorldgenSpringChance`, default 0.05). Rivers follow the lowest neighbour, with a gentle large-scale drainage slope so they cross plains; they merge, widen with the number of springs upstream (3 to 15 wide), and end in the sea (salt estuary and plume) or a lake.
- Water level only falls downstream: two blocks under the estimated ground, steps of up to 6 blocks per grid cell where the land drops (rapids below), flat across plains.
- Carving runs right after GenTerra: channel, watertight banks one block above the water (a levee where the river crosses a dip), valley sides cut back, river springs at each head. Heightmaps are updated for the later passes.
- Commands (also from the server console, at spawn): `/rivergen near [radius]` (nearest river and a /tp line), `/rivergen probe` (estimate vs real ground), `/rivergen test` (generate around the nearest river and log the carved column), `/rivergen map [radius] [blocksPerPixel]` (PNG of the planned network, written to the game data folder under `RiverCurrents/`).
- Config: `Worldgen` (on), `WorldgenSpringChance`, `WorldgenHeightAdjust` (0; heights are exact since 0.4.4).

## Seasonal rivers (0.6.0)
Rivers follow the year, from the climate alone, so a chunk loaded after months away shows the right season (like river ice):
- **Speed:** one tier faster in spring and while snow melts upstream, one tier slower in late summer. Still shallows stay still.
- **Floods:** where snow melts hard upstream (or in early spring in very wet climates), the river rises a block and a thin sheet of water covers its floodplain. Wide lowland rivers get a flat floodplain at bank height at worldgen, so where floods reach is fixed and visible. A flood washes away crops, skeps, candles, unfired clay, hay, ground storage, nests, saplings, carpets, loose stones and sticks and dropped items (config `FloodFragile`), and puts out fire pits, pit kilns and torches. Solid building blocks are never touched. When it drains, farmland it covered gets nutrients back (`FloodSilt`).
- **Low water:** in late summer, in climates drier than `LowWaterMaxRain`, edge shallows and fords drop to a thin layer and come back afterwards.
- **Washes:** dry channels from Overhaul Core's dry plan are carved as dry beds. Snowmelt channels from cold mountains run while snow melts at their head, early in the year, and end in a permanent lake. Other washes in dry climates flash flood, rarely (`FlashFloodChancePerDay`, outside winter, rainfall under `FlashFloodMaxRain`): a low rumble and distant thunder first, then rapids for about two game hours, then calmer water until they drain a few hours later, leaving silt.
- Flood, low and wash water are placed without waking the water around them, so dams, canals and reservoirs work as before. Water wheels gain and lose speed with the tier.
- Commands (server control, also from the console): `/riverseason info`, `/riverseason year` (the coming year here), `/riverseason set auto|normal|high|slow|flood|low`, `/riverseason check [radius]`, `/riverseason flash [radius|stop]`, `/riverseason stats`, `/riverseason test` (loads the nearest floodplain river and wash, runs every phase and logs the counts).
- Config: `Seasons`, `SeasonFloods`, `SeasonLowWater`, `WorldgenFloodplains`, `WorldgenWashes`, `FloodMelt`, `RunMelt`, `WetSpringRain`, `LowWaterMaxRain`, `FlashFloodChancePerDay`, `FlashFloodMaxRain`, `FloodFragile`, `FloodSilt`.

## Great rivers and slope speed (0.8.0)
- Width follows the river's flow (springs upstream): 2-wide creeks from a single spring, `1 + 2 sqrt(Q) + 50 (Q / GreatRiverDischarge)^2` above that, so the few largest rivers on a continent reach 64 to `MaxRiverWidth` (96).
- Depth grows with width (centre `2 + width / 12`, up to 8) and the bed slopes from one block at the edge, one block deeper every 1.5 blocks in.
- Slope sets speed: the water's drop per block over the two reaches round each node (`RapidsSlope`, `CalmSlope`). Steps and steep reaches stay rapids, gorges (`GorgeDepth` below the ground) are narrower and one level faster, lake mouths one level slower, shallows one slower, marked pools slow.
- Each river column's planned speed, pool mark, width and flow are kept in the chunk's mod data (`rivercurrents:reach`, see `ReachMap`). The runtime speed rules use it: a narrowing to 70% of the planned width raises the speed one level, a widening to 160% lowers it one. Canals, test rivers and rivers from older worlds keep the width rule.
- Commands: `/rivergen survey [radius]` (flow, width and speed spread, the widest river and a mountain stream), `/rivergen agree [radius] [x z]` (checks the runtime speed rules against worldgen round the widest river).

## Changes
- 0.8.3: a creek joining a much bigger river runs straight into the join instead of curving along the big river's bank (the C-shaped loops beside great rivers).
- 0.8.2: river widths and great rivers come from Overhaul Core 0.7 (Edge.Width: 2-32 for ordinary rivers, 40-96 for the one or two great rivers of a large continent; Edge.Great sets their volume). Needs Overhaul Core 0.7.0. `/rivergen continents [landmass] [map]` lists the great rivers per landmass and draws a map.
- 0.8.1: slow and calm water get their own surfaces (tools/gen_surfaces.py, from the game's water); test rivers wait for their chunks and float at y 230; dam, reservoir and canal checks pass again.
- 0.8.0: great rivers up to 96 wide with sloping beds, slope sets speed, gorges, the per-chunk reach map (speed, pools, width, volume), wider floodplains (up to 24), MaxChannelHalfWidth 48.
- 0.7.4: the seasonal update queue holds each chunk column once and works through unchanged columns quickly. In 0.7.3 it re-queued every loaded column each minute and grew faster than it drained, so newly loaded chunks (and the wash-to-lake join) waited many minutes.
- 0.7.3: wash mouths also join lakes across chunk borders: once the chunks load, a dry wash cell next to still lake water at its level takes the lake's water, so no lake water is left standing beside an open bed (0.7.2 only joined within one chunk).
- 0.7.2: a dry wash that runs into a lake no longer leaves the lake's water standing beside the open bed: the wash mouth fills as an inlet of the lake. Faster hashing for packed position keys.
- 0.7.1: oxbows also form over ground up to 4 blocks below the water (banked like a levee); `/rivergen pools` reports the deepest water nearby and `/rivergen stats` counts oxbows planned and why columns were left out.
- 0.7.0: fishing pools at worldgen. Plunge pools 5 deep and a little wider where the water calms below a fall or rapids, pools 4 deep on the outside of sharp bends of rivers at least 5 wide, and now and then an oxbow lake (a crescent of still water, banked) beside a sharp lowland bend. Water 4 or more deep runs slow whatever the width, and keeps that speed through the seasons. Config `WorldgenPools`, `WorldgenOxbowChance` (0.3 of sharp lowland bends). `/rivergen pools` loads the nearest of each and logs them.
- 0.6.1: the new flood and low-water blocks crashed the server at start (BlockWaterflowing needs a particle entry). Chunks are only scanned again when their season changes (or every 2 days), one every 0.4 s.
- 0.6.0: seasonal rivers (above). Needs Overhaul Core 0.1.3 or later (snowmelt channels).
- 0.5.1: the shared plan's options (WorldgenSpringChance, WorldgenHeightAdjust) are set when the world generator starts, before any mod plans: with Terrain Overhaul installed they were ignored. Needs Overhaul Core 0.1.2 (loads on clients too, for multiplayer).
- Building: the project references ../OverhaulCore/bin/Release/OverhaulCore.dll. Build mods/OverhaulCore first (from the Overhaul Core branch until it is merged).
- 0.5.0: the river planner, terrain estimate and exact terrain heights moved to Overhaul Core (mod id overhaulcore, needs 0.1.1 or later), shared with Terrain Overhaul so valleys and rivers come from one plan. Without Terrain Overhaul rivers are the same as 0.4.19.
- 0.4.19: the settle pass also clears full falling water with nothing above it (two such blocks were left after a dam was removed and kept the reach below them rapids). 0.4.18 headless: no more refill loop at the sink; canal, reservoir, spill and drain all pass.
- 0.4.18: no refill next to a test sink (it looped ~44 times a second at the river end), and full falling water with nothing falling into it is cleared (columns left standing where a dam was). 0.4.17 headless: the river below the dam keeps running while the reservoir spills.
- 0.4.17: a running river also refills the cell straight ahead (below a dam spill vanilla sent all the water into the lower layer and the surface never ran on), and only water that is really falling makes the reach below it rapids (a leftover falling block kept two rows rapids after the dam was removed).
- 0.4.16: a running river refills dry shallows beside it (vanilla water only spreads toward a drop when one is in reach, so shallows below a dam stayed dry after the dam spilled or was removed). 0.4.15 headless: reservoir fills to the crest, spills, holds steady and drains cleanly when the dam goes.
- 0.4.15: the overflow layer counts its own spill over the dam crest as the rim (0.4.14 drained the overflow as soon as the spill formed, then the reservoir collapsed). Test aid: `/rivertest trace on|off` logs [rctrace] lines saying why river or reservoir water was lowered or removed.
- 0.4.14: reservoir water never goes into the river's own layer (next to moving river water at the same level), and it drains only through the settle pass, top layer first, once a cell has failed two checks in a row. 0.4.13 turned the river surface into reservoir water, and the whole lot filled and drained in turns before collapsing.
- 0.4.13: a reservoir settle pass fills only air and partial or falling water, never the river itself. Earlier it turned the whole river under a new reservoir into still reservoir water, which then drained away (0.4.11 and 0.4.12 headless: the dammed test river vanished).
- 0.4.12: reservoir water is no longer taken for a waterfall, so the cells beside a reservoir stop turning into river water flowing away from it (0.4.11 headless: two stray layers backed up over the whole river). Console test rivers are built 64 blocks apart, so the second one no longer crosses the first one's canal.
- 0.4.11: water standing on top of a river (not on ground) is only carried straight on, never turned sideways or let out of still water, so the edge of a reservoir no longer grows a stray river layer that spreads down the whole reach and never drains (0.4.10 headless test). The foot of a step feeds only with a river source behind it, one up, flowing that way (two partial cells under a dam were feeding each other). Report marks other water above the surface with ^n.
- 0.4.10: a canal or river carries on below a one-block step (the partial water at the foot of the step now feeds the cell after it). Reservoir cells filled by a settle pass are woken on open edges, so the overflow spreads onto the dam crest and spills (0.4.9: nothing passed the dam). /rivertest works from the server console for headless tests: `origin x y z [dir]` or `originspawn [y]` (floating test rivers, chunks kept loaded), `why row col dy` explains a cell, and report lists every row.
- 0.4.9: water carries on below a one-block step in a canal or river (the foot of a step is partial water under the spill, not falling water, so the current stopped there). Test rivers end in river sinks (riversink, test tool): the river runs out at the end instead of backing up, so a dammed test river shows a real reservoir (0.4.8 filled the whole closed test river to its rim).
- 0.4.8: canals fill their whole length (a diagonal neighbour in the river gave the canal mouth the river's own current, which made it still; diagonal feeders now come last). Reservoirs settle: a settle step every 2.5-3.5 s fills gaps and falling water inside a reservoir a layer at a time and drains top cells that can no longer stand, until nothing changes, so a reservoir ends level and drains cleanly when the dam goes. Reservoir water never stands on lake or sea water, so a dead-end channel off a lake no longer floods it. Config MaxReservoirCells (6000).
- 0.4.7: fords and outlets. Fords (riverford): half-height water over a raised bed where a river can be waded; they hold their level while fed and feed the river below like full water. Worldgen puts a 4-block ford across about 12% of reaches at least 5 wide (config WorldgenFordChance). Test: `/rivertest ford <row>` (rows row to row+2). Outlets: a channel dug out of a lake, pond or reservoir (up to MaxCanalWidth wide) fills with flowing river water running away from it (config LakeOutlets).
- 0.4.6: reservoirs. A dam that stands higher than the water backs the river up: reservoir water (riverpool) fills the basin a layer at a time (one cell per 2.5-3.5 s, at most 100 a second), to one block above the lowest rim, and spills there: over the crest (the river picks up again as rapids at the foot) or round a lower bank. Remove the dam and it drains layer by layer. A dam flush with the water still just cuts the river off. Test: `/rivertest build calm 48 5 fresh 4` (banks 4 high), `/rivertest dam 30 2`, wait, `/rivertest report` (P = reservoir, +n = layers above the river). Config: Reservoirs, MaxReservoirReach (48), ReservoirFillDelayMs, MaxReservoirFillsPerSecond.
- 0.4.5: the placeholder swap now reads the solid layer (the chunk indexer returns the fluid when there is no solid, so 0.4.4 left every river as vanilla water).
- 0.4.4: worldgen rivers no longer vanish: vanilla water stands in for river water until the soil pass is done (that pass read river water as ground and buried it), and river levels use GenTerra's exact column heights instead of the rough estimate (0.4.3 was about 13 blocks low). Canals carry their current all the way down, the deep centre of a calm river no longer hides a rapids layer, and a summer clears the ice frost tally.
- 0.4.3: springs feed the river head (0.4.1 test rivers ran backwards near the spring), sideways refill only into canals up to 7 wide (gates and dams now hold), fall-fed promotion only below a real upstream fall, `/rivertest build ...` replaces bare `/rivertest` (number arguments crashed subcommands), ice day mean uses four samples.
- 0.4.2: sea needs the ocean map too (0.4.1 treated low inland ground as sea and cut rivers short); generator counters and error logging, `/rivergen stats`.
- 0.4.1: pits (basins with no way down) are breached at their lowest rim like real water, so rivers run on instead of stopping in small lakes; traces up to 64 grid cells; terrain estimate corrected 9 blocks down (measured) and water set 5 below it; `/rivergen test` generates the chunks around the nearest river and logs what was carved.
- 0.4.0: river generator for new chunks, `/rivergen` tools.
- 0.3.1: salt-water river tiers (riversaltslow, riversalt, riversaltrapids) for estuaries and mouths, sea fish in them; `/rivertest ... salt`.
- 0.3.0: fed rivers (dams drain the reach below, refills when removed), canals, speed retuning from the channel, rapids below falls, sluice gate, flume, river spring; `/rivertest` puts a spring at the head and has dam, gate, canal and report tools.
- 0.2.0: slow river tier, width and depth tiers in `/rivertest`, river ice with the AFDD model and chunk-load catch-up.
- 0.1.2: freshwater fish now spawn in, and can be caught from, calm river water (vanilla only allowed still water). Rapids still have no fish.
- 0.1.1: calm river water gets `flowSpeed: 1` (water wheels read 0 without it and never turned). Calm drift slowed from 0.0015 to 0.0007 per axis, since ~1.75 blocks/s was measured in game.
- 0.1.0: first test build.

## Install
Drop `RiverCurrents.zip` into `%AppData%\VintagestoryData\Mods`. Needed on both client and server. Game 1.23.0-pre.5.

## Test it (creative world)
1. Make a creative world, or use `/gamemode creative`.
2. Look the way you want the river to flow and run `/rivertest build` (tier from width) or `/rivertest build slow|calm|rapids`. Optional size: `/rivertest build calm 48 7` (length, width). It builds a walled channel in front of you: 2 deep in the middle, with 1-deep shallows one tier slower on each side.
3. Check:
   - [ ] The surface animates in the flow direction and keeps doing so after ~10 seconds.
   - [ ] Swimming or dropping an item, you drift downstream. Rapids push harder.
   - [ ] Take a bucket of water out of the middle. The gap refills and points the same way as its neighbours, not still.
   - [ ] Place and break a block inside the river. The blocks around it keep their current.
   - [ ] Break a bank wall. Water spills out like normal water, and the river blocks stay flowing.
   - [ ] Rapids: put a vanilla water wheel in them. It turns, and the river downstream is not turned into normal water.
   - [ ] Fish: wait or fish in calm river water. Freshwater fish appear (none in rapids).
   - [ ] Pour a bucket into a dry hole. It places vanilla water, not river water.
   - [ ] Fed rivers: `/rivertest build calm 48 5`, then `/rivertest dam 20`: rows below 20 drain. `/rivertest undam 20`: they refill and flow again. `/rivertest gate 30`, `/rivertest gates closed` / `open`: the same with gates. `/rivertest report` after each step.
   - [ ] Canals: `/rivertest canal 10 16 1` fills a 1-wide rapids canal; `/rivertest canal 30 16 3 8` a 3-wide canal with a one-block step: rapids below the step.
   - [ ] Ice: `/time set` to midwinter (or `/time add` a season), then `/riverice check`. Slow water and the shallows freeze first, rapids stay open. Break the ice: the water under it still flows. Skip to summer and `/riverice check`: it thaws back to flowing water.
4. River blocks are also in the creative inventory (General and Terrain tabs), one per direction.

## Build
Needs the .NET 10 SDK. Set `VINTAGE_STORY` to your game folder (the one with `VintagestoryAPI.dll`), or copy the game DLLs into `lib/` with the same layout (`VintagestoryAPI.dll`, `Mods/`, `Lib/`). Then run:

```
dotnet build -c Release
```

The build writes `bin/RiverCurrents.zip`, ready to install.
