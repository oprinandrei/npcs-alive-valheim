#!/bin/sh
# Builds the mod inside the `build` container (see compose.yaml). Arguments go to `dotnet build`.
set -eu

managed=/opt/valheim/server/valheim_server_Data/Managed
bepinex=/opt/valheim/bepinex/BepInEx

if [ ! -f "$managed/assembly_valheim.dll" ] || [ ! -f "$bepinex/core/BepInEx.dll" ]; then
    echo "The test server has not been downloaded yet. Run 'docker compose up -d', wait until it has started, then try again." >&2
    exit 1
fi

# Jotunn's build task expects the layout of the game and writes publicized assemblies into it,
# so give it a throwaway copy made of links. The server's own files stay untouched.
game=/tmp/valheim
mkdir -p "$game/valheim_Data/Managed"
ln -s "$managed"/*.dll "$game/valheim_Data/Managed/"

# Passed as options so they win over the host paths in Environment.props.
exec dotnet build /src/NpcsAlive.sln \
    -p:VALHEIM_INSTALL="$game" \
    -p:VALHEIM_MANAGED="$game/valheim_Data/Managed" \
    -p:BEPINEX_PATH="$bepinex" \
    -p:MOD_DEPLOYPATH=/game-plugins \
    "$@"
