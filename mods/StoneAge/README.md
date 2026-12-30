# Stone Age Expansion

> **0.3.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.2.0.

More to do before you own a saw. Pitch a hide tent instead of digging a hole, twist cord from grass and bark, dry and smoke meat over a fire, and paddle a canoe. Nothing here needs planks, metal, a barrel or flax, and nothing in the base game is taken away or made harder. Works alone.

## What's in it

| Thing | How you get it | What it does |
|---|---|---|
| Cord | Dry grass, reeds, inner bark, rawhide; sinew from any animal with a hide | Binds everything below. 3 cords make rope |
| Bark | Knife left of a log in the grid | Birch bark or inner bark; the peeled log comes back |
| Birch tar | Heat 4 birch bark | Glue and waterproofing. Resin works too |
| Rawhide | Scrape a raw hide on the ground with a knife | Hides without lime, tannin or barrels |
| Bone awl, bone needle | Knife and bone, with a stick for the awl or flint for the needle | The awl sews tents; the needle and sinew make a sewing kit |
| Bone harpoon | Bone, cord, stick | Thrown a little harder than a flint spear |
| Antler harpoon | Deer antler, cord, stick | As the bone one, a little harder and longer lasting |
| Shell knife, shell shovel | Clam or scallop on a stick, with cord for the shovel | Work like the plainer stone ones, without knapping |
| Antler pick | Deer antler, cord, stick | Digs flint out of rock, gravel, ice and hard clay; rock and ore still need copper |
| Bone fish hooks | Knife, bone or antler, cord | Bait that never rots, for whatever takes a worm |
| Shell lures | Knife, seashell, cord | Bait that never rots, for the big hunters only |
| Brush shelter | Sticks and dry grass, no cord | Roof for one, against a tree or wall 3 blocks high. Falls when the tree does |
| Grass lean-to | Dry grass, sticks, cord | Roof for the first night. Can't be moved |
| Hide tent | 5 hides, sticks, cord, awl | Closed room for a bedroll, 3 x 4 blocks. Packs up |
| Tipi | 16 hides, sticks, cord, awl | Closed room for a bed, a firepit and a rack, 5 x 5 blocks. Packs up |
| Hide yurt | 30 hides, sticks, cord, awl | Closed room 5 x 5 inside with a smoke hole; takes 7 x 7 blocks. Packs up |
| Fur bedroll | 3 pelts, dry grass, cord | Sleeps better than straw, worse than a wooden bed |
| Drying rack | Sticks, cord | Dries or smokes 4 pieces |
| Birch bark or rawhide bucket | Bark or rawhide, glue, cord | 6 litres |
| Birch bark basket | Birch bark, cord | 4 slots |
| Dugout, birch bark and hide canoes | Logs, or bark or hides on a frame | Two seats, faster than a raft |

### Shelters
Stand at the entrance and look the way the shelter should reach. The ground inside has to be level and solid; the foot of a wall may be dug into a bank. Sneak + right-click with an empty hand packs it up. Tents don't wear out. A shelter layout with a `support` cell needs a solid block there and falls down without it.

### Drying rack
Hides dry in 24 hours and meat in 36. Rain stops the drying but ruins nothing. A burning firepit beside the rack, or up to 2 blocks below it, smokes things in 12 hours. Dried meat keeps for 60 days, smoked for 180. Drying is caught up when you come back from a trip.

### Stone tools
Any stone, shell or antler tool crafted together with cord (not grass) and birch tar or resin gets half as much durability again. The same recipe later repairs it by that amount.

## For other mods
- `config/hangingrack/*.json` in any mod adds to the rack: `{ mode: "dry" or "smoke", input: "game:thing-*", output: "mymod:dried-{x}", hours: 24 }`. Entries of the Food and cooking mod win where both treat the same item.
- `cordQuality` in the attributes of `stoneage:cord-*`: 1 grass, 2 reed and bark, 4 sinew and rawhide.
- `ventsSmoke` in `config/shelters/*.json` says whether a fire inside a shelter has a smoke hole.
- Canoes are ordinary `EntityBoat`s, so anything that moves boats moves them.

## Code
- `src/BlockShelter.cs`, `BlockShelterPart.cs`, `ShelterLayout.cs`: tents. The cells and collision boxes come from `config/shelters`, which `tools/gen_shapes.py` writes together with every model.
- `src/BlockEntityDryingRack.cs`, `RackRecipes.cs`: the rack.
- `src/BehaviorHafted.cs`: bound stone tools. `src/EntityBehaviorSinew.cs`: sinew from animals.

## Testing
`/stoneagetest` (console or admin) builds a site in the sky beside the world spawn, checks every part of the mod and writes PASS/FAIL lines to the server log. It moves the calendar on by days, so use a throwaway world. `tools/headless/` has the script for a headless run through Debug Export.

Fish hooks have no code of their own: they are `isFishBait` items with one of the game's `baitTag`s, so they work with River Fishing and stay clear of the fishing pole code that game version 1.23 rewrites.

## Build
Needs the .NET 10 SDK. Set `VINTAGE_STORY` to the game folder, or copy the game DLLs into `lib/`, then `dotnet build -c Release`. The zip is written to `bin/StoneAge.zip`.
