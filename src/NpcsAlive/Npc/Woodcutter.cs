using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>ZDO field names. Everything an NPC needs to resume after a restart is stored on its own ZDO.</summary>
    internal static class NpcVars
    {
        public const string IsNpc = "na_npc";
        public const string Home = "na_home";
        /// <summary>What the NPC carries, as "Wood:12,FineWood:3".</summary>
        public const string Carried = "na_carried";
    }

    /// <summary>
    /// Milestone 1 NPC. Holds a tool (a stone axe by default) and works in a cycle: fell the closest tree, cut the
    /// logs it leaves, pick up the wood, carry it to its anchor's stockpile, repeat. Target choice is deliberately
    /// simple (closest first, no reservations) and is the part later phases replace.
    /// </summary>
    internal sealed class Woodcutter
    {
        private enum Task
        {
            None,
            Chop,
            Pickup,
            Deliver,
            Wander,
        }

        private readonly INpcBody _body;
        private readonly Vector3 _home;
        private readonly Vector3 _stockpile;
        private readonly Dictionary<int, float> _skipUntil = new Dictionary<int, float>();
        private readonly Dictionary<string, int> _carried = new Dictionary<string, int>();
        private float _decisionTimer;
        private float _chopTimer;
        private long _lastOwner;

        private Task _task;
        private float _taskSince;
        private MonoBehaviour _tree;
        private bool _treeIsLog;
        private int _hitsOnTree;
        private ItemDrop _item;
        private Vector3 _wander;

        public Woodcutter(INpcBody body)
        {
            _body = body;
            _home = body.Zdo.GetVec3(NpcVars.Home, body.Position);
            _stockpile = StockpileFor(_home);
            LoadCarried();
            // A random first delay staggers NPCs so their decisions do not all land on the same frame.
            _decisionTimer = Random.Range(0f, Config.DecisionIntervalMax.Value);
            _lastOwner = body.Zdo.GetOwner();
            if (!_body.Equip(Config.ToolPrefab.Value))
            {
                Jotunn.Logger.LogError($"[npc {Id}] could not equip '{Config.ToolPrefab.Value}'");
            }
        }

        public INpcBody Body => _body;
        public ZDOID Id => _body.Zdo.m_uid;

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

        /// <summary>The anchor point of the NPC's home zone, on the ground: where its wood goes.</summary>
        private static Vector3 StockpileFor(Vector3 home)
        {
            Vector3 p = ZoneSystem.GetZonePos(ZoneSystem.GetZone(home));
            p.y = ZoneSystem.instance.GetGroundHeight(p);
            return p;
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

            switch (_task)
            {
                case Task.Chop:
                    if (_tree == null)
                    {
                        break;
                    }
                    Vector3 treePos = _tree.transform.position;
                    if (_body.MoveTo(dt, treePos, Config.ChopRange.Value))
                    {
                        _body.Face(treePos);
                        _chopTimer -= dt;
                        if (_chopTimer <= 0f)
                        {
                            _chopTimer = Config.ChopIntervalSeconds.Value;
                            Chop(treePos);
                        }
                    }
                    break;
                case Task.Pickup:
                    if (_item != null && _body.MoveTo(dt, _item.transform.position, Config.PickupRange.Value))
                    {
                        PickUp(_item);
                        _item = null;
                        _task = Task.None;
                        _decisionTimer = 0f;
                    }
                    break;
                case Task.Deliver:
                    if (_body.MoveTo(dt, _stockpile, Config.StockpileRadius.Value * 0.5f))
                    {
                        Deliver();
                        _task = Task.None;
                        _decisionTimer = 0f;
                    }
                    break;
                case Task.Wander:
                    if (_body.MoveTo(dt, _wander, 0.75f))
                    {
                        _task = Task.None;
                    }
                    break;
            }
        }

        private void Decide()
        {
            long owner = _body.Zdo.GetOwner();
            if (owner != _lastOwner)
            {
                Jotunn.Logger.LogWarning($"[npc {Id}] owner changed {_lastOwner} -> {owner} (server is {ZDOMan.GetSessionID()})");
                _lastOwner = owner;
            }
            // Cheap when already held.
            _body.Equip(Config.ToolPrefab.Value);

            NpcManager mgr = NpcManager.Instance;
            if (_task == Task.Chop && _tree == null)
            {
                // Destroyed since the last decision: a felled tree leaves a log, a cut log leaves wood or smaller logs.
                if (_hitsOnTree > 0)
                {
                    if (_treeIsLog)
                    {
                        mgr.LogsCut++;
                    }
                    else
                    {
                        mgr.TreesFelled++;
                    }
                    Log($"{(_treeIsLog ? "cut log" : "felled tree")} after {_hitsOnTree} hits");
                }
                _task = Task.None;
            }
            if (_task == Task.Pickup && _item == null)
            {
                // Someone else took it, or it despawned.
                _task = Task.None;
            }

            if (_task != Task.None && _task != Task.Wander && Time.time - _taskSince > Config.MoveTimeoutSeconds.Value
                && !(_task == Task.Chop && _hitsOnTree > 0))
            {
                // Could not reach the target in time: skip it for a while and choose again.
                mgr.StuckCount++;
                MonoBehaviour target = _task == Task.Chop ? _tree : _task == Task.Pickup ? _item : null;
                if (target != null)
                {
                    _skipUntil[target.GetInstanceID()] = Time.time + Config.TargetRetrySeconds.Value;
                }
                Log($"stuck on {_task} {(target != null ? target.name : "")}; choosing again");
                _task = Task.None;
            }

            if (_task == Task.None || _task == Task.Wander)
            {
                Choose();
            }
        }

        /// <summary>
        /// Picks the next task, in cycle order: deliver when full; otherwise pick up nearby wood, cut nearby logs
        /// (finishing the last tree), deliver what is carried, and only then fell a new tree.
        /// </summary>
        private void Choose()
        {
            Vector3 pos = _body.Position;
            int tier = _body.Tool != null ? _body.Tool.m_shared.m_toolTier : 0;
            int carried = CarriedCount;

            if (carried >= Config.CarryCapacity.Value)
            {
                Start(Task.Deliver, $"delivering {carried} items to the stockpile");
                return;
            }
            ItemDrop item = Items.FindClosest(pos, Config.PickupSearchRadius.Value, _stockpile, Config.StockpileRadius.Value);
            if (item != null && !IsSkipped(item))
            {
                _item = item;
                Start(Task.Pickup, null);
                return;
            }
            if (Trees.FindClosest(pos, Config.PickupSearchRadius.Value, tier, _skipUntil, out Trees.Entry log, logsOnly: true))
            {
                StartChop(log);
                return;
            }
            if (carried > 0)
            {
                Start(Task.Deliver, $"delivering {carried} items to the stockpile");
                return;
            }
            if (Trees.FindClosest(pos, Config.TreeSearchRadius.Value, tier, _skipUntil, out Trees.Entry tree))
            {
                StartChop(tree);
                return;
            }
            if (_task != Task.Wander)
            {
                Vector2 off = Random.insideUnitCircle * Config.WanderRadius.Value;
                Vector3 p = _home + new Vector3(off.x, 0f, off.y);
                p.y = ZoneSystem.instance.GetGroundHeight(p);
                _wander = p;
                Start(Task.Wander, null);
            }
        }

        private bool IsSkipped(MonoBehaviour target)
        {
            return _skipUntil.TryGetValue(target.GetInstanceID(), out float until) && Time.time < until;
        }

        private void StartChop(Trees.Entry e)
        {
            _tree = e.Component;
            _treeIsLog = e.IsLog;
            _hitsOnTree = 0;
            _chopTimer = 0f;
            Start(Task.Chop, $"target {_tree.name} at {Vector3.Distance(_body.Position, _tree.transform.position):0.0} m");
        }

        private void Start(Task task, string log)
        {
            _task = task;
            _taskSince = Time.time;
            if (log != null)
            {
                Log(log);
            }
        }

        private void Chop(Vector3 treePos)
        {
            ItemDrop.ItemData tool = _body.Tool;
            if (tool == null || !(_tree is IDestructible target))
            {
                return;
            }
            Vector3 dir = treePos - _body.Position;
            dir.y = 0f;
            var hit = new HitData
            {
                m_damage = tool.GetDamage(),
                m_toolTier = (short)tool.m_shared.m_toolTier,
                m_skill = tool.m_shared.m_skillType,
                m_point = treePos + Vector3.up,
                m_dir = dir.normalized,
                m_hitType = HitData.HitType.EnemyHit,
            };
            hit.SetAttacker(_body.Character);
            // Damage the target directly on a timer: the swing animation's hit event cannot be relied on for a
            // creature body using a player tool, or on a server without graphics.
            target.Damage(hit);
            _hitsOnTree++;
            NpcManager.Instance.Hits++;
        }

        /// <summary>Takes the item off the ground. What is carried is kept on the NPC's ZDO, so it survives restarts.</summary>
        private void PickUp(ItemDrop item)
        {
            if (item == null || !item.m_nview.IsValid() || !item.m_nview.IsOwner())
            {
                return;
            }
            string name = Items.PrefabName(item.gameObject);
            int stack = item.m_itemData.m_stack;
            ZNetScene.instance.Destroy(item.gameObject);
            _carried.TryGetValue(name, out int had);
            _carried[name] = had + stack;
            SaveCarried();
            NpcManager.Instance.ItemsPicked += stack;
            Log($"picked up {stack} {name}; carrying {CarriedCount}");
        }

        /// <summary>Drops everything carried at the stockpile, in full stacks.</summary>
        private void Deliver()
        {
            int total = 0;
            foreach (KeyValuePair<string, int> kv in _carried)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(kv.Key);
                ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                if (drop == null)
                {
                    Jotunn.Logger.LogError($"[npc {Id}] cannot drop unknown item '{kv.Key}'; {kv.Value} lost");
                    continue;
                }
                // The prefab's item data may not have its drop prefab set; DropItem instantiates that.
                ItemDrop.ItemData data = drop.m_itemData.Clone();
                data.m_dropPrefab = prefab;
                int left = kv.Value;
                int max = Mathf.Max(1, drop.m_itemData.m_shared.m_maxStackSize);
                while (left > 0)
                {
                    int n = Mathf.Min(left, max);
                    Vector2 off = Random.insideUnitCircle * 1.5f;
                    Vector3 p = _stockpile + new Vector3(off.x, 0.5f, off.y);
                    ItemDrop.DropItem(data, n, p, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                    left -= n;
                }
                total += kv.Value;
            }
            _carried.Clear();
            SaveCarried();
            NpcManager.Instance.ItemsDelivered += total;
            Log($"delivered {total} items to the stockpile at {Simulation.Anchors.Fmt(_stockpile)}");
        }

        private void LoadCarried()
        {
            _carried.Clear();
            string s = _body.Zdo.GetString(NpcVars.Carried, "");
            foreach (string part in s.Split(','))
            {
                int colon = part.IndexOf(':');
                if (colon > 0 && int.TryParse(part.Substring(colon + 1), out int n) && n > 0)
                {
                    _carried[part.Substring(0, colon)] = n;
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
                Jotunn.Logger.LogInfo($"[npc {Id}] {text}");
            }
        }
    }
}
