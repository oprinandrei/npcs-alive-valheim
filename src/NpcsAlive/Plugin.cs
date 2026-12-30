using BepInEx;
using HarmonyLib;

namespace NpcsAlive
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(Jotunn.Main.ModGuid)]
    // Enable once the mod adds synced content, so the server and all clients must run it (needs `using Jotunn.Utils;`).
    // [NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
    internal class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.oprinandrei.npcsalive";
        public const string PluginName = "NPCs Alive";
        public const string PluginVersion = BuildInfo.Version;

        private readonly Harmony _harmony = new Harmony(PluginGuid);

        private void Awake()
        {
            // Applies every [HarmonyPatch] class in this assembly.
            NpcsAlive.Config.Bind(Config);
            _harmony.PatchAll(typeof(Plugin).Assembly);
            gameObject.AddComponent<Npc.NpcManager>();
            gameObject.AddComponent<DebugTools.NpcCamera>();
            Commands.AddConsoleCommands();
            DebugTools.NpcCamera.AddConsoleCommand();
            Jotunn.Logger.LogInfo($"{PluginName} {PluginVersion} loaded");
        }

        private void OnDestroy()
        {
            _harmony.UnpatchSelf();
        }
    }
}
