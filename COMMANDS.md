# Console commands

Typed in the game's console (F5) while connected to a server that runs the mod. The command runs on the server, which replies in the same console with a line starting `[NPCs Alive]`. `help` lists them too.

Requirements:

- The game must run the mod (`BepInEx/plugins/NpcsAlive/`). Without it, the commands are unknown.
- The console must be enabled: add `-console` to Valheim's Steam launch options.
- Not cheat commands, so `devcommands` is not needed.
- If `RequireAdmin = true` in the server's `BepInEx/config/com.oprinandrei.npcsalive.cfg`, only players on the server's admin list may use them (set `ADMIN_STEAM_ID` in `.env`). Default: anyone.

| Command | Description |
| --- | --- |
| `na_spawn [n]` | Spawns `n` test NPCs (default 1, at most `MaxSpawnPerCommand`, default 50) around your position. Your zone becomes an anchor, which the server keeps loaded and simulates even when no player is near. NPCs appear once the anchor area has loaded on the server, after a few seconds. |
| `na_stats` | One line of server statistics; see below. The server also logs it every `StatsLogIntervalSeconds` (default 60) as `[stats]`. |
| `na_anchors` | Lists every anchor and your distance to it. |
| `na_clear` | Deletes all test NPCs, loaded or not, and all anchors. Items they dropped stay. |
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
| `drops` | Items dropped by NPCs since the server started |
| `stuck` | Walks that timed out and were replaced by a new target |
| `pathFails` | Steps where pathfinding found no path and the NPC walked straight |
| `notServerOwned` | Loaded NPCs owned by a player instead of the server; should be 0 |

## Log

Server log lines from the mod:

```
docker compose exec valheim grep -E "\[npc|\[anchor|\[stats|\[cmd|Exception" /opt/valheim/bepinex/BepInEx/LogOutput.log
```

`[cmd]` is a command received, `[anchor]` an anchor added or loaded, `[npc ...]` an NPC spawned, loaded or dropping an item, and a `owner changed` warning means a player took over an NPC.
