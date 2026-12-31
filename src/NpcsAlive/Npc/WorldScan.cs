using System.Collections.Generic;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Everything gatherers work on, collected from ZNetScene's instances every few seconds so NPCs do not each
    /// scan the scene: trees, logs, rocks, ground pickables, loose items and stockpile chests. Also holds claims, so
    /// two gatherers do not go for the same target.
    /// </summary>
    internal static class WorldScan
    {
        private const float RefreshSeconds = 3f;

        internal enum Kind
        {
            Tree,
            Log,
            Rock,
            Pickable,
            Item,
            /// <summary>A tree stump: only cut when it stands on a building plot.</summary>
            Stump,
            /// <summary>A chest the world generated with loot in it, such as those in ruins; never one a player built.</summary>
            LootChest,
        }

        /// <summary>Set on a world chest once NPCs emptied it: what is in it later was put there by a player.</summary>
        public const string LootedVar = "na_looted";

        internal struct Entry
        {
            public Kind Kind;
            public MonoBehaviour Component;
            /// <summary>Item prefab it yields, such as Wood or Stone.</summary>
            public string Resource;
            public int MinToolTier;
        }

        private static readonly List<Entry>[] s_lists =
        {
            new List<Entry>(), new List<Entry>(), new List<Entry>(), new List<Entry>(), new List<Entry>(), new List<Entry>(), new List<Entry>(),
        };
        /// <summary>Cell size of the position index, in metres.</summary>
        private const float CellSize = 16f;

        /// <summary>Per kind, entries by grid cell, so a search only reads the cells around one anchor.</summary>
        private static readonly Dictionary<long, List<Entry>>[] s_grids =
        {
            new Dictionary<long, List<Entry>>(), new Dictionary<long, List<Entry>>(), new Dictionary<long, List<Entry>>(),
            new Dictionary<long, List<Entry>>(), new Dictionary<long, List<Entry>>(), new Dictionary<long, List<Entry>>(), new Dictionary<long, List<Entry>>(),
        };
        private static readonly List<List<Entry>> s_cellPool = new List<List<Entry>>();
        private static readonly List<Container> s_chests = new List<Container>();
        private static readonly HashSet<string> s_items = new HashSet<string>();
        private static readonly HashSet<ItemDrop.ItemData.ItemType> s_itemTypes = new HashSet<ItemDrop.ItemData.ItemType>();
        private static readonly HashSet<string> s_pickables = new HashSet<string>();
        private static readonly HashSet<string> s_mineDrops = new HashSet<string>();
        /// <summary>Per rock prefab: the wanted item it yields, or null when it yields none.</summary>
        private static readonly Dictionary<string, string> s_rockYield = new Dictionary<string, string>();
        private static readonly Dictionary<int, ZDOID> s_claims = new Dictionary<int, ZDOID>();
        private static string s_configKey;
        private static float s_nextRefresh;

        public static int Count(Kind kind) => s_lists[(int)kind].Count;
        public static IReadOnlyList<Container> Chests => s_chests;

        /// <summary>Prefab name of an object, without Unity's "(Clone)".</summary>
        public static string PrefabName(GameObject go)
        {
            string name = go.name;
            int i = name.IndexOf('(');
            return (i > 0 ? name.Substring(0, i) : name).Trim();
        }

        public static void RefreshIfDue()
        {
            if (Time.time < s_nextRefresh || ZNetScene.instance == null)
            {
                return;
            }
            s_nextRefresh = Time.time + RefreshSeconds;
            ReadConfig();
            foreach (List<Entry> l in s_lists)
            {
                l.Clear();
            }
            foreach (Dictionary<long, List<Entry>> grid in s_grids)
            {
                foreach (List<Entry> cell in grid.Values)
                {
                    cell.Clear();
                    s_cellPool.Add(cell);
                }
                grid.Clear();
            }
            s_chests.Clear();
            string chest = Config.ChestPrefab.Value;
            foreach (ZNetView view in ZNetScene.instance.m_instances.Values)
            {
                if (view == null)
                {
                    continue;
                }
                GameObject go = view.gameObject;
                if (go.TryGetComponent(out TreeBase tree))
                {
                    Add(Kind.Tree, tree, "Wood", tree.m_minToolTier);
                }
                else if (go.TryGetComponent(out TreeLog log))
                {
                    Add(Kind.Log, log, "Wood", log.m_minToolTier);
                }
                else if (go.TryGetComponent(out ItemDrop item))
                {
                    string name = PrefabName(go);
                    if (IsWantedItem(go, item, name))
                    {
                        Add(Kind.Item, item, name, 0);
                    }
                }
                else if (go.TryGetComponent(out Pickable pick))
                {
                    // Only ones that disappear when picked: those that respawn (berries, mushrooms) are farming, later.
                    if (pick.m_itemPrefab != null && !pick.m_picked && pick.m_respawnTimeMinutes <= 0f && pick.m_hideWhenPicked == null
                        && s_pickables.Contains(PrefabName(go)))
                    {
                        Add(Kind.Pickable, pick, pick.m_itemPrefab.name, 0);
                    }
                }
                else if (go.TryGetComponent(out Container c))
                {
                    if (PrefabName(go) == chest)
                    {
                        s_chests.Add(c);
                    }
                    else if (Config.LootChests.Value && IsLootChest(c, view))
                    {
                        Add(Kind.LootChest, c, "", 0);
                    }
                }
                else
                {
                    AddRock(go);
                }
            }
        }

        /// <summary>
        /// A dropped item gatherers fetch: listed in PickupItems, or of a PickupItemTypes type (resources, food,
        /// trophies by default), or equipment (LootEquipment). Not live fish.
        /// </summary>
        private static bool IsWantedItem(GameObject go, ItemDrop item, string name)
        {
            if (s_items.Contains(name))
            {
                return true;
            }
            if (item.m_itemData == null || item.m_itemData.m_shared == null || go.GetComponent<Fish>() != null)
            {
                return false;
            }
            return s_itemTypes.Contains(item.m_itemData.m_shared.m_itemType)
                || (Config.LootEquipment.Value && !item.m_itemData.m_shared.m_questItem && Gear.IsEquipment(item.m_itemData));
        }

        private static bool IsLootChest(Container c, ZNetView view)
        {
            // Dungeon interiors are high above the ground, where no NPC can walk to.
            return c.m_defaultItems != null && c.m_defaultItems.m_drops.Count > 0
                && (c.m_piece == null || !c.m_piece.IsPlacedByPlayer())
                && c.GetInventory() != null && c.GetInventory().NrOfItems() > 0
                && view.IsValid() && !view.GetZDO().GetBool(LootedVar)
                && !Character.InInterior(c.transform.position);
        }

        private static void Add(Kind kind, MonoBehaviour c, string resource, int tier)
        {
            var e = new Entry { Kind = kind, Component = c, Resource = resource, MinToolTier = tier };
            s_lists[(int)kind].Add(e);
            Vector3 p = c.transform.position;
            long key = CellKey(Cell(p.x), Cell(p.z));
            Dictionary<long, List<Entry>> grid = s_grids[(int)kind];
            if (!grid.TryGetValue(key, out List<Entry> cell))
            {
                if (s_cellPool.Count > 0)
                {
                    cell = s_cellPool[s_cellPool.Count - 1];
                    s_cellPool.RemoveAt(s_cellPool.Count - 1);
                }
                else
                {
                    cell = new List<Entry>();
                }
                grid[key] = cell;
            }
            cell.Add(e);
        }

        private static void AddRock(GameObject go)
        {
            MonoBehaviour rock;
            int tier;
            if (go.TryGetComponent(out MineRock5 m5))
            {
                rock = m5;
                tier = m5.m_minToolTier;
            }
            else if (go.TryGetComponent(out MineRock m))
            {
                rock = m;
                tier = m.m_minToolTier;
            }
            else if (go.TryGetComponent(out Destructible d))
            {
                if (d.m_destructibleType == DestructibleType.Tree)
                {
                    // Stumps left by felled trees.
                    Add(Kind.Stump, d, "Wood", d.m_minToolTier);
                    return;
                }
                rock = d;
                tier = d.m_minToolTier;
            }
            else
            {
                return;
            }
            string prefab = PrefabName(go);
            if (!s_rockYield.TryGetValue(prefab, out string yield))
            {
                yield = RockYield(go);
                s_rockYield[prefab] = yield;
            }
            if (yield != null)
            {
                Add(Kind.Rock, rock, yield, tier);
            }
        }

        /// <summary>The first wanted item (MineDrops) a rock drops, directly or from what it breaks into.</summary>
        private static string RockYield(GameObject go)
        {
            if (go.TryGetComponent(out MineRock5 m5))
            {
                return FirstWanted(m5.m_dropItems);
            }
            if (go.TryGetComponent(out MineRock m))
            {
                return FirstWanted(m.m_dropItems);
            }
            if (go.TryGetComponent(out DropOnDestroyed dod))
            {
                string y = FirstWanted(dod.m_dropWhenDestroyed);
                if (y != null)
                {
                    return y;
                }
            }
            // Big rocks are a Destructible that breaks into a MineRock5 of smaller parts.
            if (go.TryGetComponent(out Destructible d) && d.m_spawnWhenDestroyed != null
                && d.m_spawnWhenDestroyed.TryGetComponent(out MineRock5 inner))
            {
                return FirstWanted(inner.m_dropItems);
            }
            return null;
        }

        private static string FirstWanted(DropTable table)
        {
            if (table == null)
            {
                return null;
            }
            foreach (DropTable.DropData d in table.m_drops)
            {
                if (d.m_item != null && s_mineDrops.Contains(d.m_item.name))
                {
                    return d.m_item.name;
                }
            }
            return null;
        }

        private static void ReadConfig()
        {
            string key = Config.PickupItems.Value + "|" + Config.PickupItemTypes.Value + "|" + Config.PickablePrefabs.Value + "|" + Config.MineDrops.Value;
            if (key == s_configKey)
            {
                return;
            }
            s_configKey = key;
            Fill(s_items, Config.PickupItems.Value);
            s_itemTypes.Clear();
            foreach (string t in Config.PickupItemTypes.Value.Split(','))
            {
                if (System.Enum.TryParse(t.Trim(), true, out ItemDrop.ItemData.ItemType type))
                {
                    s_itemTypes.Add(type);
                }
                else if (t.Trim().Length > 0)
                {
                    Jotunn.Logger.LogWarning($"[config] unknown item type '{t.Trim()}' in PickupItemTypes");
                }
            }
            Fill(s_pickables, Config.PickablePrefabs.Value);
            Fill(s_mineDrops, Config.MineDrops.Value);
            s_rockYield.Clear();
        }

        private static void Fill(HashSet<string> set, string csv)
        {
            set.Clear();
            foreach (string n in csv.Split(','))
            {
                if (n.Trim().Length > 0)
                {
                    set.Add(n.Trim());
                }
            }
        }

        /// <summary>
        /// The target of <paramref name="kind"/> closest to <paramref name="from"/> that lies within
        /// <paramref name="workRadius"/> of <paramref name="home"/>, that <paramref name="accept"/> allows and that no
        /// other NPC has claimed.
        /// </summary>
        /// <summary>Whether any entry of <paramref name="kind"/> within <paramref name="radius"/> of <paramref name="center"/> passes <paramref name="accept"/>, claimed or not.</summary>
        public static bool Any(Kind kind, Vector3 center, float radius, System.Func<Entry, bool> accept)
        {
            Dictionary<long, List<Entry>> grid = s_grids[(int)kind];
            int x0 = Cell(center.x - radius), x1 = Cell(center.x + radius);
            int z0 = Cell(center.z - radius), z1 = Cell(center.z + radius);
            for (int x = x0; x <= x1; x++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    if (!grid.TryGetValue(CellKey(x, z), out List<Entry> cell))
                    {
                        continue;
                    }
                    foreach (Entry e in cell)
                    {
                        if (e.Component != null && FlatSqr(e.Component.transform.position, center) <= radius * radius && accept(e))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>Whether gatherers can get <paramref name="resource"/> from something standing or lying around.</summary>
        public static bool HasSource(string resource, Vector3 center, float radius)
        {
            return Any(Kind.Tree, center, radius, e => e.Resource == resource) || Any(Kind.Log, center, radius, e => e.Resource == resource)
                || Any(Kind.Pickable, center, radius, e => e.Resource == resource) || Any(Kind.Rock, center, radius, e => e.Resource == resource);
        }

        public static bool FindClosest(Kind kind, Vector3 from, Vector3 home, float workRadius, ZDOID me,
            System.Func<Entry, bool> accept, out Entry found, out float distance)
        {
            found = default;
            distance = 0f;
            float best = float.MaxValue;
            float work = workRadius * workRadius;
            bool any = false;
            // Only the cells around home, one extra ring for items that rolled since the scan.
            Dictionary<long, List<Entry>> grid = s_grids[(int)kind];
            int x0 = Cell(home.x - workRadius) - 1, x1 = Cell(home.x + workRadius) + 1;
            int z0 = Cell(home.z - workRadius) - 1, z1 = Cell(home.z + workRadius) + 1;
            for (int x = x0; x <= x1; x++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    if (!grid.TryGetValue(CellKey(x, z), out List<Entry> cell))
                    {
                        continue;
                    }
                    foreach (Entry e in cell)
                    {
                        if (e.Component == null)
                        {
                            continue;
                        }
                        Vector3 p = e.Component.transform.position;
                        float d = (p - from).sqrMagnitude;
                        // Cheapest checks first: the claim and accept checks run only for a closer target.
                        if (d >= best || FlatSqr(p, home) > work || IsClaimedByOther(e.Component, me) || !accept(e))
                        {
                            continue;
                        }
                        best = d;
                        found = e;
                        any = true;
                    }
                }
            }
            if (any)
            {
                distance = Mathf.Sqrt(best);
            }
            return any;
        }

        /// <summary>Loose items of <paramref name="resource"/>, or of any wanted kind when null, within a radius.</summary>
        public static int CountItemsNear(Vector3 point, float radius, string resource)
        {
            int n = 0;
            float r = radius * radius;
            foreach (Entry e in s_lists[(int)Kind.Item])
            {
                if (e.Component != null && (resource == null || e.Resource == resource)
                    && FlatSqr(e.Component.transform.position, point) <= r)
                {
                    n += ((ItemDrop)e.Component).m_itemData.m_stack;
                }
            }
            return n;
        }

        /// <summary>Lists a chest placed since the last refresh, so the next delivery finds it.</summary>
        public static void AddChest(Container c)
        {
            if (c != null && !s_chests.Contains(c))
            {
                s_chests.Add(c);
            }
        }

        public static void Claim(MonoBehaviour target, ZDOID who)
        {
            if (target != null)
            {
                s_claims[target.GetInstanceID()] = who;
            }
        }

        public static void ReleaseAll(ZDOID who)
        {
            List<int> mine = null;
            foreach (KeyValuePair<int, ZDOID> kv in s_claims)
            {
                if (kv.Value == who)
                {
                    (mine ?? (mine = new List<int>())).Add(kv.Key);
                }
            }
            if (mine != null)
            {
                foreach (int id in mine)
                {
                    s_claims.Remove(id);
                }
            }
        }

        private static bool IsClaimedByOther(MonoBehaviour target, ZDOID me)
        {
            return s_claims.TryGetValue(target.GetInstanceID(), out ZDOID who) && who != me;
        }

        private static int Cell(float v) => Mathf.FloorToInt(v / CellSize);

        private static long CellKey(int x, int z) => ((long)x << 32) ^ (uint)z;

        public static float FlatSqr(Vector3 a, Vector3 b)
        {
            float x = a.x - b.x;
            float z = a.z - b.z;
            return x * x + z * z;
        }
    }
}
