# NPCs Alive (Valheim)

Valheim mod built on [BepInEx](https://thunderstore.io/c/valheim/p/denikson/BepInExPack_Valheim/) and [Jötunn](https://valheim-modding.github.io/Jotunn/). Builds the same way on Windows and Linux.

## Setup

1. Install the [.NET SDK](https://dotnet.microsoft.com/download) 8 or newer.
2. Install Valheim, then BepInExPack Valheim and Jötunn (manually or with a mod manager).
3. If Valheim is not in the default Steam library, or BepInEx lives in a mod manager profile, copy `Environment.props.example` to `Environment.props` and set the paths. That file is per machine and ignored by git.

## Build

```
dotnet build              # Debug: builds and copies the mod to BepInEx/plugins/NpcsAlive
dotnet build -c Release   # Release: creates artifacts/NpcsAlive-<version>.zip for Thunderstore
```

Start the game afterwards and look for `NPCs Alive <version> loaded` in `BepInEx/LogOutput.log`.

On native Linux, Valheim must be started through BepInEx's `start_game_bepinex.sh`; see the BepInExPack page.

## Layout

| Path | Contents |
| --- | --- |
| `src/NpcsAlive/` | Mod source; `Plugin.cs` is the entry point |
| `package/` | Thunderstore manifest, readme and icon (placeholder) |
| `Directory.Build.props` | Shared build settings |

The mod version is set once, in `src/NpcsAlive/NpcsAlive.csproj`. When updating Jötunn, change it there and in `package/manifest.json`.
