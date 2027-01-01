using System.Collections.Generic;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Village chores at fires and cooking stations, done by gatherers between other work: wood (or whatever the
    /// fire burns) for a fire running low, raw food from the chests onto a lit cooking station, and cooked food
    /// taken off it (it drops at the station, and gatherers carry it to the chests). Uses the pieces' own RPCs, so
    /// it looks and works as when a player does it.
    /// </summary>
    internal sealed class ChoreTask
    {
        internal enum Kind
        {
            Fuel,
            Cook,
            TakeCooked,
        }

        public enum Result
        {
            Running,
            Done,
            Failed,
        }

        /// <summary>Pieces someone is already tending, by instance id, so two NPCs do not both go.</summary>
        private static readonly HashSet<int> s_claimed = new HashSet<int>();

        private readonly INpcBody _body;
        private readonly Vector3 _stockpile;
        private readonly Dictionary<string, int> _carried;
        private readonly System.Action _saveCarried;
        private readonly Kind _kind;
        private readonly MonoBehaviour _target;
        private readonly Dictionary<string, int> _want;
        private Container _chest;
        private float _deadline;
        private float _work;

        public string Outcome { get; private set; } = "";

        private ChoreTask(Kind kind, MonoBehaviour target, Dictionary<string, int> want, INpcBody body, Vector3 stockpile,
            Dictionary<string, int> carried, System.Action saveCarried)
        {
            _kind = kind;
            _target = target;
            _want = want;
            _body = body;
            _stockpile = stockpile;
            _carried = carried;
            _saveCarried = saveCarried;
            s_claimed.Add(target.GetInstanceID());
            _deadline = Time.time + Config.MoveTimeoutSeconds.Value * 2f + Vector3.Distance(body.Position, target.transform.position);
        }

        public string Describe()
        {
            string what = _target.name.Replace("(Clone)", "");
            switch (_kind)
            {
                case Kind.Fuel: return $"adding {Fmt(_want)} to {what}";
                case Kind.Cook: return $"cooking {Fmt(_want)} on {what}";
                default: return $"taking cooked food off {what}";
            }
        }

        /// <summary>The most useful chore near the stockpile, or null.</summary>
        public static ChoreTask Find(INpcBody body, Vector3 stockpile, Dictionary<string, int> carried, System.Action saveCarried)
        {
            if (!Config.DoChores.Value)
            {
                return null;
            }
            Interactables.RefreshIfDue();
            float r = Config.StockpileRadius.Value + Config.VillageRadius.Value;
            // Cooked food waiting first, so it does not burn.
            foreach (CookingStation c in Interactables.Cooking)
            {
                if (Usable(c, stockpile, r) && HasDone(c))
                {
                    return new ChoreTask(Kind.TakeCooked, c, new Dictionary<string, int>(), body, stockpile, carried, saveCarried);
                }
            }
            foreach (Fireplace f in Interactables.Fires)
            {
                if (!Usable(f, stockpile, r) || f.m_fuelItem == null || !f.m_canRefill)
                {
                    continue;
                }
                float fuel = f.m_nview.GetZDO().GetFloat(ZDOVars.s_fuel);
                if (fuel > f.m_maxFuel * Config.RefuelBelow.Value)
                {
                    continue;
                }
                string item = f.m_fuelItem.name;
                int n = Mathf.Min(Mathf.FloorToInt(f.m_maxFuel - fuel), Stockpile.Stock(stockpile, item));
                if (n > 0)
                {
                    return new ChoreTask(Kind.Fuel, f, new Dictionary<string, int> { [item] = n }, body, stockpile, carried, saveCarried);
                }
            }
            foreach (CookingStation c in Interactables.Cooking)
            {
                if (!Usable(c, stockpile, r) || !Lit(c))
                {
                    continue;
                }
                int free = FreeSlots(c);
                foreach (CookingStation.ItemConversion conv in c.m_conversion)
                {
                    if (free <= 0 || conv.m_from == null)
                    {
                        break;
                    }
                    int n = Mathf.Min(free, Stockpile.Stock(stockpile, conv.m_from.name));
                    if (n > 0)
                    {
                        return new ChoreTask(Kind.Cook, c, new Dictionary<string, int> { [conv.m_from.name] = n }, body, stockpile, carried, saveCarried);
                    }
                }
            }
            return null;
        }

        private static bool Usable(MonoBehaviour m, Vector3 stockpile, float r)
        {
            return Interactables.Valid(m) && !s_claimed.Contains(m.GetInstanceID()) && WorldScan.FlatSqr(m.transform.position, stockpile) < r * r;
        }

        private static bool Lit(CookingStation c) => !c.m_requireFire || c.IsFireLit();

        private static int FreeSlots(CookingStation c)
        {
            int n = 0;
            for (int i = 0; i < c.m_slots.Length; i++)
            {
                c.GetSlot(i, out string name, out float _, out CookingStation.Status _, out bool _);
                if (name == "")
                {
                    n++;
                }
            }
            return n;
        }

        private static bool HasDone(CookingStation c)
        {
            for (int i = 0; i < c.m_slots.Length; i++)
            {
                c.GetSlot(i, out string name, out float _, out CookingStation.Status _, out bool _);
                if (name != "" && c.IsItemDone(name))
                {
                    return true;
                }
            }
            return false;
        }

        public Result Tick(float dt)
        {
            if (!Interactables.Valid(_target))
            {
                return Fail("it is gone");
            }
            if (Time.time > _deadline)
            {
                return Fail($"could not get there ({Vector3.Distance(_body.Position, _target.transform.position):0.0} m short{(Interactables.Indoors(_target.transform.position) ? ", indoors" : "")})");
            }
            // Fetch what it needs from the chests first.
            var missing = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> kv in _want)
            {
                _carried.TryGetValue(kv.Key, out int have);
                if (have < kv.Value)
                {
                    missing[kv.Key] = kv.Value - have;
                }
            }
            if (missing.Count > 0)
            {
                if (_chest == null)
                {
                    _chest = Stockpile.ChestWithAny(_stockpile, missing);
                    if (_chest == null)
                    {
                        return Fail("the chests have none");
                    }
                }
                if (_body.MoveTo(dt, _chest.transform.position, Config.ChestRange.Value))
                {
                    Stockpile.Take(_stockpile, _chest, missing, _carried);
                    _saveCarried();
                    _chest = null;
                    // Take what there was; go on with less if the chests ran short.
                    foreach (string k in new List<string>(_want.Keys))
                    {
                        _carried.TryGetValue(k, out int have);
                        _want[k] = Mathf.Min(_want[k], have);
                    }
                }
                return Result.Running;
            }
            Vector3 at = _target.transform.position;
            if (!_body.MoveTo(dt, at, 2f) && WorldScan.FlatSqr(_body.Position, at) > 2.5f * 2.5f)
            {
                return Result.Running;
            }
            _body.Stop();
            _body.Face(at);
            _work += dt;
            if (_work < 1f)
            {
                return Result.Running;
            }
            _work = 0f;
            return Use();
        }

        /// <summary>One use, as a player pressing E: one fuel item, one food item, or one cooked item off.</summary>
        private Result Use()
        {
            ZNetView nview = _target.GetComponent<ZNetView>();
            switch (_kind)
            {
                case Kind.TakeCooked:
                    var c = (CookingStation)_target;
                    if (!HasDone(c))
                    {
                        return Done("took cooked food off the station");
                    }
                    nview.InvokeRPC("RPC_RemoveDoneItem", _body.Position, 1);
                    NpcManager.Instance.ChoresDone++;
                    return Result.Running;
                default:
                    foreach (string k in new List<string>(_want.Keys))
                    {
                        if (_want[k] <= 0)
                        {
                            continue;
                        }
                        if (_kind == Kind.Fuel)
                        {
                            nview.InvokeRPC("RPC_AddFuel");
                        }
                        else
                        {
                            if (FreeSlots((CookingStation)_target) == 0)
                            {
                                return Done("the station is full");
                            }
                            nview.InvokeRPC("RPC_AddItem", k, false);
                        }
                        _want[k]--;
                        _carried[k]--;
                        if (_carried[k] <= 0)
                        {
                            _carried.Remove(k);
                        }
                        _saveCarried();
                        NpcManager.Instance.ChoresDone++;
                        return Result.Running;
                    }
                    return Done(_kind == Kind.Fuel ? "refuelled the fire" : "put food on to cook");
            }
        }

        private Result Done(string what)
        {
            Release();
            Outcome = $"{what} ({_target.name.Replace("(Clone)", "")})";
            return Result.Done;
        }

        private Result Fail(string why)
        {
            Release();
            Outcome = $"gave up a chore at {(_target != null ? _target.name.Replace("(Clone)", "") : "a piece")}: {why}";
            return Result.Failed;
        }

        public void Release()
        {
            if (_target != null)
            {
                s_claimed.Remove(_target.GetInstanceID());
            }
        }

        private static string Fmt(Dictionary<string, int> d)
        {
            var parts = new List<string>();
            foreach (KeyValuePair<string, int> kv in d)
            {
                parts.Add($"{kv.Value} {kv.Key}");
            }
            return string.Join(", ", parts);
        }
    }
}
