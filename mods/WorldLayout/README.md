# World Layout

New worlds become a planet: a north pole, one equator and a south pole, eight continents with oceans between them, and
climate that follows latitude, wind, mountains and distance from the sea. Needs Overhaul Core 0.5 or newer. Only worlds made
with the mod are changed; older worlds keep the game's own maps.

## What a planet has

- Eight continents: a polar one at each pole, at least one each of great, broken, island and archipelago, and two more of any
  of those types. A few subcontinents and many islands besides. Continents never touch. Most are separated by wide ocean; one or two straits per world are narrow enough to see across or nearly so. Every
  world has one great ocean and a lesser one; the continents lie around them in looser groups.
- Shelves, deep sea, ridges and trenches, and island chains: volcanic, offshore and icy.
- Mountain ranges and rifts along the edges of plates. The game's mountain landforms appear there, hills around them, marshes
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
| Start on | mainland | Great or broken continent, island continent, archipelago or any |
| Choose the start on a map | on | The first player sees the planet and can click a place to start |

## Commands

- `/planet map`, `/planet here`, `/planet continents`: from Overhaul Core.
- `/planet start`: open the map again. `/planet start x z` moves the start there. The story locations move along, so do it
  before anyone has built.
- `/planet story`: where the story locations are.
- `/planet tour [chunks] [x] [z]`: makes land at one place of each kind, compares it with the plan in the server log and
  draws it to `PlanetMaps` in the data folder. This is the test that needs no player.

`tools/preview` draws planets and checks the rules without the game: `dotnet run -- <folder> <seed>...`, with `LAND`, `SIZE`,
`CHECK=<worlds>` or `GAPS=<worlds>` set in the environment.

## Other mods

Not compatible with Continental World or I Want Realistic Worlds, which replace the same maps. If another mod already sets
the latitude, World Layout leaves that to it.
