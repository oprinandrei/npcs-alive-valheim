using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// A crafter making one more stockpile chest when the chests are full: takes the chest's recipe from the chests,
    /// walks to a free spot in the stockpile yard, hammers for BuildSecondsPerPiece and places the vanilla chest.
    /// What it still carries when it ends is saved on the NPC, so the gatherer that takes over delivers it.
    /// </summary>
    internal sealed class ChestJob
    {
        public enum Result
        {
            Running,
            Done,
            Failed,
        }

        private readonly INpcBody _body;
        private readonly Vector3 _stockpile;
        private readonly Vector3 _spot;
        private readonly Quaternion _rot;
        private readonly Dictionary<string, int> _cost;
        private readonly Dictionary<string, int> _carried = new Dictionary<string, int>();
        private Container _chest;
        private float _deadline;
        private float _hammer;

        public string Outcome { get; private set; } = "";

        public string JobText => Missing().Count > 0 ? "Fetch for a chest" : "Build a chest";

        private ChestJob(INpcBody body, Vector3 stockpile, Vector3 spot, Quaternion rot, Dictionary<string, int> cost)
        {
            _body = body;
            _stockpile = stockpile;
            _spot = spot;
            _rot = rot;
            _cost = cost;
            _hammer = Config.BuildSecondsPerPiece.Value;
            _deadline = Time.time + Config.MoveTimeoutSeconds.Value * 3f + Vector3.Distance(body.Position, spot) * 2f;
            Stockpile.ClaimedSpots.Add(spot);
        }

        /// <summary>A chest job when the stockpile is full, a spot is free and the chests hold its recipe; else null.</summary>
        public static ChestJob Find(INpcBody body, Vector3 stockpile)
        {
            if (!Config.CrafterMakesChests.Value || !Stockpile.IsFull(stockpile)
                || !Stockpile.FreeChestSpot(stockpile, out Vector3 spot, out Quaternion rot))
            {
                return null;
            }
            Dictionary<string, int> cost = Builder.Cost(Config.ChestPrefab.Value);
            foreach (KeyValuePair<string, int> kv in cost)
            {
                if (Stockpile.Stock(stockpile, kv.Key) < kv.Value)
                {
                    return null;
                }
            }
            return new ChestJob(body, stockpile, spot, rot, cost);
        }

        public string Describe() => $"making a chest ({Fmt(_cost)}) at {Simulation.Anchors.Fmt(_spot)}";

        private Dictionary<string, int> Missing()
        {
            var missing = new Dictionary<string, int>();
            foreach (KeyValuePair<string, int> kv in _cost)
            {
                _carried.TryGetValue(kv.Key, out int have);
                if (have < kv.Value)
                {
                    missing[kv.Key] = kv.Value - have;
                }
            }
            return missing;
        }

        public Result Tick(float dt)
        {
            if (Time.time > _deadline)
            {
                return End(false, $"gave up making a chest: could not get there ({Vector3.Distance(_body.Position, _spot):0.0} m short)");
            }
            Dictionary<string, int> missing = Missing();
            if (missing.Count > 0)
            {
                if (_chest == null)
                {
                    _chest = Stockpile.ChestWithAny(_stockpile, missing);
                    if (_chest == null)
                    {
                        return End(false, $"gave up making a chest: the chests lack {Fmt(missing)}");
                    }
                }
                if (_body.MoveTo(dt, _chest.transform.position, Config.ChestRange.Value))
                {
                    Stockpile.Take(_stockpile, _chest, missing, _carried);
                    Save();
                    _chest = null;
                }
                return Result.Running;
            }
            if (!_body.MoveTo(dt, _spot, Config.BuildRange.Value) && WorldScan.FlatSqr(_body.Position, _spot) > (Config.BuildRange.Value + 0.5f) * (Config.BuildRange.Value + 0.5f))
            {
                return Result.Running;
            }
            _body.Stop();
            _body.Face(_spot);
            _body.Equip(Config.BuilderToolPrefab.Value);
            _hammer -= dt;
            if (_hammer > 0f)
            {
                return Result.Running;
            }
            // Someone or something may have taken the spot meanwhile.
            int mask = LayerMask.GetMask("piece", "piece_nonsolid", "static_solid", "Default_small");
            if (Physics.CheckBox(_spot + Vector3.up * 0.6f, new Vector3(0.75f, 0.5f, 0.6f), _rot, mask))
            {
                return End(false, "gave up making a chest: its spot is taken");
            }
            GameObject go = VillageBuild.Place(Config.ChestPrefab.Value, _spot, _rot);
            Container c = go != null ? go.GetComponent<Container>() : null;
            if (c == null)
            {
                return End(false, $"could not place {Config.ChestPrefab.Value}");
            }
            foreach (KeyValuePair<string, int> kv in _cost)
            {
                _carried[kv.Key] -= kv.Value;
                if (_carried[kv.Key] <= 0)
                {
                    _carried.Remove(kv.Key);
                }
            }
            Save();
            WorldScan.AddChest(c);
            NpcManager.Instance.ChestsMade++;
            return End(true, $"made a chest at {Simulation.Anchors.Fmt(_spot)} for the full stockpile");
        }

        private Result End(bool ok, string outcome)
        {
            Release();
            Outcome = outcome;
            return ok ? Result.Done : Result.Failed;
        }

        public void Release()
        {
            Stockpile.ClaimedSpots.Remove(_spot);
            Save();
        }

        private void Save()
        {
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, int> kv in _carried)
            {
                sb.Append(sb.Length > 0 ? "," : "").Append(kv.Key).Append(':').Append(kv.Value);
            }
            _body.Zdo.Set(NpcVars.Carried, sb.ToString());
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
