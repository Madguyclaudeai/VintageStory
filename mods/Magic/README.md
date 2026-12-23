# Magic

Leylines of glowing crystal run through the world. Each carries one kind of energy: fire, water, earth, air, frost, life, light or shadow. Where lines of different energies cross, a **nexus** grows its own landmark and landscape. Works on its own; needs only the base game.

## What's in it (0.1.0)
- **Leylines:** crystal veins thousands of blocks long, mostly underground, about a fifth of their length at the surface. No tool breaks them. Glowing plants grow above them.
- **Nexuses:** 28 landscapes, one for each pair of energies, plus the rare **overloaded nexus** where all eight meet. Minor (2 lines), major (3) and great (4) ones differ in size and power. Colours follow the climate.
- **Ley pendulum:** a shard on a string (flax twine, or 4 dry grass). Hold right click: it leans toward the nearest line within 400 blocks, and on a line it shows the way to a nexus.
- **Ley lamps:** 3 shards on a stone. They never burn out.

New land only: existing chunks don't change.

## Settings: `ModConfig/magic.json`
| Setting | Default | |
|---|---|---|
| `NexusSpacing` | 2400 | Blocks between planned nexuses. Keep it for the life of a world |
| `MajorPercent`, `GreatPercent`, `OverloadedPercent` | 38, 16, 4 | The rest are minor |
| `LinePowerPerHour` | 100 | Used by taps in a later version; the pendulum already shows it |
| `ShapeTerrain` | true | Volcano cones, basins and hollows |
| `PlantsAlongLines` | 0.05 | 0 turns them off |

## For other mods
- **Magic as a climate value:** block patches can use `mapCode: "magic"`, or `"magic-fire"`, `"magic-water"` and so on. The denser the magic, the more often the patch grows; far from any line it never does.
- **Landscapes:** add a `config/nexusthemes.json` in your own domain to replace or add a pair of aspects.
- **Code:** `MagicModSystem.Read(pos)` gives the line, nexus, magic (0 to 1) and energy per hour at a place (server side).
- **Skills and Tech Web:** with them installed, magic gets its own skill (with the Far sense perk) and four nodes.
- **Research:** finds are pushed as the event `research:learn` (`leyline:fire` / `sensed`, `nexus:minor` / `sensed` or `touched`).

## Commands (controlserver)
`/ley here`, `/ley near [tier, aspect or landscape]`, `/ley map [radius]`, `/ley tour [count] [what]`, `/ley stats`

## Building and testing
Set `VINTAGE_STORY` to the game folder and run `dotnet build -c Release`; the mod is `bin/Magic.zip`. `tools/make_art.py` draws the textures. `tests/` is a separate server mod: `/magictest run` checks the plan and items, and `/magictest dump <landscape>` with `tools/render_nexus.py` draws a nexus without the game.
