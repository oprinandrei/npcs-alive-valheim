using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>One way for an NPC to get better gear: an item lying in a stockpile chest, or a recipe it can pay.</summary>
    internal sealed class GearPlan
    {
        public GearSlot Slot;
        /// <summary>Item prefab name, for the log.</summary>
        public string Prefab;
        public int Quality = 1;

        /// <summary>Set when the item is taken from a chest instead of crafted.</summary>
        public Container FromChest;
        public ItemDrop.ItemData ChestItem;

        /// <summary>Raises the quality of the owned item instead of making a new one.</summary>
        public bool Upgrade;
        public Dictionary<string, int> Cost;
        /// <summary>Null for recipes made by hand, such as the stone axe.</summary>
        public CraftingStation Station;
        public bool NeedsStation;

        /// <summary>Goes to the stockpile instead of being used by the NPC that makes it.</summary>
        public bool ToStockpile;
        /// <summary>How many the recipe makes; only stock items make more than one.</summary>
        public int Amount = 1;
        /// <summary>Who it is for, for the log; empty for the NPC itself or for stock.</summary>
        public string ForName = "";
    }

    /// <summary>
    /// Finds gear upgrades with the game's own recipes (ObjectDB): same ingredients, station and station level as for a
    /// player, paid from the stockpile chests. The ingredients being in the chests stands in for a player's knowledge
    /// of the recipe.
    /// </summary>
    internal static class Crafting
    {
        private static ObjectDB s_db;
        private static int s_recipeCount;
        private static readonly List<(Recipe recipe, GearSlot slot)> s_recipes = new List<(Recipe, GearSlot)>();
        private static string s_slotsConfig;
        private static readonly HashSet<GearSlot> s_slots = new HashSet<GearSlot>();

        public static bool IsSlotEnabled(GearSlot slot)
        {
            if (s_slotsConfig != Config.GearSlots.Value)
            {
                s_slotsConfig = Config.GearSlots.Value;
                s_slots.Clear();
                foreach (string part in s_slotsConfig.Split(','))
                {
                    if (System.Enum.TryParse(part.Trim(), true, out GearSlot parsed))
                    {
                        s_slots.Add(parsed);
                    }
                    else if (part.Trim().Length > 0)
                    {
                        Jotunn.Logger.LogWarning($"[config] unknown slot '{part.Trim()}' in GearSlots");
                    }
                }
            }
            return s_slots.Contains(slot);
        }

        /// <summary>Recipes for something NPCs can use; other mods may add recipes after ours is first asked.</summary>
        private static List<(Recipe recipe, GearSlot slot)> Recipes()
        {
            ObjectDB db = ObjectDB.instance;
            if (s_db != db || s_recipeCount != db.m_recipes.Count)
            {
                s_db = db;
                s_recipeCount = db.m_recipes.Count;
                s_recipes.Clear();
                foreach (Recipe r in db.m_recipes)
                {
                    if (r != null && r.m_enabled && !r.m_requireOnlyOneIngredient && r.m_item != null
                        && string.IsNullOrEmpty(r.m_item.m_itemData.m_shared.m_dlc)
                        && Gear.TrySlot(r.m_item.m_itemData, out GearSlot slot))
                    {
                        s_recipes.Add((r, slot));
                    }
                }
            }
            return s_recipes;
        }

        /// <summary>
        /// The best improvement available now, slot by slot with tools first, or null. Items already in a chest go before
        /// crafting a new one.
        /// </summary>
        public static GearPlan Find(Gear gear, Vector3 stockpile, Vector3 from)
        {
            GearPlan plan = FindInChests(gear, stockpile);
            if (plan != null || !Config.CraftGear.Value)
            {
                return plan;
            }
            List<CraftingStation> stations = UsableStations(stockpile);
            // Where a crafter lives, it makes the new things; everyone still upgrades their own.
            bool makeNew = !NpcManager.Instance.HasRole(stockpile, Crafter.RoleName);
            Dictionary<string, int> wish = null;
            foreach (GearSlot slot in System.Enum.GetValues(typeof(GearSlot)))
            {
                plan = IsSlotEnabled(slot) ? Best(gear, slot, stations, stockpile, from, makeNew, true, ref wish) : null;
                if (plan != null)
                {
                    return plan;
                }
            }
            return null;
        }

        /// <summary>
        /// The best thing to craft or upgrade for one slot of one NPC, or null. When the stockpile cannot pay for any
        /// improvement but what it lacks can be gathered here, that cost is put in <paramref name="wish"/>.
        /// </summary>
        private static GearPlan Best(Gear gear, GearSlot slot, List<CraftingStation> stations, Vector3 stockpile, Vector3 from,
            bool makeNew, bool upgrades, ref Dictionary<string, int> wish)
        {
            GearPlan plan = null;
            Dictionary<string, int> lacking = null;
            float bestLacking = 0f;
            float best = gear.CurrentScore(slot) + 0.01f;
            ItemDrop.ItemData owned = gear.Owned(slot);
            foreach ((Recipe r, GearSlot s) in Recipes())
            {
                if (s != slot)
                {
                    continue;
                }
                string prefab = r.m_item.gameObject.name;
                bool upgrade = upgrades && owned != null && Gear.Name(owned) == prefab;
                if (!upgrade && !makeNew)
                {
                    continue;
                }
                int quality = upgrade ? owned.m_quality + 1 : 1;
                if (upgrade ? quality > r.m_item.m_itemData.m_shared.m_maxQuality : r.m_noCraftOnlyUpgrade)
                {
                    continue;
                }
                float score = Gear.Score(slot, r.m_item.m_itemData, quality);
                if (score <= best)
                {
                    continue;
                }
                CraftingStation needed = r.GetRequiredStation(quality);
                CraftingStation station = null;
                if (needed != null)
                {
                    station = Nearest(stations, needed.m_name, r.GetRequiredStationLevel(quality), from);
                    if (station == null)
                    {
                        continue;
                    }
                }
                Dictionary<string, int> cost = Cost(r, quality);
                bool tool = slot == GearSlot.Axe || slot == GearSlot.Pickaxe;
                if (cost.Count == 0)
                {
                    continue;
                }
                if (!CanAfford(cost, stockpile, tool))
                {
                    if (score > bestLacking && CanGather(cost, stockpile))
                    {
                        bestLacking = score;
                        lacking = cost;
                    }
                    continue;
                }
                best = score;
                plan = new GearPlan
                {
                    Slot = slot, Prefab = prefab, Quality = quality, Upgrade = upgrade, Cost = cost,
                    Station = station, NeedsStation = needed != null,
                };
            }
            if (plan == null && wish == null)
            {
                wish = lacking;
            }
            return plan;
        }

        /// <summary>Who is getting what made, until when, so two crafters do not make the same thing.</summary>
        private static readonly Dictionary<(ZDOID, GearSlot), float> s_orders = new Dictionary<(ZDOID, GearSlot), float>();

        /// <summary>
        /// The crafter's next work: tools for everyone in the village, then clothes, then the items to keep in stock.
        /// New things for others go to the stockpile, where they find them; things already waiting there count.
        /// </summary>
        public static GearPlan FindOrder(ZDOID crafter, INpcBody body, Vector3 stockpile)
        {
            GearPlan plan;
            List<CraftingStation> stations = UsableStations(stockpile);
            Dictionary<string, int> wish = null;
            if (Config.CraftGear.Value)
            {
                var waiting = new List<ItemDrop.ItemData>();
                foreach (Container c in Stockpile.ChestsAt(stockpile))
                {
                    if (Stockpile.IsUsable(c))
                    {
                        waiting.AddRange(c.GetInventory().GetAllItems());
                    }
                }
                List<INpcRole> villagers = NpcManager.Instance.Villagers(stockpile);
                // Things waiting in the chests are for the others first; the crafter takes only what is left over.
                villagers.Sort((a, b) => (a.Id == crafter).CompareTo(b.Id == crafter));
                var without = new List<INpcRole>();
                foreach (GearSlot slot in System.Enum.GetValues(typeof(GearSlot)))
                {
                    if (!IsSlotEnabled(slot))
                    {
                        continue;
                    }
                    without.Clear();
                    foreach (INpcRole v in villagers)
                    {
                        int found = waiting.FindIndex(i => v.Body.Gear.IsBetter(i, out GearSlot s) && s == slot);
                        if (found < 0)
                        {
                            without.Add(v);
                        }
                        else if (v.Id == crafter)
                        {
                            return FindInChests(body.Gear, stockpile);
                        }
                        else
                        {
                            waiting.RemoveAt(found);
                        }
                    }
                    // Its own first: a better tool helps it gather for the rest.
                    without.Reverse();
                    foreach (INpcRole v in without)
                    {
                        bool self = v.Id == crafter;
                        if (s_orders.TryGetValue((v.Id, slot), out float until) && Time.time < until)
                        {
                            continue;
                        }
                        plan = Best(v.Body.Gear, slot, stations, stockpile, body.Position, true, self, ref wish);
                        if (plan != null)
                        {
                            s_orders[(v.Id, slot)] = Time.time + 60f;
                            plan.ToStockpile = !self;
                            plan.ForName = self ? "" : v.Name;
                            return plan;
                        }
                    }
                }
            }
            plan = FindStock(stations, stockpile, body.Position, ref wish);
            if (plan == null)
            {
                s_wanted[ZoneSystem.GetZone(stockpile)] = (Time.time + 60f, wish);
            }
            return plan;
        }

        /// <summary>The first CrafterStock item the stockpile has too few of and can pay for.</summary>
        private static GearPlan FindStock(List<CraftingStation> stations, Vector3 stockpile, Vector3 from, ref Dictionary<string, int> wish)
        {
            foreach (KeyValuePair<string, int> kv in Brain.GathererBrain.ParseTargets(Config.CrafterStock.Value))
            {
                if (Stockpile.Stock(stockpile, kv.Key) >= kv.Value)
                {
                    continue;
                }
                foreach (Recipe r in ObjectDB.instance.m_recipes)
                {
                    if (r == null || !r.m_enabled || r.m_requireOnlyOneIngredient || r.m_noCraftOnlyUpgrade || r.m_item == null
                        || r.m_item.gameObject.name != kv.Key)
                    {
                        continue;
                    }
                    CraftingStation needed = r.GetRequiredStation(1);
                    CraftingStation station = needed != null ? Nearest(stations, needed.m_name, r.GetRequiredStationLevel(1), from) : null;
                    if (needed != null && station == null)
                    {
                        continue;
                    }
                    Dictionary<string, int> cost = Cost(r, 1);
                    if (cost.Count > 0 && CanAfford(cost, stockpile, false))
                    {
                        return new GearPlan
                        {
                            Prefab = kv.Key, Cost = cost, Station = station, NeedsStation = needed != null,
                            ToStockpile = true, Amount = r.m_amount,
                        };
                    }
                    if (wish == null && cost.Count > 0 && CanGather(cost, stockpile))
                    {
                        wish = cost;
                    }
                }
            }
            return null;
        }

        /// <summary>Per stockpile, the ingredients the crafter waits for.</summary>
        private static readonly Dictionary<Vector2s, (float until, Dictionary<string, int> cost)> s_wanted =
            new Dictionary<Vector2s, (float, Dictionary<string, int>)>();

        /// <summary>Whether the crafter waits for more of a resource than the chests and this gatherer hold.</summary>
        public static bool IsWanted(Vector3 stockpile, string resource, int carried)
        {
            return s_wanted.TryGetValue(ZoneSystem.GetZone(stockpile), out (float until, Dictionary<string, int> cost) w) && w.cost != null && Time.time < w.until
                && w.cost.TryGetValue(resource, out int n) && Stockpile.Stock(stockpile, resource) + carried < n;
        }

        private static bool CanGather(Dictionary<string, int> cost, Vector3 stockpile)
        {
            foreach (KeyValuePair<string, int> kv in cost)
            {
                if (Stockpile.Stock(stockpile, kv.Key) < kv.Value && !WorldScan.HasSource(kv.Key, stockpile, Config.WorkRadius.Value))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Whether the village has a workbench NPCs can craft at.</summary>
        public static bool HasWorkbench(Vector3 stockpile)
        {
            return UsableStations(stockpile).Exists(s => WorldScan.PrefabName(s.gameObject) == "piece_workbench");
        }

        private static GearPlan FindInChests(Gear gear, Vector3 stockpile)
        {
            foreach (Container c in Stockpile.ChestsAt(stockpile))
            {
                if (!Stockpile.IsUsable(c))
                {
                    continue;
                }
                foreach (ItemDrop.ItemData item in c.GetInventory().GetAllItems())
                {
                    if (gear.IsBetter(item, out GearSlot slot))
                    {
                        return new GearPlan { Slot = slot, Prefab = Gear.Name(item), Quality = item.m_quality, FromChest = c, ChestItem = item };
                    }
                }
            }
            return null;
        }

        private static Dictionary<string, int> Cost(Recipe r, int quality)
        {
            var cost = new Dictionary<string, int>();
            foreach (Piece.Requirement req in r.m_resources)
            {
                // Upgrader resources are only for that special station, which NPCs do not use.
                int n = req.m_resItem != null && !req.m_upgraderResource ? req.GetAmount(quality) : 0;
                if (n > 0)
                {
                    cost.TryGetValue(req.m_resItem.name, out int had);
                    cost[req.m_resItem.name] = had + n;
                }
            }
            return cost;
        }

        /// <summary>Tools speed up everything else, so they may use any stock; clothing only what the builders can spare.</summary>
        private static bool CanAfford(Dictionary<string, int> cost, Vector3 stockpile, bool tool)
        {
            VillageProgress village = null;
            bool reserve = !tool && NpcManager.Instance.HasRole(stockpile, Builder.RoleName) && VillageProgress.TryGet(stockpile, out village);
            foreach (KeyValuePair<string, int> kv in cost)
            {
                int have = Stockpile.Stock(stockpile, kv.Key) - Stockpile.LooseNear(stockpile, kv.Key);
                if (reserve && village.Soon.TryGetValue(kv.Key, out int soon))
                {
                    have -= soon;
                }
                if (have < kv.Value)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Stations in the village a player could craft at. A roof and fire are needed as in vanilla, but not vanilla's
        /// 70% shelter from the sides: the village's own workbench stands under an open roof.
        /// </summary>
        private static List<CraftingStation> UsableStations(Vector3 stockpile)
        {
            var list = new List<CraftingStation>();
            float r = Config.VillageRadius.Value;
            foreach (CraftingStation s in CraftingStation.m_allStations)
            {
                if (s == null || s.m_upgrader || WorldScan.FlatSqr(s.transform.position, stockpile) > r * r
                    || (s.m_craftRequireFire && !s.m_haveFire))
                {
                    continue;
                }
                if (s.m_craftRequireRoof && s.m_roofCheckPoint != null)
                {
                    Cover.GetCoverForPoint(s.m_roofCheckPoint.position, out float _, out bool underRoof, 0.5f);
                    if (!underRoof)
                    {
                        continue;
                    }
                }
                list.Add(s);
            }
            return list;
        }

        private static CraftingStation Nearest(List<CraftingStation> stations, string name, int level, Vector3 from)
        {
            CraftingStation best = null;
            float bestD = float.MaxValue;
            foreach (CraftingStation s in stations)
            {
                float d = WorldScan.FlatSqr(s.transform.position, from);
                if (d < bestD && s.m_name == name && s.GetLevel(true) >= level)
                {
                    best = s;
                    bestD = d;
                }
            }
            return best;
        }
    }

    /// <summary>
    /// Carries out a <see cref="GearPlan"/>: walk to the chests for the item or ingredients, then to the station, work,
    /// and use the result. Ingredients taken are part of what the NPC carries, so when it fails they are delivered back.
    /// </summary>
    internal sealed class GearTask
    {
        internal enum Result
        {
            Running,
            Done,
            Failed,
        }

        /// <summary>Distance from a station's centre at which an NPC works, in metres; the workbench is 2 m wide.</summary>
        private const float StationRange = 3f;
        /// <summary>Close enough, once an NPC has been this near for CrowdedSeconds without getting right up to it.</summary>
        private const float CrowdedRange = 6f;
        private const float CrowdedSeconds = 5f;

        private readonly GearPlan _plan;
        private readonly INpcBody _body;
        private readonly Vector3 _stockpile;
        private readonly Dictionary<string, int> _carried;
        private readonly System.Action _saveCarried;
        private readonly string _maker;
        private Container _chest;
        private bool _walkingToStation;
        private bool _working;
        private float _work;
        private float _deadline;
        private float _nearFor;

        /// <summary>What happened, for the log; set when the task ends.</summary>
        public string Outcome { get; private set; } = "";

        public GearTask(GearPlan plan, INpcBody body, Vector3 stockpile, Dictionary<string, int> carried, System.Action saveCarried, string maker)
        {
            _plan = plan;
            _body = body;
            _stockpile = stockpile;
            _carried = carried;
            _saveCarried = saveCarried;
            _maker = maker;
            _work = Config.CraftSeconds.Value;
            _chest = plan.FromChest;
            if (_chest != null)
            {
                SetDeadline(_chest.transform.position);
            }
        }

        public string Describe()
        {
            string item = _plan.Prefab + (_plan.Quality > 1 ? $" quality {_plan.Quality}" : "");
            if (_plan.FromChest != null)
            {
                return $"getting {item} from a chest";
            }
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, int> kv in _plan.Cost)
            {
                sb.Append(sb.Length > 0 ? ", " : "").Append(kv.Value).Append(' ').Append(kv.Key);
            }
            if (_plan.Amount > 1)
            {
                item = _plan.Amount + " " + item;
            }
            if (_plan.ToStockpile)
            {
                item += _plan.ForName.Length > 0 ? $" for {_plan.ForName}" : " for the stockpile";
            }
            return $"{(_plan.Upgrade ? "upgrading to" : "crafting")} {item} from {sb} {(_plan.NeedsStation ? "at " + _plan.Station.name : "by hand")}";
        }

        public Result Tick(float dt)
        {
            if (_plan.FromChest != null)
            {
                return TickTakeItem(dt);
            }
            Dictionary<string, int> missing = Missing();
            if (missing.Count > 0)
            {
                return TickFetch(dt, missing);
            }
            return TickCraft(dt);
        }

        private Result TickTakeItem(float dt)
        {
            if (_chest == null || Time.time > _deadline)
            {
                return Fail("could not get to the chest");
            }
            if (!Reach(dt, _chest.transform.position, Config.ChestRange.Value))
            {
                return Result.Running;
            }
            // The chest may have reloaded meanwhile, with new item objects: look for the item again.
            ItemDrop.ItemData found = null;
            if (Stockpile.IsUsable(_chest))
            {
                foreach (ItemDrop.ItemData item in _chest.GetInventory().GetAllItems())
                {
                    if (Gear.Name(item) == _plan.Prefab && item.m_quality == _plan.Quality && _body.Gear.IsBetter(item, out GearSlot _))
                    {
                        found = item;
                        break;
                    }
                }
            }
            if (found == null)
            {
                return Fail("it was gone");
            }
            _chest.GetInventory().RemoveItem(found);
            if (!_body.Gear.Take(found, out bool _))
            {
                _chest.GetInventory().AddItem(found);
                return Fail("no room for it");
            }
            if (_plan.Slot == GearSlot.Axe || _plan.Slot == GearSlot.Pickaxe)
            {
                _body.EquipTool(_plan.Slot);
            }
            NpcManager.Instance.GearTaken++;
            Outcome = $"took {_plan.Prefab} from a chest and uses it";
            return Result.Done;
        }

        private Result TickFetch(float dt, Dictionary<string, int> missing)
        {
            if (_chest == null)
            {
                _chest = Stockpile.ChestWithAny(_stockpile, missing);
                if (_chest == null)
                {
                    return Fail("the ingredients were gone");
                }
                SetDeadline(_chest.transform.position);
            }
            if (Time.time > _deadline)
            {
                return Fail("could not get to the chest");
            }
            if (Reach(dt, _chest.transform.position, Config.ChestRange.Value))
            {
                Stockpile.Take(_stockpile, _chest, missing, _carried);
                _saveCarried();
                _chest = null;
            }
            return Result.Running;
        }

        private Result TickCraft(float dt)
        {
            if (_plan.NeedsStation && _plan.Station == null)
            {
                return Fail("the crafting station is gone");
            }
            Vector3 dest = _plan.NeedsStation ? _plan.Station.transform.position : _stockpile;
            if (!_walkingToStation)
            {
                _walkingToStation = true;
                SetDeadline(dest);
            }
            if (!_working)
            {
                float range = _plan.NeedsStation ? Mathf.Max(StationRange, _plan.Station.m_useDistance) : Config.StockpileRadius.Value;
                _working = Reach(dt, dest, range);
                if (!_working)
                {
                    return Time.time > _deadline ? Fail("could not get to the crafting station") : Result.Running;
                }
                // Once at work, being pushed about by others or an enemy does not start the walk again.
                _body.Stop();
                if (_plan.NeedsStation)
                {
                    // The station's own crafting sound and effect, as for a player.
                    Transform st = _plan.Station.transform;
                    _plan.Station.m_craftItemEffects.Create(st.position, st.rotation);
                }
            }
            _body.Face(dest);
            _body.SetCraftingAnimation(_plan.NeedsStation ? _plan.Station.m_useAnimation : 0);
            _work -= dt;
            return _work > 0f ? Result.Running : Finish();
        }

        private Result Finish()
        {
            Gear gear = _body.Gear;
            if (_plan.ToStockpile)
            {
                if (!MakeForStockpile())
                {
                    return Fail("no room for it");
                }
            }
            else if (_plan.Upgrade)
            {
                ItemDrop.ItemData owned = gear.Owned(_plan.Slot);
                if (owned == null || Gear.Name(owned) != _plan.Prefab || owned.m_quality != _plan.Quality - 1)
                {
                    return Fail("the item to upgrade changed");
                }
                gear.Upgrade(_plan.Slot, _plan.Quality);
                NpcManager.Instance.GearUpgraded++;
            }
            else
            {
                if (!gear.Make(_plan.Slot, _plan.Prefab, _plan.Quality, _maker))
                {
                    return Fail("no room for it");
                }
                NpcManager.Instance.GearCrafted++;
            }
            foreach (KeyValuePair<string, int> kv in _plan.Cost)
            {
                _carried[kv.Key] -= kv.Value;
                if (_carried[kv.Key] <= 0)
                {
                    _carried.Remove(kv.Key);
                }
            }
            _saveCarried();
            if (_plan.ToStockpile)
            {
                // It has no slot of its own to equip.
            }
            else if (_plan.Slot == GearSlot.Axe || _plan.Slot == GearSlot.Pickaxe)
            {
                _body.EquipTool(_plan.Slot);
            }
            if (_plan.NeedsStation)
            {
                Transform t = _plan.Station.transform;
                _plan.Station.m_craftItemDoneEffects.Create(t.position, t.rotation);
            }
            if (_plan.ToStockpile)
            {
                Outcome = $"crafted {_plan.Amount} {_plan.Prefab}{(_plan.ForName.Length > 0 ? " for " + _plan.ForName : "")}; taking it to the stockpile";
                return Result.Done;
            }
            Outcome = $"{(_plan.Upgrade ? "upgraded" : "crafted")} {_plan.Prefab}{(_plan.Upgrade ? $" to quality {_plan.Quality}" : "")} and uses it";
            return Result.Done;
        }

        /// <summary>Adds the result to what the crafter carries: equipment as a real item, the rest by name.</summary>
        private bool MakeForStockpile()
        {
            GameObject prefab = ObjectDB.instance.GetItemPrefab(_plan.Prefab);
            if (Gear.IsEquipment(prefab.GetComponent<ItemDrop>().m_itemData))
            {
                for (int i = 0; i < _plan.Amount; i++)
                {
                    if (_body.Gear.Loot.AddItem(_plan.Prefab, 1, _plan.Quality, 0, _maker.GetStableHashCode(), _maker, false) == null)
                    {
                        return i > 0;
                    }
                }
                _body.Gear.SaveLoot();
            }
            else
            {
                _carried.TryGetValue(_plan.Prefab, out int had);
                _carried[_plan.Prefab] = had + _plan.Amount;
            }
            NpcManager.Instance.MadeForVillage += _plan.Amount;
            return true;
        }

        private Dictionary<string, int> Missing()
        {
            var m = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> kv in _plan.Cost)
            {
                _carried.TryGetValue(kv.Key, out int n);
                if (n < kv.Value)
                {
                    m[kv.Key] = kv.Value - n;
                }
            }
            return m;
        }

        /// <summary>
        /// Walks to a place. When others stand in the way, being close to it for a few seconds is enough, so a whole
        /// village can use one chest or station.
        /// </summary>
        private bool Reach(float dt, Vector3 dest, float range)
        {
            if (_body.MoveTo(dt, dest, range))
            {
                return true;
            }
            if (WorldScan.FlatSqr(_body.Position, dest) <= CrowdedRange * CrowdedRange)
            {
                _nearFor += dt;
            }
            return _nearFor > CrowdedSeconds;
        }

        private void SetDeadline(Vector3 dest)
        {
            _nearFor = 0f;
            _deadline = Time.time + Config.MoveTimeoutSeconds.Value + Vector3.Distance(_body.Position, dest) + _work;
        }

        private Result Fail(string why)
        {
            Outcome = $"gave up on {_plan.Prefab}: {why}";
            return Result.Failed;
        }
    }
}
