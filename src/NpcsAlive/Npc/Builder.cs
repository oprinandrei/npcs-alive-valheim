using System.Collections.Generic;
using System.Text;
using NpcsAlive.Brain;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Builder role, the game side: builds its home village's plan piece by piece with a hammer, paying each
    /// piece's vanilla recipe with materials fetched from the stockpile chests.
    /// </summary>
    internal sealed class Builder : INpcRole
    {
        public const string RoleName = "builder";

        private static readonly Dictionary<string, Dictionary<string, int>> s_costs = new Dictionary<string, Dictionary<string, int>>();

        private readonly INpcBody _body;
        private readonly Vector3 _home;
        private readonly Vector3 _stockpile;
        private readonly Dictionary<string, int> _carried = new Dictionary<string, int>();
        private float _decisionTimer;
        private BuildJob _job;
        private float _jobSince;
        private float _timeout;
        private int _piece = -1;
        private float _hammer;
        private Container _chest;
        /// <summary>Seconds spent close to the chest without getting right up to it.</summary>
        private float _nearChest;
        /// <summary>The one building of the plan to work on, or null for everything: all buildings, repairs, roads and replacements.</summary>
        private readonly string _onlyBuilding;
        private Vector3 _wander;
        private bool _announcedDone;
        /// <summary>While the chests lack materials, the builder gathers them itself, as a gatherer would.</summary>
        private Gatherer _helper;
        private WearNTear _repair;
        /// <summary>Failed walks per plan piece: after two, the piece is placed from wherever the builder got to.</summary>
        private readonly Dictionary<int, int> _stuckOn = new Dictionary<int, int>();
        private VillageProgress _plannedOn;
        /// <summary>Piece of an old house being taken down for its replacement, or -1.</summary>
        private int _demolish = -1;
        /// <summary>Road step being made, or -1.</summary>
        private int _road = -1;
        /// <summary>Stone to fetch for paved road steps, when the fetch is not for pieces.</summary>
        private Dictionary<string, int> _roadWant;
        private bool _levelling;
        private int _levelBuilding, _levelIndex;
        private Vector3 _levelPoint;
        private readonly List<(float at, ZDOID id, int piece)> _checks = new List<(float, ZDOID, int)>();

        public Builder(INpcBody body, string onlyBuilding = null)
        {
            _body = body;
            _onlyBuilding = onlyBuilding;
            Id = body.Zdo.m_uid;
            Name = body.Zdo.GetString(NpcVars.Name, "");
            _home = body.Zdo.GetVec3(NpcVars.Home, body.Position);
            _stockpile = Stockpile.PointFor(_home);
            foreach (KeyValuePair<string, int> kv in GathererBrain.ParseTargets(body.Zdo.GetString(NpcVars.Carried, "")))
            {
                _carried[kv.Key] = kv.Value;
            }
            _decisionTimer = Random.Range(0f, Config.DecisionIntervalMax.Value);
            if (!_body.Equip(Config.BuilderToolPrefab.Value))
            {
                Jotunn.Logger.LogError($"[npc {Id} {Name}] could not equip '{Config.BuilderToolPrefab.Value}'");
            }
        }

        public INpcBody Body => _body;
        public ZDOID Id { get; }
        public string Name { get; }
        public string Role => RoleName;
        public string JobText => _helper != null ? "Gather" : _repair != null ? "Repair" : _levelling ? "Level" : _road >= 0 ? "Road" : _demolish >= 0 ? "TakeDown" : _job == BuildJob.Build && _piece >= 0 ? $"Build {Village.Items[_piece].Spec.Prefab}" : _job.ToString();

        public int CarriedCount
        {
            get
            {
                int n = 0;
                foreach (int v in _carried.Values)
                {
                    n += v;
                }
                return n;
            }
        }

        private VillageProgress Village => VillageProgress.For(_home);

        public void Release()
        {
            _helper?.Release();
            WorldScan.ReleaseAll(Id);
            if (VillageProgress.TryGet(_home, out VillageProgress v))
            {
                v.Leave(Id);
                if (!ReferenceEquals(_repair, null))
                {
                    v.ReleaseRepair(_repair);
                }
            }
        }

        /// <summary>A piece's vanilla recipe, by item prefab; empty with FreeBuild.</summary>
        public static Dictionary<string, int> Cost(string prefab)
        {
            if (Config.FreeBuild.Value)
            {
                return new Dictionary<string, int>();
            }
            if (!s_costs.TryGetValue(prefab, out Dictionary<string, int> cost))
            {
                cost = new Dictionary<string, int>();
                GameObject go = ZNetScene.instance.GetPrefab(prefab);
                Piece piece = go != null ? go.GetComponent<Piece>() : null;
                if (piece != null)
                {
                    foreach (Piece.Requirement r in piece.m_resources)
                    {
                        if (r.m_resItem != null && r.m_amount > 0)
                        {
                            cost.TryGetValue(r.m_resItem.name, out int had);
                            cost[r.m_resItem.name] = had + r.m_amount;
                        }
                    }
                }
                s_costs[prefab] = cost;
            }
            return cost;
        }

        public void FixedTick(float dt)
        {
            VillageProgress village = Village;
            if (_plannedOn != village)
            {
                // The village was planned again (more villagers): piece numbers changed, so drop the current job.
                if (_plannedOn != null)
                {
                    Log("village plan grew; choosing again");
                    _checks.Clear();
                    _stuckOn.Clear();
                    if (_repair != null)
                    {
                        _repair = null;
                    }
                    _levelling = false;
                    _road = -1;
                    _demolish = -1;
                    _piece = -1;
                    _job = BuildJob.None;
                    _chest = null;
                    _announcedDone = false;
                }
                _plannedOn = village;
            }
            CheckPlaced();
            if (_helper != null)
            {
                _helper.FixedTick(dt);
                _decisionTimer -= dt;
                if (_decisionTimer <= 0f)
                {
                    _decisionTimer = 5f;
                    StopGatheringIfDone();
                }
                return;
            }
            _decisionTimer -= dt;
            if (_decisionTimer <= 0f)
            {
                _decisionTimer = Random.Range(Config.DecisionIntervalMin.Value, Config.DecisionIntervalMax.Value);
                Decide();
            }
            if (_repair != null)
            {
                TickRepair(dt);
                return;
            }
            if (_levelling)
            {
                TickLevel(dt);
                return;
            }
            if (_road >= 0)
            {
                TickRoad(dt);
                return;
            }
            if (_demolish >= 0)
            {
                TickDemolish(dt);
                return;
            }
            switch (_job)
            {
                case BuildJob.Build:
                    VillageProgress.Item item = Village.Items[_piece];
                    Vector3 spot = item.Pos;
                    spot.y = ZoneSystem.instance.GetGroundHeight(spot);
                    if (_body.MoveTo(dt, spot, Config.BuildRange.Value))
                    {
                        _body.Face(item.Pos);
                        _hammer -= dt;
                        if (_hammer <= 0f)
                        {
                            Place();
                            End();
                            _decisionTimer = 0f;
                        }
                    }
                    break;
                case BuildJob.Fetch:
                    if (_chest == null)
                    {
                        End();
                        break;
                    }
                    bool atChest = _body.MoveTo(dt, _chest.transform.position, Config.ChestRange.Value);
                    if (!atChest && WorldScan.FlatSqr(_body.Position, _chest.transform.position) < 6f * 6f)
                    {
                        // Something is in the way, such as a new wall or others at the chest: reach over it.
                        _nearChest += dt;
                        atChest = _nearChest > 5f;
                    }
                    if (atChest)
                    {
                        TakeMaterials();
                        End();
                        _decisionTimer = 0f;
                    }
                    break;
                case BuildJob.WaitForMaterials:
                case BuildJob.Idle:
                    if (_body.MoveTo(dt, _wander, 0.75f))
                    {
                        _wander = WanderPoint();
                    }
                    break;
            }
        }

        private void Decide()
        {
            if (_repair != null || _levelling || _road >= 0 || _demolish >= 0)
            {
                // TickRepair and TickLevel finish or give up on their own.
                return;
            }
            if ((_job == BuildJob.Build || _job == BuildJob.Fetch) && Time.time - _jobSince > _timeout)
            {
                int tries = 0;
                if (_job == BuildJob.Build)
                {
                    _stuckOn.TryGetValue(_piece, out tries);
                    _stuckOn[_piece] = ++tries;
                }
                float reach = tries >= 2 ? 20f : 8f;
                if (_job == BuildJob.Build && WorldScan.FlatSqr(_body.Position, Village.Items[_piece].Pos) < reach * reach)
                {
                    // Close enough to reach it with a long arm: placing does not need the exact spot.
                    Log($"cannot get right up to {Village.Items[_piece].Spec.Prefab}; placing it from here");
                    Place();
                }
                else
                {
                    NpcManager.Instance.StuckCount++;
                    Log($"stuck on {_job} at {Simulation.Anchors.Fmt(_body.Position)}{Interactables.Where(_body.Position)}; choosing again");
                }
                End();
            }
            if (_job == BuildJob.Build || _job == BuildJob.Fetch)
            {
                return;
            }

            VillageProgress v = Village;
            // Repairs come first: a damaged wall is worth more than a new one. Vanilla repairs cost nothing.
            WearNTear damaged = _onlyBuilding == null ? v.NextRepair() : null;
            if (damaged != null)
            {
                v.ClaimRepair(damaged);
                _repair = damaged;
                _hammer = Config.BuildSecondsPerPiece.Value;
                Start(BuildJob.Build, Vector3.Distance(_body.Position, damaged.transform.position));
                _body.Equip(Config.BuilderToolPrefab.Value);
                Log($"repairing {damaged.name} at {damaged.GetHealthPercentage():P0} health");
                return;
            }
            // An old house being replaced comes down piece by piece; its materials go to the new one.
            int down = NextDemolish(v);
            if (down >= 0)
            {
                v.Claim(down, Id);
                _demolish = down;
                _hammer = Config.BuildSecondsPerPiece.Value;
                Start(BuildJob.Build, Vector3.Distance(_body.Position, v.Items[down].Pos));
                _body.Equip(Config.BuilderToolPrefab.Value);
                Log($"taking down {v.Items[down].Spec.Prefab} of {v.Plan.Buildings[v.Items[down].Building].Name} for its replacement");
                return;
            }
            // Roads and paths to finished buildings: paved steps when carrying the stone, else fetch it, else paths.
            Dictionary<string, int> roadCost = Terrain.RoadCost(true);
            bool haveStone = Covers(_carried, roadCost);
            int road = _onlyBuilding == null ? v.NextRoad(Id, true) : -1;
            if (road >= 0 && v.Plan.Roads[road].Paved && !haveStone)
            {
                Container stoneChest = ChestWith(roadCost);
                if (stoneChest != null)
                {
                    _roadWant = new Dictionary<string, int>();
                    foreach (KeyValuePair<string, int> kv in roadCost)
                    {
                        _roadWant[kv.Key] = Mathf.Max(kv.Value, Config.CarryCapacity.Value / 2);
                    }
                    _piece = -1;
                    _chest = stoneChest;
                    Start(BuildJob.Fetch, Vector3.Distance(_body.Position, stoneChest.transform.position));
                    Log($"fetching {Fmt(_roadWant)} for the paved road");
                    return;
                }
                road = v.NextRoad(Id, false);
            }
            if (road >= 0)
            {
                v.ClaimRoad(road, Id);
                _road = road;
                _hammer = Config.LevelSecondsPerPoint.Value;
                Start(BuildJob.Build, Vector3.Distance(_body.Position, v.RoadPos(road)));
                _body.Equip(Config.LevelToolPrefab.Value);
                Log($"making {(v.Plan.Roads[road].Paved ? "paved road" : "a path")} at {Simulation.Anchors.Fmt(v.RoadPos(road))} ({v.RoadsDone}/{v.Plan.Roads.Count} road steps)");
                return;
            }
            int next = v.Next(Id, _onlyBuilding);
            // Prepare the ground before the first piece of a building goes up.
            if (next >= 0)
            {
                int b = v.Items[next].Building;
                if (!v.HasStanding(b) && v.NextLevelPoint(b, out int li, out Vector3 lp))
                {
                    _levelling = true;
                    _levelBuilding = b;
                    _levelIndex = li;
                    _levelPoint = lp;
                    _hammer = Config.LevelSecondsPerPoint.Value;
                    Start(BuildJob.Build, Vector3.Distance(_body.Position, lp));
                    _body.Equip(Config.LevelToolPrefab.Value);
                    Log($"levelling the ground of {v.Plan.Buildings[b].Name} at {Simulation.Anchors.Fmt(lp)}");
                    return;
                }
            }
            if (next < 0 && NextDemolish(v) >= 0)
            {
                // Choosing the next building just began a replacement: take the old house down first.
                _decisionTimer = 0f;
                return;
            }
            if (next < 0 && !v.Complete)
            {
                // Pieces are left, but their plots still have trees, stumps or rocks on them: help clear them.
                StartGathering("clean ground for the next building");
                return;
            }
            Dictionary<string, int> cost = next >= 0 ? Cost(v.Items[next].Spec.Prefab) : null;
            bool carrying = next >= 0 && Covers(_carried, cost);
            Dictionary<string, int> missing = next >= 0 && !carrying ? Missing(_carried, cost) : null;
            Container chest = missing != null ? ChestWith(missing) : null;
            BuildJob job = BuilderBrain.Choose(next >= 0, carrying, chest != null);

            switch (job)
            {
                case BuildJob.Build:
                    v.Claim(next, Id);
                    _piece = next;
                    _hammer = Config.BuildSecondsPerPiece.Value;
                    Start(BuildJob.Build, Vector3.Distance(_body.Position, v.Items[next].Pos));
                    _body.Equip(Config.BuilderToolPrefab.Value);
                    Log($"building {v.Items[next].Spec.Prefab} of {v.Plan.Buildings[v.Items[next].Building].Name} ({v.BuiltCount}/{v.Items.Count} built)");
                    break;
                case BuildJob.Fetch:
                    v.Claim(next, Id);
                    _piece = next;
                    _chest = chest;
                    Start(BuildJob.Fetch, Vector3.Distance(_body.Position, chest.transform.position));
                    Log($"fetching {Fmt(missing)} and more for the next pieces");
                    break;
                case BuildJob.WaitForMaterials:
                    NpcManager.Instance.MaterialsWaiting++;
                    StartGathering($"no {Fmt(missing)} in the chests for {v.Items[next].Spec.Prefab}");
                    break;
                case BuildJob.Idle:
                    if (_job != BuildJob.Idle)
                    {
                        _wander = WanderPoint();
                    }
                    _job = BuildJob.Idle;
                    if (!_announcedDone)
                    {
                        _announcedDone = true;
                        Log($"village done: {v.ProgressText()}");
                    }
                    break;
            }
        }

        /// <summary>The next piece of an old house to take down, or -1; not the work of one that builds a single building.</summary>
        private int NextDemolish(VillageProgress v) => _onlyBuilding == null ? v.NextDemolish(Id) : -1;

        private void TickLevel(float dt)
        {
            if (Time.time - _jobSince > _timeout && WorldScan.FlatSqr(_body.Position, _levelPoint) > 6f * 6f)
            {
                NpcManager.Instance.StuckCount++;
                Log("stuck on the way to level; choosing again");
                EndLevel();
                return;
            }
            bool near = WorldScan.FlatSqr(_body.Position, _levelPoint) < 2.5f * 2.5f;
            if (near || _body.MoveTo(dt, _levelPoint, 1.5f))
            {
                _body.Face(_levelPoint);
                _hammer -= dt;
                if (_hammer <= 0f)
                {
                    if (Terrain.Level(_levelPoint))
                    {
                        NpcManager.Instance.GroundLevelled++;
                    }
                    // One pass: the point is checked again and gets up to 3 passes, as vanilla moves the ground at most 1 m.
                    Village.MarkLevelled(_levelBuilding, _levelIndex);
                    EndLevel();
                }
            }
        }

        private void TickRoad(float dt)
        {
            VillageProgress v = Village;
            Vector3 p = v.RoadPos(_road);
            p.y = ZoneSystem.instance.GetGroundHeight(p);
            if (Time.time - _jobSince > _timeout && WorldScan.FlatSqr(_body.Position, p) > 6f * 6f)
            {
                NpcManager.Instance.StuckCount++;
                Log("stuck on the way to a road step; choosing again");
                EndRoad();
                return;
            }
            bool near = WorldScan.FlatSqr(_body.Position, p) < 2.5f * 2.5f;
            if (near || _body.MoveTo(dt, p, 1.5f))
            {
                _body.Face(p);
                _hammer -= dt;
                if (_hammer <= 0f)
                {
                    bool paved = v.Plan.Roads[_road].Paved;
                    Dictionary<string, int> cost = Terrain.RoadCost(paved);
                    if (Covers(_carried, cost) && Terrain.Road(p, paved))
                    {
                        foreach (KeyValuePair<string, int> kv in cost)
                        {
                            _carried[kv.Key] -= kv.Value;
                            if (_carried[kv.Key] <= 0)
                            {
                                _carried.Remove(kv.Key);
                            }
                        }
                        SaveCarried();
                        v.MarkRoad(_road);
                        NpcManager.Instance.RoadSteps++;
                    }
                    EndRoad();
                }
            }
        }

        private void TickDemolish(float dt)
        {
            VillageProgress v = Village;
            WearNTear w = v.Standing(_demolish);
            if (w == null || Time.time - _jobSince > _timeout + 10f)
            {
                EndDemolish();
                return;
            }
            Vector3 spot = w.transform.position;
            bool near = WorldScan.FlatSqr(_body.Position, spot) < 6f * 6f;
            spot.y = ZoneSystem.instance.GetGroundHeight(spot);
            if (near || _body.MoveTo(dt, spot, Config.BuildRange.Value))
            {
                _body.Face(w.transform.position);
                _hammer -= dt;
                if (_hammer <= 0f)
                {
                    TakeDown(v, w);
                    EndDemolish();
                }
            }
        }

        /// <summary>As a player's hammer: the piece's full recipe comes back (carried, for the new house); a chest's contents drop.</summary>
        private void TakeDown(VillageProgress v, WearNTear w)
        {
            ZNetView nview = w.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
            {
                return;
            }
            if (!nview.IsOwner())
            {
                nview.ClaimOwnership();
            }
            if (w.TryGetComponent(out Container chest))
            {
                chest.DropAllItems();
            }
            string prefab = v.Items[_demolish].Spec.Prefab;
            foreach (KeyValuePair<string, int> kv in Cost(prefab))
            {
                _carried.TryGetValue(kv.Key, out int n);
                _carried[kv.Key] = n + kv.Value;
            }
            SaveCarried();
            if (w.TryGetComponent(out Piece piece))
            {
                piece.m_placeEffect.Create(w.transform.position, w.transform.rotation);
            }
            ZNetScene.instance.Destroy(w.gameObject);
            v.MarkRemoved(_demolish);
            NpcManager.Instance.PiecesRemoved++;
        }

        private void EndDemolish()
        {
            Village.Release(Id);
            _demolish = -1;
            _job = BuildJob.None;
            _decisionTimer = 0f;
        }

        private void EndRoad()
        {
            Village.ReleaseRoad(Id);
            _road = -1;
            _job = BuildJob.None;
            _decisionTimer = 0f;
            _body.Equip(Config.BuilderToolPrefab.Value);
        }

        private void EndLevel()
        {
            _levelling = false;
            _job = BuildJob.None;
            _decisionTimer = 0f;
            _body.Equip(Config.BuilderToolPrefab.Value);
        }

        private void TickRepair(float dt)
        {
            if (_repair == null || Time.time - _jobSince > _timeout)
            {
                EndRepair(false);
                return;
            }
            Vector3 spot = _repair.transform.position;
            bool near = WorldScan.FlatSqr(_body.Position, spot) < 6f * 6f;
            spot.y = ZoneSystem.instance.GetGroundHeight(spot);
            if (_body.MoveTo(dt, spot, Config.BuildRange.Value) || near)
            {
                _body.Face(_repair.transform.position);
                _hammer -= dt;
                if (_hammer <= 0f)
                {
                    EndRepair(_repair.Repair());
                }
            }
        }

        private void EndRepair(bool done)
        {
            if (_repair != null)
            {
                Village.ReleaseRepair(_repair);
                if (done)
                {
                    NpcManager.Instance.Repairs++;
                    Log($"repaired {_repair.name}");
                }
                else
                {
                    Log($"gave up repairing {(_repair != null ? _repair.name : "a piece")}");
                }
            }
            _repair = null;
            _job = BuildJob.None;
            _decisionTimer = 0f;
        }

        /// <summary>
        /// No materials in the chests: the builder joins the gatherers. What it carries goes into the gatherer's
        /// load (the same saved list), so it is delivered to the chests and fetched again later.
        /// </summary>
        private void StartGathering(string why)
        {
            SaveCarried();
            _carried.Clear();
            _job = BuildJob.WaitForMaterials;
            _helper = new Gatherer(_body);
            Log($"gathering: {why}");
        }

        /// <summary>Back to building once the helper has delivered its load and the chests hold the next piece's materials.</summary>
        private void StopGatheringIfDone()
        {
            if (_helper.CarriedCount > 0)
            {
                return;
            }
            VillageProgress v = Village;
            int next = v.Next(Id, _onlyBuilding);
            if (NextDemolish(v) < 0 && (next < 0 ? !v.Complete : ChestWith(Cost(v.Items[next].Spec.Prefab)) == null))
            {
                return;
            }
            WorldScan.ReleaseAll(Id);
            _helper = null;
            _job = BuildJob.None;
            _decisionTimer = 0f;
            _body.Equip(Config.BuilderToolPrefab.Value);
            Log("materials are in the chests; back to building");
        }

        private void Start(BuildJob job, float distance)
        {
            _job = job;
            _jobSince = Time.time;
            _nearChest = 0f;
            // Running speed, with detours.
            _timeout = Config.MoveTimeoutSeconds.Value + distance;
        }

        private void End()
        {
            _job = BuildJob.None;
            _chest = null;
            Village.Release(Id);
        }

        private Vector3 WanderPoint()
        {
            Vector2 off = Random.insideUnitCircle * 6f;
            Vector3 p = _stockpile + new Vector3(off.x, 0f, off.y);
            p.y = ZoneSystem.instance.GetGroundHeight(p);
            return p;
        }

        /// <summary>Pays for and places the claimed piece; checks a moment later that it still stands.</summary>
        private void Place()
        {
            VillageProgress v = Village;
            VillageProgress.Item item = v.Items[_piece];
            Dictionary<string, int> cost = Cost(item.Spec.Prefab);
            if (!Covers(_carried, cost))
            {
                return;
            }
            GameObject go = VillageBuild.Place(item.Spec.Prefab, item.Pos, item.Rot);
            if (go == null)
            {
                v.MarkFailed(_piece);
                return;
            }
            foreach (KeyValuePair<string, int> kv in cost)
            {
                _carried[kv.Key] -= kv.Value;
                if (_carried[kv.Key] <= 0)
                {
                    _carried.Remove(kv.Key);
                }
            }
            SaveCarried();
            ZDO zdo = go.GetComponent<ZNetView>().GetZDO();
            if (item.Spec.Prefab == "piece_workbench")
            {
                // The workbench marks the village in the world save.
                zdo.Set(VillageSite.SeedVar, v.Plan.Seed);
                zdo.Set(VillageSite.VersionVar, VillageSite.PlanVersion);
                zdo.Set(VillageSite.PopulationVar, v.Plan.Population);
            }
            v.MarkBuilt(_piece);
            NpcManager.Instance.PiecesBuilt++;
            _checks.Add((Time.time + 2f, zdo.m_uid, _piece));
        }

        /// <summary>A piece that broke within 2 seconds of placing had no support: it is not tried again.</summary>
        private void CheckPlaced()
        {
            for (int i = _checks.Count - 1; i >= 0; i--)
            {
                if (Time.time < _checks[i].at)
                {
                    continue;
                }
                (float _, ZDOID id, int piece) = _checks[i];
                _checks.RemoveAt(i);
                if (ZDOMan.instance.GetZDO(id) == null)
                {
                    Village.MarkFailed(piece);
                    NpcManager.Instance.PiecesFailed++;
                    Jotunn.Logger.LogWarning($"[npc {Id} {Name}] {Village.Items[piece].Spec} broke after placing; skipped");
                }
            }
        }

        /// <summary>Takes from the chest what the next pieces need, up to CarryCapacity items.</summary>
        private void TakeMaterials()
        {
            if (!Stockpile.IsUsable(_chest))
            {
                return;
            }
            // What the next pieces need, beyond what is carried, up to the carry limit.
            var want = new Dictionary<string, int>();
            int total = CarriedCount;
            if (_piece < 0 && _roadWant != null)
            {
                foreach (KeyValuePair<string, int> kv in _roadWant)
                {
                    want[kv.Key] = Mathf.Min(kv.Value, Mathf.Max(0, Config.CarryCapacity.Value - total));
                }
                _roadWant = null;
            }
            foreach (int i in _piece < 0 ? new int[0] : Village.Upcoming(_piece, 30, Id))
            {
                bool full = false;
                foreach (KeyValuePair<string, int> kv in Cost(Village.Items[i].Spec.Prefab))
                {
                    if (total + kv.Value > Config.CarryCapacity.Value)
                    {
                        full = true;
                        break;
                    }
                    want.TryGetValue(kv.Key, out int w);
                    want[kv.Key] = w + kv.Value;
                    total += kv.Value;
                }
                if (full)
                {
                    break;
                }
            }
            Inventory inv = _chest.GetInventory();
            var took = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> kv in want)
            {
                _carried.TryGetValue(kv.Key, out int have);
                int need = kv.Value - have;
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
                    _carried[kv.Key] = have += n;
                    took.TryGetValue(kv.Key, out int t);
                    took[kv.Key] = t + n;
                }
            }
            SaveCarried();
            Log($"took {Fmt(took)} from the chest; carrying {CarriedCount}");
        }

        /// <summary>
        /// When the stockpile as a whole holds <paramref name="missing"/>, a usable chest with some of it; else null.
        /// Materials may be spread over several chests: the builder fetches chest by chest.
        /// </summary>
        private Container ChestWith(Dictionary<string, int> missing)
        {
            foreach (KeyValuePair<string, int> kv in missing)
            {
                if (Stockpile.Stock(_stockpile, kv.Key) - Stockpile.LooseNear(_stockpile, kv.Key) < kv.Value)
                {
                    return null;
                }
            }
            foreach (Container c in Stockpile.ChestsAt(_stockpile))
            {
                if (!Stockpile.IsUsable(c))
                {
                    continue;
                }
                foreach (ItemDrop.ItemData it in c.GetInventory().GetAllItems())
                {
                    if (it.m_dropPrefab != null && missing.ContainsKey(it.m_dropPrefab.name))
                    {
                        return c;
                    }
                }
            }
            return null;
        }

        private static bool Covers(Dictionary<string, int> have, Dictionary<string, int> cost)
        {
            foreach (KeyValuePair<string, int> kv in cost)
            {
                if (!have.TryGetValue(kv.Key, out int n) || n < kv.Value)
                {
                    return false;
                }
            }
            return true;
        }

        private static Dictionary<string, int> Missing(Dictionary<string, int> have, Dictionary<string, int> cost)
        {
            var m = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> kv in cost)
            {
                have.TryGetValue(kv.Key, out int n);
                if (n < kv.Value)
                {
                    m[kv.Key] = kv.Value - n;
                }
            }
            return m;
        }

        private static string Fmt(Dictionary<string, int> d)
        {
            if (d == null || d.Count == 0)
            {
                return "nothing";
            }
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, int> kv in d)
            {
                sb.Append(sb.Length > 0 ? ", " : "").Append(kv.Value).Append(' ').Append(kv.Key);
            }
            return sb.ToString();
        }

        private void SaveCarried()
        {
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, int> kv in _carried)
            {
                sb.Append(sb.Length > 0 ? "," : "").Append(kv.Key).Append(':').Append(kv.Value);
            }
            _body.Zdo.Set(NpcVars.Carried, sb.ToString());
        }

        private void Log(string text)
        {
            if (Config.LogActions.Value)
            {
                Jotunn.Logger.LogInfo($"[npc {Id} {Name} {(_onlyBuilding == null ? RoleName : Crafter.RoleName)}] {text}");
            }
        }
    }
}
