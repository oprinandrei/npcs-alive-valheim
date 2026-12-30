using System.Collections.Generic;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// The safe place at a village anchor where gatherers bring what they collect: vanilla chests within
    /// StockpileRadius of the anchor point, placed by the server when there is none with room. Items go on the ground
    /// beside them only when no chest can take them; gatherers later tidy those into a chest.
    /// </summary>
    internal static class Stockpile
    {
        /// <summary>The anchor point of a home zone, on the ground.</summary>
        public static Vector3 PointFor(Vector3 home)
        {
            Vector3 p = ZoneSystem.GetZonePos(ZoneSystem.GetZone(home));
            p.y = ZoneSystem.instance.GetGroundHeight(p);
            return p;
        }

        /// <summary>Chests at this stockpile, usable or not.</summary>
        public static List<Container> ChestsAt(Vector3 point)
        {
            var list = new List<Container>();
            float r = Config.StockpileRadius.Value * Config.StockpileRadius.Value;
            foreach (Container c in WorldScan.Chests)
            {
                if (c != null && WorldScan.FlatSqr(c.transform.position, point) <= r)
                {
                    list.Add(c);
                }
            }
            return list;
        }

        /// <summary>The usable chest at this stockpile closest to <paramref name="from"/>, or null.</summary>
        public static Container NearestUsableChest(Vector3 point, Vector3 from)
        {
            Container best = null;
            float bestD = float.MaxValue;
            foreach (Container c in ChestsAt(point))
            {
                if (!IsUsable(c))
                {
                    continue;
                }
                float d = (c.transform.position - from).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }

        /// <summary>The server can write to a chest it owns that no player has open.</summary>
        public static bool IsUsable(Container c)
        {
            return c != null && c.m_nview != null && c.m_nview.IsValid() && c.m_nview.IsOwner() && !c.IsInUse();
        }

        /// <summary>Whether some usable chest here has room for one more <paramref name="prefab"/>.</summary>
        public static bool HasRoomFor(Vector3 point, GameObject prefab)
        {
            if (prefab == null || prefab.GetComponent<ItemDrop>() == null)
            {
                return false;
            }
            foreach (Container c in ChestsAt(point))
            {
                if (IsUsable(c) && c.GetInventory().CanAddItem(prefab, 1))
                {
                    return true;
                }
            }
            return ChestsAt(point).Count < Config.MaxChests.Value && Config.AutoPlaceChest.Value;
        }

        /// <summary>How many of <paramref name="resource"/> the stockpile holds: in its chests and on the ground beside them.</summary>
        public static int Stock(Vector3 point, string resource)
        {
            int n = WorldScan.CountItemsNear(point, Config.StockpileRadius.Value, resource);
            foreach (Container c in ChestsAt(point))
            {
                if (c.m_nview == null || !c.m_nview.IsValid())
                {
                    continue;
                }
                foreach (ItemDrop.ItemData it in c.GetInventory().GetAllItems())
                {
                    if (it.m_dropPrefab != null && it.m_dropPrefab.name == resource)
                    {
                        n += it.m_stack;
                    }
                }
            }
            return n;
        }

        /// <summary>
        /// Stores everything in <paramref name="carried"/>: into chests while they have room (placing new ones up to
        /// MaxChests), the rest dropped on the ground. Returns how many went into chests.
        /// </summary>
        public static int Store(Vector3 point, Dictionary<string, int> carried, out int dropped, out int placed)
        {
            dropped = 0;
            placed = 0;
            int stored = 0;
            List<Container> chests = ChestsAt(point);
            foreach (KeyValuePair<string, int> kv in carried)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(kv.Key);
                ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                if (drop == null)
                {
                    Jotunn.Logger.LogError($"[stockpile] unknown item '{kv.Key}'; {kv.Value} lost");
                    continue;
                }
                int left = kv.Value;
                foreach (Container c in chests)
                {
                    left -= AddTo(c, prefab, drop, left);
                    if (left == 0)
                    {
                        break;
                    }
                }
                while (left > 0 && Config.AutoPlaceChest.Value && chests.Count < Config.MaxChests.Value)
                {
                    Container c = PlaceChest(point, chests.Count);
                    if (c == null)
                    {
                        break;
                    }
                    chests.Add(c);
                    placed++;
                    left -= AddTo(c, prefab, drop, left);
                }
                stored += kv.Value - left;
                if (left > 0)
                {
                    DropOnGround(point, prefab, drop, left);
                    dropped += left;
                }
            }
            return stored;
        }

        /// <summary>Adds up to <paramref name="amount"/> to a usable chest; returns how many fit.</summary>
        private static int AddTo(Container c, GameObject prefab, ItemDrop drop, int amount)
        {
            if (!IsUsable(c))
            {
                return 0;
            }
            Inventory inv = c.GetInventory();
            int max = Mathf.Max(1, drop.m_itemData.m_shared.m_maxStackSize);
            int added = 0;
            while (added < amount)
            {
                int chunk = Mathf.Min(amount - added, max);
                if (!inv.CanAddItem(prefab, chunk))
                {
                    // Fill the last partial stack, then stop.
                    chunk = Mathf.Min(chunk, inv.FindFreeStackSpace(drop.m_itemData.m_shared.m_name, Game.m_worldLevel));
                    if (chunk <= 0)
                    {
                        break;
                    }
                }
                if (!inv.AddItem(prefab, chunk))
                {
                    break;
                }
                added += chunk;
            }
            return added;
        }

        /// <summary>Places a vanilla chest on a small ring around the anchor point; the chest saves its own contents.</summary>
        private static Container PlaceChest(Vector3 point, int index)
        {
            GameObject prefab = ZNetScene.instance.GetPrefab(Config.ChestPrefab.Value);
            if (prefab == null || prefab.GetComponent<Container>() == null)
            {
                Jotunn.Logger.LogError($"[stockpile] chest prefab '{Config.ChestPrefab.Value}' not found or not a container");
                return null;
            }
            float angle = index * 90f;
            Vector3 p = point + Quaternion.Euler(0f, angle, 0f) * (Vector3.forward * 2f);
            p.y = ZoneSystem.instance.GetGroundHeight(p);
            // Facing the anchor point.
            GameObject go = Object.Instantiate(prefab, p, Quaternion.Euler(0f, angle + 180f, 0f));
            Container c = go.GetComponent<Container>();
            WorldScan.AddChest(c);
            Jotunn.Logger.LogInfo($"[stockpile] placed {Config.ChestPrefab.Value} #{index + 1} at {Simulation.Anchors.Fmt(p)}");
            return c;
        }

        private static void DropOnGround(Vector3 point, GameObject prefab, ItemDrop drop, int amount)
        {
            // The prefab's item data may not have its drop prefab set; DropItem instantiates that.
            ItemDrop.ItemData data = drop.m_itemData.Clone();
            data.m_dropPrefab = prefab;
            int max = Mathf.Max(1, drop.m_itemData.m_shared.m_maxStackSize);
            while (amount > 0)
            {
                int n = Mathf.Min(amount, max);
                Vector2 off = Random.insideUnitCircle * 1.5f;
                ItemDrop.DropItem(data, n, point + new Vector3(off.x, 0.5f, off.y), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                amount -= n;
            }
        }
    }
}
