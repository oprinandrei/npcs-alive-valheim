using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

// Patches that make the dedicated server simulate the areas around each anchor as if a player
// stood there. Checked against Valheim 1.0.32 (network version 42). Every patch is a no-op unless
// Anchors.Active, so a server without anchors, and every client, behaves like vanilla.
namespace NpcsAlive.Simulation
{
    /// <summary>Loads the zones (terrain, navmesh, vegetation) around each anchor.</summary>
    [HarmonyPatch(typeof(ZoneSystem), nameof(ZoneSystem.Update))]
    internal static class ZoneSystemUpdatePatch
    {
        private static void Postfix(ZoneSystem __instance)
        {
            // Update resets the timer to 0 on the ticks (every 0.1 s) where it loads zones and ages unused ones.
            if (!Anchors.Active || !__instance.LocationsGenerated || __instance.m_updateTimer != 0f
                || ZNet.GetConnectionStatus() != ZNet.ConnectionStatus.Connected)
            {
                return;
            }
            var points = Anchors.Points;
            for (int i = 0; i < points.Count; i++)
            {
                // Like vanilla, loads at most one new zone per tick; already loaded zones get their time-to-live reset.
                if (__instance.CreateLocalZones(points[i]))
                {
                    break;
                }
            }
            Anchors.RefreshLoaded(__instance);
        }
    }

    /// <summary>
    /// Vanilla only creates near objects once the area around the reference position is loaded. The dedicated
    /// server parks that position off the map, so the check never passes; the anchor version below checks each anchor itself.
    /// </summary>
    [HarmonyPatch(typeof(ZoneSystem), nameof(ZoneSystem.IsActiveAreaLoaded))]
    internal static class IsActiveAreaLoadedPatch
    {
        private static void Postfix(ref bool __result)
        {
            if (!__result && Anchors.Active)
            {
                __result = true;
            }
        }
    }

    /// <summary>Creates and keeps the objects around every anchor, and destroys the rest as vanilla does.</summary>
    [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.CreateDestroyObjects))]
    internal static class CreateDestroyObjectsPatch
    {
        private static readonly List<ZDO> s_near = new List<ZDO>();
        private static readonly List<ZDO> s_distant = new List<ZDO>();
        private static readonly List<ZDO> s_tmpNear = new List<ZDO>();
        private static readonly List<ZDO> s_tmpDistant = new List<ZDO>();
        private static readonly HashSet<ZDO> s_seen = new HashSet<ZDO>();
        private static readonly List<Vector3> s_centers = new List<Vector3>();

        private static bool Prefix(ZNetScene __instance)
        {
            if (!Anchors.Active)
            {
                return true;
            }
            s_near.Clear();
            s_distant.Clear();
            s_seen.Clear();
            s_centers.Clear();
            s_centers.Add(ZNet.instance.GetReferencePosition());
            var points = Anchors.Points;
            for (int i = 0; i < points.Count; i++)
            {
                // Objects of an anchor whose terrain is not loaded yet would fall through the ground.
                if (Anchors.IsLoaded(i))
                {
                    s_centers.Add(points[i]);
                }
            }

            SimulationDistance dist = ZNet.instance.GetSyncedSimulationDistance();
            // Near objects first, so an object that is near one anchor and distant to another counts as near.
            foreach (Vector3 c in s_centers)
            {
                s_tmpNear.Clear();
                s_tmpDistant.Clear();
                ZDOMan.instance.FindSectorObjects(ZoneSystem.GetZone(c), dist, s_tmpNear, s_tmpDistant);
                foreach (ZDO z in s_tmpNear)
                {
                    if (s_seen.Add(z))
                    {
                        s_near.Add(z);
                    }
                }
            }
            foreach (Vector3 c in s_centers)
            {
                s_tmpNear.Clear();
                s_tmpDistant.Clear();
                ZDOMan.instance.FindSectorObjects(ZoneSystem.GetZone(c), dist, s_tmpNear, s_tmpDistant);
                foreach (ZDO z in s_tmpDistant)
                {
                    if (s_seen.Add(z))
                    {
                        s_distant.Add(z);
                    }
                }
            }
            __instance.CreateObjects(s_near, s_distant);
            __instance.RemoveObjects(s_near, s_distant);
            return false;
        }
    }

    /// <summary>
    /// The server's ownership pass: claims ownerless objects near any anchor and releases its objects only when
    /// they are outside every anchor. Players' passes are unchanged.
    /// </summary>
    [HarmonyPatch(typeof(ZDOMan), nameof(ZDOMan.ReleaseNearbyZDOS))]
    internal static class ReleaseNearbyZDOSPatch
    {
        private static readonly List<ZDO> s_objects = new List<ZDO>();
        private static readonly List<ZDO> s_tmp = new List<ZDO>();
        private static readonly HashSet<ZDO> s_seen = new HashSet<ZDO>();
        private static readonly Dictionary<int, bool> s_playerOnly = new Dictionary<int, bool>();

        /// <summary>
        /// Objects whose RPC handlers only work in a player's game: Pickable.RPC_Pick uses Player.m_localPlayer,
        /// which is null on the server. The server neither claims these nor keeps them.
        /// </summary>
        private static bool IsPlayerOnly(int prefabHash)
        {
            if (!s_playerOnly.TryGetValue(prefabHash, out bool result))
            {
                GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabHash) : null;
                result = prefab != null && prefab.GetComponent<Pickable>() != null;
                s_playerOnly[prefabHash] = result;
            }
            return result;
        }

        private static bool Prefix(ZDOMan __instance, Vector3 refPosition, long uid)
        {
            if (!Anchors.Active || uid != __instance.m_sessionID)
            {
                return true;
            }
            SimulationDistance synced = ZNet.instance.GetSyncedSimulationDistance();
            var near = new SimulationDistance(synced.NearSimulationDistance, 0, synced.IsClassic);
            s_objects.Clear();
            s_seen.Clear();
            Collect(__instance, refPosition, near);
            foreach (Vector3 a in Anchors.Points)
            {
                Collect(__instance, a, near);
            }

            Vector2s refZone = ZoneSystem.GetZone(refPosition);
            foreach (ZDO zdo in s_objects)
            {
                if (!zdo.Persistent)
                {
                    continue;
                }
                Vector3 pos = zdo.GetPosition();
                bool inArea = !IsPlayerOnly(zdo.GetPrefab()) && (ZNetScene.InActiveArea(pos, refZone) || Anchors.InAnyArea(pos));
                if (zdo.GetOwner() == uid)
                {
                    if (!inArea)
                    {
                        zdo.SetOwner(0L);
                    }
                }
                else if (inArea && (!zdo.HasOwner() || !__instance.IsInPeerActiveArea(pos, zdo.GetOwner())))
                {
                    zdo.SetOwner(uid);
                }
            }
            return false;
        }

        private static void Collect(ZDOMan man, Vector3 center, SimulationDistance dist)
        {
            s_tmp.Clear();
            man.FindSectorObjects(ZoneSystem.GetZone(center), dist, s_tmp);
            foreach (ZDO z in s_tmp)
            {
                if (s_seen.Add(z))
                {
                    s_objects.Add(z);
                }
            }
        }
    }

    /// <summary>
    /// Counts the server as present at every anchor, so a player who comes near does not take over objects the
    /// server owns there (village NPCs and buildings stay server-controlled).
    /// </summary>
    [HarmonyPatch(typeof(ZDOMan), nameof(ZDOMan.IsInPeerActiveArea))]
    internal static class IsInPeerActiveAreaPatch
    {
        private static void Postfix(ZDOMan __instance, Vector3 point, long uid, ref bool __result)
        {
            if (!__result && uid == __instance.m_sessionID && Anchors.Active && Anchors.InAnyArea(point))
            {
                __result = true;
            }
        }
    }

    /// <summary>Lets building support (WearNTear) and spawn areas run near anchors.</summary>
    [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.OutsideActiveArea), typeof(Vector3))]
    internal static class OutsideActiveAreaPatch
    {
        private static void Postfix(Vector3 point, ref bool __result)
        {
            if (__result && Anchors.Active && Anchors.InAnyArea(point))
            {
                __result = false;
            }
        }
    }
}
