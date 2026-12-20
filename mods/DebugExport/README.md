# Debug Export

A developer tool for this mod series. It exports what Vintage Story actually has loaded, so mod work can be based on real game data instead of source code alone: every block, item, entity type and recipe after all JSON patches and other mods, worldgen climate and terrain, the live state of the block or entity you look at, and the mod list with logs.

Server side only (it also runs in single player). Commands need the `controlserver` privilege.

## Where files go

By default the mod writes to `Debug exports` next to the `GameFiles` folder when the game is installed at `...\GameFiles\Vintagestory\` (for this project: `Desktop\Vintage Story\Debug exports`). Any other install writes to `VintagestoryData\Debug exports`. Set `ExportPath` in `ModConfig/debugexport.json` to choose another folder. `/dbx` prints the folder in chat.

`index.json` in that folder lists the last run of every export.

## Automatic exports

With `AutoExportOnStart` (default on), registries, recipes, the mod list and logs are exported once the world is running. With `ExportLogsOnShutdown` (default on), the mod list and logs are exported again when the world closes, so errors from the whole session are included.

## Commands

| Command | Writes |
|---|---|
| `/dbx registries` | `registries/blocks.jsonl`, `items.jsonl`, `entities.jsonl`, `blocks.csv`, `items.csv`, `shared.jsonl`, `recipes/*.jsonl` (grid, cooking, barrel, alloys, smithing, knapping, clayforming), `summary.json` |
| `/dbx logs` | `logs/mods.json`, `logs/startup-timing.json`, `logs/problems-since-start.txt` (every warning and error after this mod started), `logs/game/*` (copies of the game's log files) |
| `/dbx look` | `inspect/look_<time>.json` and `inspect/latest.json`: the targeted block and fluid (full registry record), light, climate, block entity saved state, fields and behaviors, and for mechanical power parts the whole network (speed, torque, resistance). For an entity: watched attributes, attributes and behaviors |
| `/dbx climate [radius=128] [step=4]` | `world/climate_*.csv`: per column worldgen terrain height, rain height, surface block and fluid, worldgen temperature and rainfall, fertility, forest, shrub, geologic activity, and current temperature and rainfall |
| `/dbx chunks [chunkRadius=0]` | `world/chunks_*/`: `fluids.csv` (every fluid block with position), `heightmaps.csv`, `summary.json` (block and fluid counts) |
| `/dbx region` | `world/region_*.json`: the map region's worldgen maps (landform, climate, ocean, beach, forest, shrub, upheaval, geologic province) and generated structures |
| `/dbx find <code>` | `find/<code>_<time>.json`: full reflection dump of matching blocks and items, wildcards allowed (`/dbx find game:waterwheel-*`) |
| `/dbx all` | registries and logs, plus climate, chunks, region and look when run by a player |

Big JSON values that many variants share (attributes, behavior properties) are written once to `registries/shared.jsonl`; records point to them as `"#<hash>"`.

## Building

Same as the other mods: set `VINTAGE_STORY` to the game folder, or copy `VintagestoryAPI.dll`, `VSSurvivalMod.dll`, `VSEssentials.dll` and `Newtonsoft.Json.dll` into a gitignored `lib/`, then `dotnet build -c Release`. The zip is written to `bin/DebugExport.zip`.
