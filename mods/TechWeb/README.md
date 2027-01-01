# Tech Web

> **0.5.0 and later are for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.4.0.

Vintage Story 1.23.0-pre.5, needed on both server and client. One web of mundane, magic and temporal knowledge. Nodes open by themselves as a player understands the world, and hybrid nodes open where two branches meet.

Nothing is ever locked. Anyone with the materials can make every device, with an empty web too: metals, temporal gears and refined crystals are what hold things back. Nodes show what a player has worked out so far and add to the understanding that opens the hybrids. They give no bonuses for now.

## In game

**U** opens the web. It has a page for each topic, with its tab at the top: metal, stone and earth, fire and light, food, tools and cloth, wood and machines, water and boats, magic, temporal, and where they meet. The tab shows how many of its techs are open.

A page runs from left to right through the ages of stone, copper, bronze, iron and steel. Each tech hangs on one line at most, and lines never cross. What else it needs stands below its name, such as "+ Leather", until that is open. A green tick marks an open tech, a dashed frame one within reach. Click a tech to see what it takes, leads to and gives; the names in that text lead to their own page. On a small screen a page can be dragged or scrolled.

With Research and Discovery 0.10.0 or later the web is a tab of its journal, across both pages with the node's text on the right one, and **U** opens and closes the book there. `.journaltab techweb off` gives the key back its own window. Without that mod, and in creative mode, the web opens in its own window.

| Branch | Between | Its devices |
|---|---|---|
| Clockwork | mundane + temporal | **Chronometer** (stability, nearest rift, next storm), **winding key** (gives a worn tool half its durability back, four uses per temporal gear), **stability engine** (axle-driven, steadies time for 24 blocks) |
| Artifice | mundane + magic | **Mounted shards** to set into a tool: fire, air, earth, life or light |
| Chronomancy | magic + temporal | **Stillness lamp** (food within 8 blocks spoils half as fast) |
| Convergence | all three | **Worldheart** (steadies time for 64 blocks and preserves food for 24, without power) |

No device needs refuelling except the winding key.

What each device takes:

| Device | Held back by |
|---|---|
| Mainspring | Bronze or better, smithed into nails and strips |
| Chronometer | Mainspring, copper, brass or bronze plates, glass, a temporal gear |
| Winding key | Mainspring, bronze or better plates and rod, a temporal gear |
| Stability engine | Two mainsprings, iron or better plates, a temporal gear, an axle that turns |
| Mounted earth or air shard | A ley shard, smithed nails and strips |
| Mounted fire, life or light shard | A crystal from the ley refiner (4 shards each), bronze or better nails and strips |
| Stillness lamp | Two refined frost crystals, plates, glass, a temporal gear |
| Worldheart | Steel plates, four refined crystals, a stability engine, a stillness lamp, a chronometer |

It works alone with Mundane, Temporal and Clockwork. Artifice, Chronomancy and Convergence appear once the Magic mod is installed. With Research and Discovery, nodes open from what the journal knows (firing a pit kiln, not just holding a pot). Without it, simpler signs are enough. The mundane branch covers the base game from the first knapped stone to steel, and the other overhaul mods add their own techs to it while they are installed. With every mod in the series the web has 115 nodes; alone it has 59.

## Settings

`ModConfig/techweb.json` on the server:

| Setting | Default | |
|---|---|---|
| `NodeStats` | `false` | Open nodes give the small stat bonuses some of them name. Off while bonuses are being decided |

Commands (need `controlserver`): `/techweb nodes`, `/techweb show|reset <player>`, `/techweb open <player> <node|all>`.

## Adding nodes from another mod

No dependency is needed; without this mod the files do nothing. Put arrays of nodes in `assets/<modid>/config/techweb/nodes/*.json`:

| Field | |
|---|---|
| `code` | Unique across all mods |
| `branch` | `mundane`, `magic`, `temporal`, `artifice`, `clockwork`, `chronomancy` or `convergence` |
| `tier` | Place within the branch, from 1. Later than its parents in the same branch. Only decides the order in lists; its place on the page comes from its parents and age |
| `topic` | Page it goes on, for mundane nodes: `metal`, `stone`, `fire`, `food`, `tools`, `machines` or `water`. Without one it joins its first mundane parent. Magic, temporal and hybrid nodes have their own pages |
| `age` | Only for a node that begins one: `copper`, `bronze`, `iron` or `steel`. Whatever rests on it is placed in that age or a later one |
| `icon` | Item or block code |
| `title`, `text` | Lang keys. Default: `<modid>:techweb-<code>` and `<modid>:techweb-<code>-text` |
| `parents` | Nodes that have to be open first. A parent that doesn't exist is ignored |
| `needs` | Understanding per branch, such as `{ "mundane": 8 }`. Lowered if the installed mods can't give that much |
| `points` | Understanding this node adds to its branch, 1 by default |
| `steps` | Things to find out, each `{ text, any: [facts], fallback: [facts] }`. Facts are Research and Discovery's `subject\|property`, `*` allowed. `fallback` also counts when that mod isn't installed |
| `recipes` | Things worth making with this knowledge, `*` allowed. Only shown beside the node; it never stops anyone from making them |
| `stats` | Entity stats, such as `{ "miningSpeedMul": 0.02 }`. Only used while `NodeStats` is on |
| `mods` | The node only exists while these mods are enabled |

Facts come from:
- `handled`, `placed` and `used` for every item and block, such as `item:game:ingot-copper|handled`
- `process:rift|seen`, `process:temporalstorm|seen` and `process:temporalstability|low`
- the `research:learn` event (`playerUid`, `subject`, `property`), which any mod can push on the server

To give a bonus for a node, read the player entity's watched attributes on either side: tree `techweb`, tree `unlocked`, bool `<code>`. When a node opens the server pushes `techweb:unlocked` (`playerUid`, `node`, `branch`).

## Building and testing

Set `VINTAGE_STORY` to the game folder, then `dotnet build -c Release` writes `bin/TechWeb.zip`. `tools/gen_shapes.py` writes the models.

`/techweb test` runs the self test from the server console, no player needed. Use a throwaway world: it places blocks. `/techweb test <dx> <dz>` sets up the devices that far from spawn, for example inside a temporal scar. Results are the `[techwebtest]` lines in `server-main.log`. `tests/magicfixture` is a stand-in for Magic that brings the magic hybrids to life; zip its contents into the test server's `Mods` folder. `tests/tab` is a separate mod (`dotnet build tests/tab` after building this one) with `/webtabtest [folder]`: it lays out the window, and with Research beside it the journal tab at several screen sizes, against a stand-in client and draws them to PNG. How it looks in the game, held items and key presses need a look in the client.
