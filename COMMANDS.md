# Console commands

Typed in the game's console (F5) while connected to a server that runs the mod. The command runs on the server, which replies in the same console with a line starting `[NPCs Alive]`. `help` lists them too.

Requirements:

- The game must run the mod (`BepInEx/plugins/NpcsAlive/`). Without it, the commands are unknown.
- The console must be enabled: add `-console` to Valheim's Steam launch options.
- Not cheat commands, so `devcommands` is not needed.
- If `RequireAdmin = true` in the server's `BepInEx/config/com.oprinandrei.npcsalive.cfg`, only players on the server's admin list may use them (set `ADMIN_STEAM_ID` in `.env`). Default: anyone.

| Command | Description |
| --- | --- |
| `na_spawn [n]` | Spawns `n` woodcutter NPCs, each holding a stone axe. They fell a tree, cut its logs, pick up the wood and carry it to the anchor point, then start again (default 1, at most `MaxSpawnPerCommand`, default 50) around your position. Your zone becomes an anchor, which the server keeps loaded and simulates even when no player is near. NPCs appear once the anchor area has loaded on the server, after a few seconds. |
| `na_stats` | One line of server statistics; see below. The server also logs it every `StatsLogIntervalSeconds` (default 60) as `[stats]`. |
| `na_anchors` | Lists every anchor and your distance to it. |
| `na_clear` | Deletes all NPCs, loaded or not, and all anchors. Wood and logs they left stay. |
| `na_watch` | Debug camera: follows an NPC, wherever it is. Left and right arrow switch NPC (the top left shows which, of how many), up and down arrow zoom. `na_watch` again stops. Meanwhile your game loads the area around the NPC instead of around you, and your character is frozen in place; it is released once the ground under it has loaded again. Runs on your game; the server only sends the NPC list, once a second. |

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
| `trees` | Trees and logs loaded on the server, the NPCs' possible targets |
| `hits` | Axe hits by NPCs since the server started |
| `felled` | Standing trees NPCs cut down (each leaves a log) |
| `logsCut` | Logs NPCs cut up (each leaves wood or smaller logs) |
| `items` | Loose items of the `PickupItems` kinds loaded on the server, including the stockpiles |
| `picked` | Items NPCs picked up since the server started |
| `carried` | Items the loaded NPCs carry right now |
| `delivered` | Items NPCs dropped at their stockpile since the server started |
| `stuck` | Walks to a tree or item that timed out; that target is skipped for `TargetRetrySeconds` |
| `deaths` | NPCs that died since the server started; the log has a `died` line and the hits before it |
| `impactsIgnored` | Hits from falling trees or rolling logs ignored because `IgnoreImpactDamage` is on |
| `pathFails` | Steps where pathfinding found no path and the NPC walked straight |
| `notServerOwned` | Loaded NPCs owned by a player instead of the server; should be 0 |

## Log

Server log lines from the mod:

```
docker compose exec valheim grep -E "\[npc|\[anchor|\[stats|\[cmd|Exception" /opt/valheim/bepinex/BepInEx/LogOutput.log
```

`[cmd]` is a command received, `[anchor]` an anchor added or loaded, `[npc ...]` an NPC spawned, loaded, choosing a tree, felling it, cutting a log, picking up or delivering wood, or stuck, and a `owner changed` warning means a player took over an NPC.
