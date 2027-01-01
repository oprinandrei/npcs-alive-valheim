using System.Collections.Generic;
using NpcsAlive.Village;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// A village plan with what is built of it. A piece counts as built when a piece of the same prefab stands
    /// within 0.3 m of its spot, whoever built it; a piece destroyed later is simply not built any more, so it goes
    /// back in the queue. Checked against the loaded pieces every few seconds; one instance per village, shared by
    /// its builders.
    /// </summary>
    internal sealed class VillageProgress
    {
        private const float RefreshSeconds = 4f;
        private const float Match = 0.3f;

        /// <summary>One plan piece in world space.</summary>
        internal struct Item
        {
            public int Building;
            public PieceSpec Spec;
            public Vector3 Pos;
            public Quaternion Rot;
        }

        private static readonly Dictionary<Vector3, VillageProgress> s_villages = new Dictionary<Vector3, VillageProgress>();

        public readonly VillagePlan Plan;
        public readonly Vector3 Center;
        public readonly List<Item> Items = new List<Item>();
        private readonly bool[] _built;
        /// <summary>Items of building b are _first[b] up to _first[b + 1].</summary>
        private readonly int[] _first;
        /// <summary>Pieces that broke right after placing; not tried again until the server restarts.</summary>
        private readonly HashSet<int> _failed = new HashSet<int>();
        /// <summary>Piece index → builder working on it, so two builders take different pieces.</summary>
        private readonly Dictionary<int, ZDOID> _claims = new Dictionary<int, ZDOID>();
        private float _nextRefresh;

        public int BuiltCount { get; private set; }
        /// <summary>Every building finished (a replaced one counts once its replacement is).</summary>
        public bool Complete
        {
            get
            {
                for (int b = 0; b < Plan.Buildings.Count; b++)
                {
                    if (!BuildingDone(b))
                    {
                        return false;
                    }
                }
                return true;
            }
        }
        public int FailedCount => _failed.Count;

        private VillageProgress(Vector3 center)
        {
            Center = center;
            Plan = VillageSite.PlanAt(center);
            _first = new int[Plan.Buildings.Count + 1];
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                _first[b] = Items.Count;
                PlannedBuilding pb = Plan.Buildings[b];
                var origin = new Vector3(pb.X, pb.Y, pb.Z);
                foreach (PieceSpec s in pb.Pieces)
                {
                    VillageBuild.ToWorld(s, origin, pb.Yaw, out Vector3 pos, out Quaternion rot);
                    Items.Add(new Item { Building = b, Spec = s, Pos = pos, Rot = rot });
                }
            }
            _first[Plan.Buildings.Count] = Items.Count;
            _built = new bool[Items.Count];
            _roadDone = new bool[Plan.Roads.Count];
            _started = new bool[Plan.Buildings.Count];
            _reused = new bool[Items.Count];
            for (int u = 0; u < Plan.Buildings.Count; u++)
            {
                int old = Plan.Buildings[u].Replaces;
                if (old < 0)
                {
                    continue;
                }
                // Pieces of the old house the new one has at the same spot stay up.
                for (int i = _first[old]; i < _first[old + 1]; i++)
                {
                    for (int k = _first[u]; k < _first[u + 1]; k++)
                    {
                        if (Items[k].Spec.Prefab == Items[i].Spec.Prefab && (Items[k].Pos - Items[i].Pos).sqrMagnitude < Match * Match)
                        {
                            _reused[i] = true;
                            break;
                        }
                    }
                }
            }
            if (VillageSite.FindMarker(center, out ZDO marker))
            {
                byte[] up = marker.GetByteArray(RebuiltVar);
                for (int b = 0; up != null && b < _started.Length && b / 8 < up.Length; b++)
                {
                    _started[b] = Plan.Buildings[b].Replaces >= 0 && (up[b / 8] & (1 << (b % 8))) != 0;
                }
                byte[] bits = marker.GetByteArray(RoadsVar);
                for (int i = 0; bits != null && i < _roadDone.Length && i / 8 < bits.Length; i++)
                {
                    _roadDone[i] = (bits[i / 8] & (1 << (i % 8))) != 0;
                }
            }
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                PlannedBuilding pb = Plan.Buildings[b];
                var points = new List<Vector3>();
                if (pb.Level)
                {
                    Quaternion rot = Quaternion.Euler(0f, pb.Yaw, 0f);
                    foreach ((float x, float z) in VillageLayout.LevelPoints(pb.W, pb.D))
                    {
                        Vector3 w = new Vector3(pb.X, pb.Y - 0.05f, pb.Z) + rot * new Vector3(x, 0f, z);
                        points.Add(w);
                    }
                }
                _levelPoints.Add(points);
                _levelled.Add(new int[points.Count]);
            }
            // Each building's ground: the cells its pieces cover, with a margin.
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                _buildingCells.Add(new HashSet<long>());
            }
            foreach (Item it in Items)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        _buildingCells[it.Building].Add(Cell(it.Pos.x + dx * 1.5f, it.Pos.z + dz * 1.5f));
                    }
                }
            }
        }

        /// <summary>The village whose centre is the anchor point of the zone around <paramref name="anyPoint"/>.</summary>
        /// <summary>The village of this zone if a builder or na_village has planned it; does not plan one.</summary>
        public static bool TryGet(Vector3 anyPoint, out VillageProgress v)
        {
            Vector3 c = ZoneSystem.GetZonePos(ZoneSystem.GetZone(anyPoint));
            if (s_villages.TryGetValue(c, out v))
            {
                v.RefreshIfDue();
                return true;
            }
            return false;
        }

        private readonly List<HashSet<long>> _buildingCells = new List<HashSet<long>>();
        private readonly Dictionary<int, (float time, bool clear)> _clearCache = new Dictionary<int, (float, bool)>();

        private static readonly WorldScan.Kind[] s_obstacles = { WorldScan.Kind.Tree, WorldScan.Kind.Log, WorldScan.Kind.Stump, WorldScan.Kind.Rock };

        /// <summary>
        /// Whether building <paramref name="b"/>'s ground is free of trees, logs, stumps and rocks, so it is built on
        /// clean ground. Rechecked every 2 seconds.
        /// </summary>
        public bool PlotClear(int b)
        {
            if (_clearCache.TryGetValue(b, out (float time, bool clear) c) && Time.time - c.time < 2f)
            {
                return c.clear;
            }
            HashSet<long> cells = _buildingCells[b];
            PlannedBuilding pb = Plan.Buildings[b];
            // The palisade is planned around the centre; its pieces lie on a ring of the village radius.
            var center = new Vector3(pb.X, 0f, pb.Z);
            float r = pb.Name == "palisade" ? Plan.Radius + 3f : 16f;
            bool clear = true;
            foreach (WorldScan.Kind k in s_obstacles)
            {
                if (WorldScan.Any(k, center, r, e => cells.Contains(Cell(e.Component.transform.position.x, e.Component.transform.position.z))))
                {
                    clear = false;
                    break;
                }
            }
            _clearCache[b] = (Time.time, clear);
            return clear;
        }

        /// <summary>2 m cells covered by unbuilt pieces of the plan, filled on refresh.</summary>
        private readonly HashSet<long> _plot = new HashSet<long>();

        private static long Cell(float x, float z) => ((long)Mathf.FloorToInt(x / 2f) << 32) ^ (uint)Mathf.FloorToInt(z / 2f);

        /// <summary>Whether <paramref name="p"/> is within about 2 m of a piece the village still has to build.</summary>
        public bool InPlot(Vector3 p) => _plot.Contains(Cell(p.x, p.z));

        /// <summary>World centre of the storage building once its first chest stands, for the stockpile.</summary>
        public bool StorageCenter(out Vector3 center)
        {
            List<Vector3> all = StorageCenters();
            center = all.Count > 0 ? all[0] : Vector3.zero;
            return all.Count > 0;
        }

        /// <summary>Centres of the storage rooms with at least one chest built: their chests are the stockpile's too.</summary>
        public List<Vector3> StorageCenters()
        {
            var list = new List<Vector3>();
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                if (!Plan.Buildings[b].Name.StartsWith("storage"))
                {
                    continue;
                }
                for (int i = 0; i < Items.Count; i++)
                {
                    if (Items[i].Building == b && Items[i].Spec.Prefab == "piece_chest_wood" && _built[i])
                    {
                        PlannedBuilding pb = Plan.Buildings[b];
                        list.Add(new Vector3(pb.X, pb.Y, pb.Z));
                        break;
                    }
                }
            }
            return list;
        }

        /// <summary>Whether a planned storage room is still to be built (or finished).</summary>
        public bool StorageUnbuilt()
        {
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                if (Plan.Buildings[b].Name.StartsWith("storage") && !BuildingDone(b) && !Retired(b))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether <paramref name="p"/> is on a planned building's plot or a road, where a chest would be in the way.</summary>
        public bool InTheWay(Vector3 p, float margin)
        {
            foreach (PlannedBuilding pb in Plan.Buildings)
            {
                if (pb.W <= 0 || pb.Name == "defences" || pb.Name.StartsWith("palisade"))
                {
                    continue;
                }
                float r = Mathf.Max(pb.W, pb.D) * BuildingGenerator.Module * 0.5f * 1.2f + margin;
                if (WorldScan.FlatSqr(p, new Vector3(pb.X, 0f, pb.Z)) < r * r)
                {
                    return true;
                }
            }
            foreach (RoadPoint rp in Plan.Roads)
            {
                if (WorldScan.FlatSqr(p, new Vector3(rp.X, 0f, rp.Z)) < (1.5f + margin) * (1.5f + margin))
                {
                    return true;
                }
            }
            return false;
        }

        public static VillageProgress For(Vector3 anyPoint)
        {
            Vector3 c = ZoneSystem.GetZonePos(ZoneSystem.GetZone(anyPoint));
            if (!s_villages.TryGetValue(c, out VillageProgress v))
            {
                v = new VillageProgress(c);
                s_villages[c] = v;
                Jotunn.Logger.LogInfo($"[village] {VillageSite.Summary(v.Plan)}");
            }
            else if (Time.time >= v._nextPopulationCheck)
            {
                // More villagers than the plan was made for: plan again. Buildings are appended, so the ones
                // already planned (and built) stay where they are, unless the palisade had to grow.
                v._nextPopulationCheck = Time.time + 10f;
                int pop = VillageSite.Population(c);
                if (pop > v.Plan.Population || VillageSite.ExtraStorage(c) > v.Plan.ExtraStorage)
                {
                    var grown = new VillageProgress(c);
                    s_villages[c] = grown;
                    VillageSite.SavePopulation(c, pop);
                    Jotunn.Logger.LogInfo($"[village] population {v.Plan.Population} -> {pop}, extra storage rooms {v.Plan.ExtraStorage} -> {grown.Plan.ExtraStorage}, planned again: {VillageSite.Summary(grown.Plan)}");
                    v = grown;
                }
            }
            v.RefreshIfDue();
            return v;
        }

        private float _nextPopulationCheck;

        private readonly List<List<Vector3>> _levelPoints = new List<List<Vector3>>();
        /// <summary>Passes made at each point; vanilla levelling moves the ground at most 1 m per pass.</summary>
        private readonly List<int[]> _levelled = new List<int[]>();
        private const int LevelPasses = 3;

        /// <summary>
        /// The next point of building <paramref name="b"/>'s ground still to level, or false when it is level. A point
        /// counts as level when the ground is within 0.15 m of the target, so levelled ground stays done after a restart.
        /// Nothing is levelled once the building has pieces standing.
        /// </summary>
        public bool NextLevelPoint(int b, out int index, out Vector3 point)
        {
            List<Vector3> points = _levelPoints[b];
            int[] passes = _levelled[b];
            for (int i = 0; i < points.Count; i++)
            {
                if (passes[i] >= LevelPasses)
                {
                    continue;
                }
                Vector3 p = points[i];
                if (Mathf.Abs(ZoneSystem.instance.GetGroundHeight(p) - p.y) < 0.15f)
                {
                    passes[i] = LevelPasses;
                    continue;
                }
                index = i;
                point = p;
                return true;
            }
            index = -1;
            point = default;
            return false;
        }

        public void MarkLevelled(int b, int index) => _levelled[b][index]++;

        public bool HasStanding(int b)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].Building == b && _built[i])
                {
                    return true;
                }
            }
            return false;
        }

        public bool IsBuilt(int i) => _built[i];

        public void MarkBuilt(int i)
        {
            if (!_built[i])
            {
                _built[i] = true;
                BuiltCount++;
            }
        }

        public void MarkFailed(int i) => _failed.Add(i);

        public void RefreshIfDue()
        {
            if (Time.time < _nextRefresh || ZNetScene.instance == null)
            {
                return;
            }
            _nextRefresh = Time.time + RefreshSeconds;
            // Loaded pieces near the village, by prefab.
            float r = Plan.Radius + 10f;
            var byPrefab = new Dictionary<string, List<(Vector3, WearNTear)>>();
            var damaged = _damaged;
            damaged.Clear();
            // Vanilla's list of every loaded building piece: far shorter than all instances.
            foreach (WearNTear wnt in WearNTear.s_allInstances)
            {
                if (wnt == null)
                {
                    continue;
                }
                Vector3 p = wnt.transform.position;
                if (WorldScan.FlatSqr(p, Center) > r * r)
                {
                    continue;
                }
                if (wnt.GetHealthPercentage() < Config.RepairBelowHealth.Value)
                {
                    damaged.Add(wnt);
                }
                string name = WorldScan.PrefabName(wnt.gameObject);
                if (!byPrefab.TryGetValue(name, out List<(Vector3, WearNTear)> list))
                {
                    byPrefab[name] = list = new List<(Vector3, WearNTear)>();
                }
                list.Add((p, wnt));
            }
            int built = 0;
            _standing.Clear();
            for (int i = 0; i < Items.Count; i++)
            {
                _built[i] = false;
                if (byPrefab.TryGetValue(Items[i].Spec.Prefab, out List<(Vector3 pos, WearNTear wnt)> list))
                {
                    foreach ((Vector3 p, WearNTear wnt) in list)
                    {
                        if ((p - Items[i].Pos).sqrMagnitude < Match * Match)
                        {
                            _built[i] = true;
                            _standing[i] = wnt;
                            built++;
                            break;
                        }
                    }
                }
            }
            BuiltCount = built;
            // What the rest of the plan still costs, for the gatherers' stock targets; and where it goes.
            _remaining.Clear();
            _soon.Clear();
            _plot.Clear();
            int soonLeft = Config.DemandPieces.Value;
            var retired = new bool[Plan.Buildings.Count];
            for (int b = 0; b < retired.Length; b++)
            {
                retired[b] = Retired(b);
            }
            for (int i = 0; i < Items.Count; i++)
            {
                if (_built[i] || _failed.Contains(i) || retired[Items[i].Building])
                {
                    continue;
                }
                Vector3 ip = Items[i].Pos;
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        _plot.Add(Cell(ip.x + dx * 1.5f, ip.z + dz * 1.5f));
                    }
                }
                bool soon = soonLeft-- > 0;
                foreach (KeyValuePair<string, int> kv in Builder.Cost(Items[i].Spec.Prefab))
                {
                    _remaining.TryGetValue(kv.Key, out int n);
                    _remaining[kv.Key] = n + kv.Value;
                    if (soon)
                    {
                        _soon.TryGetValue(kv.Key, out int m);
                        _soon[kv.Key] = m + kv.Value;
                    }
                }
            }
            AddRoadNeeds();
        }

        private void AddRoadNeeds()
        {
            if (!Config.BuildRoads.Value)
            {
                return;
            }
            int paved = 0;
            for (int i = 0; i < _roadDone.Length; i++)
            {
                if (!_roadDone[i] && Plan.Roads[i].Paved)
                {
                    paved++;
                }
            }
            foreach (KeyValuePair<string, int> kv in Terrain.RoadCost(true))
            {
                _remaining.TryGetValue(kv.Key, out int n);
                _remaining[kv.Key] = n + kv.Value * paved;
            }
        }

        /// <summary>Damaged pieces in the village (any piece, also players'), from the last refresh.</summary>
        private readonly List<WearNTear> _damaged = new List<WearNTear>();
        private readonly HashSet<WearNTear> _repairClaims = new HashSet<WearNTear>();

        /// <summary>The most damaged piece no other builder is repairing, or null.</summary>
        public WearNTear NextRepair()
        {
            WearNTear best = null;
            float worst = float.MaxValue;
            foreach (WearNTear w in _damaged)
            {
                if (w == null || _repairClaims.Contains(w))
                {
                    continue;
                }
                float h = w.GetHealthPercentage();
                if (h < Config.RepairBelowHealth.Value && h < worst)
                {
                    worst = h;
                    best = w;
                }
            }
            return best;
        }

        public void ClaimRepair(WearNTear w) => _repairClaims.Add(w);

        public void ReleaseRepair(WearNTear w)
        {
            _repairClaims.Remove(w);
            _damaged.Remove(w);
        }

        public int DamagedCount => _damaged.Count;

        private readonly Dictionary<string, int> _remaining = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _soon = new Dictionary<string, int>();

        /// <summary>
        /// Materials the builders need for their next pieces (the next DemandPieces unbuilt pieces in build order),
        /// by item prefab: what gatherers should bring first.
        /// </summary>
        public IReadOnlyDictionary<string, int> Soon => _soon;

        /// <summary>Materials the unbuilt part of every known village still needs.</summary>
        public static int RemainingNeed(string resource)
        {
            int n = 0;
            foreach (VillageProgress v in s_villages.Values)
            {
                v._remaining.TryGetValue(resource, out int r);
                n += r;
            }
            return n;
        }

        public const string RoadsVar = "na_village_roads";
        public const string RebuiltVar = "na_village_rebuilt";
        /// <summary>Replacement buildings begun: from then on the old building is taken down, not rebuilt. Saved on the workbench.</summary>
        private readonly bool[] _started;
        /// <summary>Pieces of a replaced building that its replacement keeps.</summary>
        private readonly bool[] _reused;
        /// <summary>The standing piece of each built item, from the last refresh.</summary>
        private readonly Dictionary<int, WearNTear> _standing = new Dictionary<int, WearNTear>();

        /// <summary>Building <paramref name="b"/> is being or has been replaced.</summary>
        public bool Retired(int b)
        {
            for (int u = 0; u < Plan.Buildings.Count; u++)
            {
                if (Plan.Buildings[u].Replaces == b && _started[u])
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// A replacement may start once every other building stands, with at most UpgradesAtOnce under way.
        /// </summary>
        private bool CanStartReplacement()
        {
            if (!Config.UpgradeHouses.Value)
            {
                return false;
            }
            int underway = 0;
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                bool replacement = Plan.Buildings[b].Replaces >= 0;
                if (replacement && _started[b] && !BuildingDone(b))
                {
                    underway++;
                }
                else if (!replacement && !BuildingDone(b))
                {
                    return false;
                }
            }
            return underway < Config.UpgradesAtOnce.Value;
        }

        private void StartReplacement(int u)
        {
            _started[u] = true;
            Jotunn.Logger.LogInfo($"[village] replacing {Plan.Buildings[Plan.Buildings[u].Replaces].Name} with {Plan.Buildings[u].Style}");
            if (VillageSite.FindMarker(Center, out ZDO marker))
            {
                var bits = new byte[(_started.Length + 7) / 8];
                for (int k = 0; k < _started.Length; k++)
                {
                    if (_started[k])
                    {
                        bits[k / 8] |= (byte)(1 << (k % 8));
                    }
                }
                if (!marker.IsOwner())
                {
                    marker.SetOwner(ZDOMan.GetSessionID());
                }
                marker.Set(RebuiltVar, bits);
            }
        }

        /// <summary>Pieces still to take down before building <paramref name="u"/> (a replacement) can start.</summary>
        private bool OldStanding(int u)
        {
            int old = Plan.Buildings[u].Replaces;
            for (int i = _first[old]; i < _first[old + 1]; i++)
            {
                if (_built[i] && !_reused[i])
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The next piece of an old building to take down for its replacement, last-built first (furniture, roof,
        /// walls, floor), not taken by another builder; -1 when none.
        /// </summary>
        public int NextDemolish(ZDOID builder)
        {
            for (int u = 0; u < Plan.Buildings.Count; u++)
            {
                int old = Plan.Buildings[u].Replaces;
                if (old < 0 || !_started[u])
                {
                    continue;
                }
                for (int i = _first[old + 1] - 1; i >= _first[old]; i--)
                {
                    if (_built[i] && !_reused[i] && _standing.ContainsKey(i)
                        && !(_claims.TryGetValue(i, out ZDOID who) && who != builder))
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        public WearNTear Standing(int i) => _standing.TryGetValue(i, out WearNTear w) ? w : null;

        public void MarkRemoved(int i)
        {
            if (_built[i])
            {
                _built[i] = false;
                BuiltCount--;
            }
            _standing.Remove(i);
        }
        /// <summary>Road steps made, saved as a bitset on the workbench (terrain paint has no object to find).</summary>
        private readonly bool[] _roadDone;
        private readonly Dictionary<int, ZDOID> _roadClaims = new Dictionary<int, ZDOID>();

        public int RoadsDone
        {
            get
            {
                int n = 0;
                foreach (bool d in _roadDone)
                {
                    if (d)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        /// <summary>Every piece of building <paramref name="b"/> is built or given up on.</summary>
        public bool BuildingDone(int b)
        {
            if (Retired(b))
            {
                return true;
            }
            if (Plan.Buildings[b].Replaces >= 0 && !_started[b] && !Config.UpgradeHouses.Value)
            {
                // Replacements switched off: nothing to do here.
                return true;
            }
            if (Plan.Buildings[b].Replaces >= 0 && !_started[b])
            {
                return false;
            }
            for (int i = _first[b]; i < _first[b + 1]; i++)
            {
                if (!_built[i] && !_failed.Contains(i))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// The first road step to make whose building is finished and no other builder has taken; with
        /// <paramref name="paved"/> false, paths only (no stone at hand). -1 when none.
        /// </summary>
        public int NextRoad(ZDOID builder, bool paved)
        {
            if (!Config.BuildRoads.Value)
            {
                return -1;
            }
            var done = new Dictionary<int, bool>();
            for (int i = 0; i < _roadDone.Length; i++)
            {
                RoadPoint r = Plan.Roads[i];
                if (_roadDone[i] || (r.Paved && !paved) || (_roadClaims.TryGetValue(i, out ZDOID who) && who != builder))
                {
                    continue;
                }
                if (!done.TryGetValue(r.Building, out bool ok))
                {
                    done[r.Building] = ok = BuildingDone(r.Building);
                }
                if (ok)
                {
                    return i;
                }
            }
            return -1;
        }

        public Vector3 RoadPos(int i) => new Vector3(Plan.Roads[i].X, 0f, Plan.Roads[i].Z);

        public void ClaimRoad(int i, ZDOID builder)
        {
            ReleaseRoad(builder);
            _roadClaims[i] = builder;
        }

        public void ReleaseRoad(ZDOID builder)
        {
            var mine = new List<int>();
            foreach (KeyValuePair<int, ZDOID> kv in _roadClaims)
            {
                if (kv.Value == builder)
                {
                    mine.Add(kv.Key);
                }
            }
            foreach (int i in mine)
            {
                _roadClaims.Remove(i);
            }
        }

        public void MarkRoad(int i)
        {
            _roadDone[i] = true;
            if (VillageSite.FindMarker(Center, out ZDO marker))
            {
                var bits = new byte[(_roadDone.Length + 7) / 8];
                for (int k = 0; k < _roadDone.Length; k++)
                {
                    if (_roadDone[k])
                    {
                        bits[k / 8] |= (byte)(1 << (k % 8));
                    }
                }
                if (!marker.IsOwner())
                {
                    marker.SetOwner(ZDOMan.GetSessionID());
                }
                marker.Set(RoadsVar, bits);
            }
        }

        /// <summary>Builder → the building it works on and when it last took a piece there.</summary>
        private readonly Dictionary<ZDOID, (int building, float time)> _working = new Dictionary<ZDOID, (int, float)>();
        private const float WorkingSeconds = 60f;

        /// <summary>
        /// The next piece for this builder. Builders spread over the buildings: each keeps to its building until it
        /// is done, then takes the first building in plan order (workbench first) that no other builder is on;
        /// only when every open building has someone does it help on one. Pieces go in build order within a
        /// building; never one that is built, failed, or taken by another builder. Only of
        /// <paramref name="onlyBuilding"/> when given. -1 when nothing can be built now.
        /// </summary>
        public int Next(ZDOID builder, string onlyBuilding = null)
        {
            if (_working.TryGetValue(builder, out (int building, float time) mine) && IsNamed(mine.building, onlyBuilding))
            {
                int own = FirstOpen(mine.building, builder);
                if (own >= 0)
                {
                    _working[builder] = (mine.building, Time.time);
                    return own;
                }
            }
            var busy = new HashSet<int>();
            foreach (KeyValuePair<ZDOID, (int building, float time)> kv in _working)
            {
                if (kv.Key != builder && Time.time - kv.Value.time < WorkingSeconds)
                {
                    busy.Add(kv.Value.building);
                }
            }
            int shared = -1;
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                if (!IsNamed(b, onlyBuilding))
                {
                    continue;
                }
                int i = FirstOpen(b, builder);
                if (i < 0)
                {
                    continue;
                }
                if (!busy.Contains(b))
                {
                    _working[builder] = (b, Time.time);
                    return i;
                }
                if (shared < 0)
                {
                    shared = i;
                }
            }
            if (shared >= 0)
            {
                _working[builder] = (Items[shared].Building, Time.time);
            }
            return shared;
        }

        private bool IsNamed(int b, string building) => building == null || Plan.Buildings[b].Name == building;

        /// <summary>Whether a building of this name still has pieces to build.</summary>
        public bool HasUnbuilt(string building)
        {
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                if (Plan.Buildings[b].Name == building && !BuildingDone(b))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>First piece of building <paramref name="b"/> this builder can take, in build order, or -1.</summary>
        private int FirstOpen(int b, ZDOID builder)
        {
            if (Retired(b))
            {
                return -1;
            }
            if (Plan.Buildings[b].Replaces >= 0)
            {
                if (!_started[b])
                {
                    if (!CanStartReplacement())
                    {
                        return -1;
                    }
                    StartReplacement(b);
                }
                if (OldStanding(b))
                {
                    // Builders take the old house down first (NextDemolish).
                    return -1;
                }
            }
            if (!PlotClear(b))
            {
                // Only on clean ground: a plot that still has trees, stumps or rocks waits for clearing.
                return -1;
            }
            for (int i = _first[b]; i < _first[b + 1]; i++)
            {
                if (_built[i] || _failed.Contains(i))
                {
                    continue;
                }
                if (_claims.TryGetValue(i, out ZDOID who) && who != builder)
                {
                    continue;
                }
                return i;
            }
            return -1;
        }

        /// <summary>Up to <paramref name="max"/> pieces from <paramref name="first"/> on that are still to build, for fetching their materials in one trip.</summary>
        public IEnumerable<int> Upcoming(int first, int max, ZDOID builder)
        {
            int n = 0;
            int end = _first[Items[first].Building + 1];
            for (int i = first; i < end && n < max; i++)
            {
                if (_built[i] || _failed.Contains(i) || (_claims.TryGetValue(i, out ZDOID who) && who != builder))
                {
                    continue;
                }
                n++;
                yield return i;
            }
        }

        public void Claim(int i, ZDOID builder)
        {
            Release(builder);
            _claims[i] = builder;
        }

        public void Release(ZDOID builder)
        {
            var mine = new List<int>();
            foreach (KeyValuePair<int, ZDOID> kv in _claims)
            {
                if (kv.Value == builder)
                {
                    mine.Add(kv.Key);
                }
            }
            foreach (int i in mine)
            {
                _claims.Remove(i);
            }
        }

        /// <summary>A builder that is gone, moved or has other work: frees its pieces, road step and building.</summary>
        public void Leave(ZDOID builder)
        {
            Release(builder);
            ReleaseRoad(builder);
            _working.Remove(builder);
        }

        /// <summary>"workbench 25/25, storage 10/53, ..." for na_village.</summary>
        public string ProgressText()
        {
            var built = new int[Plan.Buildings.Count];
            var total = new int[Plan.Buildings.Count];
            for (int i = 0; i < Items.Count; i++)
            {
                total[Items[i].Building]++;
                if (_built[i])
                {
                    built[Items[i].Building]++;
                }
            }
            var parts = new List<string>();
            for (int b = 0; b < built.Length; b++)
            {
                PlannedBuilding pb = Plan.Buildings[b];
                string state = Retired(b) ? " (being replaced)" : pb.Replaces >= 0 && !_started[b] ? " (later)" : "";
                parts.Add($"{pb.Name} {built[b]}/{total[b]}{state}");
            }
            int paths = 0, pavedTotal = 0, pathsDone = 0, pavedDone = 0;
            for (int i = 0; i < _roadDone.Length; i++)
            {
                if (Plan.Roads[i].Paved) { pavedTotal++; if (_roadDone[i]) pavedDone++; }
                else { paths++; if (_roadDone[i]) pathsDone++; }
            }
            parts.Add($"paved road {pavedDone}/{pavedTotal}");
            parts.Add($"paths {pathsDone}/{paths}");
            return $"Built {BuiltCount}/{Items.Count} pieces ({FailedCount} failed, {DamagedCount} damaged): " + string.Join(", ", parts) + ".";
        }
    }
}
