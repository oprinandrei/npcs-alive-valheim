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
            // Asked by every NPC of the village on every decision: worked out once a second per stockpile.
            if (s_chestCache.TryGetValue(point, out (float time, List<Container> list) hit) && Time.time - hit.time < CacheSeconds)
            {
                return hit.list;
            }
            var list = new List<Container>();
            float r = Config.StockpileRadius.Value * Config.StockpileRadius.Value;
            foreach (Container c in WorldScan.Chests)
            {
                if (c != null && WorldScan.FlatSqr(c.transform.position, point) <= r)
                {
                    list.Add(c);
                }
            }
            // Once the village's storage house has chests, they belong to the stockpile too.
            if (VillageProgress.TryGet(point, out VillageProgress v) && v.StorageCenter(out Vector3 storage)
                && WorldScan.FlatSqr(storage, point) > 1f)
            {
                float sr = 6f * 6f;
                foreach (Container c in WorldScan.Chests)
                {
                    if (c != null && WorldScan.FlatSqr(c.transform.position, storage) <= sr && WorldScan.FlatSqr(c.transform.position, point) > r)
                    {
                        list.Add(c);
                    }
                }
            }
            s_chestCache[point] = (Time.time, list);
            return list;
        }

        /// <summary>How long the chest list and stock counts are reused, in seconds.</summary>
        private const float CacheSeconds = 1f;

        private static readonly Dictionary<Vector3, (float, List<Container>)> s_chestCache = new Dictionary<Vector3, (float, List<Container>)>();
        private static readonly Dictionary<Vector3, (float time, Dictionary<string, int> stock)> s_stockCache =
            new Dictionary<Vector3, (float, Dictionary<string, int>)>();

        /// <summary>Drops the cached chest list and counts of a stockpile after something was stored there.</summary>
        private static void Invalidate(Vector3 point)
        {
            s_chestCache.Remove(point);
            s_stockCache.Remove(point);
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
            if (c == null || c.m_nview == null || !c.m_nview.IsValid())
            {
                return false;
            }
            ZDO zdo = c.m_nview.GetZDO();
            if (!c.m_nview.IsOwner())
            {
                // A player who opened the chest owns it from then on. Once nobody has it open, the server takes it
                // back, so the village can use its own chests again.
                if (zdo.GetInt(ZDOVars.s_inUse) == 1)
                {
                    return false;
                }
                zdo.SetOwner(ZDOMan.GetSessionID());
                // The chest's inventory loads from the ZDO the player saved it to.
                c.Load();
                return c.m_nview.IsOwner();
            }
            return !c.IsInUse();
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
        /// <summary>Loose items of a resource lying at the stockpile (counted in Stock, but not in a chest).</summary>
        public static int LooseNear(Vector3 point, string resource) => WorldScan.CountItemsNear(point, Config.StockpileRadius.Value, resource);

        public static int Stock(Vector3 point, string resource)
        {
            if (!s_stockCache.TryGetValue(point, out (float time, Dictionary<string, int> stock) entry) || Time.time - entry.time >= CacheSeconds)
            {
                entry = (Time.time, new Dictionary<string, int>());
                s_stockCache[point] = entry;
            }
            if (!entry.stock.TryGetValue(resource, out int n))
            {
                n = CountStock(point, resource);
                entry.stock[resource] = n;
            }
            return n;
        }

        private static int CountStock(Vector3 point, string resource)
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
            Invalidate(point);
            // A copy: placing a chest below adds to it.
            var chests = new List<Container>(ChestsAt(point));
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
            Invalidate(point);
            return stored;
        }

        /// <summary>
        /// Stores real items, such as looted equipment, keeping their quality and wear: into chests while they have
        /// room (placing new ones up to MaxChests), else on the ground. Empties <paramref name="from"/>.
        /// </summary>
        public static int StoreItems(Vector3 point, Inventory from, ref int dropped, ref int placed)
        {
            int stored = 0;
            Invalidate(point);
            var chests = new List<Container>(ChestsAt(point));
            foreach (ItemDrop.ItemData item in new List<ItemDrop.ItemData>(from.GetAllItems()))
            {
                from.RemoveItem(item);
                bool done = false;
                foreach (Container c in chests)
                {
                    if (IsUsable(c) && c.GetInventory().CanAddItem(item, item.m_stack) && c.GetInventory().AddItem(item))
                    {
                        done = true;
                        break;
                    }
                }
                if (!done && Config.AutoPlaceChest.Value && chests.Count < Config.MaxChests.Value)
                {
                    Container c = PlaceChest(point, chests.Count);
                    if (c != null)
                    {
                        chests.Add(c);
                        placed++;
                        done = c.GetInventory().AddItem(item);
                    }
                }
                if (done)
                {
                    stored++;
                }
                else
                {
                    DropOnGround(point, item);
                    dropped++;
                }
            }
            Invalidate(point);
            return stored;
        }

        /// <summary>A usable chest at the stockpile holding any of the <paramref name="wanted"/> items, or null.</summary>
        public static Container ChestWithAny(Vector3 point, Dictionary<string, int> wanted)
        {
            foreach (Container c in ChestsAt(point))
            {
                if (!IsUsable(c))
                {
                    continue;
                }
                foreach (ItemDrop.ItemData it in c.GetInventory().GetAllItems())
                {
                    if (it.m_dropPrefab != null && wanted.ContainsKey(it.m_dropPrefab.name))
                    {
                        return c;
                    }
                }
            }
            return null;
        }

        /// <summary>Moves up to <paramref name="wanted"/> from a chest into <paramref name="carried"/>.</summary>
        public static void Take(Vector3 point, Container c, Dictionary<string, int> wanted, Dictionary<string, int> carried)
        {
            if (!IsUsable(c))
            {
                return;
            }
            Inventory inv = c.GetInventory();
            foreach (KeyValuePair<string, int> kv in wanted)
            {
                int need = kv.Value;
                foreach (ItemDrop.ItemData it in new List<ItemDrop.ItemData>(inv.GetAllItems()))
                {
                    if (need <= 0)
                    {
                        break;
                    }
                    if (it.m_dropPrefab == null || it.m_dropPrefab.name != kv.Key)
                    {
                        continue;
                    }
                    int n = Mathf.Min(need, it.m_stack);
                    inv.RemoveItem(it, n);
                    need -= n;
                    carried.TryGetValue(kv.Key, out int had);
                    carried[kv.Key] = had + n;
                }
            }
            Invalidate(point);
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

        public static void DropOnGround(Vector3 point, ItemDrop.ItemData item)
        {
            Vector2 off = Random.insideUnitCircle * 1.5f;
            ItemDrop.DropItem(item, item.m_stack, point + new Vector3(off.x, 0.5f, off.y), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        }

        public static void DropOnGround(Vector3 point, GameObject prefab, ItemDrop drop, int amount)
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
