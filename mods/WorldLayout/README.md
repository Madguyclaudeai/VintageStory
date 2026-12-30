# World Layout

> **0.5.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.4.1.

New worlds become a planet: a north pole, one equator and a south pole, continents that drifted apart from one
supercontinent, and climate that follows latitude, wind, mountains and distance from the sea. Needs Overhaul Core 0.5 or newer. Only worlds made
with the mod are changed; older worlds keep the game's own maps.

## What a planet has

- Continents made by drift. One supercontinent cracks along rifts, and the pieces move apart, turn and sometimes collide, so
  facing coasts look like they once fitted together. Usually 5 to 9 continents, with a polar one at each pole and at least
  one each of great, broken, island and archipelago; subcontinents and many islands besides. They don't touch unless they
  collided and became one, and a wide stretch of sea is kept open between them: at the default size less than 1% of a
  world's coast has another continent within 12,000 blocks.
- Five ways to drift: straight apart, a spiral, a north and south split, apart and then colliding again, and a fan. A world
  picks one of the first four by its seed unless the world settings name one. In a spiral one continent stays in
  the middle. Worlds made with 0.1, 0.2 or 0.3 keep their old layout.
- Shelves, deep sea, ridges and trenches, and island chains: volcanic, offshore and icy.
- Mountain ranges on the coasts that lead the way and where pieces collided, and old ranges that may go on across an ocean. The game's mountain landforms appear there, hills around them, marshes
  only in wet lowlands. The game's island and lake landforms are not used.
- Rain belts, prevailing winds and rain shadows. Seasons grow with latitude and with distance from the sea, and are reversed
  in the south.
- Ice domes over the polar land that break off in cliffs, floes and pack ice, and an ice wall along both poles. Nobody can
  build in or break the last 80 blocks before the edge outside creative mode.

## World settings (when creating a world, under World Generation)

| Setting | Default | |
|---|---|---|
| Planet layout | on | Off: the game's own world |
| Planet size | 800,000 x 400,000 | Down to 100,000 x 50,000, or the game's own width and length |
| Land | 35% | 25 to 50%, poles included |
| Continental drift | surprise me | Straight apart, spiral, north and south split, apart then colliding again, or fan |
| Start on | mainland | Great or broken continent, island continent, archipelago or any |
| Choose the start on a map | on | The first player sees the planet and can click a place to start |

With Planet layout on, the game's own climate distribution, landcover, landcover scale, polar-equator distance and world edge
settings do nothing, and world width and length only count with a custom planet size. The game can't hide settings, so
`assets/game/lang/worldconfig-en.json` says so in their names. That file is the only one the main menu reads before a world
has been opened, so all setting names belong there.

## Commands

- `/planet map`, `/planet here`, `/planet continents`: from Overhaul Core.
- `/planet start`: open the map again. `/planet start x z` moves the start there. The story locations move along, so do it
  before anyone has built.
- `/planet story`: where the story locations are.
- `/planet tour [chunks] [x] [z]`: makes land at one place of each kind, compares it with the plan in the server log and
  draws it to `PlanetMaps` in the data folder. This is the test that needs no player.

`tools/preview` draws planets and checks the rules without the game: `dotnet run -- <folder> <seed>...`, with `LAND`, `SIZE`,
`DRIFT=<0 to 1>` (0 the supercontinent, 1 the finished planet; without it the layout of 0.1), `PATTERN=<name>`,
`CHECK=<worlds>`, `GAPS=<worlds>` or `TIGHT=<worlds>` (how much coast has a neighbour close by) set in the environment.

## Other mods

Not compatible with Continental World or I Want Realistic Worlds, which replace the same maps. If another mod already sets
the latitude, World Layout leaves that to it.
