using BepInEx.Configuration;

namespace NpcsAlive
{
    /// <summary>Settings in BepInEx/config/com.oprinandrei.npcsalive.cfg. Only the server's values matter.</summary>
    internal static class Config
    {
        public static ConfigEntry<string> BodyPrefab;
        public static ConfigEntry<string> MaleClothes;
        public static ConfigEntry<string> FemaleClothes;
        public static ConfigEntry<string> LegClothes;
        public static ConfigEntry<float> BeardChance;
        public static ConfigEntry<float> WanderRadius;
        public static ConfigEntry<float> DecisionIntervalMin;
        public static ConfigEntry<float> DecisionIntervalMax;
        public static ConfigEntry<float> MoveTimeoutSeconds;
        public static ConfigEntry<float> RunDistance;
        public static ConfigEntry<bool> UseDoors;
        public static ConfigEntry<bool> DoChores;
        public static ConfigEntry<float> ChoreCheckSeconds;
        public static ConfigEntry<float> RefuelBelow;
        public static ConfigEntry<bool> SleepAtNight;
        public static ConfigEntry<bool> SitWhenIdle;

        public static ConfigEntry<string> AxePrefab;
        public static ConfigEntry<string> PickaxePrefab;
        public static ConfigEntry<float> WorkRadius;
        public static ConfigEntry<float> ChopRange;
        public static ConfigEntry<float> MineRange;
        public static ConfigEntry<float> HitIntervalSeconds;
        public static ConfigEntry<int> MineHitsPerVisit;
        public static ConfigEntry<float> TargetRetrySeconds;
        public static ConfigEntry<bool> IgnoreImpactDamage;
        public static ConfigEntry<string> PickablePrefabs;
        public static ConfigEntry<string> MineDrops;

        public static ConfigEntry<float> WeightPickup;
        public static ConfigEntry<float> WeightTidy;
        public static ConfigEntry<float> WeightPick;
        public static ConfigEntry<float> WeightChopLog;
        public static ConfigEntry<float> WeightFell;
        public static ConfigEntry<float> WeightMine;
        public static ConfigEntry<float> WeightClearing;
        public static ConfigEntry<int> DemandPieces;
        public static ConfigEntry<float> DemandBoost;
        public static ConfigEntry<float> DemandOthers;
        public static ConfigEntry<float> WeightDeliver;
        public static ConfigEntry<float> DistanceFalloff;
        public static ConfigEntry<bool> PrioritizeDrops;

        public static ConfigEntry<string> PickupItems;
        public static ConfigEntry<string> PickupItemTypes;
        public static ConfigEntry<float> PickupRange;
        public static ConfigEntry<int> CarryCapacity;

        public static ConfigEntry<string> ChestPrefab;
        public static ConfigEntry<bool> AutoPlaceChest;
        public static ConfigEntry<int> MaxChests;
        public static ConfigEntry<bool> AddStorageRooms;
        public static ConfigEntry<bool> CrafterMakesChests;
        public static ConfigEntry<float> StockpileRadius;
        public static ConfigEntry<float> ChestRange;
        public static ConfigEntry<string> StockTargets;
        public static ConfigEntry<int> DefaultStockTarget;

        public static ConfigEntry<bool> LootChests;
        public static ConfigEntry<bool> LootEquipment;
        public static ConfigEntry<bool> CraftGear;
        public static ConfigEntry<string> GearSlots;
        public static ConfigEntry<float> CraftSeconds;
        public static ConfigEntry<float> GearCheckSeconds;
        public static ConfigEntry<bool> DropOnDeath;
        public static ConfigEntry<string> CrafterStock;
        public static ConfigEntry<float> WeightLoot;

        public static ConfigEntry<float> StatsLogIntervalSeconds;
        public static ConfigEntry<bool> LogActions;
        public static ConfigEntry<bool> LogChoiceDetails;
        public static ConfigEntry<bool> DumpPieces;
        public static ConfigEntry<string> BuilderToolPrefab;
        public static ConfigEntry<float> BuildSecondsPerPiece;
        public static ConfigEntry<float> BuildRange;
        public static ConfigEntry<bool> FreeBuild;
        public static ConfigEntry<float> RepairBelowHealth;
        public static ConfigEntry<bool> LevelGround;
        public static ConfigEntry<string> LevelToolPrefab;
        public static ConfigEntry<float> LevelSecondsPerPoint;
        public static ConfigEntry<string> PlanTestAt;
        public static ConfigEntry<float> MaxWorkMultiplier;
        public static ConfigEntry<float> MaxMoveMultiplier;
        public static ConfigEntry<float> VillageRadius;
        public static ConfigEntry<int> HousesPerVillage;
        public static ConfigEntry<int> TowersPerVillage;
        public static ConfigEntry<int> NpcsPerHouse;
        public static ConfigEntry<int> NpcsPerStorage;
        public static ConfigEntry<int> NpcsPerKitchen;
        public static ConfigEntry<bool> BuildRoads;
        public static ConfigEntry<bool> UpgradeHouses;
        public static ConfigEntry<float> UpgradeShare;
        public static ConfigEntry<int> UpgradesAtOnce;
        public static ConfigEntry<bool> BuildPalisade;
        public static ConfigEntry<float> MaxHeightDifference;
        public static ConfigEntry<int> MaxSpawnPerCommand;
        public static ConfigEntry<bool> RequireAdmin;

        public static void Bind(ConfigFile f)
        {
            // Was "BodyPrefab" with default Skeleton; renamed so config files saved with that default get the new one.
            BodyPrefab = f.Bind("NPC", "Body", "FallenWarrior",
                "Vanilla creature prefab used as the NPC body. FallenWarrior has the player's model and is given a human look. Run na_clear before changing it: NPCs with another body are no longer found.");
            MaleClothes = f.Bind("Look", "MaleClothes", "ArmorTunic1,ArmorTunic2,ArmorTunic3,ArmorTunic4,ArmorTunic5,ArmorTunic6,ArmorTunic7,ArmorTunic8,ArmorTunic9,ArmorTunic10",
                "Chest items new male NPCs choose from. An NPC keeps what it chose.");
            FemaleClothes = f.Bind("Look", "FemaleClothes", "ArmorDress1,ArmorDress2,ArmorDress3,ArmorDress4,ArmorDress5,ArmorDress6,ArmorDress7,ArmorDress8,ArmorDress9,ArmorDress10",
                "Chest items new female NPCs choose from.");
            LegClothes = f.Bind("Look", "LegClothes", "ArmorRagsLegs,ArmorLeatherLegs", "Leg items new NPCs choose from.");
            BeardChance = f.Bind("Look", "BeardChance", 0.6f, "Share of new male NPCs with a beard (0-1).");
            WanderRadius = f.Bind("NPC", "WanderRadius", 10f, "How far from home the NPC walks when it has nothing to do, in metres.");
            DecisionIntervalMin = f.Bind("NPC", "DecisionIntervalMin", 1f, "Shortest time between decisions, in seconds.");
            DecisionIntervalMax = f.Bind("NPC", "DecisionIntervalMax", 2f, "Longest time between decisions, in seconds.");
            UseDoors = f.Bind("NPC", "UseDoors", true, "NPCs open a closed door their way goes through, walk through, and close it behind them.");
            DoChores = f.Bind("NPC", "DoChores", true, "Gatherers tend the village's fires (fuel from the chests) and cooking stations (raw food from the chests on, cooked food off).");
            ChoreCheckSeconds = f.Bind("NPC", "ChoreCheckSeconds", 20f, "How often a gatherer with empty hands looks for a chore, in seconds.");
            RefuelBelow = f.Bind("NPC", "RefuelBelow", 0.5f, "A fire gets fuel when it has less than this share of its maximum (0 to 1).");
            SleepAtNight = f.Bind("NPC", "SleepAtNight", true, "At night NPCs take a free bed in the village (one no player owns), walk to it and lie down until morning.");
            SitWhenIdle = f.Bind("NPC", "SitWhenIdle", true, "NPCs with nothing to do for a while sit on a free chair or bench within 20 m.");
            RunDistance = f.Bind("NPC", "RunDistance", 0f, "NPCs walk the last this many metres to a target and run before that; 0 runs all the way (they stop at the target's range either way). A large value makes them walk everywhere.");
            MoveTimeoutSeconds = f.Bind("NPC", "MoveTimeoutSeconds", 20f, "A walk taking longer than this plus one second per metre counts as stuck; the NPC picks another target.");

            AxePrefab = f.Bind("Gatherer", "AxePrefab", "AxeStone", "Axe each gatherer holds for trees and logs; its damage and tool tier are used.");
            PickaxePrefab = f.Bind("Gatherer", "PickaxePrefab", "PickaxeAntler", "Pickaxe each gatherer holds for rocks.");
            WorkRadius = f.Bind("Gatherer", "WorkRadius", 60f, "Gatherers work on targets within this distance of their home anchor, in metres.");
            ChopRange = f.Bind("Gatherer", "ChopRange", 2.5f, "Distance from a tree's centre at which the NPC stops and chops, in metres.");
            MineRange = f.Bind("Gatherer", "MineRange", 1.8f, "Distance from a rock's surface at which the NPC stops and mines, in metres.");
            HitIntervalSeconds = f.Bind("Gatherer", "HitIntervalSeconds", 1.5f, "Seconds between axe or pickaxe hits.");
            MineHitsPerVisit = f.Bind("Gatherer", "MineHitsPerVisit", 8, "Hits on a rock before the NPC chooses again, so it picks up the stone that fell.");
            TargetRetrySeconds = f.Bind("Gatherer", "TargetRetrySeconds", 120f, "How long a target the NPC could not reach is skipped, in seconds.");
            IgnoreImpactDamage = f.Bind("Gatherer", "IgnoreImpactDamage", true,
                "NPCs take no damage from falling trees (hit type Tree) or rolling logs (Impact), which otherwise kill the NPC that cut them.");
            PickablePrefabs = f.Bind("Gatherer", "PickablePrefabs", "Pickable_Stone,Pickable_Flint,Pickable_Branch",
                "Ground pickables gatherers take. Only kinds that do not respawn are taken.");
            MineDrops = f.Bind("Gatherer", "MineDrops", "Stone,Flint", "Rocks are mined only if they drop one of these items.");

            WeightPickup = f.Bind("Gatherer weights", "Pickup", 1f, "How much gatherers like picking up loose items in the work area.");
            WeightTidy = f.Bind("Gatherer weights", "Tidy", 0.6f, "Moving loose items lying at the stockpile into a chest.");
            WeightPick = f.Bind("Gatherer weights", "Pick", 0.8f, "Taking stone, flint and branches from the ground.");
            WeightChopLog = f.Bind("Gatherer weights", "ChopLog", 0.9f, "Cutting a fallen log.");
            WeightFell = f.Bind("Gatherer weights", "Fell", 0.5f, "Felling a standing tree.");
            WeightMine = f.Bind("Gatherer weights", "Mine", 0.4f, "Mining a rock.");
            WeightLoot = f.Bind("Gatherer weights", "Loot", 2f, "Emptying a treasure chest of the world.");
            DemandPieces = f.Bind("Gatherer weights", "DemandPieces", 30,
                "How many of the builders' next pieces count as their demand. Materials for them that the chests lack come first for gatherers.");
            DemandBoost = f.Bind("Gatherer weights", "DemandBoost", 2f,
                "Need of a material the builders' next pieces lack (a fully needed resource is 1).");
            DemandOthers = f.Bind("Gatherer weights", "DemandOthers", 0.2f,
                "While the builders lack something, the need of every other resource is multiplied by this.");
            WeightClearing = f.Bind("Gatherer weights", "Clearing", 3f,
                "Multiplies Fell, ChopLog or Mine for a tree, log or rock standing on a planned, unbuilt part of the village; such targets are scored as if the stockpile needed them fully.");
            WeightDeliver = f.Bind("Gatherer weights", "Deliver", 1f, "Delivering, multiplied by how full the NPC is; always chosen when full.");
            PrioritizeDrops = f.Bind("Gatherer weights", "PrioritizeDrops", true,
                "Before any scoring: pick up every dropped item in the work area, take it to the chests, then move items lying at the stockpile into chests. Only then fell, cut or mine. Off: everything is scored by the weights.");
            DistanceFalloff = f.Bind("Gatherer weights", "DistanceFalloff", 15f, "Distance at which a target's score halves, in metres.");

            PickupItems = f.Bind("Carrying", "PickupItems", "Wood,FineWood,RoundLog,Stone,Flint,Resin",
                "Item prefabs NPCs always pick up and carry to the stockpile, whatever their type.");
            PickupItemTypes = f.Bind("Carrying", "PickupItemTypes", "Material,Consumable,Trophy",
                "Dropped items of these types are picked up too, so any dropped resource is fetched. For equipment, see LootEquipment.");
            PickupRange = f.Bind("Carrying", "PickupRange", 1.5f, "Distance at which the NPC picks an item up, in metres.");
            CarryCapacity = f.Bind("Carrying", "CarryCapacity", 50, "Items an NPC carries before it walks to the stockpile.");

            ChestPrefab = f.Bind("Stockpile", "ChestPrefab", "piece_chest_wood", "Vanilla chest the stockpile uses and places.");
            AutoPlaceChest = f.Bind("Stockpile", "AutoPlaceChest", true, "The server places a chest at the anchor when none there has room, in a village without a crafter. With a crafter, the crafter makes the chest from its recipe.");
            MaxChests = f.Bind("Stockpile", "MaxChests", 8, "Most chests in the stockpile yard around the anchor point (storage rooms not counted). With that many, or no free level spot, the builders get another storage room (AddStorageRooms).");
            CrafterMakesChests = f.Bind("Stockpile", "CrafterMakesChests", true, "When the chests are full, the village's crafter makes another chest from its recipe, at a free spot of the stockpile yard.");
            AddStorageRooms = f.Bind("Stockpile", "AddStorageRooms", true, "When the chests are full and the yard has no spot for another, plan one more storage room for the builders (saved on the workbench).");
            StockpileRadius = f.Bind("Stockpile", "StockpileRadius", 5f, "Radius around the anchor point that counts as the stockpile, in metres.");
            ChestRange = f.Bind("Stockpile", "ChestRange", 2f, "Distance from a chest at which the NPC puts items in, in metres.");
            StockTargets = f.Bind("Stockpile", "StockTargets", "Wood:200,Stone:100,Flint:30",
                "How much of each item a stockpile aims for. The closer to it, the less gatherers want that item.");
            DefaultStockTarget = f.Bind("Stockpile", "DefaultStockTarget", 50, "Target for items not in StockTargets.");

            LootChests = f.Bind("Loot and crafting", "LootChests", true,
                "Gatherers empty treasure chests the world generated in their work area. Never chests a player built.");
            LootEquipment = f.Bind("Loot and crafting", "LootEquipment", true,
                "Gatherers pick up dropped weapons, tools and armour, with their quality and wear. They use what is better than their own and store the rest.");
            CraftGear = f.Bind("Loot and crafting", "CraftGear", true,
                "NPCs craft and upgrade their own gear with the game's recipes: ingredients from the stockpile chests, at a station of the level the recipe needs, within VillageRadius of the anchor.");
            GearSlots = f.Bind("Loot and crafting", "GearSlots", "Axe,Pickaxe,Chest,Legs,Helmet,Shoulder",
                "Gear NPCs craft, or take from the stockpile and loot for their own use. For example, \"Axe,Pickaxe\" keeps the clothes they were given.");
            CraftSeconds = f.Bind("Loot and crafting", "CraftSeconds", 4f, "Seconds of work at the station per item.");
            GearCheckSeconds = f.Bind("Loot and crafting", "GearCheckSeconds", 20f, "Seconds between an NPC's looks for better gear; it looks when its hands are empty.");
            CrafterStock = f.Bind("Loot and crafting", "CrafterStock", "ArrowWood:60,Torch:5",
                "Items a crafter keeps in the stockpile once everyone has their gear, as Item:count. Any item with a recipe works, if the village has its station.");
            DropOnDeath = f.Bind("Loot and crafting", "DropOnDeath", true,
                "A dying NPC drops what it carries and the gear it crafted or looted. Its starter tools and clothes are not dropped.");

            LogActions = f.Bind("Logging", "LogActions", true, "Log NPC actions: choices with scores, felled trees, mined rocks, deliveries, stuck walks.");
            LogChoiceDetails = f.Bind("Logging", "LogChoiceDetails", false,
                "Add every other option's score to each choice in the log, to see why an NPC chose what it did. Costs time with many NPCs.");
            BuilderToolPrefab = f.Bind("Builder", "BuilderToolPrefab", "Hammer", "Item prefab a builder holds.");
            BuildSecondsPerPiece = f.Bind("Builder", "BuildSecondsPerPiece", 3f, "Seconds of hammering before a piece appears.");
            BuildRange = f.Bind("Builder", "BuildRange", 2.5f, "How close a builder walks to a piece's spot before hammering, in metres.");
            LevelGround = f.Bind("Builder", "LevelGround", true,
                "Builders level the ground under each house, storage, kitchen and workbench (and a metre round it) before building, with the hoe's level-ground operation; floors then go on the mean ground height without posts. Only for villages planned from now on: an existing village keeps its plan.");
            LevelToolPrefab = f.Bind("Builder", "LevelToolPrefab", "Hoe", "Item a builder levels with; its level-ground piece is used.");
            LevelSecondsPerPoint = f.Bind("Builder", "LevelSecondsPerPoint", 1.5f, "Seconds of work per 2 m patch of levelled ground.");
            RepairBelowHealth = f.Bind("Builder", "RepairBelowHealth", 0.5f,
                "Builders repair pieces in their village below this share of full health (0-1), most damaged first, before building anything new. Repairs are free, as in vanilla.");
            FreeBuild = f.Bind("Debug", "FreeBuild", false, "Builders place pieces without paying their recipe.");
            VillageRadius = f.Bind("Village", "VillageRadius", 35f, "Radius of a village's palisade around its anchor point, in metres; buildings go inside it. Grows in 8 m steps when the houses need more room.");
            HousesPerVillage = f.Bind("Village", "HousesPerVillage", 4, "Fewest houses in a village plan, besides the workbench, storage and kitchen; a larger population gets more (NpcsPerHouse).");
            TowersPerVillage = f.Bind("Village", "TowersPerVillage", 4, "Watchtowers just inside the palisade at VillageRadius; a wider palisade gets proportionally more.");
            NpcsPerHouse = f.Bind("Village", "NpcsPerHouse", 2, "Villagers per house: a village with 10 NPCs plans max(HousesPerVillage, 5) houses.");
            NpcsPerStorage = f.Bind("Village", "NpcsPerStorage", 10, "Another storage room for every this many villagers; 0 for just one.");
            UpgradeHouses = f.Bind("Village", "UpgradeHouses", true, "Once every first building stands, builders replace some houses with bigger ones (two storeys, or an L with a kitchen wing): they take down what the new house does not reuse, then build it.");
            UpgradeShare = f.Bind("Village", "UpgradeShare", 0.5f, "Share of house plots planned to get a bigger house later (0 to 1). Changes the plan of villages not yet built.");
            UpgradesAtOnce = f.Bind("Village", "UpgradesAtOnce", 1, "Houses being replaced at the same time, so the village keeps most of its beds.");
            BuildRoads = f.Bind("Village", "BuildRoads", true, "Builders make a paved road (hoe, costs stone) from the workbench to the gate and dirt paths from each finished building's door to it.");
            NpcsPerKitchen = f.Bind("Village", "NpcsPerKitchen", 12, "Another kitchen for every this many villagers; 0 for just one.");
            BuildPalisade = f.Bind("Village", "BuildPalisade", true, "Plan a ring of stake walls with a gate around the village.");
            MaxHeightDifference = f.Bind("Village", "MaxHeightDifference", 2f,
                "Largest height difference under a building, in metres; steeper plots are not used. The floor goes on the highest point, with posts below.");
            MaxWorkMultiplier = f.Bind("Debug", "MaxWorkMultiplier", 16f, "Highest NPC work speed na_speed accepts (hits, hammering, levelling, decisions).");
            MaxMoveMultiplier = f.Bind("Debug", "MaxMoveMultiplier", 3f, "NPC movement speeds up with na_speed only up to this; faster bodies overshoot their paths and corners.");
            PlanTestAt = f.Bind("Debug", "PlanTestAt", "", "\"x,z\": on server start, log the village plan for the zone at this position ([village] plan test).");
            DumpPieces = f.Bind("Debug", "DumpPieces", false, "On server start, log every buildable piece with its size and recipe ([piece] lines).");
            StatsLogIntervalSeconds = f.Bind("Logging", "StatsLogIntervalSeconds", 60f, "How often the server logs NPC timing and memory.");
            MaxSpawnPerCommand = f.Bind("Commands", "MaxSpawnPerCommand", 50, "Upper limit for na_spawn.");
            RequireAdmin = f.Bind("Commands", "RequireAdmin", false,
                "Only players on the server's admin list may use na_ commands. Off by default because the test server only listens on this computer.");
        }
    }
}
