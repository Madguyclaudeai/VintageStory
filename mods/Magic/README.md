# Magic

Leylines of glowing crystal run through the world. Each carries one kind of energy: fire, water, earth, air, frost, life, light or shadow. Where lines of different energies cross, a **nexus** grows its own landmark and landscape. Works on its own; needs only the base game.

## What's in it (0.3.0)
- **Leylines:** crystal veins thousands of blocks long, mostly underground, about a fifth of their length at the surface. No tool breaks them. Glowing plants grow above them.
- **Nexuses:** 28 landscapes, one for each pair of energies, plus the rare **overloaded nexus** where all eight meet. Minor (2 lines), major (3) and great (4) ones differ in size and power. Colours follow the climate.
- **Ley pendulum:** a shard on a string (flax twine, or 4 dry grass). Hold right click: it leans toward the nearest line within 400 blocks, and on a line it shows the way to a nexus.
- **Ley lamps:** 3 shards on a stone. They never burn out.
- **Energy:** a **ley tap** on bare ley crystal draws a steady flow, best at a nexus. Better metal draws more (copper half, steel all). **Conduits** carry it to devices. Too many devices on one network slow each other down; taps close together share what is there.
- **Ley refiner:** melts 4 shards into one refined crystal, quickest on energy of the shards' own kind.
- **Ley ward:** while it has energy, no drifters, shivers, bowtorn or locusts appear within 24 blocks.
- **Spells you design:** at a **spell table**, pick an effect, a form, and how strong, far and long. Name it and write it on a **focus** (six spells each). F picks a spell, holding the right mouse button casts it.
  - Effects: fire, water, earth, air, frost, life, light, shadow. Using a refined crystal on the table teaches you its effect.
  - Forms: mantle (yourself), bolt, cone (after two effects), burst (after four). Harmful cones and bursts pass over players, traders and animals you raised.
  - A focus fills by itself, faster on a leyline and near a table with energy. Its metal sets how much it holds; spells of its crystal's kind cost a quarter less.
  - Spells never break blocks or start wildfires. Fire lights things made to be lit, water waters farmland.

Devices need no fuel and no visits. They catch up on the time you were away.

New land only: existing chunks don't change.

## Settings: `ModConfig/magic.json`
| Setting | Default | |
|---|---|---|
| `NexusSpacing` | 2400 | Blocks between planned nexuses. Keep it for the life of a world |
| `MajorPercent`, `GreatPercent`, `OverloadedPercent` | 38, 16, 4 | The rest are minor |
| `LinePowerPerHour` | 100 | Energy per hour on the strongest stretch of a line |
| `LossPerConduit` | 0.004 | |
| `RefineEnergy`, `OtherAspectCost` | 200, 2.5 | Energy per refined crystal, and how many times more for another aspect |
| `WardPowerPerHour`, `WardRadius` | 40, 24 | |
| `FocusChargePerHour`, `SpellTablePowerPerHour` | 60, 200 | What a focus gains anywhere, and near a table with energy |
| `ShapeTerrain` | true | Volcano cones, basins and hollows |
| `PlantsAlongLines` | 0.05 | 0 turns them off |

## For other mods
- **Magic as a climate value:** block patches can use `mapCode: "magic"`, or `"magic-fire"`, `"magic-water"` and so on. The denser the magic, the more often the patch grows; far from any line it never does.
- **Landscapes:** add a `config/nexusthemes.json` in your own domain to replace or add a pair of aspects.
- **Code:** `MagicModSystem.Read(pos)` gives the line, nexus, magic (0 to 1) and energy per hour at a place (server side).
- **Skills and Tech Web:** with them installed, magic gets its own skill (with the Far sense perk) and eight nodes.
- **Research:** finds are pushed as the event `research:learn` (`leyline:fire` / `sensed`, `nexus:minor` / `sensed` or `touched`).

## Commands (controlserver)
`/ley here`, `/ley near [tier, aspect or landscape]`, `/ley map [radius]`, `/ley tour [count] [what]`, `/ley stats`

## Building and testing
Set `VINTAGE_STORY` to the game folder and run `dotnet build -c Release`; the mod is `bin/Magic.zip`. `tools/make_art.py` draws the textures. `tests/` is a separate server mod: `/magictest run` checks the plan and items, `/magictest energy` the taps and devices, `/magictest spells` the spells, and `/magictest dump <landscape>` with `tools/render_nexus.py` draws a nexus without the game.
