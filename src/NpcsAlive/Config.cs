using BepInEx.Configuration;

namespace NpcsAlive
{
    /// <summary>Settings in BepInEx/config/com.oprinandrei.npcsalive.cfg. Only the server's values matter.</summary>
    internal static class Config
    {
        public static ConfigEntry<string> BodyPrefab;
        public static ConfigEntry<string> DropPrefab;
        public static ConfigEntry<float> DropIntervalSeconds;
        public static ConfigEntry<float> WanderRadius;
        public static ConfigEntry<float> DecisionIntervalMin;
        public static ConfigEntry<float> DecisionIntervalMax;
        public static ConfigEntry<float> MoveTimeoutSeconds;
        public static ConfigEntry<float> StatsLogIntervalSeconds;
        public static ConfigEntry<bool> LogActions;
        public static ConfigEntry<int> MaxSpawnPerCommand;
        public static ConfigEntry<bool> RequireAdmin;

        public static void Bind(ConfigFile f)
        {
            BodyPrefab = f.Bind("Test NPC", "BodyPrefab", "Skeleton", "Vanilla creature prefab used as the NPC body.");
            DropPrefab = f.Bind("Test NPC", "DropPrefab", "Wood", "Item prefab the NPC drops.");
            DropIntervalSeconds = f.Bind("Test NPC", "DropIntervalSeconds", 60f, "Real-time seconds between drops.");
            WanderRadius = f.Bind("Test NPC", "WanderRadius", 10f, "How far from home the NPC walks, in metres.");
            DecisionIntervalMin = f.Bind("Test NPC", "DecisionIntervalMin", 1f, "Shortest time between decisions, in seconds.");
            DecisionIntervalMax = f.Bind("Test NPC", "DecisionIntervalMax", 2f, "Longest time between decisions, in seconds.");
            MoveTimeoutSeconds = f.Bind("Test NPC", "MoveTimeoutSeconds", 20f, "A walk taking longer counts as stuck; the NPC picks a new target.");
            LogActions = f.Bind("Logging", "LogActions", true, "Log one line per drop.");
            StatsLogIntervalSeconds = f.Bind("Logging", "StatsLogIntervalSeconds", 60f, "How often the server logs NPC timing and memory.");
            MaxSpawnPerCommand = f.Bind("Commands", "MaxSpawnPerCommand", 50, "Upper limit for na_spawn.");
            RequireAdmin = f.Bind("Commands", "RequireAdmin", false,
                "Only players on the server's admin list may use na_ commands. Off by default because the test server only listens on this computer.");
        }
    }
}
