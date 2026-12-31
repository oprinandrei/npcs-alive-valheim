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
        /// <summary>Pieces that broke right after placing; not tried again until the server restarts.</summary>
        private readonly HashSet<int> _failed = new HashSet<int>();
        /// <summary>Piece index → builder working on it, so two builders take different pieces.</summary>
        private readonly Dictionary<int, ZDOID> _claims = new Dictionary<int, ZDOID>();
        private float _nextRefresh;

        public int BuiltCount { get; private set; }
        /// <summary>Every piece built or given up on.</summary>
        public bool Complete => BuiltCount + _failed.Count >= Items.Count;
        public int FailedCount => _failed.Count;

        private VillageProgress(Vector3 center)
        {
            Center = center;
            Plan = VillageSite.PlanAt(center);
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                PlannedBuilding pb = Plan.Buildings[b];
                var origin = new Vector3(pb.X, pb.Y, pb.Z);
                foreach (PieceSpec s in pb.Pieces)
                {
                    VillageBuild.ToWorld(s, origin, pb.Yaw, out Vector3 pos, out Quaternion rot);
                    Items.Add(new Item { Building = b, Spec = s, Pos = pos, Rot = rot });
                }
            }
            _built = new bool[Items.Count];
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
            float r = pb.Name == "palisade" ? Config.VillageRadius.Value + 3f : 16f;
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
            for (int b = 0; b < Plan.Buildings.Count; b++)
            {
                if (Plan.Buildings[b].Name != "storage")
                {
                    continue;
                }
                for (int i = 0; i < Items.Count; i++)
                {
                    if (Items[i].Building == b && Items[i].Spec.Prefab == "piece_chest_wood" && _built[i])
                    {
                        PlannedBuilding pb = Plan.Buildings[b];
                        center = new Vector3(pb.X, pb.Y, pb.Z);
                        return true;
                    }
                }
            }
            center = Vector3.zero;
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
            v.RefreshIfDue();
            return v;
        }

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
            float r = Config.VillageRadius.Value + 10f;
            var byPrefab = new Dictionary<string, List<Vector3>>();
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
                if (!byPrefab.TryGetValue(name, out List<Vector3> list))
                {
                    byPrefab[name] = list = new List<Vector3>();
                }
                list.Add(p);
            }
            int built = 0;
            for (int i = 0; i < Items.Count; i++)
            {
                _built[i] = false;
                if (byPrefab.TryGetValue(Items[i].Spec.Prefab, out List<Vector3> list))
                {
                    foreach (Vector3 p in list)
                    {
                        if ((p - Items[i].Pos).sqrMagnitude < Match * Match)
                        {
                            _built[i] = true;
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
            for (int i = 0; i < Items.Count; i++)
            {
                if (_built[i] || _failed.Contains(i))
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

        /// <summary>
        /// The next piece to build: buildings in plan order (workbench first), each finished before the next starts,
        /// pieces in build order; not built, not failed, not taken by another builder. -1 when the village is done.
        /// </summary>
        public int Next(ZDOID builder)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (_built[i] || _failed.Contains(i))
                {
                    continue;
                }
                // Only on clean ground: a building whose plot still has trees, stumps or rocks waits for clearing.
                if (!PlotClear(Items[i].Building))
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
            for (int i = first; i < Items.Count && n < max; i++)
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
                parts.Add($"{Plan.Buildings[b].Name} {built[b]}/{total[b]}");
            }
            return $"Built {BuiltCount}/{Items.Count} pieces ({FailedCount} failed, {DamagedCount} damaged): " + string.Join(", ", parts) + ".";
        }
    }
}
