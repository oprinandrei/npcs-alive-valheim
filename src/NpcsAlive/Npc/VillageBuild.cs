using System.Collections.Generic;
using System.Text;
using NpcsAlive.Village;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Game side of building: turns <see cref="PieceSpec"/>s into vanilla pieces in the world, and the debug
    /// preview that places a whole generated building at once, for free, to check its look and stability.
    /// </summary>
    internal static class VillageBuild
    {
        public const string PreviewVar = "na_preview";

        private struct Check
        {
            public float At;
            public List<(ZDOID id, string prefab)> Pieces;
            public string What;
        }

        private static readonly List<Check> s_checks = new List<Check>();

        /// <summary>World position and rotation of a piece of a building at <paramref name="origin"/> turned by <paramref name="yaw"/>.</summary>
        public static void ToWorld(PieceSpec s, Vector3 origin, float yaw, out Vector3 pos, out Quaternion rot)
        {
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            pos = origin + turn * new Vector3(s.X, s.Y, s.Z);
            rot = turn * Quaternion.Euler(0f, s.Yaw, 0f);
        }

        /// <summary>Places one vanilla piece as a player's build would, with no player as creator. Null if the prefab is unknown.</summary>
        public static GameObject Place(string prefabName, Vector3 pos, Quaternion rot)
        {
            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null || prefab.GetComponent<Piece>() == null)
            {
                Jotunn.Logger.LogError($"[village] unknown piece '{prefabName}'");
                return null;
            }
            // As Player.PlacePiece: lets terrain-changing pieces apply their change on placement.
            TerrainModifier.SetTriggerOnPlaced(trigger: true);
            GameObject go = Object.Instantiate(prefab, pos, rot);
            TerrainModifier.SetTriggerOnPlaced(trigger: false);
            Piece piece = go.GetComponent<Piece>();
            piece.m_placeEffect.Create(pos, rot, go.transform);
            return go;
        }

        /// <summary>
        /// Generates <paramref name="count"/> random houses in a row starting 8 m east of <paramref name="near"/> and
        /// places all of them at once, marked as preview. Logs each style, and which pieces still stand after 10 and
        /// 30 seconds.
        /// </summary>
        public static string PreviewHouses(Vector3 near, int count)
        {
            var rng = new System.Random(Mathf.RoundToInt(Time.time * 1000f));
            float x = near.x + 8f;
            int total = 0;
            for (int h = 0; h < count; h++)
            {
                // In turn: a first house, a round hut, a two-storey house, an L-shaped house.
                HouseStyle style;
                switch (h % 4)
                {
                    case 1:
                        style = BuildingGenerator.RandomHouse(rng);
                        style.Shape = HouseShape.Round;
                        style.Yard = false;
                        break;
                    case 2:
                        style = BuildingGenerator.RandomUpgrade(rng);
                        style.Shape = HouseShape.Rect;
                        break;
                    case 3:
                        style = BuildingGenerator.RandomUpgrade(rng);
                        style.Shape = HouseShape.L;
                        break;
                    default:
                        style = BuildingGenerator.RandomHouse(rng);
                        break;
                }
                float halfW = style.TotalWidth * BuildingGenerator.Module / 2f;
                var origin = new Vector3(x + halfW, near.y, near.z);
                // Room to the next house: 4 to 16 m, at random.
                x += 2f * halfW + 4f + (float)rng.NextDouble() * 12f;
                total += PlaceBuilding(BuildingGenerator.House(style, Ground(origin, 0f, out origin, halfW, style.TotalDepth), rng),
                    origin, 0f, $"house {style}");
            }
            return $"Preview of {count} houses: {total} pieces, in a row east of you. Styles and standing checks in the server log ([village]).";
        }

        /// <summary>
        /// Puts the floor on the highest ground under the footprint (lower corners get poles) and returns the
        /// generator's ground function for that floor.
        /// </summary>
        private static BuildingGenerator.GroundBelow Ground(Vector3 at, float yaw, out Vector3 origin, float halfW, int depthModules)
        {
            float halfD = depthModules * BuildingGenerator.Module / 2f;
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            float top = float.MinValue;
            for (float x = -halfW; x <= halfW + 0.01f; x += 1f)
            {
                for (float z = -halfD; z <= halfD + 0.01f; z += 1f)
                {
                    top = Mathf.Max(top, GroundAt(at + turn * new Vector3(x, 0f, z)));
                }
            }
            Vector3 o = at;
            o.y = top + 0.05f;
            origin = o;
            return (x, z) => GroundAt(o + turn * new Vector3(x, 0f, z)) - o.y;
        }

        /// <summary>
        /// Debug: four wood_stairs in a row going east at yaw 0, 90, 180 and 270, each with a wall 2 m to its north
        /// (+Z) standing for the house, and 1 to 4 torches beside it to tell them apart. The right one climbs up to
        /// the wall.
        /// </summary>
        public static string PreviewStairs(Vector3 near)
        {
            var specs = new List<PieceSpec>();
            for (int i = 0; i < 4; i++)
            {
                float x = i * 5f;
                specs.Add(new PieceSpec { Prefab = "wood_stair", X = x, Y = 0f, Z = 0f, Yaw = i * 90f, Stage = Stage.Furniture });
                specs.Add(new PieceSpec { Prefab = "woodwall", X = x, Y = 1f, Z = 2.3f, Yaw = 0f, Stage = Stage.Walls });
                for (int t = 0; t <= i; t++)
                {
                    specs.Add(new PieceSpec { Prefab = "piece_groundtorch_wood", X = x - 1.8f, Y = 0f, Z = -1.5f + t * 0.8f, Yaw = 0f, Stage = Stage.Furniture });
                }
            }
            var origin = new Vector3(near.x + 6f, 0f, near.z);
            origin.y = GroundAt(origin);
            PlaceBuilding(specs, origin, 0f, "stair test (torches 1-4 = yaw 0, 90, 180, 270)");
            return "Stair test placed east of you: 4 stairs, the wall marks the house side, torches 1-4 = yaw 0/90/180/270. Which one climbs up to its wall?";
        }

        /// <summary>
        /// Ground height at a point. The server has terrain colliders only where it simulates (anchors); elsewhere,
        /// such as next to a player, it uses the world generator's height, which ignores digging and levelling.
        /// </summary>
        public static float GroundAt(Vector3 p)
        {
            if (ZoneSystem.instance.GetGroundHeight(p, out float h))
            {
                return h;
            }
            return WorldGenerator.instance.GetHeight(p.x, p.z);
        }

        /// <summary>Places every piece of a building at once as preview; returns how many were placed.</summary>
        public static int PlaceBuilding(List<PieceSpec> specs, Vector3 origin, float yaw, string what, System.Action<GameObject> onPlaced = null)
        {
            var placed = new List<(ZDOID, string)>();
            foreach (PieceSpec s in specs)
            {
                ToWorld(s, origin, yaw, out Vector3 pos, out Quaternion rot);
                GameObject go = Place(s.Prefab, pos, rot);
                if (go == null)
                {
                    continue;
                }
                ZDO zdo = go.GetComponent<ZNetView>().GetZDO();
                zdo.Set(PreviewVar, true);
                onPlaced?.Invoke(go);
                placed.Add((zdo.m_uid, s.Prefab));
            }
            what += $" at {Simulation.Anchors.Fmt(origin)}";
            Jotunn.Logger.LogInfo($"[village] preview {what}: placed {placed.Count} of {specs.Count} pieces");
            foreach (float delay in new[] { 10f, 30f })
            {
                s_checks.Add(new Check { At = Time.time + delay, Pieces = placed, What = what });
            }
            return placed.Count;
        }

        /// <summary>Destroys every preview piece, loaded or not.</summary>
        public static int ClearPreview()
        {
            var zdos = new List<ZDO>();
            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo.GetBool(PreviewVar))
                {
                    zdos.Add(zdo);
                }
            }
            foreach (ZDO zdo in zdos)
            {
                zdo.SetOwner(ZDOMan.GetSessionID());
                ZNetView view = ZNetScene.instance.FindInstance(zdo);
                if (view != null)
                {
                    ZNetScene.instance.Destroy(view.gameObject);
                }
                else
                {
                    ZDOMan.instance.DestroyZDO(zdo);
                }
            }
            return zdos.Count;
        }

        /// <summary>Runs the pending standing checks; called from NpcManager.Update.</summary>
        public static void Tick()
        {
            for (int i = s_checks.Count - 1; i >= 0; i--)
            {
                Check c = s_checks[i];
                if (Time.time < c.At)
                {
                    continue;
                }
                s_checks.RemoveAt(i);
                var missing = new Dictionary<string, int>();
                int standing = 0;
                foreach ((ZDOID id, string prefab) in c.Pieces)
                {
                    if (ZDOMan.instance.GetZDO(id) != null)
                    {
                        standing++;
                    }
                    else
                    {
                        missing.TryGetValue(prefab, out int n);
                        missing[prefab] = n + 1;
                    }
                }
                var sb = new StringBuilder($"[village] preview {c.What}: {standing}/{c.Pieces.Count} standing");
                foreach (KeyValuePair<string, int> kv in missing)
                {
                    sb.Append(sb.ToString().Contains(" broke: ") ? ", " : "; broke: ").Append(kv.Key).Append(" x").Append(kv.Value);
                }
                if (missing.Count > 0)
                {
                    Jotunn.Logger.LogWarning(sb.ToString());
                }
                else
                {
                    Jotunn.Logger.LogInfo(sb.ToString());
                }
            }
        }
    }
}
