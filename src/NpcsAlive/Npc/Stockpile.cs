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
            // Once the village's storage rooms have chests, they belong to the stockpile too.
            if (VillageProgress.TryGet(point, out VillageProgress v))
            {
                float sr = 6f * 6f;
                foreach (Vector3 storage in v.StorageCenters())
                {
                    foreach (Container c in WorldScan.Chests)
                    {
                        if (c != null && WorldScan.FlatSqr(c.transform.position, storage) <= sr && !list.Contains(c))
                        {
                            list.Add(c);
                        }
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
            return AutoPlace(point) && YardChests(point) < Config.MaxChests.Value;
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
                while (left > 0 && AutoPlace(point) && YardChests(point) < Config.MaxChests.Value)
                {
                    Container c = PlaceChest(point);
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
            if (dropped > 0)
            {
                MarkFull(point);
            }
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
                if (!done && AutoPlace(point) && YardChests(point) < Config.MaxChests.Value)
                {
                    Container c = PlaceChest(point);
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
                    MarkFull(point);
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

        /// <summary>
        /// The server places chests itself (AutoPlaceChest) only in a village without a crafter; with one, the
        /// crafter makes them (see <see cref="ChestJob"/>).
        /// </summary>
        public static bool AutoPlace(Vector3 point) => Config.AutoPlaceChest.Value && !NpcManager.Instance.HasRole(point, Crafter.RoleName);

        /// <summary>Places a vanilla chest at a free spot of the stockpile yard; the chest saves its own contents.</summary>
        private static Container PlaceChest(Vector3 point)
        {
            if (!FreeChestSpot(point, out Vector3 p, out Quaternion rot))
            {
                return null;
            }
            GameObject prefab = ZNetScene.instance.GetPrefab(Config.ChestPrefab.Value);
            if (prefab == null || prefab.GetComponent<Container>() == null)
            {
                Jotunn.Logger.LogError($"[stockpile] chest prefab '{Config.ChestPrefab.Value}' not found or not a container");
                return null;
            }
            GameObject go = Object.Instantiate(prefab, p, rot);
            Container c = go.GetComponent<Container>();
            WorldScan.AddChest(c);
            Jotunn.Logger.LogInfo($"[stockpile] placed {Config.ChestPrefab.Value} at {Simulation.Anchors.Fmt(p)}");
            return c;
        }

        /// <summary>Chests in the stockpile yard (within StockpileRadius of the anchor point), not in storage rooms.</summary>
        public static int YardChests(Vector3 point)
        {
            int n = 0;
            float r = Config.StockpileRadius.Value * Config.StockpileRadius.Value;
            foreach (Container c in WorldScan.Chests)
            {
                if (c != null && WorldScan.FlatSqr(c.transform.position, point) <= r)
                {
                    n++;
                }
            }
            return n;
        }

        private static readonly Dictionary<Vector3, float> s_fullAt = new Dictionary<Vector3, float>();
        private static readonly Dictionary<Vector3, float> s_storageAskedAt = new Dictionary<Vector3, float>();

        /// <summary>Spots a crafter is on its way to build a chest at, so two do not pick the same one.</summary>
        public static readonly List<Vector3> ClaimedSpots = new List<Vector3>();

        private static void MarkFull(Vector3 point)
        {
            s_fullAt[point] = Time.time;
            CheckSpace(point);
        }

        /// <summary>
        /// The chests had no room in the last 2 minutes (something went on the ground), or every usable chest has
        /// fewer than 2 empty slots.
        /// </summary>
        public static bool IsFull(Vector3 point)
        {
            if (s_fullAt.TryGetValue(point, out float at) && Time.time - at < 120f)
            {
                return true;
            }
            int usable = 0;
            foreach (Container c in ChestsAt(point))
            {
                if (IsUsable(c))
                {
                    usable++;
                    if (c.GetInventory().GetEmptySlots() >= 2)
                    {
                        return false;
                    }
                }
            }
            return usable > 0;
        }

        /// <summary>
        /// A free spot for one more chest in the stockpile yard, facing the anchor point: on rings 2, 3.2 and 4.4 m
        /// out, on level ground, clear of pieces, chests, trees and rocks, of the village's plots and roads, and of
        /// spots a crafter has claimed. None once the yard has MaxChests.
        /// </summary>
        public static bool FreeChestSpot(Vector3 point, out Vector3 spot, out Quaternion rot)
        {
            spot = point;
            rot = Quaternion.identity;
            float yard = Config.StockpileRadius.Value + 1f;
            if (YardChests(point) + ClaimedSpots.FindAll(c => WorldScan.FlatSqr(c, point) < yard * yard).Count >= Config.MaxChests.Value)
            {
                return false;
            }
            VillageProgress.TryGet(point, out VillageProgress v);
            int mask = LayerMask.GetMask("piece", "piece_nonsolid", "static_solid", "Default_small", "item");
            float max = Config.StockpileRadius.Value - 0.6f;
            for (float ring = 2f; ring <= max; ring += 1.2f)
            {
                int steps = Mathf.Max(6, Mathf.FloorToInt(2f * Mathf.PI * ring / 1.6f));
                for (int i = 0; i < steps; i++)
                {
                    float angle = i * 360f / steps;
                    Vector3 p = point + Quaternion.Euler(0f, angle, 0f) * (Vector3.forward * ring);
                    p.y = ZoneSystem.instance.GetGroundHeight(p);
                    if (ClaimedSpots.Exists(c => WorldScan.FlatSqr(c, p) < 1.5f * 1.5f) || (v != null && v.InTheWay(p, 0.5f)))
                    {
                        continue;
                    }
                    // Level: the corners of a chest within 0.4 m of each other.
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (int k = 0; k < 4; k++)
                    {
                        Vector3 q = p + Quaternion.Euler(0f, k * 90f + 45f, 0f) * (Vector3.forward * 0.8f);
                        float h = ZoneSystem.instance.GetGroundHeight(q);
                        lo = Mathf.Min(lo, h);
                        hi = Mathf.Max(hi, h);
                    }
                    if (hi - lo > 0.4f)
                    {
                        continue;
                    }
                    Quaternion r = Quaternion.Euler(0f, angle + 180f, 0f);
                    if (Physics.CheckBox(p + Vector3.up * 0.6f, new Vector3(0.75f, 0.5f, 0.6f), r, mask))
                    {
                        continue;
                    }
                    spot = p;
                    rot = r;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// With the chests full and no spot for another, plans one more storage room for the builders, once the
        /// planned ones are all built and at most every 2 minutes.
        /// </summary>
        public static void CheckSpace(Vector3 point)
        {
            if (!Config.AddStorageRooms.Value || !IsFull(point) || FreeChestSpot(point, out _, out _))
            {
                return;
            }
            if (s_storageAskedAt.TryGetValue(point, out float at) && Time.time - at < 120f)
            {
                return;
            }
            if (!VillageProgress.TryGet(point, out VillageProgress v) || v.StorageUnbuilt())
            {
                return;
            }
            s_storageAskedAt[point] = Time.time;
            if (VillageSite.AddStorage(point))
            {
                NpcManager.Instance.StorageRoomsAsked++;
                Jotunn.Logger.LogInfo($"[stockpile] chests full at {Simulation.Anchors.Fmt(point)} and no room for another: the builders get one more storage room to build");
            }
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
