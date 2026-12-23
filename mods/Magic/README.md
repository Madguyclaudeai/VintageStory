# Magic

Leylines of glowing crystal run through the world. Each carries one kind of energy: fire, water, earth, air, frost, life, light or shadow. Where lines of different energies cross, a **nexus** grows its own landmark and landscape. Works on its own; needs only the base game.

## What's in it (0.4.0)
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
- **Creatures:** golems of fire and earth, stags of water, life and frost, wisps of air, light and shadow. Each nexus has those of its own energies. They leave you alone; golems hit back. They drop ley shards.
- **Guardians:** major, great and overloaded nexuses each have one, a giant of the nexus's strongest energy. Half are calm, half hostile (always at an overloaded nexus). The pendulum tells which.
  - A calm one puts up with taps drawing about half of the nexus. Draw more and it warns twice, then attacks after a minute and a half. Draw less and it calms down.
  - **Offerings:** give a calm one refined crystal of the nexus's energies. Each raises what it puts up with for good, and your foci fill faster for 20 minutes. After five, one more while sneaking bonds it.
  - **Domination:** bring a hostile one below a quarter of its health, then use 4 to 8 refined shadow crystals on it (by nexus size).
  - Bonded and dominated guardians belong to you and your group, set no limit, and fight drifters and their kind.
  - A slain one drops a **guardian core**, which turns a steel focus into the strongest there is. The nexus then has no limit and no protector. A new guardian comes after 60 days without a tap.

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
| `CreatureAmount` | 1 | 0 turns creatures off |
| `Guardians`, `GuardianHealth`, `GuardianRespawnDays` | true, 1, 60 | |
| `ToleranceMajor`, `ToleranceGreat`, `TolerancePerOffering`, `OfferingsToBond` | 0.55, 0.45, 0.05, 5 | Shares of the nexus's energy |
| `ShapeTerrain` | true | Volcano cones, basins and hollows |
| `PlantsAlongLines` | 0.05 | 0 turns them off |

## For other mods
- **Magic as a climate value:** block patches can use `mapCode: "magic"`, or `"magic-fire"`, `"magic-water"` and so on. The denser the magic, the more often the patch grows; far from any line it never does.
- **Landscapes:** add a `config/nexusthemes.json` in your own domain to replace or add a pair of aspects.
- **Code:** `MagicModSystem.Read(pos)` gives the line, nexus, magic (0 to 1) and energy per hour at a place (server side).
- **Skills and Tech Web:** with them installed, magic gets its own skill (with the Far sense perk) and nine nodes.
- **Research:** finds are pushed as the event `research:learn` (`leyline:fire` / `sensed`, `nexus:minor` / `sensed` or `touched`).

## Commands (controlserver)
`/ley here`, `/ley near [tier, aspect or landscape]`, `/ley map [radius]`, `/ley tour [count] [what]`, `/ley stats`, `/ley guardian`

## Building and testing
Set `VINTAGE_STORY` to the game folder and run `dotnet build -c Release`; the mod is `bin/Magic.zip`. `tools/make_art.py` draws the textures, `tools/make_creatures.py [preview.png]` writes the creatures. `tests/` is a separate server mod: `/magictest run` checks the plan and items, `/magictest energy` the taps and devices, `/magictest spells` the spells, `/magictest guardians` the guardians, and `/magictest dump <landscape>` with `tools/render_nexus.py` draws a nexus without the game.
