using System.Collections.Generic;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// What an NPC does besides its role's work: at night it goes to its bed in the village and lies down; when its
    /// role has nothing to do for a while it sits on a free chair or bench. While a routine runs, the role is paused.
    /// </summary>
    internal sealed class NpcRoutine
    {
        private enum State
        {
            None,
            ToBed,
            Sleeping,
            ToChair,
            Sitting,
        }

        /// <summary>Chairs taken by an NPC, by instance id.</summary>
        private static readonly HashSet<int> s_chairs = new HashSet<int>();
        private static readonly HashSet<ZDOID> s_beds = new HashSet<ZDOID>();
        private static float s_bedsAt = -100f;

        public static int SleepingCount, SittingCount;

        private readonly INpcRole _v;
        private State _state;
        private Bed _bed;
        private Chair _chair;
        private float _until, _idleFor, _nextChair, _nextBedLook, _since;

        public NpcRoutine(INpcRole v)
        {
            _v = v;
        }

        public string Text => _state == State.None ? null : _state.ToString();

        /// <summary>Runs the routine; true while it, not the role, drives the body.</summary>
        public bool Tick(float dt)
        {
            INpcBody body = _v.Body;
            bool night = Config.SleepAtNight.Value && EnvMan.instance != null && EnvMan.IsNight();
            switch (_state)
            {
                case State.ToBed:
                    if (!night || !Interactables.Valid(_bed) || Time.time - _since > 90f)
                    {
                        return Stop();
                    }
                    Vector3 spot = _bed.m_spawnPoint != null ? _bed.m_spawnPoint.position : _bed.transform.position;
                    if (body.MoveTo(dt, spot, 1.2f))
                    {
                        body.Attach(_bed.m_spawnPoint != null ? _bed.m_spawnPoint : _bed.transform, "attach_bed");
                        _state = State.Sleeping;
                        SleepingCount++;
                        Log($"went to bed in {Where(_bed.transform.position)}");
                    }
                    return true;
                case State.Sleeping:
                    if (!night || !Interactables.Valid(_bed))
                    {
                        Log("woke up");
                        return Stop();
                    }
                    body.HoldAttached();
                    return true;
                case State.ToChair:
                    if (night || !Interactables.Valid(_chair) || Time.time - _since > 40f)
                    {
                        return Stop();
                    }
                    if (body.MoveTo(dt, _chair.m_attachPoint.position, 1.0f))
                    {
                        body.Attach(_chair.m_attachPoint, _chair.m_attachAnimation);
                        _state = State.Sitting;
                        SittingCount++;
                        _until = Time.time + Random.Range(20f, 45f);
                    }
                    return true;
                case State.Sitting:
                    if (night || !Interactables.Valid(_chair) || Time.time > _until)
                    {
                        return Stop();
                    }
                    body.HoldAttached();
                    return true;
            }

            if (night && Time.time >= _nextBedLook && FreeHands())
            {
                _nextBedLook = Time.time + 20f;
                _bed = BedFor(body);
                if (_bed != null)
                {
                    _state = State.ToBed;
                    _since = Time.time;
                    return true;
                }
            }
            if (!night && Config.SitWhenIdle.Value)
            {
                string job = _v.JobText;
                _idleFor = job == "Idle" || job == "Wander" ? _idleFor + dt : 0f;
                if (_idleFor > 8f && Time.time >= _nextChair)
                {
                    _nextChair = Time.time + 30f;
                    _chair = FreeChair(body.Position);
                    if (_chair != null)
                    {
                        s_chairs.Add(_chair.GetInstanceID());
                        _state = State.ToChair;
                        _since = Time.time;
                        return true;
                    }
                }
            }
            return false;
        }

        private bool FreeHands() => !(_v is Gatherer g) || g.HandsFree();

        private bool Stop()
        {
            if (_state == State.Sleeping)
            {
                SleepingCount--;
            }
            else if (_state == State.Sitting)
            {
                SittingCount--;
            }
            if (_chair != null)
            {
                s_chairs.Remove(_chair.GetInstanceID());
                _nextChair = Time.time + 60f;
            }
            _v.Body.Detach();
            _state = State.None;
            _chair = null;
            _idleFor = 0f;
            return false;
        }

        public void Release()
        {
            if (_state != State.None)
            {
                Stop();
            }
        }

        /// <summary>The NPC's own bed if it still stands, else a free one near its home that no player owns.</summary>
        private Bed BedFor(INpcBody body)
        {
            Interactables.RefreshIfDue();
            ZDO zdo = body.Zdo;
            ZDOID mine = zdo.GetZDOID(NpcVars.Bed);
            Vector3 home = zdo.GetVec3(NpcVars.Home, body.Position);
            float r = Config.VillageRadius.Value + 30f;
            Bed free = null;
            float best = float.MaxValue;
            RefreshClaims();
            foreach (Bed b in Interactables.Beds)
            {
                if (!Interactables.Valid(b))
                {
                    continue;
                }
                ZDOID id = b.m_nview.GetZDO().m_uid;
                if (id == mine)
                {
                    return b;
                }
                float d = WorldScan.FlatSqr(b.transform.position, home);
                if (d < r * r && d < best && b.GetOwner() == 0L && !s_beds.Contains(id))
                {
                    best = d;
                    free = b;
                }
            }
            if (free != null)
            {
                ZDOID id = free.m_nview.GetZDO().m_uid;
                zdo.Set(NpcVars.Bed, id);
                s_beds.Add(id);
                Log($"took a bed in {Where(free.transform.position)}");
            }
            return free;
        }

        /// <summary>Beds other NPCs have taken, from their saved data; rebuilt now and then.</summary>
        private static void RefreshClaims()
        {
            if (Time.time - s_bedsAt < 10f)
            {
                return;
            }
            s_bedsAt = Time.time;
            s_beds.Clear();
            foreach (ZDO z in NpcManager.FindNpcZdos())
            {
                ZDOID id = z.GetZDOID(NpcVars.Bed);
                if (!id.IsNone())
                {
                    s_beds.Add(id);
                }
            }
        }

        private static Chair FreeChair(Vector3 near)
        {
            Interactables.RefreshIfDue();
            Chair best = null;
            float bestD = 20f * 20f;
            foreach (Chair c in Interactables.Chairs)
            {
                if (!Interactables.Valid(c) || c.m_attachPoint == null || c.m_inShip || s_chairs.Contains(c.GetInstanceID()))
                {
                    continue;
                }
                float d = WorldScan.FlatSqr(c.transform.position, near);
                if (d < bestD && !Interactables.Occupied(c.m_attachPoint.position, 0.6f))
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }

        private static string Where(Vector3 p) => Simulation.Anchors.Fmt(p);

        private void Log(string what) => Jotunn.Logger.LogInfo($"[npc {_v.Id} {_v.Name}] {what}");
    }
}
