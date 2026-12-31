using System.Collections.Generic;
using UnityEngine;

namespace NpcsAlive.Simulation
{
    /// <summary>
    /// Extra points, besides the server's own reference position, around which the dedicated
    /// server keeps zones loaded, creates objects and owns them. One anchor per village area.
    /// Anchors are not saved on their own: they are rebuilt from the saved NPCs' home positions.
    /// </summary>
    internal static class Anchors
    {
        private static readonly List<Vector3> s_points = new List<Vector3>();
        private static readonly List<bool> s_loaded = new List<bool>();

        public static IReadOnlyList<Vector3> Points => s_points;

        /// <summary>True on the server when at least one anchor exists. All patches check this first.</summary>
        public static bool Active => s_points.Count > 0 && ZNet.instance != null && ZNet.instance.IsServer();

        /// <summary>Adds the zone containing <paramref name="pos"/> as an anchor. Returns false if it already is one.</summary>
        public static bool Add(Vector3 pos)
        {
            Vector3 center = ZoneSystem.GetZonePos(ZoneSystem.GetZone(pos));
            foreach (Vector3 p in s_points)
            {
                if ((p - center).sqrMagnitude < 1f)
                {
                    return false;
                }
            }
            s_points.Add(center);
            s_loaded.Add(false);
            Jotunn.Logger.LogInfo($"[anchor] added zone {ZoneSystem.GetZone(center)} at {Fmt(center)}; anchors={s_points.Count}");
            return true;
        }

        /// <summary>Stops simulating an anchor's zone; its objects unload and stay in the world save.</summary>
        public static void RemoveAt(int index)
        {
            Vector3 p = s_points[index];
            s_points.RemoveAt(index);
            s_loaded.RemoveAt(index);
            Jotunn.Logger.LogInfo($"[anchor] removed zone {ZoneSystem.GetZone(p)} at {Fmt(p)}; anchors={s_points.Count}");
        }

        /// <summary>The anchor closest to <paramref name="pos"/>, or -1.</summary>
        public static int Nearest(Vector3 pos)
        {
            int best = -1;
            for (int i = 0; i < s_points.Count; i++)
            {
                if (best < 0 || Vector3.Distance(s_points[i], pos) < Vector3.Distance(s_points[best], pos))
                {
                    best = i;
                }
            }
            return best;
        }

        public static void Clear()
        {
            s_points.Clear();
            s_loaded.Clear();
            Jotunn.Logger.LogInfo("[anchor] cleared");
        }

        /// <summary>Whether <paramref name="point"/> is inside the active area of any anchor.</summary>
        public static bool InAnyArea(Vector3 point)
        {
            for (int i = 0; i < s_points.Count; i++)
            {
                if (ZNetScene.InActiveArea(point, s_points[i]))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether all near zones of anchor <paramref name="index"/> are loaded. Refreshed by <see cref="RefreshLoaded"/>.</summary>
        public static bool IsLoaded(int index) => s_loaded[index];

        /// <summary>Whether the anchor whose zone contains <paramref name="pos"/> has its whole area loaded.</summary>
        public static bool IsAreaLoadedAt(Vector3 pos)
        {
            Vector2s zone = ZoneSystem.GetZone(pos);
            for (int i = 0; i < s_points.Count; i++)
            {
                if (ZoneSystem.GetZone(s_points[i]) == zone)
                {
                    return s_loaded[i];
                }
            }
            return false;
        }

        public static void RefreshLoaded(ZoneSystem zs)
        {
            int near = zs.m_simulationDistance.NearSimulationDistance;
            for (int a = 0; a < s_points.Count; a++)
            {
                Vector2s zone = ZoneSystem.GetZone(s_points[a]);
                bool loaded = true;
                for (int y = zone.y - near; y <= zone.y + near && loaded; y++)
                {
                    for (int x = zone.x - near; x <= zone.x + near; x++)
                    {
                        var z = new Vector2s(x, y);
                        if ((zs.m_simulationDistance.IsClassic || zs.ZonesWithinRadius(zone, z, near)) && !zs.m_zones.ContainsKey(z))
                        {
                            loaded = false;
                            break;
                        }
                    }
                }
                if (loaded != s_loaded[a])
                {
                    s_loaded[a] = loaded;
                    Jotunn.Logger.LogInfo($"[anchor] zone {zone} {(loaded ? "loaded" : "not loaded")}");
                }
            }
        }

        public static string Fmt(Vector3 v) => $"({v.x:0.0}, {v.y:0.0}, {v.z:0.0})";
    }
}
