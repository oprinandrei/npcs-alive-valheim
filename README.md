# NPCs Alive (Valheim)

Valheim mod built on [BepInEx](https://thunderstore.io/c/valheim/p/denikson/BepInExPack_Valheim/) and [Jötunn](https://valheim-modding.github.io/Jotunn/). Builds the same way on Windows and Linux.

## Setup

1. Install the [.NET SDK](https://dotnet.microsoft.com/download) 8 or newer.
2. Install Valheim, then BepInExPack Valheim and Jötunn (manually or with a mod manager).
3. If Valheim is not in the default Steam library, or BepInEx lives in a mod manager profile, copy `Environment.props.example` to `Environment.props` and set the paths. That file is per machine and ignored by git.

## Build

```
dotnet build              # Debug: builds and copies the mod to the game and the test server
dotnet build -c Release   # Release: creates artifacts/NpcsAlive-<version>.zip for Thunderstore
```

The game copy goes to `BepInEx/plugins/NpcsAlive`. Start the game and look for `NPCs Alive <version> loaded` in `BepInEx/LogOutput.log`.

On native Linux, Valheim must be started through BepInEx's `start_game_bepinex.sh`; see the BepInExPack page.

### Build in Docker

Needs only Docker: no .NET SDK, and no Valheim or BepInEx on this computer. It compiles against the files the test server downloaded, so start the server once first (see below).

```
docker compose run --rm build              # Debug
docker compose run --rm build -c Release   # Release
```

Debug builds go to the test server and to `artifacts/plugins/NpcsAlive`. To copy them straight into the game instead, set `GAME_PLUGINS` in `.env` (see `.env.example`).

The server's assemblies differ slightly from the game's, and a few are missing. If code that uses client-only features does not compile here, build it with the local `dotnet build`.

## Test server

A local dedicated server with BepInEx, Jötunn and the mod, in Docker. Needs Docker Desktop (Windows, using Linux containers) or Docker Engine with the Compose plugin (Linux).

```
dotnet build
docker compose up -d
docker compose logs -f
```

The first start downloads the server and generates a world, so it takes several minutes. Then start your modded game and choose Join IP: `127.0.0.1:2456`, no password (set `SERVER_PASS` in `.env` to add one).

In game, the mod adds console commands (F5) to spawn test NPCs and read server statistics: see [COMMANDS.md](COMMANDS.md).

After changing code, close the game if it is running, then rebuild and restart only the server process:

```
dotnet build
docker compose exec valheim supervisorctl restart valheim-server
```

| Task | How |
| --- | --- |
| Stop, keeping the world | `docker compose down` |
| Start over (also deletes the server download) | `docker compose down -v` |
| Update Valheim and BepInEx | `docker compose restart` |
| Read the BepInEx log | `docker compose exec valheim cat /opt/valheim/bepinex/BepInEx/LogOutput.log` |
| Add another mod | Put its DLL in `server/plugins/` and restart the server |
| Use `spawn`, `fly` and other cheats as admin | Set `ADMIN_STEAM_ID`, then put `ServerDevcommands.dll` from [Server Devcommands](https://thunderstore.io/c/valheim/p/JereKuusela/Server_devcommands/) (tested to load: 1.120.0) in `server/plugins/` and restart the server. The admin's own game needs the same DLL in `BepInEx/plugins/`: Valheim refuses these commands in the player's game, before the server sees them |
| Become admin, change the password, allow LAN players | Copy `.env.example` to `.env`, edit it, then `docker compose up -d` |

## Layout

| Path | Contents |
| --- | --- |
| `src/NpcsAlive/` | Mod source; `Plugin.cs` is the entry point |
| `COMMANDS.md` | Console commands and the statistics they print |
| `package/` | Thunderstore manifest, readme and icon (placeholder) |
| `compose.yaml`, `server/plugins/` | Test server and the plugins it loads |
| `server/build.sh` | Script run by the Docker build |
| `Directory.Build.props` | Shared build settings |

The mod version is set once, in `src/NpcsAlive/NpcsAlive.csproj`. When updating Jötunn, change it there and in `package/manifest.json`.
