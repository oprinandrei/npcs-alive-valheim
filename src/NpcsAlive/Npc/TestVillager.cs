using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>ZDO field names. Everything an NPC needs to resume after a restart is stored on its own ZDO.</summary>
    internal static class NpcVars
    {
        public const string IsNpc = "na_npc";
        public const string Home = "na_home";
        public const string NextDropMs = "na_next_drop";
        public const string Drops = "na_drops";
    }

    /// <summary>Milestone 0 NPC: wanders near home and drops one item every interval (in real time).</summary>
    internal sealed class TestVillager
    {
        private readonly INpcBody _body;
        private readonly Vector3 _home;
        private float _decisionTimer;
        private Vector3? _target;
        private float _targetSince;
        private long _lastOwner;

        public TestVillager(INpcBody body)
        {
            _body = body;
            _home = body.Zdo.GetVec3(NpcVars.Home, body.Position);
            // A random first delay staggers NPCs so their decisions do not all land on the same frame.
            _decisionTimer = Random.Range(0f, Config.DecisionIntervalMax.Value);
            _lastOwner = body.Zdo.GetOwner();
        }

        public INpcBody Body => _body;
        public ZDOID Id => _body.Zdo.m_uid;

        /// <summary>Runs in place of the creature's AI on every fixed update.</summary>
        public void FixedTick(float dt)
        {
            _decisionTimer -= dt;
            if (_decisionTimer <= 0f)
            {
                _decisionTimer = Random.Range(Config.DecisionIntervalMin.Value, Config.DecisionIntervalMax.Value);
                Decide();
            }
            if (_target.HasValue && _body.MoveTo(dt, _target.Value))
            {
                _target = null;
            }
        }

        private void Decide()
        {
            ZDO zdo = _body.Zdo;
            long owner = zdo.GetOwner();
            if (owner != _lastOwner)
            {
                Jotunn.Logger.LogWarning($"[npc {Id}] owner changed {_lastOwner} -> {owner} (server is {ZDOMan.GetSessionID()})");
                _lastOwner = owner;
            }

            // Real time, not world time: the dedicated server stops the world clock while no player is connected.
            long nowMs = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long intervalMs = (long)(Config.DropIntervalSeconds.Value * 1000f);
            long next = zdo.GetLong(NpcVars.NextDropMs, 0L);
            if (next == 0L)
            {
                // First decision after spawning: schedule the first drop and save it with the NPC.
                zdo.Set(NpcVars.NextDropMs, nowMs + intervalMs);
            }
            else if (nowMs >= next)
            {
                Drop(zdo);
                // From now, not from the missed time: after a pause the NPC drops once, not a burst.
                zdo.Set(NpcVars.NextDropMs, nowMs + intervalMs);
            }

            if (!_target.HasValue || Time.time - _targetSince > Config.MoveTimeoutSeconds.Value)
            {
                if (_target.HasValue)
                {
                    NpcManager.Instance.StuckCount++;
                }
                Vector2 off = Random.insideUnitCircle * Config.WanderRadius.Value;
                Vector3 p = _home + new Vector3(off.x, 0f, off.y);
                p.y = ZoneSystem.instance.GetGroundHeight(p);
                _target = p;
                _targetSince = Time.time;
            }
        }

        private void Drop(ZDO zdo)
        {
            GameObject prefab = ZNetScene.instance.GetPrefab(Config.DropPrefab.Value);
            if (prefab == null)
            {
                Jotunn.Logger.LogError($"[npc {Id}] drop prefab '{Config.DropPrefab.Value}' not found");
                return;
            }
            Vector3 pos = _body.Position + Vector3.up * 0.5f;
            Object.Instantiate(prefab, pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            int drops = zdo.GetInt(NpcVars.Drops) + 1;
            zdo.Set(NpcVars.Drops, drops);
            NpcManager.Instance.DropCount++;
            if (Config.LogActions.Value)
            {
                Jotunn.Logger.LogInfo($"[npc {Id}] drop #{drops} {Config.DropPrefab.Value} at {Simulation.Anchors.Fmt(pos)} owner={zdo.GetOwner()}");
            }
        }
    }
}
