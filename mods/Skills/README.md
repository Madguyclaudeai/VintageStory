# Skills

> **0.3.0 is the build for game 1.23** (made for 1.23.0-pre.5). For game 1.22.7 use 0.2.1.

Vintage Story 1.23.0-pre.5, needed on both server and client. Finished work earns experience in its own skill plus a little general experience. You spend both on perks. Nothing gets worse for not using a skill, and dying costs nothing.

## In game

- **L** opens the skills window. Perks use the skill's own experience first; general experience covers the rest, in any skill.
- With the Research mod, the skills are a tab in its journal and **L** opens the book there: skills on the left page, perks on the right. `.journaltab skills off` gives the window back. Without Research, or in creative mode, L opens the window as before.
- The first time you make or do something is worth three times as much. Repeating one thing quickly is worth less and less (never below 20%) and recovers within a game day.
- Classes earn 25% more in the skills that suit them. Commoners earn more general experience instead.
- A skill's perks can be unlearned at any time for a full refund.
- The Research skill appears with Research and Discovery or the tech web installed. Sure Strikes appears with Smithing Expansion.

## Settings

`ModConfig/skills.json` on the server:

| Setting | Default | |
|---|---|---|
| `GeneralShare` | `0.2` | General experience, as a share of what the skill earns |
| `FirstTimeBonus` | `2` | Extra for a first time, as a multiple of the normal amount |
| `RepeatFloor` | `0.2` | Least a repeated task is worth |
| `RepeatRecovery` | `1` | Allowances regained per game day |
| `ClassBonus` | `0.25` | Extra in a class's own skills |
| `RefundShare` | `1` | Share returned when unlearning |
| `XpRate` | `1` | Multiplies all experience |

`ModConfig/skills-client.json` turns the messages off (`ShowXpGains`, `ShowPerkReady`).

Commands (need `controlserver`): `/skills show <player>`, `/skills give <player> <skill|general> <amount>`, `/skills reset <player>`.

## Adding to it from another mod

No dependency is needed. Without this mod the files and events do nothing. Every file holds a list and goes in `assets/<modid>/config/skills/`. An entry with `requiresMods` is used only if one of those mods is installed. Reusing a skill's or perk's code replaces it.

**`categories/*.json`** adds a skill:

```json
[{ "code": "magic", "order": 120, "name": "mymod:category-magic" }]
```

**`perks/*.json`** adds perks. `cost` has one entry per rank, and `stats` are added to the player's stats for every rank. `text` gets the value per rank of each stat as `{0}`, `{1}`, shown as a percentage unless `flat` is true.

```json
[{ "code": "steadyfocus", "category": "magic", "order": 10,
   "name": "mymod:perk-steadyfocus", "text": "mymod:perk-steadyfocus-text",
   "cost": [50, 120, 250], "stats": { "magicTolerance": 0.05 },
   "requires": "otherperk", "requiresRank": 1 }]
```

Read the stat with `player.Entity.Stats.GetBlended("magicTolerance")`; it is 1 when nothing changes it. This mod's own stats are listed in `src/PerkEffects.cs`.

**`xp/*.json`** says what earns experience. In each skill the most specific matching pattern wins.

```json
[{ "activity": "craft", "match": ["mymod:wand-*"], "category": "magic", "xp": 10, "free": 6 }]
```

- `free` is how many can be done before they are worth less. `task` makes all matching codes count as one task; `except` lists patterns to skip.
- Activities are listed at the top of `src/Activities.cs`: `break`, `harvest`, `craft`, `smith`, `kill` and so on.
- An activity with a colon is a server event that carries `playerUid`. `codeFrom` names the attributes that make up its code, and `whenAny` the attributes of which one must be true.

**`classes/*.json`** gives a class its skills: `{ "class": "hunter", "categories": ["combat"], "generalShare": 0 }`.

**From code**, on the server:

```csharp
var xp = new TreeAttribute();
xp.SetString("playerUid", player.PlayerUID);
xp.SetString("category", "magic");
xp.SetFloat("amount", 12);
xp.SetString("source", "ritual");   // the task, for the rule that repeating is worth less
api.Event.PushEvent("skills:xp", xp);
```

## Building and testing

Put the game's DLLs in `lib/`, or set `VINTAGE_STORY` to the game folder, then `dotnet build -c Release` writes `bin/Skills.zip`.

`/skills test` runs the self test from the server console, no player needed. Use a throwaway world: it places blocks above spawn. Results are the `[skillstest]` lines in `server-main.log`.
