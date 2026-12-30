# Debug Export

> **0.5.0 and newer are for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.4.0.

A developer tool for this mod series. It exports what Vintage Story actually has loaded, so mod work can be based on real game data instead of source code alone: every block, item, entity type and recipe after all JSON patches and other mods, worldgen climate and terrain, the live state of the block or entity you look at, and the mod list with logs.

It runs on the server (also in single player); its client side has the testing panel, the chat with Claude and frame timing, and is optional for players joining a server. Commands need the `controlserver` privilege.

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
| `/dbx inspect <pos>` | Same as look, for a position (`=X =Y =Z` absolute, as in the exports; `~ ~-1 ~` relative to you) |
| `/dbx entities [radius=32]` | `inspect/entities_<time>.csv`: nearby entities with ids, nearest first |
| `/dbx record block <pos> [seconds=30] [intervalMs=100]` | `recordings/<name>.csv` + `.summary.json`: every public number of the block entity, its behaviors and its mechanical network (`net.Speed`, `net.TotalAvailableTorque`, `net.NetworkResistance`...) per sample, with min/max/mean |
| `/dbx record entity <selector> [seconds] [intervalMs]` | Same for entities: position, motion, measured speed (`speedHorizontal`, blocks per second), fluid at feet, health; the summary has net displacement and average speed. Selectors: `s` (you), `l` (looked at), `e[type=boat,range=20]`, `e[id=123]` |
| `/dbx record look [seconds] [intervalMs]` | Records whatever you look at |
| `/dbx record stop [name\|all]`, `/dbx record list` | Finish early / list active recordings |
| `/dbx perf` (60 s) or `/dbx perf start [seconds=60] [intervalMs=1000] [spikeMs=100]` | `perf/server_<time>.csv` + `.summary.json` (and `perf/latest.summary.json`): TPS, server tick time mean/p50/p95/p99/max, every tick slower than spikeMs, process CPU, memory, garbage collections, loaded chunks/entities, and a load snapshot. In single player also `perf/client_<time>.csv` + `.summary.json`: every frame time, mean FPS, 1% low FPS, frames over 50/100ms |
| `/dbx perf stop`, `/dbx perf snapshot` | Finish a run early / just the load snapshot: chunks, entities and block entities counted by type |
| `/dbx climate [radius=128] [step=4]` | `world/climate_*.csv`: per column worldgen terrain height, rain height, surface block and fluid, worldgen temperature and rainfall, fertility, forest, shrub, geologic activity, and current temperature and rainfall |
| `/dbx chunks [chunkRadius=0]` | `world/chunks_*/`: `fluids.csv` (every fluid block with position), `heightmaps.csv`, `summary.json` (block and fluid counts) |
| `/dbx region` | `world/region_*.json`: the map region's worldgen maps (landform, climate, ocean, beach, forest, shrub, upheaval, geologic province) and generated structures |
| `/dbx find <code>` | `find/<code>_<time>.json`: full reflection dump of matching blocks and items, wildcards allowed (`/dbx find game:waterwheel-*`) |
| `/dbx all` | registries and logs, plus climate, chunks, region and look when run by a player |

## Chat with Claude (`.claude`)

Type `.claude this river looks wrong` in the game chat (with a dot, not a slash). `.claude` alone says whether Claude is connected. The mod saves the message to `Debug exports/claude/messages/<id>/` and shows the reply in chat.

- `message.json`: your text, position and direction, what you look at, the blocks at your feet, date and climate, held items, open windows, FPS, the last 40 client warnings and errors, and the mod list.
- `screen.jpg`: the frame with HUD and open windows, taken just after the chat box closes, at most 1600 pixels wide.
- `server.json` (single player only): the full state of the block or entity you look at and the block at your feet, as in `/dbx look`, and the last 40 server warnings and errors.

The mod itself sends nothing over the network. The other end is a Claude session on the same PC that follows `tools/claude-chat/LISTEN.md`; it writes replies to `Debug exports/claude/replies/`. Messages sent while nobody listens wait in the folder.

## Testing panel (press O)

A window for getting around and setting up tests without typing. Every button sends an ordinary chat command (so the server's privileges apply, and the same thing can be typed or scripted).

- **Travel**: go to the ground at X Z (loads or generates the land first, so you never fall into the void), exact X Y Z, back to where you were before, up to the surface, world spawn, and jumps of 100 to 20,000 blocks in the direction you look. Saved places per world (kept in `ModConfig/debugexport-panel.json` on your PC).
- **Player and world**: creative, survival, spectator; heal and feed; empty inventory (asks twice); time of day, stop or resume time, skip ahead a month or six; clear sky, heavy rain, normal weather.
- **Debug**: the `/dbx` exports, recordings and the performance monitor.
- **Buttons**: type any command and run it, or save it as a button. It starts with the test commands of our other mods (`/scar tp heart`, `/caves near`, `/planet tour`, `/valley tour`, `/rivertest`); a mod that isn't installed just answers "no such command".

The travel buttons use these commands, which also work on their own:

| Command | Does |
|---|---|
| `/dbx go X Z` | Stand on the ground there. X and Z as the game shows them; `=X =Z` absolute; `~` relative to you |
| `/dbx goto X Y Z` | Exact teleport, like `/tp` |
| `/dbx back` | Undo the last `/dbx` teleport (30 steps) |
| `/dbx forward [blocks=100]` | Land on the ground that far ahead |
| `/dbx up` | Up to the surface above you |
| `/dbx heal` | Full health and food, normal body temperature and temporal stability, fire out |

## Lag spike watcher

Always on (config `SpikeWatchMs`, default 250, 0 turns it off): every server tick slower than that is appended to `perf/spikes.csv` with the time and what was loaded, so lag during normal play is caught without starting a run.

## Command inbox (scripted tests)

With `EnableCommandInbox` (default on), any `.txt` file dropped into `Debug exports/inbox/` while a world is running is run as a script, one file at a time in name order. The file is moved to `inbox/done/`, progress is written live to `outbox/<name>.log.txt`, and every line's result to `outbox/<name>.result.json`.

```
# a comment
/rivertest calm 32 5
wait 2
/dbx record entity e[type=boat,range=30] 20
waitrecordings
/dbx inspect =512000 110 =512000
as console
/time set day
```

Lines are chat commands (the `/` is optional), `wait <seconds>`, `waitrecordings`, `as console` or `as <player>` (default: the first online player), `stop`, and `#` comments. A command with no result after 30 seconds is logged as a timeout. Single player pauses in the Esc menu, and scripts and recordings pause with it.

Big JSON values that many variants share (attributes, behavior properties) are written once to `registries/shared.jsonl`; records point to them as `"#<hash>"`.

## Building

Same as the other mods: set `VINTAGE_STORY` to the game folder, or copy `VintagestoryAPI.dll`, `VSSurvivalMod.dll`, `VSEssentials.dll`, `cairo-sharp.dll`, `OpenTK.Graphics.dll`, `OpenTK.Mathematics.dll`, `SkiaSharp.dll` and `Newtonsoft.Json.dll` into a gitignored `lib/`, then `dotnet build -c Release`. The zip is written to `bin/DebugExport.zip`.
