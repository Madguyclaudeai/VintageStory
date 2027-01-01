# Magic

> **0.8.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.6.1.

Leylines of glowing crystal run through the world. Each carries one kind of energy: fire, water, earth, air, frost, life, light or shadow. Where lines of different energies cross, a **nexus** grows its own landmark and landscape. Works on its own; needs only the base game.

## What's in it (0.6.1)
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
- **Cauldron:** pour in 4 litres of water and add 4 ley shards of one kind, or of two kinds. It brews in two hours over a burning firepit, or on ley energy (60 per hour). Fill the potion into glass vials; a brew gives four.
  - Shards set the effect: fire keeps you warm, dry and safer from fire; water lets you breathe under water; earth softens blows; air makes you faster and lighter; frost slows hunger; life heals; light shows you the dark; shadow hides you from creatures. Two kinds in one potion are each a bit weaker.
  - Glowpetals, 2 of a colour and up to two colours, change it: amber makes it stronger, aqua makes it last twice as long, teal gives six vials, violet shares it with players within 10 blocks, ice lets it work beside another potion.
  - Potions last 15 minutes, also through leaving and coming back. A new one replaces the last. Nothing goes wrong when brewing, and an empty hand takes the ingredients back.
- **Ley shaper:** iron and a refined crystal. F picks what it does.
  - **Bend:** use it on a leyline, then where the line should run, up to 96 blocks away. Costs 2 refined crystals of the line's kind per 16 blocks. The vein moves; the old one turns to spent crystal, which a pickaxe breaks. A line can't be moved close to its own nexus, or through land of players who don't let you build.
  - **New nexus:** pull a line across one of another kind, at least 280 blocks from any other nexus. In land that was already explored, its landscape spreads over two weeks.
  - **Strengthen:** 4 refined crystals make a stretch of line give 15 more energy per hour, up to a full line's 100.
- **Repairing an overloaded nexus:** slay or dominate its guardian, cut 400 overgrown crystals away with the shaper, then give the heart 4 refined crystals of each of the eight kinds. After that it can be tapped, for far more energy than any other nexus.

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
| `BrewHours`, `CauldronPowerPerHour`, `PotionMinutes` | 2, 60, 15 | |
| `LineShaping`, `BendReach` | true, 96 | |
| `OvergrowthToClear`, `CrystalsToMend` | 400, 4 | |
| `ShapeTerrain` | true | Volcano cones, basins and hollows |
| `PlantsAlongLines` | 0.05 | 0 turns them off |

## For other mods
- **Magic as a climate value:** block patches can use `mapCode: "magic"`, or `"magic-fire"`, `"magic-water"` and so on. The denser the magic, the more often the patch grows; far from any line it never does.
- **Landscapes:** add a `config/nexusthemes.json` in your own domain to replace or add a pair of aspects.
- **Code:** `MagicModSystem.Read(pos)` gives the line, nexus, magic (0 to 1) and energy per hour at a place (server side).
- **Skills and Tech Web:** with them installed, magic gets its own skill (with the Far sense perk) and twelve nodes.
- **Research:** finds are pushed as the event `research:learn` (`leyline:fire` / `sensed`, `nexus:minor` / `sensed` or `touched`).

## Wiki pages
With the Research mod, 20 texts about magic stand in its wiki: four pages, and one on the page of each of 16 items. `assets/magic/config/wiki/en/magic.txt` is written by the blueprint "Magic mod (real, 0.7.0)" in the planning tool "Build blueprint", so change the words there and copy the file over. `src/WikiNumbers.cs` gives the numbers in it their real values, from the settings and the code.

## Commands (controlserver)
`/ley here`, `/ley near [tier, aspect or landscape]`, `/ley map [radius]`, `/ley tour [count] [what]`, `/ley stats`, `/ley guardian`

## Building and testing
Set `VINTAGE_STORY` to the game folder and run `dotnet build -c Release`; the mod is `bin/Magic.zip`. `tools/make_art.py` draws the textures, `tools/make_creatures.py [preview.png]` writes the creatures. `tests/` is a separate server mod: `/magictest run` checks the plan and items, `/magictest energy` the taps and devices, `/magictest spells` the spells, `/magictest guardians` the guardians, `/magictest potions` the cauldron and potions, `/magictest shaping` bent lines and new nexuses, `/magictest repair` an overloaded nexus, `/magictest handbook` builds the handbook page of everything in the mod, and `/magictest dump <landscape>` with `tools/render_nexus.py` draws a nexus without the game.
