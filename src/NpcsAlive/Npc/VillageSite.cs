using System.Collections.Generic;
using System.Text;
using NpcsAlive.Village;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Game side of a village plan: its centre (the anchor point of a zone), its seed, the terrain it is planned on,
    /// and the workbench that marks it in the world save.
    /// </summary>
    internal static class VillageSite
    {
        public const string SeedVar = "na_village_seed";
        public const string VersionVar = "na_village_version";

        /// <summary>Bumped when the generator or layout changes, so an old village is not rebuilt with a new plan.</summary>
        public const int PlanVersion = 2;

        public static VillageSettings Settings()
        {
            return new VillageSettings
            {
                Radius = Config.VillageRadius.Value,
                Houses = Config.HousesPerVillage.Value,
                Towers = Config.TowersPerVillage.Value,
                Palisade = Config.BuildPalisade.Value,
                MaxHeightDifference = Config.MaxHeightDifference.Value,
                WaterLevel = ZoneSystem.instance.m_waterLevel,
            };
        }

        /// <summary>
        /// The plan for the village whose centre is the anchor point of the zone around <paramref name="anyPoint"/>.
        /// Planned on the world generator's terrain, which is the same on every start and needs no loaded zones; a
        /// saved village keeps the seed stored on its workbench.
        /// </summary>
        public static VillagePlan PlanAt(Vector3 anyPoint)
        {
            Vector2s zone = ZoneSystem.GetZone(anyPoint);
            Vector3 c = ZoneSystem.GetZonePos(zone);
            bool found = FindMarker(c, out ZDO marker);
            int seed = found ? marker.GetInt(SeedVar) : SeedFor(zone);
            VillageSettings set = Settings();
            // Version 1 villages were planned without levelling; they keep that plan.
            set.Level = Config.LevelGround.Value && (!found || marker.GetInt(VersionVar, 1) >= 2);
            return VillageLayout.Plan(seed, c.x, c.z, (x, z) => WorldGenerator.instance.GetHeight(x, z), set);
        }

        /// <summary>A seed from the zone and the world, so each village differs but stays the same on every start.</summary>
        private static int SeedFor(Vector2s zone)
        {
            unchecked
            {
                return (zone.x * 73856093) ^ (zone.y * 19349663) ^ WorldGenerator.instance.GetSeed();
            }
        }

        /// <summary>The workbench marking a village at <paramref name="center"/>, if one was built.</summary>
        public static bool FindMarker(Vector3 center, out ZDO marker)
        {
            int hash = "piece_workbench".GetStableHashCode();
            float r = Config.VillageRadius.Value;
            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo.GetPrefab() == hash && zdo.GetInt(SeedVar) != 0 && WorldScan.FlatSqr(zdo.GetPosition(), center) < r * r)
                {
                    marker = zdo;
                    return true;
                }
            }
            marker = null;
            return false;
        }

        public static string Summary(VillagePlan plan)
        {
            var sb = new StringBuilder();
            sb.Append($"Village at ({plan.CenterX:0}, {plan.CenterZ:0}), seed {plan.Seed}, {plan.Buildings.Count} buildings, {plan.PieceCount} pieces, plan {plan.Fingerprint()}.");
            foreach (PlannedBuilding b in plan.Buildings)
            {
                sb.Append($" {b.Name}: {b.Pieces.Count} pieces at ({b.X:0}, {b.Z:0}).");
            }
            if (plan.Skipped.Count > 0)
            {
                sb.Append(" No room for: ").Append(string.Join(", ", plan.Skipped)).Append('.');
            }
            return sb.ToString();
        }

        /// <summary>Debug: places a whole village at once, for free, marked as preview, with its workbench as the marker.</summary>
        public static string PreviewVillage(Vector3 anyPoint)
        {
            VillagePlan plan = PlanAt(anyPoint);
            Jotunn.Logger.LogInfo($"[village] plan {Summary(plan)}");
            int total = 0;
            foreach (PlannedBuilding b in plan.Buildings)
            {
                Jotunn.Logger.LogInfo($"[village] {b.Name}: {b.Style}, yaw {b.Yaw:0}");
                var origin = new Vector3(b.X, b.Y, b.Z);
                if (b.Level)
                {
                    Quaternion rot = Quaternion.Euler(0f, b.Yaw, 0f);
                    foreach ((float x, float z) in VillageLayout.LevelPoints(b.W, b.D))
                    {
                        for (int pass = 0; pass < 3; pass++)
                        {
                            Terrain.Level(new Vector3(b.X, b.Y - 0.05f, b.Z) + rot * new Vector3(x, 0f, z));
                        }
                    }
                }
                total += VillageBuild.PlaceBuilding(b.Pieces, origin, b.Yaw, $"village {b.Name}", go =>
                {
                    if (go.name.StartsWith("piece_workbench"))
                    {
                        ZDO zdo = go.GetComponent<ZNetView>().GetZDO();
                        zdo.Set(SeedVar, plan.Seed);
                        zdo.Set(VersionVar, PlanVersion);
                    }
                });
            }
            return $"Village preview: {plan.Buildings.Count} buildings, {total} pieces, plan {plan.Fingerprint()}"
                + (plan.Skipped.Count > 0 ? $"; no room for {string.Join(", ", plan.Skipped)}" : "") + ". Details in the server log ([village]).";
        }
    }
}
