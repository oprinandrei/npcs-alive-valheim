using BepInEx.Configuration;

namespace NpcsAlive
{
    /// <summary>Settings in BepInEx/config/com.oprinandrei.npcsalive.cfg. Only the server's values matter.</summary>
    internal static class Config
    {
        public static ConfigEntry<string> BodyPrefab;
        public static ConfigEntry<string> ToolPrefab;
        public static ConfigEntry<float> TreeSearchRadius;
        public static ConfigEntry<float> ChopRange;
        public static ConfigEntry<float> ChopIntervalSeconds;
        public static ConfigEntry<float> TargetRetrySeconds;
        public static ConfigEntry<bool> IgnoreImpactDamage;
        public static ConfigEntry<string> PickupItems;
        public static ConfigEntry<float> PickupSearchRadius;
        public static ConfigEntry<float> PickupRange;
        public static ConfigEntry<int> CarryCapacity;
        public static ConfigEntry<float> StockpileRadius;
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
            ToolPrefab = f.Bind("Woodcutter", "ToolPrefab", "AxeStone", "Item prefab put in each NPC's hands; its damage and tool tier are used for chopping.");
            TreeSearchRadius = f.Bind("Woodcutter", "TreeSearchRadius", 60f, "How far from itself an NPC looks for a tree or log, in metres.");
            ChopRange = f.Bind("Woodcutter", "ChopRange", 2.5f, "Distance from the tree's centre at which the NPC stops and chops, in metres.");
            ChopIntervalSeconds = f.Bind("Woodcutter", "ChopIntervalSeconds", 1.5f, "Seconds between hits.");
            TargetRetrySeconds = f.Bind("Woodcutter", "TargetRetrySeconds", 120f, "How long a tree the NPC could not reach is skipped, in seconds.");
            IgnoreImpactDamage = f.Bind("Woodcutter", "IgnoreImpactDamage", true,
                "NPCs take no damage from falling trees (hit type Tree) or rolling logs (Impact), which otherwise kill the NPC that cut them.");
            PickupItems = f.Bind("Carrying", "PickupItems", "Wood,FineWood,RoundLog", "Comma-separated item prefabs NPCs pick up and carry to the stockpile.");
            PickupSearchRadius = f.Bind("Carrying", "PickupSearchRadius", 20f,
                "How far from itself an NPC looks for items to pick up and for logs to finish before felling a new tree, in metres.");
            PickupRange = f.Bind("Carrying", "PickupRange", 1.5f, "Distance at which the NPC picks an item up, in metres.");
            CarryCapacity = f.Bind("Carrying", "CarryCapacity", 50, "Items an NPC carries before it walks to the stockpile.");
            StockpileRadius = f.Bind("Carrying", "StockpileRadius", 5f,
                "Radius around the anchor point where NPCs drop their wood; items inside it are not picked up again.");
            WanderRadius = f.Bind("Test NPC", "WanderRadius", 10f, "How far from home the NPC walks when there is no tree, in metres.");
            DecisionIntervalMin = f.Bind("Test NPC", "DecisionIntervalMin", 1f, "Shortest time between decisions, in seconds.");
            DecisionIntervalMax = f.Bind("Test NPC", "DecisionIntervalMax", 2f, "Longest time between decisions, in seconds.");
            MoveTimeoutSeconds = f.Bind("Test NPC", "MoveTimeoutSeconds", 20f, "A walk taking longer counts as stuck; the NPC picks another target.");
            LogActions = f.Bind("Logging", "LogActions", true, "Log NPC actions: targets, felled trees, cut logs, stuck walks.");
            StatsLogIntervalSeconds = f.Bind("Logging", "StatsLogIntervalSeconds", 60f, "How often the server logs NPC timing and memory.");
            MaxSpawnPerCommand = f.Bind("Commands", "MaxSpawnPerCommand", 50, "Upper limit for na_spawn.");
            RequireAdmin = f.Bind("Commands", "RequireAdmin", false,
                "Only players on the server's admin list may use na_ commands. Off by default because the test server only listens on this computer.");
        }
    }
}
