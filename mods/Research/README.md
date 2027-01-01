# Research and Discovery

> **0.13.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.11.2.

Vintage Story 1.23.0-pre.5, needed on both server and client. Players learn how the world works by trying things. A journal fills in with what each player has found out, and the game's handbook sits inside it as a wiki: a page for every item and block, readable from the start.

## In game

- **H** opens the journal. In creative and spectator mode it still opens the vanilla handbook. This is not the vanilla lore journal, which stays on J. A small journal in the corner of the screen shows that key; a red exclamation point on it means that something new was written in since you last opened it. With the mouse free you can also click it.
- **One window**: the list stays on the left and the page of the entry you picked opens on the right, with a yellow frame around its name in the list. The up and down arrow keys go through the list one by one. Things that look alike to a player, such as grown and placed leaves or the stages of a crop, are one entry; an item and a block with the same name are told apart.
- **A block's page fits what the block is for**: a crop starts with when it is ripe and what it gives then, a berry bush with picking, soil with digging, rock with mining. Tools that work no better than the hand are left out.
- **An open book**: the journal and the library are drawn as a book with two pages, the list on the left and the entry on the right. A narrow screen gets a narrower left page. `src/Book.cs` has the measures, the drawing and `Ink`, which turns the light text the game writes into dark ink on paper. The full wiki stays in the game's own window.
- **Few tabs**: What's new and Bookmarks on top, if there is anything in them, then the same as in the wiki: Guides, Flora, Fauna, Geology, Food, Gear, Building and machines, Materials, Ruins and story, and All blocks. Only the open one shows its categories, and a category appears once there is something in it. The journal opens on What's new when there is something new. The search always goes through everything.
- **How to** has pages for the basic crafts, step by step with the keys to press, like the game's own tutorial.
- **Things you have held and things you haven't**: the page of something you have held has what you can do with it before how to make it, the page of something you have never held the other way around. Both can always be read in full, and held things are green in the lists.
- **Tools**: a block's page shows every kind of tool that breaks it, as pictures on a coloured ground: green for the right tool, yellow for one that works but is slower or loses the drops. The hand is shown as a fist. A tool the player has never held is grey; clicking a tool opens its page, which says how to get one. Below that, apart from it, stands what you can collect, and with which tool: whether you get the block itself, and what else it gives. A berry bush breaks easily by hand, but only gives plant debris; its berries and cuttings are taken with a right-click. It is worked out from the loaded game data.
- **Inventory (E)**: the inventory is a tab of the journal, with bags, crafting grid and, beside them, what you can make from your hotbar, bags and crafting grid, and from the storage of a Crafting Bench while you are at one. It follows every change. "Ready to make" says how many; "Almost there" lists what is one ingredient or tool short, says which, and only has things you have discovered: you have held everything they take at some time. Each line says where it is made. Covers the crafting grid, knapping, clay forming, smithing and barrels, not meals or smelting in a fire. The rule for what counts as discovered is `KnownRecipes.IsDiscovered`. It is still the game's own inventory window with its own slots, only laid out differently (`src/InventoryPage.cs`), so dragging, splitting, shift-clicking and other mods work as before. Next to an open chest it moves to the left, and on small screens it leaves out the list. `.journaltab inventory off` gives the inventory back its own window.
- **Character (C)**: the character window is a tab too. The bags stay on the left page; what is worn, nutrition, stats and surroundings are on the right, together with the tabs that other mods add to that window. C again closes it, E turns to the inventory. It is the game's own window with another layout. `.journaltab character off` gives it back its own window. On very small screens the game's own window is used by itself.
- **Map (M)**: the world map is a tab across both pages, as large as it is set in the game (`.map worldmapsize`) or as the screen has room for. It is the game's own map (`src/MapPage.cs`), so moving, zooming, waypoints and the layers of other mods work as before. The switches for the layers are on the lower edge of the cover. M again closes it. The small map in the corner is not touched. `.journaltab map off` gives the map back its own window.
- **From tab to tab**: a click on a tab turns the page. A key pressed while the bags are open puts its page over them, and they are there again when it is closed.
- **Lore (J)**: the game's journal of tales is a tab as well, tales left and the picked one right (`src/LoreTab.cs`).
- **Pop out**: the button in the title bar of Inventory, Character, Map, Lore and the tabs of other mods takes that menu out of the book into its own window, so that several can be open at once. Its key and its tab open that window from then on, until "Back to the book" in the window's title bar. It is the window that the menu has without this mod. Character lies across from the bags, so when the inventory is popped out the character has its own window too. `.journaltab <tab> on|off` does the same.
- **Bookmarks**: the ribbon in the upper right corner of every page of the journal and the full wiki marks it. Marked pages are listed under Bookmarks, and marked things come first in the list beside the bags. Saved per player and world.
- **New** entries stand at the top of the journal's lists and are marked. A mark goes away when you open that entry, and the others stay. The button "Mark all as read" clears them all at once. The number behind What's new says how many are left.
- **The journal is the wiki, as far as you have uncovered it.** There is one set of pages (`Wiki.Improve`); `src/Uncovered.cs` holds the rules on what uncovers what, and `src/JournalPage.cs` takes the rest off a page.
  - Holding, breaking or taking a close look at something opens its page. All kinds of a thing share it, such as Logs or Leaves, and only the kinds you found are on it. Each section fills in when you do what it is about: how a log burns once one has burned, what a block drops once you broke one, a recipe once you have held what it takes. What you learn with one kind counts for all.
  - A section that is still missing keeps its heading, in grey, with a line on how to uncover it. The page of something never held says how to get it, from the recipe down to the ore, with the missing things in grey.
  - Pages on how things work open with the things they are about. General ones, such as health or the weather, and the game's guides are there from the start. Tables show the lines you have uncovered. A creature or trader has a page once you looked at one up close with Shift+H or hunted it, and what it leaves shows once you hunted it. Story pages open with the maps, letters and books they are about.
- **Full wiki tab** (beside the journal, during development): the game's handbook, reworked to stand still. A recipe shows each category of ingredient once, with a letter; everything that fits is listed lower on the same page. Up to four options share a split slot instead, like the stick or bone handle of an axe. Pages are made from the loaded game data, so items from other mods have them too. What your journal knows about a thing stands at the end of its page. H over an item without a journal page opens its handbook page.
- **One page per thing**: the hammers of every metal share a page, and so do woods, stones and colours. A table shows the numbers in which the versions differ, and the rest of the page is about the one that is framed. Links, H and a search for "iron hammer" open the page with that version framed; clicking another one switches to it. Recipes for all versions are shown together where they have the same layout. What works differently, such as an ingot of each metal or a kind of vegetable, keeps a page of its own.
- **Versions**: a page that covers several versions lists the lowest tier first. Metals of the same tier always stand in the same order: bismuth, tin and black bronze, then iron, meteoric iron and steel.
- **Parts of a page**: the page of a thing has up to three parts, each under a bar. First the block or item itself: tools, what breaking it gives, where it is found, how it burns. Then crafting: how it is made and what is made with it. Last its other kinds, guides and notes.
- **Categories**: Guides, Flora, Fauna, Geology, Food, Gear, Building and machines, Materials, and Ruins and story. A click on one shows the two to five categories inside it. All blocks lists every block, whatever else it is in, and the search goes through everything. Other mods' items are sorted by what the game knows about them.
- **Parts are on the page of the whole**: Flora has one page for trees, with logs, leaves, saplings, seeds and sticks on it, and one per crop or bush, with its seeds and fruit. What a plant gives to eat is listed under Food, Ingredients as well. Fauna has one page per kind of animal, with the hide, fat and bones it gives. The parts keep their own pages, one click away, and a search and All blocks still have them. In a journal a part is listed until the player has found what it is from.
  - **How it works**, inside the group of its subject: about 70 pages on mechanics, processes and the land that the game's own guides leave out or keep short, and tables made from the loaded game: where ores, plants and trees are, creatures, fish and bait, food, light, weapons, tools, classes, crops, fuels, melting points, alloys, barrel recipes, the keys as they are set and the settings of this world. Each kind of trader has a page with what they buy and sell.
  - **Creatures**, under Animals: health, damage, where it lives and what it gives, for every creature that has a placing item.
  - **Story (spoilers)**, under Ruins and story: the places of the story, what happened to the world, the people of the village and the text of every lore writing. Each page opens with a warning, and the search shows only their titles.
  - The pages of ores, plants and trees say where they are found, and clothes that belong together have a page as a set.
  - Item pages link to the pages and guides on how to use the item, and to the creatures that give or eat it.
- **Shift+H** takes a close look at the item under the mouse, the block in view or the item in hand: it notes what you see in the journal and opens the page of that thing.
- **Knapping** works as in the base game, with its recipe menu and highlighted pieces. A finished shape is noted in the journal.
- **Heat** is noted as a range. Something that didn't change at 930 °C is written down as "about 900 °C, it didn't change", with its glow. Melting it closes the range. Readings are rounded outward, so a note is never wrong.
- Also noted: what blocks drop, what was crafted from what, food, fuel, smelting, alloy mixes, pit kilns and charcoal pits. Everyone within 12 blocks of a fire learns from it.

- **Test bench** (first version of the lab): five planks, two loose stones and a fired crucible (stones either side of the crucible, planks below like a table). It holds fuel and two samples. Everyone within 12 blocks learns along.
  - *Heat test:* pick a gentle, steady or fierce fire and call the moment the sample melts. A sharp call gives a range of about 30 degrees, each degree late adds two, and repeating narrows it. Uses one sample and one fuel. The fire gets no hotter than its fuel.
  - *Mixing test:* choose the share of tin, pour a bar, and see how it takes a blow and a bend. Neither clue is enough alone. Mark a mix you have poured as the answer; if it is right, the journal gets the real range. Uses one fuel and a piece of each metal per bar.

- **Library desk** (first version of the library): five planks, a feather and a fired bowl. Set it in an enclosed room with a bookshelf or scroll rack. Sitting down writes everything in your journal into the library, then opens it as a wiki: tabs by kind, search, and pages that link to topics, related things, alloys, test bars and open questions, with who wrote it. It holds only what its readers found out, and locks no recipe.
  - Reading a page teaches what is on it. The owner (whoever set the desk down) and everyone in a group with them learn all of it by being within 12 blocks.
  - A broken desk keeps its library. What a player forgets on death can be read again.
- **First ideas:** picking something up gives the same observations as Shift+H, and breaking a block hints at the tool that suits it.

## Settings

World setting **Knowledge lost on death** (`researchDeathLoss`): `off` (default), `some` or `all`.

`ModConfig/research.json` on the server:

| Setting | Default | |
|---|---|---|
| `ReplaceHandbook` | `true` | Journal instead of handbook in survival |
| `HandbookInJournal` | `true` | The full wiki has a tab beside the journal while the mod is in development. `false` hides it, leaving only what players found out, as planned for 1.0 |
| `JournalSymbol` | `"bottomright"` | Where the journal's symbol is: `bottomright`, `bottomleft`, `topright`, `topleft` or `off` |
| `ShowSorting` | `"auto"` | For testing with other mods. Every page ends with how it got its category: its tags, what decided, and what each way of sorting says. The command `.wikisorting` writes the same for all pages to `Logs/wiki-sorting.csv`. `auto` shows it to players who have the Debug Export mod installed themselves, `on` to everyone, `off` to nobody |
| `ObserveRange` | `12` | Blocks from a fire, forge or kiln within which players learn |
| `HeatStep` | `50` | Heat readings are rounded outward to this many degrees |
| `LibraryNeedsRoom` | `true` | The library desk needs an enclosed room with bookshelves |
| `LibraryShelves` | `1` | How many shelves that room needs |
| `SomeLossChance` | `0.25` | Chance to forget each fact when the death setting is `some` |

Commands (needs `controlserver`): `/research count|learn|forget <player>`.

## Adding to it from another mod

No dependency is needed. Without this mod the files and the event below do nothing.

A **fact** is a subject (`item:game:flint`, `block:game:...`, `process:charcoalpit`), a property and a value or a low and high bound.

- **A tab in the journal for a window of your mod**, without needing this mod, not even to build yours. Put it in the game's cache in `StartClientSide`:

  ```csharp
  var tabs = ObjectCacheUtil.GetOrCreate(capi, "journaltabs", () => new Dictionary<string, Dictionary<string, object>>());
  tabs["mymod"] = new()
  {
      ["name"] = Lang.Get("mymod:window-title"),   // or a Func<string>
      ["hotkey"] = "mymodwindow",                  // optional: this key then opens the tab, and closes it again
      ["compose"] = (Action<GuiComposer, ElementBounds, ElementBounds>)((gui, left, right) => { /* add elements; left and right are the two pages */ }),
      ["composed"] = (Action<GuiComposer>)(gui => { /* optional: set values, scrollbars and so on */ }),
      ["closed"] = (Action)(() => { }),            // optional
      ["visible"] = (Func<bool>)(() => true)       // optional
  };
  ```

  The button "Pop out" runs what your key did before, and "Back to the book" is drawn on your window's title bar. Your window is found by its `ToggleKeyCombinationCode` being the `hotkey`; if it has another one, or if there is no key, add `["window"] = (Func<GuiDialog>)(() => myWindow)`. Leave the title bar's right half free.

  Once the world is there, `redraw`, `open` and `close` are in the same dictionary, each an `Action`; without this mod they are not. Light text is written in dark ink by itself. Keep your own window: it opens with your key when this mod isn't there, in creative mode, when the player gave it back its window with `.journaltab mymod off`, and when `compose` throws something. Code: `src/ModTabs.cs`.
- **Pages** go in `assets/<modid>/config/research/pages/*.json`. A section unlocks when any `when` pattern (`subject|property`, `*` allowed) and every `all` pattern matches a known fact. Its `hint` shows in blue until then. With the same key for both, as on our own pages, the text shows from the moment the page opens, so it tells every step. `text`, `hint` and `title` are lang keys. `swaps` gives a section another text when a mod changes what it is about: `block` (which must exist), `unlessSetting` (a world setting that must be off), `text` and `links`. `links` ties the page to handbook pages: page code to the lang key of its title.
- **Observations** (what Shift+H notices) go in `assets/<modid>/config/research/observations/*.json`.
- **Tests for the bench** go in `assets/<modid>/config/research/tests/*.json`. A `mix` entry adds another two-metal alloy: `alloy`, `part` (the metal whose share is chosen), `partName`, `restName`, `cost`, `maxShare`, and `strike` and `bend`, the points where one clue gives way to the next (0 is the lowest right share, 1 the highest). The right shares come from the game's alloy recipe. The `heat` entry holds the fire speeds, burn time and how exact a perfect call is.
- **Library** tabs and questions go in `assets/<modid>/config/research/library/categories.json` and `questions.json`. A question shows on every thing with one of the `when` properties until one of the `unless` properties is known, or `range` has both ends.
- **Wiki pages** go in `assets/<modid>/config/wiki/en/*.txt`, translations in a folder named after the language with the same page codes. A file holds any number of pages:

```
== quern | Quern
things: game:quern-*, game:flour-*
Text. **Bold**, and a link to [another page](barrel) or [a guide of the game](gamemechanicinfo-panning).
# Heading
- list line
```

  The pages of everything matching `things` link here. A line `tab: wikistory` below the title lists the page in the story tab, with a spoiler warning. `config/wiki/guides.json` does the same for handbook guides: `{ "page code": [ "game:thing-*" ] }`. In a journal the page opens once the player has found one of the `things`, or anything in a line `opens: game:stick, game:drygrass`; with no `things`, or with `opens:` left empty, it is there from the start.
  With `inside: yes` below `things`, the text stands on the page of that thing itself and isn't listed as a page of its own. Links to its page code lead there.

  **Numbers** in the pages of your mod should come from what is loaded, not from the text. Put a name in braces, and what it stands for is filled in when the page is opened:
  - `{mymod:reach}` is what your mod has set on the server, in the world's settings, which the game sends to every player:
    ```csharp
    // in StartServerSide
    api.Event.SaveGameLoaded += () => api.World.Config.GetOrAddTreeAttribute("wikinumbers").SetDouble("mymod:reach", config.Reach);
    ```
  - `{mymod:gadget-* speed}` is the attribute `speed` of the things that fit: "copper 2, iron 4", or one number if all have the same. `{mymod:gadget-* share%}` turns 0.5 into 50%.

  A name that nothing answers to shows as "?". The planning tool "Build blueprint" writes such a file from a plan, with `{?12}` for each number that still needs a name. `/wikitest` lists the ones that are missing. `mods/Magic` is a full example: `assets/magic/config/wiki/en/magic.txt` and `src/WikiNumbers.cs`.
- **Parts of something bigger** go in `wholes` in the same `pages.json`: `{ "things": [ "mymod:palm-*" ], "parts": [ "mymod:coconut" ] }`. `pages` in place of `things` names pages that aren't about a thing, such as `"trees"`, and `"creatures"` stands for every creature that leaves the part.
- **Things the handbook leaves out** but players meet go in `include` in the same `pages.json`: `"include": [ "mymod:forestmoss-*" ]`. Name one of each kind. The rest of the kind shares its page if a rule in `pages` says so.
- **Where a thing is listed** can be said with a tag in its own file, without needing this mod: `"tags": [ "wiki-flora" ]`. `wiki-flora`, `wiki-fauna`, `wiki-geology`, `wiki-food`, `wiki-gear`, `wiki-construction` and `wiki-materials` name the tab, and the mod works out the category in it. The older `wiki-engineering` and `wiki-processing` still work: the first means gear or construction, the second construction or materials. To name the category as well: `wiki-plants`, `wiki-farming`, `wiki-animals`, `wiki-tools`, `wiki-combat`, `wiki-clothing`, `wiki-mechanics`, `wiki-building`, `wiki-furniture`, `wiki-ground`, `wiki-ores`, `wiki-machines`, `wiki-metal`, `wiki-liquids`, `wiki-ingredients`, `wiki-meals`, `wiki-drink`, `wiki-ruins`. A thing without a tag goes by `categories` in `pages.json`, then by a code like one of the game's (`mymod:ingot-*`), then by its class, its creative tab and its material.
- **Shared pages and categories** go in `assets/<modid>/config/wiki/pages.json`. Without it, versions that differ only in material, colour or direction share a page, and so does anything the item's own `handbook.groupBy` puts together:
  ```json
  {
    "pages": [ { "things": [ "mymod:gadget-*" ], "by": [ "type" ], "name": "gadget" } ],
    "categories": { "machines": [ "mymod:gadget-*" ] }
  }
  ```
  `by` names the variant groups that make for a page of their own; without it everything goes on one page. `name` is optional and gives the title through the language key `research:page-<name>`, where `{0}` is the words the names share.
- **Facts from code**, on the server:

```csharp
var fact = new TreeAttribute();
fact.SetString("playerUid", player.PlayerUID);
fact.SetString("subject", "process:sawmill");
fact.SetString("property", "ran");
fact.SetString("value", "...");              // or SetDouble("low", ...) / SetDouble("high", ...)
api.Event.PushEvent("research:learn", fact);
```

- **Hearing what was learned:** whenever a player learns something, the server pushes the event `research:learned` with `playerUid`, `subject`, `property`, `isNew`, `narrowed` (a known range got tighter) and `read` (learned from a library rather than found out). Both are `false` when only the value changed, which can happen without end for random drops, so don't reward that. A fact forgotten on death counts as new when it is learned again.
- **Sharper heat readings:** set the player stat `researchPrecision`. 1 is normal, 2 halves `HeatStep`.

See `assets/research/config/research/` for working examples.

## Building and testing

Put the game's DLLs in `lib/` (see the references in `Research.csproj`), then `dotnet build -c Release` writes `bin/Research.zip`.

`/research test` runs the self test from the server console, no player needed. Use a throwaway world: it places blocks above spawn. Results are the `[researchtest]` lines in `server-main.log`. `tests/` is a separate mod (`dotnet build tests/ResearchTests.csproj` after building this one) with `/wikitest [folder]`: it builds and lays out a handbook page for each kind of item with stand-ins for the client, and draws some to PNG.

The journal window, key presses and on-screen hints need a look in the client.
