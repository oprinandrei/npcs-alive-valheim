# Console commands

Typed in the game's console (F5) while connected to a server that runs the mod. The command runs on the server, which replies in the same console with a line starting `[NPCs Alive]`. `help` lists them too.

Requirements:

- The game must run the mod (`BepInEx/plugins/NpcsAlive/`). Without it, the commands are unknown.
- The console must be enabled: add `-console` to Valheim's Steam launch options.
- Not cheat commands, so `devcommands` is not needed.
- If `RequireAdmin = true` in the server's `BepInEx/config/com.oprinandrei.npcsalive.cfg`, only players on the server's admin list may use them (set `ADMIN_STEAM_ID` in `.env`). Default: anyone.

| Command | Description |
| --- | --- |
| `na_spawn [n] [gatherer\|builder\|crafter]` | A negative `n` removes that many NPCs of the role (gatherer if none given), nearest to you first, loaded or not; anchors stay. Example: `na_spawn -10 builder`. `na_spawn [n] builder` spawns builders instead, each holding a hammer (`BuilderToolPrefab`). A builder builds the village plan of its anchor's zone (see `na_village`) piece by piece, each building from floor to walls, roof and furniture. Builders spread over the buildings: each keeps to its building until it is done, then takes the first building in plan order (workbench first) no other builder is on, and helps on a busy one only when every open building has someone. Once a building is finished, builders make its dirt path with a hoe (`LevelSecondsPerPoint` per 2 m step), and after the workbench, the paved road to the gate, which costs the hoe's stone per step, fetched from the chests; without stone they make paths first (`BuildRoads`). Once every first building stands, builders replace some houses (`UpgradeShare`, half by default; `UpgradesAtOnce` at a time; `UpgradeHouses`) with bigger ones: a two-storey house (beds upstairs, stairs inside) or an L-shaped house (a two-storey main part with a one-storey kitchen wing behind it). They first take the old house down, furniture and roof first, keeping what the new house reuses at the same spot; the full recipe of each piece comes back to the builder for the new house, and a chest's contents drop for the gatherers to pick up. Which houses are replaced is saved on the workbench. For each piece it takes the vanilla recipe from the stockpile chests, fetching for several pieces at once up to `CarryCapacity`, walks to the spot, hammers for `BuildSecondsPerPiece` and the piece appears. When the chests lack the next piece's materials it waits near the stockpile. A piece that breaks within 2 s for lack of support is skipped. Before building anything new, a builder repairs the most damaged piece in the village below `RepairBelowHealth` (half health), any piece including players', for free as in vanilla. Pieces that already stand at their spot, built by anyone, count as built; a destroyed one is built again. `FreeBuild` (Debug) skips the cost. Without a role, spawns `n` gatherer NPCs, each with a unique Norwegian name shown above its head (first and family name, or a first name only for about a quarter), (default 1, at most `MaxSpawnPerCommand`, default 50) around your position, each with a stone axe and an antler pickaxe to start with (see [Loot, crafting and gear](#loot-crafting-and-gear)). NPCs look like player characters: the body type follows the name, and hair, beard (`BeardChance`), colours and clothes (`MaleClothes`, `FemaleClothes`, `LegClothes`) are chosen once and kept. They use the vanilla `FallenWarrior` body (`Body`), which has the player's model; players without the mod see its undead skin and glow instead of the human look. Run `na_clear` before changing `Body`: NPCs with the old body are no longer found. Within `WorkRadius` (60 m) of their anchor they pick up loose resources, take stone, flint and branches from the ground, fell trees, cut logs and mine rocks, and carry everything to chests at the anchor point. Dropped items come first: they pick up every dropped resource, food or trophy in the work area (`PickupItems`, `PickupItemTypes`), take them to the chests, and move items lying at the anchor into a chest, before felling, cutting or mining anything new (`PrioritizeDrops`). Otherwise each choice is scored: job weight × how much the stockpile still needs that item (`StockTargets`) × distance; the log shows the score of each choice. Trees, logs and rocks standing on an unbuilt part of the village plan count as fully needed and their weight is multiplied by `Clearing` (Gatherer weights, default 3); the log marks those choices `clearing a building plot`. Stumps on a plot are cut too (only there). Before a building's first piece, a builder levels its ground with a hoe (`LevelGround`, `LevelToolPrefab`, `LevelSecondsPerPoint`): every 2 m patch of the footprint and a metre round it goes to just below the floor, which sits on the mean ground height, so floors need no posts. Vanilla levelling moves the ground at most 1 m, so a hollow deeper than that under a floor still gets posts. Towers and the palisade are not levelled; villages planned before levelling keep their plan. Builders build only on clean ground: a building whose plot still has a tree, log, stump or rock waits; builders build another clear building meanwhile, or help clear. The unbuilt plan's cost is added to the stock targets. Gatherers serve the builders first: materials for the builders' next `DemandPieces` (30) pieces that the chests lack get need `DemandBoost` (2, where fully needed is 1), and while anything is lacking every other resource's need is multiplied by `DemandOthers` (0.2); the log marks those choices `for the builders`. This needs a builder in the village. Once the village's storage house has a chest, its chests are part of the stockpile. An item a gatherer cannot walk right up to, such as one inside a building, it reaches for from up to 5 m. Your zone becomes an anchor, which the server keeps loaded and simulates even when no player is near. NPCs appear once the anchor area has loaded on the server, after a few seconds. |
| `na_stats` | One line of server statistics; see below. The server also logs it every `StatsLogIntervalSeconds` (default 60) as `[stats]`. |
| `na_anchors` | Lists every anchor with its number, your distance to it and how many NPCs live there. |
| `na_anchors add` | Makes the zone you stand in an anchor. Anchors are restored from the NPCs that live there, so one without NPCs is gone after a server restart. |
| `na_anchors remove [number]` | Removes an anchor (the nearest if no number is given), so the server stops simulating it. Refused while NPCs live there: move or remove them first. Buildings and chests stay. |
| `na_move [n] [gatherer\|builder\|crafter]` | Moves the `n` NPCs nearest to you (default all), of one role if given, to where you stand. This zone becomes their anchor and new home; they arrive once it has loaded on the server, with everything they carry and own. Chests and buildings stay at the old place, and an anchor left without NPCs is removed. Example: `na_move 3 gatherer`. |
| `na_clear` | Deletes all NPCs, loaded or not, and all anchors. Chests, items and logs they left stay. |
| `na_village` | The village plan for the zone you stand in: its seed, buildings with their positions and piece counts (a first house is a rectangle or, sometimes, a round hut; a plot with a later replacement also lists `house n rebuilt`, sized for both), the population it is planned for and its palisade radius, the plan fingerprint (the same after a restart), and buildings the planner found no room for, and how many pieces of each building stand (`Built n/m`, failed and damaged pieces), and how many steps of paved road and paths are made. The plan is sized for the NPCs whose anchor is in this zone: `max(HousesPerVillage, population / NpcsPerHouse)` houses, another storage room every `NpcsPerStorage` and another kitchen every `NpcsPerKitchen` villagers, towers and a palisade, a paved road from the workbench to the gate and a dirt path from each building's door to it. When more NPCs join, the plan grows within 10 s: new buildings are appended and the ones planned before stay where they are. If the houses no longer fit, the palisade moves out in 8 m steps (with more towers), which moves the defences. The largest population is saved on the workbench, so the plan never shrinks. The village centre is the zone's anchor point. |
| `na_village preview upgraded` | Debug: as `preview village`, with the replacement houses instead of the houses they replace. |
| `na_village preview village` | Debug: levels the plots and places the whole planned village for your zone at once, for free: the workbench (which also stores the village's seed), storage rooms, kitchens and houses for the current population (see `na_village`), `TowersPerVillage` towers and a palisade with a gate at `VillageRadius` (wider if needed). Roads are not previewed. Each building faces the centre and goes on the flattest free plot of its ring above water. The server log lists each building's style and, after 10 and 30 seconds, how many pieces still stand. |
| `na_village preview [count]` | Debug, for the builder milestone: generates `count` random houses (1–10, default 4), in turn a first house, a round hut, a two-storey house and an L-shaped house, and places them all at once, for free, in a row starting 8 m east of you, 4–16 m apart. Houses differ in size (2–6 by 2 or 4 modules of 2 m), roof (steep 45° planks, low 26° planks, turf, or a single-slope shed), walls (planks or round logs), door position, furniture, a fenced yard and torches. Floors sit on the highest ground, with poles down to lower ground. The server log gives each house's style and, after 10 and 30 seconds, how many pieces still stand and which broke (`[village]`). |
| `na_village preview stairs` | Debug: four stairs in a row going east, turned 0°, 90°, 180° and 270°, each with a wall to its north standing for the house and 1 to 4 torches to tell them apart. Used to find which turn climbs up to a door. |
| `na_village preview clear` | Removes every preview piece, loaded or not. |
| `na_watch` | Debug camera: follows an NPC, wherever it is. Left and right arrow, or left and right mouse click, switch to the previous and next NPC (the top left shows its name, and which of how many). Your character takes no input meanwhile, so clicks do not attack. Move the mouse to look around the NPC; the mouse wheel, or up and down arrow, zooms in and out (2 to 60 m). `na_watch` again stops. Meanwhile your game loads the area around the NPC instead of around you, and your character is frozen in place; it is released once the ground under it has loaded again. Runs on your game; the server only sends the NPC list, once a second. |

## Loot, crafting and gear

Gatherers, and builders while they gather, use the game's loot and crafting. Settings are in the `Loot and crafting` section of the config.

- **Treasure chests** (`LootChests`): they empty chests the world generated within `WorkRadius`, scored with the weight `Loot`. They never open a chest a player built. Each chest is emptied once: anything put in it afterwards stays.
- **Dropped equipment** (`LootEquipment`): picked up with its quality, wear and maker. An NPC uses it at once if it beats what it has, else stores it in the stockpile.
- **Stockpile gear**: an NPC takes better tools and armour from the stockpile chests, including any a player put there. Items it replaces go back to the stockpile.
- **Crafting** (`CraftGear`): with empty hands, every `GearCheckSeconds`, an NPC looks for something better it can make or upgrade: first axe and pickaxe, then chest, legs, helmet and cape (`GearSlots`). Recipes, ingredients, quality upgrades, station and station level are the game's own. It fetches the ingredients from the stockpile chests, walks to a station within `VillageRadius` of the anchor and works there for `CraftSeconds`. The station needs a roof and, where the game asks for it, a fire, but not the 70% shelter players need. Tools may use any stock; armour only what the builders' next pieces do not need.
- **Crafter** (`na_spawn 1 crafter`): makes tools, then clothes, for everyone in its village, and puts them in the stockpile, where their owners find them. In a village with a crafter, other NPCs only upgrade what they have. Once everyone is equipped, it keeps the items of `CrafterStock` (default 60 wooden arrows and 5 torches) in the stockpile. Without a usable workbench it first builds the one in the village plan. In between it gathers, and gatherers bring the ingredients it is short of first.
- NPCs start with the free `AxePrefab` and `PickaxePrefab`, so they can work before they craft. Better tools reach trees and rocks of a higher tool tier. Their tools do not wear out.
- **Armour** now reduces the damage NPCs take, as for players.
- **Death** (`DropOnDeath`): an NPC drops what it carries and the gear it got itself, but not its starter tools and clothes.

## `na_stats` fields

| Field | Meaning |
| --- | --- |
| `npcs` | NPCs currently loaded and running on the server |
| `saved` | NPCs in the world save, loaded or not |
| `anchors` | Anchor zones |
| `npcUpdateMs med / p99` | Time per frame spent in NPC logic: median and 99th percentile since the last stats line |
| `frameMs med / p99` | Whole server frame time; about 33 ms is the server's normal 30 fps |
| `frames` | Frames measured since the last stats line |
| `heapMB`, `rssMB` | Managed heap and whole-process memory |
| `instances` | Game objects the server has created |
| `trees`, `logs`, `rocks`, `pickables` | Standing trees, fallen logs, rocks that drop a `MineDrops` item, and `PickablePrefabs` on the ground, loaded on the server: the gatherers' possible targets |
| `items` | Dropped items NPCs fetch (`PickupItems` or of a `PickupItemTypes` type) loaded on the server, including those at the stockpiles |
| `chests` | `ChestPrefab` chests loaded on the server, anywhere |
| `hits` | Axe and pickaxe hits by NPCs since the server started |
| `felled` | Standing trees NPCs cut down (each leaves a log) |
| `logsCut` | Logs NPCs cut up (each leaves wood or smaller logs) |
| `mined` | Rocks or rock parts NPCs broke |
| `taken` | Ground pickables (stone, flint, branches) NPCs took |
| `picked` | Loose items NPCs picked up since the server started |
| `carried` | Items the loaded NPCs carry right now |
| `delivered` | Items NPCs brought to their stockpile since the server started |
| `inChests` | Of those, items that went into a chest; the rest went on the ground because no chest had room |
| `chestsPlaced` | Chests the server placed at anchors (`AutoPlaceChest`, at most `MaxChests` per anchor) |
| `lootChests` | Treasure chests with loot still in them, loaded on the server |
| `looted` | Treasure chests NPCs emptied since the server started |
| `gearTaken` | Better tools and armour NPCs took from the stockpile chests for themselves |
| `crafted`, `upgraded` | Things NPCs crafted (one per time a recipe was used), and quality upgrades they made |
| `madeForVillage` | Items crafters made for others or for the stock |
| `jobs` | What the loaded NPCs are doing right now, as `Job:count`; builder jobs start with B (`BBuild`, `BFetch`, `BWaitForMaterials`, `BIdle`), crafter jobs with C (`CGear` while crafting, `CBench` while building its workbench) |
| `stuck` | Walks to a target that timed out; that target is skipped for `TargetRetrySeconds` |
| `builders`, `crafters` | Loaded builder and crafter NPCs |
| `piecesBuilt` | Pieces builders placed since the server started |
| `piecesFailed` | Placed pieces that broke within 2 s for lack of support; skipped afterwards |
| `levelled` | 2 m patches of ground builders levelled since the server started |
| `piecesRemoved` | Pieces builders took down to replace a house |
| `roads` | 2 m steps of path or paved road builders made since the server started |
| `repairs` | Pieces builders repaired since the server started |
| `materialsWaiting` | Builder decisions spent waiting because the chests lacked the next piece's materials |
| `deaths` | NPCs that died since the server started; the log has a `died` line and the hits before it |
| `impactsIgnored` | Hits from falling trees or rolling logs ignored because `IgnoreImpactDamage` is on |
| `pathFails` | Steps where pathfinding found no path and the NPC walked straight |
| `notServerOwned` | Loaded NPCs owned by a player instead of the server; should be 0 |

## Log

Server log lines from the mod:

```
docker compose exec valheim grep -E "\[npc|\[anchor|\[stockpile|\[stats|\[cmd|Exception" /opt/valheim/bepinex/BepInEx/LogOutput.log
```

`[cmd]` is a command received, `[anchor]` an anchor added or loaded, `[stockpile]` a chest placed, `[npc <id> <name>]` an NPC spawned or loaded, a choice with its score (and the other options' scores when `LogChoiceDetails` is on), a felled tree, cut log or mined rock, an item picked up or taken, a delivery, or a stuck walk, `[npc <id> <name> builder]` a piece started, materials fetched or waited for, or the village finished, `[village]` a village plan, and a `owner changed` warning means a player took over an NPC.
