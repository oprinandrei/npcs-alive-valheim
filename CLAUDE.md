# NPCs Alive (Valheim)

Valheim mod in C# (net48) on BepInEx and Jötunn, with a Docker test server. `README.md` has the full setup, build and server docs; this file is the short version for working on the code. Run all commands from this folder.

## Build, load, check

1. Start the server if `docker compose ps` does not list it: `docker compose up -d`. The first start on a machine downloads the server, and the Docker build needs those files.
2. Build. Valheim must be closed, or its copy of the DLL is locked.
   - In Docker, no SDK or game needed: `docker compose run --rm build`
   - Locally, needs the .NET SDK, Valheim and BepInEx: `dotnet build`
3. Load the build: `docker compose exec valheim supervisorctl restart valheim-server`
4. Check it, about 30 seconds later: `docker compose exec valheim grep -E "NPCs Alive|Game server connected|Exception" /opt/valheim/bepinex/BepInEx/LogOutput.log`

   Expect `NPCs Alive <version> loaded`, then `Game server connected`. The log starts fresh on each server start.

Add `-c Release` to either build command to create `artifacts/NpcsAlive-<version>.zip` for Thunderstore. Release builds are not copied to the server or the game.

There are no automated tests: the check above only shows that the mod loads. In-game behavior has to be checked by joining `127.0.0.1:2456` (no password unless `.env` sets `SERVER_PASS`).

## Things to know

- `docker compose restart` restarts the whole container and also checks for Valheim and BepInEx updates. To load a new build, use the `supervisorctl` command instead.
- `docker compose down` keeps the world. `docker compose down -v` deletes the world and the downloaded server: ask first.
- A Debug build goes to `server/plugins/`, which the server copies in each time it starts, and to a game copy: `dotnet build` finds the game itself, the Docker build uses `GAME_PLUGINS` from `.env` (default `artifacts/plugins`).
- The Docker build compiles against the server's assemblies, which differ slightly from the game's and lack a few, such as `Splatform.Steam.dll`. If code using client-only features fails to compile there, use `dotnet build`.
- Private Valheim members can be used directly, through publicized assemblies that Jötunn generates during the build.
- Unity errors about shaders, video and `AsyncResourceUpload` in the server log also appear in normal, working starts.
- In Git Bash on Windows, prefix `docker compose exec` commands that contain a container path with `MSYS_NO_PATHCONV=1`, or the path gets rewritten.

## Where things are

- `src/NpcsAlive/Plugin.cs`: entry point; applies all `[HarmonyPatch]` classes in the assembly.
- `src/NpcsAlive/Commands.cs`: the `na_` console commands. `COMMANDS.md` documents them and the `na_stats` fields: update it in the same change whenever a command, its arguments, a stats field or a related config setting changes.
- `src/NpcsAlive/NpcsAlive.csproj`: the mod version (set only here), the Jötunn version (keep in sync with `package/manifest.json`), and the deploy and packaging steps.
- `compose.yaml`, `server/build.sh`: test server and Docker build.
- `.env`, `Environment.props`: per-machine settings, ignored by git. Each has a committed `.example` file.
