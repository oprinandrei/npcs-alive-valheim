using System.Collections.Generic;
using System.Text;
using NpcsAlive.Brain;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>ZDO field names. Everything an NPC needs to resume after a restart is stored on its own ZDO.</summary>
    internal static class NpcVars
    {
        public const string IsNpc = "na_npc";
        public const string Home = "na_home";
        public const string Role = "na_role";
        /// <summary>The villager's name, such as "Ingrid Haugen".</summary>
        public const string Name = "na_name";
        /// <summary>What the NPC carries, as "Wood:12,FineWood:3".</summary>
        public const string Carried = "na_carried";
        /// <summary>The clothes it wears, as "ArmorTunic3,ArmorRagsLegs"; also marks that its look was chosen.</summary>
        public const string Clothes = "na_clothes";
        /// <summary>The bed it sleeps in (the bed's ZDOID).</summary>
        public const string Bed = "na_bed";
    }

    /// <summary>
    /// Gatherer role, the game side: senses targets around its home anchor, asks <see cref="GathererBrain"/> what
    /// to do, and does it. Picks up loose resources, takes stone, flint and branches from the ground, fells trees,
    /// cuts logs, mines rocks, empties treasure chests, and carries everything to the anchor's stockpile chests. In
    /// between it improves its own gear (see <see cref="Crafting"/>).
    /// </summary>
    internal sealed class Gatherer : INeeds, INpcRole
    {
        public const string RoleName = "gatherer";

        private readonly INpcBody _body;
        private readonly Vector3 _home;
        private readonly Vector3 _stockpile;
        private readonly Dictionary<int, float> _skipUntil = new Dictionary<int, float>();
        private readonly Dictionary<string, int> _carried = new Dictionary<string, int>();
        private readonly List<Candidate> _candidates = new List<Candidate>();
        private readonly List<WorldScan.Entry> _entries = new List<WorldScan.Entry>();
        private float _decisionTimer;
        private float _hitTimer;
        private long _lastOwner;

        private Job _job;
        private float _jobSince;
        private WorldScan.Entry _target;
        private int _hits;
        private Vector3 _wander;
        /// <summary>Seconds the current walk may take: MoveTimeoutSeconds plus time for its distance.</summary>
        private float _timeout;
        /// <summary>Works for a <see cref="Crafter"/>: makes gear for the village, not only its own.</summary>
        private readonly bool _crafter;
        private GearTask _gearTask;
        private ChoreTask _choreTask;
        private float _nextChoreCheck;
        /// <summary>Seconds spent close to the chest without getting right up to it.</summary>
        private float _nearChest;
        private float _nextGearCheck;

        public Gatherer(INpcBody body, bool crafter = false)
        {
            _body = body;
            _crafter = crafter;
            Id = body.Zdo.m_uid;
            Name = body.Zdo.GetString(NpcVars.Name, "");
            _home = body.Zdo.GetVec3(NpcVars.Home, body.Position);
            _stockpile = Stockpile.PointFor(_home);
            LoadCarried();
            // A random first delay staggers NPCs so their decisions do not all land on the same frame.
            _decisionTimer = Random.Range(0f, Config.DecisionIntervalMax.Value);
            _lastOwner = body.Zdo.GetOwner();
            _nextGearCheck = Time.time + Random.Range(0f, Config.GearCheckSeconds.Value);
            // Both tools go in the inventory; the one the job needs is equipped.
            if (!_body.EquipTool(GearSlot.Pickaxe) || !_body.EquipTool(GearSlot.Axe))
            {
                Jotunn.Logger.LogError($"[npc {Id} {Name}] could not equip its axe and pickaxe");
            }
        }

        public INpcBody Body => _body;
        /// <summary>Kept from creation: the ZDO is gone once the NPC dies or unloads, and cleanup still needs the id.</summary>
        public ZDOID Id { get; }

        public string Name { get; }
        public Job CurrentJob => _job;

        public void Release()
        {
            EndJob();
        }

        /// <summary>Whether it can stop here; if not, it takes what it carries to the stockpile first.</summary>
        public bool HandsFree()
        {
            if (_job == Job.Gear || _job == Job.Chore)
            {
                return false;
            }
            if (CarriedCount == 0)
            {
                return true;
            }
            if (_job != Job.Deliver)
            {
                Start(Job.Deliver, default, $"delivering {CarriedCount} items before other work");
            }
            return false;
        }
        public string Role => RoleName;
        public string JobText => _job.ToString();

        public int CarriedCount
        {
            get
            {
                int n = _body.Gear.Loot.NrOfItems();
                foreach (int v in _carried.Values)
                {
                    n += v;
                }
                return n;
            }
        }

        /// <summary>Runs in place of the creature's AI on every fixed update.</summary>
        public void FixedTick(float dt)
        {
            _decisionTimer -= dt;
            if (_decisionTimer <= 0f)
            {
                _decisionTimer = Random.Range(Config.DecisionIntervalMin.Value, Config.DecisionIntervalMax.Value);
                Decide();
            }
            MonoBehaviour target = _target.Component;
            switch (_job)
            {
                case Job.Fell:
                case Job.ChopLog:
                case Job.Mine:
                    if (target == null)
                    {
                        break;
                    }
                    Vector3 aim = AimPoint(out Collider col);
                    if (_body.MoveTo(dt, aim, _job == Job.Mine ? Config.MineRange.Value : Config.ChopRange.Value))
                    {
                        _body.Face(aim);
                        _hitTimer -= dt;
                        if (_hitTimer <= 0f)
                        {
                            _hitTimer = Config.HitIntervalSeconds.Value;
                            Hit(aim, col);
                        }
                    }
                    break;
                case Job.Pickup:
                case Job.Tidy:
                case Job.Pick:
                    if (target != null && _body.MoveTo(dt, target.transform.position, Config.PickupRange.Value))
                    {
                        if (_job == Job.Pick)
                        {
                            TakePickable((Pickable)target);
                        }
                        else
                        {
                            PickUp((ItemDrop)target);
                        }
                        bool tidy = _job == Job.Tidy;
                        EndJob();
                        if (tidy)
                        {
                            // Tidying carries the item straight to a chest a few metres away.
                            Start(Job.Deliver, default, null);
                        }
                        _decisionTimer = 0f;
                    }
                    break;
                case Job.Deliver:
                    // Walk to the closest chest that can take items, or to the anchor point when there is none.
                    Container chest = Stockpile.NearestUsableChest(_stockpile, _body.Position);
                    Vector3 dest = chest != null ? chest.transform.position : _stockpile;
                    float range = chest != null ? Config.ChestRange.Value : Config.StockpileRadius.Value * 0.5f;
                    bool there = _body.MoveTo(dt, dest, range);
                    if (!there && chest != null && WorldScan.FlatSqr(_body.Position, dest) < 6f * 6f)
                    {
                        // Something is in the way, such as a new building or others at the chest: reach over it.
                        _nearChest += dt;
                        there = _nearChest > 5f;
                    }
                    if (there)
                    {
                        Deliver();
                        EndJob();
                        _decisionTimer = 0f;
                    }
                    break;
                case Job.Loot:
                    if (target != null && _body.MoveTo(dt, target.transform.position, Config.ChestRange.Value))
                    {
                        LootChest((Container)target);
                        EndJob();
                        _decisionTimer = 0f;
                    }
                    break;
                case Job.Gear:
                    GearTask.Result result = _gearTask.Tick(dt);
                    if (result != GearTask.Result.Running)
                    {
                        Log(_gearTask.Outcome);
                        // After a success there may be more to improve right away.
                        _nextGearCheck = result == GearTask.Result.Done ? 0f : Time.time + Config.GearCheckSeconds.Value;
                        EndJob();
                        if (CarriedCount > 0)
                        {
                            // What it made for others, the item it replaced, or ingredients left over.
                            Start(Job.Deliver, default, null);
                        }
                        _decisionTimer = 0f;
                    }
                    break;
                case Job.Chore:
                    ChoreTask.Result chore = _choreTask.Tick(dt);
                    if (chore != ChoreTask.Result.Running)
                    {
                        Log(_choreTask.Outcome);
                        _nextChoreCheck = chore == ChoreTask.Result.Done ? 0f : Time.time + Config.ChoreCheckSeconds.Value;
                        EndJob();
                        if (CarriedCount > 0)
                        {
                            // Fuel or food left over goes back to the chests.
                            Start(Job.Deliver, default, null);
                        }
                        _decisionTimer = 0f;
                    }
                    break;
                case Job.Wander:
                    if (_body.MoveTo(dt, _wander, 0.75f))
                    {
                        EndJob();
                    }
                    break;
            }
        }

        private void Decide()
        {
            long owner = _body.Zdo.GetOwner();
            if (owner != _lastOwner)
            {
                Jotunn.Logger.LogWarning($"[npc {Id} {Name}] owner changed {_lastOwner} -> {owner} (server is {ZDOMan.GetSessionID()})");
                _lastOwner = owner;
            }
            NpcManager mgr = NpcManager.Instance;
            bool working = _job == Job.Fell || _job == Job.ChopLog || _job == Job.Mine;

            if (working && _target.Component == null)
            {
                // Destroyed since the last decision: a felled tree leaves a log, a cut log wood or smaller logs, a
                // mined rock its stone.
                if (_hits > 0)
                {
                    switch (_job)
                    {
                        case Job.Fell: mgr.TreesFelled++; break;
                        case Job.ChopLog: mgr.LogsCut++; break;
                        case Job.Mine: mgr.RocksMined++; break;
                    }
                    Log($"{JobVerb(_job)} done after {_hits} hits");
                }
                EndJob();
            }
            else if (_job == Job.Mine && _hits >= Config.MineHitsPerVisit.Value)
            {
                // Big rocks take many hits: stop now and then to pick up what fell.
                EndJob();
            }
            else if ((_job == Job.Pickup || _job == Job.Tidy || _job == Job.Pick || _job == Job.Loot) && _target.Component == null)
            {
                // Someone else took it, or it despawned.
                EndJob();
            }

            if (_job == Job.Deliver && Time.time - _jobSince > Config.MoveTimeoutSeconds.Value
                && WorldScan.FlatSqr(_body.Position, _stockpile) <= Config.StockpileRadius.Value * Config.StockpileRadius.Value)
            {
                // Inside the stockpile but cannot get right up to a chest: store from here.
                Log("cannot reach a chest; storing from inside the stockpile");
                Deliver();
                EndJob();
            }
            else if (_job == Job.Deliver && Time.time - _jobSince > Config.MoveTimeoutSeconds.Value)
            {
                // Keep going: there is nowhere else to take it. Counted, so slow walks show in na_stats.
                mgr.StuckCount++;
                _jobSince = Time.time;
                Log($"slow delivery, {Mathf.Sqrt(WorldScan.FlatSqr(_body.Position, _stockpile)):0} m from the stockpile; still going");
            }
            else if (_job != Job.None && _job != Job.Wander && _job != Job.Deliver && _job != Job.Gear && _job != Job.Chore && Time.time - _jobSince > _timeout
                && !(working && _hits > 0))
            {
                // An item it cannot walk right up to (inside a building, behind a wall) but is close to: reach for it.
                if ((_job == Job.Pickup || _job == Job.Tidy) && _target.Component is ItemDrop near
                    && WorldScan.FlatSqr(_body.Position, near.transform.position) < 5f * 5f)
                {
                    Log($"cannot get right up to {near.name}; reaching for it");
                    PickUp(near);
                    bool tidy = _job == Job.Tidy;
                    EndJob();
                    if (tidy)
                    {
                        Start(Job.Deliver, default, null);
                    }
                    return;
                }
                // Could not reach the target in time: skip it for a while and choose again.
                mgr.StuckCount++;
                if (_target.Component != null)
                {
                    _skipUntil[_target.Component.GetInstanceID()] = Time.time + Config.TargetRetrySeconds.Value;
                }
                Log($"stuck on {_job} {(_target.Component != null ? _target.Component.name : "")}{(_target.Component != null ? $" at {Simulation.Anchors.Fmt(_target.Component.transform.position)}" : "")}, from {Simulation.Anchors.Fmt(_body.Position)}{Interactables.Where(_body.Position)}; choosing again");
                EndJob();
            }

            if (_job == Job.None || _job == Job.Wander)
            {
                Choose();
            }
        }

        private static string JobVerb(Job j)
        {
            switch (j)
            {
                case Job.Fell: return "felled tree";
                case Job.ChopLog: return "cut log";
                case Job.Mine: return "mined rock";
                default: return j.ToString();
            }
        }

        /// <summary>Senses the closest target of each kind and lets the brain score them.</summary>
        private void Choose()
        {
            if (TryImproveGear() || TryChore())
            {
                return;
            }
            Vector3 pos = _body.Position;
            float work = Config.WorkRadius.Value;
            int axeTier = _body.Gear.ToolTier(GearSlot.Axe);
            int pickaxeTier = _body.Gear.ToolTier(GearSlot.Pickaxe);
            float stockR = Config.StockpileRadius.Value * Config.StockpileRadius.Value;
            _candidates.Clear();
            _entries.Clear();

            // Loose items in the work area, but not those already at the stockpile.
            Sense(WorldScan.Kind.Item, Job.Pickup, pos, work, e => WorldScan.FlatSqr(e.Component.transform.position, _stockpile) > stockR);
            // Loose items at the stockpile, which a chest with room can take.
            Sense(WorldScan.Kind.Item, Job.Tidy, pos, Config.StockpileRadius.Value, e =>
                Stockpile.HasRoomFor(_stockpile, ZNetScene.instance.GetPrefab(e.Resource)),
                center: _stockpile);
            Sense(WorldScan.Kind.Pickable, Job.Pick, pos, work, e => true);
            Sense(WorldScan.Kind.Log, Job.ChopLog, pos, work, e => e.MinToolTier <= axeTier);
            Sense(WorldScan.Kind.Tree, Job.Fell, pos, work, e => e.MinToolTier <= axeTier);
            Sense(WorldScan.Kind.Rock, Job.Mine, pos, work, e => e.MinToolTier <= pickaxeTier);
            // Another NPC may have emptied it since the scan.
            Sense(WorldScan.Kind.LootChest, Job.Loot, pos, work, e => ((Container)e.Component).GetInventory().NrOfItems() > 0);
            // Trees, logs and rocks standing where the village plans to build.
            if (VillageProgress.TryGet(_home, out VillageProgress village))
            {
                float r = Config.VillageRadius.Value + 3f;
                Sense(WorldScan.Kind.Tree, Job.Fell, pos, r, e => e.MinToolTier <= axeTier && village.InPlot(e.Component.transform.position), _stockpile, true);
                Sense(WorldScan.Kind.Log, Job.ChopLog, pos, r, e => e.MinToolTier <= axeTier && village.InPlot(e.Component.transform.position), _stockpile, true);
                Sense(WorldScan.Kind.Rock, Job.Mine, pos, r, e => e.MinToolTier <= pickaxeTier && village.InPlot(e.Component.transform.position), _stockpile, true);
                // Stumps are cut only where the village builds.
                Sense(WorldScan.Kind.Stump, Job.Fell, pos, r, e => e.MinToolTier <= axeTier && village.InPlot(e.Component.transform.position), _stockpile, true);
            }

            Job job = GathererBrain.Choose(_candidates, CarriedCount, Config.CarryCapacity.Value, this, Weights(), out Candidate best, out float score);
            switch (job)
            {
                case Job.Deliver:
                    Start(Job.Deliver, default, $"delivering {CarriedCount} items to the stockpile");
                    break;
                case Job.Wander:
                    if (_job != Job.Wander)
                    {
                        Vector2 off = Random.insideUnitCircle * Config.WanderRadius.Value;
                        Vector3 p = _home + new Vector3(off.x, 0f, off.y);
                        p.y = ZoneSystem.instance.GetGroundHeight(p);
                        _wander = p;
                        Start(Job.Wander, default, null);
                    }
                    break;
                default:
                    WorldScan.Entry e = _entries[best.Ref];
                    string why = Config.LogActions.Value
                        ? $"{job} {e.Component.name} ({e.Resource}) at {best.Distance:0.0} m, score {score:0.00}{(best.Clearing ? ", clearing a building plot" : "")}{(best.Job != Job.Tidy && !best.Clearing && Need(best.Resource) >= Config.DemandBoost.Value ? ", for the builders" : "")}{(Config.LogChoiceDetails.Value ? Alternatives(best) : "")}"
                        : null;
                    Start(job, e, why);
                    break;
            }
        }

        /// <summary>With empty hands, now and then: tends a fire or cooking station of the village (see ChoreTask).</summary>
        private bool TryChore()
        {
            if (Time.time < _nextChoreCheck || CarriedCount > 0)
            {
                return false;
            }
            _nextChoreCheck = Time.time + Config.ChoreCheckSeconds.Value * Random.Range(0.8f, 1.2f);
            ChoreTask task = ChoreTask.Find(_body, _stockpile, _carried, SaveCarried);
            if (task == null)
            {
                return false;
            }
            _choreTask = task;
            Start(Job.Chore, default, task.Describe());
            return true;
        }

        /// <summary>With empty hands, now and then: starts getting better gear if the stockpile allows it.</summary>
        private bool TryImproveGear()
        {
            if (Time.time < _nextGearCheck || CarriedCount > 0)
            {
                return false;
            }
            // Making gear is the crafter's work, so it looks more often.
            _nextGearCheck = Time.time + (_crafter ? 5f : Config.GearCheckSeconds.Value) * Random.Range(0.8f, 1.2f);
            GearPlan plan = _crafter ? Crafting.FindOrder(Id, _body, _stockpile) : Crafting.Find(_body.Gear, _stockpile, _body.Position);
            if (plan == null)
            {
                return false;
            }
            var task = new GearTask(plan, _body, _stockpile, _carried, SaveCarried, Name);
            Start(Job.Gear, default, task.Describe());
            _gearTask = task;
            return true;
        }

        /// <summary>The runners-up, for the log: shows why the brain chose what it did.</summary>
        private string Alternatives(Candidate chosen)
        {
            var sb = new StringBuilder();
            foreach (Candidate c in _candidates)
            {
                if (c.Ref != chosen.Ref)
                {
                    sb.Append(sb.Length == 0 ? "; others " : ", ").Append($"{c.Job} {GathererBrain.Score(c, this, Weights()):0.00}");
                }
            }
            return sb.ToString();
        }

        private void Sense(WorldScan.Kind kind, Job job, Vector3 pos, float radius, System.Func<WorldScan.Entry, bool> accept, Vector3? center = null, bool clearing = false)
        {
            if (WorldScan.FindClosest(kind, pos, center ?? _home, radius, Id, e => !IsSkipped(e.Component) && accept(e), out WorldScan.Entry found, out float d))
            {
                _candidates.Add(new Candidate { Job = job, Resource = found.Resource, Distance = d, Ref = _entries.Count, Clearing = clearing });
                _entries.Add(found);
            }
        }

        private static GathererWeights s_weights;
        private static int s_weightsFrame = -1;

        private static GathererWeights Weights()
        {
            if (s_weightsFrame != Time.frameCount)
            {
                s_weightsFrame = Time.frameCount;
                s_weights = new GathererWeights
                {
                    Pickup = Config.WeightPickup.Value,
                    Tidy = Config.WeightTidy.Value,
                    Pick = Config.WeightPick.Value,
                    ChopLog = Config.WeightChopLog.Value,
                    Fell = Config.WeightFell.Value,
                    Mine = Config.WeightMine.Value,
                    Loot = Config.WeightLoot.Value,
                    Deliver = Config.WeightDeliver.Value,
                    DistanceFalloff = Config.DistanceFalloff.Value,
                    Clearing = Config.WeightClearing.Value,
                    PrioritizeDrops = Config.PrioritizeDrops.Value,
                };
            }
            return s_weights;
        }

        /// <summary>From the stockpile's contents and the StockTargets setting; never quite 0, so gathering goes on.</summary>
        public float Need(string resource)
        {
            if (string.IsNullOrEmpty(resource))
            {
                return 0.5f;
            }
            _carried.TryGetValue(resource, out int carried);
            if (Crafting.IsWanted(_stockpile, resource, carried))
            {
                return Config.DemandBoost.Value;
            }
            // The village comes first: what the builders need for their next pieces and the chests lack.
            if (VillageProgress.TryGet(_home, out VillageProgress village) && village.Soon.Count > 0)
            {
                bool anyShort = false;
                foreach (KeyValuePair<string, int> kv in village.Soon)
                {
                    _carried.TryGetValue(kv.Key, out int held);
                    if (Stockpile.Stock(_stockpile, kv.Key) + held < kv.Value)
                    {
                        if (kv.Key == resource)
                        {
                            return Config.DemandBoost.Value;
                        }
                        anyShort = true;
                    }
                }
                if (anyShort)
                {
                    return OwnNeed(resource) * Config.DemandOthers.Value;
                }
            }
            return OwnNeed(resource);
        }

        /// <summary>The stockpile's own need, from StockTargets.</summary>
        private float OwnNeed(string resource)
        {
            int stock = Stockpile.Stock(_stockpile, resource);
            int target = NpcManager.Instance.StockTarget(resource);
            if (target <= 0)
            {
                return 0.1f;
            }
            return Mathf.Clamp(1f - (float)stock / target, 0.1f, 1f);
        }

        private bool IsSkipped(MonoBehaviour target)
        {
            return _skipUntil.TryGetValue(target.GetInstanceID(), out float until) && Time.time < until;
        }

        private void Start(Job job, WorldScan.Entry target, string log)
        {
            WorldScan.ReleaseAll(Id);
            _job = job;
            _target = target;
            _jobSince = Time.time;
            _nearChest = 0f;
            float dist = target.Component != null ? Vector3.Distance(_body.Position, target.Component.transform.position) : 0f;
            // About 1 m/s walking, with detours.
            _timeout = Config.MoveTimeoutSeconds.Value + dist;
            _hits = 0;
            _hitTimer = 0f;
            WorldScan.Claim(target.Component, Id);
            if (job == Job.Fell || job == Job.ChopLog)
            {
                _body.EquipTool(GearSlot.Axe);
            }
            else if (job == Job.Mine)
            {
                _body.EquipTool(GearSlot.Pickaxe);
            }
            if (log != null)
            {
                Log(log);
            }
        }

        private void EndJob()
        {
            WorldScan.ReleaseAll(Id);
            _job = Job.None;
            _target = default;
            if (_gearTask != null)
            {
                _gearTask = null;
                _body.SetCraftingAnimation(0);
            }
            if (_choreTask != null)
            {
                _choreTask.Release();
                _choreTask = null;
            }
        }

        /// <summary>
        /// Where to stand and hit. Trees and logs: their centre. Rocks are large and made of parts: the closest point
        /// of the closest part still standing, which is also the collider the hit must name.
        /// </summary>
        private Vector3 AimPoint(out Collider col)
        {
            col = null;
            MonoBehaviour t = _target.Component;
            if (_job != Job.Mine)
            {
                return t.transform.position;
            }
            Vector3 pos = _body.Position;
            float best = float.MaxValue;
            Vector3 aim = t.transform.position;
            foreach (Collider c in t.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy)
                {
                    continue;
                }
                Vector3 p = c.bounds.ClosestPoint(pos);
                float d = (p - pos).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    aim = p;
                    col = c;
                }
            }
            aim.y = Mathf.Max(aim.y, ZoneSystem.instance.GetGroundHeight(aim));
            return aim;
        }

        private void Hit(Vector3 point, Collider col)
        {
            ItemDrop.ItemData tool = _body.Tool;
            if (tool == null || !(_target.Component is IDestructible target))
            {
                return;
            }
            Vector3 dir = point - _body.Position;
            dir.y = 0f;
            var hit = new HitData
            {
                m_damage = tool.GetDamage(),
                m_toolTier = (short)tool.m_shared.m_toolTier,
                m_skill = tool.m_shared.m_skillType,
                m_point = _job == Job.Mine ? point : point + Vector3.up,
                m_dir = dir.sqrMagnitude > 0.001f ? dir.normalized : _body.Character.transform.forward,
                m_hitType = HitData.HitType.EnemyHit,
                // Rocks find the part that was hit from the collider.
                m_hitCollider = col,
            };
            hit.SetAttacker(_body.Character);
            // Damage the target directly on a timer: the swing animation's hit event cannot be relied on for a
            // creature body using a player tool, or on a server without graphics.
            target.Damage(hit);
            _hits++;
            NpcManager.Instance.Hits++;
        }

        /// <summary>Takes the item off the ground. What is carried is kept on the NPC's ZDO, so it survives restarts.</summary>
        private void PickUp(ItemDrop item)
        {
            if (item == null || item.m_nview == null || !item.m_nview.IsValid())
            {
                return;
            }
            if (!item.m_nview.IsOwner())
            {
                // Dropped by a player still nearby, whose game owns it: the server takes it over, as for pickables.
                item.m_nview.GetZDO().SetOwner(ZDOMan.GetSessionID());
            }
            string name = WorldScan.PrefabName(item.gameObject);
            int stack = item.m_itemData.m_stack;
            if (Gear.IsEquipment(item.m_itemData))
            {
                ItemDrop.ItemData data = item.m_itemData.Clone();
                data.m_dropPrefab = ObjectDB.instance.GetItemPrefab(name);
                if (data.m_dropPrefab == null || !TakeEquipment(data))
                {
                    _skipUntil[item.GetInstanceID()] = Time.time + Config.TargetRetrySeconds.Value;
                    return;
                }
                ZNetScene.instance.Destroy(item.gameObject);
                NpcManager.Instance.ItemsPicked++;
                return;
            }
            ZNetScene.instance.Destroy(item.gameObject);
            Carry(name, stack);
            NpcManager.Instance.ItemsPicked += stack;
            Log($"picked up {stack} {name}; carrying {CarriedCount}");
        }

        /// <summary>Uses a piece of equipment if it beats the current one, else carries it. False when there is no room.</summary>
        private bool TakeEquipment(ItemDrop.ItemData item)
        {
            if (!_body.Gear.Take(item, out bool used))
            {
                return false;
            }
            Log($"found {Gear.Name(item)} (quality {item.m_quality}) and {(used ? "uses it" : "carries it to the stockpile")}");
            return true;
        }

        /// <summary>Takes what fits from a treasure chest; it comes back for the rest.</summary>
        private void LootChest(Container chest)
        {
            if (!Stockpile.IsUsable(chest))
            {
                _skipUntil[chest.GetInstanceID()] = Time.time + Config.TargetRetrySeconds.Value;
                return;
            }
            Inventory inv = chest.GetInventory();
            chest.m_openEffects.Create(chest.transform.position, chest.transform.rotation);
            int took = 0;
            bool full = false;
            foreach (ItemDrop.ItemData item in new List<ItemDrop.ItemData>(inv.GetAllItems()))
            {
                if (item.m_dropPrefab == null || item.m_shared.m_questItem)
                {
                    continue;
                }
                int n = Mathf.Min(item.m_stack, Config.CarryCapacity.Value - CarriedCount);
                if (n <= 0)
                {
                    full = true;
                    break;
                }
                full |= n < item.m_stack;
                if (Gear.IsEquipment(item))
                {
                    inv.RemoveItem(item);
                    if (!TakeEquipment(item))
                    {
                        inv.AddItem(item);
                        full = true;
                        break;
                    }
                }
                else
                {
                    string name = item.m_dropPrefab.name;
                    inv.RemoveItem(item, n);
                    Carry(name, n);
                    Log($"took {n} {name} from {chest.name}");
                }
                took += n;
            }
            if (!full)
            {
                chest.m_nview.GetZDO().Set(WorldScan.LootedVar, true);
                NpcManager.Instance.ChestsLooted += took > 0 ? 1 : 0;
            }
            Log($"looted {took} items from {chest.name}{(full ? "; more is left" : "")}; carrying {CarriedCount}");
        }

        /// <summary>
        /// Takes a ground pickable (stone, flint, branch). Vanilla picking runs on the player who picks, so the server
        /// does it itself: claim the object, add its item to what is carried, destroy it, as vanilla does for
        /// pickables that do not respawn.
        /// </summary>
        private void TakePickable(Pickable p)
        {
            if (p == null || p.m_nview == null || !p.m_nview.IsValid() || p.m_picked)
            {
                return;
            }
            if (!p.m_nview.IsOwner())
            {
                p.m_nview.GetZDO().SetOwner(ZDOMan.GetSessionID());
            }
            string name = p.m_itemPrefab.name;
            int amount = Mathf.Max(1, p.m_amount);
            ZNetScene.instance.Destroy(p.gameObject);
            Carry(name, amount);
            NpcManager.Instance.PickablesTaken++;
            Log($"took {amount} {name} from the ground; carrying {CarriedCount}");
        }

        private void Carry(string name, int amount)
        {
            _carried.TryGetValue(name, out int had);
            _carried[name] = had + amount;
            SaveCarried();
        }

        private void Deliver()
        {
            int total = CarriedCount;
            int stored = Stockpile.Store(_stockpile, _carried, out int dropped, out int placed);
            _carried.Clear();
            SaveCarried();
            if (_body.Gear.Loot.NrOfItems() > 0)
            {
                stored += Stockpile.StoreItems(_stockpile, _body.Gear.Loot, ref dropped, ref placed);
                _body.Gear.SaveLoot();
            }
            NpcManager mgr = NpcManager.Instance;
            mgr.ItemsDelivered += total;
            mgr.ItemsInChests += stored;
            mgr.ChestsPlaced += placed;
            Log($"delivered {total} items: {stored} into chests, {dropped} on the ground at {Simulation.Anchors.Fmt(_stockpile)}");
        }

        private void LoadCarried()
        {
            _carried.Clear();
            string s = _body.Zdo.GetString(NpcVars.Carried, "");
            foreach (KeyValuePair<string, int> kv in GathererBrain.ParseTargets(s))
            {
                if (kv.Value > 0)
                {
                    _carried[kv.Key] = kv.Value;
                }
            }
        }

        private void SaveCarried()
        {
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, int> kv in _carried)
            {
                if (sb.Length > 0)
                {
                    sb.Append(',');
                }
                sb.Append(kv.Key).Append(':').Append(kv.Value);
            }
            _body.Zdo.Set(NpcVars.Carried, sb.ToString());
        }

        private void Log(string text)
        {
            if (Config.LogActions.Value)
            {
                Jotunn.Logger.LogInfo($"[npc {Id} {Name}{(_crafter ? " " + Crafter.RoleName : "")}] {text}");
            }
        }
    }
}
